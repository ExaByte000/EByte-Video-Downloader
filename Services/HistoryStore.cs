using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using VideoDownlader.Models;

namespace VideoDownlader.Services
{
    /// <summary>
    /// История загрузок и лог между запусками. Файлы лежат рядом с настройками:
    /// %LOCALAPPDATA%\VideoDownlader\history.json и log.txt.
    /// Любая ошибка чтения/записи не мешает работе программы — в худшем случае история начнётся заново.
    /// </summary>
    public sealed class HistoryStore
    {
        /// <summary>Сколько последних записей истории хранить.</summary>
        public const int MaxHistoryItems = 300;

        /// <summary>Сколько последних символов лога хранить (≈ несколько тысяч строк).</summary>
        public const int MaxLogChars = 200_000;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        };

        private readonly string _folder;
        private readonly string _historyFile;
        private readonly string _logFile;
        private readonly object _logSync = new();

        public HistoryStore()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoDownlader"))
        {
        }

        public HistoryStore(string folder)
        {
            _folder = folder;
            _historyFile = Path.Combine(folder, "history.json");
            _logFile = Path.Combine(folder, "log.txt");
        }

        // ===================== История =====================

        public List<DownloadItem> LoadHistory()
        {
            var result = new List<DownloadItem>();
            try
            {
                if (!File.Exists(_historyFile))
                    return result;

                var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_historyFile, Encoding.UTF8));
                if (entries == null)
                    return result;

                foreach (var e in entries.Where(e => !string.IsNullOrWhiteSpace(e.Url)).TakeLast(MaxHistoryItems))
                {
                    var quality = QualityOption.FindPreset(e.QualityKey) ?? QualityOption.Default;
                    var request = new DownloadRequest(e.Url!, e.DestinationFolder ?? string.Empty, quality, e.WholePlaylist, e.PlaylistItems);
                    var status = Enum.IsDefined(e.Status) ? e.Status : DownloadStatus.Canceled;
                    result.Add(DownloadItem.Restore(e.Number, request, status, e.PlaylistTitle, e.CurrentTitle,
                        e.PlaylistCount, e.ErrorCount, e.LastError, e.FinishedAt));
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // Повреждённый файл откладываем в сторону, чтобы не потерять окончательно
                TryMove(_historyFile, _historyFile + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine("Не удалось прочитать историю: " + ex.Message);
            }
            return result;
        }

        public void SaveHistory(IEnumerable<DownloadItem> items)
        {
            var entries = items
                .TakeLast(MaxHistoryItems)
                .Select(i => new Entry
                {
                    Number = i.Number,
                    Url = i.Request.Url,
                    DestinationFolder = i.Request.DestinationFolder,
                    QualityKey = i.Request.Quality.Key,
                    WholePlaylist = i.Request.WholePlaylist,
                    PlaylistItems = i.Request.PlaylistItems,
                    Status = i.Status,
                    PlaylistTitle = i.PlaylistTitle,
                    CurrentTitle = i.CurrentTitle,
                    PlaylistCount = i.PlaylistCount,
                    ErrorCount = i.ErrorCount,
                    LastError = i.LastError,
                    FinishedAt = i.FinishedAt ?? (i.IsActive ? DateTime.Now : null)
                })
                .ToList();

            WriteAtomic(_historyFile, JsonSerializer.Serialize(entries, JsonOptions));
        }

        // ===================== Лог =====================

        /// <summary>Читает сохранённый лог (только хвост, если файл разросся).</summary>
        public string LoadLog()
        {
            try
            {
                if (!File.Exists(_logFile))
                    return string.Empty;

                string text = File.ReadAllText(_logFile, Encoding.UTF8);
                if (text.Length > MaxLogChars)
                {
                    text = TrimToTail(text, MaxLogChars);
                    WriteAtomic(_logFile, text);   // заодно ужимаем сам файл
                }
                return text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine("Не удалось прочитать лог: " + ex.Message);
                return string.Empty;
            }
        }

        /// <summary>Дописывает строки лога в файл сразу — так лог не теряется даже при аварийном закрытии.</summary>
        public void AppendLog(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            lock (_logSync)
            {
                try
                {
                    Directory.CreateDirectory(_folder);
                    File.AppendAllText(_logFile, text, Encoding.UTF8);

                    // Не даём файлу расти бесконечно: при двойном превышении оставляем последнюю половину лимита
                    var info = new FileInfo(_logFile);
                    if (info.Length > MaxLogChars * 4L)
                        WriteAtomic(_logFile, TrimToTail(File.ReadAllText(_logFile, Encoding.UTF8), MaxLogChars));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine("Не удалось записать лог: " + ex.Message);
                }
            }
        }

        public void ClearLog()
        {
            lock (_logSync)
            {
                try
                {
                    if (File.Exists(_logFile))
                        File.Delete(_logFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine("Не удалось очистить лог: " + ex.Message);
                }
            }
        }

        // ===================== Служебное =====================

        /// <summary>Оставляет последние maxChars символов, начиная с целой строки.</summary>
        public static string TrimToTail(string text, int maxChars)
        {
            if (text.Length <= maxChars)
                return text;
            int start = text.Length - maxChars;
            int newline = text.IndexOf('\n', start);
            return newline >= 0 ? text[(newline + 1)..] : text[start..];
        }

        private void WriteAtomic(string file, string content)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                File.Move(tmp, file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Debug.WriteLine($"Не удалось сохранить {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        private static void TryMove(string from, string to)
        {
            try
            {
                File.Move(from, to, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private sealed class Entry
        {
            public int Number { get; set; }
            public string? Url { get; set; }
            public string? DestinationFolder { get; set; }
            public string? QualityKey { get; set; }
            public bool WholePlaylist { get; set; }
            public string? PlaylistItems { get; set; }
            public DownloadStatus Status { get; set; }
            public string? PlaylistTitle { get; set; }
            public string? CurrentTitle { get; set; }
            public int? PlaylistCount { get; set; }
            public int ErrorCount { get; set; }
            public string? LastError { get; set; }
            public DateTime? FinishedAt { get; set; }
        }
    }
}
