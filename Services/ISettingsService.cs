namespace VideoDownlader.Services
{
    public interface ISettingsService
    {
        string? LastPath { get; set; }
        void Save();
    }
}