namespace EByteVideoDownloader.Core.Formats;

/// <summary>Контейнеры, которые предлагает программа, и что нужно ffmpeg для каждого.</summary>
public static class Containers
{
    /// <summary>Порядок в списке качества.</summary>
    public static readonly string[] Order = { "mp4", "mkv", "mov", "webm", "avi" };

    // AVI плохо дружит с AAC: видео копируется как есть, перекодируется только звук
    private const string AviAudio = "ffmpeg_o:-c:v copy -c:a libmp3lame -b:a 192k";

    /// <summary>Сайты отдают в основном MP4 и WebM; остальное программа собирает сама.</summary>
    public static bool IsConverted(string container) => container is "mkv" or "mov" or "avi";

    /// <summary>Аргументы yt-dlp, чтобы итоговый файл получился в нужном контейнере.</summary>
    public static IEnumerable<string> Args(string container, bool merges)
    {
        var args = new List<string>();
        if (merges)
            args.AddRange(new[] { "--merge-output-format", container });
        if (IsConverted(container))
            args.AddRange(new[] { "--remux-video", container });   // для файлов, где видео и звук уже вместе
        if (container == "avi")
            args.AddRange(new[] { "--postprocessor-args", "Merger+" + AviAudio, "--postprocessor-args", "VideoRemuxer+" + AviAudio });
        return args;
    }
}
