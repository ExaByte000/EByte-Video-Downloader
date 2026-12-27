using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EByteVideoDownloader.Core.Storage;

/// <summary>Одна cookie в форме, не зависящей от WebView2 (для тестов и сохранения).</summary>
public sealed record CookieData(string Domain, string Path, string Name, string Value, bool Secure, bool HttpOnly, DateTime? Expires);

/// <summary>То, что нужно загрузчику от входа в YouTube.</summary>
public interface ICookieSource
{
    bool IsSignedIn { get; }

    /// <summary>Пишет куки в файл внутри папки и возвращает путь, или null, если входа нет.</summary>
    string? WriteForYtDlp(string folder);
}

/// <summary>Вход в YouTube целиком: сохранение, чтение, выход.</summary>
public interface ICookieStore : ICookieSource
{
    /// <summary>Папка профиля встроенного браузера окна входа.</summary>
    string BrowserProfileFolder { get; }

    void Save(IEnumerable<CookieData> cookies);
    /// <summary>Удаляет куки и профиль браузера. false — что-то удалить не удалось.</summary>
    bool SignOut();

    /// <summary>Удаляет профиль встроенного браузера (кэш окна входа).</summary>
    bool ClearBrowserProfile();
}

/// <summary>
/// Хранит куки входа в YouTube, полученные во встроенном окне входа.
///
/// Безопасность: куки — это доступ к аккаунту. На диске они лежат только в зашифрованном виде
/// (Windows DPAPI, привязка к текущему пользователю Windows): другой пользователь или копия файла
/// на другом компьютере их не расшифрует. Для yt-dlp на время одной загрузки создаётся временный
/// файл в формате Netscape во временной папке загрузки — он удаляется вместе с ней.
/// </summary>
public sealed class CookieStore : ICookieStore
{
    // Только куки YouTube. Куки google.com открывают доступ ко всему аккаунту Google и для загрузки не нужны
    private static readonly string[] AllowedDomains = { "youtube.com" };

    /// <summary>Имя расшифрованной копии куков, которую читает yt-dlp.</summary>
    public const string ExportFileName = "cookies.txt";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VideoDownlader.YouTubeCookies.v1");

    private readonly string _folder;
    private readonly string _file;
    private readonly object _sync = new();

    public CookieStore(string folder)
    {
        _folder = folder;
        _file = Path.Combine(folder, "youtube-cookies.bin");
    }

    /// <summary>Папка профиля встроенного браузера (WebView2). Там хранится сессия между запусками окна входа.</summary>
    public string BrowserProfileFolder => Path.Combine(_folder, "LoginBrowser");

    /// <summary>Сохранены куки, в которых есть признак выполненного входа в аккаунт Google.</summary>
    public bool IsSignedIn
    {
        get
        {
            var cookies = Load();
            return cookies.Count > 0 && HasLoginCookie(cookies);
        }
    }

    public static bool IsAllowedDomain(string domain)
    {
        string d = domain.TrimStart('.').ToLowerInvariant();
        return AllowedDomains.Any(a => d == a || d.EndsWith("." + a, StringComparison.Ordinal));
    }

    /// <summary>Признаки входа в аккаунт Google: эти куки появляются только после авторизации.</summary>
    public static bool HasLoginCookie(IEnumerable<CookieData> cookies)
    {
        return cookies.Any(c => IsAllowedDomain(c.Domain)
                                && (c.Name is "SAPISID" or "__Secure-3PAPISID" or "LOGIN_INFO" or "SID" or "__Secure-1PSID"));
    }

    public void Save(IEnumerable<CookieData> cookies)
    {
        var filtered = cookies.Where(c => IsAllowedDomain(c.Domain)).ToList();
        byte[] plain = Encoding.UTF8.GetBytes(ToNetscape(filtered));
        byte[] encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        CryptographicOperations.ZeroMemory(plain);

        lock (_sync)
        {
            AtomicFile.WriteAllBytes(_file, encrypted);
        }
    }

    public List<CookieData> Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_file))
                    return new List<CookieData>();

                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(_file), Entropy, DataProtectionScope.CurrentUser);
                try
                {
                    // Фильтр и при чтении: в файле прежних версий могли остаться куки google.com
                    return FromNetscape(Encoding.UTF8.GetString(plain)).Where(c => IsAllowedDomain(c.Domain)).ToList();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Файл с другого компьютера/пользователя или повреждён — считаем, что входа нет
                Debug.WriteLine("Не удалось прочитать куки: " + ex.Message);
                return new List<CookieData>();
            }
        }
    }

    /// <summary>
    /// Пишет куки в файл для yt-dlp (формат Netscape) внутри указанной папки. Возвращает путь
    /// или null, если входа нет. Файл живёт ровно столько, сколько папка (временная папка загрузки).
    /// </summary>
    public string? WriteForYtDlp(string folder)
    {
        var cookies = Load();
        if (cookies.Count == 0)
            return null;

        string path = Path.Combine(folder, ExportFileName);
        File.WriteAllText(path, ToNetscape(cookies), new UTF8Encoding(false));
        return path;
    }

    /// <summary>Выход: удаляет сохранённые куки и профиль встроенного браузера.</summary>
    public bool ClearBrowserProfile()
    {
        lock (_sync)
            return TryDeleteFolder(BrowserProfileFolder);
    }

    public bool SignOut()
    {
        lock (_sync)
        {
            // Процессы встроенного браузера могут ещё завершаться и держать файлы профиля
            for (int attempt = 1; ; attempt++)
            {
                bool removed = TryDeleteFile(_file) & TryDeleteFolder(BrowserProfileFolder);
                if (removed || attempt == 5)
                    return removed;
                Thread.Sleep(200);
            }
        }
    }

    // ===================== Формат Netscape (его понимает yt-dlp: --cookies) =====================

    public static string ToNetscape(IEnumerable<CookieData> cookies)
    {
        var sb = new StringBuilder();
        sb.Append("# Netscape HTTP Cookie File\n");
        foreach (var c in cookies)
        {
            // Табуляции и переводы строк в значениях сломали бы формат — такие куки пропускаем
            if (HasControlChars(c.Domain) || HasControlChars(c.Name) || HasControlChars(c.Value) || HasControlChars(c.Path))
                continue;

            string domain = c.Domain;
            bool includeSubdomains = domain.StartsWith('.');
            long expires = c.Expires is DateTime e ? new DateTimeOffset(e.ToUniversalTime()).ToUnixTimeSeconds() : 0;

            // Префикс #HttpOnly_ — стандартное обозначение HttpOnly в этом формате
            sb.Append(c.HttpOnly ? "#HttpOnly_" + domain : domain).Append('\t')
              .Append(includeSubdomains ? "TRUE" : "FALSE").Append('\t')
              .Append(string.IsNullOrEmpty(c.Path) ? "/" : c.Path).Append('\t')
              .Append(c.Secure ? "TRUE" : "FALSE").Append('\t')
              .Append(expires.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(c.Name).Append('\t')
              .Append(c.Value).Append('\n');
        }
        return sb.ToString();
    }

    public static List<CookieData> FromNetscape(string text)
    {
        var result = new List<CookieData>();
        foreach (var rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            bool httpOnly = false;
            if (line.StartsWith("#HttpOnly_", StringComparison.Ordinal))
            {
                httpOnly = true;
                line = line["#HttpOnly_".Length..];
            }
            else if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length < 7)
                continue;

            DateTime? expires = long.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix) && unix > 0
                ? DateTimeOffset.FromUnixTimeSeconds(Math.Min(unix, 253402300799)).UtcDateTime
                : null;

            result.Add(new CookieData(parts[0], parts[2], parts[5], parts[6], parts[3] == "TRUE", httpOnly, expires));
        }
        return result;
    }

    private static bool HasControlChars(string s) => s.Any(ch => ch is '\t' or '\r' or '\n');

    private static bool TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex.Message);
        }
        return !File.Exists(path);
    }

    private static bool TryDeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(ex.Message);
        }
        return !Directory.Exists(path);
    }
}
