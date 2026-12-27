using System.Globalization;
using System.Text.RegularExpressions;

namespace EByteVideoDownloader.Core.Formats;

/// <summary>Аудиодорожка видео. У видео с автодубляжом их несколько: оригинал и переводы.</summary>
public sealed class AudioTrack : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Сменился язык интерфейса — название нужно перечитать.</summary>
    public void RefreshTitle() => PropertyChanged?.Invoke(this, new(nameof(Title)));

    // Код языка подставляется в фильтр формата yt-dlp — пропускаем только безопасные символы
    private static readonly Regex SafeLanguage = new(@"^[A-Za-z0-9\-]{1,20}$", RegexOptions.Compiled);

    private readonly string? _originalLanguage;

    private AudioTrack(string? language, string? originalLanguage, bool isOriginal)
    {
        Language = language;
        _originalLanguage = originalLanguage;
        IsOriginal = isOriginal;
    }

    /// <summary>Код языка (ru, en-US…). null — оригинальная дорожка.</summary>
    public string? Language { get; }
    public bool IsOriginal { get; }

    /// <summary>Считается при каждом обращении, чтобы смена языка интерфейса применялась сразу.</summary>
    public string Title => !IsOriginal ? LanguageName(Language!)
        : _originalLanguage != null ? Loc.F("Audio_OriginalNamed", LanguageName(_originalLanguage))
        : Loc.T("Audio_Original");

    public override string ToString() => Title;

    public static AudioTrack Original(string? originalLanguage) => new(null, originalLanguage, true);

    public static AudioTrack Dubbed(string language) => new(language, null, false);

    public static bool IsSafeLanguage(string? language) => language != null && SafeLanguage.IsMatch(language);

    /// <summary>«en-US» → «Английский (США)» на языке интерфейса; неизвестный код — как есть.</summary>
    public static string LanguageName(string language)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(language);
            var ui = Loc.Instance.Culture ?? CultureInfo.CurrentUICulture;
            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = ui;
            string name = culture.DisplayName;
            CultureInfo.CurrentUICulture = previous;

            if (string.IsNullOrWhiteSpace(name) || name.Contains("Unknown", StringComparison.OrdinalIgnoreCase))
                return language;
            return char.ToUpper(name[0], ui) + name[1..];
        }
        catch (CultureNotFoundException)
        {
            return language;
        }
    }
}
