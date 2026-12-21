using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProjectExporter;
using ProjectExporter.Converters;
using ProjectExporter.Models;
using ProjectExporter.Services;
using ProjectExporter.ViewModels;
using ProjectExporter.Views;

namespace ProjectExporter.UiTests;

internal static class Program
{
    // Tightened allowlist (v1.1.0). Multi-word brand/technical PHRASES are stripped first, so generic English
    // words (Project, Code, Plus, Pro, Visual, Studio, Raw, Pack, Text, Default, Dark, Light, ...) are NOT allowed on their own.
    private static readonly string[] AllowedPhrases =
    [
        "Project Exporter", "Raw Pack", "VS Code", "Visual Studio", "Plus / Go", "Pro / Enterprise", ".git/info/exclude",
        "Lock Files", "ASP.NET", ".NET", "**/generated/**"
    ];

    // Single tokens: proper nouns, file/folder/identifier literals, approved technical terms.
    private static readonly HashSet<string> ArabicLatinAllowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        // Brand & publisher & URLs
        "ProjectExporter", "ByteCore", "Windows", "Abdulrhman774", "GitHub", "https", "com",
        // User-approved technical terms kept in English
        "Glob", "gitignore", "Git", "Markdown", "XML", "JSON", "Tokens", "Token", "Unicode", "WPF", "English",
        // AI model / product names
        "Claude", "ChatGPT", "Gemini", "DeepSeek", "Manus",
        // Tech stack proper nouns
        "Angular", "Node", "Python", "Docker", "Dockerfile", "Java", "JVM", "Gradle", "Maven", "Rust", "PHP", "Composer", "PHPUnit", "IDE", "SVG",
        "JetBrains", "Eclipse", "Vim", "Sublime", "Cargo",
        // Folder/file/identifier literals quoted inside Arabic sentences (identifiers, not prose)
        "vscode", "vendor", "rlib", "rmeta", "pyvenv", "pom", "tsconfig", "pyproject", "requirements", "Thumbs", "desktop", "ini", "MACOSX", "Store",
        "profiles", "packs", "locales", "MANIFEST", "TASK", "TREE", "END", "EXPORT", "MARKER", "HEAD",
        "zip", "json", "txt", "exe", "src", "wwwroot", "lib", "bin", "build", "dist", "target", "venv", "logs", "volumes", "packages",
        "toml", "mod", "sum", "mvn", "compose", "dockerignore", "cfg", "html", "scss", "min", "lock", "map",
        "UTF", "BOM", "SHA", "PATH", "AST", "Ctrl", "Esc", "RTL", "LTR"
    };

    private static readonly Regex LatinWordRegex = new(@"[A-Za-z]{3,}", RegexOptions.Compiled);

    [STAThread]
    private static int Main()
    {
        var outDir = Path.Combine(Path.GetTempPath(), "PE_UiTests_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        Directory.CreateDirectory(outDir);
        Console.WriteLine($"[UiTests] Rendering WPF windows to temp folder outside repo: {outDir}");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProjectExporter;component/Themes/BurgundyTheme.xaml") });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ProjectExporter;component/Themes/Styles.xaml") });
        app.Resources.Add("BoolToVis", new BoolToVisibilityConverter());
        app.Resources.Add("InvBoolToVis", new BoolToVisibilityConverter { Invert = true });
        app.Resources.Add("InvBool", new InverseBoolConverter());
        app.Resources.Add("IntEquals", new IntEqualsConverter());
        app.Resources.Add("HasContentToVis", new NullOrEmptyToVisibilityConverter());
        app.Resources.Add("EmptyToVis", new NullOrEmptyToVisibilityConverter { Invert = true });
        app.Resources.Add("LogLevelToBrush", new LogLevelToBrushConverter());
        app.Resources.Add("EnumDisplay", new EnumDisplayConverter());
        const string templateXaml =
            @"<DataTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
                            xmlns:loc=""clr-namespace:ProjectExporter.Services;assembly=ProjectExporter"">
                <TextBlock TextWrapping=""NoWrap"" TextTrimming=""CharacterEllipsis"">
                    <TextBlock.Text>
                        <MultiBinding Converter=""{StaticResource EnumDisplay}"">
                            <Binding />
                            <Binding Source=""{x:Static loc:LocalizationService.Instance}"" Path=""CurrentLanguage"" />
                        </MultiBinding>
                    </TextBlock.Text>
                </TextBlock>
              </DataTemplate>";
        app.Resources.Add("LocalizedEnumItemTemplate", XamlReader.Parse(templateXaml));
        ThemeService.ApplyTypography(TextSizePreset.Medium, "Segoe UI Variable Text", "Cascadia Code", 13.0);

        int rendered = 0;
        int layoutWarnings = 0;
        var arabicOffenders = new List<string>();
        var pseudoOffenders = new List<string>();

        var modes = new (string Label, UiLanguage Lang, bool Pseudo)[]
        {
            ("en", UiLanguage.English, false),
            ("ar", UiLanguage.Arabic, false),
            ("pseudo", UiLanguage.English, true)
        };
        double[] scales = [100.0, 150.0];

        try
        {
            // BiDi directional isolate verification
            VerifyBiDiRules();

            // Isolate settings directory so UiTests NEVER touches real %APPDATA%\ProjectExporter
            var fakeDataDir = Path.Combine(outDir, "data");
            Directory.CreateDirectory(fakeDataDir);
            Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", fakeDataDir);

            var mainWin = PrepareOffscreen(new MainWindow());
            var vm = (MainViewModel)mainWin.DataContext;

            foreach (var (label, lang, pseudo) in modes)
            {
                LocalizationService.Instance.PseudoLocalizationMode = pseudo;
                LocalizationService.Instance.CurrentLanguage = lang;
                var expectedDir = lang == UiLanguage.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

                foreach (var scale in scales)
                {
                    vm.SelectedUiLanguage = lang;
                    vm.UiScalePercent = scale;
                    mainWin.FlowDirection = expectedDir;
                    ExpandAllExpanders(mainWin);
                    PumpDispatcher();

                    var tabs = new (int Index, string Name, bool FullHeight)[]
                    {
                        (0, "Main_Files_Full", true),
                        (1, "Main_Structure_Full", true),
                        (2, "Main_ExportAll_Full", true),
                        (3, "Main_History", false),
                        (4, "Main_Settings_Full", true)
                    };

                    foreach (var (tabIdx, tabName, fullHeight) in tabs)
                    {
                        vm.SelectedTabIndex = tabIdx;
                        ExpandAllExpanders(mainWin);
                        var png = Path.Combine(outDir, $"{tabName}_{label}_{scale:0}.png");
                        var (w, h, issues) = RenderWindow(mainWin, 1280, fullHeight ? 2400 : 860, png, fullHeight);
                        rendered++;
                        if (w <= 0 || h <= 0) throw new Exception($"Failed to render {png}");

                        if (mainWin.FlowDirection != expectedDir)
                            throw new Exception($"FlowDirection mismatch on MainWindow ({label}): expected {expectedDir}");
                        if (mainWin.FindName("LogListBox") is ListBox logBox && logBox.FlowDirection != FlowDirection.LeftToRight)
                            throw new Exception("LogListBox must always remain FlowDirection.LeftToRight in RTL mode!");

                        if (issues > 0) layoutWarnings += issues;

                        // Runtime literal scan at 100% scale on Arabic and Pseudo-loc
                        if (Math.Abs(scale - 100.0) < 0.1)
                        {
                            if (lang == UiLanguage.Arabic && !pseudo)
                            {
                                int scanned = CollectArabicLiteralOffenders(mainWin, tabName, arabicOffenders);
                                if (tabIdx == 0 && scanned < 40)
                                    throw new Exception($"Visual tree scan on {tabName} only found {scanned} strings — expected >= 40!");
                            }
                            else if (pseudo)
                                CollectPseudoMissingOffenders(mainWin, tabName, pseudoOffenders);
                        }
                    }
                }

                // Secondary windows at 100%
                var about = PrepareOffscreen(new AboutWindow { FlowDirection = expectedDir });
                RenderWindow(about, 440, 440, Path.Combine(outDir, $"About_{label}.png"), false);
                if (lang == UiLanguage.Arabic && !pseudo) CollectArabicLiteralOffenders(about, "AboutWindow", arabicOffenders);
                about.Close();
                rendered++;

                var presetDlg = PrepareOffscreen(new PresetNameDialog("Sample") { FlowDirection = expectedDir });
                RenderWindow(presetDlg, 420, 250, Path.Combine(outDir, $"PresetDlg_{label}.png"), false);
                if (lang == UiLanguage.Arabic && !pseudo) CollectArabicLiteralOffenders(presetDlg, "PresetNameDialog", arabicOffenders);
                presetDlg.Close();
                rendered++;

                var pickWin = PrepareOffscreen(new PickFilesWindow([], new Dictionary<string, List<string>>(), _ => { }, _ => { }) { FlowDirection = expectedDir });
                RenderWindow(pickWin, 780, 620, Path.Combine(outDir, $"PickFiles_{label}.png"), false);
                if (lang == UiLanguage.Arabic && !pseudo) CollectArabicLiteralOffenders(pickWin, "PickFilesWindow", arabicOffenders);
                pickWin.Close();
                rendered++;

                var calibWin = PrepareOffscreen(new CalibrationWindow(
                    TargetProfileService.CreateBuiltInProfiles()[0],
                    ProfileReadingMode.InlineContext, [], [], 1000, 40000, 10000, Path.GetTempPath())
                { FlowDirection = expectedDir });
                RenderWindow(calibWin, 700, 600, Path.Combine(outDir, $"Calibration_{label}.png"), false);
                if (lang == UiLanguage.Arabic && !pseudo) CollectArabicLiteralOffenders(calibWin, "CalibrationWindow", arabicOffenders);
                calibWin.Close();
                rendered++;
            }

            mainWin.Close();

            if (arabicOffenders.Count > 0)
            {
                Console.Error.WriteLine($"[FAIL] Runtime Arabic literal check found {arabicOffenders.Count} untranslated offender(s):");
                foreach (var o in arabicOffenders.Distinct().Take(60))
                    Console.Error.WriteLine($"   - {o}");
                return 1;
            }

            Console.WriteLine($"[PASS] Runtime Arabic literal scan: 0 untranslated offenders across ALL expanded tabs & dialogs.");
            Console.WriteLine($"[UiTests] Allowed phrases: {string.Join(" | ", AllowedPhrases)}");
            Console.WriteLine($"[UiTests] Allowed tokens ({ArabicLatinAllowlist.Count}): {string.Join(", ", ArabicLatinAllowlist.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))}");
            Console.WriteLine($"[PASS] BiDi directional isolate & punctuation order checks passed.");
            Console.WriteLine($"[PASS] UiTests rendered {rendered} full-height PNGs across en/ar/pseudo at 100%/150% scale (RTL + LTR log verified; layout warnings: {layoutWarnings}).");
            Console.WriteLine($"[UiTests] PNGs saved outside repo at: {outDir}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FAIL] UiTests error: {ex}");
            return 1;
        }
        finally
        {
            LocalizationService.Instance.PseudoLocalizationMode = false;
            LocalizationService.Instance.CurrentLanguage = UiLanguage.English;
        }
    }

    private static void VerifyBiDiRules()
    {
        var loc = LocalizationService.Instance;
        loc.CurrentLanguage = UiLanguage.Arabic;

        // 1. IsolateLtr wraps embedded LTR paths/fragments in Unicode LRI (\u2066) and PDI (\u2069)
        var isolated = loc.IsolateLtr(@"C:\src\MyApp\Program.cs");
        if (!isolated.StartsWith('\u2066') || !isolated.EndsWith('\u2069'))
            throw new Exception("IsolateLtr must wrap LTR fragments in U+2066...U+2069.");

        // 2. Ellipsis and parentheses in Arabic keys remain properly ordered (no leading punctuation flip)
        var calib = loc["btn.calibrate"];
        if (calib.StartsWith("...", StringComparison.Ordinal))
            throw new Exception($"Arabic btn.calibrate has malformed leading ellipsis: {calib}");

        var cleanup = loc["files.cleanup_header"];
        if (!cleanup.Contains('(') || !cleanup.Contains(')'))
            throw new Exception($"Arabic files.cleanup_header missing balanced parentheses: {cleanup}");
    }

    private static void ExpandAllExpanders(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur is Expander exp) exp.IsExpanded = true;
            foreach (var child in LogicalTreeHelper.GetChildren(cur))
                if (child is DependencyObject d) stack.Push(d);
        }
    }

    private static T PrepareOffscreen<T>(T win) where T : Window
    {
        win.WindowState = WindowState.Normal;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -32000;
        win.Top = -32000;
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.Show();
        PumpDispatcher();
        return win;
    }

    private static void PumpDispatcher()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new System.Windows.Threading.DispatcherOperationCallback(_ => { frame.Continue = false; return null; }),
            null);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static (int Width, int Height, int LayoutWarnings) RenderWindow(Window win, double width, double height, string pngPath, bool measureFullScroll)
    {
        win.Width = width;
        win.Height = height;
        win.UpdateLayout();
        PumpDispatcher();

        if (measureFullScroll)
        {
            double maxNeeded = height;
            foreach (var sv in FindVisualChildren<ScrollViewer>(win))
            {
                if (sv.Visibility == Visibility.Visible && sv.ExtentHeight > 0)
                    maxNeeded = Math.Max(maxNeeded, Math.Min(4200, sv.ExtentHeight + 360));
            }
            if (maxNeeded > height)
            {
                height = maxNeeded;
                win.Height = height;
                win.UpdateLayout();
                PumpDispatcher();
            }
        }

        var target = win.Content as FrameworkElement ?? (FrameworkElement)win;
        int issues = CheckVisualTreeBounds(target);
        int pw = Math.Max(1, (int)Math.Ceiling(target.ActualWidth > 0 ? target.ActualWidth : width));
        int ph = Math.Max(1, (int)Math.Ceiling(target.ActualHeight > 0 ? target.ActualHeight : height));
        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);

        // Render background + target directly (avoids VisualBrush horizontal mirror in RTL!)
        var bgVisual = new DrawingVisual();
        using (var dc = bgVisual.RenderOpen())
            dc.DrawRectangle(win.Background ?? Brushes.Black, null, new Rect(0, 0, pw, ph));
        rtb.Render(bgVisual);
        rtb.Render(target);

        // Verify the rendered image is NOT solid black
        var pixels = new byte[pw * 4];
        rtb.CopyPixels(new Int32Rect(0, Math.Min(80, ph - 1), pw, 1), pixels, pw * 4, 0);
        bool hasNonBlack = false;
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i] > 5 || pixels[i + 1] > 5 || pixels[i + 2] > 5) { hasNonBlack = true; break; }
        if (!hasNonBlack)
            throw new Exception($"Rendered PNG {Path.GetFileName(pngPath)} appears completely black!");

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(pngPath))
            encoder.Save(fs);

        // Also render full scrollable content height if a visible ScrollViewer extends beyond the viewport
        if (measureFullScroll)
        {
            var sv = FindVisualChildren<ScrollViewer>(target)
                .FirstOrDefault(s => s.Visibility == Visibility.Visible && s.ExtentHeight > s.ViewportHeight + 100 && s.Content is FrameworkElement);
            if (sv?.Content is FrameworkElement inner && inner.ActualWidth > 100)
            {
                int sw = Math.Max(1, (int)Math.Ceiling(inner.ActualWidth));
                int sh = Math.Min(4500, Math.Max(1, (int)Math.Ceiling(inner.ActualHeight)));
                if (sh > 200)
                {
                    var fullRtb = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32);
                    var bg2 = new DrawingVisual();
                    using (var dc = bg2.RenderOpen())
                        dc.DrawRectangle(win.Background ?? Brushes.Black, null, new Rect(0, 0, sw, sh));
                    fullRtb.Render(bg2);
                    fullRtb.Render(inner);
                    var fullEnc = new PngBitmapEncoder();
                    fullEnc.Frames.Add(BitmapFrame.Create(fullRtb));
                    var scrollPng = Path.Combine(Path.GetDirectoryName(pngPath)!, Path.GetFileNameWithoutExtension(pngPath) + "_ScrollBody.png");
                    using var fs2 = File.Create(scrollPng);
                    fullEnc.Save(fs2);
                }
            }
        }
        return (pw, ph, issues);
    }

    private static int CollectArabicLiteralOffenders(DependencyObject root, string scope, List<string> offenders)
    {
        int stringsChecked = 0;
        var visited = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (!visited.Add(cur)) continue;

            // Skip collapsed/hidden subtrees (e.g., inactive tabs) and explicit LTR code/log panels
            if (cur is UIElement uie && uie.Visibility != Visibility.Visible) continue;
            if (cur is FrameworkElement feSkip && feSkip.Name is "LogListBox" or "QuickExtensionCombo") continue;
            // Font family pickers show OS font names (e.g. "Segoe UI Variable Text") which are not translatable
            if (cur is ComboBox fontBox && (ThemeService.UiFontChoices.Contains(fontBox.SelectedItem as string ?? "") || ThemeService.MonoFontChoices.Contains(fontBox.SelectedItem as string ?? ""))) continue;

            // Check TextBlock
            if (cur is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text))
            {
                if (!IsInsideChipList(tb))
                {
                    stringsChecked++;
                    CheckStringForLatinOffenders(tb.Text, $"{scope}/TextBlock", offenders);
                }
            }

            // Check HeaderedContentControl (Expander, GroupBox, TabItem)
            if (cur is HeaderedContentControl hcc && hcc.Header is string hs && !string.IsNullOrWhiteSpace(hs))
            {
                stringsChecked++;
                CheckStringForLatinOffenders(hs, $"{scope}/{cur.GetType().Name}.Header", offenders);
            }

            // Check ContentControl (Button, CheckBox, RadioButton, Label)
            if (cur is ContentControl cc && cc.Content is string cs && !string.IsNullOrWhiteSpace(cs))
            {
                stringsChecked++;
                CheckStringForLatinOffenders(cs, $"{scope}/{cur.GetType().Name}.Content", offenders);
            }

            // Check DataGrid column headers
            if (cur is DataGrid dg)
            {
                foreach (var col in dg.Columns)
                    if (col.Header is string ch && !string.IsNullOrWhiteSpace(ch))
                    {
                        stringsChecked++;
                        CheckStringForLatinOffenders(ch, $"{scope}/DataGridColumn", offenders);
                    }
            }

            // Check ComboBox items (especially enum display names!)
            if (cur is ComboBox combo && combo.ItemsSource is not null)
            {
                foreach (var item in combo.ItemsSource)
                {
                    if (item is null) continue;
                    string? displayed = item switch
                    {
                        Enum ev => EnumDisplayConverter.GetLocalizedEnumDisplay(ev),
                        TargetProfile tp => tp.DisplayName,
                        TokenBudgetPreset tbp => tbp.Label,
                        _ => null
                    };
                    if (!string.IsNullOrWhiteSpace(displayed))
                    {
                        stringsChecked++;
                        CheckStringForLatinOffenders(displayed, $"{scope}/ComboBoxItem({item.GetType().Name})", offenders);
                    }
                }
            }

            // Check ToolTip string
            if (cur is FrameworkElement fe && fe.ToolTip is string tip && !string.IsNullOrWhiteSpace(tip))
            {
                stringsChecked++;
                CheckStringForLatinOffenders(tip, $"{scope}/{cur.GetType().Name}.ToolTip", offenders);
            }

            int count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                stack.Push(VisualTreeHelper.GetChild(cur, i));
        }
        return stringsChecked;
    }

    private static void CollectPseudoMissingOffenders(DependencyObject root, string scope, List<string> offenders)
    {
        // Sanity check that pseudo-localization wraps localized strings in brackets
        foreach (var tb in FindVisualChildren<TextBlock>(root))
        {
            if (tb.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(tb.Text))
            {
                if (tb.Text.Contains('[') && tb.Text.Contains(']')) return;
            }
        }
        offenders.Add($"{scope}: No pseudo-localized bracketed strings found!");
    }

    private static bool IsInsideChipList(DependencyObject d)
    {
        var p = VisualTreeHelper.GetParent(d);
        while (p is not null)
        {
            if (p is Controls.ChipInputControl) return true;
            if (p is ListBox lb && lb.Name == "LogListBox") return true;
            p = VisualTreeHelper.GetParent(p);
        }
        return false;
    }

    private static void CheckStringForLatinOffenders(string text, string source, List<string> offenders)
    {
        // Skip strings that look like pure drive-letter file paths
        if (Regex.IsMatch(text.Trim(), @"^[A-Za-z]:\\")) return;

        // Strip isolated LTR fragments (e.g. embedded Windows file paths wrapped in U+2066...U+2069)
        var withoutIsolated = Regex.Replace(text, "\u2066[^\u2069]*\u2069", string.Empty);
        foreach (var phrase in AllowedPhrases)
            withoutIsolated = withoutIsolated.Replace(phrase, " ", StringComparison.OrdinalIgnoreCase);

        // Skip literal pattern lines inside pack tooltips (keep scanning the Arabic description line!)
        var lines = withoutIsolated.Split('\n');
        var filteredText = string.Join("\n", lines.Where(l =>
            !l.StartsWith("المجلدات:", StringComparison.Ordinal) &&
            !l.StartsWith("عند جذر المشروع", StringComparison.Ordinal) &&
            !l.StartsWith("الملفات:", StringComparison.Ordinal) &&
            !l.StartsWith("يُكتشف عبر:", StringComparison.Ordinal)));

        foreach (Match m in LatinWordRegex.Matches(filteredText))
        {
            var word = m.Value;
            if (!ArabicLatinAllowlist.Contains(word))
            {
                offenders.Add($"{source}: word '{word}' in \"{text.Trim()}\"");
                break; // One report per control string is enough
            }
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur is T match) yield return match;
            int count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                stack.Push(VisualTreeHelper.GetChild(cur, i));
        }
    }

    private static int CheckVisualTreeBounds(DependencyObject root)
    {
        int issues = 0;
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (cur is FrameworkElement fe && fe.Visibility == Visibility.Visible && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                if (fe is Button btn && btn.ActualWidth < 8) issues++;
            }
            int count = VisualTreeHelper.GetChildrenCount(cur);
            for (int i = 0; i < count; i++)
                stack.Push(VisualTreeHelper.GetChild(cur, i));
        }
        return issues;
    }
}
