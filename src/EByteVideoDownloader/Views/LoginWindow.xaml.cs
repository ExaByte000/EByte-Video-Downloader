using System.Windows;
using EByteVideoDownloader.Services;
using Microsoft.Web.WebView2.Core;

namespace EByteVideoDownloader.Views;

/// <summary>
/// Окно входа в YouTube на движке Edge (WebView2, есть во всех актуальных Windows 10/11).
/// Не зависит от того, каким браузером пользуется человек: вход выполняется прямо здесь,
/// а куки берутся из этого встроенного браузера и сохраняются для yt-dlp.
/// </summary>
public partial class LoginWindow : Window
{
    private const string StartUrl = "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F";

    private readonly ICookieStore _store;
    private bool _signedIn;

    public LoginWindow(ICookieStore store)
    {
        InitializeComponent();
        _store = store;
        Loaded += async (_, _) => await InitializeBrowserAsync();
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            // Свой профиль (чужие браузеры не трогаем) в режиме инкогнито: сеанс Google не остаётся на диске
            Browser.CreationProperties = new Microsoft.Web.WebView2.Wpf.CoreWebView2CreationProperties
            {
                UserDataFolder = _store.BrowserProfileFolder,
                IsInPrivateModeEnabled = true
            };
            await Browser.EnsureCoreWebView2Async();

            var core = Browser.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
            core.NavigationStarting += (_, e) =>
            {
                if (LoginNavigation.IsAllowed(e.Uri))
                    return;
                e.Cancel = true;
                AddressText.Text = Loc.T("Login_Blocked");
            };
            // Адрес виден всегда: пользователь должен понимать, куда вводит пароль
            core.SourceChanged += (_, _) =>
            {
                if (Uri.TryCreate(core.Source, UriKind.Absolute, out var page))
                    AddressText.Text = "🔒 " + page.Host;
            };
            // Ссылки «в новом окне» открываем здесь же, а не во внешнем браузере
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                    core.Navigate(e.Uri);
            };
            core.NavigationCompleted += async (_, _) => await CheckSignedInAsync();

            StatusText.Visibility = Visibility.Collapsed;
            core.Navigate(StartUrl);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            StatusText.Text = Loc.T("Login_NoWebView");
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.F("Login_Failed", ex.Message);
        }
    }

    private async Task CheckSignedInAsync()
    {
        try
        {
            var cookies = await ReadCookiesAsync();
            _signedIn = CookieStore.HasLoginCookie(cookies);
            SignedInText.Text = Loc.T(_signedIn ? "Login_Ready" : "Login_NotYet");
            SignedInText.Foreground = _signedIn
                ? (System.Windows.Media.Brush)FindResource("TextPrimaryBrush")
                : (System.Windows.Media.Brush)FindResource("TextSecondaryBrush");
            DoneButton.IsEnabled = _signedIn;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // окно закрывается — проверка больше не нужна
        }
    }

    private async Task<List<CookieData>> ReadCookiesAsync()
    {
        var manager = Browser.CoreWebView2.CookieManager;
        var result = new List<CookieData>();
        foreach (var c in await manager.GetCookiesAsync("https://www.youtube.com"))
        {
            if (!CookieStore.IsAllowedDomain(c.Domain))
                continue;
            DateTime? expires = c.IsSession ? null : c.Expires;
            result.Add(new CookieData(c.Domain, c.Path, c.Name, c.Value, c.IsSecure, c.IsHttpOnly, expires));
        }
        return result;
    }

    private async void DoneClick(object sender, RoutedEventArgs e)
    {
        DoneButton.IsEnabled = false;
        try
        {
            var cookies = await ReadCookiesAsync();
            if (!CookieStore.HasLoginCookie(cookies))
            {
                NoticeDialog.Show(this, DialogKind.Info, Loc.T("Login_IncompleteTitle"), Loc.T("Login_IncompleteText"));
                DoneButton.IsEnabled = _signedIn;
                return;
            }

            _store.Save(cookies);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            NoticeDialog.Show(this, DialogKind.Error, Loc.T("Login_SaveFailed"), ex.Message, Loc.T("Login_SaveFailedNote"));
            DoneButton.IsEnabled = true;
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    protected override void OnClosed(EventArgs e)
    {
        // Освобождаем процессы браузера сразу, а не при закрытии всей программы
        Browser.Dispose();
        base.OnClosed(e);
    }
}
