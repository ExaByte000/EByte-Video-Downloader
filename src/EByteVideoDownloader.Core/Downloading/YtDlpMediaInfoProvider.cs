using System.Text.Json;

namespace EByteVideoDownloader.Core.Downloading;

public sealed class YtDlpMediaInfoProvider : IMediaInfoProvider
{
    // Одна строка JSON видео обычно 0.1–3 МБ
    private const int MaxJsonChars = 64 * 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private readonly YtDlpRunner _runner;
    private readonly ITempFolders _temp;
    private readonly ICookieSource _cookies;
    private readonly IErrorExplainer _errors;
    private readonly FormatListBuilder _formats;
    private readonly IUrlClassifier _urls;

    public YtDlpMediaInfoProvider(YtDlpRunner runner, ITempFolders temp, ICookieSource cookies, IErrorExplainer errors,
        FormatListBuilder formats, IUrlClassifier urls)
    {
        _runner = runner;
        _temp = temp;
        _cookies = cookies;
        _errors = errors;
        _formats = formats;
        _urls = urls;
    }

    public async Task<MediaInfo> GetMediaInfoAsync(string url, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
            return new MediaInfo(null, Array.Empty<FormatInfo>());

        // Куки нужны и здесь: без них YouTube может просить подтвердить, что вы не бот
        using var temp = _urls.IsYouTubeUrl(url) && _cookies.IsSignedIn ? _temp.CreateTempFolder() : null;
        var args = YtDlpArguments.MediaInfo(url, temp != null ? _cookies.WriteForYtDlp(temp.Path) : null);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        string? json;
        string error;
        try
        {
            (json, error) = await _runner.ReadFirstLineAsync(args, MaxJsonChars, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(Loc.T("Yt_Timeout"));
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException(_errors.Explain(LastErrorLine(error)) ?? Loc.T("Yt_NoData"));

        try
        {
            using var doc = JsonDocument.Parse(json);
            return _formats.Build(doc.RootElement, url);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(Loc.T("Yt_BadAnswer"));
        }
    }

    private static string? LastErrorLine(string stderr)
    {
        var lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var error = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal));
        return error != null ? error["ERROR:".Length..].Trim() : lines.LastOrDefault();
    }
}
