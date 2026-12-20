using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VideoDownlader.Services
{
    /// <summary>Аудиодорожка видео (язык). У видео с автодубляжом их несколько: оригинал и переводы.</summary>
    public sealed class AudioTrack
    {
        // Код языка подставляется в фильтр формата yt-dlp — пропускаем только безопасные символы
        private static readonly Regex SafeLanguage = new(@"^[A-Za-z0-9\-]{1,20}$", RegexOptions.Compiled);

        public AudioTrack(string? language, string title, bool isOriginal)
        {
            Language = language;
            Title = title;
            IsOriginal = isOriginal;
        }

        /// <summary>Код языка (ru, en-US…). null — «как задумал автор видео» (оригинальная дорожка).</summary>
        public string? Language { get; }
        public string Title { get; }
        public bool IsOriginal { get; }

        public override string ToString() => Title;

        /// <summary>Вариант по умолчанию: оригинальная дорожка, её выбирает сам YouTube.</summary>
        public static AudioTrack Original(string? originalLanguage) =>
            new(null, originalLanguage != null ? $"Оригинальная — {LanguageName(originalLanguage)}" : "Оригинальная", true);

        public static bool IsSafeLanguage(string? language) => language != null && SafeLanguage.IsMatch(language);

        /// <summary>«en-US» → «Английский (США)» на языке Windows; если не получилось — сам код.</summary>
        public static string LanguageName(string language)
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(language);
                string name = culture.DisplayName;
                // Неизвестные коды .NET возвращает как есть или с пометкой «Unknown»
                if (string.IsNullOrWhiteSpace(name) || name.Contains("Unknown", StringComparison.OrdinalIgnoreCase))
                    return language;
                return char.ToUpper(name[0], CultureInfo.CurrentCulture) + name[1..];
            }
            catch (CultureNotFoundException)
            {
                return language;
            }
        }
    }
}
