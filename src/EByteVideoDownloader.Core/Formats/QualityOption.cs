namespace EByteVideoDownloader.Core.Formats;

/// <summary>
/// Вариант качества: аргументы yt-dlp для выбора формата. Пресеты работают для любых ссылок,
/// конкретные форматы — только для одного видео.
/// </summary>
public sealed class QualityOption
{
    private readonly FormatInfo? _format;

    private QualityOption(string key, FormatInfo? format, params string[] args)
    {
        Key = key;
        _format = format;
        Args = args;
    }

    /// <summary>Ключ для сохранения выбора в настройках.</summary>
    public string Key { get; }
    public IReadOnlyList<string> Args { get; }
    public bool IsPreset => _format == null;
    public string Title => _format == null ? Loc.T("Quality_" + Key) : Loc.F("Quality_Format", _format);

    public override string ToString() => Title;

    public static IReadOnlyList<QualityOption> Presets { get; } = new[]
    {
        new QualityOption("best", null, "-f", "bv+ba/b"),
        new QualityOption("mp4", null, "-f", "bv+ba/b", "-S", "vcodec:h264,res,acodec:aac", "--merge-output-format", "mp4"),
        // -S res:N сравнивает по меньшей стороне кадра, поэтому вертикальные видео получают нужное качество
        new QualityOption("1440", null, "-f", "bv+ba/b", "-S", "res:1440"),
        new QualityOption("1080", null, "-f", "bv+ba/b", "-S", "res:1080"),
        new QualityOption("720", null, "-f", "bv+ba/b", "-S", "res:720"),
        new QualityOption("480", null, "-f", "bv+ba/b", "-S", "res:480"),
        new QualityOption("mp3", null, "-f", "ba/b", "-x", "--audio-format", "mp3", "--audio-quality", "0"),
        new QualityOption("m4a", null, "-f", "ba[ext=m4a]/ba/b", "-x", "--audio-format", "m4a"),
    };

    public static QualityOption Default => Presets[0];

    public static QualityOption? FindPreset(string? key) => Presets.FirstOrDefault(p => p.Key == key);

    public static QualityOption FromFormat(FormatInfo format)
    {
        var id = format.FormatId ?? string.Empty;
        var args = new List<string> { "-f", id };

        // Контейнер нужен только при склейке видео и аудио
        if (id.Contains('+') && !string.IsNullOrWhiteSpace(format.FinalContainer))
            args.AddRange(new[] { "--merge-output-format", format.FinalContainer });

        return new QualityOption("fmt:" + id, format, args.ToArray());
    }
}
