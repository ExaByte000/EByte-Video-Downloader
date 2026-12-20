using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VideoDownlader.Services
{
    /// <summary>Проверка папки загрузки, введённой пользователем вручную или выбранной в диалоге.</summary>
    public static class DestinationValidator
    {
        /// <summary>Предупреждаем, если на диске осталось меньше этого объёма.</summary>
        public const long LowSpaceBytes = 2L * 1024 * 1024 * 1024;

        // Имена устройств DOS: папку «CON» Windows создаёт, но потом её не удалить обычными средствами
        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
        };

        public static bool TryPrepare(string? input, out string fullPath, out string? error, out string? warning)
        {
            fullPath = string.Empty;
            error = null;
            warning = null;

            string text = (input ?? string.Empty).Trim().Trim('"').Trim();
            if (text.Length == 0)
            {
                error = "Выберите папку загрузки.";
                return false;
            }

            // %USERPROFILE%\Videos и подобное
            text = Environment.ExpandEnvironmentVariables(text);

            if (!Path.IsPathFullyQualified(text))
            {
                // «Videos» или «\Videos» зависели бы от текущей папки программы — непредсказуемо
                error = $"«{text}»: укажите полный путь, например C:\\Users\\{Environment.UserName}\\Videos.";
                return false;
            }

            if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                error = $"«{text}»: такие пути не поддерживаются. Укажите обычный путь, например C:\\Videos.";
                return false;
            }

            try
            {
                fullPath = Path.GetFullPath(text);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
            {
                error = $"«{text}»: некорректный путь ({ex.Message}).";
                return false;
            }

            if (fullPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || fullPath.IndexOfAny(new[] { '*', '?', '<', '>', '|' }) >= 0)
            {
                error = $"«{fullPath}»: путь содержит недопустимые символы.";
                return false;
            }

            // Проверяем и исходный текст: GetFullPath молча отрезает точки и пробелы в конце («C:\abc.» → «C:\abc»),
            // и пользователь получил бы папку не с тем именем, которое вводил
            string? badPart = FindInvalidSegment(Path.TrimEndingDirectorySeparator(text)) ?? FindInvalidSegment(fullPath);
            if (badPart != null)
            {
                error = $"«{fullPath}»: имя «{badPart}» нельзя использовать в Windows (зарезервировано или заканчивается точкой/пробелом).";
                return false;
            }

            if (File.Exists(fullPath))
            {
                error = $"«{fullPath}» — это файл, а не папка.";
                return false;
            }

            string? root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                error = $"Диск «{root}» недоступен (не подключён или отсутствует).";
                return false;
            }

            if (IsSystemFolder(fullPath))
            {
                error = $"«{fullPath}» — системная папка. Выберите другую, например «Загрузки» или «Видео».";
                return false;
            }

            try
            {
                Directory.CreateDirectory(fullPath);

                // Проверяем права на запись реальным файлом: атрибуты папки об этом не говорят
                string probe = Path.Combine(fullPath, ".vd-write-test-" + Guid.NewGuid().ToString("N"));
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                }
            }
            catch (UnauthorizedAccessException)
            {
                error = $"Нет прав на запись в «{fullPath}». Выберите другую папку.";
                return false;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
            {
                error = $"Не удалось подготовить папку «{fullPath}»: {ex.Message}";
                return false;
            }

            try
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < LowSpaceBytes)
                    warning = $"На диске {drive.Name} осталось мало места: {Formatting.Size(drive.AvailableFreeSpace)}.";
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                // сетевые пути и т.п. — свободное место не узнать, это не ошибка
            }

            return true;
        }

        private static string? FindInvalidSegment(string fullPath)
        {
            string root = Path.GetPathRoot(fullPath) ?? string.Empty;
            foreach (var segment in fullPath[root.Length..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment.EndsWith('.') || segment.EndsWith(' '))
                    return segment;

                // «CON», «con.txt», «NUL .mp4» — всё это устройство, а не имя
                string stem = segment.Split('.')[0].TrimEnd();
                if (ReservedNames.Contains(stem))
                    return segment;
            }
            return null;
        }

        private static bool IsSystemFolder(string path)
        {
            string normalized = Path.TrimEndingDirectorySeparator(path);
            var forbidden = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                }
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(Path.TrimEndingDirectorySeparator);

            return forbidden.Any(f =>
                normalized.Equals(f, StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }
    }
}
