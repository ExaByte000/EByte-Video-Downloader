using System.Diagnostics;

namespace EByteVideoDownloader.Tests;

/// <summary>Загрузчик против поддельного yt-dlp: настоящие процессы, но без сети.</summary>
public class DownloaderTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private YtDlpDownloader Create(ICookieStore? cookies = null, string? deno = null, string? ffmpeg = null) =>
        Fake.Downloader(cookies ?? new CookieStore(_dir.Path), deno, ffmpeg);

    private DownloadRequest Request(string scenario, string quality = "mp4", bool whole = false, string? items = null, string? language = null) =>
        new("https://test.invalid/" + scenario, _dir.Path, QualityOption.FindPreset(quality)!, whole, items, language);

    private async Task<(DownloadResult Result, RecordingListener Listener)> Run(DownloadRequest request, YtDlpDownloader? downloader = null)
    {
        var listener = new RecordingListener();
        var result = await (downloader ?? Create()).DownloadAsync(request, listener, CancellationToken.None);
        return (result, listener);
    }

    [Fact]
    public async Task Success_reports_progress_and_clean_title()
    {
        var (result, listener) = await Run(Request("success"));

        Assert.Equal(DownloadOutcome.Success, result.Outcome);
        Assert.Equal(new[] { "Видео про котиков" }, listener.Files);
        Assert.Equal(new double?[] { 50, 100 }, listener.Progress.Select(p => p.Percent));
        // служебные сетевые шаги в лог не попадают
        Assert.DoesNotContain(listener.Output, l => l.Contains("Downloading webpage"));
    }

    [Fact]
    public async Task Arguments_protect_from_user_config_and_injection()
    {
        var (_, listener) = await Run(Request("success"));
        var args = listener.Args.ToList();

        Assert.Contains("--ignore-config", args);
        Assert.Contains("--no-plugin-dirs", args);
        Assert.Contains("--no-playlist", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("https://test.invalid/success", args[^1]);
    }

    [Fact]
    public async Task Different_quality_gets_different_file_name_and_is_not_skipped()
    {
        // Регрессия: «скачать 4K» после 144p не делало ничего, потому что имя файла было одинаковым
        var (_, listener) = await Run(Request("success"));
        var args = listener.Args.ToList();

        Assert.Contains("%(height& {}p|)s", args[args.IndexOf("-o") + 1]);
        Assert.Contains("--force-overwrites", args);
    }

    [Theory]
    [InlineData("mkv")]
    [InlineData("mov")]
    [InlineData("avi")]
    [InlineData("mp3")]
    [InlineData("opus")]
    public async Task Converted_file_is_built_aside_and_then_moved(string container)
    {
        string folder = _dir.File("out");
        var (result, listener) = await Run(Request("success", container) with { DestinationFolder = folder });

        Assert.Equal(DownloadOutcome.Success, result.Outcome);
        Assert.DoesNotContain("home:" + folder, listener.Args);   // yt-dlp не пишет прямо в папку пользователя
        Assert.Equal("converted", File.ReadAllText(Path.Combine(folder, "Плейлист", "1 - ролик.mkv")));
    }

    [Fact]
    public async Task Failed_move_is_reported()
    {
        File.WriteAllText(_dir.File("out"), "это файл, а не папка");
        var (result, _) = await Run(Request("success", "mkv") with { DestinationFolder = _dir.File("out") });

        Assert.Equal(DownloadOutcome.Failed, result.Outcome);
        Assert.Contains("перенести", result.LastError);
    }

    [Fact]
    public async Task Percent_sign_in_folder_is_escaped()
    {
        string folder = _dir.File("100% done");
        var (_, listener) = await Run(Request("success") with { DestinationFolder = folder });

        Assert.Contains("home:" + folder.Replace("%", "%%"), listener.Args);
    }

    [Fact]
    public async Task Playlist_items_ffmpeg_and_language_are_passed()
    {
        var downloader = Create(ffmpeg: @"C:\ff");
        var (_, listener) = await Run(Request("success", whole: true, items: "1,3-5", language: "en-US"), downloader);
        var args = listener.Args.ToList();

        Assert.Contains("--yes-playlist", args);
        Assert.Equal("1,3-5", args[args.IndexOf("--playlist-items") + 1]);
        Assert.Equal(@"C:\ff", args[args.IndexOf("--ffmpeg-location") + 1]);
        Assert.Equal("bv+ba[language=en-US]/b/bv+ba/b", args[args.IndexOf("-f") + 1]);
    }

    [Fact]
    public async Task Deno_is_used_when_present()
    {
        string deno = _dir.File("deno.exe");
        File.WriteAllText(deno, "");
        var (_, listener) = await Run(Request("success"), Create(deno: deno));

        Assert.Contains("deno:" + deno, listener.Args);
    }

    [Fact]
    public async Task Cookies_are_passed_only_when_signed_in()
    {
        var cookies = new CookieStore(_dir.Path);
        var youtube = Request("success") with { Url = "https://www.youtube.com/success" };
        var (_, before) = await Run(youtube, Create(cookies));
        cookies.Save(new[] { new CookieData(".youtube.com", "/", "LOGIN_INFO", "v", true, true, null) });
        var (_, after) = await Run(youtube, Create(cookies));

        Assert.DoesNotContain("--cookies", before.Args);
        Assert.Contains("--cookies", after.Args);
        var (_, other) = await Run(Request("success"), Create(cookies));
        Assert.DoesNotContain("--cookies", other.Args);   // чужому сайту куки не передаются
    }

    [Fact]
    public async Task Partly_failed_playlist_is_partial_success()
    {
        var (result, listener) = await Run(Request("playlist", whole: true));

        Assert.Equal(DownloadOutcome.PartialSuccess, result.Outcome);
        Assert.Equal("Лекции", listener.Playlist);
        Assert.Equal(new[] { (1, 2), (2, 2) }, listener.Items);
        Assert.Equal(new[] { "Первая" }, listener.Files);
        Assert.Single(listener.Errors);
    }

    [Fact]
    public async Task Youtube_error_is_explained_in_plain_words()
    {
        var (result, _) = await Run(Request("error"));

        Assert.Equal(DownloadOutcome.Failed, result.Outcome);
        Assert.Contains("Войти в YouTube", result.LastError);
    }

    [Fact]
    public async Task Cancel_kills_the_process()
    {
        using var cts = new CancellationTokenSource();
        var listener = new RecordingListener();
        var task = Create().DownloadAsync(Request("hang"), listener, cts.Token);

        for (int i = 0; i < 200 && listener.FindLine("PID:") == null; i++)
            await Task.Delay(50);
        int pid = int.Parse(listener.FindLine("PID:")![4..]);

        cts.Cancel();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(DownloadOutcome.Canceled, result.Outcome);
        Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == pid && p.ProcessName == "FakeYtDlp");
    }

    [Fact]
    public async Task Missing_exe_is_a_failure_not_a_crash()
    {
        var downloader = Fake.Downloader(new CookieStore(_dir.Path), exe: _dir.File("nope.exe"));

        var result = await downloader.DownloadAsync(Request("success"), new RecordingListener(), CancellationToken.None);

        Assert.Equal(DownloadOutcome.Failed, result.Outcome);
    }

    [Theory]
    [InlineData("Sign in to confirm your age", "возрасту")]
    [InlineData("[youtube] x: Private video", "приватное")]
    [InlineData("This video is members-only", "спонсоров")]
    [InlineData("HTTP Error 429: Too Many Requests", "429")]
    [InlineData("Requested format is not available", "deno")]
    [InlineData("Unsupported URL: https://example.com/", "Unsupported URL")]
    public void Explains_errors(string error, string expected) =>
        Assert.Contains(expected, Fake.Errors(new CookieStore(_dir.Path), false).Explain(error));
}

public class MediaInfoTests
{
    private static async Task<MediaInfo> Get(string scenario)
    {
        using var dir = new TempDir();
        return await Fake.Media(new CookieStore(dir.Path)).GetMediaInfoAsync("https://test.invalid/" + scenario, CancellationToken.None);
    }
    [Fact]
    public async Task Sorted_by_container_then_quality()
    {
        var info = await Get("single");

        Assert.Equal("Тестовое видео", info.Title);
        Assert.Equal(new[] { "mp4", "mkv", "mov", "webm", "avi" }, info.Formats.Select(f => f.FinalContainer).Distinct());
        Assert.All(info.Formats.GroupBy(f => f.FinalContainer), group =>
            Assert.Equal(group.OrderByDescending(f => f.Height).Select(f => f.Height), group.Select(f => f.Height)));
    }

    [Fact]
    public async Task Mkv_has_all_resolutions_and_mov_avi_only_h264()
    {
        var formats = (await Get("single")).Formats;
        int?[] Heights(string c) => formats.Where(f => f.FinalContainer == c).Select(f => f.Height).ToArray();

        Assert.Equal(new int?[] { 2160, 1440, 1080, 240 }, Heights("mkv"));
        Assert.Equal(new int?[] { 1080, 240 }, Heights("mov"));
        Assert.Equal(new int?[] { 1080, 240 }, Heights("avi"));
        Assert.All(formats.Where(f => f.FinalContainer == "avi"), f => Assert.Equal("mp3", f.Acodec));
    }

    [Fact]
    public async Task Every_video_format_has_sound_and_prefers_non_drc_audio()
    {
        var info = await Get("single");

        Assert.All(info.Formats, f => Assert.NotNull(f.Acodec));
        Assert.Contains(info.Formats, f => f.FormatId == "137+140");
        Assert.DoesNotContain(info.Formats, f => f.FormatId!.Contains("drc"));
    }

    [Fact]
    public async Task One_language_means_no_audio_choice()
    {
        var info = await Get("single");

        Assert.Empty(info.AudioTracks!);
    }

    [Fact]
    public async Task Original_track_is_first_and_formats_follow_chosen_language()
    {
        var info = await Get("multilang");

        Assert.Equal(new[] { null, "en-US" }, info.AudioTracks!.Select(t => t.Language));
        Assert.True(info.AudioTracks![0].IsOriginal);
        Assert.Contains(info.Formats, f => f.FormatId == "137+ba[acodec^=mp4a]");
    }

    [Fact]
    public async Task Channel_is_marked_as_playlist() => Assert.True((await Get("channel")).IsPlaylist);

    [Fact]
    public async Task Page_without_video_throws_with_message()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Get("no-video"));
        Assert.Contains("Unsupported URL", ex.Message);
    }
}

public class AudioTrackTests
{
    // Так YouTube отвечает вошедшим в аккаунт: у перевода на язык аккаунта тоже положительный приоритет
    [Theory]
    [InlineData("Russian original (default)")]
    [InlineData("medium")]
    public void Default_dub_of_signed_in_user_stays_selectable(string originalNote)
    {
        string json = $$"""
            {"formats":[
              {"format_id":"140-0","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","language":"en-US","language_preference":5,"format_note":"English (US) (default)"},
              {"format_id":"140-1","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","language":"es-US","language_preference":-1,"format_note":"Spanish (US)"},
              {"format_id":"140-2","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","language":"ru","language_preference":10,"format_note":"{{originalNote}}"}
            ]}
            """;
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        var tracks = new FormatListBuilder(new UrlClassifier()).Build(doc.RootElement, "https://youtu.be/a").AudioTracks!;

        Assert.Equal(3, tracks.Count);
        Assert.Contains("Русский", tracks[0].Title);
        Assert.Equal(new[] { "en-US", "es-US" }, tracks.Skip(1).Select(t => t.Language).OrderBy(l => l));
    }
}

public class QualityOptionTests
{
    [Fact]
    public void Audio_language_is_applied_with_fallback()
    {
        var args = YtDlpArguments.ApplyAudioLanguage(QualityOption.FindPreset("mp3")!.Args, "ru");

        Assert.Equal("ba[language=ru]/b/ba/b", args[1]);
    }

    [Fact]
    public void Unsafe_language_code_is_ignored()
    {
        var args = YtDlpArguments.ApplyAudioLanguage(QualityOption.Default.Args, "en]/b --exec calc");

        Assert.Equal("bv+ba/b", args[1]);
    }

    [Fact]
    public void Presets_are_five_containers_then_six_audio_formats()
    {
        Assert.Equal(new[] { "mp4", "mkv", "mov", "webm", "avi", "mp3", "m4a", "flac", "wav", "ogg", "opus" },
            QualityOption.Presets.Select(p => p.Key));
        Assert.All(QualityOption.Presets, p => Assert.NotEqual("Quality_" + p.Key, p.Title));
    }

    [Theory]
    [InlineData("best", "mkv")]
    [InlineData("1080", null)]
    public void Old_saved_presets_are_mapped_or_dropped(string saved, string? expected) =>
        Assert.Equal(expected, QualityOption.FindPreset(saved)?.Key);
    [Fact]
    public void Webm_preset_falls_back_to_mkv_on_sites_without_webm()
    {
        var args = QualityOption.FindPreset("webm")!.Args.ToList();

        Assert.Equal("webm/mkv", args[args.IndexOf("--merge-output-format") + 1]);
    }

    [Fact]
    public void Concrete_merged_format_keeps_its_container()
    {
        var option = QualityOption.FromFormat(new FormatInfo { FormatId = "313+251", FinalContainer = "webm" });

        Assert.Equal(new[] { "-f", "313+251", "--merge-output-format", "webm" }, option.Args);
        Assert.False(option.IsPreset);
    }
}
