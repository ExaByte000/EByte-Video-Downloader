using EByteVideoDownloader.Services;

namespace EByteVideoDownloader.ViewModels;

/// <summary>Проверка новой версии, скачивание и перезапуск. Ничего не ставится без нажатия кнопки.</summary>
public sealed class AppUpdateViewModel : ObservableObject
{
    private readonly IAppUpdater _updater;
    private readonly ISettingsService _settings;
    private readonly NotificationCenter _notify;
    private readonly ILogger _logger;
    private Notice? _card;
    private bool _busy;
    private string? _foundVersion;
    private string? _downloadedVersion;

    public AppUpdateViewModel(IAppUpdater updater, ISettingsService settings, NotificationCenter notify, ILogger logger)
    {
        _updater = updater;
        _settings = settings;
        _notify = notify;
        _logger = logger;
        CheckCommand = new RelayCommand(() => Working = CheckAsync(manual: true), () => !_busy);
        InstallCommand = new RelayCommand(() => Working = InstallAsync(), () => !_busy);
        ToggleCheckCommand = new RelayCommand(ToggleCheck);
    }

    /// <summary>Просьба закрыть программу, чтобы установить обновление.</summary>
    public event Action? RestartRequested;

    public RelayCommand CheckCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand ToggleCheckCommand { get; }

    public bool IsAvailable => _updater.IsInstalled;
    public bool CheckOnStart => _settings.CheckUpdates;

    /// <summary>Текущая операция (для тестов).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        if (IsAvailable && CheckOnStart)
            Working = CheckAsync(manual: false);
    }

    /// <summary>Вызывается, когда программа точно закрывается по нашей просьбе.</summary>
    public void ApplyOnExit() => _updater.ApplyOnExit();

    private async Task CheckAsync(bool manual)
    {
        _busy = true;
        try
        {
            string? version = await _updater.CheckAsync();
            _foundVersion = version;
            if (version != null)
                Offer(Loc.F("Upd_Available", version), Loc.T("Upd_Install"));
            else if (manual)
                _notify.Info(Loc.T("Upd_Latest"));
        }
        catch (Exception ex)
        {
            // Нет сети при запуске — не повод беспокоить; по кнопке сообщаем
            if (manual)
                _notify.Warn(Loc.F("Upd_CheckFailed", ex.Message), showLogLink: true);
            else
                _logger.Warn(Loc.F("Upd_CheckFailed", ex.Message));
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task InstallAsync()
    {
        _busy = true;
        try
        {
            // Сверяем номер: после скачивания мог выйти ещё более новый релиз
            if (_downloadedVersion != _foundVersion)
            {
                var card = _card!;
                card.ActionText = null;
                card.Text = Loc.F("Upd_Downloading", 0);
                await _updater.DownloadAsync(p => card.Text = Loc.F("Upd_Downloading", p));
                _downloadedVersion = _foundVersion;
                Offer(Loc.T("Upd_Ready"), Loc.T("Upd_Restart"));
            }
            RestartRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _notify.Error(Loc.F("Upd_Failed", ex.Message));
            if (_card != null)
                _notify.Remove(_card);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Offer(string text, string action)
    {
        if (_card != null)
            _notify.Remove(_card);
        _card = _notify.Offer(text, action, InstallCommand);
    }

    private void ToggleCheck()
    {
        _settings.CheckUpdates = !_settings.CheckUpdates;
        _settings.Save();
        Raise(nameof(CheckOnStart));
    }
}
