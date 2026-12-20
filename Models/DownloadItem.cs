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
        private DateTime? _finishedAt;

        public DownloadItem(int number, DownloadRequest request)
        {
            Number = number;
            Request = request;
        }

        /// <summary>Восстанавливает завершённый элемент из сохранённой истории.</summary>
        internal static DownloadItem Restore(int number, DownloadRequest request, DownloadStatus status,
            string? playlistTitle, string? currentTitle, int? playlistCount, int errorCount, string? lastError, DateTime? finishedAt)
        {
            // Незавершённые на момент закрытия загрузки показываем как отменённые
            if (status is DownloadStatus.Queued or DownloadStatus.Running)
                status = DownloadStatus.Canceled;

            var item = new DownloadItem(number, request)
            {
                _playlistTitle = playlistTitle,
                _currentTitle = currentTitle,
                _playlistCount = playlistCount,
                _errorCount = errorCount,
                _lastError = lastError,
                _finishedAt = finishedAt,
                _status = status
            };
            return item;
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

        // Данные для сохранения истории
        internal string? PlaylistTitle { get { lock (_sync) return _playlistTitle; } }
        internal string? CurrentTitle { get { lock (_sync) return _currentTitle; } }
        internal int? PlaylistCount { get { lock (_sync) return _playlistCount; } }
        internal int ErrorCount { get { lock (_sync) return _errorCount; } }
        internal string? LastError { get { lock (_sync) return _lastError; } }
        internal DateTime? FinishedAt { get { lock (_sync) return _finishedAt; } }

        public DownloadStatus Status
        {
            get => _status;
            set
            {
                if (_status == value)
                    return;
                _status = value;
                if (!IsActive)
                    lock (_sync) _finishedAt ??= DateTime.Now;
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
                    string when = _finishedAt is DateTime t ? " · " + FormatWhen(t) : string.Empty;
                    switch (_status)
                    {
                        case DownloadStatus.Queued:
                            return "В очереди";
                        case DownloadStatus.Canceled:
                            return "Отменено" + when;
                        case DownloadStatus.Failed:
                            return "Ошибка" + when + ": " + (_lastError ?? "неизвестная ошибка");
                        case DownloadStatus.Completed:
                            return (_playlistCount is int n ? $"Готово · видео: {n}" : "Готово") + when;
                        case DownloadStatus.CompletedWithErrors:
                            return $"Готово, но с ошибками ({_errorCount}){when}. Последняя: {_lastError}";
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

        private static string FormatWhen(DateTime t)
        {
            return t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("dd.MM.yyyy HH:mm");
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
