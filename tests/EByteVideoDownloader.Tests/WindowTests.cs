using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EByteVideoDownloader.Services;
using EByteVideoDownloader.ViewModels;
using EByteVideoDownloader.Views;

namespace EByteVideoDownloader.Tests;

/// <summary>Настоящее окно за пределами экрана: ловит ошибки XAML и привязок, которые не видит компилятор.</summary>
public class WindowTests
{
    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message) => Messages.Add(message ?? string.Empty);
    }

    [Fact]
    public void Windows_open_without_binding_errors_and_show_data()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var culture = Loc.Instance.Culture;
            try { Run(); }
            catch (Exception ex) { failure = ex; }
            finally { Loc.Instance.Culture = culture; }   // язык общий для всех тестов
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(failure == null, failure?.ToString());
    }

    private static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        using var dir = new TempDir();
        var errors = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(errors);

        // Именно Application, а не App: App при старте открыл бы настоящую программу с настоящими данными пользователя
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var theme in new[] { "Colors", "Controls" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/EByteVideoDownloader;component/Themes/{theme}.xaml")
            });

        var ui = new FakeUi();
        var downloader = new ManualDownloader();
        var cookies = new CookieStore(dir.Path);
        var logger = new FileLogger(dir.File("logs"));
        var settings = new SettingsService(dir.Path);
        var tools = new ToolPaths(Fake.Exe, null, null);
        var queue = new DownloadQueue(downloader, logger);
        var notify = new NotificationCenter(logger, ui, ui, ui);
        var link = new LinkViewModel(Fake.Media(cookies), new UrlClassifier(), settings, tools, logger) { Debounce = TimeSpan.Zero };
        var model = new MainViewModel(queue, new DownloadSubmitter(queue, new UrlClassifier(), logger), new HistoryStore(dir.Path),
            settings,
            new ToolUpdateViewModel(new YtDlpUpdater(tools, new YtDlpRunner(tools)), queue, tools, notify, logger), new TempFolderService(), tools, logger, ui, ui, notify,
            link, new AccountViewModel(cookies, ui, notify, new TempFolderService()),
            new AppUpdateViewModel(new FakeAppUpdater { IsInstalled = false }, settings, notify, logger));
        var window = new MainWindow(model)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        Pump();

        T Find<T>(string name) where T : class => (T)window.FindName(name)!;

        // Ввод в поле доходит до модели, а форматы и дорожки — обратно до списков
        Find<TextBox>("UrlTextBox").Text = "https://test.invalid/multilang";
        var deadline = DateTime.Now.AddSeconds(20);
        while (!link.Refreshing.IsCompleted && DateTime.Now < deadline)
            Pump();
        Pump();
        Assert.True(Find<ComboBox>("FormatsComboBox").Items.Count > QualityOption.Presets.Count);
        Assert.Equal(2, Find<ComboBox>("AudioComboBox").Items.Count);
        Assert.NotNull(Find<ComboBox>("FormatsComboBox").SelectedItem);
        Assert.Equal(Visibility.Visible, Find<FrameworkElement>("AudioPanel").Visibility);
        Assert.Contains("Тестовое видео", Find<TextBlock>("LinkStatusText").Text);

        // Кнопка «Скачать» ставит в очередь, строка очереди отрисовывается
        var download = Find<Button>("DownloadButton");
        model.Folder = dir.Path;
        download.Command.Execute(null);
        model.Notifications.Warn("проверка карточки");
        Pump();
        Assert.Single(downloader.Requests);
        Assert.Equal(string.Empty, Find<TextBox>("UrlTextBox").Text);
        Assert.Single(Find<ListBox>("QueueList").Items.Cast<object>());
        Assert.Contains("загружается: 1", window.Title);
        Assert.Equal(Visibility.Collapsed, Find<FrameworkElement>("EmptyQueueHint").Visibility);

        // Меню «⋯»
        var menu = Find<ContextMenu>("MoreMenu");
        menu.DataContext = model;
        menu.PlacementTarget = Find<Button>("MoreButton");
        menu.IsOpen = true;
        Pump();
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.All(items, i => Assert.NotNull(i.Command));
        Assert.All(items, i => Assert.False(string.IsNullOrEmpty(i.Header as string)));
        menu.IsOpen = false;

        // Все надписи пришли из ресурсов, а не остались ключами
        var texts = Descendants<TextBlock>(window).Select(t => t.Text).ToList();
        Assert.Contains("Ссылки:", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("Main_") || t.StartsWith("Account_"));

        // Переключение на английский меняет всё на лету, в самом узком окне ничего не вылезает
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        model.LanguageCommand.Execute("en");
        model.Link.UrlText = "https://test.invalid/multilang";
        deadline = DateTime.Now.AddSeconds(20);
        while (!link.Refreshing.IsCompleted && DateTime.Now < deadline)
            Pump();
        model.Notifications.Items.Clear();
        Pump();
        AssertEnglish(window);
        Assert.Contains("Downloading", window.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Best quality in MP4", SelectedText(Find<ComboBox>("FormatsComboBox")));
        Assert.StartsWith("Original", SelectedText(Find<ComboBox>("AudioComboBox")));
        var right = download.TranslatePoint(new Point(download.ActualWidth, 0), window).X;
        Assert.True(right <= window.ActualWidth, $"«Download» за краем окна: {right} > {window.ActualWidth}");

        model.LanguageCommand.Execute("ru");
        Pump();
        Assert.Contains("Лучшее качество в MP4", SelectedText(Find<ComboBox>("FormatsComboBox")));
        Assert.Contains("Ссылки:", Descendants<TextBlock>(window).Select(t => t.Text));
        model.LanguageCommand.Execute("en");
        Assert.Equal("en", new SettingsService(dir.Path).Language);

        var englishLogin = new LoginWindow(cookies);
        Assert.StartsWith("Sign in to YouTube", englishLogin.Title);
        englishLogin.Close();
        model.LanguageCommand.Execute("ru");
        Pump();

        // «О программе»: кнопки открывают нужные адреса
        foreach (var language in new[] { "en", "ru" })
        {
            model.LanguageCommand.Execute(language);
            var about = new AboutWindow(new AboutViewModel(ui, _ => { }))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false
            };
            about.Show();
            Pump();
            var donate = (Button)about.FindName("DonateButton");
            donate.Command.Execute(donate.CommandParameter);
            Assert.Equal(Links.Donate, ui.Urls[^1]);
            var links = Descendants<Button>((ItemsControl)about.FindName("ComponentsList")).ToList();
            Assert.Equal(7, links.Count);
            Assert.All(links, b => Assert.True(b.Command != null && ((string)b.CommandParameter).StartsWith("https://")));
            Assert.Matches(@"\d+\.\d+\.\d+", string.Join(" ", Descendants<TextBlock>(about).Select(t => t.Text)));
            if (language == "en")
                AssertEnglish(about);
            about.Close();
        }
        var heart = Find<Button>("SupportButton");
        Assert.True(heart.IsVisible && heart.Command != null);

        var login = new LoginWindow(cookies);
        Assert.StartsWith("Вход в YouTube", login.Title);

        ui.Answer = true;
        window.Close();
        app.Shutdown();

        Assert.True(errors.Messages.Count == 0, "Ошибки привязок:\n" + string.Join("\n", errors.Messages.Distinct().Take(15)));
    }

    private static void AssertEnglish(Window window)
    {
        var russian = Descendants<TextBlock>(window).Where(t => t.IsVisible)
            .Select(t => t.Text.Replace("Тестовое видео", "")).Where(t => System.Text.RegularExpressions.Regex.IsMatch(t, "[А-Яа-я]")).ToList();
        Assert.True(russian.Count == 0, "остался русский текст: " + string.Join(" | ", russian));
    }

    private static string SelectedText(ComboBox box) =>
        string.Join(" ", Descendants<TextBlock>(box).Where(t => t.IsVisible).Select(t => t.Text));

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        Thread.Sleep(10);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }
}
