using System.Text.RegularExpressions;

namespace EByteVideoDownloader.Core.Downloading;

/// <summary>Чистая сборка аргументов командной строки: без запуска процессов и работы с файлами.</summary>
public static class YtDlpArguments
{
    /// <summary>Метка строки прогресса. В шаблоне только числа: текст там yt-dlp пишет в cp1251.</summary>
    public const string ProgressPrefix = "@@P ";

    private const string ProgressTemplate = "download:" + ProgressPrefix +
        "%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s";

    // Плейлист — в подпапку с номерами; одиночное видео — прямо в папку назначения (playlist_title пуст → ".").
    // [id] не даёт разным видео затереть друг друга, высота кадра — разным качествам одного видео.
    private const string OutputTemplate =
        "%(playlist_title|.).100B/%(playlist_index&{} - |)s%(title).150B [%(id)s]%(height& {}p|)s.%(ext)s";

    /// <summary>Метка строки с путём готового файла при сборке во временной папке.</summary>
    public const string FilePrefix = "@@F ";

    /// <summary>
    /// Конвертируемые форматы собираются здесь: yt-dlp называет промежуточный файл как обычный MP4
    /// и с --force-overwrites удалил бы уже скачанный пользователем.
    /// </summary>
    public static string StageFolder(string tempFolder) => Path.Combine(tempFolder, "stage");

    public static List<string> Download(DownloadRequest request, string tempFolder, string? ffmpegFolder, string? cookieFile)
    {
        // В -P yt-dlp подставляет шаблоны и в путь, поэтому '%' экранируем
        static string Escape(string path) => path.Replace("%", "%%");

        var args = new List<string>
        {
            "--newline",
            "--color", "never",
            "--no-mtime",
            "--progress-delta", "0.5",
            "--progress-template", ProgressTemplate,
            "--concurrent-fragments", "4",
            "-P", "home:" + Escape(request.Quality.Converts ? StageFolder(tempFolder) : request.DestinationFolder),
            "-P", "temp:" + Escape(request.Quality.Converts ? Path.Combine(tempFolder, "work") : tempFolder),
            "-o", OutputTemplate,
            "--force-overwrites",
            // Название плейлиста становится именем папки: «..» вышло бы на уровень выше, «abc.» Windows не создаст
            "--replace-in-metadata", "playlist_title", @"^[\s.]+|[\s.]+$", "",
            "--replace-in-metadata", "playlist_title", "^$", "_",
            // Имена устройств Windows (CON, NUL…) не годятся для папки
            "--replace-in-metadata", "playlist_title", @"^(?i:con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$", @"_\g<0>",
            "--windows-filenames",
            request.WholePlaylist ? "--yes-playlist" : "--no-playlist",
        };

        if (!string.IsNullOrWhiteSpace(request.PlaylistItems))
            args.AddRange(new[] { "--playlist-items", request.PlaylistItems });
        if (!string.IsNullOrEmpty(ffmpegFolder))
            args.AddRange(new[] { "--ffmpeg-location", ffmpegFolder });
        if (cookieFile != null)
            args.AddRange(new[] { "--cookies", cookieFile });

        if (request.Quality.Converts)
            args.AddRange(new[] { "--print", "after_move:" + FilePrefix + "%(filepath)s", "--no-quiet", "--no-simulate" });

        args.AddRange(ApplyAudioLanguage(request.Quality.Args, request.AudioLanguage));

        // "--" защищает от ссылок, начинающихся с "-"
        args.Add("--");
        args.Add(request.Url);
        return args;
    }

    public static List<string> MediaInfo(string url, string? cookieFile)
    {
        var args = new List<string>();
        if (cookieFile != null)
            args.AddRange(new[] { "--cookies", cookieFile });
        // --playlist-items 1: даже у плейлиста придёт один JSON одной строкой
        args.AddRange(new[] { "--no-warnings", "--no-playlist", "--playlist-items", "1", "--dump-json", "--", url });
        return args;
    }

    /// <summary>
    /// «bv+ba/b» → «bv+ba[language=en-US]/b/bv+ba/b». Исходный выбор остаётся в конце: если дорожки
    /// на этом языке нет, загрузка не сломается.
    /// </summary>
    public static IReadOnlyList<string> ApplyAudioLanguage(IReadOnlyList<string> qualityArgs, string? language)
    {
        if (!AudioTrack.IsSafeLanguage(language))
            return qualityArgs;

        var result = qualityArgs.ToList();
        int i = result.IndexOf("-f");
        if (i < 0 || i + 1 >= result.Count)
            return result;

        string original = result[i + 1];
        string withLanguage = Regex.Replace(original, @"\bba\b", $"ba[language={language}]");
        if (withLanguage != original)
            result[i + 1] = withLanguage + "/" + original;
        return result;
    }
}
