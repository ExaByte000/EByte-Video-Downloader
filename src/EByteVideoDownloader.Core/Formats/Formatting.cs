namespace EByteVideoDownloader.Core.Formats;

public static class Formatting
{
    public static string Size(double bytes)
    {
        const double k = 1024;
        if (bytes < k) return Loc.F("Unit_B", bytes);
        if (bytes < k * k) return Loc.F("Unit_KB", bytes / k);
        if (bytes < k * k * k) return Loc.F("Unit_MB", bytes / k / k);
        return Loc.F("Unit_GB", bytes / k / k / k);
    }

    /// <summary>Обрезает длинный текст для показа в интерфейсе.</summary>
    public static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    public static string Speed(double bytesPerSecond) => Loc.F("Unit_PerSecond", Size(bytesPerSecond));

    public static string Duration(int seconds)
    {
        if (seconds < 0) seconds = 0;
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }
}
