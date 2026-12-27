using System.Windows.Input;

namespace EByteVideoDownloader.ViewModels;

/// <summary>Пункт меню «Обновить yt-dlp».</summary>
public sealed class ToolUpdateViewModel : ObservableObject
{
    private readonly IToolUpdater _updater;
    private readonly DownloadQueue _queue;
    private readonly ToolPaths _tools;
    private readonly NotificationCenter _notify;
    private readonly ILogger _logger;

    public ToolUpdateViewModel(IToolUpdater updater, DownloadQueue queue, ToolPaths tools, NotificationCenter notify, ILogger logger)
    {
        _updater = updater;
        _queue = queue;
        _tools = tools;
        _notify = notify;
        _logger = logger;
        Command = new RelayCommand(() => Working = UpdateAsync(), () => _tools.HasYtDlp && !_queue.HasActive && !IsRunning);
        _queue.Changed += (_, _) => Raise(nameof(Text));
    }

    public RelayCommand Command { get; }

    /// <summary>Пока идёт обновление, нельзя ни качать, ни закрывать программу.</summary>
    public bool IsRunning { get; private set; }

    public string Text => Loc.T(IsRunning ? "Menu_UpdateBusy" : _queue.HasActive ? "Menu_UpdateAfter" : "Menu_Update");

    /// <summary>Текущее обновление (для тестов).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    public void Relocalize() => Raise(nameof(Text));

    private async Task UpdateAsync()
    {
        SetRunning(true);
        var progress = _notify.Progress(Loc.T("Update_Running"));
        try
        {
            int code = await _updater.UpdateAsync(_logger.Info, CancellationToken.None);
            _notify.Remove(progress);
            if (code == 0)
                _notify.Info(Loc.T("Update_Done"));
            else
                _notify.ErrorDialog(Loc.T("Update_FailedTitle"), Loc.T("Update_FailedText"), Loc.F("Yt_ExitCode", code));
        }
        catch (Exception ex)
        {
            _notify.Remove(progress);
            _notify.ErrorDialog(Loc.T("Update_FailedTitle"), ex.Message);
        }
        finally
        {
            SetRunning(false);
        }
    }

    private void SetRunning(bool value)
    {
        IsRunning = value;
        Raise(nameof(IsRunning));
        Raise(nameof(Text));
        CommandManager.InvalidateRequerySuggested();
    }
}
