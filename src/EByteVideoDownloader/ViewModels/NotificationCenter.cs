using System.Collections.ObjectModel;
using EByteVideoDownloader.Services;

namespace EByteVideoDownloader.ViewModels;

/// <summary>Все сообщения пользователю: карточки, окна ошибок и запись в лог.</summary>
public sealed class NotificationCenter
{
    private const int MaxNotices = 4;

    private readonly FileLogger _logger;
    private readonly IScheduler _scheduler;
    private readonly IDialogs _dialogs;
    private readonly IShell _shell;

    public NotificationCenter(FileLogger logger, IScheduler scheduler, IDialogs dialogs, IShell shell)
    {
        _logger = logger;
        _scheduler = scheduler;
        _dialogs = dialogs;
        _shell = shell;
        OpenLogCommand = new RelayCommand(OpenLog);
        DismissCommand = new RelayCommand(p => { if (p is Notice n) Items.Remove(n); });
    }

    public ObservableCollection<Notice> Items { get; } = new();
    public RelayCommand OpenLogCommand { get; }
    public RelayCommand DismissCommand { get; }

    public void Info(string text, int seconds = 5)
    {
        _logger.Info(text);
        Add(new Notice(NoticeLevel.Info, text), TimeSpan.FromSeconds(seconds));
    }

    public void Warn(string text, bool showLogLink = false)
    {
        _logger.Warn(text);
        Add(new Notice(NoticeLevel.Warning, text, showLogLink), TimeSpan.FromSeconds(10));
    }

    /// <summary>Карточка висит, пока её не закроют.</summary>
    public void Error(string text)
    {
        _logger.Error(text);
        Add(new Notice(NoticeLevel.Error, text, showLogLink: true), null);
    }

    public void ErrorDialog(string title, string message, string? logDetails = null)
    {
        _logger.Error($"{title}: {message}" + (logDetails != null ? $" ({logDetails})" : string.Empty));
        _logger.Flush();
        _dialogs.ShowError(title, message, OpenLog);
    }

    /// <summary>Карточка без автозакрытия для долгой операции; убирается через <see cref="Remove"/>.</summary>
    public Notice Progress(string text)
    {
        var notice = new Notice(NoticeLevel.Info, text);
        Add(notice, null);
        return notice;
    }

    /// <summary>Карточка с кнопкой; висит, пока её не закроют.</summary>
    public Notice Offer(string text, string actionText, System.Windows.Input.ICommand action)
    {
        _logger.Info(text);
        var notice = new Notice(NoticeLevel.Info, text) { ActionText = actionText, Action = action };
        Add(notice, null);
        return notice;
    }

    public void Remove(Notice notice) => Items.Remove(notice);

    public void OpenLog()
    {
        _logger.Flush();
        if (File.Exists(_logger.FilePath))
            _shell.OpenFile(_logger.FilePath);
        else
            Info(Loc.T("Log_Empty"));
    }

    public void OpenLogFolder()
    {
        Directory.CreateDirectory(_logger.Folder);
        _shell.OpenFolder(_logger.Folder);
    }

    private void Add(Notice notice, TimeSpan? autoHide)
    {
        // Одинаковые карточки не дублируются
        var same = Items.FirstOrDefault(n => n.Level == notice.Level && n.Text == notice.Text);
        if (same != null)
            Items.Remove(same);

        Items.Add(notice);
        // Карточку с кнопкой вытесняем в последнюю очередь
        while (Items.Count > MaxNotices)
            Items.Remove(Items.FirstOrDefault(n => n.Action == null) ?? Items[0]);

        if (autoHide is TimeSpan delay)
            _scheduler.After(delay, () => Items.Remove(notice));
    }
}
