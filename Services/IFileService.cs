using System;

namespace VideoDownlader.Services
{
    public interface IFileService
    {
        /// <summary>Создаёт уникальную временную папку для одной загрузки.</summary>
        string CreateTempFolder();

        /// <summary>Удаляет папку, если она существует. Без исключений наружу.</summary>
        void DeleteFolderSafe(string folderPath);

        /// <summary>Удаляет временные папки прошлых запусков (например, оставшиеся после аварийного завершения).</summary>
        void CleanupStaleTempFolders(TimeSpan olderThan);
    }
}
