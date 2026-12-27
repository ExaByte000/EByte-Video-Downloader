// Тесты сверяют русские тексты и меняют общее состояние, поэтому идут по очереди
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace EByteVideoDownloader.Tests;

internal static class TestLanguage
{
    // Тесты сверяют русские тексты на любой системе
    [System.Runtime.CompilerServices.ModuleInitializer]
    public static void Init() => Loc.Instance.Culture = Languages.Resolve(Languages.Russian, System.Globalization.CultureInfo.CurrentUICulture);
}

/// <summary>Отдельная временная папка на один тест. Настоящие настройки пользователя тесты не трогают.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vd_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class RecordingListener : IDownloadListener
{
    private readonly object _sync = new();

    public List<string> Output { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Files { get; } = new();
    public List<(int Index, int Count)> Items { get; } = new();
    public List<DownloadProgress> Progress { get; } = new();
    public string? Playlist { get; private set; }

    public IEnumerable<string> Args
    {
        get { lock (_sync) return Output.Where(l => l.StartsWith("ARG:")).Select(l => l[4..]).ToList(); }
    }

    public void OnOutput(string line) { lock (_sync) Output.Add(line); }
    public void OnPlaylistStarted(string title) => Playlist = title;
    public void OnPlaylistItem(int index, int count) { lock (_sync) Items.Add((index, count)); }
    public void OnFileStarted(string title) { lock (_sync) Files.Add(title); }
    public void OnProgress(DownloadProgress progress) { lock (_sync) Progress.Add(progress); }
    public int Processing { get; private set; }
    public void OnProcessing() { lock (_sync) Processing++; }
    public void OnError(string message) { lock (_sync) Errors.Add(message); }

    public string? FindLine(string prefix) { lock (_sync) return Output.FirstOrDefault(l => l.StartsWith(prefix)); }
}

public sealed class NullLogger : ILogger
{
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message) { }
}

/// <summary>Загрузчик для тестов очереди: загрузка «идёт», пока тест сам её не завершит.</summary>
public sealed class ManualDownloader : IDownloader
{
    public List<TaskCompletionSource<DownloadResult>> Running { get; } = new();
    public List<DownloadRequest> Requests { get; } = new();
    public bool Throw { get; set; }

    public Task<DownloadResult> DownloadAsync(DownloadRequest request, IDownloadListener listener, CancellationToken cancellationToken)
    {
        if (Throw)
            throw new InvalidOperationException("boom");

        var tcs = new TaskCompletionSource<DownloadResult>();
        cancellationToken.Register(() => tcs.TrySetResult(new DownloadResult(DownloadOutcome.Canceled, -1, 0, null)));
        Requests.Add(request);
        Running.Add(tcs);
        return tcs.Task;
    }

    public void Succeed(int index) => Running[index].TrySetResult(new DownloadResult(DownloadOutcome.Success, 0, 0, null));
}

/// <summary>Собирает настоящий загрузчик вокруг поддельного yt-dlp.</summary>
public static class Fake
{
    public static readonly string Exe = Path.Combine(AppContext.BaseDirectory, "FakeYtDlp.exe");

    public static YtDlpDownloader Downloader(ICookieStore cookies, string? deno = null, string? ffmpeg = null, string? exe = null)
    {
        var tools = new ToolPaths(exe ?? Exe, ffmpeg, deno);
        return new YtDlpDownloader(tools, new YtDlpRunner(tools), new TempFolderService(), cookies, Errors(cookies, deno != null), new UrlClassifier());
    }

    public static YtDlpMediaInfoProvider Media(ICookieStore cookies)
    {
        var tools = new ToolPaths(Exe, null, null);
        return new YtDlpMediaInfoProvider(new YtDlpRunner(tools), new TempFolderService(), cookies, Errors(cookies, false),
            new FormatListBuilder(new UrlClassifier()), new UrlClassifier());
    }

    public static ErrorExplainer Errors(ICookieStore cookies, bool hasDeno) => new(() => cookies.IsSignedIn, hasDeno);
}
