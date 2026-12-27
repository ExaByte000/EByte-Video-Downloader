namespace EByteVideoDownloader.Tests;

public class DownloadQueueTests
{
    private readonly ManualDownloader _downloader = new();

    private DownloadQueue Create(int parallel = 2) => new(_downloader, new NullLogger()) { MaxParallel = parallel };

    private static DownloadRequest Request(string id) =>
        new("https://youtu.be/" + id, @"C:\v", QualityOption.Default, false, null);

    [Fact]
    public void Runs_no_more_than_limit()
    {
        var queue = Create(2);
        var items = new[] { "a", "b", "c" }.Select(id => queue.Enqueue(Request(id))).ToList();

        Assert.Equal(2, _downloader.Running.Count);
        Assert.Equal(DownloadStatus.Queued, items[2].Status);
    }

    [Fact]
    public async Task Finished_download_starts_next_and_notifies()
    {
        var queue = Create(1);
        var finished = new List<DownloadItem>();
        queue.ItemFinished += (_, item) => finished.Add(item);
        var first = queue.Enqueue(Request("a"));
        var second = queue.Enqueue(Request("b"));

        _downloader.Succeed(0);
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Completed, first.Status);
        Assert.Equal(DownloadStatus.Running, second.Status);
        Assert.Equal(new[] { first }, finished);
    }

    [Fact]
    public void Duplicate_is_recognized_but_other_folder_or_language_is_not()
    {
        var queue = Create();
        queue.Enqueue(Request("a"));

        Assert.True(queue.IsDuplicate(Request("a")));
        Assert.False(queue.IsDuplicate(Request("a") with { DestinationFolder = @"C:\other" }));
        Assert.False(queue.IsDuplicate(Request("a") with { AudioLanguage = "en" }));
    }

    [Fact]
    public async Task Shutdown_cancels_everything_and_blocks_new_items()
    {
        var queue = Create(1);
        var running = queue.Enqueue(Request("a"));
        var waiting = queue.Enqueue(Request("b"));

        queue.Shutdown();
        await Task.Delay(100);

        Assert.Equal(DownloadStatus.Canceled, running.Status);
        Assert.Equal(DownloadStatus.Canceled, waiting.Status);
        Assert.Single(_downloader.Running);
        Assert.Throws<InvalidOperationException>(() => queue.Enqueue(Request("c")));
    }

    [Fact]
    public void Downloader_exception_marks_item_failed()
    {
        _downloader.Throw = true;

        var item = Create().Enqueue(Request("a"));

        Assert.Equal(DownloadStatus.Failed, item.Status);
    }

    [Fact]
    public void Conversion_is_shown_instead_of_frozen_percent()
    {
        var item = new DownloadItem(1, Request("a")) { Status = DownloadStatus.Running };
        item.SetProgress(new DownloadProgress(100, 100, null, null));
        var listener = new RecordingListener();
        new YtDlpOutputParser(listener).Handle("[ExtractAudio] Destination: a.mp3");

        item.SetProcessing();

        Assert.Equal(1, listener.Processing);
        Assert.True(item.IsIndeterminate);
        Assert.Contains("Конвертация", item.Details);
    }

    [Fact]
    public void Progress_is_clamped_and_zero_total_is_indeterminate()
    {
        var item = new DownloadItem(1, Request("a")) { Status = DownloadStatus.Running };

        item.SetProgress(new DownloadProgress(5e9, 1e9, null, null));
        Assert.Equal(100, item.ProgressValue);

        item.SetProgress(new DownloadProgress(10, 0, null, null));
        Assert.True(item.IsIndeterminate);
    }
}

public class SettingsServiceTests
{
    [Fact]
    public void Values_survive_restart()
    {
        using var dir = new TempDir();
        var first = new SettingsService(dir.Path) { LastPath = @"D:\Мои видео", MaxParallel = 4, QualityKey = "1440", WholePlaylist = true };
        first.Save();

        var second = new SettingsService(dir.Path);

        Assert.Equal(@"D:\Мои видео", second.LastPath);
        Assert.Equal(4, second.MaxParallel);
        Assert.Equal("1440", second.QualityKey);
        Assert.True(second.WholePlaylist);
    }

    [Fact]
    public void Broken_file_is_set_aside_with_warning()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), "{ broken");

        var settings = new SettingsService(dir.Path);

        Assert.NotNull(settings.LoadWarning);
        Assert.Equal(2, settings.MaxParallel);
        Assert.Single(Directory.GetFiles(dir.Path, "settings.json.broken-*"));
    }
}

public class HistoryStoreTests
{
    private static DownloadItem Item(int number, DownloadStatus status) =>
        new(number, new DownloadRequest("https://youtu.be/" + number, @"C:\v", QualityOption.Default, false, null)) { Status = status };

    [Fact]
    public void Unfinished_downloads_come_back_as_canceled()
    {
        using var dir = new TempDir();
        new HistoryStore(dir.Path).Save(new[] { Item(1, DownloadStatus.Completed), Item(2, DownloadStatus.Running) });

        var loaded = new HistoryStore(dir.Path).Load();

        Assert.Equal(new[] { DownloadStatus.Completed, DownloadStatus.Canceled }, loaded.Select(i => i.Status));
    }

    [Fact]
    public void Keeps_only_latest_records()
    {
        using var dir = new TempDir();
        var store = new HistoryStore(dir.Path);
        store.Save(Enumerable.Range(1, HistoryStore.MaxItems + 10).Select(i => Item(i, DownloadStatus.Canceled)));

        var loaded = store.Load();

        Assert.Equal(HistoryStore.MaxItems, loaded.Count);
        Assert.Equal(11, loaded[0].Number);
    }

    [Fact]
    public void Broken_file_gives_empty_history()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("history.json"), "[{");

        Assert.Empty(new HistoryStore(dir.Path).Load());
    }
}

public class CookieStoreTests
{
    private static readonly CookieData[] Cookies =
    {
        new(".youtube.com", "/", "LOGIN_INFO", "secret-value", true, true, DateTime.UtcNow.AddDays(1)),
        new(".evil.com", "/", "TRACK", "x", false, false, null),
    };

    [Fact]
    public void Stored_encrypted_and_foreign_domains_dropped()
    {
        using var dir = new TempDir();
        var store = new CookieStore(dir.Path);
        store.Save(Cookies);

        string raw = File.ReadAllText(dir.File("youtube-cookies.bin"));

        Assert.True(store.IsSignedIn);
        Assert.DoesNotContain("secret-value", raw);
        Assert.Equal(new[] { "LOGIN_INFO" }, store.Load().Select(c => c.Name));
    }

    [Fact]
    public void Sign_out_removes_data()
    {
        using var dir = new TempDir();
        var store = new CookieStore(dir.Path);
        store.Save(Cookies);

        store.SignOut();

        Assert.False(store.IsSignedIn);
        Assert.False(File.Exists(dir.File("youtube-cookies.bin")));
    }

    [Fact]
    public void Garbage_file_means_signed_out()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.File("youtube-cookies.bin"), new byte[] { 1, 2, 3 });

        Assert.False(new CookieStore(dir.Path).IsSignedIn);
    }
}

public class FileTests
{
    [Fact]
    public void Temp_folder_in_use_survives_cleanup_and_is_removed_on_dispose()
    {
        var service = new TempFolderService();
        var folder = service.CreateTempFolder();

        service.CleanupStaleTempFolders();
        Assert.True(Directory.Exists(folder.Path));

        folder.Dispose();
        Assert.False(Directory.Exists(folder.Path));
    }

    [Fact]
    public void Log_is_written_with_session_header()
    {
        using var dir = new TempDir();
        using var logger = new FileLogger(dir.Path);
        logger.Warn("проверка");
        logger.Flush();

        string text = File.ReadAllText(logger.FilePath);

        Assert.Contains("════", text);
        Assert.Contains("[!] проверка", text);
    }
}

public class InstallTests
{
    [Fact]
    public void Install_root_is_recognized_only_for_velopack_layout()
    {
        using var dir = new TempDir();
        string current = Path.Combine(dir.Path, "current");
        Directory.CreateDirectory(current);
        Assert.Null(AppPaths.InstallRoot(current + "\\"));

        File.WriteAllText(dir.File("Update.exe"), "");
        Assert.Equal(dir.Path, AppPaths.InstallRoot(current + "\\"));
        Assert.Null(AppPaths.InstallRoot(dir.Path));
    }

    [Fact]
    public void Install_folder_never_matches_data_folder()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "build", "release.ps1")))
            root = root.Parent;

        string script = File.ReadAllText(Path.Combine(root.FullName, "build", "release.ps1"));

        Assert.Contains("'EByte.VideoDownloader'", script);
        Assert.NotEqual("EByte.VideoDownloader", AppPaths.FolderName, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ytdlp_copy_appears_once_and_is_not_rolled_back()
    {
        using var dir = new TempDir();
        string bundled = dir.File("bundled.exe"), own = dir.File(Path.Combine("tools", "yt-dlp.exe"));
        File.WriteAllText(bundled, "из поставки");

        Assert.Equal(own, ToolPaths.KeepNewest(bundled, own));
        File.WriteAllText(own, "обновлён пользователем");
        ToolPaths.KeepNewest(bundled, own);

        Assert.Equal("обновлён пользователем", File.ReadAllText(own));
    }
}

public class SignOutTests
{
    [Fact]
    public void Sign_out_reports_files_that_could_not_be_deleted()
    {
        using var dir = new TempDir();
        var store = new CookieStore(dir.Path);
        Directory.CreateDirectory(store.BrowserProfileFolder);
        string busy = Path.Combine(store.BrowserProfileFolder, "Cookies");

        using (new FileStream(busy, FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.False(store.SignOut());

        Assert.True(store.SignOut());
        Assert.False(Directory.Exists(store.BrowserProfileFolder));
    }
}

public class SecurityTests
{
    private static CookieData Cookie(string domain) => new(domain, "/", "SID", "v", true, true, null);

    [Fact]
    public void Only_youtube_cookies_are_stored()
    {
        using var dir = new TempDir();
        var store = new CookieStore(dir.Path);

        store.Save(new[] { Cookie(".youtube.com"), Cookie(".google.com"), Cookie("accounts.google.com") });

        Assert.Equal(new[] { ".youtube.com" }, store.Load().Select(c => c.Domain));
    }

    [Fact]
    public void Cookie_copies_of_running_downloads_are_deleted_immediately()
    {
        using var dir = new TempDir();
        var temp = new TempFolderService(dir.Path);
        using var folder = temp.CreateTempFolder();
        string copy = Path.Combine(folder.Path, CookieStore.ExportFileName);
        File.WriteAllText(copy, "secret");

        temp.DeleteCookieCopies();

        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void Leftover_cookie_copy_is_removed_at_next_start_without_delay()
    {
        using var dir = new TempDir();
        string crashed = Path.Combine(dir.Path, "crashed");
        Directory.CreateDirectory(crashed);
        File.WriteAllText(Path.Combine(crashed, CookieStore.ExportFileName), "secret");

        new TempFolderService(dir.Path).CleanupStaleTempFolders();

        Assert.False(Directory.Exists(crashed));
    }

    [Theory]
    [InlineData("https://accounts.google.com/signin", true)]
    [InlineData("https://accounts.google.co.uk/accounts/SetSID", true)]
    [InlineData("https://www.youtube.com/", true)]
    [InlineData("http://accounts.google.com/", false)]
    [InlineData("https://google.com.evil.io/", false)]
    [InlineData("https://evilgoogle.com/", false)]
    [InlineData("file:///C:/Windows", false)]
    public void Login_window_stays_on_google_and_youtube(string url, bool allowed) =>
        Assert.Equal(allowed, LoginNavigation.IsAllowed(url));
}

public class MigrationTests
{
    [Fact]
    public void Data_moves_from_old_name_once_and_login_is_not_duplicated()
    {
        using var dir = new TempDir();
        string old = dir.File("old"), fresh = dir.File("new");
        Directory.CreateDirectory(old);
        foreach (var name in new[] { "settings.json", "history.json", "youtube-cookies.bin" })
            File.WriteAllText(Path.Combine(old, name), name);

        Directory.CreateDirectory(Path.Combine(old, "LoginBrowser"));

        AppPaths.Migrate(old, fresh);
        File.WriteAllText(Path.Combine(old, "settings.json"), "changed later");
        AppPaths.Migrate(old, fresh);

        Assert.Equal("settings.json", File.ReadAllText(Path.Combine(fresh, "settings.json")));
        Assert.True(File.Exists(Path.Combine(fresh, "youtube-cookies.bin")));
        Assert.True(File.Exists(Path.Combine(old, "history.json")));
        Assert.False(File.Exists(Path.Combine(old, "youtube-cookies.bin")));
        Assert.True(Directory.Exists(Path.Combine(fresh, "LoginBrowser")));
        Assert.False(Directory.Exists(Path.Combine(old, "LoginBrowser")));
    }
}
