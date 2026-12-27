using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;

namespace EByteVideoDownloader.Services;

internal sealed class Shell : IShell
{
    /// <summary>Открывает файл в программе по умолчанию; если её нет — показывает в Проводнике.</summary>
    public void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Explorer("/select," + path);
        }
    }

    public void OpenFolder(string path) => Explorer(path);

    public bool OpenUrl(string url)
    {
        // Только веб-ссылки: ShellExecute запустил бы и программу, окажись тут путь к файлу
        if (!url.StartsWith("https://", StringComparison.Ordinal))
            return false;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    // Полный путь к explorer.exe: не запускаем случайный explorer.exe из текущей папки или PATH
    private static void Explorer(string argument)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var psi = new ProcessStartInfo(explorer);
        psi.ArgumentList.Add(argument);
        Process.Start(psi)?.Dispose();
    }
}

internal sealed class DispatcherScheduler : IScheduler
{
    public void After(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }
}
