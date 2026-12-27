using System.Globalization;

namespace EByteVideoDownloader.Core.Localization;

/// <summary>Языки интерфейса.</summary>
public static class Languages
{
    public const string Russian = "ru";
    public const string English = "en";

    /// <summary>
    /// Выбранный пользователем язык; если он не выбирал — язык Windows: русский для русской системы,
    /// английский для всех остальных.
    /// </summary>
    public static CultureInfo Resolve(string? saved, CultureInfo system)
    {
        string code = saved is Russian or English ? saved
            : system.TwoLetterISOLanguageName == Russian ? Russian : English;
        return CultureInfo.GetCultureInfo(code);
    }
}
