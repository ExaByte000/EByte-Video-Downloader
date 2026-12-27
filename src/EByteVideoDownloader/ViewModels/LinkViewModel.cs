namespace EByteVideoDownloader.ViewModels;

/// <summary>Поле ссылок и всё, что от него зависит: статус, список качества, аудиодорожки.</summary>
public sealed class LinkViewModel : ObservableObject
{
    private readonly IMediaInfoProvider _media;
    private readonly IUrlClassifier _urls;
    private readonly ISettingsService _settings;
    private readonly ToolPaths _tools;
    private readonly ILogger _logger;
    private CancellationTokenSource? _cts;

    private string _urlText = string.Empty;
    private string _playlistItems = string.Empty;
    private bool _wholePlaylist;
    private IReadOnlyList<QualityOption> _qualities = QualityOption.Presets;
    private QualityOption _quality;
    private IReadOnlyList<AudioTrack> _audioTracks = Array.Empty<AudioTrack>();
    private AudioTrack? _audio;
    private Func<string>? _status;
    private bool _isLoading;

    public LinkViewModel(IMediaInfoProvider media, IUrlClassifier urls, ISettingsService settings, ToolPaths tools, ILogger logger)
    {
        _media = media;
        _urls = urls;
        _settings = settings;
        _tools = tools;
        _logger = logger;
        _wholePlaylist = settings.WholePlaylist;
        _quality = QualityOption.FindPreset(settings.QualityKey) ?? QualityOption.Default;
    }

    /// <summary>Пауза после последнего нажатия клавиши перед запросом форматов.</summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>Последнее обновление форматов (для тестов).</summary>
    public Task Refreshing { get; private set; } = Task.CompletedTask;

    /// <summary>Ссылка, которой принадлежат форматы и дорожки в списках.</summary>
    public string? FormatsUrl { get; private set; }

    public string UrlText
    {
        get => _urlText;
        set { if (Set(ref _urlText, value)) Refresh(); }
    }

    public string PlaylistItems
    {
        get => _playlistItems;
        set { if (Set(ref _playlistItems, value)) Refresh(); }
    }

    public bool WholePlaylist
    {
        get => _wholePlaylist;
        set { if (Set(ref _wholePlaylist, value)) Refresh(); }
    }

    public IReadOnlyList<QualityOption> Qualities
    {
        get => _qualities;
        private set => Set(ref _qualities, value);
    }

    public QualityOption SelectedQuality
    {
        get => _quality;
        // ComboBox присылает null, пока меняется список, — это не выбор пользователя
        set { if (value != null) Set(ref _quality, value); }
    }

    public IReadOnlyList<AudioTrack> AudioTracks
    {
        get => _audioTracks;
        private set { if (Set(ref _audioTracks, value)) Raise(nameof(HasAudioChoice)); }
    }

    public AudioTrack? SelectedAudio
    {
        get => _audio;
        set => Set(ref _audio, value);
    }

    public bool HasAudioChoice => AudioTracks.Count > 1;
    public string? Status => _status?.Invoke();
    public bool HasStatus => _status != null;

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    /// <summary>Перерисовать тексты после смены языка.</summary>
    public void Relocalize()
    {
        foreach (var option in Qualities)
            option.RefreshTitle();
        foreach (var track in AudioTracks)
            track.RefreshTitle();
        Raise(nameof(Status));
    }

    /// <summary>Прервать получение форматов (программа закрывается).</summary>
    public void Cancel() => _cts?.Cancel();

    private void Refresh() => Refreshing = RefreshAsync();

    // Форматы прошлой ссылки убираются сразу, иначе можно успеть скачать с чужим ID формата
    private async Task RefreshAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        ResetFormats();
        SetStatus(null);

        if (UrlText.Length > UrlInputParser.MaxTextLength)
        {
            SetStatus(() => Loc.T("Link_TooMuch"));
            return;
        }

        var urls = UrlInputParser.Parse(UrlText, out var invalid);
        if (urls.Count == 0)
        {
            if (invalid.Count > 0)
                SetStatus(() => Loc.T("Link_NotALink"));
            return;
        }

        if (urls.Count > 1)
        {
            int count = urls.Count, bad = invalid.Count;
            SetStatus(() => Loc.F("Link_Many", count) + (bad > 0 ? Loc.F("Link_ManyInvalid", bad) : string.Empty));
            return;
        }

        if (!_tools.HasYtDlp)
            return;

        string url = urls[0];
        if (_urls.IsPlaylistPage(url)
            || ((WholePlaylist || PlaylistItems.Trim().Length > 0) && _urls.HasPlaylistParameter(url)))
        {
            SetStatus(() => Loc.T("Link_Playlist"));
            return;
        }

        try
        {
            SetStatus(() => Loc.T("Link_Loading"), loading: true);
            await Task.Delay(Debounce, token);
            _logger.Info(Loc.F("Log_FormatsRequest", url));

            var info = await _media.GetMediaInfoAsync(url, token);
            if (token.IsCancellationRequested)
                return;

            Apply(url, info);
        }
        catch (OperationCanceledException)
        {
            // ссылка изменилась — нормальная ситуация
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested)
                return;
            // Не ошибка загрузки: пресеты всё равно работают
            _logger.Warn(Loc.F("Log_FormatsFailed", url, ex.Message));
            SetStatus(() => Loc.F("Link_Failed", Formatting.Shorten(ex.Message, 140)));
        }
    }

    private void Apply(string url, MediaInfo info)
    {
        if (info.IsPlaylist)
        {
            SetStatus(() => Loc.F("Link_Channel", Formatting.Shorten(info.Title ?? url, 60)));
            return;
        }

        var options = QualityOption.Presets.Concat(info.Formats.Select(QualityOption.FromFormat)).ToList();
        SetQualities(options);
        AudioTracks = info.AudioTracks ?? Array.Empty<AudioTrack>();
        SelectedAudio = HasAudioChoice ? AudioTracks[0] : null;
        FormatsUrl = url;

        string Title() => string.IsNullOrWhiteSpace(info.Title) ? Loc.T("Link_Video") : $"«{Formatting.Shorten(info.Title, 55)}»";
        string Audio() => HasAudioChoice ? Loc.F("Link_Audio", AudioTracks.Count) : string.Empty;
        SetStatus(() => info.Formats.Count > 0
            ? Loc.F("Link_Found", Title(), info.Formats.Count, Audio())
            : Loc.F("Link_NoFormats", Title()));
        _logger.Info(Loc.F("Log_Formats", Title(), info.Formats.Count, Audio()));
    }

    /// <summary>Убирает конкретные форматы и дорожки, выбранный пресет сохраняется.</summary>
    private void ResetFormats()
    {
        FormatsUrl = null;
        AudioTracks = Array.Empty<AudioTrack>();
        SelectedAudio = null;
        if (Qualities.Count != QualityOption.Presets.Count)
            SetQualities(QualityOption.Presets);
    }

    private void SetQualities(IReadOnlyList<QualityOption> options)
    {
        var current = _quality;
        Qualities = options;
        _quality = current.IsPreset ? current
            : QualityOption.FindPreset(_settings.QualityKey) ?? QualityOption.Default;
        Raise(nameof(SelectedQuality));
    }

    private void SetStatus(Func<string>? status, bool loading = false)
    {
        _status = status;
        IsLoading = loading;
        Raise(nameof(Status));
        Raise(nameof(HasStatus));
    }
}
