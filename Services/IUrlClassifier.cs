namespace VideoDownlader.Services
{
    public interface IUrlClassifier
    {
        bool IsYouTubeUrl(string url);
        bool IsYouTubePlaylist(string url);
        bool IsWatchUrl(string url);

        bool IsTwitchClip(string url);
    }
}