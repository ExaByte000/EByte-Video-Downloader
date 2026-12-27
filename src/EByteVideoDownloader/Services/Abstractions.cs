namespace EByteVideoDownloader.Services;

// Всё, что требует окон и Windows, спрятано за интерфейсами — модели представления можно проверять тестами.

public enum DialogKind
{
    Question,
    Info,
    Warning,
    Error
}

public interface IDialogs
{
    bool Confirm(DialogKind kind, string title, string message, string confirmText, string cancelText, string? note = null);
    void Show(DialogKind kind, string title, string message, string? note = null);
    void ShowError(string title, string message, Action openLog);

    /// <summary>Выбранная папка или null.</summary>
    string? PickFolder(string? initialFolder);

    /// <summary>Окно входа в YouTube; true, если вход выполнен.</summary>
    bool SignIn();

    void ShowAbout();
}

public interface IShell
{
    void OpenFile(string path);
    /// <summary>false, если Проводник не запустился.</summary>
    bool OpenFolder(string path);

    /// <summary>Открывает ссылку в браузере; false, если не получилось.</summary>
    bool OpenUrl(string url);
}

public interface IAppUpdater
{
    /// <summary>false — программа запущена не из установленной копии, обновлять нечего.</summary>
    bool IsInstalled { get; }

    /// <summary>Номер новой версии или null.</summary>
    Task<string?> CheckAsync();

    Task DownloadAsync(Action<int> progress);

    /// <summary>Установить скачанное после выхода программы и запустить её снова.</summary>
    void ApplyOnExit();
}

public interface IScheduler
{
    void After(TimeSpan delay, Action action);
}
