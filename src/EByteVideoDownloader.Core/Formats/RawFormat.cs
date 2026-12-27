using System.Text.Json;

namespace EByteVideoDownloader.Core.Formats;

/// <summary>Сырые данные одного формата из JSON yt-dlp.</summary>
internal sealed class RawFormat
{
    public required string FormatId { get; init; }
    public string Extension { get; init; } = "unknown";
    public string? Vcodec { get; init; }
    public string? Acodec { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? VideoBitrate { get; init; }
    public double? AudioBitrate { get; init; }
    public double? TotalBitrate { get; init; }
    public long? FileSize { get; init; }
    public string? FormatNote { get; init; }
    public double? Fps { get; init; }
    public string? Language { get; init; }
    public int? LanguagePreference { get; init; }

    public bool HasVideo => Codecs.IsPresent(Vcodec);
    public bool HasAudio => Codecs.IsPresent(Acodec);

    /// <summary>
    /// Язык оригинала: дорожка со словом «original», иначе с наибольшим language_preference. Просто «больше нуля»
    /// недостаточно: вошедшим в аккаунт YouTube помечает и перевод на язык аккаунта (preference 5, «default»).
    /// </summary>
    public static string? OriginalLanguage(IReadOnlyCollection<RawFormat> formats)
    {
        var audio = formats.Where(f => f.HasAudio && !f.HasVideo && f.Language != null).ToList();
        var original = audio.FirstOrDefault(f => (f.FormatNote ?? string.Empty).Contains("original", StringComparison.OrdinalIgnoreCase))
                       ?? audio.Where(f => f.LanguagePreference is > 0).MaxBy(f => f.LanguagePreference);
        return original?.Language;
    }

    public static List<RawFormat> ParseAll(JsonElement formats)
    {
        var list = new List<RawFormat>();
        foreach (var f in formats.EnumerateArray())
        {
            string? id = f.GetStringOrNull("format_id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            list.Add(new RawFormat
            {
                FormatId = id,
                Extension = f.GetStringOrNull("ext")?.ToLowerInvariant() ?? "unknown",
                Vcodec = f.GetStringOrNull("vcodec"),
                Acodec = f.GetStringOrNull("acodec"),
                Width = f.GetIntOrNull("width"),
                Height = f.GetIntOrNull("height"),
                VideoBitrate = f.GetDoubleOrNull("vbr"),
                AudioBitrate = f.GetDoubleOrNull("abr"),
                TotalBitrate = f.GetDoubleOrNull("tbr"),
                FileSize = f.GetLongOrNull("filesize") ?? f.GetLongOrNull("filesize_approx"),
                FormatNote = f.GetStringOrNull("format_note") ?? f.GetStringOrNull("format"),
                Fps = f.GetDoubleOrNull("fps"),
                Language = f.GetStringOrNull("language"),
                LanguagePreference = f.GetIntOrNull("language_preference"),
            });
        }
        return list;
    }
}
