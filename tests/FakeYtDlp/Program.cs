// Подделка yt-dlp для тестов. Сценарий задаётся адресом ссылки: https://test.invalid/<сценарий>
using System.Text;
using System.Text.Json;

Console.OutputEncoding = new UTF8Encoding(false);

string url = args.Length > 0 ? args[^1] : string.Empty;
string scenario = url.Split('/').Last();

if (args.Contains("-U"))
{
    Console.WriteLine("yt-dlp is up to date (fake)");
    return 0;
}

if (args.Contains("--dump-json"))
{
    if (scenario == "no-video")
    {
        Console.Error.WriteLine("ERROR: Unsupported URL: " + url);
        return 1;
    }
    Console.WriteLine(JsonSerializer.Serialize(Fixtures.Info(scenario)));
    return 0;
}

// Всё, что получила подделка, тест видит в выводе
foreach (var arg in args)
    Console.WriteLine("ARG:" + arg);

if (args.Contains("--remux-video"))
{
    string home = args.First(a => a.StartsWith("home:"))[5..].Replace("%%", "%");
    string file = Path.Combine(home, "Плейлист", "1 - ролик.mkv");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, "converted");
    Console.WriteLine("@@F " + file);
    return 0;
}

switch (scenario)
{
    case "success":
        Console.WriteLine("[youtube] abc: Downloading webpage");
        Console.WriteLine("[info] abc: Downloading 1 format(s): 137+140");
        Console.WriteLine(@"[download] Destination: C:\tmp\Видео про котиков [abc] 1080p.f137.mp4");
        Console.WriteLine("@@P 50|100|NA|1000|5");
        Console.WriteLine("@@P 100|NA|100|NA|NA");
        return 0;

    case "playlist":
        Console.WriteLine("[download] Downloading playlist: Лекции");
        Console.WriteLine("[download] Downloading item 1 of 2");
        Console.WriteLine(@"[download] Destination: C:\tmp\Лекции\1 - Первая [a] 720p.webm");
        Console.WriteLine("[download] Downloading item 2 of 2");
        Console.Error.WriteLine("ERROR: [youtube] b: Private video");
        return 1;

    case "error":
        Console.Error.WriteLine("ERROR: [youtube] x: Sign in to confirm you’re not a bot.");
        return 1;

    case "hang":
        Console.WriteLine("PID:" + Environment.ProcessId);
        Thread.Sleep(TimeSpan.FromMinutes(5));
        return 0;

    default:
        return 0;
}

internal static class Fixtures
{
    private static object Video(string id, int width, int height, string codec, string ext) =>
        new { format_id = id, ext, vcodec = codec, acodec = "none", width, height, vbr = height * 3.0, filesize = height * 1000L };

    private static object Audio(string id, string codec, string ext, double abr, string language, int preference, string note) =>
        new { format_id = id, ext, vcodec = "none", acodec = codec, abr, filesize = 500L, language, language_preference = preference, format_note = note };

    public static object Info(string scenario)
    {
        var formats = new List<object>
        {
            Video("133", 426, 240, "avc1.4D4015", "mp4"),
            Video("137", 1920, 1080, "avc1.640028", "mp4"),
            Video("271", 2560, 1440, "vp9", "webm"),
            Video("313", 3840, 2160, "vp9", "webm"),
        };

        if (scenario == "multilang")
        {
            // Перевод намеренно «жирнее» оригинала: раньше программа из-за этого выбирала его
            formats.Add(Audio("140-0", "mp4a.40.2", "m4a", 192, "en-US", -1, "English (US)"));
            formats.Add(Audio("140-1", "mp4a.40.2", "m4a", 128, "ru", 10, "Russian original (default)"));
            formats.Add(Audio("251-0", "opus", "webm", 160, "en-US", -1, "English (US)"));
            formats.Add(Audio("251-1", "opus", "webm", 120, "ru", 10, "Russian original (default)"));
        }
        else
        {
            formats.Add(Audio("140", "mp4a.40.2", "m4a", 128, "ru", -1, "medium"));
            formats.Add(Audio("140-drc", "mp4a.40.2", "m4a", 130, "ru", -1, "medium, DRC"));
            formats.Add(Audio("251", "opus", "webm", 120, "ru", -1, "medium"));
        }

        return new
        {
            title = "Тестовое видео",
            playlist_id = scenario == "channel" ? "UC123" : null,
            formats,
        };
    }
}
