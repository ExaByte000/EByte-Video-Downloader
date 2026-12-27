using System.Windows;
using EByteVideoDownloader.Views;

namespace EByteVideoDownloader.Services;

internal sealed class Dialogs : IDialogs
{
    private readonly ICookieStore _cookies;

    public Dialogs(ICookieStore cookies) => _cookies = cookies;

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

    public bool SignIn() => new LoginWindow(_cookies) { Owner = Owner }.ShowDialog() == true;
}
