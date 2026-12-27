using System.Text.Json;

namespace EByteVideoDownloader.Core.Formats;

/// <summary>Из JSON yt-dlp делает понятный список: варианты качества и аудиодорожки.</summary>
public sealed class FormatListBuilder
{
    private static readonly string[] ContainerOrder = { "mp4", "webm", "mkv" };

    private readonly ContainerRules _containers = new();
    private readonly IUrlClassifier _urls;

    public FormatListBuilder(IUrlClassifier urls) => _urls = urls;

    public MediaInfo Build(JsonElement root, string url)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return new MediaInfo(null, Array.Empty<FormatInfo>());

        string? title = root.GetStringOrNull("title");
        // У каналов и некоторых плейлистов первый элемент приходит с playlist_id — это не одиночное видео
        bool isPlaylist = !string.IsNullOrEmpty(root.GetStringOrNull("playlist_id"));

        if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
            return new MediaInfo(title, Array.Empty<FormatInfo>(), isPlaylist);

        var raw = RawFormat.ParseAll(formats);
        var tracks = AudioTracks(raw);
        var options = _urls.IsTwitchClip(url) ? AsIs(raw) : Combine(raw, multiLanguage: tracks.Count > 1);
        return new MediaInfo(title, Order(Deduplicate(options)), isPlaylist, tracks);
    }

    // У Twitch-клипов кодеки часто не указаны — показываем всё как есть
    private IEnumerable<FormatInfo> AsIs(List<RawFormat> formats) =>
        formats.Select(f => Info(f, f.FormatId, _containers.GetFinalContainer(f.Vcodec, f.Acodec) ?? "mp4",
            f.Acodec, f.TotalBitrate ?? f.VideoBitrate ?? f.AudioBitrate, f.FileSize));

    /// <summary>
    /// Готовые файлы (видео+аудио) и связки «видео + лучшее аудио». Видео без звука — только если
    /// звуковых дорожек нет вовсе.
    /// </summary>
    private IEnumerable<FormatInfo> Combine(List<RawFormat> all, bool multiLanguage)
    {
        var videoOnly = all.Where(f => f.HasVideo && !f.HasAudio).ToList();
        var audioOnly = all.Where(f => f.HasAudio && !f.HasVideo).ToList();

        foreach (var f in all.Where(f => f.HasVideo && f.HasAudio))
            yield return Info(f, f.FormatId,
                f.Extension is "unknown" or "" ? _containers.GetFinalContainer(f.Vcodec, f.Acodec) : f.Extension,
                f.Acodec, f.TotalBitrate ?? f.VideoBitrate, f.FileSize);

        if (audioOnly.Count == 0)
        {
            foreach (var v in videoOnly)
                yield return Info(v, v.FormatId, _containers.GetFinalContainer(v.Vcodec, null), null, v.VideoBitrate, v.FileSize);
            yield break;
        }

        string? original = RawFormat.OriginalLanguage(all);

        // Оригинальная дорожка важнее битрейта (у автодубляжа перевод часто «жирнее»), обычная — вместо DRC
        var bestAudio = audioOnly
            .GroupBy(a => Codecs.Family(a.Acodec))
            .Select(g => g
                .OrderByDescending(a => a.Language == original)
                .ThenBy(a => (a.FormatNote ?? string.Empty).Contains("DRC", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(a => a.AudioBitrate ?? a.TotalBitrate ?? 0)
                .First())
            .ToList();

        foreach (var v in videoOnly)
        foreach (var a in bestAudio)
        {
            // Только комбинации в родном контейнере, иначе каждый видеокодек дублировался бы ещё и в MKV
            string? container = _containers.TryGetFinalContainer(v.Vcodec, a.Acodec);
            if (container == null || container == "mkv")
                continue;

            // При нескольких языках берём «лучшее аудио кодека», чтобы подставился выбранный язык
            string audio = multiLanguage && Codecs.FilterPrefix(a.Acodec) is string prefix
                ? $"ba[acodec^={prefix}]"
                : a.FormatId;
            long? size = v.FileSize.HasValue && a.FileSize.HasValue ? v.FileSize + a.FileSize : null;
            yield return Info(v, $"{v.FormatId}+{audio}", container, a.Acodec,
                (v.VideoBitrate ?? 0) + (a.AudioBitrate ?? 0), size);
        }
    }

    /// <summary>Из одинаковых по контейнеру, высоте и кодекам оставляет лучший.</summary>
    private static IEnumerable<FormatInfo> Deduplicate(IEnumerable<FormatInfo> formats) =>
        formats
            .GroupBy(f => (f.FinalContainer?.ToLowerInvariant(), f.Height ?? 0, Codecs.Family(f.Vcodec), Codecs.Family(f.Acodec)))
            .Select(g => g
                .OrderByDescending(f => f.FileSize.HasValue)
                .ThenByDescending(f => f.Bitrate ?? 0)
                .ThenByDescending(f => f.FileSize ?? 0)
                .First());

    // Сначала самые высокие разрешения, при равном — более совместимый контейнер
    private static List<FormatInfo> Order(IEnumerable<FormatInfo> formats) =>
        formats
            .OrderByDescending(f => (long)(f.Width ?? 0) * (f.Height ?? 0))
            .ThenBy(f =>
            {
                int i = Array.IndexOf(ContainerOrder, f.FinalContainer?.ToLowerInvariant());
                return i >= 0 ? i : int.MaxValue;
            })
            .ThenByDescending(f => f.Fps ?? 0)
            .ThenByDescending(f => f.Bitrate ?? 0)
            .ThenByDescending(f => f.FileSize ?? 0)
            .ToList();

    /// <summary>Первая — оригинальная, дальше остальные языки. Пусто, если язык один.</summary>
    private static List<AudioTrack> AudioTracks(List<RawFormat> all)
    {
        var languages = all
            .Where(f => f.HasAudio && !f.HasVideo && AudioTrack.IsSafeLanguage(f.Language))
            .Select(f => f.Language!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (languages.Count < 2)
            return new List<AudioTrack>();

        string? original = RawFormat.OriginalLanguage(all);
        var tracks = new List<AudioTrack> { AudioTrack.Original(original) };
        tracks.AddRange(languages
            .Where(l => !l.Equals(original, StringComparison.OrdinalIgnoreCase))
            .Select(AudioTrack.Dubbed)
            .OrderBy(t => t.Title, StringComparer.CurrentCulture));
        return tracks;
    }

    private static FormatInfo Info(RawFormat video, string formatId, string? container, string? acodec, double? bitrate, long? size) =>
        new()
        {
            FormatId = formatId,
            Extension = video.Extension,
            FinalContainer = container,
            FileSize = size,
            Width = video.Width,
            Height = video.Height,
            Fps = video.Fps,
            Bitrate = bitrate,
            Vcodec = video.Vcodec,
            Acodec = acodec
        };
}
