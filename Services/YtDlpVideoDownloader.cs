using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VideoDownlader.Services
{
    public sealed class YtDlpVideoDownloader : IVideoDownloader
    {
        public event EventHandler<string>? OutputReceived;
        public event EventHandler<string>? ErrorReceived;

        private readonly string _exePath;
        private readonly IFileService _fileService;
        private readonly IUrlClassifier _urlClassifier;
        private readonly ContainerRules _containerRules;
        private Process? _currentProcess;
        private readonly object _processLock = new();

        // Backwards-compatible ctor
        public YtDlpVideoDownloader(string exePath, IFileService fileService)
            : this(exePath, fileService, new UrlClassifier())
        {
        }

        // Preferred ctor for dependency-injection / testing
        public YtDlpVideoDownloader(string exePath, IFileService fileService, IUrlClassifier urlClassifier)
        {
            _exePath = exePath ?? throw new ArgumentNullException(nameof(exePath));
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _urlClassifier = urlClassifier ?? throw new ArgumentNullException(nameof(urlClassifier));
            _containerRules = new ContainerRules();
        }

        public async Task<DownloadResult> DownloadAsync(string url, string destinationFolder, DownloadOptions options, CancellationToken cancellationToken)
        {
            var swTotal = Stopwatch.StartNew();
            Debug.WriteLine($"[DBG] DownloadAsync start: url='{Shorten(url)}'");

            if (string.IsNullOrWhiteSpace(url))
                return new DownloadResult { Success = false, ErrorMessage = "Empty URL" };

            if (string.IsNullOrWhiteSpace(destinationFolder))
                return new DownloadResult { Success = false, ErrorMessage = "Empty destination folder" };

            bool isYouTube = _urlClassifier.IsYouTubeUrl(url);
            bool isPlaylist = false;
            string playlistArg = string.Empty;

            // Проверку плейлиста и флаг --no-playlist применяем ТОЛЬКО для YouTube
            if (isYouTube)
            {
                isPlaylist = _urlClassifier.IsYouTubePlaylist(url);
                // Если это одиночное видео YouTube, добавляем --no-playlist
                if (!isPlaylist)
                {
                    playlistArg = "--no-playlist ";
                }
            }

            string tempFolder = _fileService.CreateTempFolder();
            bool useExecForPlaylist = options?.MoveFilesPerItemForPlaylists == true && isPlaylist;

            string outputTemplate = Path.Combine(tempFolder, "%(title)s.%(ext)s");

            string formatArg = string.IsNullOrWhiteSpace(options?.SelectedFormatId)
                ? string.Empty
                : $"-f \"{options.SelectedFormatId}\" ";

            string execArg = string.Empty;
            if (useExecForPlaylist)
            {
                string escapedDest = destinationFolder.Replace("\"", "\\\"");
                string execCmd = $"after_move:cmd /c move /Y \\\"%(filepath)s\\\" \\\"{escapedDest}\\\"";
                execArg = $"--exec \"{execCmd}\" ";
            }

            string mergeArg = string.Empty;
            if (!string.IsNullOrWhiteSpace(options?.MergeOutputFormat))
            {
                mergeArg = $"--merge-output-format {options.MergeOutputFormat} ";
                if (options.RecodeVideo)
                    mergeArg += $"--recode-video {options.MergeOutputFormat} ";
            }

            string userAgentArg = "--user-agent \"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36\" ";

            string urlArg = $"\"{url}\"";

            string args = $"{userAgentArg}{execArg}{formatArg}{playlistArg}{mergeArg}-o \"{outputTemplate}\" {urlArg}";
            Debug.WriteLine($"[DBG] DownloadAsync: cmd='{_exePath} {Shorten(args, 200)}'");

            var startInfo = new ProcessStartInfo
            {
                FileName = _exePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            lock (_processLock)
            {
                _currentProcess = new Process
                {
                    StartInfo = startInfo,
                    EnableRaisingEvents = true
                };

                _currentProcess.OutputDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrEmpty(e?.Data))
                        OutputReceived?.Invoke(this, e.Data);
                };

                _currentProcess.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrEmpty(e?.Data))
                        ErrorReceived?.Invoke(this, e.Data);
                };
            }

            try
            {
                var swStart = Stopwatch.StartNew();
                _currentProcess.Start();
                swStart.Stop();
                Debug.WriteLine($"[DBG] Process.Start took {swStart.ElapsedMilliseconds} ms");
            }
            catch (Exception ex)
            {
                _fileService.DeleteFolderSafe(tempFolder);
                ErrorReceived?.Invoke(this, "[DBG] Ошибка запуска: " + ex.Message);
                return new DownloadResult { Success = false, ErrorMessage = "Ошибка запуска: " + ex.Message };
            }

            _currentProcess.BeginOutputReadLine();
            _currentProcess.BeginErrorReadLine();

            try
            {
                var swWait = Stopwatch.StartNew();
                using (cancellationToken.Register(() => Cancel()))
                {
                    await _currentProcess.WaitForExitAsync(cancellationToken);
                }
                swWait.Stop();
                Debug.WriteLine($"[DBG] WaitForExitAsync took {swWait.ElapsedMilliseconds} ms");
            }
            catch (OperationCanceledException)
            {
                _fileService.DeleteFolderSafe(tempFolder);
                // отмена — не шлём DBG в UI
                return new DownloadResult { Success = false, ErrorMessage = "Отменено" };
            }
            catch (Exception ex)
            {
                _fileService.DeleteFolderSafe(tempFolder);
                ErrorReceived?.Invoke(this, "Ошибка процесса: " + ex.Message);
                return new DownloadResult { Success = false, ErrorMessage = "Ошибка процесса: " + ex.Message };
            }

            int exitCode = _currentProcess.ExitCode;
            Debug.WriteLine($"[DBG] Process exit code: {exitCode}; total elapsed {swTotal.ElapsedMilliseconds} ms");

            if (exitCode == 0)
            {
                try
                {
                    if (!useExecForPlaylist)
                        _fileService.MoveFilesToFolder(tempFolder, destinationFolder);

                    _fileService.DeleteFolderSafe(tempFolder);
                    return new DownloadResult { Success = true, ExitCode = exitCode };
                }
                catch (Exception ex)
                {
                    ErrorReceived?.Invoke(this, "Ошибка перемещения файлов: " + ex.Message);
                    return new DownloadResult { Success = false, ExitCode = exitCode, ErrorMessage = "Ошибка перемещения файлов: " + ex.Message };
                }
            }
            else
            {
                _fileService.DeleteFolderSafe(tempFolder);
                return new DownloadResult { Success = false, ExitCode = exitCode, ErrorMessage = "Процесс завершился с кодом " + exitCode };
            }
        }

        public async Task<IEnumerable<FormatInfo>> GetAvailableFormatsAsync(string url, CancellationToken cancellationToken, DownloadOptions? options = null)
        {
            var swTotal = Stopwatch.StartNew();
            Debug.WriteLine($"[DBG] GetAvailableFormatsAsync start: url='{Shorten(url)}'");

            if (string.IsNullOrWhiteSpace(url))
                return Array.Empty<FormatInfo>();


            bool isYouTube = _urlClassifier.IsYouTubeUrl(url);
            bool isPlaylist = false;
            string playlistArg = string.Empty;

            // Проверку плейлиста и флаг --no-playlist применяем ТОЛЬКО для YouTube
            if (isYouTube)
            {
                isPlaylist = _urlClassifier.IsYouTubePlaylist(url);
                // Если это одиночное видео YouTube, добавляем --no-playlist
                if (!isPlaylist)
                {
                    playlistArg = "--no-playlist ";
                }
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = _exePath,
                Arguments = $"{playlistArg}--dump-json --no-warnings \"{url}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var proc = new Process { StartInfo = startInfo };

            try
            {
                Debug.WriteLine($"[DBG] Starting process: {_exePath} {startInfo.Arguments}");

                var swStart = Stopwatch.StartNew();
                proc.Start();
                swStart.Stop();
                Debug.WriteLine($"[DBG] Process.Start took {swStart.ElapsedMilliseconds} ms");

                var stderrTask = proc.StandardError.ReadToEndAsync();

                var swParse = Stopwatch.StartNew();
                var doc = await JsonDocument.ParseAsync(proc.StandardOutput.BaseStream, cancellationToken: cancellationToken);
                swParse.Stop();
                Debug.WriteLine($"[DBG] JSON parse took {swParse.ElapsedMilliseconds} ms");

                var swWait = Stopwatch.StartNew();
                await proc.WaitForExitAsync(cancellationToken);
                swWait.Stop();
                Debug.WriteLine($"[DBG] WaitForExitAsync took {swWait.ElapsedMilliseconds} ms (after parse)");

                string stderr = await stderrTask;
                if (proc.ExitCode != 0)
                {
                    ErrorReceived?.Invoke(this, stderr ?? $"yt-dlp exited with code {proc.ExitCode}");
                    return Array.Empty<FormatInfo>();
                }

                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array && entries.GetArrayLength() > 0)
                    root = entries[0];

                if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
                    return Array.Empty<FormatInfo>();

                // Получаем все форматы без фильтрации
                var allFormats = ParseAllFormats(formats);

                Debug.WriteLine($"[DBG] Parsed {allFormats.Count} raw formats from JSON");

                // Создаем комбинированные форматы
                var combinedFormats = BuildCombinedFormats(allFormats, url);

                Debug.WriteLine($"[DBG] Built {combinedFormats.Count} combined formats (before dedup)");

                // Удаляем дубликаты и форматы без размера
                var deduplicated = DeduplicateFormats(combinedFormats);

                Debug.WriteLine($"[DBG] After deduplication: {deduplicated.Count} formats");

                // Сортируем: сначала по контейнеру (mp4, webm, mkv), затем по качеству
                var supportedContainers = new[] { "mp4", "webm", "mkv" };
                var ordered = deduplicated
                    .OrderBy(f =>
                    {
                        var idx = Array.IndexOf(supportedContainers, f.FinalContainer?.ToLowerInvariant());
                        return idx >= 0 ? idx : int.MaxValue;
                    })
                    .ThenByDescending(f => f.Height ?? 0)
                    .ThenByDescending(f => f.Bitrate ?? 0)
                    .ThenByDescending(f => f.FileSize ?? 0)
                    .ToList();

                swTotal.Stop();
                Debug.WriteLine($"[DBG] GetAvailableFormatsAsync total {swTotal.ElapsedMilliseconds} ms; returned {ordered.Count} items");
                return ordered;
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
                throw;
            }
            catch (JsonException je)
            {
                ErrorReceived?.Invoke(this, "Ошибка парсинга JSON от yt-dlp: " + je.Message);
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
                return Array.Empty<FormatInfo>();
            }
            catch (Exception ex)
            {
                ErrorReceived?.Invoke(this, "Unexpected error in GetAvailableFormatsAsync: " + ex.Message);
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
                return Array.Empty<FormatInfo>();
            }
            finally
            {
                try { if (!proc.HasExited) proc.Kill(true); } catch { }
            }
        }

        /// <summary>
        /// Парсит все форматы из JSON без фильтрации
        /// </summary>
        private List<RawFormat> ParseAllFormats(JsonElement formats)
        {
            var list = new List<RawFormat>();

            foreach (var fmt in formats.EnumerateArray())
            {
                string? formatId = TryGetString(fmt, "format_id");
                string? ext = TryGetString(fmt, "ext")?.ToLowerInvariant();
                string? vcodec = TryGetString(fmt, "vcodec");
                string? acodec = TryGetString(fmt, "acodec");
                int? width = TryGetInt(fmt, "width");
                int? height = TryGetInt(fmt, "height");
                double? vbr = TryGetDouble(fmt, "vbr");
                double? abr = TryGetDouble(fmt, "abr");
                double? tbr = TryGetDouble(fmt, "tbr");
                long? filesize = TryGetLong(fmt, "filesize");
                long? filesizeApprox = TryGetLong(fmt, "filesize_approx");
                string? formatNote = TryGetString(fmt, "format_note") ?? TryGetString(fmt, "format");
                string? quality = TryGetString(fmt, "quality");
                string? protocol = TryGetString(fmt, "protocol");


                if (string.IsNullOrWhiteSpace(formatId))
                    continue;

                // Используем filesize или filesize_approx
                long? finalSize = filesize ?? filesizeApprox;

                list.Add(new RawFormat
                {
                    FormatId = formatId,
                    Extension = ext ?? "unknown",
                    Vcodec = vcodec,
                    Acodec = acodec,
                    Width = width,
                    Height = height,
                    VideoBitrate = vbr,
                    AudioBitrate = abr,
                    TotalBitrate = tbr,
                    FileSize = finalSize,
                    FormatNote = formatNote,
                    Quality = quality,
                    Protocol = protocol,
                    AspectRatio = TryGetDouble(fmt, "aspect_ratio"),
                    Resolution = TryGetString(fmt, "resolution"),
                    Fps = TryGetDouble(fmt, "fps"),
                });

                Debug.WriteLine($"[DBG] RawFormat: ID={formatId}, Ext={ext}, V={vcodec}, A={acodec}, W={width}, H={height}, Size={finalSize}, Note={formatNote}");
            
            }

            return list;
        }

        /// <summary>
        /// Создает комбинированные форматы из видео и аудио потоков
        /// </summary>
        private List<FormatInfo> BuildCombinedFormats(List<RawFormat> allFormats, string url)
        {
            var result = new List<FormatInfo>();

            bool isTwitchClip = _urlClassifier.IsTwitchClip(url);
            if (isTwitchClip)
            {
                // NEW: для Twitch-клипов не фильтруем форматы
                foreach (var fmt in allFormats)
                {
                    string finalContainer = _containerRules.GetFinalContainer(fmt.Vcodec, fmt.Acodec) ?? "mp4";

                    result.Add(new FormatInfo
                    {
                        FormatId = fmt.FormatId,
                        Extension = fmt.Extension,
                        FinalContainer = finalContainer,
                        FormatNote = fmt.FormatNote,
                        FileSize = fmt.FileSize,
                        Width = fmt.Width,
                        Height = fmt.Height,
                        Bitrate = fmt.TotalBitrate ?? fmt.VideoBitrate ?? fmt.AudioBitrate,
                        Vcodec = fmt.Vcodec,
                        Acodec = fmt.Acodec
                    });

                    Debug.WriteLine($"[DBG][TwitchClip] ID={fmt.FormatId}, V={fmt.Vcodec ?? "не найдено"}, A={fmt.Acodec ?? "не найдено"}, Ext={finalContainer}");
                }

                return result;
            }

            // Разделяем форматы на категории
            var videoFormats = allFormats.Where(f => HasVideo(f.Vcodec)).ToList();
            var audioFormats = allFormats.Where(f => HasAudio(f.Acodec) && !HasVideo(f.Vcodec)).ToList();
            var combinedFormats = allFormats.Where(f => HasVideo(f.Vcodec) && HasAudio(f.Acodec)).ToList();

            Debug.WriteLine($"[DBG] Video-only: {videoFormats.Count}, Audio-only: {audioFormats.Count}, Combined: {combinedFormats.Count}");

            // 1. Добавляем уже комбинированные форматы (видео+аудио в одном потоке)
            foreach (var format in combinedFormats)
            {
                string? finalContainer = _containerRules.GetFinalContainer(format.Vcodec, format.Acodec);

                result.Add(new FormatInfo
                {
                    FormatId = format.FormatId,
                    Extension = format.Extension,
                    FinalContainer = finalContainer,
                    FormatNote = format.FormatNote,
                    FileSize = format.FileSize,
                    Width = format.Width,
                    Height = format.Height,
                    Bitrate = format.TotalBitrate ?? format.VideoBitrate,
                    Vcodec = format.Vcodec,
                    Acodec = format.Acodec
                });
            }

            // 2. Видео-only форматы — добавляем отдельно
            foreach (var video in videoFormats)
            {
                // Пропускаем видео, которое уже есть как комбинированное
                if (combinedFormats.Any(f => f.FormatId == video.FormatId))
                    continue;

                string? finalContainer = _containerRules.GetFinalContainer(video.Vcodec, null);

                result.Add(new FormatInfo
                {
                    FormatId = video.FormatId,
                    Extension = video.Extension,
                    FinalContainer = finalContainer,
                    FormatNote = video.FormatNote,
                    FileSize = video.FileSize,
                    Width = video.Width,
                    Height = video.Height,
                    Bitrate = video.VideoBitrate,
                    Vcodec = video.Vcodec,
                    Acodec = null
                });
            }

            // 3. Комбинации видео + лучшее подходящее аудио
            var audioBestByCodec = audioFormats
                .GroupBy(a => NormalizeCodecName(a.Acodec))
                .Select(g => g.OrderByDescending(a => a.AudioBitrate ?? a.TotalBitrate ?? 0).First())
                .ToList();

            foreach (var video in videoFormats)
            {
                foreach (var audio in audioBestByCodec)
                {
                    if (!IsCompatibleCombination(video.Vcodec, audio.Acodec))
                        continue;

                    string? finalContainer = _containerRules.GetFinalContainer(video.Vcodec, audio.Acodec);
                    string combinedFormatId = $"{video.FormatId}+{audio.FormatId}";

                    long? estimatedSize = null;
                    if (video.FileSize.HasValue && audio.FileSize.HasValue)
                        estimatedSize = video.FileSize.Value + audio.FileSize.Value;

                    double? combinedBitrate = (video.VideoBitrate ?? 0) + (audio.AudioBitrate ?? 0);

                    result.Add(new FormatInfo
                    {
                        FormatId = combinedFormatId,
                        Extension = video.Extension,
                        FinalContainer = finalContainer,
                        FormatNote = video.FormatNote,
                        FileSize = estimatedSize,
                        Width = video.Width,
                        Height = video.Height,
                        Bitrate = combinedBitrate,
                        Vcodec = video.Vcodec,
                        Acodec = audio.Acodec
                    });
                }
            }

            Debug.WriteLine($"[DBG] Total formats before deduplication: {result.Count}");
            foreach (var f in result)
                Debug.WriteLine($"[DBG] Format before dedup: {f}");

            return result;
        }


        /// <summary>
        /// Удаляет дубликаты, но теперь сохраняет видео без FileSize и редкие форматы
        /// </summary>
        private List<FormatInfo> DeduplicateFormats(List<FormatInfo> formats)
        {
            Debug.WriteLine($"[DBG] DeduplicateFormats start, count={formats.Count}");


            // Группируем по ключевым характеристикам
            var grouped = formats
                .GroupBy(f => new
                {
                    Container = f.FinalContainer?.ToLowerInvariant() ?? "unknown",
                    Height = f.Height ?? 0,
                    VideoCodec = NormalizeCodecName(f.Vcodec),
                    AudioCodec = NormalizeCodecName(f.Acodec)
                })
                .Select(group =>
                {
                    // В каждой группе выбираем лучший формат
                    var withSize = group.Where(f => f.FileSize.HasValue).ToList();
                    if (withSize.Any())
                    {
                        return withSize
                            .OrderByDescending(f => f.Bitrate ?? 0)
                            .ThenByDescending(f => f.FileSize ?? 0)
                            .First();
                    }

                    return group
                        .OrderByDescending(f => f.Bitrate ?? 0)
                        .First();
                })
                .ToList();
            Debug.WriteLine($"[DBG] Selected in group: {grouped}");
            return grouped;
        }

        /// <summary>
        /// Проверяет, совместимы ли видео и аудио кодеки для объединения
        /// </summary>
        private bool IsCompatibleCombination(string? vcodec, string? acodec)
        {
            return _containerRules.GetFinalContainer(vcodec, acodec) != null;
        }

        private static bool HasVideo(string? codec)
        {
            return !string.IsNullOrWhiteSpace(codec) &&
                   !codec.Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasAudio(string? codec)
        {
            return !string.IsNullOrWhiteSpace(codec) &&
                   !codec.Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeCodecName(string? codec)
        {
            if (string.IsNullOrWhiteSpace(codec))
                return "unknown";

            string lower = codec.ToLowerInvariant();

            if (lower.Contains("aac") || lower.Contains("mp4a")) return "aac";
            if (lower.Contains("opus")) return "opus";
            if (lower.Contains("mp3")) return "mp3";
            if (lower.Contains("vorbis")) return "vorbis";

            if (lower.Contains("h264") || lower.Contains("avc")) return "h264";
            if (lower.Contains("h265") || lower.Contains("hevc")) return "h265";
            if (lower.Contains("vp9")) return "vp9";
            if (lower.Contains("av1") || lower.Contains("av01")) return "av1";

            return codec.ToLowerInvariant();
        }

        public void Cancel()
        {
            try
            {
                lock (_processLock)
                {
                    if (_currentProcess != null && !_currentProcess.HasExited)
                        _currentProcess.Kill(true);
                }
            }
            catch
            {
                // намеренно игнорируем ошибки при попытке убить процесс
            }
        }

        private static string? TryGetString(JsonElement e, string prop)
        {
            if (e.TryGetProperty(prop, out var v))
            {
                if (v.ValueKind == JsonValueKind.String) return v.GetString();
                return v.ToString();
            }
            return null;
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
            if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number)
            {
                if (v.TryGetInt32(out var i)) return i;
                if (v.TryGetDouble(out var d)) return (int)d;
            }
            return null;
        }

        private static double? TryGetDouble(JsonElement e, string prop)
        {
            if (e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number)
            {
                if (v.TryGetDouble(out var d)) return d;
            }
            return null;
        }

        private static string Shorten(string? s, int max = 80)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }

        /// <summary>
        /// Внутренняя структура для хранения сырых данных формата из JSON
        /// </summary>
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
            public string? Quality { get; init; }
            public string? Protocol { get; init; }
            public double? AspectRatio { get; init; }
            public string? Resolution { get; init; }
            public double? Fps { get; init; }
        }
    }
}