namespace EByteVideoDownloader.Core.Processes;

/// <summary>Где лежат внешние программы. Deno и FfmpegFolder — null, если их нет рядом с приложением.</summary>
public sealed record ToolPaths(string YtDlp, string? FfmpegFolder, string? Deno)
{
    public bool HasYtDlp => File.Exists(YtDlp);

    /// <summary>
    /// Ищет программы в папке приложения. Свой ffmpeg имеет приоритет над PATH, чтобы поведение
    /// не зависело от того, что установлено на конкретном компьютере.
    /// </summary>
    public static ToolPaths Locate(string appFolder)
    {
        string? ffmpeg = new[] { Path.Combine(appFolder, "ffmpeg"), appFolder }
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "ffmpeg.exe")));
        string deno = Path.Combine(appFolder, "deno", "deno.exe");
        return new ToolPaths(Path.Combine(appFolder, "yt-dlp.exe"), ffmpeg, File.Exists(deno) ? deno : null);
    }

    public bool IsFfmpegAvailable()
    {
        if (FfmpegFolder != null)
            return true;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir.Trim('"'), "ffmpeg.exe")));
    }
}
