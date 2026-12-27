using EByteVideoDownloader.Services;

namespace EByteVideoDownloader.ViewModels;

/// <summary>Строка «YouTube: вход» внизу окна.</summary>
public sealed class AccountViewModel : ObservableObject
{
    private readonly ICookieStore _cookies;
    private readonly IDialogs _dialogs;
    private readonly NotificationCenter _notify;
    private readonly ITempFolders _temp;
    private bool _isSignedIn;

    public AccountViewModel(ICookieStore cookies, IDialogs dialogs, NotificationCenter notify, ITempFolders temp)
    {
        _cookies = cookies;
        _temp = temp;
        _dialogs = dialogs;
        _notify = notify;
        _isSignedIn = cookies.IsSignedIn;
        SignInCommand = new RelayCommand(SignIn);
        SignOutCommand = new RelayCommand(SignOut);
    }

    public RelayCommand SignInCommand { get; }
    public RelayCommand SignOutCommand { get; }

    public bool IsSignedIn => _isSignedIn;
    public string StatusText => Loc.T(IsSignedIn ? "Account_SignedIn" : "Account_SignedOut");
    public string SafetyText => Loc.T(IsSignedIn ? "Account_SafetySignedIn" : "Account_Safety");
    public string SignInText => Loc.T(IsSignedIn ? "Account_SignInAgain" : "Account_SignIn");

    private void SignIn()
    {
        try
        {
            if (_dialogs.SignIn())
                _notify.Info(Loc.T("Account_Done"), seconds: 8);
        }
        catch (Exception ex)
        {
            _notify.ErrorDialog(Loc.T("Account_OpenFailed"), ex.Message);
        }
        Update();
    }

    private void SignOut()
    {
        if (!_dialogs.Confirm(DialogKind.Question, Loc.T("Account_SignOutTitle"), Loc.T("Account_SignOutText"),
                Loc.T("Account_SignOut"), Loc.T("Common_Cancel"), Loc.T("Account_SignOutNote")))
            return;

        _temp.DeleteCookieCopies();
        if (_cookies.SignOut())
            _notify.Info(Loc.T("Account_SignedOutDone"));
        else
            _notify.Warn(Loc.T("Account_SignOutIncomplete"), showLogLink: true);
        Update();
    }

    private void Update()
    {
        _isSignedIn = _cookies.IsSignedIn;
        Relocalize();
    }

    /// <summary>Обновить надписи (после входа, выхода или смены языка).</summary>
    public void Relocalize()
    {
        Raise(nameof(IsSignedIn));
        Raise(nameof(StatusText));
        Raise(nameof(SafetyText));
        Raise(nameof(SignInText));
    }
}
