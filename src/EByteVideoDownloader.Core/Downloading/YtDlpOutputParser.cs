using System.Globalization;
using System.Text.RegularExpressions;

namespace EByteVideoDownloader.Core.Downloading;

/// <summary>Превращает строки вывода одной загрузки в события и запоминает её итоги.</summary>
public sealed class YtDlpOutputParser
{
    private static readonly Regex PlaylistStartRx = new(@"^\[download\] Downloading playlist: (.+)$", RegexOptions.Compiled);
    private static readonly Regex PlaylistItemRx = new(@"^\[download\] Downloading item (\d+) of (\d+)", RegexOptions.Compiled);
    private static readonly Regex DestinationRx = new(@"^\[download\] Destination: (.+)$", RegexOptions.Compiled);
    private static readonly Regex AlreadyDownloadedRx = new(@"^\[download\] (.+) has already been downloaded", RegexOptions.Compiled);
    // Служебные сетевые шаги экстракторов — в лог не пишем
    private static readonly Regex NoiseRx = new(@"^\[(?!info\]|download\])[^\]]+\] (Extracting URL:|[^:]+: Downloading )", RegexOptions.Compiled);
    private static readonly Regex FormatSuffixRx = new(@"\.f[\w-]+$", RegexOptions.Compiled);
    private static readonly Regex IdSuffixRx = new(@"\s\[[^\]]+\](\s\d{2,5}p)?$", RegexOptions.Compiled);
    private static readonly Regex IndexPrefixRx = new(@"^\d+ - ", RegexOptions.Compiled);

    private readonly IDownloadListener _listener;
    private readonly object _sync = new();   // stdout и stderr читаются параллельно

    public YtDlpOutputParser(IDownloadListener listener) => _listener = listener;

    public bool IsPlaylist { get; private set; }
    public int FilesStarted { get; private set; }
    public int ErrorCount { get; private set; }
    public string? LastError { get; private set; }

    public void Handle(string line)
    {
        lock (_sync)
            Process(line);
    }

    private void Process(string line)
    {
        if (line.StartsWith(YtDlpArguments.ProgressPrefix, StringComparison.Ordinal))
        {
            if (ParseProgress(line[YtDlpArguments.ProgressPrefix.Length..]) is { } progress)
                _listener.OnProgress(progress);
            return;
        }

        Match m;
        if (line.StartsWith("ERROR:", StringComparison.Ordinal))
        {
            ErrorCount++;
            LastError = line["ERROR:".Length..].Trim();
            _listener.OnError(LastError);
        }
        else if ((m = PlaylistStartRx.Match(line)).Success)
        {
            IsPlaylist = true;
            _listener.OnPlaylistStarted(m.Groups[1].Value.Trim());
        }
        else if ((m = PlaylistItemRx.Match(line)).Success)
        {
            IsPlaylist = true;
            _listener.OnPlaylistItem(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                                     int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        }
        else if ((m = DestinationRx.Match(line)).Success || (m = AlreadyDownloadedRx.Match(line)).Success)
        {
            FilesStarted++;
            _listener.OnFileStarted(TitleFromPath(m.Groups[1].Value, IsPlaylist));
        }
        else if (line.StartsWith("[ExtractAudio]", StringComparison.Ordinal) || line.StartsWith("[Merger]", StringComparison.Ordinal)
                 || line.StartsWith("[VideoRemuxer]", StringComparison.Ordinal))
        {
            _listener.OnProcessing();
        }
        else if (NoiseRx.IsMatch(line) || line.StartsWith("Deleting original file", StringComparison.Ordinal))
        {
            return;
        }

        _listener.OnOutput(line);
    }

    private static DownloadProgress? ParseProgress(string text)
    {
        var parts = text.Split('|');
        if (parts.Length < 5)
            return null;

        double? eta = ParseNumber(parts[4]);
        return new DownloadProgress(
            ParseNumber(parts[0]),
            ParseNumber(parts[1]) ?? ParseNumber(parts[2]),
            ParseNumber(parts[3]),
            eta is >= 0 and < int.MaxValue ? (int)eta.Value : null);
    }

    // yt-dlp пишет "NA", если значение неизвестно
    private static double? ParseNumber(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0
            ? v
            : null;

    private static string TitleFromPath(string path, bool isPlaylist)
    {
        string name;
        try
        {
            name = Path.GetFileName(path.Trim().Trim('"'));
        }
        catch (ArgumentException)
        {
            return path;
        }

        if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            name = name[..^5];
        name = Path.GetFileNameWithoutExtension(name);
        name = FormatSuffixRx.Replace(name, string.Empty);   // ".f137" — отдельная дорожка до склейки
        name = IdSuffixRx.Replace(name, string.Empty);       // " [id] 1080p"
        if (isPlaylist)
            name = IndexPrefixRx.Replace(name, string.Empty); // "3 - "
        return name.Length > 0 ? name : path;
    }
}
