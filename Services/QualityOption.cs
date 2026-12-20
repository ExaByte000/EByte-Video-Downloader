using System.Collections.Generic;
using System.Linq;

namespace VideoDownlader.Services
{
    /// <summary>
    /// Вариант качества: набор аргументов yt-dlp, отвечающих за выбор формата.
    /// Пресеты работают для любых ссылок и плейлистов, конкретные форматы — только для одного видео.
    /// </summary>
    public sealed class QualityOption
    {
        private QualityOption(string key, string title, bool isPreset, params string[] args)
        {
            Key = key;
            Title = title;
            IsPreset = isPreset;
            Args = args;
        }

        /// <summary>Ключ для сохранения выбора в настройках.</summary>
        public string Key { get; }
        public string Title { get; }
        public bool IsPreset { get; }
        public IReadOnlyList<string> Args { get; }

        public override string ToString() => Title;

        public static IReadOnlyList<QualityOption> Presets { get; } = new[]
        {
            new QualityOption("best", "Лучшее качество", true,
                "-f", "bv+ba/b"),
            new QualityOption("mp4", "Лучшее в MP4 (H.264 + AAC, до 1080p — открывается везде)", true,
                "-f", "bv+ba/b", "-S", "vcodec:h264,res,acodec:aac", "--merge-output-format", "mp4"),
            // -S res:N сравнивает по меньшей стороне кадра, поэтому вертикальные видео (Shorts) тоже
            // получают нужное качество, а не урезанное по высоте.
            new QualityOption("1440", "До 1440p (2K)", true,
                "-f", "bv+ba/b", "-S", "res:1440"),
            new QualityOption("1080", "До 1080p", true,
                "-f", "bv+ba/b", "-S", "res:1080"),
            new QualityOption("720", "До 720p", true,
                "-f", "bv+ba/b", "-S", "res:720"),
            new QualityOption("480", "До 480p", true,
                "-f", "bv+ba/b", "-S", "res:480"),
            new QualityOption("mp3", "Только аудио — MP3", true,
                "-f", "ba/b", "-x", "--audio-format", "mp3", "--audio-quality", "0"),
            new QualityOption("m4a", "Только аудио — M4A", true,
                "-f", "ba[ext=m4a]/ba/b", "-x", "--audio-format", "m4a"),
        };

        public static QualityOption Default => Presets[0];

        public static QualityOption? FindPreset(string? key) => Presets.FirstOrDefault(p => p.Key == key);

        /// <summary>Конкретный формат одного видео (например "137+140").</summary>
        public static QualityOption FromFormat(FormatInfo format)
        {
            var id = format.FormatId ?? string.Empty;
            var args = new List<string> { "-f", id };

            // Контейнер нужен только при склейке видео и аудио
            if (id.Contains('+') && !string.IsNullOrWhiteSpace(format.FinalContainer))
            {
                args.Add("--merge-output-format");
                args.Add(format.FinalContainer);
            }

            return new QualityOption("fmt:" + id, "Формат: " + format, false, args.ToArray());
        }
    }
}
