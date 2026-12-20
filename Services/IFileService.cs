using System;

namespace VideoDownlader.Services
{
    public interface IFileService
    {
        /// <summary>
        /// Создаёт уникальную временную папку для одной загрузки. Пока объект не освобождён, папка
        /// помечена как занятая и не будет удалена очисткой (в том числе из другого экземпляра программы).
        /// Dispose удаляет папку.
        /// </summary>
        TempFolder CreateTempFolder();

        /// <summary>Удаляет папку, если она существует. Без исключений наружу.</summary>
        void DeleteFolderSafe(string folderPath);

        /// <summary>
        /// Удаляет временные папки, оставшиеся от прошлых запусков (аварийное закрытие, выключение ПК).
        /// Папки, занятые идущими загрузками, не трогает.
        /// </summary>
        void CleanupStaleTempFolders();
    }
}
