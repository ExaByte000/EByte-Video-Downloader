namespace EByteVideoDownloader.Core.Downloading;

/// <summary>Что пользователь заполнил в форме к моменту нажатия «Скачать».</summary>
public sealed record SubmissionInput(
    string UrlText,
    string FolderText,
    string PlaylistItemsText,
    bool WholePlaylist,
    QualityOption Quality,
    string? AudioLanguage,
    string? FormatsUrl);

public enum SubmissionField { None, Links, Folder, PlaylistItems }

/// <param name="Accepted">Ссылки поставлены в очередь (или уже там были), поле ввода можно очистить.</param>
/// <param name="Message">Сводка или причина отказа для пользователя; null — сообщать нечего.</param>
public sealed record SubmissionResult(
    bool Accepted,
    string? Message,
    bool IsWarning,
    SubmissionField Field = SubmissionField.None,
    string? Folder = null,
    QualityOption? Quality = null);

/// <summary>Проверяет ввод и ставит ссылки в очередь.</summary>
public sealed class DownloadSubmitter
{
    private const int MaxUrlTextChars = 1_000_000;

    private readonly DownloadQueue _queue;
    private readonly IUrlClassifier _urls;
    private readonly ILogger _logger;

    public DownloadSubmitter(DownloadQueue queue, IUrlClassifier urls, ILogger logger)
    {
        _queue = queue;
        _urls = urls;
        _logger = logger;
    }

    public SubmissionResult Submit(SubmissionInput input)
    {
        if (input.UrlText.Length > MaxUrlTextChars)
            return Reject(Loc.T("Download_TooMuch"), SubmissionField.Links);

        var urls = UrlInputParser.Parse(input.UrlText, out var invalid);
        if (urls.Count == 0)
            return Reject(Loc.T(invalid.Count > 0 ? "Download_NoValidLinks" : "Download_NoLinks"), SubmissionField.Links);

        if (!DestinationValidator.TryPrepare(input.FolderText, out string folder, out string? folderError, out string? folderWarning))
            return Reject(Loc.F("Download_Folder", folderError), SubmissionField.Folder);

        if (!PlaylistItemsParser.TryNormalize(input.PlaylistItemsText, out string? items, out string? itemsError))
            return Reject(Loc.F("Download_Items", itemsError), SubmissionField.PlaylistItems);

        if (urls.Count > _queue.FreeSlots)
            return Reject(Loc.F("Download_QueueFull", DownloadQueue.MaxItems, _queue.FreeSlots, urls.Count), SubmissionField.Links);

        // Указанные номера важнее галочки: они выбирают конкретные видео из плейлиста
        bool wholePlaylist = input.WholePlaylist || items != null;
        var quality = EffectiveQuality(input, urls, wholePlaylist);

        int added = 0, duplicates = 0;
        foreach (var url in urls)
        {
            // Дорожка относится к видео, для которого получены форматы; остальным — оригинальная
            string? language = url == input.FormatsUrl ? input.AudioLanguage : null;
            var request = new DownloadRequest(url, folder, quality, wholePlaylist, items, language);
            if (_queue.IsDuplicate(request))
            {
                duplicates++;
                continue;
            }
            _queue.Enqueue(request);
            added++;
        }

        foreach (var bad in invalid.Take(20))
            _logger.Warn(Loc.F("Log_Skipped", bad.Length <= 80 ? bad : bad[..80] + "…"));

        var parts = new List<string>();
        if (added > 0)
            parts.Add(added == 1 ? Loc.T("Download_Added") : Loc.F("Download_AddedMany", added));
        if (duplicates > 0)
            parts.Add(Loc.F("Download_Duplicates", duplicates));
        if (invalid.Count > 0)
            parts.Add(Loc.F("Download_Skipped", invalid.Count));
        if (folderWarning != null)
            parts.Add(folderWarning);

        bool warning = invalid.Count > 0 || folderWarning != null || added == 0;
        // Одна добавленная ссылка и так видна в очереди — отдельная карточка не нужна
        string? message = warning || added > 1 ? string.Join(" · ", parts) : null;
        return new SubmissionResult(true, message, warning, Folder: folder, Quality: quality);
    }

    // Конкретный формат относится только к тому видео, для которого он получен
    private QualityOption EffectiveQuality(SubmissionInput input, List<string> urls, bool wholePlaylist)
    {
        if (input.Quality.IsPreset)
            return input.Quality;

        bool playlist = _urls.IsPlaylistPage(urls[0]) || (wholePlaylist && _urls.HasPlaylistParameter(urls[0]));
        return urls.Count > 1 || playlist || input.FormatsUrl != urls[0] ? QualityOption.Default : input.Quality;
    }

    private static SubmissionResult Reject(string message, SubmissionField field) => new(false, message, true, field);
}
