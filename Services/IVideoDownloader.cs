using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VideoDownlader.Services.Logging;

namespace VideoDownlader.Services
{
    public interface IVideoDownloader
    {
        /// <summary>Путь к yt-dlp.exe.</summary>
        string ExePath { get; }

        /// <summary>yt-dlp.exe существует на диске.</summary>
        bool IsAvailable { get; }

        /// <summary>
        /// Возвращает название и список форматов одного видео.
        /// Для плейлиста берётся только первая запись (плейлист целиком не загружается).
        /// </summary>
        Task<MediaInfo> GetMediaInfoAsync(string url, CancellationToken cancellationToken);

        /// <summary>
        /// Скачивает видео или плейлист. Каждый вызов запускает свой процесс yt-dlp,
        /// поэтому несколько загрузок могут идти параллельно. Отмена — через токен.
        /// </summary>
        Task<DownloadResult> DownloadAsync(DownloadRequest request, IDownloadListener listener, CancellationToken cancellationToken);

        /// <summary>Обновляет yt-dlp.exe (yt-dlp -U). Возвращает код выхода.</summary>
        Task<int> UpdateAsync(Action<string> onLine, CancellationToken cancellationToken);
    }

    /// <summary>Получает события конкретной загрузки. Методы вызываются из фоновых потоков.</summary>
    public interface IDownloadListener
    {
        void OnOutput(string line);
        void OnPlaylistStarted(string title);
        void OnPlaylistItem(int index, int count);
        void OnFileStarted(string title);
        void OnProgress(DownloadProgress progress);
        void OnError(string message);
    }

    /// <param name="IsPlaylist">Ссылка ведёт на плейлист или канал (форматы взяты у первого видео).</param>
    /// <param name="AudioTracks">Аудиодорожки на разных языках; пусто, если язык один.</param>
    public sealed record MediaInfo(string? Title, IReadOnlyList<FormatInfo> Formats, bool IsPlaylist = false,
        IReadOnlyList<AudioTrack>? AudioTracks = null);

    /// <param name="AudioLanguage">Язык аудиодорожки (en-US…); null — оригинальная.</param>
    public sealed record DownloadRequest(
        string Url,
        string DestinationFolder,
        QualityOption Quality,
        bool WholePlaylist,
        string? PlaylistItems,
        string? AudioLanguage = null);

    public sealed record DownloadProgress(double? DownloadedBytes, double? TotalBytes, double? BytesPerSecond, int? EtaSeconds)
    {
        public double? Percent => DownloadedBytes is double d && TotalBytes is double t && t > 0
            ? Math.Clamp(d / t * 100, 0, 100)
            : null;
    }

    public enum DownloadOutcome
    {
        Success,
        /// <summary>Плейлист скачан, но часть элементов завершилась ошибкой.</summary>
        PartialSuccess,
        Failed,
        Canceled
    }

    public sealed record DownloadResult(DownloadOutcome Outcome, int ExitCode, int ErrorCount, string? LastError);
}
