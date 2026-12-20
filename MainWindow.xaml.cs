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
        private static readonly Regex PlaylistItemsRx = new(@"^[\d\s,:\-]+$", RegexOptions.Compiled);

        private readonly IVideoDownloader _downloader;
        private readonly IUrlClassifier _urlClassifier;
        private readonly IFileService _fileService;
        private readonly ISettingsService _settings;
        private readonly BufferedLogger _logger = new();
        private readonly DownloadQueue _queue;
        private readonly DispatcherTimer _logTimer;

        private CancellationTokenSource? _formatsCts;
        private int _logChars;
        private bool _isUpdating;

        public MainWindow()
        {
            InitializeComponent();

            _fileService = new FileService();
            _settings = new SettingsService();
            _urlClassifier = new UrlClassifier();

            string exePath = Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
            string localFfmpeg = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            _downloader = new YtDlpVideoDownloader(exePath, File.Exists(localFfmpeg) ? localFfmpeg : null, _fileService, _urlClassifier);

            _queue = new DownloadQueue(_downloader, _logger);
            _queue.Changed += (_, _) => UpdateUiState();
            QueueList.ItemsSource = _queue.Items;

            // Лог сбрасывается в TextBox пачками — интерфейс не дёргается на каждую строку yt-dlp
            _logTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => FlushLog(), Dispatcher);

            // Настройки
            PathTextBox.Text = !string.IsNullOrWhiteSpace(_settings.LastPath)
                ? _settings.LastPath
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

            ParallelComboBox.ItemsSource = new[] { 1, 2, 3, 4 };
            ParallelComboBox.SelectedItem = Math.Clamp(_settings.MaxParallel, 1, 4);
            WholePlaylistCheckBox.IsChecked = _settings.WholePlaylist;
            SetQualityOptions(null, QualityOption.FindPreset(_settings.QualityKey) ?? QualityOption.Default);

            Loaded += OnLoaded;
            UpdateUiState();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_downloader.IsAvailable)
                _logger.Error($"Не найден {_downloader.ExePath}. Положите yt-dlp.exe рядом с программой.");

            if (!IsFfmpegAvailable())
                _logger.Warn("ffmpeg не найден (ни рядом с программой, ни в PATH). Без него не работает склейка видео со звуком " +
                             "в высоком качестве и конвертация в MP3. Положите ffmpeg.exe рядом с программой.");

            // Убираем остатки предыдущих запусков (например, после аварийного закрытия)
            _ = Task.Run(() => _fileService.CleanupStaleTempFolders(TimeSpan.FromHours(6)));

            _logTimer.Start();
            UrlTextBox.Focus();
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
            _formatsCts = new CancellationTokenSource();
            var token = _formatsCts.Token;

            SetQualityOptions(null);

            var urls = ParseUrls(UrlTextBox.Text, out _);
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
                if (token.IsCancellationRequested)
                    return;

                SetQualityOptions(info.Formats.Select(QualityOption.FromFormat).ToList());
                string title = string.IsNullOrWhiteSpace(info.Title) ? url : $"«{info.Title}»";
                _logger.Info(info.Formats.Count > 0
                    ? $"{title}: найдено форматов — {info.Formats.Count}. Они в конце списка «Качество»."
                    : $"{title}: список форматов пуст, используйте пресеты.");
            }
            catch (OperationCanceledException)
            {
                // ссылка изменилась — нормальная ситуация
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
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

        private static List<string> ParseUrls(string? text, out List<string> invalid)
        {
            var urls = new List<string>();
            invalid = new List<string>();

            foreach (var raw in (text ?? string.Empty).Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = raw.Trim();
                if (!candidate.Contains("://") && candidate.Contains('.'))
                    candidate = "https://" + candidate;   // «youtube.com/...» без схемы

                if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && uri.Host.Contains('.'))
                {
                    if (!urls.Contains(candidate))
                        urls.Add(candidate);
                }
                else
                {
                    invalid.Add(raw);
                }
            }

            return urls;
        }

        // ===================== Загрузка =====================

        private void DownloadClick(object sender, RoutedEventArgs e)
        {
            var urls = ParseUrls(UrlTextBox.Text, out var invalid);
            foreach (var bad in invalid)
                _logger.Warn($"Пропущено, это не ссылка: {bad}");

            if (urls.Count == 0)
            {
                _logger.Error("Вставьте хотя бы одну ссылку.");
                return;
            }

            string destination = PathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(destination))
            {
                _logger.Error("Выберите папку загрузки.");
                return;
            }

            try
            {
                destination = Path.GetFullPath(destination);
                Directory.CreateDirectory(destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _logger.Error($"Недоступна папка «{destination}»: {ex.Message}");
                return;
            }

            string? playlistItems = PlaylistItemsTextBox.Text.Trim();
            if (playlistItems.Length == 0)
            {
                playlistItems = null;
            }
            else if (!PlaylistItemsRx.IsMatch(playlistItems))
            {
                _logger.Error("Поле «Элементы»: только цифры, запятые и дефисы, например 1, 3, 5, 7-10.");
                return;
            }

            // Указанные номера важнее галочки: она включает весь плейлист, а номера выбирают из него конкретные видео
            bool wholePlaylist = WholePlaylistCheckBox.IsChecked == true || playlistItems != null;

            var quality = FormatsComboBox.SelectedItem as QualityOption ?? QualityOption.Default;
            bool singlePlaylistLink = _urlClassifier.IsPlaylistPage(urls[0])
                                      || (wholePlaylist && _urlClassifier.HasPlaylistParameter(urls[0]));
            if (!quality.IsPreset && (urls.Count > 1 || singlePlaylistLink))
                quality = QualityOption.Default;   // конкретный формат относится только к одному видео

            foreach (var url in urls)
                _queue.Enqueue(new DownloadRequest(url, destination, quality, wholePlaylist, playlistItems));

            if (urls.Count > 1)
                _logger.Info($"Добавлено в очередь: {urls.Count}");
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
            if (_queue.HasActive || _isUpdating)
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
                    _logger.Error($"Не удалось обновить yt-dlp (код {code}).");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка обновления: " + ex.Message);
            }
            finally
            {
                _isUpdating = false;
                UpdateUiState();
            }
        }

        private void FileButtonClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Выберите папку загрузки"
            };
            if (Directory.Exists(PathTextBox.Text))
                dlg.InitialDirectory = PathTextBox.Text;

            if (dlg.ShowDialog(this) == true)
                PathTextBox.Text = dlg.FolderName;
        }

        private void OpenFolderClick(object sender, RoutedEventArgs e)
        {
            string path = PathTextBox.Text.Trim();
            if (!Directory.Exists(path))
            {
                _logger.Warn($"Папка «{path}» не существует.");
                return;
            }
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } })?.Dispose();
        }

        // ===================== Состояние UI =====================

        private void UpdateUiState()
        {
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
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe")))
                return true;

            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                          .Any(dir =>
                          {
                              try { return File.Exists(Path.Combine(dir.Trim('"'), "ffmpeg.exe")); }
                              catch (ArgumentException) { return false; }
                          });
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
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
                // Отмена синхронно убивает процессы yt-dlp и ffmpeg
                _queue.CancelAll();
            }

            _formatsCts?.Cancel();
            _logTimer.Stop();

            _settings.LastPath = PathTextBox.Text.Trim();
            _settings.WholePlaylist = WholePlaylistCheckBox.IsChecked == true;
            if (FormatsComboBox.SelectedItem is QualityOption { IsPreset: true } q)
                _settings.QualityKey = q.Key;
            _settings.Save();

            base.OnClosing(e);
        }
    }
}
