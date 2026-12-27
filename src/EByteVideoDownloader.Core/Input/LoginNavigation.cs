using System.Text.RegularExpressions;

namespace EByteVideoDownloader.Core.Input;

/// <summary>Какие страницы можно открывать в окне входа: только Google и YouTube по HTTPS.</summary>
public static class LoginNavigation
{
    // accounts.google.com и национальные домены (google.ru, google.co.uk), через которые проходит вход
    private static readonly Regex AllowedHost = new(@"(^|\.)(youtube\.com|google\.(com|[a-z]{2}|co\.[a-z]{2}|com\.[a-z]{2}))$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsAllowed(string url) =>
        url == "about:blank"
        || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && AllowedHost.IsMatch(uri.Host));
}
