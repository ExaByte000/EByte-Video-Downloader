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
        // Высота кадра в имени («… 1080p.webm»): иначе видео в разном качестве получали одно имя,
        // и yt-dlp считал новое качество «уже скачанным», оставляя старый файл. У аудио высоты нет — без суффикса.
        private const string OutputTemplate =
            "%(playlist_title|.).100B/%(playlist_index&{} - |)s%(title).150B [%(id)s]%(height& {}p|)s.%(ext)s";

        private static readonly Regex PlaylistStartRx = new(@"^\[download\] Downloading playlist: (.+)$", RegexOptions.Compiled);
        private static readonly Regex PlaylistItemRx = new(@"^\[download\] Downloading item (\d+) of (\d+)", RegexOptions.Compiled);
        private static readonly Regex DestinationRx = new(@"^\[download\] Destination: (.+)$", RegexOptions.Compiled);
        private static readonly Regex AlreadyDownloadedRx = new(@"^\[download\] (.+) has already been downloaded", RegexOptions.Compiled);
        // Служебные сетевые шаги экстракторов ("[youtube] abc: Downloading webpage") — в лог не пишем
        private static readonly Regex NoiseRx = new(@"^\[(?!info\]|download\])[^\]]+\] (Extracting URL:|[^:]+: Downloading )", RegexOptions.Compiled);
        private static readonly Regex FormatSuffixRx = new(@"\.f[\w-]+$", RegexOptions.Compiled);
        // « [id]» и необязательная высота « 1080p» в конце имени файла
        private static readonly Regex IdSuffixRx = new(@"\s\[[^\]]+\](\s\d{2,5}p)?$", RegexOptions.Compiled);
        private static readonly Regex IndexPrefixRx = new(@"^\d+ - ", RegexOptions.Compiled);

        // Ограничения на случай неожиданного вывода: одна строка JSON видео обычно 0.1–3 МБ
        private const int MaxJsonChars = 64 * 1024 * 1024;
        private const int MaxLineChars = 16 * 1024;
        private static readonly TimeSpan MediaInfoTimeout = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan UpdateTimeout = TimeSpan.FromMinutes(5);

        private readonly IFileService _fileService;
        private readonly IUrlClassifier _urlClassifier;
        private readonly ContainerRules _containerRules = new();
        private readonly string? _ffmpegLocation;
        private readonly CookieStore? _cookies;
        private readonly string? _denoPath;

        /// <param name="ffmpegLocation">Путь к ffmpeg.exe, если он лежит не в PATH (например, рядом с программой).</param>
        /// <param name="cookies">Вход в YouTube; если сохранён, куки передаются yt-dlp при каждом запуске.</param>
        public YtDlpVideoDownloader(string exePath, string? ffmpegLocation, IFileService fileService, IUrlClassifier urlClassifier,
            CookieStore? cookies = null, string? denoPath = null)
        {
            ExePath = exePath ?? throw new ArgumentNullException(nameof(exePath));
            _ffmpegLocation = ffmpegLocation;
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _urlClassifier = urlClassifier ?? throw new ArgumentNullException(nameof(urlClassifier));
            _cookies = cookies;
            // JS-движок deno. YouTube шифрует ссылки на видео «загадкой», которую yt-dlp решает только с JS-движком.
            // Без него YouTube (особенно при выполненном входе) отдаёт лишь картинки-превью: «Requested format is not available».
            _denoPath = denoPath != null && File.Exists(denoPath) ? denoPath : null;
        }

        public string ExePath { get; }

        public bool IsAvailable => File.Exists(ExePath);

        /// <summary>
        /// Аргументы, которые добавляются к каждому запуску. --ignore-config: личный конфиг yt-dlp
        /// (%APPDATA%\yt-dlp\config) не должен ломать программу — например, своим -o или -f.
        /// --no-plugin-dirs: не подгружать чужие плагины из профиля пользователя.
        /// </summary>
        private static readonly string[] CommonArgs = { "--encoding", "utf-8", "--ignore-config", "--no-plugin-dirs" };

        // ===================== Форматы =====================

        public async Task<MediaInfo> GetMediaInfoAsync(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(url))
                return new MediaInfo(null, Array.Empty<FormatInfo>());

            // --playlist-items 1: даже если ссылка окажется плейлистом, придёт один JSON одной строкой
            var args = new List<string> { "--no-warnings", "--no-playlist", "--playlist-items", "1", "--dump-json", "--", url };

            // Куки нужны и здесь: без них YouTube отвечает «подтвердите, что вы не бот» уже на получении форматов
            using var cookieFolder = _cookies?.IsSignedIn == true ? _fileService.CreateTempFolder() : null;
            AddCookieArgs(args, cookieFolder?.Path, insertAt: 0);

            // Сайт может «зависнуть» — не ждём бесконечно
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(MediaInfoTimeout);

            using var proc = Start(args);
            var stderrTask = ReadLimitedAsync(proc.StandardError, 64 * 1024);
            string? json;
            try
            {
                json = await ReadFirstLineAsync(proc.StandardOutput, MaxJsonChars, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("сайт слишком долго не отвечает");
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
                throw new InvalidOperationException(Explain(ExtractError(stderr)) ?? "yt-dlp не вернул данных о видео");
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException)
            {
                throw new InvalidOperationException("yt-dlp вернул неожиданный ответ");
            }

            using (doc)
            {
                return BuildMediaInfo(doc.RootElement, url);
            }
        }

        private MediaInfo BuildMediaInfo(JsonElement root, string url)
        {
            if (root.ValueKind != JsonValueKind.Object)
                return new MediaInfo(null, Array.Empty<FormatInfo>());

            string? title = TryGetString(root, "title");
            // У каналов и некоторых плейлистов первый элемент приходит с полем playlist — это не одиночное видео
            bool isPlaylist = !string.IsNullOrEmpty(TryGetString(root, "playlist_id"));

            if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array)
                return new MediaInfo(title, Array.Empty<FormatInfo>(), isPlaylist);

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

            return new MediaInfo(title, ordered, isPlaylist, GetAudioTracks(raw));
        }

        // ===================== Загрузка =====================

        public async Task<DownloadResult> DownloadAsync(DownloadRequest request, IDownloadListener listener, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(listener);

            var state = new RunState();

            TempFolder tempFolder;
            try
            {
                tempFolder = _fileService.CreateTempFolder();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new DownloadResult(DownloadOutcome.Failed, -1, 1, "Не удалось создать временную папку: " + ex.Message);
            }

            try
            {
                if (!IsAvailable)
                    return new DownloadResult(DownloadOutcome.Failed, -1, 1, $"Не найден {ExePath}");

                int exitCode = await RunAsync(
                    BuildDownloadArgs(request, tempFolder.Path),
                    line => HandleLine(line, state, listener),
                    line => HandleLine(line, state, listener),
                    cancellationToken).ConfigureAwait(false);

                if (exitCode == 0)
                    return new DownloadResult(DownloadOutcome.Success, 0, state.ErrorCount, state.LastError);

                var outcome = state.IsPlaylist && state.FilesStarted > 0
                    ? DownloadOutcome.PartialSuccess
                    : DownloadOutcome.Failed;

                return new DownloadResult(outcome, exitCode, state.ErrorCount,
                    Explain(state.LastError) ?? $"yt-dlp завершился с кодом {exitCode}");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new DownloadResult(DownloadOutcome.Canceled, -1, state.ErrorCount, state.LastError);
            }
            catch (Win32Exception ex)
            {
                return new DownloadResult(DownloadOutcome.Failed, -1, 1, "Не удалось запустить yt-dlp: " + ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new DownloadResult(DownloadOutcome.Failed, -1, 1, "Ошибка запуска yt-dlp: " + ex.Message);
            }
            finally
            {
                // Процесс к этому моменту гарантированно завершён, файлы освобождены.
                // Удаление идёт в фоне: на медленном диске с большими .part-файлами оно может занять время.
                _ = Task.Run(tempFolder.Dispose);
            }
        }

        public async Task<int> UpdateAsync(Action<string> onLine, CancellationToken cancellationToken)
        {
            if (!IsAvailable)
                throw new FileNotFoundException("Не найден yt-dlp.exe", ExePath);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(UpdateTimeout);
            try
            {
                return await RunAsync(new[] { "-U" }, onLine, onLine, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("обновление не завершилось за 5 минут");
            }
        }

        private List<string> BuildDownloadArgs(DownloadRequest request, string tempFolder)
        {
            // Пути назначения и временной папки — вводятся пользователем. В -P yt-dlp подставляет шаблоны
            // вида %(title)s и в путь, поэтому '%' экранируем как '%%'.
            static string EscapeTemplate(string path) => path.Replace("%", "%%");

            var args = new List<string>
            {
                "--newline",
                "--color", "never",
                "--no-mtime",                         // дата файла = дата скачивания, а не загрузки на сайт
                "--progress-delta", "0.5",           // не чаще 2 обновлений прогресса в секунду
                "--progress-template", ProgressTemplate,
                "--concurrent-fragments", "4",        // ускоряет DASH/HLS (YouTube, Twitch и др.)
                "-P", "home:" + EscapeTemplate(request.DestinationFolder),
                "-P", "temp:" + EscapeTemplate(tempFolder),   // yt-dlp сам перенесёт готовые файлы в home
                "-o", OutputTemplate,
                // Если ровно такой файл уже есть (то же видео в том же качестве) — скачать заново и заменить,
                // а не тихо пропустить: пользователь нажал «Скачать», значит, хочет получить файл
                "--force-overwrites",
                // Название плейлиста становится именем папки. Убираем точки и пробелы по краям:
                // «..» превратилось бы в выход на уровень выше, а «abc.» Windows не позволяет создать.
                "--replace-in-metadata", "playlist_title", @"^[\s.]+|[\s.]+$", "",
                "--replace-in-metadata", "playlist_title", "^$", "_",
                "--windows-filenames",
                request.WholePlaylist ? "--yes-playlist" : "--no-playlist",
            };

            if (!string.IsNullOrWhiteSpace(request.PlaylistItems))
            {
                args.Add("--playlist-items");
                args.Add(request.PlaylistItems);
            }

            if (!string.IsNullOrEmpty(_ffmpegLocation))
            {
                args.Add("--ffmpeg-location");
                args.Add(_ffmpegLocation);
            }

            // Куки кладём во временную папку загрузки: файл удалится вместе с ней
            AddCookieArgs(args, tempFolder, insertAt: args.Count);

            args.AddRange(ApplyAudioLanguage(request.Quality.Args, request.AudioLanguage));

            // "--" защищает от ссылок, начинающихся с "-"
            args.Add("--");
            args.Add(request.Url);
            return args;
        }

        /// <summary>Если выполнен вход в YouTube — передаёт yt-dlp файл с куки.</summary>
        private void AddCookieArgs(List<string> args, string? folder, int insertAt)
        {
            if (_cookies == null || folder == null)
                return;

            try
            {
                string? cookieFile = _cookies.WriteForYtDlp(folder);
                if (cookieFile != null)
                    args.InsertRange(insertAt, new[] { "--cookies", cookieFile });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine("Не удалось подготовить куки: " + ex.Message);
            }
        }

        /// <summary>
        /// Переводит частые ошибки YouTube на понятный язык с подсказкой, что делать.
        /// Исходный текст yt-dlp всё равно остаётся в логе.
        /// </summary>
        public string? Explain(string? error)
        {
            if (string.IsNullOrWhiteSpace(error))
                return error;

            bool signedIn = _cookies?.IsSignedIn == true;

            if (error.Contains("confirm you", StringComparison.OrdinalIgnoreCase) && error.Contains("not a bot", StringComparison.OrdinalIgnoreCase))
            {
                return signedIn
                    ? "YouTube просит подтвердить, что вы не бот, даже с выполненным входом. Попробуйте войти заново (кнопка «Войти в YouTube») или повторите позже."
                    : "YouTube просит подтвердить, что вы не бот. Нажмите «Войти в YouTube» и войдите в аккаунт — после этого загрузка заработает.";
            }

            if (error.Contains("Sign in to confirm your age", StringComparison.OrdinalIgnoreCase)
                || error.Contains("age-restricted", StringComparison.OrdinalIgnoreCase))
            {
                return signedIn
                    ? "Видео с ограничением по возрасту, а в аккаунте, через который выполнен вход, возраст не подтверждён."
                    : "Видео с ограничением по возрасту. Нажмите «Войти в YouTube» и войдите в аккаунт, где подтверждён возраст.";
            }

            if (error.Contains("Private video", StringComparison.OrdinalIgnoreCase))
                return "Это приватное видео. Скачать его можно, только если войти в аккаунт, которому владелец дал доступ.";

            if (error.Contains("members-only", StringComparison.OrdinalIgnoreCase) || error.Contains("Join this channel", StringComparison.OrdinalIgnoreCase))
                return "Видео только для спонсоров канала. Нужен вход в аккаунт с оформленным спонсорством.";

            if (error.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase))
                return "YouTube временно ограничил число запросов (ошибка 429). Подождите немного или войдите в аккаунт.";

            if (error.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase))
            {
                return _denoPath == null
                    ? "YouTube не отдал видео: не найден JS-движок deno (папка «deno» рядом с программой). Скопируйте программу заново вместе с этой папкой."
                    : "Выбранного формата у этого видео нет. Выберите пресет, например «Лучшее качество».";
            }

            return error;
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
                eta is >= 0 and < int.MaxValue ? (int)eta.Value : null);
            return true;
        }

        private static double? ParseNumber(string s)
        {
            // yt-dlp пишет "NA", если значение неизвестно; NaN/бесконечность/отрицательные отбрасываем
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0
                ? v
                : null;
        }

        private static string TitleFromPath(string path, bool isPlaylist)
        {
            string name;
            try
            {
                name = Path.GetFileName(path.Trim().Trim('"'));
            }
            catch (ArgumentException)
            {
                return path;
            }

            if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                name = name[..^5];
            name = Path.GetFileNameWithoutExtension(name);
            name = FormatSuffixRx.Replace(name, string.Empty);   // ".f137" — отдельная дорожка до склейки
            name = IdSuffixRx.Replace(name, string.Empty);       // " [id] 1080p"
            if (isPlaylist)
                name = IndexPrefixRx.Replace(name, string.Empty); // "3 - "
            return name.Length > 0 ? name : path;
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

            // --encoding utf-8: без него yt-dlp пишет в системной кодировке (cp1251) и кириллица ломается
            foreach (var arg in CommonArgs)
                startInfo.ArgumentList.Add(arg);
            // Встроенный JS-движок для расшифровки ссылок YouTube (без него — только превью вместо видео)
            if (_denoPath != null)
            {
                startInfo.ArgumentList.Add("--js-runtimes");
                startInfo.ArgumentList.Add("deno:" + _denoPath);
            }
            // ArgumentList сам экранирует кавычки и пробелы в ссылках и путях
            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);

            // Не даём переменным Python из окружения пользователя влиять на запуск yt-dlp
            startInfo.Environment.Remove("PYTHONPATH");
            startInfo.Environment.Remove("PYTHONHOME");
            startInfo.Environment.Remove("PYTHONSTARTUP");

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

            // Если программа упадёт или её убьют, Windows сама завершит yt-dlp и ffmpeg
            ChildProcessJob.Attach(process);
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

                // Защита лога от гигантских строк (например, ошибка с дампом HTML-страницы)
                if (line.Length > MaxLineChars)
                    line = line[..MaxLineChars] + " …";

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

        /// <summary>Читает первую строку, не накапливая в памяти больше <paramref name="maxChars"/> символов.</summary>
        private static async Task<string?> ReadFirstLineAsync(StreamReader reader, int maxChars, CancellationToken cancellationToken)
        {
            var sb = new StringBuilder();
            var buffer = new char[8192];
            while (true)
            {
                int read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    return sb.Length > 0 ? sb.ToString() : null;

                int newline = Array.IndexOf(buffer, '\n', 0, read);
                if (newline >= 0)
                {
                    sb.Append(buffer, 0, newline);
                    return sb.ToString().TrimEnd('\r');
                }

                sb.Append(buffer, 0, read);
                if (sb.Length > maxChars)
                    throw new InvalidOperationException("слишком большой ответ yt-dlp");
            }
        }

        private static async Task<string> ReadLimitedAsync(StreamReader reader, int maxChars)
        {
            var sb = new StringBuilder();
            var buffer = new char[4096];
            int read;
            try
            {
                while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
                {
                    // Хвост важнее начала: ошибка обычно в конце
                    sb.Append(buffer, 0, read);
                    if (sb.Length > maxChars)
                        sb.Remove(0, sb.Length - maxChars);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }
            return sb.ToString();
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
                    Language = TryGetString(fmt, "language"),
                    LanguagePreference = TryGetInt(fmt, "language_preference"),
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

            // 3. Видео + лучшее аудио каждого кодека.
            // Сначала — оригинальная дорожка (у видео с автодубляжом их несколько, и самой «жирной» по битрейту
            // часто оказывается перевод), потом обычная вместо DRC, потом битрейт.
            var bestAudioByCodec = audioOnly
                .GroupBy(a => NormalizeCodecName(a.Acodec))
                .Select(g => g
                    .OrderByDescending(a => IsOriginalTrack(a))
                    .ThenBy(a => (a.FormatNote ?? string.Empty).Contains("DRC", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(a => a.AudioBitrate ?? a.TotalBitrate ?? 0)
                    .First())
                .ToList();

            // Если у видео несколько языков, в ID формата пишем не конкретную дорожку, а «лучшее аудио этого кодека»:
            // тогда язык подставится тот, что выбран в списке «Аудио» (или оригинальный по умолчанию).
            bool multiLanguage = GetAudioTracks(allFormats).Count > 1;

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
                    string audioSelector = multiLanguage && CodecFilter(a.Acodec) is string codec
                        ? $"ba[acodec^={codec}]"
                        : a.FormatId;
                    result.Add(ToFormatInfo(v, $"{v.FormatId}+{audioSelector}", container,
                        a.Acodec, (v.VideoBitrate ?? 0) + (a.AudioBitrate ?? 0), size));
                }
            }

            return result;
        }

        /// <summary>Оригинальная дорожка: YouTube помечает её повышенным language_preference и словом «original».</summary>
        private static bool IsOriginalTrack(RawFormat a)
        {
            return a.LanguagePreference is > 0
                   || (a.FormatNote ?? string.Empty).Contains("original", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Начало названия кодека для фильтра yt-dlp: «mp4a.40.2» → «mp4a», «opus» → «opus».</summary>
        private static string? CodecFilter(string? acodec)
        {
            if (string.IsNullOrWhiteSpace(acodec))
                return null;
            string prefix = acodec.Split('.')[0].ToLowerInvariant();
            return Regex.IsMatch(prefix, "^[a-z0-9]{2,10}$") ? prefix : null;
        }

        /// <summary>
        /// Список аудиодорожек по языкам. Первая — «Оригинальная» (без фильтра), дальше остальные языки.
        /// Пустой список, если язык у видео один — тогда и выбирать нечего.
        /// </summary>
        private static List<AudioTrack> GetAudioTracks(List<RawFormat> allFormats)
        {
            var byLanguage = allFormats
                .Where(f => HasCodec(f.Acodec) && !HasCodec(f.Vcodec) && AudioTrack.IsSafeLanguage(f.Language))
                .GroupBy(f => f.Language!, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Language: g.Key, IsOriginal: g.Any(IsOriginalTrack)))
                .ToList();

            if (byLanguage.Count < 2)
                return new List<AudioTrack>();

            string? original = byLanguage.FirstOrDefault(l => l.IsOriginal).Language;
            var tracks = new List<AudioTrack> { AudioTrack.Original(original) };
            tracks.AddRange(byLanguage
                .Where(l => !l.IsOriginal)
                .Select(l => new AudioTrack(l.Language, AudioTrack.LanguageName(l.Language), false))
                .OrderBy(t => t.Title, StringComparer.CurrentCulture));
            return tracks;
        }

        /// <summary>
        /// Подставляет язык дорожки в выбор формата: «bv+ba/b» → «bv+ba[language=en-US]/b/bv+ba/b».
        /// В конце остаётся исходный выбор — если дорожки на этом языке нет, загрузка не сломается.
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
            public string? Language { get; init; }
            public int? LanguagePreference { get; init; }
        }
    }
}
