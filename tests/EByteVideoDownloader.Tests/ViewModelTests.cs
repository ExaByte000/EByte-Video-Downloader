using EByteVideoDownloader.Services;
using EByteVideoDownloader.ViewModels;

namespace EByteVideoDownloader.Tests;

public class DownloadSubmitterTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualDownloader _downloader = new();
    private readonly DownloadQueue _queue;
    private readonly DownloadSubmitter _submitter;

    public DownloadSubmitterTests()
    {
        _queue = new DownloadQueue(_downloader, new NullLogger());
        _submitter = new DownloadSubmitter(_queue, new UrlClassifier(), new NullLogger());
    }

    public void Dispose() => _dir.Dispose();

    private SubmissionResult Submit(string urls, string items = "", bool whole = false, QualityOption? quality = null,
        string? formatsUrl = null, string? language = null, string? folder = null) =>
        _submitter.Submit(new SubmissionInput(urls, folder ?? _dir.Path, items, whole, quality ?? QualityOption.Default, language, formatsUrl));

    private static readonly QualityOption Concrete =
        QualityOption.FromFormat(new FormatInfo { FormatId = "313+251", FinalContainer = "webm" });

    [Theory]
    [InlineData("", "", SubmissionField.Links)]
    [InlineData("привет", "", SubmissionField.Links)]
    [InlineData("https://youtu.be/a", "10-7", SubmissionField.PlaylistItems)]
    public void Bad_input_is_rejected_and_points_to_field(string urls, string items, SubmissionField field)
    {
        var result = Submit(urls, items);

        Assert.False(result.Accepted);
        Assert.Equal(field, result.Field);
        Assert.Empty(_queue.Items);
    }

    [Fact]
    public void Bad_folder_is_rejected() => Assert.Equal(SubmissionField.Folder, Submit("https://youtu.be/a", folder: "Videos").Field);

    [Fact]
    public void Item_numbers_turn_on_whole_playlist()
    {
        Submit("https://www.youtube.com/watch?v=a&list=PL1", items: "1, 3");

        Assert.True(_downloader.Requests[0].WholePlaylist);
        Assert.Equal("1,3", _downloader.Requests[0].PlaylistItems);
    }

    [Fact]
    public void Concrete_format_and_language_stay_with_their_video_only()
    {
        Submit("https://youtu.be/a", quality: Concrete, formatsUrl: "https://youtu.be/a", language: "en-US");
        Submit("https://youtu.be/b", quality: Concrete, formatsUrl: "https://youtu.be/a", language: "en-US");

        Assert.Equal("fmt:313+251:webm", _downloader.Requests[0].Quality.Key);
        Assert.Equal("en-US", _downloader.Requests[0].AudioLanguage);
        Assert.Equal("mp4", _downloader.Requests[1].Quality.Key);
        Assert.Null(_downloader.Requests[1].AudioLanguage);
    }

    [Fact]
    public void Duplicate_is_skipped_with_warning()
    {
        Submit("https://youtu.be/a");
        var second = Submit("https://youtu.be/a");

        Assert.True(second.Accepted);
        Assert.True(second.IsWarning);
        Assert.Single(_queue.Items);
    }
}

internal sealed class FakeAppUpdater : IAppUpdater
{
    public bool IsInstalled { get; set; } = true;
    public string? NewVersion { get; set; }
    public bool Offline { get; set; }
    public int Downloads { get; private set; }
    public int Applied { get; private set; }

    public Task<string?> CheckAsync() => Offline ? throw new IOException("нет сети") : Task.FromResult(NewVersion);

    public Task DownloadAsync(Action<int> progress)
    {
        Downloads++;
        progress(100);
        return Task.CompletedTask;
    }

    public void ApplyOnExit() => Applied++;
}

internal sealed class FakeUi : IDialogs, IShell, IScheduler
{
    public bool Answer { get; set; }
    public int Questions { get; private set; }
    public List<Action> Timers { get; } = new();

    public bool Confirm(DialogKind kind, string title, string message, string confirmText, string cancelText, string? note = null)
    {
        Questions++;
        return Answer;
    }

    public void Show(DialogKind kind, string title, string message, string? note = null) { }
    public void ShowError(string title, string message, Action openLog) { }
    public string? PickFolder(string? initialFolder) => null;
    public bool SignIn() => false;
    public int AboutShown { get; private set; }
    public void ShowAbout() => AboutShown++;
    public List<string> Urls { get; } = new();
    public bool BrowserWorks { get; set; } = true;

    public bool OpenUrl(string url)
    {
        Urls.Add(url);
        return BrowserWorks;
    }
    public void OpenFile(string path) { }
    public bool OpenFolder(string path) => true;
    public void After(TimeSpan delay, Action action) => Timers.Add(action);
}

public class ViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly CookieStore _cookies;
    private readonly LinkViewModel _link;

    public ViewModelTests()
    {
        _cookies = new CookieStore(_dir.Path);
        _link = new LinkViewModel(Fake.Media(_cookies), new UrlClassifier(), new SettingsService(_dir.Path),
            new ToolPaths(Fake.Exe, null, null), new NullLogger()) { Debounce = TimeSpan.Zero };
    }

    public void Dispose() => _dir.Dispose();

    private async Task Enter(string url)
    {
        _link.UrlText = url;
        await _link.Refreshing;
    }

    [Fact]
    public async Task Link_fills_formats_and_audio_tracks()
    {
        await Enter("https://test.invalid/multilang");

        Assert.True(_link.Qualities.Count > QualityOption.Presets.Count);
        Assert.True(_link.HasAudioChoice);
        Assert.True(_link.SelectedAudio!.IsOriginal);
        Assert.Contains("Тестовое видео", _link.Status);
    }

    [Fact]
    public async Task Changing_link_drops_old_formats_immediately()
    {
        await Enter("https://test.invalid/multilang");
        _link.SelectedQuality = _link.Qualities[^1];

        _link.UrlText = string.Empty;

        Assert.Equal(QualityOption.Presets.Count, _link.Qualities.Count);
        Assert.True(_link.SelectedQuality.IsPreset);
        Assert.False(_link.HasAudioChoice);
        Assert.Null(_link.FormatsUrl);
    }

    [Fact]
    public async Task Chosen_preset_survives_new_link_and_null_from_combobox()
    {
        _link.SelectedQuality = QualityOption.FindPreset("mkv")!;
        _link.SelectedQuality = null!;

        await Enter("https://test.invalid/single");

        Assert.Equal("mkv", _link.SelectedQuality.Key);
    }

    [Theory]
    [InlineData("мусор", "не похоже на ссылку")]
    [InlineData("https://youtu.be/a\nhttps://youtu.be/b", "Ссылок: 2")]
    [InlineData("https://www.youtube.com/playlist?list=PL1", "Плейлист")]
    [InlineData("https://test.invalid/no-video", "не получен")]
    public async Task Status_explains_what_happens(string text, string expected)
    {
        await Enter(text);

        Assert.Contains(expected, _link.Status);
    }

    private readonly FakeAppUpdater _appUpdater = new();

    private (MainViewModel Model, ManualDownloader Downloader, FakeUi Ui) CreateMain()
    {
        var ui = new FakeUi();
        var downloader = new ManualDownloader();
        var logger = new FileLogger(_dir.File("logs"));
        var queue = new DownloadQueue(downloader, logger);
        var notify = new NotificationCenter(logger, ui, ui, ui);
        var tools = new ToolPaths(Fake.Exe, null, null);
        var model = new MainViewModel(queue, new DownloadSubmitter(queue, new UrlClassifier(), logger), new HistoryStore(_dir.Path),
            new SettingsService(_dir.Path),
            new ToolUpdateViewModel(new YtDlpUpdater(tools, new YtDlpRunner(tools)), queue, tools, notify, logger), new TempFolderService(), tools, logger,
            ui, ui, notify, _link, new AccountViewModel(_cookies, ui, notify, new TempFolderService()),
            new AppUpdateViewModel(_appUpdater, new SettingsService(_dir.Path), notify, logger));
        model.Folder = _dir.Path;
        return (model, downloader, ui);
    }

    [Fact]
    public void Download_queues_link_clears_field_and_updates_title()
    {
        var (model, downloader, _) = CreateMain();
        model.Link.UrlText = "https://youtu.be/a";

        model.DownloadCommand.Execute(null);

        Assert.Single(downloader.Requests);
        Assert.Equal(string.Empty, model.Link.UrlText);
        Assert.False(model.IsQueueEmpty);
        Assert.Contains("загружается: 1", model.Title);
    }

    [Fact]
    public async Task Closing_with_active_download_asks_and_respects_answer()
    {
        var (model, _, ui) = CreateMain();
        model.Link.UrlText = "https://youtu.be/a";
        model.DownloadCommand.Execute(null);

        ui.Answer = false;
        Assert.False(model.TryClose());
        ui.Answer = true;
        Assert.True(model.TryClose());

        // отмена доходит до элемента очереди асинхронно
        for (int i = 0; i < 100 && model.Queue[0].IsActive; i++)
            await Task.Delay(20);
        Assert.Equal(2, ui.Questions);
        Assert.Equal(DownloadStatus.Canceled, model.Queue[0].Status);
        Assert.Equal(_dir.Path, new SettingsService(_dir.Path).LastPath);
    }

    [Fact]
    public void Heart_opens_donation_page_and_menu_opens_about()
    {
        var (model, _, ui) = CreateMain();

        model.SupportCommand.Execute(null);
        model.AboutCommand.Execute(null);

        Assert.Equal(new[] { "https://www.donationalerts.com/r/exa_byte" }, ui.Urls);
        Assert.Equal(1, ui.AboutShown);
        Assert.Empty(model.Notifications.Items);
    }

    [Fact]
    public void Without_browser_the_address_is_shown()
    {
        var (model, _, ui) = CreateMain();
        ui.BrowserWorks = false;

        model.SupportCommand.Execute(null);

        Assert.Contains(Links.Donate, Assert.Single(model.Notifications.Items).Text);
    }

    [Fact]
    public async Task Update_is_offered_and_installed_only_after_window_agrees_to_close()
    {
        _appUpdater.NewVersion = "1.1.0";
        var (model, _, ui) = CreateMain();
        model.Link.UrlText = "https://youtu.be/a";
        model.DownloadCommand.Execute(null);
        int closeRequests = 0;
        model.CloseRequested += () => closeRequests++;

        model.AppUpdate.Start();
        await model.AppUpdate.Working;
        var card = model.Notifications.Items.Single(n => n.HasAction);
        Assert.Contains("1.1.0", card.Text);
        Assert.Equal(0, _appUpdater.Downloads);   // без нажатия ничего не качается

        card.Action!.Execute(null);
        await model.AppUpdate.Working;
        Assert.Equal(1, closeRequests);

        ui.Answer = false;                        // идёт загрузка, пользователь передумал
        Assert.False(model.TryClose());
        Assert.Equal(0, _appUpdater.Applied);

        model.Notifications.Items.Single(n => n.HasAction).Action!.Execute(null);
        await model.AppUpdate.Working;
        ui.Answer = true;
        Assert.True(model.TryClose());
        Assert.Equal(1, _appUpdater.Applied);
        Assert.Equal(1, _appUpdater.Downloads);
    }

    [Fact]
    public async Task Newer_release_after_download_is_downloaded_again()
    {
        _appUpdater.NewVersion = "1.1.0";
        var (model, _, _) = CreateMain();
        model.AppUpdate.Start();
        await model.AppUpdate.Working;
        model.Notifications.Items.Single(n => n.HasAction).Action!.Execute(null);
        await model.AppUpdate.Working;

        _appUpdater.NewVersion = "1.2.0";
        model.AppUpdate.CheckCommand.Execute(null);
        await model.AppUpdate.Working;
        model.Notifications.Items.Single(n => n.HasAction).Action!.Execute(null);
        await model.AppUpdate.Working;

        Assert.Equal(2, _appUpdater.Downloads);
    }

    [Fact]
    public async Task Ordinary_exit_installs_nothing()
    {
        _appUpdater.NewVersion = "1.1.0";
        var (model, _, _) = CreateMain();
        model.AppUpdate.Start();
        await model.AppUpdate.Working;

        Assert.True(model.TryClose());

        Assert.Equal(0, _appUpdater.Applied);
    }

    [Fact]
    public async Task Offline_check_is_silent_at_startup_and_reported_on_demand()
    {
        _appUpdater.Offline = true;
        var (model, _, _) = CreateMain();

        model.AppUpdate.Start();
        await model.AppUpdate.Working;
        Assert.Empty(model.Notifications.Items);

        model.AppUpdate.CheckCommand.Execute(null);
        await model.AppUpdate.Working;
        Assert.Single(model.Notifications.Items);
    }

    [Fact]
    public async Task Startup_check_can_be_turned_off_and_is_skipped_for_portable_copy()
    {
        _appUpdater.NewVersion = "1.1.0";
        var (model, _, _) = CreateMain();

        model.AppUpdate.ToggleCheckCommand.Execute(null);
        model.AppUpdate.Start();
        await model.AppUpdate.Working;
        Assert.Empty(model.Notifications.Items);
        Assert.False(new SettingsService(_dir.Path).CheckUpdates);

        model.AppUpdate.ToggleCheckCommand.Execute(null);
        _appUpdater.IsInstalled = false;
        model.AppUpdate.Start();
        Assert.Empty(model.Notifications.Items);
    }

    [Fact]
    public void Cards_are_limited_deduplicated_and_hidden_by_timer()
    {
        var (model, _, ui) = CreateMain();
        for (int i = 0; i < 6; i++)
            model.Notifications.Warn("card " + i);
        model.Notifications.Warn("card 5");

        Assert.Equal(4, model.Notifications.Items.Count);

        ui.Timers.ForEach(t => t());
        Assert.Empty(model.Notifications.Items);
    }
}

public class LocalizationTests
{
    [Fact]
    public void Every_key_used_in_code_and_xaml_exists()
    {
        var files = Directory.GetFiles(FindSources(), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\"));
        var call = new System.Text.RegularExpressions.Regex("(?:Loc\\.[TF]\\(\"|\\{loc:Tr\\s+)([A-Za-z0-9_]+)");

        var used = files.SelectMany(f => call.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Distinct().ToList();
        var missing = used.Where(k => !k.EndsWith('_') && k != "Common_OK" && Loc.T(k) == k).ToList();

        Assert.True(used.Count > 100, "ключи не найдены в исходниках");
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_preset_and_help_topic_has_text()
    {
        var keys = QualityOption.Presets.Select(p => "Quality_" + p.Key)
            .Concat(new[] { "Help_items", "Help_parallel", "Help_account", "Help_audio" });

        Assert.All(keys, key => Assert.NotEqual(key, Loc.T(key)));
    }

    [Fact]
    public void English_has_the_same_keys_and_placeholders_and_no_russian_text()
    {
        static Dictionary<string, string> Read(string file) => System.Xml.Linq.XDocument.Load(file).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
        string folder = Path.Combine(FindSources(), "EByteVideoDownloader.Core", "Localization");
        var ru = Read(Path.Combine(folder, "Strings.resx"));
        var en = Read(Path.Combine(folder, "Strings.en.resx"));
        static string Placeholders(string s) => string.Join(",",
            System.Text.RegularExpressions.Regex.Matches(s, @"\{(\d)").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));

        Assert.Equal(ru.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));
        Assert.All(ru.Keys, k => Assert.True(Placeholders(ru[k]) == Placeholders(en[k]), "подстановки: " + k));
        Assert.All(en, p => Assert.False(System.Text.RegularExpressions.Regex.IsMatch(p.Value, "[А-Яа-я]"), p.Key));
    }

    [Theory]
    [InlineData(null, "ru-RU", "ru")]
    [InlineData(null, "de-DE", "en")]
    [InlineData("en", "ru-RU", "en")]
    [InlineData("ru", "en-US", "ru")]
    [InlineData("xx", "en-US", "en")]
    public void Language_follows_windows_until_user_chooses(string? saved, string system, string expected) =>
        Assert.Equal(expected, Languages.Resolve(saved, System.Globalization.CultureInfo.GetCultureInfo(system)).Name);

    private static string FindSources()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src");
    }
}
