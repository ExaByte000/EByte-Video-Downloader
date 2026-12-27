using System.Text;

namespace EByteVideoDownloader.Core.Storage;

internal static class AtomicFile
{
    /// <summary>
    /// Пишет во временный файл и заменяет им основной: если ПК выключится во время записи,
    /// старая версия останется целой.
    /// </summary>
    public static void WriteAllBytes(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }

    public static void WriteAllText(string path, string content) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(content));

    /// <summary>Откладывает повреждённый файл в сторону, чтобы не потерять его окончательно.</summary>
    public static void SetAside(string path)
    {
        try
        {
            File.Move(path, path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
