namespace EByteVideoDownloader.Core.Formats;

/// <summary>
/// Вариант качества: аргументы yt-dlp для выбора формата. Пресеты работают для любых ссылок,
/// конкретные форматы — только для одного видео.
/// </summary>
public sealed class QualityOption : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Сменился язык интерфейса — название нужно перечитать.</summary>
    public void RefreshTitle() => PropertyChanged?.Invoke(this, new(nameof(Title)));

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

    /// <summary>ffmpeg пересобирает файл: другой контейнер или извлечение звука.</summary>
    public bool Converts => Args.Contains("--remux-video") || Args.Contains("-x");
    public string Title => _format == null ? Loc.T("Quality_" + Key) : Loc.F("Quality_Format", _format);

    public override string ToString() => Title;

    // Сначала видео в порядке контейнеров списка форматов, затем только аудио.
    // MP4, MOV и AVI берут H.264 — поэтому на YouTube это не выше 1080p.
    public static IReadOnlyList<QualityOption> Presets { get; } = new[]
    {
        Video("mp4", "-S", "vcodec:h264,res,acodec:aac"),
        Video("mkv"),
        Video("mov", "-S", "vcodec:h264,res,acodec:aac"),
        // Не у всех сайтов есть WebM: H.264 в WebM не помещается, тогда получится MKV вместо ошибки
        new QualityOption("webm", null, "-f", "bv[ext=webm]+ba[ext=webm]/b[ext=webm]/bv+ba/b", "--merge-output-format", "webm/mkv"),
        Video("avi", "-S", "vcodec:h264,res,acodec:aac"),

        // 192 кбит/с и быстрый режим кодировщика: в полтора раза быстрее, а источник всё равно около 128 кбит/с
        Audio("mp3", "ba/b", "mp3", "--audio-quality", "192K", "--postprocessor-args", "ExtractAudio+ffmpeg_o:-compression_level 7"),
        Audio("m4a", "ba[ext=m4a]/ba/b", "m4a"),                    // AAC в файле .m4a
        Audio("flac", "ba/b", "flac"),
        Audio("wav", "ba/b", "wav"),
        Audio("ogg", "ba/b", "vorbis", "--audio-quality", "4"),     // Vorbis q6 (~192 кбит/с) в файле .ogg
        Audio("opus", "ba[acodec^=opus]/ba/b", "opus"),
    };

    private static QualityOption Video(string container, params string[] sort) =>
        new(container, null, new[] { "-f", "bv+ba/b" }.Concat(sort).Concat(Containers.Args(container, merges: true)).ToArray());

    private static QualityOption Audio(string key, string selector, string format, params string[] extra) =>
        new(key, null, new[] { "-f", selector, "-x", "--audio-format", format }.Concat(extra).ToArray());

    public static QualityOption Default => Presets[0];

    // «best» из прежних версий брал максимальное разрешение — то же самое делает MKV
    public static QualityOption? FindPreset(string? key) => Presets.FirstOrDefault(p => p.Key == (key == "best" ? "mkv" : key));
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
