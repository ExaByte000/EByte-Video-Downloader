using VideoDownlader.Services;

namespace VideoDownlader.Tests;

public class PlaylistItemsParserTests
{
    [Theory]
    [InlineData("1, 3, 5, 7-10", "1,3,5,7-10")]
    [InlineData("  ", null)]
    [InlineData("1,,3,", "1,3")]
    [InlineData("7 - 10", "7-10")]
    [InlineData("1–5", "1-5")]
    [InlineData("1;2", "1,2")]
    [InlineData("3,3,3", "3")]
    [InlineData("5-5", "5")]
    public void Accepts_human_input(string input, string? expected)
    {
        Assert.True(PlaylistItemsParser.TryNormalize(input, out var normalized, out _));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("10-7")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("5-")]
    [InlineData("1-2-3")]
    [InlineData("abc")]
    [InlineData("1:3")]
    [InlineData("99999999999")]
    [InlineData(",")]
    public void Rejects_bad_input_with_explanation(string input)
    {
        Assert.False(PlaylistItemsParser.TryNormalize(input, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class UrlInputParserTests
{
    [Theory]
    [InlineData("https://youtu.be/abc", "https://youtu.be/abc")]
    [InlineData("youtube.com/watch?v=abc", "https://youtube.com/watch?v=abc")]
    [InlineData("«https://youtu.be/abc»", "https://youtu.be/abc")]
    [InlineData("<https://youtu.be/abc>,", "https://youtu.be/abc")]
    [InlineData("http://127.0.0.1:8080/v.mp4", "http://127.0.0.1:8080/v.mp4")]
    public void Recognizes_links(string input, string expected)
    {
        var urls = UrlInputParser.Parse(input, out var invalid);
        Assert.Equal(new[] { expected }, urls);
        Assert.Empty(invalid);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://x.com/a")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pass@evil.com/x")]
    [InlineData("1.5")]
    [InlineData("--exec")]
    public void Rejects_dangerous_or_garbage_input(string input)
    {
        Assert.Empty(UrlInputParser.Parse(input, out var invalid));
        Assert.Single(invalid);
    }

    [Fact]
    public void Splits_lines_and_removes_duplicates()
    {
        var urls = UrlInputParser.Parse("https://youtu.be/a\r\nhttps://youtu.be/b\u00A0https://youtu.be/a", out _);
        Assert.Equal(new[] { "https://youtu.be/a", "https://youtu.be/b" }, urls);
    }
}

public class UrlClassifierTests
{
    private readonly UrlClassifier _classifier = new();

    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PL1", true)]
    [InlineData("https://www.youtube.com/watch?v=a&list=PL1", false)]
    [InlineData("https://notyoutube.com/playlist?list=PL1", false)]
    public void Detects_playlist_page(string url, bool expected) => Assert.Equal(expected, _classifier.IsPlaylistPage(url));

    [Theory]
    [InlineData("https://m.youtube.com/watch?v=a&list=PL1", true)]
    [InlineData("https://youtu.be/a", false)]
    public void Detects_playlist_parameter(string url, bool expected) => Assert.Equal(expected, _classifier.HasPlaylistParameter(url));

    [Theory]
    [InlineData("https://clips.twitch.tv/Abc", true)]
    [InlineData("https://www.twitch.tv/user/clip/Abc", true)]
    [InlineData("https://www.twitch.tv/user", false)]
    public void Detects_twitch_clip(string url, bool expected) => Assert.Equal(expected, _classifier.IsTwitchClip(url));
}

public class DestinationValidatorTests
{
    private static bool Try(string input, out string? error) =>
        DestinationValidator.TryPrepare(input, out _, out error, out _);

    [Fact]
    public void Accepts_quoted_full_path_and_creates_folder()
    {
        using var dir = new TempDir();
        string target = dir.File("videos");

        Assert.True(Try($"\"{target}\"", out _));
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFiles(target));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Videos")]
    [InlineData(@"\Videos")]
    [InlineData(@"C:\Windows\System32\vd")]
    [InlineData(@"C:\Program Files\vd")]
    [InlineData(@"C:\CON\x")]
    [InlineData(@"C:\abc.")]
    [InlineData(@"C:\a?b")]
    [InlineData(@"\\?\C:\x")]
    public void Rejects_unsafe_folders(string input)
    {
        Assert.False(Try(input, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Rejects_file_instead_of_folder()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "x");

        Assert.False(Try(dir.File("a.txt"), out _));
    }
}
