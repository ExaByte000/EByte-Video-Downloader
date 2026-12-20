using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VideoDownlader.Models;
using VideoDownlader.Services;
using VideoDownlader.Services.Logging;

namespace VideoDownlader
{
    public partial class MainWindow : Window
    {
        private const int MaxLogChars = 200_000;
        private const int MaxUrlTextChars = 1_000_000;

        private readonly IVideoDownloader _downloader;
        private readonly IUrlClassifier _urlClassifier;
        private readonly IFileService _fileService;
        private readonly ISettingsService _settings;
        private readonly BufferedLogger _logger = new();
        private readonly DownloadQueue _queue;
        private readonly HistoryStore _history = new();
        private readonly CookieStore _cookies = new();
        private readonly DispatcherTimer _logTimer;

        private CancellationTokenSource? _formatsCts;
        private int _logChars;
        private bool _isUpdating;
        private bool _closing;
        /// <summary>Разделитель запусков: пишется в log.txt вместе с первой новой строкой, а не при каждом открытии.</summary>
        private string? _pendingLogSeparator;
        /// <summary>Ссылка по ID формата: какой ссылке принадлежат форматы, которые сейчас в списке.</summary>
        private string? _formatsUrl;

        public MainWindow()
        {
            InitializeComponent();

            _fileService = new FileService();
            _settings = new SettingsService();
            _urlClassifier = new UrlClassifier();

            string exePath = Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
            string denoPath = Path.Combine(AppContext.BaseDirectory, "deno", "deno.exe");
            _downloader = new YtDlpVideoDownloader(exePath, FindBundledFfmpeg(), _fileService, _urlClassifier, _cookies, denoPath);

            _queue = new DownloadQueue(_downloader, _logger);
            // История восстанавливается до подписки на изменения, чтобы не перезаписывать файл при загрузке
            _queue.AddHistory(_history.LoadHistory());
            _queue.Changed += (_, _) =>
            {
                UpdateUiState();
                SaveHistory();   // каждое завершение, удаление или очистка сразу попадает в history.json
            };
            QueueList.ItemsSource = _queue.Items;

            // Лог сбрасывается в TextBox пачками — интерфейс не дёргается на каждую строку yt-dlp
            _logTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => FlushLog(), Dispatcher);

            // Настройки
            PathTextBox.Text = !string.IsNullOrWhiteSpace(_settings.LastPath)
                ? _settings.LastPath
                : DefaultDownloadsFolder();

            ParallelComboBox.ItemsSource = new[] { 1, 2, 3, 4 };
            ParallelComboBox.SelectedItem = Math.Clamp(_settings.MaxParallel, 1, 4);
            WholePlaylistCheckBox.IsChecked = _settings.WholePlaylist;
            SetQualityOptions(null, QualityOption.FindPreset(_settings.QualityKey) ?? QualityOption.Default);

            Loaded += OnLoaded;
            UpdateAccountState();
            UpdateUiState();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_settings.LoadWarning != null)
                _logger.Warn(_settings.LoadWarning);

            if (!_downloader.IsAvailable)
                _logger.Error($"Не найден {_downloader.ExePath}. Положите yt-dlp.exe рядом с программой.");

            if (!IsFfmpegAvailable())
                _logger.Warn("ffmpeg не найден: папка «ffmpeg» рядом с программой отсутствует или неполная. Без него не работает " +
                             "склейка видео со звуком в высоком качестве и конвертация в MP3. Скопируйте программу заново вместе с папкой «ffmpeg».");

            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "deno", "deno.exe")))
                _logger.Warn("deno не найден: папка «deno» рядом с программой отсутствует. Без него YouTube может отдавать только превью " +
                             "вместо видео (особенно после входа в аккаунт). Скопируйте программу заново вместе с папкой «deno».");

            // Убираем остатки предыдущих запусков (например, после аварийного закрытия)
            _ = Task.Run(_fileService.CleanupStaleTempFolders);

            RestoreLog();
            _logTimer.Start();
            UrlTextBox.Focus();

            // Показываем самые свежие записи истории
            if (_queue.Items.Count > 0)
                QueueList.ScrollIntoView(_queue.Items[^1]);
        }

        /// <summary>Показывает лог прошлых запусков и отделяет его от нового.</summary>
        private void RestoreLog()
        {
            string previous = _history.LoadLog().TrimEnd('\r', '\n');
            if (previous.Length == 0)
                return;

            LogsTextBox.Text = previous;
            _logChars = previous.Length;
            string separator = $"──────── Запуск {DateTime.Now:dd.MM.yyyy HH:mm} ────────";
            LogsTextBox.AppendText(Environment.NewLine + separator);
            _logChars += separator.Length + Environment.NewLine.Length;
            _pendingLogSeparator = separator + Environment.NewLine;
            LogsTextBox.ScrollToEnd();
        }

        private void SaveHistory()
        {
            // Только завершённые и прерванные: идущие загрузки сохранятся, когда закончатся (или при закрытии)
            if (!_closing)
                _history.SaveHistory(_queue.Items.Where(i => !i.IsActive));
        }

        private static string DefaultDownloadsFolder()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(profile)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                : Path.Combine(profile, "Downloads");
        }

        // ===================== Ссылки и форматы =====================

        private void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshFormats();

        private void PlaylistItems_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded)
                RefreshFormats();
        }

        private void WholePlaylist_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                RefreshFormats();
        }

        private void HelpClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not string key)
                return;

            HelpText.Text = key switch
            {
                "items" =>
                    "Какие видео плейлиста скачать.\n\n" +
                    "Через запятую — отдельные номера, через дефис — диапазон. Пример: 1, 3, 5, 7-10 скачает видео 1, 3, 5, 7, 8, 9 и 10.\n\n" +
                    "Пусто — весь плейлист. Если номера указаны, плейлист скачается с выбранными видео даже без галочки «Весь плейлист»: достаточно вставить ссылку на плейлист или на видео из него.\n\n" +
                    "На одиночные видео не влияет.",
                "parallel" =>
                    "Сколько ссылок из очереди скачивается одновременно.\n\n" +
                    "Например, при значении 2: пока качаются первые две ссылки, остальные ждут со статусом «В очереди» и запускаются сами, когда освобождается место.\n\n" +
                    "Видео внутри одного плейлиста скачиваются по очереди.",
                "account" =>
                    "Зачем входить: иногда YouTube просит подтвердить, что вы не бот, и не даёт скачивать. Вход в аккаунт это решает.\n\n" +
                    "🔒 Это безопасно:\n" +
                    "✓ Пароль вы вводите на официальной странице Google — программа его не видит и не сохраняет.\n" +
                    "✓ Сохраняются только данные входа (куки) YouTube — в зашифрованном виде и только на этом компьютере.\n" +
                    "✓ Куки никуда не отправляются: ни разработчику, ни третьим лицам. Программа общается только с YouTube — так же, как ваш браузер.\n" +
                    "✓ Расшифровать их можно только под вашей учётной записью Windows: копия файла на другом компьютере бесполезна.\n" +
                    "✓ Кнопка «Выйти» полностью удаляет их с компьютера.\n\n" +
                    "Окно входа — встроенный браузер программы, ваши Chrome, Edge и другие браузеры оно не трогает.",
                "audio" =>
                    "Некоторые видео на YouTube озвучены на нескольких языках (автоперевод).\n\n" +
                    "«Оригинальная» — дорожка, на которой видео записал автор. Она выбрана по умолчанию.\n\n" +
                    "Если выбрать другой язык, скачается видео с этой озвучкой. Если у какого-то видео нужного языка нет, скачается оригинальная дорожка.",
                _ => string.Empty
            };

            HelpPopup.PlacementTarget = (FrameworkElement)sender;
            HelpPopup.IsOpen = true;
        }

        /// <summary>
        /// Перестраивает список качества. Форматы предыдущей ссылки убираются сразу, а не через задержку —
        /// иначе можно успеть нажать «Скачать» с чужим ID формата.
        /// </summary>
        private async void RefreshFormats()
        {
            _formatsCts?.Cancel();
            _formatsCts?.Dispose();
            _formatsCts = new CancellationTokenSource();
            var token = _formatsCts.Token;

            SetQualityOptions(null);
            SetAudioTracks(null);
            _formatsUrl = null;

            if (UrlTextBox.Text.Length > MaxUrlTextChars)
                return;

            var urls = UrlInputParser.Parse(UrlTextBox.Text, out _);
            if (urls.Count != 1 || !_downloader.IsAvailable)
                return;

            string url = urls[0];
            bool isPlaylist = _urlClassifier.IsPlaylistPage(url)
                              || ((WholePlaylistCheckBox.IsChecked == true || PlaylistItemsTextBox.Text.Trim().Length > 0)
                                  && _urlClassifier.HasPlaylistParameter(url));
            if (isPlaylist)
                return;   // для плейлиста работают только пресеты

            try
            {
                await Task.Delay(700, token);
                _logger.Info("Получаю список форматов…");

                var info = await _downloader.GetMediaInfoAsync(url, token);
                if (token.IsCancellationRequested || _closing)
                    return;

                if (info.IsPlaylist)
                {
                    // Канал или плейлист, который по ссылке не распознать: конкретные форматы первого видео тут не к месту
                    _logger.Info($"«{info.Title ?? url}» — это плейлист или канал. Для него доступны только пресеты качества.");
                    return;
                }

                SetQualityOptions(info.Formats.Select(QualityOption.FromFormat).ToList());
                SetAudioTracks(info.AudioTracks);
                _formatsUrl = url;
                string title = string.IsNullOrWhiteSpace(info.Title) ? url : $"«{info.Title}»";
                _logger.Info(info.Formats.Count > 0
                    ? $"{title}: найдено форматов — {info.Formats.Count}. Они в конце списка «Качество»."
                    : $"{title}: список форматов пуст, используйте пресеты.");
                if (info.AudioTracks is { Count: > 1 } tracks)
                    _logger.Info($"У видео {tracks.Count} аудиодорожки ({string.Join(", ", tracks.Select(t => t.Title))}). Выбрать можно в списке «Аудио».");
            }
            catch (OperationCanceledException)
            {
                // ссылка изменилась — нормальная ситуация
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !_closing)
                    _logger.Warn($"Не удалось получить форматы: {ex.Message}. Можно попробовать скачать с пресетом.");
            }
        }

        /// <summary>Пресеты + (опционально) форматы конкретного видео. Выбранный пресет сохраняется.</summary>
        private void SetQualityOptions(IReadOnlyList<QualityOption>? formats, QualityOption? select = null)
        {
            var current = select ?? FormatsComboBox.SelectedItem as QualityOption;

            // Список уже состоит только из пресетов — не пересоздаём его на каждое нажатие клавиши
            bool presetsOnly = FormatsComboBox.ItemsSource is List<QualityOption> shown && shown.Count == QualityOption.Presets.Count;
            if (formats == null && presetsOnly && select == null)
                return;

            var options = new List<QualityOption>(QualityOption.Presets);
            if (formats != null)
                options.AddRange(formats);

            FormatsComboBox.ItemsSource = options;
            FormatsComboBox.SelectedItem = options.FirstOrDefault(o => o.Key == current?.Key && o.IsPreset)
                                           ?? QualityOption.FindPreset(_settings.QualityKey)
                                           ?? QualityOption.Default;
        }

        /// <summary>Показывает список аудиодорожек, если у видео их несколько; иначе прячет его.</summary>
        private void SetAudioTracks(IReadOnlyList<AudioTrack>? tracks)
        {
            if (tracks is not { Count: > 1 })
            {
                AudioComboBox.ItemsSource = null;
                AudioPanel.Visibility = Visibility.Collapsed;
                return;
            }

            AudioComboBox.ItemsSource = tracks;
            AudioComboBox.SelectedIndex = 0;   // «Оригинальная»
            AudioPanel.Visibility = Visibility.Visible;
        }

        // ===================== Загрузка =====================

        private void DownloadClick(object sender, RoutedEventArgs e)
        {
            if (_closing || _isUpdating)
                return;

            if (!_downloader.IsAvailable)
            {
                _logger.Error($"Не найден {_downloader.ExePath}. Положите yt-dlp.exe рядом с программой.");
                return;
            }

            if (UrlTextBox.Text.Length > MaxUrlTextChars)
            {
                _logger.Error("Слишком много текста в поле ссылок. Вставьте только ссылки.");
                return;
            }

            var urls = UrlInputParser.Parse(UrlTextBox.Text, out var invalid);
            foreach (var bad in invalid.Take(10))
                _logger.Warn($"Пропущено, это не ссылка: {Shorten(bad)}");
            if (invalid.Count > 10)
                _logger.Warn($"…и ещё {invalid.Count - 10} строк(и), не похожих на ссылки.");

            if (urls.Count == 0)
            {
                _logger.Error("Вставьте хотя бы одну ссылку.");
                return;
            }

            if (!DestinationValidator.TryPrepare(PathTextBox.Text, out string destination, out string? pathError, out string? pathWarning))
            {
                _logger.Error(pathError!);
                return;
            }
            if (pathWarning != null)
                _logger.Warn(pathWarning);

            if (!PlaylistItemsParser.TryNormalize(PlaylistItemsTextBox.Text, out string? playlistItems, out string? itemsError))
            {
                _logger.Error("Поле «Элементы»: " + itemsError);
                return;
            }

            // Указанные номера важнее галочки: она включает весь плейлист, а номера выбирают из него конкретные видео
            bool wholePlaylist = WholePlaylistCheckBox.IsChecked == true || playlistItems != null;

            var quality = FormatsComboBox.SelectedItem as QualityOption ?? QualityOption.Default;
            bool singlePlaylistLink = _urlClassifier.IsPlaylistPage(urls[0])
                                      || (wholePlaylist && _urlClassifier.HasPlaylistParameter(urls[0]));
            // Конкретный формат относится только к тому видео, для которого он получен
            if (!quality.IsPreset && (urls.Count > 1 || singlePlaylistLink || _formatsUrl != urls[0]))
            {
                _logger.Warn("Выбранный конкретный формат относится к другому видео — использую «Лучшее качество».");
                quality = QualityOption.Default;
            }

            if (urls.Count > _queue.FreeSlots)
            {
                _logger.Error($"В очереди может быть не больше {DownloadQueue.MaxItems} активных загрузок. " +
                              $"Сейчас свободно мест: {_queue.FreeSlots}, а ссылок: {urls.Count}.");
                return;
            }

            int added = 0, duplicates = 0;
            foreach (var url in urls)
            {
                // Дорожка относится к видео, для которого получены форматы; остальным — оригинальная
                string? audioLanguage = url == _formatsUrl ? (AudioComboBox.SelectedItem as AudioTrack)?.Language : null;
                var request = new DownloadRequest(url, destination, quality, wholePlaylist, playlistItems, audioLanguage);
                if (_queue.IsDuplicate(request))
                {
                    duplicates++;
                    continue;
                }
                _queue.Enqueue(request);
                added++;
            }

            if (duplicates > 0)
                _logger.Warn($"Уже в очереди, пропущено: {duplicates}.");
            if (added > 1)
                _logger.Info($"Добавлено в очередь: {added}");
            if (playlistItems != null)
                _logger.Info($"Выбраны видео плейлиста: {playlistItems}");

            if (quality.IsPreset)
                _settings.QualityKey = quality.Key;
            _settings.LastPath = destination;
            PathTextBox.Text = destination;

            // Поле освобождается — можно сразу добавлять следующие ссылки
            UrlTextBox.Clear();
            UrlTextBox.Focus();
        }

        private void ItemButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not DownloadItem item)
                return;

            if (item.IsActive)
                _queue.Cancel(item);
            else
                _queue.Remove(item);
        }

        private void CancelAllClick(object sender, RoutedEventArgs e) => _queue.CancelAll();

        private void ClearFinishedClick(object sender, RoutedEventArgs e) => _queue.ClearFinished();

        private void ParallelComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ParallelComboBox.SelectedItem is int n && _queue != null)
            {
                _queue.MaxParallel = n;
                _settings.MaxParallel = n;
            }
        }

        private async void UpdateClick(object sender, RoutedEventArgs e)
        {
            if (_queue.HasActive || _isUpdating || _closing)
                return;

            _isUpdating = true;
            UpdateUiState();
            _logger.Info("Обновление yt-dlp…");
            try
            {
                int code = await _downloader.UpdateAsync(line => _logger.Info(line), CancellationToken.None);
                if (code == 0)
                    _logger.Info("yt-dlp обновлён (или уже был последней версии).");
                else
                    _logger.Error($"Не удалось обновить yt-dlp (код {code}). Если программа лежит в Program Files, " +
                                  "у неё может не быть прав на замену файла — перенесите её в другую папку.");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка обновления: " + ex.Message);
            }
            finally
            {
                _isUpdating = false;
                if (!_closing)
                    UpdateUiState();
            }
        }

        private void FileButtonClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Выберите папку загрузки"
            };
            try
            {
                string current = Environment.ExpandEnvironmentVariables(PathTextBox.Text.Trim().Trim('"'));
                if (Path.IsPathFullyQualified(current) && Directory.Exists(current))
                    dlg.InitialDirectory = current;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
                // некорректный путь в поле — просто открываем диалог без начальной папки
            }

            if (dlg.ShowDialog(this) == true)
                PathTextBox.Text = dlg.FolderName;
        }

        private void OpenFolderClick(object sender, RoutedEventArgs e)
        {
            string path = Environment.ExpandEnvironmentVariables(PathTextBox.Text.Trim().Trim('"'));
            bool exists;
            try
            {
                exists = Path.IsPathFullyQualified(path) && Directory.Exists(path);
            }
            catch (ArgumentException)
            {
                exists = false;
            }

            if (!exists)
            {
                _logger.Warn($"Папка «{path}» не существует.");
                return;
            }

            try
            {
                // Полный путь к explorer.exe: не запускаем случайный explorer.exe из текущей папки или PATH
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { Path.GetFullPath(path) } })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                _logger.Error("Не удалось открыть папку: " + ex.Message);
            }
        }

        // ===================== Вход в YouTube =====================

        private void SignInClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var window = new LoginWindow(_cookies) { Owner = this };
                if (window.ShowDialog() == true)
                    _logger.Info("🔒 Вход в YouTube выполнен. Данные входа сохранены в зашифрованном виде только на этом компьютере " +
                                 "и никуда не отправляются. Пароль программе не известен.");
            }
            catch (Exception ex)
            {
                _logger.Error("Не удалось открыть окно входа: " + ex.Message);
            }
            UpdateAccountState();
        }

        private void SignOutClick(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(this, "Выйти из аккаунта YouTube?\n\nСохранённые данные входа (куки) будут полностью удалены с этого компьютера. " +
                                               "Они никогда никуда не отправлялись — хранились только у вас.",
                "Video Downloader", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;

            _cookies.SignOut();
            _logger.Info("Вы вышли из аккаунта YouTube, данные входа удалены.");
            UpdateAccountState();
        }

        private void UpdateAccountState()
        {
            bool signedIn = _cookies.IsSignedIn;
            AccountStatusText.Text = signedIn ? "✓ вход выполнен" : "вход не выполнен";
            AccountSafetyText.Text = signedIn
                ? "🔒 Данные входа зашифрованы и хранятся только на вашем ПК — никуда не отправляются"
                : "🔒 Пароль не виден программе · данные входа хранятся только на вашем ПК";
            AccountStatusText.Foreground = (System.Windows.Media.Brush)FindResource(signedIn ? "TextPrimaryBrush" : "TextSecondaryBrush");
            SignInButton.Content = signedIn ? "Войти заново" : "Войти в YouTube";
            SignOutButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        }

        // ===================== Состояние UI =====================

        private void UpdateUiState()
        {
            if (_closing)
                return;

            bool active = _queue.HasActive;
            DownloadButton.IsEnabled = _downloader.IsAvailable && !_isUpdating;
            CancelAllButton.IsEnabled = active;
            ClearButton.IsEnabled = _queue.HasFinished;
            UpdateButton.IsEnabled = _downloader.IsAvailable && !active && !_isUpdating;
            EmptyQueueHint.Visibility = _queue.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            int running = _queue.RunningCount;
            int queued = _queue.QueuedCount;
            Title = running + queued == 0
                ? "Video Downloader"
                : $"Video Downloader — загружается: {running}, в очереди: {queued}";
        }

        private void FlushLog()
        {
            string? text = _logger.Drain();
            if (text == null)
                return;

            // В файл — сразу, чтобы лог не потерялся даже при аварийном закрытии
            _history.AppendLog(_pendingLogSeparator + text + Environment.NewLine);
            _pendingLogSeparator = null;

            if (_logChars > MaxLogChars)
            {
                // Держим лог ограниченного размера, иначе на длинных плейлистах TextBox начинает тормозить
                string current = LogsTextBox.Text;
                int cut = current.IndexOf('\n', current.Length - MaxLogChars / 2);
                LogsTextBox.Text = cut >= 0 ? current[(cut + 1)..] : string.Empty;
                _logChars = LogsTextBox.Text.Length;
            }

            if (_logChars > 0)
                text = Environment.NewLine + text;

            LogsTextBox.AppendText(text);
            _logChars += text.Length;
            LogsTextBox.ScrollToEnd();
        }

        private bool IsFfmpegAvailable()
        {
            if (FindBundledFfmpeg() != null)
                return true;

            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                          .Any(dir =>
                          {
                              try { return File.Exists(Path.Combine(dir.Trim('"'), "ffmpeg.exe")); }
                              catch (ArgumentException) { return false; }
                          });
        }

        /// <summary>
        /// ffmpeg, который поставляется вместе с программой: папка ffmpeg\ рядом с exe
        /// (или просто ffmpeg.exe рядом — на случай ручного копирования). Свой ffmpeg имеет приоритет над PATH,
        /// чтобы поведение не зависело от того, что установлено на конкретном компьютере.
        /// </summary>
        private static string? FindBundledFfmpeg()
        {
            foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "ffmpeg"), AppContext.BaseDirectory })
            {
                if (File.Exists(Path.Combine(dir, "ffmpeg.exe")))
                    return dir;   // yt-dlp в этой же папке найдёт и ffprobe.exe
            }
            return null;
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_isUpdating)
            {
                MessageBox.Show(this, "Идёт обновление yt-dlp. Дождитесь его завершения (обычно это несколько секунд), " +
                                      "иначе файл yt-dlp.exe может повредиться.",
                    "Video Downloader", MessageBoxButton.OK, MessageBoxImage.Information);
                e.Cancel = true;
                return;
            }

            if (_queue.HasActive)
            {
                var answer = MessageBox.Show(this,
                    "Загрузки ещё идут. Прервать их и выйти?",
                    "Video Downloader", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            _closing = true;
            // Отмена синхронно убивает процессы yt-dlp и ffmpeg и запрещает запуск новых
            _queue.Shutdown();
            _formatsCts?.Cancel();
            _logTimer.Stop();
            FlushLog();   // последние строки лога, которые ещё не попали в файл
            // Прерванные при закрытии загрузки попадут в историю как «Отменено»
            _history.SaveHistory(_queue.Items);

            _settings.LastPath = PathTextBox.Text.Trim();
            _settings.WholePlaylist = WholePlaylistCheckBox.IsChecked == true;
            if (FormatsComboBox.SelectedItem is QualityOption { IsPreset: true } q)
                _settings.QualityKey = q.Key;
            _settings.Save();

            base.OnClosing(e);
        }

        private static string Shorten(string s, int max = 80) => s.Length <= max ? s : s[..max] + "…";
    }
}
