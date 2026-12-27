using System.Collections.ObjectModel;
using System.Windows.Input;
using EByteVideoDownloader.Services;

namespace EByteVideoDownloader.ViewModels;

/// <summary>Главное окно: очередь, папка, загрузка и пункты меню.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly DownloadQueue _queue;
    private readonly DownloadSubmitter _submitter;
    private readonly IHistoryStore _history;
    private readonly ISettingsService _settings;
    private readonly IToolUpdater _updater;
    private readonly ITempFolders _temp;
    private readonly ToolPaths _tools;
    private readonly ILogger _logger;
    private readonly IDialogs _dialogs;
    private readonly IShell _shell;
    private string _folder;
    private int _parallel;
    private bool _isUpdating;
    private bool _closing;
    private bool _installOnClose;

    public MainViewModel(DownloadQueue queue, DownloadSubmitter submitter, IHistoryStore history, ISettingsService settings,
        IToolUpdater updater, ITempFolders temp, ToolPaths tools, ILogger logger, IDialogs dialogs, IShell shell,
        NotificationCenter notifications, LinkViewModel link, AccountViewModel account, AppUpdateViewModel appUpdate)
    {
        _queue = queue;
        _submitter = submitter;
        _history = history;
        _settings = settings;
        _updater = updater;
        _temp = temp;
        _tools = tools;
        _logger = logger;
        _dialogs = dialogs;
        _shell = shell;
        Notifications = notifications;
        Link = link;
        Account = account;
        AppUpdate = appUpdate;
        appUpdate.RestartRequested += () =>
        {
            _installOnClose = true;
            CloseRequested?.Invoke();
        };

        _folder = !string.IsNullOrWhiteSpace(settings.LastPath) ? settings.LastPath : DefaultFolder();
        _parallel = Math.Clamp(settings.MaxParallel, 1, 4);
        _queue.MaxParallel = _parallel;

        // История восстанавливается до подписки, чтобы не перезаписывать файл при загрузке
        _queue.AddHistory(_history.Load());
        _queue.Changed += (_, _) => OnQueueChanged();
        _queue.ItemFinished += (_, item) => OnItemFinished(item);

        DownloadCommand = new RelayCommand(Download, () => _tools.HasYtDlp && !_isUpdating);
        BrowseCommand = new RelayCommand(Browse);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        ItemCommand = new RelayCommand(ItemButton);
        CancelAllCommand = new RelayCommand(_queue.CancelAll, () => _queue.HasActive);
        ClearFinishedCommand = new RelayCommand(_queue.ClearFinished, () => _queue.HasFinished);
        UpdateCommand = new RelayCommand(() => Updating = UpdateAsync(), () => _tools.HasYtDlp && !_queue.HasActive && !_isUpdating);
        OpenLogFolderCommand = new RelayCommand(notifications.OpenLogFolder);
        LanguageCommand = new RelayCommand(code => SetLanguage((string)code!));
        AboutCommand = new RelayCommand(_dialogs.ShowAbout);
        SupportCommand = new RelayCommand(Support);
    }

    /// <summary>Просьба поставить курсор в поле, где ошибка.</summary>
    public event Action<SubmissionField>? FocusRequested;

    /// <summary>Просьба закрыть окно (установка обновления).</summary>
    public event Action? CloseRequested;

    public AppUpdateViewModel AppUpdate { get; }
    public LinkViewModel Link { get; }
    public AccountViewModel Account { get; }
    public NotificationCenter Notifications { get; }
    public ObservableCollection<DownloadItem> Queue => _queue.Items;

    public ICommand DownloadCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand ItemCommand { get; }
    public ICommand CancelAllCommand { get; }
    public ICommand ClearFinishedCommand { get; }
    public ICommand UpdateCommand { get; }
    public ICommand OpenLogFolderCommand { get; }
    public ICommand LanguageCommand { get; }
    public ICommand AboutCommand { get; }
    public ICommand SupportCommand { get; }

    public bool IsRussian => Loc.Instance.Culture?.TwoLetterISOLanguageName == Languages.Russian;
    public bool IsEnglish => !IsRussian;

    public Task Updating { get; private set; } = Task.CompletedTask;

    public string Folder
    {
        get => _folder;
        set => Set(ref _folder, value);
    }

    public IReadOnlyList<int> ParallelOptions { get; } = new[] { 1, 2, 3, 4 };

    public int Parallel
    {
        get => _parallel;
        set
        {
            if (!Set(ref _parallel, value))
                return;
            _queue.MaxParallel = value;
            _settings.MaxParallel = value;
        }
    }

    public bool IsQueueEmpty => _queue.Items.Count == 0;

    public string Title => _queue.RunningCount + _queue.QueuedCount == 0
        ? Loc.T("AppName")
        : Loc.F("Title_Busy", Loc.T("AppName"), _queue.RunningCount, _queue.QueuedCount);

    public string UpdateText => Loc.T(_isUpdating ? "Menu_UpdateBusy" : _queue.HasActive ? "Menu_UpdateAfter" : "Menu_Update");

    private void Support()
    {
        if (!_shell.OpenUrl(Links.Donate))
            Notifications.Warn(Loc.F("Web_OpenFailed", Links.Donate));
    }

    /// <summary>Меняет язык сразу, без перезапуска.</summary>
    private void SetLanguage(string code)
    {
        Loc.Instance.Culture = Languages.Resolve(code, System.Globalization.CultureInfo.CurrentUICulture);
        _settings.Language = code;
        _settings.Save();

        // Надписи из XAML обновятся сами; здесь — те, что собраны в коде
        Link.Relocalize();
        Account.Relocalize();
        foreach (var item in _queue.Items)
            item.RefreshTexts();
        Raise(nameof(Title));
        Raise(nameof(UpdateText));
        Raise(nameof(IsRussian));
        Raise(nameof(IsEnglish));
    }

    /// <summary>Вызывается, когда окно показано.</summary>
    public void Start()
    {
        if (_settings.LoadWarning != null)
            Notifications.Warn(_settings.LoadWarning);
        if (!_tools.HasYtDlp)
            ReportMissingYtDlp();
        if (!_tools.IsFfmpegAvailable())
            Notifications.Warn(Loc.T("Start_NoFfmpeg"), showLogLink: true);
        if (_tools.Deno == null)
            Notifications.Warn(Loc.T("Start_NoDeno"), showLogLink: true);

        AppUpdate.Start();

        // Остатки прошлых запусков, например после аварийного закрытия
        _ = Task.Run(_temp.CleanupStaleTempFolders);
    }

    private void ReportMissingYtDlp() => Notifications.ErrorDialog(
        Loc.T("Start_NoYtDlpTitle"), Loc.T("Start_NoYtDlpText"), Loc.F("Yt_NotFound", _tools.YtDlp));

    private void Download()
    {
        if (_closing)
            return;

        var result = _submitter.Submit(new SubmissionInput(Link.UrlText, Folder, Link.PlaylistItems, Link.WholePlaylist,
            Link.SelectedQuality, Link.SelectedAudio?.Language, Link.FormatsUrl));

        if (result.Message != null)
        {
            if (result.IsWarning)
                Notifications.Warn(result.Message);
            else
                Notifications.Info(result.Message, seconds: 3);
        }

        if (!result.Accepted)
        {
            FocusRequested?.Invoke(result.Field);
            return;
        }

        if (result.Quality!.IsPreset)
            _settings.QualityKey = result.Quality.Key;
        _settings.LastPath = result.Folder;
        Folder = result.Folder!;

        // Поле освобождается — можно сразу добавлять следующие ссылки
        Link.UrlText = string.Empty;
        FocusRequested?.Invoke(SubmissionField.Links);
    }

    private void ItemButton(object? parameter)
    {
        if (parameter is not DownloadItem item)
            return;
        if (item.IsActive)
            _queue.Cancel(item);
        else
            _queue.Remove(item);
    }

    private void Browse()
    {
        string current = Expand(Folder);
        var picked = _dialogs.PickFolder(IsExistingFolder(current) ? current : null);
        if (picked != null)
            Folder = picked;
    }

    private void OpenFolder()
    {
        string path = Expand(Folder);
        if (IsExistingFolder(path))
            _shell.OpenFolder(Path.GetFullPath(path));
        else
            Notifications.Warn(Loc.F("Folder_Missing", path.Length <= 60 ? path : path[..60] + "…"));
    }

    private async Task UpdateAsync()
    {
        SetUpdating(true);
        var progress = Notifications.Progress(Loc.T("Update_Running"));
        try
        {
            int code = await _updater.UpdateAsync(_logger.Info, CancellationToken.None);
            Notifications.Remove(progress);
            if (code == 0)
                Notifications.Info(Loc.T("Update_Done"));
            else
                Notifications.ErrorDialog(Loc.T("Update_FailedTitle"), Loc.T("Update_FailedText"), Loc.F("Yt_ExitCode", code));
        }
        catch (Exception ex)
        {
            Notifications.Remove(progress);
            Notifications.ErrorDialog(Loc.T("Update_FailedTitle"), ex.Message);
        }
        finally
        {
            SetUpdating(false);
        }
    }

    /// <summary>Спрашивает подтверждение, если что-то ещё идёт. false — не закрываться.</summary>
    public bool TryClose()
    {
        if (_isUpdating)
        {
            _installOnClose = false;
            _dialogs.Show(DialogKind.Info, Loc.T("Close_UpdatingTitle"), Loc.T("Close_UpdatingText"));
            return false;
        }

        if (_queue.HasActive)
        {
            int running = _queue.RunningCount, queued = _queue.QueuedCount;
            string what = running > 0 && queued > 0 ? Loc.F("Close_Both", running, queued)
                : running > 0 ? Loc.F("Close_Running", running)
                : Loc.F("Close_Queued", queued);
            if (!_dialogs.Confirm(DialogKind.Warning, Loc.T("Close_Title"), Loc.F("Close_Text", what),
                    Loc.T("Close_Confirm"), Loc.T("Close_Stay"), Loc.T("Close_Note")))
            {
                _installOnClose = false;
                return false;
            }
        }

        _closing = true;
        _queue.Shutdown();   // синхронно убивает yt-dlp и ffmpeg
        _history.Save(_queue.Items);
        _settings.LastPath = Folder.Trim();
        _settings.WholePlaylist = Link.WholePlaylist;
        if (Link.SelectedQuality.IsPreset)
            _settings.QualityKey = Link.SelectedQuality.Key;
        _settings.Save();
        if (_installOnClose)
            AppUpdate.ApplyOnExit();   // только теперь: установщик ждёт, что программа закроется
        return true;
    }

    private void OnQueueChanged()
    {
        if (_closing)
            return;
        // Идущие загрузки сохранятся, когда закончатся или при закрытии
        _history.Save(_queue.Items.Where(i => !i.IsActive));
        Raise(nameof(IsQueueEmpty));
        Raise(nameof(Title));
        Raise(nameof(UpdateText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnItemFinished(DownloadItem item)
    {
        string title = item.DisplayTitle;
        string Short(int max) => title.Length <= max ? title : title[..max] + "…";

        switch (item.Status)
        {
            case DownloadStatus.Completed:
                Notifications.Info(Loc.F("Result_Done", Short(70)), seconds: 6);
                break;
            case DownloadStatus.CompletedWithErrors:
                Notifications.Warn(Loc.F("Result_Partial", item.ErrorCount, Short(60)), showLogLink: true);
                break;
            case DownloadStatus.Failed:
                Notifications.Error(Loc.F("Result_Failed", Short(50), item.LastError));
                break;
        }
    }

    private void SetUpdating(bool value)
    {
        _isUpdating = value;
        Raise(nameof(UpdateText));
        CommandManager.InvalidateRequerySuggested();
    }

    private static string Expand(string folder) => Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"'));

    private static bool IsExistingFolder(string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path) && Directory.Exists(path);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string DefaultFolder()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
            : Path.Combine(profile, "Downloads");
    }
}
