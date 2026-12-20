using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using VideoDownlader.Services;
using VideoDownlader.Services.Logging;

namespace VideoDownlader
{
    public partial class MainWindow : Window
    {
        private readonly IVideoDownloader _downloader;
        private readonly IFileService _fileService;
        private readonly ISettingsService _settingsService;
        private readonly ILogger _logger;

        private CancellationTokenSource? _cts;
        private CancellationTokenSource? _formatsCts;
        private bool _isDownloading;

        public MainWindow()
        {
            InitializeComponent();

            _fileService = new FileService();
            _settingsService = new SettingsService();
            _logger = new ConsoleLogger(AppendLog);

            string exePath = System.IO.Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe");
            _downloader = new YtDlpVideoDownloader(exePath, _fileService);

            _downloader.OutputReceived += (_, s) => Dispatcher.Invoke(() => _logger.AppendOutput(s));
            _downloader.ErrorReceived += (_, s) => Dispatcher.Invoke(() => _logger.AppendError(s));

            if (!string.IsNullOrEmpty(_settingsService.LastPath))
                PathTextBox.Text = _settingsService.LastPath;

            Cancel.IsEnabled = false;
        }

        private async void UrlTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            _formatsCts?.Cancel();
            _formatsCts?.Dispose();
            _formatsCts = new CancellationTokenSource();

            var token = _formatsCts.Token;
            string url = UrlTextBox.Text?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(url))
            {
                FormatsComboBox.ItemsSource = null;
                FormatsComboBox.IsEnabled = false;
                return;
            }

            try
            {
                await Task.Delay(700, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await LoadFormatsAsync(url, token);
        }

        private async Task LoadFormatsAsync(string url, CancellationToken cancellationToken)
        {
            FormatsComboBox.IsEnabled = false;
            FormatsComboBox.ItemsSource = null;
            _logger.Append("Поиск доступных форматов. Подождите немного...");

            try
            {
                var formats = await _downloader.GetAvailableFormatsAsync(url, cancellationToken);

                if (formats == null || !formats.Any())
                {
                    _logger.Append("Форматы не найдены. Вы можете попробовать скачать видео без выбора формата, но нет гарантий что загрузка пройдет успешно, так как сервис, на которм хранится видео может запрашивать авторизацию для доступа к видео.");
                    return;
                }

                FormatsComboBox.ItemsSource = formats.ToList();
                FormatsComboBox.SelectedIndex = 0;
                FormatsComboBox.IsEnabled = true;
                _logger.Append($"Найдено {formats.Count()} форматов для загрузки");
            }
            catch (OperationCanceledException)
            {
                _logger.Append("Поиск форматов отменен.");
            }
            catch (Exception ex)
            {
                _logger.AppendError($"Не удалось получить форматы: {ex.Message}");
            }
        }

        private async void DownloadClick(object sender, RoutedEventArgs e)
        {
            if (_isDownloading)
                return;

            string url = UrlTextBox.Text?.Trim() ?? string.Empty;
            string destination = PathTextBox.Text?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(url))
            {
                _logger.AppendError("Пожалуйста, введите URL-адрес");
                return;
            }

            if (string.IsNullOrWhiteSpace(destination))
            {
                _logger.AppendError("Пожалуйста, выберите папку загрузки");
                return;
            }

            SetDownloadingState(true);
            _logger.Append("Загрузка началась...");

            _cts = new CancellationTokenSource();

            try
            {
                var selectedFormat = FormatsComboBox.SelectedItem as FormatInfo;
                // ИЗМЕНЕНИЕ: Используем новый метод BuildDownloadOptions
                var options = BuildDownloadOptions(selectedFormat);

                // НОВОЕ: Логирование выбранного формата
                _logger.Append($"Загрузка формата: {selectedFormat?.ToString() ?? "auto"}");
                if (selectedFormat != null)
                {
                    _logger.Append($"Format ID: {selectedFormat.FormatId}");
                }

                var result = await _downloader.DownloadAsync(url, destination, options, _cts.Token);

                if (result.Success)
                {
                    _logger.Append("Загрузка закончилась успешно.");
                }
                else
                {
                    _logger.AppendError(result.ErrorMessage ?? $"Ошибка загрузки. код ошибки: {result.ExitCode}");
                }
            }
            catch (OperationCanceledException)
            {
                _logger.Append("Загрузка отменена");
            }
            catch (Exception ex)
            {
                _logger.AppendError($"Неизвестная ошибка: {ex.Message}");
            }
            finally
            {
                SetDownloadingState(false);
                _cts?.Dispose();
                _cts = null;
            }
        }

        private DownloadOptions BuildDownloadOptions(FormatInfo? format)
        {
            if (format == null)
                return new DownloadOptions();

            // FormatId уже содержит правильный селектор (например "137+140" для комбинации)
            // или просто ID для готового формата
            string formatSelector = format.FormatId ?? string.Empty;

            // Если у нас есть финальный контейнер, указываем его
            string? mergeFormat = format.FinalContainer;

            return new DownloadOptions
            {
                SelectedFormatId = formatSelector,
                MergeOutputFormat = mergeFormat,
                RecodeVideo = false // обычно не нужна перекодировка
            };
        }

        private void FileButtonClick(object sender, RoutedEventArgs e)
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Выберите папку загрузки",
                SelectedPath = PathTextBox.Text
            };

            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                PathTextBox.Text = dlg.SelectedPath;
        }

        private void AppendLog(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            bool isProgressLine = text.StartsWith("[download]") && text.Contains("%");

            if (isProgressLine)
            {
                var lastNewline = (LogsTextBox.Text ?? "").LastIndexOf(Environment.NewLine);
                if (lastNewline >= 0)
                {
                    string lastLine = LogsTextBox.Text!.Substring(lastNewline + Environment.NewLine.Length);
                    if (lastLine.StartsWith("[download]"))
                    {
                        LogsTextBox.Text = LogsTextBox.Text.Substring(0, lastNewline + Environment.NewLine.Length) + text;
                        LogsTextBox.CaretIndex = LogsTextBox.Text.Length;
                        return;
                    }
                }
            }

            LogsTextBox.AppendText((string.IsNullOrEmpty(LogsTextBox.Text) ? "" : Environment.NewLine) + text);
            LogsTextBox.CaretIndex = LogsTextBox.Text.Length;
            LogsTextBox.ScrollToEnd();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            _cts?.Cancel();
            _downloader.Cancel();
            _settingsService.LastPath = PathTextBox.Text;
            _settingsService.Save();
        }

        private void CancelClick(object sender, RoutedEventArgs e)
        {
            if (!_isDownloading)
                return;

            _logger.Append("Отмена загрузки...");
            _cts?.Cancel();
            _downloader.Cancel();
        }

        private void SetDownloadingState(bool isDownloading)
        {
            _isDownloading = isDownloading;
            Download.IsEnabled = !isDownloading;
            Cancel.IsEnabled = isDownloading;
        }
    }
}