using System.Collections.Generic;
using System.Linq;

namespace EByteVideoDownloader.Core.Formats
{
    /// <summary>
    /// Правила для определения финального контейнера на основе видео и аудио кодеков.
    /// </summary>
    public sealed class ContainerRules
    {
        private readonly List<ContainerRule> _rules;

        public ContainerRules()
        {
            _rules = new List<ContainerRule>
            {
                // MP4: H.264/H.265, AAC
                new ContainerRule
                {
                    Container = "mp4",
                    VideoCodecs = new[] { "h264", "avc", "avc1", "h.264", "h265", "hevc", "hev1", "h.265" },
                    AudioCodecs = new[] { "aac", "mp4a" },
                    Priority = 1
                },
                
                // WEBM: VP9/AV1, OPUS
                new ContainerRule
                {
                    Container = "webm",
                    VideoCodecs = new[] { "vp9", "vp09", "av1", "av01" },
                    AudioCodecs = new[] { "opus" },
                    Priority = 2
                },
                
                // MKV: H.264/H.265/VP9/AV1, AAC/OPUS (универсальный контейнер)
                new ContainerRule
                {
                    Container = "mkv",
                    VideoCodecs = new[] { "h264", "avc", "avc1", "h.264", "h265", "hevc", "hev1", "h.265", "vp9", "vp09", "av1", "av01" },
                    AudioCodecs = new[] { "aac", "mp4a", "opus" },
                    Priority = 3
                }
            };
        }

        /// <summary>
        /// Определяет финальный контейнер на основе видео и аудио кодеков.
        /// Возвращает null если комбинация не поддерживается.
        /// </summary>
        public string? GetFinalContainer(string? videoCodec, string? audioCodec)
        {
            return TryGetFinalContainer(videoCodec, audioCodec) ?? "mkv";
        }

        /// <summary>
        /// Возвращает контейнер по правилам или null, если подходящего правила нет
        /// (в отличие от GetFinalContainer, который в таком случае подставляет mkv).
        /// </summary>
        public string? TryGetFinalContainer(string? videoCodec, string? audioCodec)
        {
            if (string.IsNullOrWhiteSpace(videoCodec) && string.IsNullOrWhiteSpace(audioCodec))
                return null;

            var vcodec = NormalizeCodec(videoCodec);
            var acodec = NormalizeCodec(audioCodec);

            // Ищем правило, которое поддерживает оба кодека
            foreach (var rule in _rules.OrderBy(r => r.Priority))
            {
                bool videoMatch = string.IsNullOrEmpty(vcodec) || vcodec == "none" ||
                                  rule.VideoCodecs.Any(c => vcodec.Contains(c));

                bool audioMatch = string.IsNullOrEmpty(acodec) || acodec == "none" ||
                                  rule.AudioCodecs.Any(c => acodec.Contains(c));

                if (videoMatch && audioMatch)
                    return rule.Container;
            }

            return null;
        }

        /// <summary>
        /// Возвращает все поддерживаемые контейнеры.
        /// </summary>
        public IEnumerable<string> GetSupportedContainers()
        {
            return _rules.Select(r => r.Container).Distinct();
        }

        private static string NormalizeCodec(string? codec)
        {
            if (string.IsNullOrWhiteSpace(codec))
                return string.Empty;

            return codec.ToLowerInvariant().Trim();
        }
    }

    internal sealed class ContainerRule
    {
        public string Container { get; init; } = string.Empty;
        public string[] VideoCodecs { get; init; } = System.Array.Empty<string>();
        public string[] AudioCodecs { get; init; } = System.Array.Empty<string>();
        public int Priority { get; init; }
    }
}
