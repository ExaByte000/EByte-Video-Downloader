using System;

namespace EByteVideoDownloader.Core.Input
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

    public sealed class UrlClassifier : IUrlClassifier
    {
        public bool IsYouTubeUrl(string url)
        {
            var host = GetHost(url);
            return host != null && (HostIs(host, "youtube.com") || HostIs(host, "youtu.be") || HostIs(host, "youtube-nocookie.com"));
        }

        public bool IsPlaylistPage(string url)
        {
            if (!IsYouTubeUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return false;

            return uri.AbsolutePath.TrimEnd('/').Equals("/playlist", StringComparison.OrdinalIgnoreCase)
                   && HasQueryParameter(uri, "list");
        }

        public bool HasPlaylistParameter(string url)
        {
            return IsYouTubeUrl(url)
                   && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                   && HasQueryParameter(uri, "list");
        }

        public bool IsTwitchClip(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return false;

            var host = uri.Host.ToLowerInvariant();
            if (host == "clips.twitch.tv")
                return true;

            return HostIs(host, "twitch.tv") && uri.AbsolutePath.Contains("/clip/", StringComparison.OrdinalIgnoreCase);
        }

        private static string? GetHost(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : null;
        }

        /// <summary>Хост равен домену или является его поддоменом (m.youtube.com, www.youtube.com).</summary>
        private static bool HostIs(string host, string domain)
        {
            return host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
        }

        private static bool HasQueryParameter(Uri uri, string name)
        {
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                var key = eq >= 0 ? part[..eq] : part;
                var value = eq >= 0 ? part[(eq + 1)..] : string.Empty;
                if (key.Equals(name, StringComparison.OrdinalIgnoreCase) && value.Length > 0)
                    return true;
            }
            return false;
        }
    }
}
