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

    /// <summary>Файл пересобирается ffmpeg в другой контейнер.</summary>
    public bool Converts => Args.Contains("--remux-video");
    public string Title => _format == null ? Loc.T("Quality_" + Key) : Loc.F("Quality_Format", _format);

    public override string ToString() => Title;

    public static IReadOnlyList<QualityOption> Presets { get; } = new[]
    {
        new QualityOption("best", null, "-f", "bv+ba/b"),
        // Порядок контейнеров тот же, что в списке форматов. MP4, MOV и AVI берут H.264 — поэтому до 1080p
        Preset("mp4", "bv+ba/b", "-S", "vcodec:h264,res,acodec:aac"),
        Preset("mkv", "bv+ba/b"),
        Preset("mov", "bv+ba/b", "-S", "vcodec:h264,res,acodec:aac"),
        // Не у всех сайтов есть WebM: H.264 в WebM не помещается, тогда получится MKV вместо ошибки
        new QualityOption("webm", null, "-f", "bv[ext=webm]+ba[ext=webm]/b[ext=webm]/bv+ba/b", "--merge-output-format", "webm/mkv"),
        Preset("avi", "bv+ba/b", "-S", "vcodec:h264,res,acodec:aac"),
        // -S res:N сравнивает по меньшей стороне кадра, поэтому вертикальные видео получают нужное качество
        new QualityOption("1440", null, "-f", "bv+ba/b", "-S", "res:1440"),
        new QualityOption("1080", null, "-f", "bv+ba/b", "-S", "res:1080"),
        new QualityOption("720", null, "-f", "bv+ba/b", "-S", "res:720"),
        new QualityOption("480", null, "-f", "bv+ba/b", "-S", "res:480"),
        new QualityOption("mp3", null, "-f", "ba/b", "-x", "--audio-format", "mp3", "--audio-quality", "0"),
        new QualityOption("m4a", null, "-f", "ba[ext=m4a]/ba/b", "-x", "--audio-format", "m4a"),
    };

    private static QualityOption Preset(string container, string selector, params string[] sort) =>
        new(container, null, new[] { "-f", selector }.Concat(sort).Concat(Containers.Args(container, merges: true)).ToArray());

    public static QualityOption Default => Presets[0];

    public static QualityOption? FindPreset(string? key) => Presets.FirstOrDefault(p => p.Key == key);

    public static QualityOption FromFormat(FormatInfo format)
    {
        var id = format.FormatId ?? string.Empty;
        var args = new List<string> { "-f", id };

        // Готовый файл без склейки трогаем, только если нужен другой контейнер
        bool merges = id.Contains('+');
        string? container = format.FinalContainer;
        if (!string.IsNullOrWhiteSpace(container) && (merges || Containers.IsConverted(container)))
            args.AddRange(Containers.Args(container, merges));

        // Один и тот же поток предлагается в нескольких контейнерах, поэтому контейнер входит в ключ
        return new QualityOption($"fmt:{id}:{container}", format, args.ToArray());
    }
}
