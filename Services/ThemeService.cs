using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using ProjectExporter.Models;
using ThemeMode = ProjectExporter.Models.ThemeMode;

namespace ProjectExporter.Services;

public sealed record ThemeSwatchItem(ThemeMode Mode, string Label, string BgHex, string SurfaceHex, string AccentHex)
{
    public string LocalizedLabel
    {
        get
        {
            var key = $"theme.{Mode}";
            var val = LocalizationService.Instance.Get(key);
            return val == key ? Label : val;
        }
    }
}

public sealed record AccentPreset(string Name, string? HexColor)
{
    public string LocalizedName
    {
        get
        {
            var key = $"accent.{Name.Replace(" ", "")}";
            var val = LocalizationService.Instance.Get(key);
            return val == key ? Name : val;
        }
    }
}

public static class ThemeService
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static bool IsDarkThemeActive { get; private set; } = true;

    public static IReadOnlyList<ThemeSwatchItem> AvailableThemes { get; } =
    [
        new(ThemeMode.Burgundy, "Burgundy", "#16080D", "#240F18", "#A81E42"),
        new(ThemeMode.Dark, "Dark", "#181A1F", "#232730", "#3B82F6"),
        new(ThemeMode.Light, "Light", "#F3F5F9", "#FFFFFF", "#2563EB"),
        new(ThemeMode.System, "Follow System", "#1E2128", "#FFFFFF", "#3B82F6"),
        new(ThemeMode.MidnightBlue, "Midnight Blue", "#0C1220", "#162138", "#2563EB"),
        new(ThemeMode.ForestGreen, "Forest Green", "#0B1510", "#15271E", "#059669"),
        new(ThemeMode.AmethystPurple, "Amethyst Purple", "#120C1D", "#201633", "#7C3AED"),
        new(ThemeMode.SunsetAmber, "Sunset Amber", "#17100A", "#281C12", "#D97706"),
        new(ThemeMode.SlateGray, "Slate Gray", "#14181E", "#212832", "#0284C7")
    ];

    public static IReadOnlyList<AccentPreset> AccentPresets { get; } =
    [
        new("Theme Default", null),
        new("Burgundy", "#A81E42"),
        new("Royal Blue", "#2563EB"),
        new("Emerald", "#10B981"),
        new("Amethyst", "#8B5CF6"),
        new("Amber", "#D97706"),
        new("Rose", "#E11D48"),
        new("Cyan", "#06B6D4")
    ];

    public static IReadOnlyList<string> UiFontChoices { get; } =
        ["Segoe UI Variable Text", "Segoe UI", "Calibri", "Arial"];

    public static IReadOnlyList<string> MonoFontChoices { get; } =
        ["Cascadia Code", "Cascadia Mono", "Consolas", "Courier New"];

    public static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int intVal)
                return intVal == 0;
        }
        catch { }
        return true;
    }

    public static string GetThemeDictionaryPath(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => "Themes/LightTheme.xaml",
        ThemeMode.Dark => "Themes/DarkTheme.xaml",
        ThemeMode.Burgundy => "Themes/BurgundyTheme.xaml",
        ThemeMode.MidnightBlue => "Themes/MidnightBlueTheme.xaml",
        ThemeMode.ForestGreen => "Themes/ForestGreenTheme.xaml",
        ThemeMode.AmethystPurple => "Themes/AmethystPurpleTheme.xaml",
        ThemeMode.SunsetAmber => "Themes/SunsetAmberTheme.xaml",
        ThemeMode.SlateGray => "Themes/SlateGrayTheme.xaml",
        _ => IsSystemDarkMode() ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml"
    };

    public static bool IsThemeDark(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.System => IsSystemDarkMode(),
        _ => true // Dark, Burgundy, MidnightBlue, ForestGreen, AmethystPurple, SunsetAmber, SlateGray
    };

    public static void ApplyTheme(ThemeMode mode, string? customAccentHex = null)
    {
        bool useDark = IsThemeDark(mode);
        IsDarkThemeActive = useDark;

        var app = Application.Current;
        if (app is null) return;

        var themeUri = new Uri($"pack://application:,,,/ProjectExporter;component/{GetThemeDictionaryPath(mode)}", UriKind.Absolute);
        var newThemeDict = new ResourceDictionary { Source = themeUri };

        // Optional custom accent override applied cleanly on top of the theme dictionary
        if (!string.IsNullOrWhiteSpace(customAccentHex) && TryParseColor(customAccentHex, out var accentColor))
        {
            newThemeDict["AccentBrush"] = new SolidColorBrush(accentColor);
            newThemeDict["AccentHoverBrush"] = new SolidColorBrush(AdjustBrightness(accentColor, 1.18));
            newThemeDict["AccentPressedBrush"] = new SolidColorBrush(AdjustBrightness(accentColor, 0.82));
            newThemeDict["BorderFocusBrush"] = new SolidColorBrush(AdjustBrightness(accentColor, 1.25));
            newThemeDict["AccentSubtleBrush"] = new SolidColorBrush(useDark
                ? Color.FromArgb(255, (byte)(accentColor.R * 0.30 + 18), (byte)(accentColor.G * 0.30 + 18), (byte)(accentColor.B * 0.30 + 18))
                : Color.FromArgb(255, (byte)(255 - (255 - accentColor.R) * 0.16), (byte)(255 - (255 - accentColor.G) * 0.16), (byte)(255 - (255 - accentColor.B) * 0.16)));
            newThemeDict["AccentForegroundBrush"] = new SolidColorBrush(GetContrastForeground(accentColor));
        }

        var merged = app.Resources.MergedDictionaries;
        ResourceDictionary? existingTheme = null;
        foreach (var dict in merged)
        {
            if (dict.Source is not null && dict.Source.OriginalString.EndsWith("Theme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                existingTheme = dict;
                break;
            }
        }

        if (existingTheme is not null)
        {
            int idx = merged.IndexOf(existingTheme);
            merged[idx] = newThemeDict;
        }
        else
        {
            merged.Insert(0, newThemeDict);
        }

        foreach (Window window in app.Windows)
        {
            ApplyWindowTitleBarTheme(window, useDark);
        }
    }

    public static void ApplyTypography(TextSizePreset sizePreset, string uiFont, string monoFont, double monoFontSize)
    {
        var app = Application.Current;
        if (app is null) return;

        double baseSize = sizePreset switch
        {
            TextSizePreset.Small => 13.0,
            TextSizePreset.Large => 16.0,
            TextSizePreset.ExtraLarge => 18.0,
            _ => 14.5 // Medium (new larger, cleaner default)
        };

        app.Resources["FontSizeBase"] = baseSize;
        app.Resources["FontSizeSmall"] = Math.Max(11.0, baseSize - 1.5);
        app.Resources["FontSizeField"] = Math.Max(12.0, baseSize - 1.0);
        app.Resources["FontSizeSection"] = baseSize + 1.0;
        app.Resources["FontSizePageTitle"] = baseSize + 9.0;
        app.Resources["FontSizeMono"] = Math.Clamp(monoFontSize, 10.0, 24.0);

        var uiFamily = string.IsNullOrWhiteSpace(uiFont) ? "Segoe UI Variable Text" : uiFont;
        var monoFamily = string.IsNullOrWhiteSpace(monoFont) ? "Cascadia Code" : monoFont;

        app.Resources["AppFontFamily"] = new FontFamily($"{uiFamily}, Segoe UI, Arial");
        app.Resources["MonoFontFamily"] = new FontFamily($"{monoFamily}, Cascadia Mono, Consolas, Courier New");
    }

    public static bool TryParseColor(string hex, out Color color)
    {
        color = default;
        try
        {
            var trimmed = hex.Trim();
            if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
            if (ColorConverter.ConvertFromString(trimmed) is Color c)
            {
                color = c;
                return true;
            }
        }
        catch { }
        return false;
    }

    private static Color AdjustBrightness(Color c, double factor)
    {
        byte r = (byte)Math.Clamp((int)Math.Round(c.R * factor), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(c.G * factor), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(c.B * factor), 0, 255);
        return Color.FromArgb(255, r, g, b);
    }

    private static Color GetContrastForeground(Color bg)
    {
        double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return luminance > 0.62 ? Color.FromRgb(20, 20, 24) : Colors.White;
    }

    public static void ApplyWindowTitleBarTheme(Window window, bool? isDarkOverride = null)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Dark title bar: attribute 20 on Windows 10 20H1+ (build 18985+), attribute 19 on Windows 10 1809–1909 (build 17763+)
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                int darkAttr = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985)
                    ? DwmwaUseImmersiveDarkMode
                    : DwmwaUseImmersiveDarkModeBefore20H1;
                int darkValue = (isDarkOverride ?? IsDarkThemeActive) ? 1 : 0;
                _ = DwmSetWindowAttribute(hwnd, darkAttr, ref darkValue, sizeof(int));
            }

            // Rounded window corners: Windows 11+ (build 22000+) only — safely skipped on Windows 10
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                int cornerPref = DwmwcpRound;
                _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
            }
        }
        catch { }
    }
}
