using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using VideoDownlader.Services;

namespace VideoDownlader
{
    /// <summary>
    /// Окно входа в YouTube на движке Edge (WebView2, есть во всех актуальных Windows 10/11).
    /// Не зависит от того, каким браузером пользуется человек: вход выполняется прямо здесь,
    /// а куки берутся из этого встроенного браузера и сохраняются для yt-dlp.
    /// </summary>
    public partial class LoginWindow : Window
    {
        private const string StartUrl = "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F";

        private readonly CookieStore _store;
        private bool _signedIn;

        public LoginWindow(CookieStore store)
        {
            InitializeComponent();
            _store = store;
            Loaded += async (_, _) => await InitializeBrowserAsync();
        }

        private async Task InitializeBrowserAsync()
        {
            try
            {
                // Отдельный профиль программы: не трогаем профили установленных браузеров пользователя
                var env = await CoreWebView2Environment.CreateAsync(null, _store.BrowserProfileFolder);
                await Browser.EnsureCoreWebView2Async(env);

                var core = Browser.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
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
                StatusText.Text = "На компьютере не найден компонент Microsoft Edge WebView2, нужный для окна входа.\n\n" +
                                  "Установите его с сайта Microsoft («WebView2 Runtime») и попробуйте снова.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Не удалось открыть окно входа: " + ex.Message;
            }
        }

        private async Task CheckSignedInAsync()
        {
            try
            {
                var cookies = await ReadCookiesAsync();
                _signedIn = CookieStore.HasLoginCookie(cookies);
                SignedInText.Text = _signedIn
                    ? "✓ Вход выполнен — нажмите «Готово». Данные останутся только на этом ПК"
                    : "Вход ещё не выполнен";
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
            foreach (var url in new[] { "https://www.youtube.com", "https://accounts.google.com", "https://www.google.com" })
            {
                foreach (var c in await manager.GetCookiesAsync(url))
                {
                    if (!CookieStore.IsAllowedDomain(c.Domain))
                        continue;
                    DateTime? expires = c.IsSession ? null : c.Expires;
                    result.Add(new CookieData(c.Domain, c.Path, c.Name, c.Value, c.IsSecure, c.IsHttpOnly, expires));
                }
            }
            // Одна и та же cookie приходит для нескольких адресов — убираем повторы
            return result.GroupBy(c => (c.Domain, c.Path, c.Name)).Select(g => g.First()).ToList();
        }

        private async void DoneClick(object sender, RoutedEventArgs e)
        {
            DoneButton.IsEnabled = false;
            try
            {
                var cookies = await ReadCookiesAsync();
                if (!CookieStore.HasLoginCookie(cookies))
                {
                    NoticeDialog.Show(this, DialogKind.Info, "Вход ещё не завершён",
                        "Войдите в аккаунт Google в этом окне и после этого нажмите «Готово».");
                    DoneButton.IsEnabled = _signedIn;
                    return;
                }

                _store.Save(cookies);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                NoticeDialog.Show(this, DialogKind.Error, "Не удалось сохранить вход",
                    ex.Message, note: "Попробуйте ещё раз. Если ошибка повторится — перезапустите программу.");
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
}
