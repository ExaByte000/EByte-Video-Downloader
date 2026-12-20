using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VideoDownlader.Services
{
    public sealed class YtDlpVideoDownloader : IVideoDownloader
    {
        // Строка прогресса содержит только числа: текст в --progress-template yt-dlp пишет в cp1251,
        // игнорируя --encoding, и кириллица ломается. Названия берём из обычных строк вывода.
        private const string ProgressPrefix = "@@P ";
        private const string ProgressTemplate = "download:" + ProgressPrefix +
            "%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s";

        // Плейлист — в подпапку с номерами файлов; одиночное видео — прямо в папку назначения
        // (для него playlist_title пуст и подставляется "."). [id] исключает перезапись видео с одинаковыми
        // названиями, ограничение длины в байтах — упор в лимит длины пути Windows.
        private const string OutputTemplate =
            "%(playlist_title|.).100B/%(playlist_index&{} - |)s%(title).150B [%(id)s].%(ext)s";

        private static readonly Regex PlaylistStartRx = new(@"^\[download\] Downloading playlist: (.+)$", RegexOptions.Compiled);
        private static readonly Regex PlaylistItemRx = new(@"^\[download\] Downloading item (\d+) of (\d+)", RegexOptions.Compiled);
        private static readonly Regex DestinationRx = new(@"^\[download\] Destination: (.+)$", RegexOptions.Compiled);
        private static readonly Regex AlreadyDownloadedRx = new(@"^\[download\] (.+) has already been downloaded", RegexOptions.Compiled);
        // Служебные сетевые шаги экстракторов ("[youtube] abc: Downloading webpage") — в лог не пишем
        private static readonly Regex NoiseRx = new(@"^\[(?!info\]|download\])[^\]]+\] (Extracting URL:|[^:]+: Downloading )", RegexOptions.Compiled);
        private static readonly Regex FormatSuffixRx = new(@"\.f[\w-]+$", RegexOptions.Compiled);
        private static readonly Regex IdSuffixRx = new(@"\s\[[^\]]+\]$", RegexOptions.Compiled);
        private static readonly Regex IndexPrefixRx = new(@"^\d+ - ", RegexOptions.Compiled);

        private readonly IFileService _fileService;
        private readonly IUrlClassifier _urlClassifier;
        private readonly ContainerRules _containerRules = new();
        private readonly string? _ffmpegLocation;

        /// <param name="ffmpegLocation">Путь к ffmpeg.exe, если он лежит не в PATH (например, рядом с программой).</param>
        public YtDlpVideoDownloader(string exePath, string? ffmpegLocation, IFileService fileService, IUrlClassifier urlClassifier)
        {
            ExePath = exePath ?? throw new ArgumentNullException(nameof(exePath));
            _ffmpegLocation = ffmpegLocation;
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _urlClassifier = urlClassifier ?? throw new ArgumentNullException(nameof(urlClassifier));
        }

        public string ExePath { get; }

        public bool IsAvailable => File.Exists(ExePath);

        // ===================== Форматы =====================

        public async Task<MediaInfo> GetMediaInfoAsync(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(url))
                return new MediaInfo(null, Array.Empty<FormatInfo>());

            // --playlist-items 1: даже если ссылка окажется плейлистом, придёт один JSON одной строкой
            var args = new List<string> { "--no-warnings", "--no-playlist", "--playlist-items", "1", "--dump-json", "--", url };

            using var proc = Start(args);
            var stderrTask = proc.StandardError.ReadToEndAsync();
            string? json;
            try
            {
                json = await proc.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Первой строки достаточно — не ждём остальное
                KillTree(proc);
                await WaitForExitQuietlyAsync(proc).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(json))
            {
                string stderr = await stderrTask.ConfigureAwait(false);
                throw new InvalidOperationException(ExtractError(stderr) ?? "yt-dlp не вернул данных о видео");
            }

            using var doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            string? title = TryGetString(root, "title");

            if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
                return new MediaInfo(title, Array.Empty<FormatInfo>());

            var raw = ParseAllFormats(formats);
            var combined = BuildCombinedFormats(raw, url);
            var deduplicated = DeduplicateFormats(combined);

            // Сначала самые высокие разрешения (4K, 2K, 1080p…), при равном разрешении — более совместимый контейнер
            var containerOrder = new[] { "mp4", "webm", "mkv" };
            var ordered = deduplicated
                .OrderByDescending(f => (long)(f.Width ?? 0) * (f.Height ?? 0))
                .ThenBy(f =>
                {
                    var idx = Array.IndexOf(containerOrder, f.FinalContainer?.ToLowerInvariant());
                    return idx >= 0 ? idx : int.MaxValue;
                })
                .ThenByDescending(f => f.Fps ?? 0)
                .ThenByDescending(f => f.Bitrate ?? 0)
                .ThenByDescending(f => f.FileSize ?? 0)
                .ToList();

            return new MediaInfo(title, ordered);
        }

        // ===================== Загрузка =====================

        public async Task<DownloadResult> DownloadAsync(DownloadRequest request, IDownloadListener listener, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(listener);

            string tempFolder = _fileService.CreateTempFolder();
            var state = new RunState();

            try
            {
                int exitCode = await RunAsync(
                    BuildDownloadArgs(request, tempFolder),
                    line => HandleLine(line, state, listener),
                    line => HandleLine(line, state, listener),
                    cancellationToken).ConfigureAwait(false);

                if (exitCode == 0)
                    return new DownloadResult(DownloadOutcome.Success, 0, state.ErrorCount, state.LastError);

                var outcome = state.IsPlaylist && state.FilesStarted > 0
                    ? DownloadOutcome.PartialSuccess
                    : DownloadOutcome.Failed;

                return new DownloadResult(outcome, exitCode, state.ErrorCount,
                    state.LastError ?? $"yt-dlp завершился с кодом {exitCode}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new DownloadResult(DownloadOutcome.Canceled, -1, state.ErrorCount, state.LastError);
            }
            catch (Win32Exception ex)
            {
                return new DownloadResult(DownloadOutcome.Failed, -1, 1, "Не удалось запустить yt-dlp: " + ex.Message);
            }
            finally
            {
                // Процесс к этому моменту гарантированно завершён, файлы освобождены
                _fileService.DeleteFolderSafe(tempFolder);
            }
        }

        public Task<int> UpdateAsync(Action<string> onLine, CancellationToken cancellationToken)
        {
            return RunAsync(new[] { "-U" }, onLine, onLine, cancellationToken);
        }

        private List<string> BuildDownloadArgs(DownloadRequest request, string tempFolder)
        {
            var args = new List<string>
            {
                "--newline",
                "--color", "never",
                "--progress-delta", "0.5",           // не чаще 2 обновлений прогресса в секунду
                "--progress-template", ProgressTemplate,
                "--concurrent-fragments", "4",        // ускоряет DASH/HLS (YouTube, Twitch и др.)
                "-P", "home:" + request.DestinationFolder,
                "-P", "temp:" + tempFolder,           // yt-dlp сам перенесёт готовые файлы в home
                "-o", OutputTemplate,
                request.WholePlaylist ? "--yes-playlist" : "--no-playlist",
            };

            if (!string.IsNullOrWhiteSpace(request.PlaylistItems))
            {
                args.Add("--playlist-items");
                args.Add(request.PlaylistItems.Replace(" ", string.Empty));
            }

            if (!string.IsNullOrEmpty(_ffmpegLocation))
            {
                args.Add("--ffmpeg-location");
                args.Add(_ffmpegLocation);
            }

            args.AddRange(request.Quality.Args);

            // "--" защищает от ссылок, начинающихся с "-"
            args.Add("--");
            args.Add(request.Url);
            return args;
        }

        private static void HandleLine(string line, RunState state, IDownloadListener listener)
        {
            if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            {
                if (TryParseProgress(line.Substring(ProgressPrefix.Length), out var progress))
                    listener.OnProgress(progress);
                return;
            }

            if (line.StartsWith("ERROR:", StringComparison.Ordinal))
            {
                string message = line.Substring("ERROR:".Length).Trim();
                lock (state)
                {
                    state.ErrorCount++;
                    state.LastError = message;
                }
                listener.OnError(message);
                listener.OnOutput(line);
                return;
            }

            Match m;
            if ((m = PlaylistStartRx.Match(line)).Success)
            {
                state.IsPlaylist = true;
                listener.OnPlaylistStarted(m.Groups[1].Value.Trim());
            }
            else if ((m = PlaylistItemRx.Match(line)).Success)
            {
                state.IsPlaylist = true;
                listener.OnPlaylistItem(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                                        int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            }
            else if ((m = DestinationRx.Match(line)).Success || (m = AlreadyDownloadedRx.Match(line)).Success)
            {
                Interlocked.Increment(ref state.FilesStarted);
                listener.OnFileStarted(TitleFromPath(m.Groups[1].Value, state.IsPlaylist));
            }
            else if (NoiseRx.IsMatch(line) || line.StartsWith("Deleting original file", StringComparison.Ordinal))
            {
                return;
            }

            listener.OnOutput(line);
        }

        private static bool TryParseProgress(string text, out DownloadProgress progress)
        {
            var parts = text.Split('|');
            if (parts.Length < 5)
            {
                progress = null!;
                return false;
            }

            double? eta = ParseNumber(parts[4]);
            progress = new DownloadProgress(
                ParseNumber(parts[0]),
                ParseNumber(parts[1]) ?? ParseNumber(parts[2]),
                ParseNumber(parts[3]),
                eta.HasValue ? (int)eta.Value : null);
            return true;
        }

        private static double? ParseNumber(string s)
        {
            // yt-dlp пишет "NA", если значение неизвестно
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }

        private static string TitleFromPath(string path, bool isPlaylist)
        {
            string name = Path.GetFileName(path.Trim().Trim('"'));
            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                name = name[..^5];
            name = Path.GetFileNameWithoutExtension(name);
            name = FormatSuffixRx.Replace(name, string.Empty);   // ".f137" — отдельная дорожка до склейки
            name = IdSuffixRx.Replace(name, string.Empty);       // " [id]"
            if (isPlaylist)
                name = IndexPrefixRx.Replace(name, string.Empty); // "3 - "
            return name;
        }

        private sealed class RunState
        {
            public volatile bool IsPlaylist;
            public int FilesStarted;
            public int ErrorCount;
            public string? LastError;
        }

        // ===================== Процессы =====================

        private Process Start(IEnumerable<string> args)
        {
            var startInfo = new ProcessStartInfo(ExePath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            // Без этого yt-dlp пишет в системной кодировке (cp1251) и кириллица превращается в кракозябры
            startInfo.ArgumentList.Add("--encoding");
            startInfo.ArgumentList.Add("utf-8");
            // ArgumentList сам экранирует кавычки и пробелы в ссылках и путях
            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);

            var process = new Process { StartInfo = startInfo };
            try
            {
                process.Start();
            }
            catch
            {
                process.Dispose();
                throw;
            }
            return process;
        }

        private async Task<int> RunAsync(IEnumerable<string> args, Action<string> onStdout, Action<string> onStderr, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var proc = Start(args);
            var stdoutTask = PumpAsync(proc.StandardOutput, onStdout);
            var stderrTask = PumpAsync(proc.StandardError, onStderr);

            // Отмена синхронно убивает дерево процессов (yt-dlp + ffmpeg) прямо в момент Cancel(),
            // даже если приложение в этот момент закрывается.
            using (cancellationToken.Register(() => KillTree(proc)))
            {
                // Ждём и выхода процесса, и конца вывода: после этого файлы точно освобождены
                await proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return proc.ExitCode;
        }

        private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                if (line.Length == 0)
                    continue;

                try
                {
                    onLine(line);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Ошибка обработки вывода yt-dlp: " + ex);
                }
            }
        }

        private static void KillTree(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // процесс уже завершился
            }
        }

        private static async Task WaitForExitQuietlyAsync(Process process)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static string? ExtractError(string? stderr)
        {
            if (string.IsNullOrWhiteSpace(stderr))
                return null;

            var lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var error = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal));
            return error != null ? error.Substring("ERROR:".Length).Trim() : lines.LastOrDefault();
        }

        // ===================== Разбор форматов =====================

        private static List<RawFormat> ParseAllFormats(JsonElement formats)
        {
            var list = new List<RawFormat>();

            foreach (var fmt in formats.EnumerateArray())
            {
                string? formatId = TryGetString(fmt, "format_id");
                if (string.IsNullOrWhiteSpace(formatId))
                    continue;

                list.Add(new RawFormat
                {
                    FormatId = formatId,
                    Extension = TryGetString(fmt, "ext")?.ToLowerInvariant() ?? "unknown",
                    Vcodec = TryGetString(fmt, "vcodec"),
                    Acodec = TryGetString(fmt, "acodec"),
                    Width = TryGetInt(fmt, "width"),
                    Height = TryGetInt(fmt, "height"),
                    VideoBitrate = TryGetDouble(fmt, "vbr"),
                    AudioBitrate = TryGetDouble(fmt, "abr"),
                    TotalBitrate = TryGetDouble(fmt, "tbr"),
                    FileSize = TryGetLong(fmt, "filesize") ?? TryGetLong(fmt, "filesize_approx"),
                    FormatNote = TryGetString(fmt, "format_note") ?? TryGetString(fmt, "format"),
                    Fps = TryGetDouble(fmt, "fps"),
                });
            }

            return list;
        }

        /// <summary>
        /// Создаёт список вариантов для выбора: готовые файлы (видео+аудио) и связки «видео + лучшее аудио».
        /// Видео без звука показываем только если у источника вообще нет аудиодорожек.
        /// </summary>
        private List<FormatInfo> BuildCombinedFormats(List<RawFormat> allFormats, string url)
        {
            var result = new List<FormatInfo>();

            if (_urlClassifier.IsTwitchClip(url))
            {
                // У Twitch-клипов кодеки часто не указаны — показываем всё как есть
                foreach (var fmt in allFormats)
                    result.Add(ToFormatInfo(fmt, fmt.FormatId, _containerRules.GetFinalContainer(fmt.Vcodec, fmt.Acodec) ?? "mp4",
                        fmt.Acodec, fmt.TotalBitrate ?? fmt.VideoBitrate ?? fmt.AudioBitrate, fmt.FileSize));
                return result;
            }

            var videoOnly = allFormats.Where(f => HasCodec(f.Vcodec) && !HasCodec(f.Acodec)).ToList();
            var audioOnly = allFormats.Where(f => HasCodec(f.Acodec) && !HasCodec(f.Vcodec)).ToList();
            var muxed = allFormats.Where(f => HasCodec(f.Vcodec) && HasCodec(f.Acodec)).ToList();

            // 1. Готовые форматы (видео+аудио в одном файле)
            foreach (var f in muxed)
                result.Add(ToFormatInfo(f, f.FormatId, f.Extension is "unknown" or "" ? _containerRules.GetFinalContainer(f.Vcodec, f.Acodec) : f.Extension,
                    f.Acodec, f.TotalBitrate ?? f.VideoBitrate, f.FileSize));

            // 2. Видео без звука — только если звуковых дорожек нет вовсе, иначе это заведомо немой файл
            if (audioOnly.Count == 0)
            {
                foreach (var v in videoOnly)
                    result.Add(ToFormatInfo(v, v.FormatId, _containerRules.GetFinalContainer(v.Vcodec, null),
                        null, v.VideoBitrate, v.FileSize));
            }

            // 3. Видео + лучшее аудио каждого кодека (обычное аудио предпочитаем DRC-варианту)
            var bestAudioByCodec = audioOnly
                .GroupBy(a => NormalizeCodecName(a.Acodec))
                .Select(g => g
                    .OrderBy(a => (a.FormatNote ?? string.Empty).Contains("DRC", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(a => a.AudioBitrate ?? a.TotalBitrate ?? 0)
                    .First())
                .ToList();

            foreach (var v in videoOnly)
            {
                foreach (var a in bestAudioByCodec)
                {
                    // Берём только комбинации, которые родной контейнер поддерживает без переупаковки в MKV.
                    // Иначе список распухает: каждый видеокодек дублировался бы в MP4, WEBM и MKV.
                    string? container = _containerRules.TryGetFinalContainer(v.Vcodec, a.Acodec);
                    if (container == null || container == "mkv")
                        continue;

                    long? size = v.FileSize.HasValue && a.FileSize.HasValue ? v.FileSize + a.FileSize : null;
                    result.Add(ToFormatInfo(v, $"{v.FormatId}+{a.FormatId}", container,
                        a.Acodec, (v.VideoBitrate ?? 0) + (a.AudioBitrate ?? 0), size));
                }
            }

            return result;
        }

        private static FormatInfo ToFormatInfo(RawFormat video, string formatId, string? container, string? acodec, double? bitrate, long? size)
        {
            return new FormatInfo
            {
                FormatId = formatId,
                Extension = video.Extension,
                FinalContainer = container,
                FormatNote = video.FormatNote,
                FileSize = size,
                Width = video.Width,
                Height = video.Height,
                Fps = video.Fps,
                Bitrate = bitrate,
                Vcodec = video.Vcodec,
                Acodec = acodec
            };
        }

        /// <summary>Убирает дубликаты: из одинаковых по контейнеру/высоте/кодекам оставляет лучший.</summary>
        private static List<FormatInfo> DeduplicateFormats(List<FormatInfo> formats)
        {
            return formats
                .GroupBy(f => (
                    Container: f.FinalContainer?.ToLowerInvariant() ?? "unknown",
                    Height: f.Height ?? 0,
                    VideoCodec: NormalizeCodecName(f.Vcodec),
                    AudioCodec: NormalizeCodecName(f.Acodec)))
                .Select(group => group
                    .OrderByDescending(f => f.FileSize.HasValue)   // с известным размером — в приоритете
                    .ThenByDescending(f => f.Bitrate ?? 0)
                    .ThenByDescending(f => f.FileSize ?? 0)
                    .First())
                .ToList();
        }

        private static bool HasCodec(string? codec)
        {
            return !string.IsNullOrWhiteSpace(codec) && !codec.Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeCodecName(string? codec)
        {
            if (!HasCodec(codec))
                return "none";

            string lower = codec!.ToLowerInvariant();

            if (lower.Contains("aac") || lower.Contains("mp4a")) return "aac";
            if (lower.Contains("opus")) return "opus";
            if (lower.Contains("mp3")) return "mp3";
            if (lower.Contains("vorbis")) return "vorbis";

            if (lower.Contains("h264") || lower.Contains("avc")) return "h264";
            if (lower.Contains("h265") || lower.Contains("hevc") || lower.Contains("hev1")) return "h265";
            if (lower.Contains("vp9") || lower.Contains("vp09")) return "vp9";
            if (lower.Contains("av1") || lower.Contains("av01")) return "av1";

            return lower;
        }

        private static string? TryGetString(JsonElement e, string prop)
        {
            if (!e.TryGetProperty(prop, out var v) || v.ValueKind == JsonValueKind.Null)
                return null;
            return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString();
        }

        private static long? TryGetLong(JsonElement e, string prop)
        {
            if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number)
            {
                if (v.TryGetInt64(out var l)) return l;
                if (v.TryGetDouble(out var d)) return (long)d;
            }
            return null;
        }

        private static int? TryGetInt(JsonElement e, string prop)
        {
            var l = TryGetLong(e, prop);
            return l is >= int.MinValue and <= int.MaxValue ? (int)l.Value : null;
        }

        private static double? TryGetDouble(JsonElement e, string prop)
        {
            if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
                return d;
            return null;
        }

        /// <summary>Сырые данные формата из JSON yt-dlp.</summary>
        private sealed class RawFormat
        {
            public string FormatId { get; init; } = string.Empty;
            public string Extension { get; init; } = string.Empty;
            public string? Vcodec { get; init; }
            public string? Acodec { get; init; }
            public int? Width { get; init; }
            public int? Height { get; init; }
            public double? VideoBitrate { get; init; }
            public double? AudioBitrate { get; init; }
            public double? TotalBitrate { get; init; }
            public long? FileSize { get; init; }
            public string? FormatNote { get; init; }
            public double? Fps { get; init; }
        }
    }
}
