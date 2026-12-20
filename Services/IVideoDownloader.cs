using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace VideoDownlader.Services
{
    public interface IVideoDownloader
    {
        event EventHandler<string>? OutputReceived;
        event EventHandler<string>? ErrorReceived;

        Task<DownloadResult> DownloadAsync(string url, string destinationFolder, DownloadOptions options, CancellationToken cancellationToken);

        /// <summary>
        /// Возвращает список доступных форматов/качеств для заданной ссылки.
        /// Для плейлистов возвращает форматы первой записи (см пояснение).
        /// </summary>
        Task<IEnumerable<FormatInfo>> GetAvailableFormatsAsync(string url, CancellationToken cancellationToken, DownloadOptions? options = null);

        void Cancel();
    }

    public sealed class DownloadResult
    {
        public bool Success { get; init; }
        public int ExitCode { get; init; }
        public string? ErrorMessage { get; init; }
    }
}