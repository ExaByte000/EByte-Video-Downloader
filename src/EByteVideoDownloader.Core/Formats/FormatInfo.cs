namespace EByteVideoDownloader.Core.Formats;

/// <summary>Один вариант качества конкретного видео.</summary>
public sealed class FormatInfo
{
    /// <summary>ID для yt-dlp; может быть связкой вида «137+140».</summary>
    public string? FormatId { get; init; }
    public string? Extension { get; init; }
    /// <summary>Контейнер после склейки видео и аудио.</summary>
    public string? FinalContainer { get; init; }
    public long? FileSize { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Fps { get; init; }
    public double? Bitrate { get; init; }
    public string? Vcodec { get; init; }
    public string? Acodec { get; init; }

    public bool IsPortrait => Height > Width;

    /// <summary>Тот же вариант в другом контейнере.</summary>
    public FormatInfo In(string container) => new()
    {
        FormatId = FormatId, Extension = Extension, FinalContainer = container, FileSize = FileSize,
        Width = Width, Height = Height, Fps = Fps, Bitrate = Bitrate, Vcodec = Vcodec,
        // В AVI звук перекодируется
        Acodec = container == "avi" && Codecs.IsPresent(Acodec) ? "mp3" : Acodec
    };

    /// <summary>«MP4 - 1080p (Landscape) 30fps - H.264/AAC - ~189 МБ».</summary>
    public override string ToString()
    {
        bool video = Codecs.IsPresent(Vcodec);
        bool audio = Codecs.IsPresent(Acodec);

        string container = (FinalContainer ?? Extension ?? Loc.T("Format_NoContainer")).ToUpperInvariant();
        string size = FileSize.HasValue ? "~" + Formatting.Size(FileSize.Value) : Loc.T("Format_NoSize");

        if (audio && !video)
            return $"{container} - Audio - {Codecs.DisplayName(Acodec)} - {size}";

        // Для вертикальных видео ориентируемся на меньшую сторону кадра: 1080x1920 — это 1080p
        int? lines = Width.HasValue && Height.HasValue ? Math.Min(Width.Value, Height.Value) : Height;
        string quality = lines.HasValue ? Resolution(lines.Value) : Loc.T("Format_NoQuality");
        if (Width.HasValue && Height.HasValue)
            quality += IsPortrait ? " (Portrait)" : " (Landscape)";
        if (Fps.HasValue)
            quality += $" {Fps.Value:0.##}fps";

        string codec = !video ? Loc.T("Format_NoCodec")
            : audio ? $"{Codecs.DisplayName(Vcodec)}/{Codecs.DisplayName(Acodec)}"
            : Loc.F("Format_NoSound", Codecs.DisplayName(Vcodec));

        return $"{container} - {quality} - {codec} - {size}";
    }

    private static string Resolution(int lines) => lines switch
    {
        >= 4320 => $"{lines}p (8K)",
        >= 2160 => $"{lines}p (4K)",
        >= 1440 => $"{lines}p (2K)",
        _ => $"{lines}p"
    };
}
