using System.Windows.Data;
using System.Windows.Markup;

namespace EByteVideoDownloader.Localization;

/// <summary>{loc:Tr Ключ} — текст из ресурсов, обновляется при смене языка.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
