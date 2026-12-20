using System;
using System.IO;

namespace VideoDownlader.Services
{
    public sealed class FileService : IFileService
    {
        private readonly string _baseTempRoot;

        public FileService()
        {
            _baseTempRoot = Path.Combine(Path.GetTempPath(), "VideoDownloader");
        }

        public string CreateTempFolder()
        {
            string folder = Path.Combine(_baseTempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        public void DeleteFolderSafe(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                return;

            // Файлы могут быть ещё ненадолго заняты только что завершённым процессом — пробуем несколько раз
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Directory.Exists(folderPath))
                        Directory.Delete(folderPath, true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(300);
                }
            }
        }

        public void CleanupStaleTempFolders(TimeSpan olderThan)
        {
            try
            {
                if (!Directory.Exists(_baseTempRoot))
                    return;

                var threshold = DateTime.Now - olderThan;
                foreach (var dir in Directory.GetDirectories(_baseTempRoot))
                {
                    try
                    {
                        if (Directory.GetLastWriteTime(dir) < threshold)
                            Directory.Delete(dir, true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // папка занята другим экземпляром программы — пропускаем
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
