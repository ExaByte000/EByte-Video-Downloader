using System;

namespace VideoDownlader.Services
{
    public sealed class DownloadOptions
    {
        /// <summary>
        /// Если true и ссылка — плейлист, используем yt-dlp --exec для перемещения каждого файла по мере загрузки.
        /// </summary>
        public bool MoveFilesPerItemForPlaylists { get; init; } = true;

        /// <summary>
        /// При задании — передаётся в yt-dlp как параметр -f (format id).
        /// Если null/empty — yt-dlp выберет формат по умолчанию.
        /// </summary>
        public string? SelectedFormatId { get; init; }

        /// <summary>
        /// Если задано (например "mp4"), добавит аргумент --merge-output-format {MergeOutputFormat}
        /// чтобы принудительно получить указанный контейнер при слиянии потоков.
        /// </summary>
        public string? MergeOutputFormat { get; init; }

        /// <summary>
        /// Если true, добавит аргумент --recode-video {MergeOutputFormat} — перекодировка в указанный контейнер.
        /// Использовать только если merge-output-format недостаточен (медленнее).
        /// </summary>
        public bool RecodeVideo { get; init; } = false;
    }
}