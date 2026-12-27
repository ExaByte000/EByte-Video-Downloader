using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace EByteVideoDownloader.Core.Localization;

/// <summary>
/// Тексты интерфейса из Strings.resx (русский) и Strings.&lt;язык&gt;.resx.
/// Индексатор с уведомлением позволяет XAML обновить надписи при смене языка без перезапуска.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static readonly ResourceManager Resources =
        new("EByteVideoDownloader.Core.Localization.Strings", typeof(Loc).Assembly);

    private CultureInfo? _culture;

    private Loc() { }

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>null — язык Windows.</summary>
    public CultureInfo? Culture
    {
        get => _culture;
        set
        {
            _culture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public string this[string key] => Resources.GetString(key, _culture) ?? key;

    public static string T(string key) => Instance[key];

    public static string F(string key, params object?[] args) =>
        string.Format(Instance._culture ?? CultureInfo.CurrentCulture, Instance[key], args);
}
