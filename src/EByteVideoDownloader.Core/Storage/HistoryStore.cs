using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace EByteVideoDownloader.Core.Storage;

public interface IHistoryStore
{
    List<DownloadItem> Load();
    void Save(IEnumerable<DownloadItem> items);
}

/// <summary>История загрузок в history.json. Ошибка чтения или записи не мешает работе программы.</summary>
public sealed class HistoryStore : IHistoryStore
{
    public const int MaxItems = 300;

    private readonly string _file;

    public HistoryStore(string folder) => _file = Path.Combine(folder, "history.json");

    public List<DownloadItem> Load()
    {
        var result = new List<DownloadItem>();
        try
        {
            if (!File.Exists(_file))
                return result;

            var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_file, Encoding.UTF8)) ?? new();
            foreach (var e in entries.Where(e => !string.IsNullOrWhiteSpace(e.Url)).TakeLast(MaxItems))
                result.Add(e.ToItem());
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AtomicFile.SetAside(_file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("Не удалось прочитать историю: " + ex.Message);
        }
        return result;
    }

    public void Save(IEnumerable<DownloadItem> items)
    {
        var entries = items.TakeLast(MaxItems).Select(Entry.From).ToList();
        try
        {
            AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(entries, JsonFormat.Readable));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Debug.WriteLine("Не удалось сохранить историю: " + ex.Message);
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

        public static Entry From(DownloadItem i) => new()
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
        };

        public DownloadItem ToItem()
        {
            var quality = QualityOption.FindPreset(QualityKey) ?? QualityOption.Default;
            var request = new DownloadRequest(Url!, DestinationFolder ?? string.Empty, quality, WholePlaylist, PlaylistItems);
            var status = Enum.IsDefined(Status) ? Status : DownloadStatus.Canceled;
            return DownloadItem.Restore(Number, request, status, PlaylistTitle, CurrentTitle, PlaylistCount,
                ErrorCount, LastError, FinishedAt);
        }
    }
}
