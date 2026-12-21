using System.Windows.Data;
using System.Windows.Markup;
using ProjectExporter.Services;

namespace ProjectExporter.Converters;

/// <summary>
/// Live-updating WPF XAML localization markup extension: {loc:T key.name}
/// Automatically updates all bound controls when LocalizationService.Instance.CurrentLanguage changes.
/// </summary>
[MarkupExtensionReturnType(typeof(BindingExpression))]
public sealed class TExtension : MarkupExtension
{
    public string Key { get; set; }

    public TExtension() => Key = string.Empty;
    public TExtension(string key) => Key = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationService.Instance,
            Mode = BindingMode.OneWay
        };
        return binding.ProvideValue(serviceProvider);
    }
}
