using System;

namespace VideoDownlader.Services
{
    public sealed class UrlClassifier : IUrlClassifier
    {
        public bool IsYouTubeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            var s = url.ToLowerInvariant();
            return s.Contains("youtube.com") || s.Contains("youtu.be");
        }

        public bool IsYouTubePlaylist(string url)
        {
            if (!IsYouTubeUrl(url))
                return false;

            try
            {
                var uri = new Uri(url);
                var path = (uri.AbsolutePath ?? string.Empty).ToLowerInvariant();

                // Только явные playlist-страницы считаем плейлистами
                // Примеры: https://www.youtube.com/playlist?list=XXX или /playlist/...
                if (path.Contains("/playlist"))
                    return uri.Query.IndexOf("list=", StringComparison.OrdinalIgnoreCase) >= 0;

                // Не считаем video-in-playlist (watch?v=...&list=...) плейлистом
                return false;
            }
            catch
            {
                // Фоллбек: считаем плейлистом только если явно присутствует "/playlist?list="
                return url.ToLowerInvariant().Contains("/playlist?list=");
            }
        }

        public bool IsWatchUrl(string url)
        {
            if (!IsYouTubeUrl(url))
                return false;

            try
            {
                var uri = new Uri(url);
                var path = (uri.AbsolutePath ?? string.Empty).ToLowerInvariant();

                // Полный путь /watch с query содержащим v=
                if (path.EndsWith("/watch", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(uri.Query))
                    return uri.Query.IndexOf("v=", StringComparison.OrdinalIgnoreCase) >= 0;

                // short url youtu.be/<id> -- считаем одиночным видео
                if (uri.Host?.ToLowerInvariant().Contains("youtu.be") == true)
                    return true;

                // На всякий случай ищем watch?v= в строке
                return url.IndexOf("watch?v=", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                // При ошибке парсинга — фоллбек: только проверяем наличие watch?v= (и мы уже убедились, что это YouTube)
                return url.IndexOf("watch?v=", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public bool IsTwitchClip(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            try
            {
                var uri = new Uri(url);
                // Twitch-клипы содержат /clip/ в пути
                return uri.Host.ToLowerInvariant().Contains("twitch.tv") &&
                       uri.AbsolutePath.ToLowerInvariant().Contains("/clip/");
            }
            catch
            {
                // fallback: простая проверка строки
                return url.ToLowerInvariant().Contains("twitch.tv") && url.ToLowerInvariant().Contains("/clip/");
            }
        }
    }


}