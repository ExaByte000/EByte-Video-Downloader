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
    private readonly IUrlClassifier _urls;

    public YtDlpDownloader(ToolPaths tools, YtDlpRunner runner, ITempFolders temp, ICookieSource cookies, IErrorExplainer errors,
        IUrlClassifier urls)
    {
        _tools = tools;
        _runner = runner;
        _temp = temp;
        _cookies = cookies;
        _errors = errors;
        _urls = urls;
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
            var args = YtDlpArguments.Download(request, temp.Path, _tools.FfmpegFolder, _urls.IsYouTubeUrl(request.Url) ? TryWriteCookies(temp.Path) : null);
            string stage = YtDlpArguments.StageFolder(temp.Path);
            void Handle(string line)
            {
                if (!line.StartsWith(YtDlpArguments.FilePrefix, StringComparison.Ordinal))
                    output.Handle(line);
                else if (MoveToDestination(line[YtDlpArguments.FilePrefix.Length..], stage, request.DestinationFolder) is { } error)
                    output.Handle("ERROR: " + error);
            }

            int exitCode = await _runner.RunAsync(args, Handle, cancellationToken).ConfigureAwait(false);

            if (exitCode == 0 && output.ErrorCount > 0 && request.Quality.Converts)
                exitCode = 1;   // готовый файл не удалось перенести в папку пользователя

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

    /// <summary>Переносит готовый файл (с подпапкой плейлиста). Возвращает текст ошибки или null.</summary>
    private static string? MoveToDestination(string file, string stage, string destination)
    {
        try
        {
            string relative = Path.GetRelativePath(stage, file);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                return Loc.F("Yt_MoveFailed", file);

            string target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Loc.F("Yt_MoveFailed", ex.Message);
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
