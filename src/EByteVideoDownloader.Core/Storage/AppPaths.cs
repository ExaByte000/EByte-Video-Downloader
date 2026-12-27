namespace EByteVideoDownloader.Core.Storage;

/// <summary>Где программа хранит свои файлы.</summary>
public static class AppPaths
{
    public const string FolderName = "EByteVideoDownloader";
    private const string OldFolderName = "VideoDownlader";

    private static readonly Lazy<string> LogsFolderLazy = new(ResolveLogsFolder);

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Настройки, история и вход в YouTube.</summary>
    public static string DataFolder { get; } = Path.Combine(LocalAppData, FolderName);

    /// <summary>
    /// Логи — в папке «logs» рядом с программой, чтобы их было легко найти.
    /// Если туда нельзя писать — в папке данных.
    /// </summary>
    public static string LogsFolder => LogsFolderLazy.Value;

    /// <summary>
    /// Корень установленной программы или null, если она запущена из обычной папки. Velopack кладёт программу
    /// в «корень\current» и при обновлении заменяет её целиком, поэтому всё изменяемое держим в корне.
    /// </summary>
    public static string? InstallRoot(string appFolder)
    {
        var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(appFolder));
        return folder.Name.Equals("current", StringComparison.OrdinalIgnoreCase) && folder.Parent != null
               && File.Exists(Path.Combine(folder.Parent.FullName, "Update.exe"))
            ? folder.Parent.FullName
            : null;
    }

    /// <summary>
    /// Переносит настройки, историю и вход из папки прежнего названия программы. Вызывается один раз
    /// при запуске; если новая папка уже есть, ничего не делает.
    /// </summary>
    public static void MigrateFromOldName() => Migrate(Path.Combine(LocalAppData, OldFolderName), DataFolder);

    public static void Migrate(string oldFolder, string newFolder)
    {
        try
        {
            if (!Directory.Exists(oldFolder) || Directory.Exists(newFolder))
                return;

            Directory.CreateDirectory(newFolder);
            foreach (var name in new[] { "settings.json", "history.json" })
            {
                string source = Path.Combine(oldFolder, name);
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(newFolder, name));
            }

            // Вход переносим, а не копируем: вторая копия осталась бы на диске после кнопки «Выйти»
            string cookies = Path.Combine(oldFolder, "youtube-cookies.bin");
            if (File.Exists(cookies))
                File.Move(cookies, Path.Combine(newFolder, "youtube-cookies.bin"));
            string browser = Path.Combine(oldFolder, "LoginBrowser");
            if (Directory.Exists(browser))
                Directory.Move(browser, Path.Combine(newFolder, "LoginBrowser"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("Не удалось перенести настройки: " + ex.Message);
        }
    }

    private static string ResolveLogsFolder()
    {
        string preferred = Path.Combine(InstallRoot(AppContext.BaseDirectory) ?? AppContext.BaseDirectory, "logs");
        if (CanWrite(preferred))
            return preferred;

        string fallback = Path.Combine(DataFolder, "logs");
        try
        {
            Directory.CreateDirectory(fallback);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return fallback;
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
