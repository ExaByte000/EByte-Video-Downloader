using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        private const int MaxUrlTextChars = 1_000_000;
        private const int MaxNotices = 4;

        private readonly IVideoDownloader _downloader;
        private readonly IUrlClassifier _urlClassifier;
        private readonly IFileService _fileService;
        private readonly ISettingsService _settings;
        private readonly FileLogger _logger;
        private readonly DownloadQueue _queue;
        private readonly HistoryStore _history = new();
        private readonly CookieStore _cookies = new();
        private readonly ObservableCollection<Notice> _notices = new();

        private CancellationTokenSource? _formatsCts;
        private bool _isUpdating;
        private bool _closing;
        /// <summary>Ссылка, которой принадлежат форматы и аудиодорожки, которые сейчас в списках.</summary>
        private string? _formatsUrl;

        public MainWindow()
        {
            InitializeComponent();

            _logger = new FileLogger(AppPaths.LogsFolder);
            _fileService = new FileService();
            _settings = new SettingsService();
            _urlClassifier = new UrlClassifier();

            string exePath = Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
            string denoPath = Path.Combine(AppContext.BaseDirectory, "deno", "deno.exe");
            _downloader = new YtDlpVideoDownloader(exePath, FindBundledFfmpeg(), _fileService, _urlClassifier, _cookies, denoPath);

            _queue = new DownloadQueue(_downloader, _logger);
            _queue.ItemFinished += OnItemFinished;
            // История восстанавливается до подписки на изменения, чтобы не перезаписывать файл при загрузке
            _queue.AddHistory(_history.LoadHistory());
            _queue.Changed += (_, _) =>
            {
                UpdateUiState();
                SaveHistory();
            };
            QueueList.ItemsSource = _queue.Items;
            NoticesHost.ItemsSource = _notices;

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
                Warn(_settings.LoadWarning);

            if (!_downloader.IsAvailable)
                ShowErrorDialog("Не найден yt-dlp.exe",
                    "Без него программа не может скачивать. Скопируйте программу заново вместе с файлом yt-dlp.exe.",
                    $"Не найден {_downloader.ExePath}");

            if (!IsFfmpegAvailable())
                Warn("Не найдена папка «ffmpeg». Видео в высоком качестве и MP3 могут не скачаться — скопируйте программу заново целиком.", log: true);

            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "deno", "deno.exe")))
                Warn("Не найдена папка «deno». YouTube может отдавать только превью вместо видео — скопируйте программу заново целиком.", log: true);

            // Убираем остатки предыдущих запусков (например, после аварийного закрытия)
            _ = Task.Run(_fileService.CleanupStaleTempFolders);

            UrlTextBox.Focus();
            if (_queue.Items.Count > 0)
                QueueList.ScrollIntoView(_queue.Items[^1]);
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

        // ===================== Уведомления =====================

        /// <summary>Сообщение «для сведения»: зелёная карточка, исчезает через несколько секунд.</summary>
        private void Info(string text, int seconds = 5)
        {
            _logger.Info(text);
            ShowNotice(new Notice(NoticeLevel.Info, text), TimeSpan.FromSeconds(seconds));
        }

        /// <summary>Предупреждение: жёлтая карточка, исчезает через 10 секунд.</summary>
        private void Warn(string text, bool log = false)
        {
            _logger.Warn(text);
            ShowNotice(new Notice(NoticeLevel.Warning, text, log), TimeSpan.FromSeconds(10));
        }

        /// <summary>Ошибка, не требующая окна: красная карточка, висит, пока не закроют.</summary>
        private void ErrorNotice(string text)
        {
            _logger.Error(text);
            ShowNotice(new Notice(NoticeLevel.Error, text, showLogLink: true), null);
        }

        /// <summary>Серьёзная ошибка: отдельное окошко с описанием и кнопкой «Открыть лог».</summary>
        private void ShowErrorDialog(string title, string message, string? logDetails = null)
        {
            _logger.Error($"{title}: {message}" + (logDetails != null ? $" ({logDetails})" : string.Empty));
            _logger.Flush();
            NoticeDialog.ShowError(this, title, message, OpenLog);
        }

        private void ShowNotice(Notice notice, TimeSpan? autoHide)
        {
            if (_closing)
                return;

            // Не дублируем одинаковые карточки — обновляем существующую
            var same = _notices.FirstOrDefault(n => n.Level == notice.Level && n.Text == notice.Text);
            if (same != null)
                _notices.Remove(same);

            _notices.Add(notice);
            while (_notices.Count > MaxNotices)
                _notices.RemoveAt(0);

            if (autoHide is TimeSpan delay)
            {
                var timer = new DispatcherTimer { Interval = delay };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    _notices.Remove(notice);
                };
                timer.Start();
            }
        }

        private void DismissNoticeClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Notice notice)
                _notices.Remove(notice);
        }

        /// <summary>Итог загрузки: зелёная карточка «Готово» или красная с ошибкой.</summary>
        private void OnItemFinished(object? sender, DownloadItem item)
        {
            switch (item.Status)
            {
                case DownloadStatus.Completed:
                    Info($"Готово: {Shorten(item.DisplayTitle, 70)}", seconds: 6);
                    break;
                case DownloadStatus.CompletedWithErrors:
                    Warn($"Скачано, но часть видео не удалась ({item.ErrorCount}): {Shorten(item.DisplayTitle, 60)}", log: true);
                    break;
                case DownloadStatus.Failed:
                    ErrorNotice($"Не удалось скачать «{Shorten(item.DisplayTitle, 50)}»: {item.LastError}");
                    break;
            }
        }

        // ===================== Статус ссылки (под полем ссылок) =====================

        private void SetLinkStatus(string? text, bool busy = false)
        {
            if (string.IsNullOrEmpty(text))
            {
                LinkStatusPanel.Visibility = Visibility.Collapsed;
                return;
            }

            LinkStatusText.Text = text;
            LinkStatusText.ToolTip = text;
            LinkStatusSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            LinkStatusPanel.Visibility = Visibility.Visible;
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
            SetLinkStatus(null);

            if (UrlTextBox.Text.Length > MaxUrlTextChars)
            {
                SetLinkStatus("Слишком много текста — вставьте только ссылки");
                return;
            }

            var urls = UrlInputParser.Parse(UrlTextBox.Text, out var invalid);
            if (urls.Count == 0)
            {
                if (invalid.Count > 0)
                    SetLinkStatus("Это не похоже на ссылку");
                return;
            }

            if (urls.Count > 1)
            {
                SetLinkStatus($"Ссылок: {urls.Count}. Для нескольких ссылок доступны пресеты качества" +
                              (invalid.Count > 0 ? $" · не похоже на ссылку: {invalid.Count}" : string.Empty));
                return;
            }

            if (!_downloader.IsAvailable)
                return;

            string url = urls[0];
            bool isPlaylist = _urlClassifier.IsPlaylistPage(url)
                              || ((WholePlaylistCheckBox.IsChecked == true || PlaylistItemsTextBox.Text.Trim().Length > 0)
                                  && _urlClassifier.HasPlaylistParameter(url));
            if (isPlaylist)
            {
                SetLinkStatus("Плейлист — доступны пресеты качества");
                return;
            }

            try
            {
                SetLinkStatus("Получаю список форматов… Можно не ждать и сразу нажать «Скачать»", busy: true);
                await Task.Delay(700, token);
                _logger.Info($"Получаю список форматов: {url}");

                var info = await _downloader.GetMediaInfoAsync(url, token);
                if (token.IsCancellationRequested || _closing)
                    return;

                if (info.IsPlaylist)
                {
                    SetLinkStatus($"«{Shorten(info.Title ?? url, 60)}» — плейлист или канал, доступны пресеты качества");
                    return;
                }

                SetQualityOptions(info.Formats.Select(QualityOption.FromFormat).ToList());
                SetAudioTracks(info.AudioTracks);
                _formatsUrl = url;

                string title = string.IsNullOrWhiteSpace(info.Title) ? "Видео" : $"«{Shorten(info.Title, 55)}»";
                string audio = info.AudioTracks is { Count: > 1 } tracks ? $" · аудиодорожек: {tracks.Count}" : string.Empty;
                SetLinkStatus(info.Formats.Count > 0
                    ? $"✓ {title} · форматов: {info.Formats.Count} (в конце списка «Качество»){audio}"
                    : $"{title} · отдельных форматов нет, используйте пресеты");
                _logger.Info($"{title}: форматов {info.Formats.Count}{audio}");
            }
            catch (OperationCanceledException)
            {
                // ссылка изменилась — нормальная ситуация
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || _closing)
                    return;
                // Не ошибка загрузки — просто не удалось показать конкретные форматы. Пресеты работают.
                _logger.Warn($"Не удалось получить форматы для {url}: {ex.Message}");
                SetLinkStatus("Список форматов не получен — можно скачать с пресетом. " + Shorten(ex.Message, 140));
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
                ShowErrorDialog("Не найден yt-dlp.exe",
                    "Без него программа не может скачивать. Скопируйте программу заново вместе с файлом yt-dlp.exe.",
                    $"Не найден {_downloader.ExePath}");
                return;
            }

            if (UrlTextBox.Text.Length > MaxUrlTextChars)
            {
                Warn("Слишком много текста в поле ссылок. Вставьте только ссылки.");
                return;
            }

            var urls = UrlInputParser.Parse(UrlTextBox.Text, out var invalid);
            if (urls.Count == 0)
            {
                Warn(invalid.Count > 0 ? "В поле нет ни одной ссылки — проверьте, что скопировали адрес видео целиком." : "Вставьте хотя бы одну ссылку.");
                UrlTextBox.Focus();
                return;
            }

            if (!DestinationValidator.TryPrepare(PathTextBox.Text, out string destination, out string? pathError, out string? pathWarning))
            {
                Warn("Папка для сохранения: " + pathError);
                PathTextBox.Focus();
                return;
            }

            if (!PlaylistItemsParser.TryNormalize(PlaylistItemsTextBox.Text, out string? playlistItems, out string? itemsError))
            {
                Warn("Поле «Элементы»: " + itemsError);
                PlaylistItemsTextBox.Focus();
                return;
            }

            if (urls.Count > _queue.FreeSlots)
            {
                Warn($"В очереди может быть не больше {DownloadQueue.MaxItems} загрузок. Свободно мест: {_queue.FreeSlots}, а ссылок: {urls.Count}.");
                return;
            }

            // Указанные номера важнее галочки: она включает весь плейлист, а номера выбирают из него конкретные видео
            bool wholePlaylist = WholePlaylistCheckBox.IsChecked == true || playlistItems != null;

            var quality = FormatsComboBox.SelectedItem as QualityOption ?? QualityOption.Default;
            bool singlePlaylistLink = _urlClassifier.IsPlaylistPage(urls[0])
                                      || (wholePlaylist && _urlClassifier.HasPlaylistParameter(urls[0]));
            // Конкретный формат относится только к тому видео, для которого он получен
            if (!quality.IsPreset && (urls.Count > 1 || singlePlaylistLink || _formatsUrl != urls[0]))
                quality = QualityOption.Default;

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

            // Короткая сводка — одной карточкой, а не потоком сообщений
            var parts = new List<string>();
            if (added > 0)
                parts.Add(added == 1 ? "Добавлено в очередь" : $"Добавлено в очередь: {added}");
            if (duplicates > 0)
                parts.Add($"уже в очереди: {duplicates}");
            if (invalid.Count > 0)
                parts.Add($"пропущено строк, не похожих на ссылку: {invalid.Count}");
            if (pathWarning != null)
                parts.Add(pathWarning);

            string summary = string.Join(" · ", parts);
            if (invalid.Count > 0 || pathWarning != null || added == 0)
                Warn(summary);
            else if (added > 1)
                Info(summary, seconds: 3);
            foreach (var bad in invalid.Take(20))
                _logger.Warn("Пропущено, это не ссылка: " + Shorten(bad));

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

        // ===================== Меню «⋯» =====================

        private void MoreClick(object sender, RoutedEventArgs e)
        {
            bool active = _queue.HasActive;
            CancelAllMenuItem.IsEnabled = active;
            ClearMenuItem.IsEnabled = _queue.HasFinished;
            UpdateMenuItem.IsEnabled = _downloader.IsAvailable && !active && !_isUpdating;
            UpdateMenuItem.Header = _isUpdating ? "Обновление yt-dlp…" : active ? "Обновить yt-dlp (после загрузок)" : "Обновить yt-dlp";

            MoreMenu.PlacementTarget = MoreButton;
            MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            MoreMenu.IsOpen = true;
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
            var progress = new Notice(NoticeLevel.Info, "Обновляю yt-dlp…");
            ShowNotice(progress, null);
            try
            {
                int code = await _downloader.UpdateAsync(line => _logger.Info(line), CancellationToken.None);
                _notices.Remove(progress);
                if (code == 0)
                    Info("yt-dlp обновлён (или уже последней версии).");
                else
                    ShowErrorDialog("Не удалось обновить yt-dlp",
                        "Проверьте подключение к интернету. Если программа лежит в Program Files, у неё может не быть прав " +
                        "на замену файла — перенесите её в другую папку.", $"код выхода {code}");
            }
            catch (Exception ex)
            {
                _notices.Remove(progress);
                ShowErrorDialog("Не удалось обновить yt-dlp", ex.Message);
            }
            finally
            {
                _isUpdating = false;
                if (!_closing)
                    UpdateUiState();
            }
        }

        // ===================== Папки и лог =====================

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
                Warn($"Папка «{Shorten(path, 60)}» пока не существует — она появится после первой загрузки.");
                return;
            }
            OpenInExplorer(Path.GetFullPath(path), selectFile: false);
        }

        private void OpenLogClick(object sender, RoutedEventArgs e) => OpenLog();

        private void OpenLogFolderClick(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(_logger.Folder);
            OpenInExplorer(_logger.Folder, selectFile: false);
        }

        /// <summary>Открывает log.txt в Блокноте (или в программе, назначенной для .txt).</summary>
        private void OpenLog()
        {
            _logger.Flush();
            if (!File.Exists(_logger.FilePath))
            {
                Info("Лог пока пуст.");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(_logger.FilePath) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Нет программы для .txt — показываем файл в Проводнике
                OpenInExplorer(_logger.FilePath, selectFile: true);
            }
        }

        private void OpenInExplorer(string path, bool selectFile)
        {
            try
            {
                // Полный путь к explorer.exe: не запускаем случайный explorer.exe из текущей папки или PATH
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                var psi = new ProcessStartInfo(explorer);
                if (selectFile)
                    psi.ArgumentList.Add("/select," + path);
                else
                    psi.ArgumentList.Add(path);
                Process.Start(psi)?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Warn("Не удалось открыть Проводник: " + ex.Message);
            }
        }

        // ===================== Вход в YouTube =====================

        private void SignInClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var window = new LoginWindow(_cookies) { Owner = this };
                if (window.ShowDialog() == true)
                    Info("🔒 Вход выполнен. Данные входа зашифрованы и хранятся только на этом компьютере — никуда не отправляются.", seconds: 8);
            }
            catch (Exception ex)
            {
                ShowErrorDialog("Не удалось открыть окно входа", ex.Message);
            }
            UpdateAccountState();
        }

        private void SignOutClick(object sender, RoutedEventArgs e)
        {
            bool confirmed = NoticeDialog.Confirm(this, DialogKind.Question,
                "Выйти из аккаунта YouTube?",
                "Сохранённые данные входа будут полностью удалены с этого компьютера. Войти снова можно в любой момент.",
                confirmText: "Выйти",
                note: "🔒 Данные входа никогда никуда не отправлялись — они хранились только у вас.");
            if (!confirmed)
                return;

            _cookies.SignOut();
            Info("Вы вышли из аккаунта YouTube, данные входа удалены с компьютера.");
            UpdateAccountState();
        }

        private void UpdateAccountState()
        {
            bool signedIn = _cookies.IsSignedIn;
            AccountStatusText.Text = signedIn ? "✓ вход выполнен" : "вход не выполнен";
            AccountStatusText.Foreground = (System.Windows.Media.Brush)FindResource(signedIn ? "TextPrimaryBrush" : "TextSecondaryBrush");
            AccountSafetyText.Text = signedIn
                ? "🔒 данные зашифрованы и только на вашем ПК"
                : "🔒 пароль не виден программе, данные только на вашем ПК";
            SignInButton.Content = signedIn ? "Войти заново" : "Войти";
            SignOutButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        }

        // ===================== Состояние UI =====================

        private void UpdateUiState()
        {
            if (_closing)
                return;

            DownloadButton.IsEnabled = _downloader.IsAvailable && !_isUpdating;
            EmptyQueueHint.Visibility = _queue.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            int running = _queue.RunningCount;
            int queued = _queue.QueuedCount;
            Title = running + queued == 0
                ? "Video Downloader"
                : $"Video Downloader — загружается: {running}, в очереди: {queued}";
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
                NoticeDialog.Show(this, DialogKind.Info,
                    "Идёт обновление yt-dlp",
                    "Дождитесь его завершения — обычно это несколько секунд. Если закрыть программу сейчас, файл yt-dlp.exe может повредиться.");
                e.Cancel = true;
                return;
            }

            if (_queue.HasActive)
            {
                int running = _queue.RunningCount;
                int queued = _queue.QueuedCount;
                string what = running > 0 && queued > 0 ? $"Загружается: {running}, ждут в очереди: {queued}."
                            : running > 0 ? $"Сейчас загружается: {running}."
                            : $"В очереди ждут: {queued}.";
                bool exit = NoticeDialog.Confirm(this, DialogKind.Warning,
                    "Загрузки ещё не закончены",
                    what + " Если выйти сейчас, они будут прерваны, а недокачанные файлы удалены.",
                    confirmText: "Прервать и выйти",
                    cancelText: "Продолжить загрузку",
                    note: "Прерванные загрузки останутся в списке со статусом «Отменено» — их можно будет скачать заново.");
                if (!exit)
                {
                    e.Cancel = true;
                    return;
                }
            }

            _closing = true;
            // Отмена синхронно убивает процессы yt-dlp и ffmpeg и запрещает запуск новых
            _queue.Shutdown();
            _formatsCts?.Cancel();
            // Прерванные при закрытии загрузки попадут в историю как «Отменено»
            _history.SaveHistory(_queue.Items);

            _settings.LastPath = PathTextBox.Text.Trim();
            _settings.WholePlaylist = WholePlaylistCheckBox.IsChecked == true;
            if (FormatsComboBox.SelectedItem is QualityOption { IsPreset: true } q)
                _settings.QualityKey = q.Key;
            _settings.Save();

            _logger.Dispose();   // дописывает последние строки в файл
            base.OnClosing(e);
        }

        private static string Shorten(string s, int max = 80) => s.Length <= max ? s : s[..max] + "…";
    }
}
