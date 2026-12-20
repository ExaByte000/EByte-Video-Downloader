namespace VideoDownlader.Services
{
    public sealed class SettingsService : ISettingsService
    {
        public string? LastPath
        {
            get => Properties.Settings.Default.LastPath;
            set => Properties.Settings.Default.LastPath = value;
        }

        public void Save()
        {
            Properties.Settings.Default.Save();
        }
    }
}