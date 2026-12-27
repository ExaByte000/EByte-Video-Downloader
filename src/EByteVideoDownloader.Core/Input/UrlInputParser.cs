using System;
using System.Collections.Generic;
using System.Linq;

namespace EByteVideoDownloader.Core.Input
{
    /// <summary>
    /// Разбор текста из поля ссылок. Ссылки сами по себе — пользовательский ввод, поэтому
    /// пропускаем только http/https и аккуратно чистим то, что обычно прилипает при копировании.
    /// </summary>
    public static class UrlInputParser
    {
        private static readonly char[] Separators = { '\r', '\n', ' ', '\t', '\u00A0', '\u200B', '\uFEFF' };
        private static readonly char[] Wrappers = { '"', '\'', '«', '»', '<', '>', '(', ')', '[', ']', '“', '”', '‘', '’' };

        public static List<string> Parse(string? text, out List<string> invalid)
        {
            var urls = new List<string>();
            invalid = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var raw in (text ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                // «https://...», <https://...>, (https://...) и запятая в конце после вставки из текста
                string candidate = raw.Trim(Wrappers).TrimEnd(',', ';').Trim(Wrappers);
                if (candidate.Length == 0)
                    continue;

                bool hasScheme = candidate.Contains("://", StringComparison.Ordinal);
                if (!hasScheme)
                    candidate = "https://" + candidate;   // «youtube.com/...» без схемы

                if (IsAcceptable(candidate, hasScheme))
                {
                    if (seen.Add(candidate))
                        urls.Add(candidate);
                }
                else
                {
                    invalid.Add(raw);
                }
            }

            return urls;
        }

        private static bool IsAcceptable(string candidate, bool hadScheme)
        {
            if (candidate.Length > 4096)
                return false;

            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
                return false;

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return false;   // никаких file://, ftp:// и прочего

            if (!string.IsNullOrEmpty(uri.UserInfo))
                return false;   // https://user:pass@host — почти наверняка ошибка или фишинг

            string host = uri.Host;
            if (host.Length == 0)
                return false;

            if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
            {
                // «1.5» без схемы .NET превращает в IP 1.0.0.5 — это опечатка, а не ссылка
                return hadScheme;
            }

            // Доменное имя: есть точка и буква (отсекаем «1.5», «3.14» и т.п.)
            return host.Contains('.') && host.Any(char.IsLetter) && !host.StartsWith('.') && !host.EndsWith('.');
        }
    }
}
