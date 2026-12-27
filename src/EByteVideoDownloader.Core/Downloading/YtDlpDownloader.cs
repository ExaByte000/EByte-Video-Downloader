using System.ComponentModel;
using System.Diagnostics;

namespace EByteVideoDownloader.Core.Downloading;

/// <summary>Одна загрузка: временная папка → аргументы → процесс → разбор вывода → итог.</summary>
public sealed class YtDlpDownloader : IDownloader
{
    private readonly ToolPaths _tools;
    private readonly YtDlpRunner _runner;
    private readonly ITempFolders _temp;
    private readonly ICookieSource _cookies;
    private readonly IErrorExplainer _errors;

    public YtDlpDownloader(ToolPaths tools, YtDlpRunner runner, ITempFolders temp, ICookieSource cookies, IErrorExplainer errors)
    {
        _tools = tools;
        _runner = runner;
        _temp = temp;
        _cookies = cookies;
        _errors = errors;
    }

    public async Task<DownloadResult> DownloadAsync(DownloadRequest request, IDownloadListener listener,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(listener);

        var output = new YtDlpOutputParser(listener);
        TempFolder temp;
        try
        {
            temp = _temp.CreateTempFolder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(Loc.F("Yt_NoTemp", ex.Message));
        }

        try
        {
            if (!_tools.HasYtDlp)
                return Failure(Loc.F("Yt_NotFound", _tools.YtDlp));

            // Файл с куки лежит во временной папке и удаляется вместе с ней
            var args = YtDlpArguments.Download(request, temp.Path, _tools.FfmpegFolder, TryWriteCookies(temp.Path));
            int exitCode = await _runner.RunAsync(args, output.Handle, cancellationToken).ConfigureAwait(false);

            if (exitCode == 0)
                return new DownloadResult(DownloadOutcome.Success, 0, output.ErrorCount, output.LastError);

            var outcome = output.IsPlaylist && output.FilesStarted > 0
                ? DownloadOutcome.PartialSuccess
                : DownloadOutcome.Failed;
            return new DownloadResult(outcome, exitCode, output.ErrorCount,
                _errors.Explain(output.LastError) ?? Loc.F("Yt_ExitCode", exitCode));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DownloadResult(DownloadOutcome.Canceled, -1, output.ErrorCount, output.LastError);
        }
        catch (Win32Exception ex)
        {
            return Failure(Loc.F("Yt_StartFailed", ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Failure(Loc.F("Yt_RunFailed", ex.Message));
        }
        finally
        {
            // В фоне: удаление больших .part-файлов на медленном диске занимает время
            _ = Task.Run(temp.Dispose);
        }
    }

    private static DownloadResult Failure(string message) => new(DownloadOutcome.Failed, -1, 1, message);

    private string? TryWriteCookies(string folder)
    {
        try
        {
            return _cookies.WriteForYtDlp(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("Не удалось подготовить куки: " + ex.Message);
            return null;
        }
    }
}
