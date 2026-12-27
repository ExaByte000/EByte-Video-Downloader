using System.ComponentModel;
using System.Diagnostics;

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
            // Проводник разбирает командную строку по-своему: кавычки должны быть вокруг пути, а не всего аргумента
            Explorer($"/select,\"{path}\"");
        }
    }

    public bool OpenFolder(string path) => Explorer($"\"{path}\"");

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

    // Полный путь к explorer.exe: не запускаем случайный explorer.exe из текущей папки или PATH.
    // Кавычки в путях Windows запрещены, поэтому выйти за пределы своих кавычек путь не может.
    private static bool Explorer(string arguments)
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        try
        {
            Process.Start(new ProcessStartInfo(explorer, arguments))?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
