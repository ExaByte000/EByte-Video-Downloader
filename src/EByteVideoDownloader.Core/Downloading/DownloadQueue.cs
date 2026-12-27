using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace EByteVideoDownloader.Core.Downloading
{
    /// <summary>
    /// Очередь загрузок с ограничением числа одновременных загрузок.
    /// Все публичные методы вызываются из UI-потока, поэтому блокировки не нужны.
    /// </summary>
    public sealed class DownloadQueue
    {
        /// <summary>Защита от случайной вставки огромного списка (например, целой веб-страницы).</summary>
        public const int MaxItems = 500;

        private readonly IDownloader _downloader;
        private readonly ILogger _logger;
        private int _running;
        private int _counter;
        private int _maxParallel = 2;
        private bool _shuttingDown;

        public DownloadQueue(IDownloader downloader, ILogger logger)
        {
            _downloader = downloader;
            _logger = logger;
        }

        /// <summary>Состав или состояние очереди изменились (для обновления кнопок).</summary>
        public event EventHandler? Changed;

        /// <summary>Загрузка завершилась (успешно, с ошибкой или отменой). Вызывается в UI-потоке.</summary>
        public event EventHandler<DownloadItem>? ItemFinished;

        public ObservableCollection<DownloadItem> Items { get; } = new();

        public int MaxParallel
        {
            get => _maxParallel;
            set
            {
                _maxParallel = Math.Clamp(value, 1, 8);
                Pump();
            }
        }

        public int RunningCount => _running;
        public int QueuedCount => Items.Count(i => i.Status == DownloadStatus.Queued);
        public bool HasActive => Items.Any(i => i.IsActive);
        public bool HasFinished => Items.Any(i => !i.IsActive);
        public int FreeSlots => Math.Max(0, MaxItems - Items.Count(i => i.IsActive));

        /// <summary>Та же ссылка с теми же настройками уже ждёт или качается.</summary>
        public bool IsDuplicate(DownloadRequest request)
        {
            return Items.Any(i => i.IsActive
                                  && i.Request.Url == request.Url
                                  && i.Request.DestinationFolder.Equals(request.DestinationFolder, StringComparison.OrdinalIgnoreCase)
                                  && i.Request.Quality.Key == request.Quality.Key
                                  && i.Request.WholePlaylist == request.WholePlaylist
                                  && i.Request.PlaylistItems == request.PlaylistItems
                                  && i.Request.AudioLanguage == request.AudioLanguage);
        }

        public DownloadItem Enqueue(DownloadRequest request)
        {
            if (_shuttingDown)
                throw new InvalidOperationException("Queue is shut down");

            var item = new DownloadItem(++_counter, request);
            Items.Add(item);
            Pump();
            return item;
        }

        /// <summary>Показывает завершённые загрузки из прошлых запусков. Нумерация новых продолжается после них.</summary>
        public void AddHistory(IEnumerable<DownloadItem> items)
        {
            foreach (var item in items)
            {
                Items.Add(item);
                _counter = Math.Max(_counter, item.Number);
            }
            OnChanged();
        }

        public void Cancel(DownloadItem item)
        {
            if (item.Status == DownloadStatus.Queued)
            {
                item.Status = DownloadStatus.Canceled;
                OnChanged();
            }
            else if (item.Status == DownloadStatus.Running)
            {
                _logger.Info(Loc.F("Log_Canceling", item.Number));
                item.RequestCancel();
            }
        }

        public void CancelAll()
        {
            // Сначала очередь, чтобы освободившиеся слоты не запустили новые загрузки
            foreach (var item in Items.Where(i => i.Status == DownloadStatus.Queued).ToList())
                Cancel(item);
            foreach (var item in Items.Where(i => i.Status == DownloadStatus.Running).ToList())
                Cancel(item);
        }

        /// <summary>Закрытие программы: отменяет всё и больше ничего не запускает.</summary>
        public void Shutdown()
        {
            _shuttingDown = true;
            CancelAll();
        }

        public void Remove(DownloadItem item)
        {
            if (!item.IsActive)
            {
                Items.Remove(item);
                item.Dispose();
                OnChanged();
            }
        }

        public void ClearFinished()
        {
            foreach (var item in Items.Where(i => !i.IsActive).ToList())
            {
                Items.Remove(item);
                item.Dispose();
            }
            OnChanged();
        }

        private void Pump()
        {
            while (!_shuttingDown && _running < _maxParallel)
            {
                var next = Items.FirstOrDefault(i => i.Status == DownloadStatus.Queued);
                if (next == null)
                    break;

                // Статус меняем до запуска, чтобы этот же элемент не взяли повторно
                next.Status = DownloadStatus.Running;
                _running++;
                _ = RunAsync(next);
            }
            OnChanged();
        }

        private async Task RunAsync(DownloadItem item)
        {
            try
            {
                _logger.Info(Loc.F("Log_Start", item.Number, item.Request.Url, item.Request.Quality.Title));
                var result = await _downloader.DownloadAsync(item.Request, new ItemListener(item, _logger), item.Cancellation.Token);
                item.Finish(result);

                switch (result.Outcome)
                {
                    case DownloadOutcome.Success:
                        _logger.Info(Loc.F("Log_Done", item.Number, item.DisplayTitle));
                        break;
                    case DownloadOutcome.PartialSuccess:
                        _logger.Warn(Loc.F("Log_Partial", item.Number, result.ErrorCount, item.DisplayTitle));
                        break;
                    case DownloadOutcome.Canceled:
                        _logger.Info(Loc.F("Log_Canceled", item.Number));
                        break;
                    default:
                        _logger.Error($"#{item.Number} {result.LastError}");
                        break;
                }
            }
            catch (Exception ex)
            {
                // Даже при отмене с одновременной ошибкой элемент не должен зависнуть в статусе «Running»
                if (item.Cancellation.IsCancellationRequested)
                    item.Finish(new DownloadResult(DownloadOutcome.Canceled, -1, 0, null));
                else
                    item.Fail(ex.Message);
                _logger.Error(Loc.F("Log_Unexpected", item.Number, ex.Message));
            }
            finally
            {
                _running--;
                if (!_shuttingDown)
                    ItemFinished?.Invoke(this, item);
                Pump();
            }
        }

        private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

        /// <summary>Передаёт события yt-dlp в элемент очереди и лог.</summary>
        private sealed class ItemListener : IDownloadListener
        {
            private readonly DownloadItem _item;
            private readonly ILogger _logger;
            private readonly string _prefix;

            public ItemListener(DownloadItem item, ILogger logger)
            {
                _item = item;
                _logger = logger;
                _prefix = $"#{item.Number} ";
            }

            public void OnOutput(string line) => _logger.Info(_prefix + line);
            public void OnPlaylistStarted(string title) => _item.SetPlaylist(title);
            public void OnPlaylistItem(int index, int count) => _item.SetPlaylistPosition(index, count);
            public void OnFileStarted(string title) => _item.SetCurrentFile(title);
            public void OnProgress(DownloadProgress progress) => _item.SetProgress(progress);
            public void OnProcessing() => _item.SetProcessing();
            public void OnError(string message) => _item.RegisterError(message);
        }
    }
}
