namespace VideoDownlader.Services
{
    public interface ISettingsService
    {
        string? LastPath { get; set; }
        int MaxParallel { get; set; }
        string? QualityKey { get; set; }
        bool WholePlaylist { get; set; }

        /// <summary>Сообщение для пользователя, если настройки пришлось сбросить.</summary>
        string? LoadWarning { get; }

        void Save();
    }
}
