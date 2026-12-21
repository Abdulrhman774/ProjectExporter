using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Pure-C# localization engine with bundled locales/en.json &amp; locales/ar.json,
/// optional user overrides in %APPDATA%\ProjectExporter\locales\ (with .bak fallback),
/// Arabic CLDR plural rules, Unicode LTR isolates (LRI/PDI), Arabic-Indic UI digit formatting,
/// and pseudo-localization mode for layout testing.
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private Dictionary<string, string> _en = new(StringComparer.Ordinal);
    private Dictionary<string, string> _ar = new(StringComparer.Ordinal);
    private UiLanguage _currentLanguage = UiLanguage.English;
    private DigitStyle _digitStyle = DigitStyle.Western;
    private bool _pseudoLocalizationMode;
    private readonly string _userLocalesDir;

    public string? LastLoadWarning { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    public LocalizationService(string? customUserLocalesDir = null)
    {
        _userLocalesDir = string.IsNullOrWhiteSpace(customUserLocalesDir)
            ? Path.Combine(Defaults.GetAppDataDirectory(), "locales")
            : customUserLocalesDir;
        ReloadLocales();
    }

    public UiLanguage CurrentLanguage
    {
        get => _currentLanguage;
        set
        {
            if (_currentLanguage != value)
            {
                _currentLanguage = value;
                RaiseAllChanged();
            }
        }
    }

    public DigitStyle DigitStyle
    {
        get => _digitStyle;
        set
        {
            if (_digitStyle != value)
            {
                _digitStyle = value;
                RaiseAllChanged();
            }
        }
    }

    public bool PseudoLocalizationMode
    {
        get => _pseudoLocalizationMode;
        set
        {
            if (_pseudoLocalizationMode != value)
            {
                _pseudoLocalizationMode = value;
                RaiseAllChanged();
            }
        }
    }

    public bool IsRtl => CurrentLanguage == UiLanguage.Arabic;
    public string UserLocalesDirectory => _userLocalesDir;

    public IReadOnlyDictionary<string, string> EnglishStrings => _en;
    public IReadOnlyDictionary<string, string> ArabicStrings => _ar;

    public string this[string key] => Get(key);

    public void ReloadLocales()
    {
        LastLoadWarning = null;
        _en = LoadEmbeddedLocale("en.json");
        _ar = LoadEmbeddedLocale("ar.json");

        MergeUserOverride("en.json", _en);
        MergeUserOverride("ar.json", _ar);
        RaiseAllChanged();
    }

    public string Get(string key) => GetForLanguage(key, CurrentLanguage);

    public string GetForLanguage(string key, UiLanguage lang)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        var dict = lang == UiLanguage.Arabic ? _ar : _en;
        if (!dict.TryGetValue(key, out var val) || string.IsNullOrEmpty(val))
            _en.TryGetValue(key, out val);
        val ??= key;

        if (_pseudoLocalizationMode)
            val = PseudoLocalize(val);
        else if (lang == UiLanguage.Arabic && _digitStyle == DigitStyle.ArabicIndic)
            val = FormatDigits(val, DigitStyle.ArabicIndic);

        return val;
    }

    public string GetForOutputLanguage(string key, OutputLanguage outLang)
    {
        var dict = outLang == OutputLanguage.Arabic ? _ar : _en;
        if (!dict.TryGetValue(key, out var val) || string.IsNullOrEmpty(val))
            _en.TryGetValue(key, out val);
        return val ?? key;
    }

    public string Format(string key, params object[] args)
    {
        var template = GetForLanguage(key, CurrentLanguage);
        var formatted = SafeFormat(template, args);
        if (CurrentLanguage == UiLanguage.Arabic && _digitStyle == DigitStyle.ArabicIndic && !_pseudoLocalizationMode)
            formatted = FormatDigits(formatted, DigitStyle.ArabicIndic);
        return formatted;
    }

    public string FormatForOutput(string key, OutputLanguage outLang, params object[] args)
    {
        var template = GetForOutputLanguage(key, outLang);
        return SafeFormat(template, args);
    }

    /// <summary>
    /// CLDR Arabic plural selector: zero / one / two / few (3..10) / many (11..99) / other.
    /// </summary>
    public static string GetPluralCategory(int count, UiLanguage lang)
    {
        int n = Math.Abs(count);
        if (lang == UiLanguage.English)
            return n == 1 ? "one" : "other";

        if (n == 0) return "zero";
        if (n == 1) return "one";
        if (n == 2) return "two";
        int mod100 = n % 100;
        if (mod100 is >= 3 and <= 10) return "few";
        if (mod100 is >= 11 and <= 99) return "many";
        return "other";
    }

    public string FormatPlural(string baseKey, int count, UiLanguage? langOverride = null)
    {
        var lang = langOverride ?? CurrentLanguage;
        var cat = GetPluralCategory(count, lang);
        var fullKey = $"{baseKey}.{cat}";
        var template = GetForLanguage(fullKey, lang);
        var result = SafeFormat(template, count);
        if (lang == UiLanguage.Arabic && _digitStyle == DigitStyle.ArabicIndic && !_pseudoLocalizationMode)
            result = FormatDigits(result, DigitStyle.ArabicIndic);
        return result;
    }

    /// <summary>
    /// Wraps an LTR fragment (path, extension, number, identifier) with Unicode LRI/PDI isolates when in RTL mode.
    /// </summary>
    public string IsolateLtr(string fragment)
    {
        if (string.IsNullOrEmpty(fragment) || !IsRtl) return fragment;
        return $"\u2066{fragment}\u2069";
    }

    public string FormatDigitsOrPlain(string text) =>
        CurrentLanguage == UiLanguage.Arabic && _digitStyle == DigitStyle.ArabicIndic && !_pseudoLocalizationMode
            ? FormatDigits(text, DigitStyle.ArabicIndic)
            : text;

    public string FormatNumber(long value) => FormatDigitsOrPlain(value.ToString("N0"));

    /// <summary>
    /// Formats UI numbers with Western or Arabic-Indic digits. Never call on exported source code or paths.
    /// </summary>
    public static string FormatDigits(string text, DigitStyle style)
    {
        if (style != DigitStyle.ArabicIndic || string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(c is >= '0' and <= '9' ? (char)('\u0660' + (c - '0')) : c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Expands string length by ~35% inside brackets while keeping {0} format placeholders intact.
    /// </summary>
    public static string PseudoLocalize(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        int extra = Math.Max(4, (int)Math.Ceiling(input.Length * 0.35));
        var pad = new string('~', extra);
        return $"[{input} {pad}]";
    }

    public static HashSet<string> ExtractPlaceholders(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(text ?? string.Empty, @"\{(\d+)(?::[^}]*)?\}"))
            set.Add(m.Groups[1].Value);
        return set;
    }

    private static string SafeFormat(string template, params object[] args)
    {
        if (args.Length == 0) return template;
        try { return string.Format(template, args); }
        catch { return template; }
    }

    private static Dictionary<string, string> LoadEmbeddedLocale(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));

        if (resName is not null)
        {
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
                if (parsed is not null) return new Dictionary<string, string>(parsed, StringComparer.Ordinal);
            }
        }

        var diskPath = Path.Combine(AppContext.BaseDirectory, "locales", fileName);
        if (File.Exists(diskPath))
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(diskPath, Encoding.UTF8));
            if (parsed is not null) return new Dictionary<string, string>(parsed, StringComparer.Ordinal);
        }

        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private void MergeUserOverride(string fileName, Dictionary<string, string> target)
    {
        var path = Path.Combine(_userLocalesDir, fileName);
        if (!File.Exists(path)) return;
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8));
            if (parsed is null) throw new InvalidDataException("Locale file deserialized to null.");
            foreach (var (k, v) in parsed)
            {
                if (!string.IsNullOrWhiteSpace(k) && v is not null)
                    target[k] = v;
            }
        }
        catch (Exception ex)
        {
            var bak = path + ".bak";
            try { File.Copy(path, bak, overwrite: true); } catch { }
            LastLoadWarning = $"User locale {fileName} is invalid ({ex.Message}). Backed up to {fileName}.bak and fell back to built-in strings.";
            AppLogger.Write(LogLevel.Warning, LastLoadWarning);
        }
    }

    private void RaiseAllChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DigitStyle)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRtl)));
        LanguageChanged?.Invoke();
    }
}
