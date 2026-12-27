namespace EByteVideoDownloader.Core.Downloading;

public sealed class YtDlpUpdater : IToolUpdater
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    private readonly ToolPaths _tools;
    private readonly YtDlpRunner _runner;

    public YtDlpUpdater(ToolPaths tools, YtDlpRunner runner)
    {
        _tools = tools;
        _runner = runner;
    }

    public async Task<int> UpdateAsync(Action<string> onLine, CancellationToken cancellationToken)
    {
        if (!_tools.HasYtDlp)
            throw new FileNotFoundException(Loc.F("Yt_NotFound", _tools.YtDlp), _tools.YtDlp);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            return await _runner.RunAsync(new[] { "-U" }, onLine, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(Loc.T("Update_Timeout"));
        }
    }
}
