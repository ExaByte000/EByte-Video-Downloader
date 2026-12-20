using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VideoDownlader.Services
{
    /// <summary>
    /// Разбирает поле «Элементы»: «1, 3, 5, 7-10» → «1,3,5,7-10» для yt-dlp.
    /// Принимает только понятный человеку синтаксис и объясняет, что не так.
    /// </summary>
    public static class PlaylistItemsParser
    {
        public const int MaxIndex = 100_000;

        public static bool TryNormalize(string? input, out string? normalized, out string? error)
        {
            normalized = null;
            error = null;

            string text = (input ?? string.Empty)
                .Replace('–', '-')   // длинные тире, которые подставляют Word и мессенджеры
                .Replace('—', '-')
                .Replace('−', '-')
                .Replace(';', ',')
                .Trim();

            if (text.Length == 0)
                return true;   // пусто — весь плейлист

            var parts = new List<string>();
            foreach (var rawToken in text.Split(',', StringSplitOptions.TrimEntries))
            {
                if (rawToken.Length == 0)
                    continue;   // лишняя запятая: «1,,3» или «1, 3,»

                string token = string.Concat(rawToken.Where(c => !char.IsWhiteSpace(c)));
                var bounds = token.Split('-');

                if (bounds.Length == 1)
                {
                    if (!TryParseIndex(bounds[0], rawToken, out int n, out error))
                        return false;
                    parts.Add(n.ToString(CultureInfo.InvariantCulture));
                }
                else if (bounds.Length == 2)
                {
                    if (bounds[0].Length == 0 || bounds[1].Length == 0)
                    {
                        error = $"«{rawToken}»: у диапазона должны быть начало и конец, например 7-10.";
                        return false;
                    }
                    if (!TryParseIndex(bounds[0], rawToken, out int from, out error)
                        || !TryParseIndex(bounds[1], rawToken, out int to, out error))
                        return false;
                    if (from > to)
                    {
                        error = $"«{rawToken}»: начало диапазона больше конца. Наверное, имелось в виду {to}-{from}.";
                        return false;
                    }
                    parts.Add(from == to
                        ? from.ToString(CultureInfo.InvariantCulture)
                        : $"{from}-{to}");
                }
                else
                {
                    error = $"«{rawToken}»: непонятная запись. Пример: 1, 3, 5, 7-10.";
                    return false;
                }
            }

            if (parts.Count == 0)
            {
                error = "Укажите номера видео, например 1, 3, 5, 7-10.";
                return false;
            }

            normalized = string.Join(",", parts.Distinct());
            return true;
        }

        private static bool TryParseIndex(string s, string token, out int value, out string? error)
        {
            error = null;
            if (s.Length == 0 || !s.All(char.IsAsciiDigit))
            {
                error = $"«{token}»: можно использовать только цифры, запятые и дефис. Пример: 1, 3, 5, 7-10.";
                value = 0;
                return false;
            }
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value > MaxIndex)
            {
                error = $"«{token}»: слишком большой номер.";
                return false;
            }
            if (value == 0)
            {
                error = $"«{token}»: нумерация видео начинается с 1.";
                return false;
            }
            return true;
        }
    }
}
