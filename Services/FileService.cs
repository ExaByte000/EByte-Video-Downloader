using System;
using System.Collections.Generic;
using System.IO;

namespace VideoDownlader.Services
{
    public sealed class FileService : IFileService
    {
        private readonly string _baseTempRoot;

        public FileService()
        {
            _baseTempRoot = Path.Combine(Path.GetTempPath(), "VideoDownloader");
            Directory.CreateDirectory(_baseTempRoot);
        }

        public string CreateTempFolder()
        {
            string folder = Path.Combine(_baseTempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        public void MoveFilesToFolder(string tempFolder, string destinationFolder)
        {
            if (string.IsNullOrWhiteSpace(tempFolder))
                throw new ArgumentException("tempFolder is empty", nameof(tempFolder));

            if (string.IsNullOrWhiteSpace(destinationFolder))
                throw new ArgumentException("destinationFolder is empty", nameof(destinationFolder));

            if (!Directory.Exists(tempFolder))
                return;

            Directory.CreateDirectory(destinationFolder);

            foreach (var file in Directory.GetFiles(tempFolder))
            {
                var fileName = Path.GetFileName(file);
                var targetPath = Path.Combine(destinationFolder, fileName);
                // Перезаписываем если существует
                File.Move(file, targetPath, true);
            }
        }

        public void DeleteFolderSafe(string folderPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folderPath))
                    return;

                if (Directory.Exists(folderPath))
                    Directory.Delete(folderPath, true);
            }
            catch
            {
                // намеренно игнорируем ошибки удаления
            }
        }

        public IEnumerable<string> GetFiles(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return Array.Empty<string>();

            return Directory.GetFiles(folderPath);
        }
    }
}
