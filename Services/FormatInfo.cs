using System;

namespace VideoDownlader.Services
{
    public sealed class FormatInfo
    {
        /// <summary>
        /// ID формата для передачи в yt-dlp (может быть комбинация типа "137+140")
        /// </summary>
        public string? FormatId { get; init; }

        /// <summary>
        /// Исходное расширение формата из yt-dlp
        /// </summary>
        public string? Extension { get; init; }

        /// <summary>
        /// Финальный контейнер после слияния видео и аудио
        /// </summary>
        public string? FinalContainer { get; init; }

        public string? FormatNote { get; init; }
        public long? FileSize { get; init; }
        public int? Width { get; init; }
        public int? Height { get; init; }
        public double? Bitrate { get; init; }

        /// <summary>
        /// Видеокодек (например: h264, vp9, av1)
        /// </summary>
        public string? Vcodec { get; init; }

        /// <summary>
        /// Аудиокодек (например: aac, opus)
        /// </summary>
        public string? Acodec { get; init; }

        /// <summary>
        /// Дружественное имя видеокодека для отображения
        /// </summary>
        public string VideoCodecDisplay => GetCodecDisplay(Vcodec);

        /// <summary>
        /// Дружественное имя аудиокодека для отображения
        /// </summary>
        public string AudioCodecDisplay => GetCodecDisplay(Acodec);

        public double? AspectRatio { get; init; }
        public double? Fps { get; init; }

        /// <summary>
        /// Указывает, что это аудио-only формат
        /// </summary>
        public bool IsAudioOnly => HasAudio && !HasVideo;

        /// <summary>
        /// Указывает, что это видео-only формат (без аудио)
        /// </summary>
        public bool IsVideoOnly => HasVideo && !HasAudio;

        public bool IsPortrait => Width.HasValue && Height.HasValue && Height > Width;

        private bool HasVideo => !string.IsNullOrEmpty(Vcodec) && !Vcodec.Equals("none", StringComparison.OrdinalIgnoreCase);
        private bool HasAudio => !string.IsNullOrEmpty(Acodec) && !Acodec.Equals("none", StringComparison.OrdinalIgnoreCase);

        public override string ToString()
        {
            // Формат: КОНТЕЙНЕР - КАЧЕСТВО - КОДЕК - РАЗМЕР
            // Пример: MKV - 1920p - H.264 - 300MB

            string container = (FinalContainer ?? Extension ?? "не найден").ToUpperInvariant();

            // Качество: для вертикальных видео ориентируемся на меньшую сторону кадра (1080x1920 — это 1080p)
            int? shortSide = Width.HasValue && Height.HasValue ? Math.Min(Width.Value, Height.Value) : Height;
            string quality = shortSide.HasValue ? FormatResolution(shortSide.Value) : "качество не найдено";

            if (Width.HasValue && Height.HasValue)
                quality += IsPortrait ? " (Portrait)" : " (Landscape)";

            if (Fps.HasValue)
                quality += $" {Fps.Value:0.##}fps";

            // Кодек
            string codec;

            if (IsAudioOnly)
            {
                codec = AudioCodecDisplay;
                quality = "Audio";
            }
            else if (HasVideo && HasAudio)
            {
                codec = $"{VideoCodecDisplay}/{AudioCodecDisplay}";
            }
            else if (HasVideo && !HasAudio)
            {
                codec = $"{VideoCodecDisplay}/без аудио";
            }
            else
            {
                codec = "кодек не найден";
            }

            // Размер
            string size = FileSize.HasValue ? "~" + Formatting.Size(FileSize.Value) : "размер неизвестен";

            return $"{container} - {quality} - {codec} - {size}";
        }

        private static string FormatResolution(int lines)
        {
            return lines switch
            {
                >= 4320 => $"{lines}p (8K)",
                >= 2160 => $"{lines}p (4K)",
                >= 1440 => $"{lines}p (2K)",
                _ => $"{lines}p"
            };
        }

        private static string GetCodecDisplay(string? codec)
        {
            if (string.IsNullOrWhiteSpace(codec) || codec.Equals("none", StringComparison.OrdinalIgnoreCase))
                return "none";

            string lower = codec.ToLowerInvariant();

            // Видеокодеки
            if (lower.Contains("avc") || lower.Contains("h264") || lower.Equals("h.264"))
                return "H.264";
            if (lower.Contains("hevc") || lower.Contains("h265") || lower.Contains("hev1") || lower.Equals("h.265"))
                return "H.265";
            if (lower.Contains("vp9") || lower.Contains("vp09"))
                return "VP9";
            if (lower.Contains("av1") || lower.Contains("av01"))
                return "AV1";

            // Аудиокодеки
            if (lower.Contains("aac") || lower.Contains("mp4a"))
                return "AAC";
            if (lower.Contains("opus"))
                return "Opus";
            if (lower.Contains("mp3"))
                return "MP3";
            if (lower.Contains("vorbis"))
                return "Vorbis";

            // Если не распознали, возвращаем как есть
            return codec;
        }
    }
}
