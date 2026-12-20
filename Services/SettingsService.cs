namespace VideoDownlader.Services
{
    public sealed class SettingsService : ISettingsService
    {
        private static Properties.Settings S => Properties.Settings.Default;

        public string? LastPath
        {
            get => S.LastPath;
            set => S.LastPath = value;
        }

        public int MaxParallel
        {
            get => S.MaxParallel;
            set => S.MaxParallel = value;
        }

        public string? QualityKey
        {
            get => S.QualityKey;
            set => S.QualityKey = value;
        }

        public bool WholePlaylist
        {
            get => S.WholePlaylist;
            set => S.WholePlaylist = value;
        }

        public void Save() => S.Save();
    }
}
