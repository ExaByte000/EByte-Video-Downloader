using System.Windows;
using EByteVideoDownloader.ViewModels;
using EByteVideoDownloader.Views;

namespace EByteVideoDownloader.Services;

internal sealed class Dialogs : IDialogs
{
    private readonly ICookieStore _cookies;
    private readonly IShell _shell;

    public Dialogs(ICookieStore cookies, IShell shell)
    {
        _cookies = cookies;
        _shell = shell;
    }

    public void ShowAbout()
    {
        var model = new AboutViewModel(_shell,
            url => Show(DialogKind.Warning, Loc.T("About_Title"), Loc.F("Web_OpenFailed", url)));
        new AboutWindow(model) { Owner = Owner }.ShowDialog();
    }

    private static Window? Owner => Application.Current?.MainWindow;

    public bool Confirm(DialogKind kind, string title, string message, string confirmText, string cancelText, string? note = null) =>
        NoticeDialog.Confirm(Owner, kind, title, message, confirmText, cancelText, note);

    public void Show(DialogKind kind, string title, string message, string? note = null) =>
        NoticeDialog.Show(Owner, kind, title, message, note);

    public void ShowError(string title, string message, Action openLog) => NoticeDialog.ShowError(Owner, title, message, openLog);

    public string? PickFolder(string? initialFolder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Folder_Pick") };
        if (initialFolder != null)
            dialog.InitialDirectory = initialFolder;
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public bool SignIn()
    {
        bool done = new LoginWindow(_cookies) { Owner = Owner }.ShowDialog() == true;
        _ = Task.Run(_cookies.ClearBrowserProfile);   // в фоне: процессы браузера ещё завершаются
        return done;
    }
}
