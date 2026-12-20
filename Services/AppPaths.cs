using System;
using System.IO;

namespace VideoDownlader.Services
{
    /// <summary>Где программа хранит свои файлы.</summary>
    public static class AppPaths
    {
        private static readonly Lazy<string> LogsFolderLazy = new(ResolveLogsFolder);

        /// <summary>Настройки, история и вход в YouTube: %LOCALAPPDATA%\VideoDownlader.</summary>
        public static string DataFolder { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoDownlader");

        /// <summary>
        /// Логи — в папке «logs» рядом с программой, чтобы их было легко найти.
        /// Если туда нельзя писать (например, программа лежит в Program Files) — в папке данных.
        /// </summary>
        public static string LogsFolder => LogsFolderLazy.Value;

        private static string ResolveLogsFolder()
        {
            string preferred = Path.Combine(AppContext.BaseDirectory, "logs");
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
}
