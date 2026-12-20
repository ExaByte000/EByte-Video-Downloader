namespace VideoDownlader.Services
{
    internal static class Formatting
    {
        public static string Size(double bytes)
        {
            const double k = 1024;
            if (bytes < k) return $"{bytes:0} Б";
            if (bytes < k * k) return $"{bytes / k:0.#} КБ";
            if (bytes < k * k * k) return $"{bytes / k / k:0.#} МБ";
            return $"{bytes / k / k / k:0.##} ГБ";
        }

        public static string Speed(double bytesPerSecond) => Size(bytesPerSecond) + "/с";

        public static string Duration(int seconds)
        {
            if (seconds < 0) seconds = 0;
            return seconds >= 3600
                ? $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
                : $"{seconds / 60}:{seconds % 60:00}";
        }
    }
}
