using System.Globalization;
using System.Windows.Data;
using ProjectExporter.Services;

namespace ProjectExporter.Converters;

/// <summary>
/// Converts any enum value to a localized human-readable display string via LocalizationService
/// using key "enum.{TypeName}.{MemberName}". Supports MultiBinding with CurrentLanguage for live switching.
/// </summary>
public sealed class EnumDisplayConverter : IValueConverter, IMultiValueConverter
{
    public static string GetLocalizedEnumDisplay(object? value)
    {
        if (value is null) return string.Empty;
        var type = value.GetType();
        if (!type.IsEnum) return value.ToString() ?? string.Empty;
        var key = $"enum.{type.Name}.{value}";
        var loc = LocalizationService.Instance.Get(key);
        return loc == key ? value.ToString() ?? string.Empty : loc;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => GetLocalizedEnumDisplay(value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
        => values.Length > 0 ? GetLocalizedEnumDisplay(values[0]) : string.Empty;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => [Binding.DoNothing];
}
