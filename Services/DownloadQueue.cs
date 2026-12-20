using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using VideoDownlader.Models;
using VideoDownlader.Services.Logging;

namespace VideoDownlader.Services
{
    /// <summary>
    /// Очередь загрузок с ограничением числа одновременных загрузок.
    /// Все публичные методы вызываются из UI-потока, поэтому блокировки не нужны.
    /// </summary>
    public sealed class DownloadQueue
    {
        private readonly IVideoDownloader _downloader;
        private readonly ILogger _logger;
        private int _running;
        private int _counter;
        private int _maxParallel = 2;

        public DownloadQueue(IVideoDownloader downloader, ILogger logger)
        {
            _downloader = downloader;
            _logger = logger;
        }

        /// <summary>Состав или состояние очереди изменились (для обновления кнопок).</summary>
        public event EventHandler? Changed;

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

        public DownloadItem Enqueue(DownloadRequest request)
        {
            var item = new DownloadItem(++_counter, request);
            Items.Add(item);
            Pump();
            return item;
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
                _logger.Info($"#{item.Number} Отмена…");
                item.Cancellation.Cancel();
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

        public void Remove(DownloadItem item)
        {
            if (!item.IsActive)
            {
                Items.Remove(item);
                OnChanged();
            }
        }

        public void ClearFinished()
        {
            foreach (var item in Items.Where(i => !i.IsActive).ToList())
                Items.Remove(item);
            OnChanged();
        }

        private void Pump()
        {
            while (_running < _maxParallel)
            {
                var next = Items.FirstOrDefault(i => i.Status == DownloadStatus.Queued);
                if (next == null)
                    break;
                _ = RunAsync(next);
            }
            OnChanged();
        }

        private async Task RunAsync(DownloadItem item)
        {
            _running++;
            item.Status = DownloadStatus.Running;
            _logger.Info($"#{item.Number} Старт: {item.Request.Url} ({item.Request.Quality.Title})");

            try
            {
                var result = await _downloader.DownloadAsync(item.Request, new ItemListener(item, _logger), item.Cancellation.Token);
                item.Finish(result);

                switch (result.Outcome)
                {
                    case DownloadOutcome.Success:
                        _logger.Info($"#{item.Number} Готово: {item.DisplayTitle}");
                        break;
                    case DownloadOutcome.PartialSuccess:
                        _logger.Warn($"#{item.Number} Завершено с ошибками ({result.ErrorCount}): {item.DisplayTitle}");
                        break;
                    case DownloadOutcome.Canceled:
                        _logger.Info($"#{item.Number} Отменено");
                        break;
                    default:
                        _logger.Error($"#{item.Number} {result.LastError}");
                        break;
                }
            }
            catch (Exception ex)
            {
                item.Fail(ex.Message);
                _logger.Error($"#{item.Number} Непредвиденная ошибка: {ex.Message}");
            }
            finally
            {
                _running--;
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
            public void OnError(string message) => _item.RegisterError(message);
        }
    }
}
