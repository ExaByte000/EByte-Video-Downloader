namespace EByteVideoDownloader.Core.Processes;

/// <summary>Где лежат внешние программы. Deno и FfmpegFolder — null, если их нет рядом с приложением.</summary>
public sealed record ToolPaths(string YtDlp, string? FfmpegFolder, string? Deno)
{
    public bool HasYtDlp => File.Exists(YtDlp);

    /// <summary>
    /// Ищет программы в папке приложения. Свой ffmpeg имеет приоритет над PATH, чтобы поведение
    /// не зависело от того, что установлено на конкретном компьютере.
    /// </summary>
    /// <param name="updatableFolder">
    /// Папка для yt-dlp, который переживает обновление программы (у установленной версии); null — рядом с программой.
    /// </param>
    public static ToolPaths Locate(string appFolder, string? updatableFolder = null)
    {
        string? ffmpeg = new[] { Path.Combine(appFolder, "ffmpeg"), appFolder }
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "ffmpeg.exe")));
        string deno = Path.Combine(appFolder, "deno", "deno.exe");
        string ytDlp = Path.Combine(appFolder, "yt-dlp.exe");
        if (updatableFolder != null)
            ytDlp = KeepNewest(ytDlp, Path.Combine(updatableFolder, "yt-dlp.exe"));
        return new ToolPaths(ytDlp, ffmpeg, File.Exists(deno) ? deno : null);
    }

    /// <summary>
    /// Копирует yt-dlp из поставки, если своей копии ещё нет или в поставке он новее. Обновлённый пользователем
    /// yt-dlp не откатывается. Возвращает путь, которым нужно пользоваться.
    /// </summary>
    public static string KeepNewest(string bundled, string own)
    {
        try
        {
            if (File.Exists(bundled) && (!File.Exists(own) || VersionOf(bundled) > VersionOf(own)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(own)!);
                File.Copy(bundled, own, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // занят или нет прав — пользуемся тем, что есть
        }
        return File.Exists(own) ? own : bundled;
    }

    private static Version VersionOf(string exe) =>
        Version.TryParse(System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion, out var version)
            ? version
            : new Version(0, 0);

    public bool IsFfmpegAvailable()
    {
        if (FfmpegFolder != null)
            return true;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir.Trim('"'), "ffmpeg.exe")));
    }
}
