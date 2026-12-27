using System;
using System.IO;
using System.Threading;

namespace EByteVideoDownloader.Core.Storage
{
    /// <summary>
    /// Временная папка одной загрузки. Внутри лежит файл-замок, открытый эксклюзивно:
    /// пока он открыт, очистка не может удалить папку. Если программа упала, Windows сама закрывает
    /// дескриптор и удаляет замок (DeleteOnClose), и при следующем запуске папка будет убрана.
    /// </summary>
    public sealed class TempFolder : IDisposable
    {
        internal const string LockFileName = ".lock";

        private readonly TempFolderService _owner;
        private FileStream? _lock;

        internal TempFolder(TempFolderService owner, string path)
        {
            _owner = owner;
            Path = path;
            _lock = new FileStream(System.IO.Path.Combine(path, LockFileName), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }

        public string Path { get; }

        public void Dispose()
        {
            var lockStream = Interlocked.Exchange(ref _lock, null);
            if (lockStream == null)
                return;

            lockStream.Dispose();
            _owner.DeleteFolderSafe(Path);
        }
    }

    public interface ITempFolders
    {
        /// <summary>
        /// Создаёт временную папку одной загрузки. Пока объект не освобождён, её не удалит очистка,
        /// в том числе из другого экземпляра программы.
        /// </summary>
        TempFolder CreateTempFolder();

        /// <summary>Удаляет папки, оставшиеся от прошлых запусков.</summary>
        void CleanupStaleTempFolders();
    }

    public sealed class TempFolderService : ITempFolders
    {
        // Папка без замка младше этого возраста может только что создаваться другим экземпляром — не трогаем
        private static readonly TimeSpan FreshFolderGrace = TimeSpan.FromMinutes(2);

        private readonly string _baseTempRoot;

        public TempFolderService()
        {
            _baseTempRoot = Path.Combine(Path.GetTempPath(), AppPaths.FolderName);
        }

        public TempFolder CreateTempFolder()
        {
            string folder = Path.Combine(_baseTempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                return new TempFolder(this, folder);
            }
            catch
            {
                DeleteFolderSafe(folder);
                throw;
            }
        }

        public void DeleteFolderSafe(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                return;

            // Файлы могут быть ещё ненадолго заняты только что завершённым процессом или антивирусом
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (Directory.Exists(folderPath))
                        Directory.Delete(folderPath, true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(200 * (attempt + 1));
                }
            }
        }

        public void CleanupStaleTempFolders()
        {
            string[] dirs;
            try
            {
                if (!Directory.Exists(_baseTempRoot))
                    return;
                dirs = Directory.GetDirectories(_baseTempRoot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            foreach (var dir in dirs)
            {
                try
                {
                    string lockFile = Path.Combine(dir, TempFolder.LockFileName);
                    if (File.Exists(lockFile))
                    {
                        // Замок открыт идущей загрузкой — удаление не удастся, папку пропускаем
                        File.Delete(lockFile);
                    }
                    else if (DateTime.Now - Directory.GetCreationTime(dir) < FreshFolderGrace)
                    {
                        continue;
                    }

                    Directory.Delete(dir, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // занята — пропускаем
                }
            }
        }
    }
}
