namespace VideoDownlader.Services
{
    public interface IUrlClassifier
    {
        bool IsYouTubeUrl(string url);

        /// <summary>Страница плейлиста: youtube.com/playlist?list=...</summary>
        bool IsPlaylistPage(string url);

        /// <summary>Ссылка содержит плейлист (list=), например видео внутри плейлиста.</summary>
        bool HasPlaylistParameter(string url);

        bool IsTwitchClip(string url);
    }
}
