using System.Collections.Generic;

namespace VideoDownlader.Services
{
    public interface IFileService
    {
        /// <summary>
        /// Создаёт уникальную временную папку и возвращает путь.
        /// </summary>
        string CreateTempFolder();

        /// <summary>
        /// Переносит все файлы из tempFolder в destinationFolder (перезаписывает при необходимости).
        /// </summary>
        void MoveFilesToFolder(string tempFolder, string destinationFolder);

        /// <summary>
        /// Удаляет папку, если она существует. Без исключений наружу.
        /// </summary>
        void DeleteFolderSafe(string folderPath);

        /// <summary>
        /// Возвращает список файлов в папке.
        /// </summary>
        IEnumerable<string> GetFiles(string folderPath);
    }
}