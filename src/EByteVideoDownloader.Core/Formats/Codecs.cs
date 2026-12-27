using System.Text.RegularExpressions;

namespace EByteVideoDownloader.Core.Formats;

internal static class Codecs
{
    public static bool IsPresent(string? codec) =>
        !string.IsNullOrWhiteSpace(codec) && !codec.Equals("none", StringComparison.OrdinalIgnoreCase);

    /// <summary>Семейство кодека: «mp4a.40.2» → «aac», «vp09.00.50» → «vp9».</summary>
    public static string Family(string? codec)
    {
        if (!IsPresent(codec))
            return "none";

        string c = codec!.ToLowerInvariant();
        if (c.Contains("aac") || c.Contains("mp4a")) return "aac";
        if (c.Contains("opus")) return "opus";
        if (c.Contains("mp3")) return "mp3";
        if (c.Contains("vorbis")) return "vorbis";
        if (c.Contains("h264") || c.Contains("avc")) return "h264";
        if (c.Contains("h265") || c.Contains("hevc") || c.Contains("hev1")) return "h265";
        if (c.Contains("vp9") || c.Contains("vp09")) return "vp9";
        if (c.Contains("av1") || c.Contains("av01")) return "av1";
        return c;
    }

    public static string DisplayName(string? codec) => Family(codec) switch
    {
        "aac" => "AAC",
        "opus" => "Opus",
        "mp3" => "MP3",
        "vorbis" => "Vorbis",
        "h264" => "H.264",
        "h265" => "H.265",
        "vp9" => "VP9",
        "av1" => "AV1",
        "none" => "none",
        _ => codec!
    };

    /// <summary>Начало названия кодека для фильтра yt-dlp: «mp4a.40.2» → «mp4a».</summary>
    public static string? FilterPrefix(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
            return null;
        string prefix = codec.Split('.')[0].ToLowerInvariant();
        return Regex.IsMatch(prefix, "^[a-z0-9]{2,10}$") ? prefix : null;
    }
}
