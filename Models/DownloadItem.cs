using System;
using System.ComponentModel;
using System.Text;
using System.Threading;
using VideoDownlader.Services;

namespace VideoDownlader.Models
{
    public enum DownloadStatus
    {
        Queued,
        Running,
        Completed,
        CompletedWithErrors,
        Failed,
        Canceled
    }

    /// <summary>
    /// Элемент очереди (одна ссылка: видео или плейлист).
    /// Методы Set* вызываются из фоновых потоков — WPF сам переносит PropertyChanged в UI-поток.
    /// </summary>
    public sealed class DownloadItem : INotifyPropertyChanged, IDisposable
    {
        private readonly object _sync = new();
        private DownloadStatus _status = DownloadStatus.Queued;
        private string? _playlistTitle;
        private string? _currentTitle;
        private int? _playlistIndex;
        private int? _playlistCount;
        private DownloadProgress? _progress;
        private int _errorCount;
        private string? _lastError;

        public DownloadItem(int number, DownloadRequest request)
        {
            Number = number;
            Request = request;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Number { get; }
        public DownloadRequest Request { get; }
        internal CancellationTokenSource Cancellation { get; } = new();

        internal void RequestCancel()
        {
            try
            {
                Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // элемент уже удалён из списка
            }
        }

        public void Dispose() => Cancellation.Dispose();

        public DownloadStatus Status
        {
            get => _status;
            set
            {
                if (_status == value)
                    return;
                _status = value;
                Raise(nameof(Status), nameof(IsActive), nameof(Details), nameof(ProgressValue), nameof(IsIndeterminate));
            }
        }

        public bool IsActive => _status is DownloadStatus.Queued or DownloadStatus.Running;

        public string DisplayTitle
        {
            get
            {
                lock (_sync)
                    return _playlistTitle != null ? "Плейлист: " + _playlistTitle : _currentTitle ?? Request.Url;
            }
        }

        public double ProgressValue
        {
            get
            {
                if (_status is DownloadStatus.Completed or DownloadStatus.CompletedWithErrors)
                    return 100;
                lock (_sync)
                    return _progress?.Percent ?? 0;
            }
        }

        public bool IsIndeterminate
        {
            get
            {
                lock (_sync)
                    return _status == DownloadStatus.Running && _progress?.Percent == null;
            }
        }

        public string Details
        {
            get
            {
                lock (_sync)
                {
                    switch (_status)
                    {
                        case DownloadStatus.Queued:
                            return "В очереди";
                        case DownloadStatus.Canceled:
                            return "Отменено";
                        case DownloadStatus.Failed:
                            return "Ошибка: " + (_lastError ?? "неизвестная ошибка");
                        case DownloadStatus.Completed:
                            return _playlistCount is int n ? $"Готово · видео: {n}" : "Готово";
                        case DownloadStatus.CompletedWithErrors:
                            return $"Готово, но с ошибками ({_errorCount}). Последняя: {_lastError}";
                    }

                    var sb = new StringBuilder();
                    void Add(string part)
                    {
                        if (sb.Length > 0) sb.Append(" · ");
                        sb.Append(part);
                    }

                    if (_playlistIndex is int i)
                        Add(_playlistCount is int c ? $"{i} из {c}" : $"№{i}");
                    if (_playlistTitle != null && _currentTitle != null)
                        Add(_currentTitle);

                    if (_progress is { } p)
                    {
                        if (p.Percent is double pct)
                            Add($"{pct:0.0}%");
                        if (p.TotalBytes is double total)
                            Add(Formatting.Size(total));
                        if (p.BytesPerSecond is double speed)
                            Add(Formatting.Speed(speed));
                        if (p.EtaSeconds is int eta)
                            Add("осталось " + Formatting.Duration(eta));
                    }
                    else
                    {
                        Add("Подготовка…");
                    }

                    if (_errorCount > 0)
                        Add($"ошибок: {_errorCount}");

                    return sb.ToString();
                }
            }
        }

        internal void SetPlaylist(string title)
        {
            lock (_sync) _playlistTitle = title;
            Raise(nameof(DisplayTitle), nameof(Details));
        }

        internal void SetPlaylistPosition(int index, int count)
        {
            lock (_sync)
            {
                _playlistIndex = index;
                _playlistCount = count;
                _progress = null;
            }
            Raise(nameof(Details), nameof(ProgressValue), nameof(IsIndeterminate));
        }

        internal void SetCurrentFile(string title)
        {
            lock (_sync)
            {
                _currentTitle = title;
                _progress = null;
            }
            Raise(nameof(DisplayTitle), nameof(Details), nameof(ProgressValue), nameof(IsIndeterminate));
        }

        internal void SetProgress(DownloadProgress progress)
        {
            lock (_sync) _progress = progress;
            Raise(nameof(Details), nameof(ProgressValue), nameof(IsIndeterminate));
        }

        internal void RegisterError(string message)
        {
            lock (_sync)
            {
                _errorCount++;
                _lastError = message;
            }
            Raise(nameof(Details));
        }

        internal void Finish(DownloadResult result)
        {
            lock (_sync)
            {
                _errorCount = Math.Max(_errorCount, result.ErrorCount);
                _lastError = result.LastError ?? _lastError;
            }

            Status = result.Outcome switch
            {
                DownloadOutcome.Success => DownloadStatus.Completed,
                DownloadOutcome.PartialSuccess => DownloadStatus.CompletedWithErrors,
                DownloadOutcome.Canceled => DownloadStatus.Canceled,
                _ => DownloadStatus.Failed
            };
        }

        internal void Fail(string message)
        {
            lock (_sync) _lastError = message;
            Status = DownloadStatus.Failed;
        }

        private void Raise(params string[] names)
        {
            var handler = PropertyChanged;
            if (handler == null)
                return;
            foreach (var name in names)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
