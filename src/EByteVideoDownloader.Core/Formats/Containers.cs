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

    /// <summary>
    /// Родной контейнер для пары кодеков: MP4 для H.264/H.265 с AAC, WebM для VP9/AV1 с Opus, иначе null.
    /// Отсутствующая дорожка подходит к любой.
    /// </summary>
    public static string? Native(string? videoCodec, string? audioCodec)
    {
        if (string.IsNullOrWhiteSpace(videoCodec) && string.IsNullOrWhiteSpace(audioCodec))
            return null;

        string video = Codecs.Family(videoCodec), audio = Codecs.Family(audioCodec);
        if (video is "h264" or "h265" or "none" && audio is "aac" or "none")
            return "mp4";
        if (video is "vp9" or "av1" or "none" && audio is "opus" or "none")
            return "webm";
        return null;
    }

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
