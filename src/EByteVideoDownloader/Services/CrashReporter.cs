using System.Text;
using System.Windows;
using System.Windows.Threading;
using EByteVideoDownloader.Views;

namespace EByteVideoDownloader.Services;

/// <summary>Неперехваченные ошибки: понятное сообщение и отчёт в logs\errors.log вместо молчаливого вылета.</summary>
internal sealed class CrashReporter
{
    private readonly Application _app;
    private int _showing;

    public CrashReporter(Application app) => _app = app;

    public void Attach()
    {
        _app.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Report(args.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Write(args.Exception);
            args.SetObserved();   // фоновая ошибка не должна убивать программу
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        // Ошибка при запуске, пока главного окна нет: продолжать нечем, иначе останется процесс без окна
        bool startup = _app.MainWindow is not Views.MainWindow { IsLoaded: true };
        Report(e.Exception, fatal: startup);
        if (startup)
            _app.Shutdown();
    }

    private void Report(Exception? ex, bool fatal)
    {
        string? logPath = Write(ex);

        // Не показываем десятки окон подряд, если ошибка повторяется
        if (Interlocked.Exchange(ref _showing, 1) == 1 && !fatal)
            return;

        string title = Loc.T(fatal ? "Crash_Critical" : "Crash_Unexpected");
        string message = ex?.Message ?? Loc.T("Common_UnknownError");
        if (fatal)
            message = Loc.F("Crash_WillClose", message);
        string? note = logPath != null ? Loc.F("Crash_Details", logPath) : null;

        try
        {
            NoticeDialog.Show(_app.MainWindow, DialogKind.Error, title, message, note);
        }
        catch
        {
            // стили приложения могут быть недоступны при очень ранней ошибке
            try { MessageBox.Show($"{title}\n\n{message}", Loc.T("AppName"), MessageBoxButton.OK, MessageBoxImage.Error); }
            catch { /* остаётся лог */ }
        }
        finally
        {
            if (!fatal)
                Interlocked.Exchange(ref _showing, 0);
        }
    }

    private static string? Write(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsFolder);
            string path = Path.Combine(AppPaths.LogsFolder, "errors.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                File.Delete(path);
            File.AppendAllText(path, $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}", Encoding.UTF8);
            return path;
        }
        catch
        {
            return null;
        }
    }
}
