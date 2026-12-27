using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace EByteVideoDownloader.Core.Processes;

/// <summary>Запуск процессов yt-dlp: общие аргументы, чтение вывода, отмена.</summary>
public sealed class YtDlpRunner
{
    private const int MaxLineChars = 16 * 1024;
    private const int MaxStderrChars = 64 * 1024;

    // --ignore-config: личный конфиг yt-dlp не должен ломать программу своим -o или -f.
    // --no-plugin-dirs: не подгружать чужие плагины из профиля пользователя.
    // --encoding utf-8: иначе yt-dlp пишет в cp1251 и кириллица ломается.
    private static readonly string[] CommonArgs = { "--encoding", "utf-8", "--ignore-config", "--no-plugin-dirs" };

    private readonly ToolPaths _tools;

    public YtDlpRunner(ToolPaths tools) => _tools = tools;

    /// <summary>Выполняет yt-dlp до конца, отдавая вывод построчно.</summary>
    public async Task<int> RunAsync(IEnumerable<string> args, Action<string> onLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var process = Start(args);
        var stdout = PumpAsync(process.StandardOutput, onLine);
        var stderr = PumpAsync(process.StandardError, onLine);

        // Отмена синхронно убивает дерево процессов (yt-dlp + ffmpeg), даже если приложение закрывается
        using (cancellationToken.Register(() => KillTree(process)))
        {
            // Ждём и выхода процесса, и конца вывода: после этого файлы точно освобождены
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    /// <summary>Читает только первую строку вывода и останавливает процесс. Stderr — хвост для разбора ошибки.</summary>
    public async Task<(string? Line, string Error)> ReadFirstLineAsync(IEnumerable<string> args, int maxChars,
        CancellationToken cancellationToken)
    {
        using var process = Start(args);
        var stderr = ReadTailAsync(process.StandardError);
        string? line;
        try
        {
            line = await ReadLimitedLineAsync(process.StandardOutput, maxChars, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            KillTree(process);
            await WaitQuietlyAsync(process).ConfigureAwait(false);
        }

        return (line, line == null ? await stderr.ConfigureAwait(false) : string.Empty);
    }

    private Process Start(IEnumerable<string> args)
    {
        var startInfo = new ProcessStartInfo(_tools.YtDlp)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // ArgumentList сам экранирует кавычки и пробелы в ссылках и путях
        foreach (var arg in CommonArgs)
            startInfo.ArgumentList.Add(arg);
        if (_tools.Deno != null)
        {
            // Без JS-движка YouTube отдаёт вместо видео только превью
            startInfo.ArgumentList.Add("--js-runtimes");
            startInfo.ArgumentList.Add("deno:" + _tools.Deno);
        }
        foreach (var arg in args)
            startInfo.ArgumentList.Add(arg);

        // Переменные Python из окружения пользователя не должны влиять на yt-dlp
        startInfo.Environment.Remove("PYTHONPATH");
        startInfo.Environment.Remove("PYTHONHOME");
        startInfo.Environment.Remove("PYTHONSTARTUP");

        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            throw;
        }

        // Если программа упадёт или её убьют, Windows сама завершит yt-dlp и ffmpeg
        ChildProcessJob.Attach(process);
        return process;
    }

    // Читаем кусками: ReadLine сначала накопил бы в памяти всю строку, какой бы длинной она ни была
    private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
    {
        var line = new StringBuilder();
        var buffer = new char[4096];
        bool cut = false;
        int read;
        do
        {
            read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
            for (int i = 0; i < read; i++)
            {
                if (buffer[i] == '\n')
                    Flush();
                else if (line.Length < MaxLineChars)
                    line.Append(buffer[i]);
                else
                    cut = true;
            }
        } while (read > 0);
        Flush();

        void Flush()
        {
            string text = line.ToString().TrimEnd('\r') + (cut ? " …" : string.Empty);
            line.Clear();
            cut = false;
            if (text.Length == 0)
                return;
            try
            {
                onLine(text);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Ошибка обработки вывода yt-dlp: " + ex);
            }
        }
    }
    /// <summary>Читает первую строку, не накапливая в памяти больше maxChars символов.</summary>
    private static async Task<string?> ReadLimitedLineAsync(StreamReader reader, int maxChars, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        var buffer = new char[8192];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return sb.Length > 0 ? sb.ToString() : null;

            int newline = Array.IndexOf(buffer, '\n', 0, read);
            if (newline >= 0)
                return sb.Append(buffer, 0, newline).ToString().TrimEnd('\r');

            sb.Append(buffer, 0, read);
            if (sb.Length > maxChars)
                throw new InvalidOperationException(Loc.T("Yt_TooBig"));
        }
    }

    private static async Task<string> ReadTailAsync(StreamReader reader)
    {
        var sb = new StringBuilder();
        var buffer = new char[4096];
        int read;
        try
        {
            while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                sb.Append(buffer, 0, read);
                if (sb.Length > MaxStderrChars)
                    sb.Remove(0, sb.Length - MaxStderrChars);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
        return sb.ToString();
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // процесс уже завершился
        }
    }

    private static async Task WaitQuietlyAsync(Process process)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
