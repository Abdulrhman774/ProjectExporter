using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ProjectExporter.Models;
using ProjectExporter.Services;

namespace ProjectExporter.Views;

public partial class CalibrationWindow : Window
{
    private readonly TargetProfile _profile;
    private readonly ProfileReadingMode _readingMode;
    private readonly IReadOnlyList<ExportManifestEntry> _lastManifest;
    private readonly IReadOnlyList<CreatedOutputFile> _lastCreatedOutputs;
    private readonly int _lastExportLines;
    private readonly int _lastExportChars;
    private readonly int _lastExportTokens;
    private readonly string _outputDirectory;

    private CalibrationRecord? _parsedRealRecord;
    private CalibrationRecord? _parsedBannerRecord;
    private CalibrationRecord? _parsedTestRecord;
    private ReadingTestFileInfo? _generatedTest;
    private readonly List<(CheckBox Box, CreatedOutputFile File)> _bannerFileBoxes = [];

    public CalibrationRecord? AppliedRecord { get; private set; }
    public bool ApplySafeFactor { get; private set; }

    public CalibrationWindow(
        TargetProfile profile,
        ProfileReadingMode readingMode,
        IReadOnlyList<ExportManifestEntry> lastManifest,
        IReadOnlyList<CreatedOutputFile> lastCreatedOutputs,
        int lastExportLines,
        int lastExportChars,
        int lastExportTokens,
        string outputDirectory)
    {
        InitializeComponent();
        _profile = profile;
        _readingMode = readingMode;
        _lastManifest = lastManifest;
        _lastCreatedOutputs = lastCreatedOutputs;
        _lastExportLines = lastExportLines;
        _lastExportChars = lastExportChars;
        _lastExportTokens = lastExportTokens;
        _outputDirectory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Defaults.GetDefaultExportFilesDirectory()
            : outputDirectory;

        HeaderTitle.Text = $"Calibrate: {profile.Name}";
        HeaderSubtitle.Text = $"Reading mode: {readingMode} · Current status: {profile.LimitsStatusBadge}";

        LastExportInfoText.Text = lastManifest.Count > 0
            ? $"Last export manifest loaded: {lastManifest.Count} file entries, {_lastExportLines:N0} lines, ~{_lastExportTokens:N0} tokens, {_lastExportChars / 1024.0:0.0} KB."
            : "No export manifest from this session yet. You can still paste a bare line number (e.g. '8814') or run an export first to match file paths.";

        PopulateBannerFiles();
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBarTheme(this);
    }

    private void PopulateBannerFiles()
    {
        BannerFilesPanel.Children.Clear();
        _bannerFileBoxes.Clear();

        if (_lastCreatedOutputs.Count == 0)
        {
            BannerFilesPanel.Children.Add(new TextBlock
            {
                Text = "No output files from this session yet. Run an export first so your output files appear here.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            });
            return;
        }

        foreach (var cf in _lastCreatedOutputs)
        {
            var cb = new CheckBox
            {
                Content = $"{Path.GetFileName(cf.FilePath)}  ({cf.SizeKb:0.0} KB, {cf.LineCount:N0} lines, ~{cf.EstimatedTokens:N0} tok)",
                IsChecked = true,
                Margin = new Thickness(0, 2, 0, 2)
            };
            _bannerFileBoxes.Add((cb, cf));
            BannerFilesPanel.Children.Add(cb);
        }
    }

    private void CalculateBannerPercent_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(BannerPercentBox.Text?.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
        {
            BannerResultCard.Visibility = Visibility.Visible;
            BannerResultMessage.Text = "Enter a valid percentage number (e.g. 6 or 42.5).";
            BannerResultSafePreview.Text = string.Empty;
            ApplyBannerSafeBtn.IsEnabled = false;
            return;
        }

        var selected = _bannerFileBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.File).ToList();
        var result = CalibrationService.ParseBannerPercentage(pct, selected, _readingMode);

        BannerResultCard.Visibility = Visibility.Visible;
        BannerResultMessage.Text = result.Message;

        if (result.Success && result.Record is not null)
        {
            _parsedBannerRecord = result.Record;
            ApplyBannerSafeBtn.IsEnabled = true;
            double safeKb = Math.Round(result.Record.MeasuredChars * 0.8 / 1024.0, 1);
            int safeTok = Math.Max(500, (int)Math.Floor(result.Record.MeasuredTokens * 0.8));
            BannerResultSafePreview.Text = $"Safe chat cap (× 0.8): {safeKb:0.0} KB/chat · ~{safeTok:N0} tok/chat (also updates per-file limits).";
        }
        else
        {
            _parsedBannerRecord = null;
            ApplyBannerSafeBtn.IsEnabled = false;
            BannerResultSafePreview.Text = string.Empty;
        }
    }

    private void ApplyBannerSafe_Click(object sender, RoutedEventArgs e)
    {
        if (_parsedBannerRecord is null) return;
        AppliedRecord = _parsedBannerRecord;
        ApplySafeFactor = true;
        DialogResult = true;
        Close();
    }

    private void ParseRealExport_Click(object sender, RoutedEventArgs e)
    {
        var result = CalibrationService.ParseRealExportReply(
            RealExportReplyBox.Text,
            _lastManifest,
            _lastExportLines,
            _lastExportChars,
            _lastExportTokens,
            _readingMode);

        RealResultCard.Visibility = Visibility.Visible;
        RealResultMessage.Text = result.Message;

        if (result.Success && result.Record is not null)
        {
            _parsedRealRecord = result.Record;
            ApplyRealSafeBtn.IsEnabled = true;
            RealResultSafePreview.Text = FormatSafePreview(result.Record);
        }
        else
        {
            _parsedRealRecord = null;
            ApplyRealSafeBtn.IsEnabled = false;
            RealResultSafePreview.Text = string.Empty;
        }
    }

    private void ApplyRealSafe_Click(object sender, RoutedEventArgs e)
    {
        if (_parsedRealRecord is null) return;
        AppliedRecord = _parsedRealRecord;
        ApplySafeFactor = true;
        DialogResult = true;
        Close();
    }

    private void GenerateTestFile_Click(object sender, RoutedEventArgs e)
    {
        int lines = 2000;
        if (TestLengthCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int parsed))
        {
            lines = parsed;
        }

        try
        {
            var filePath = Path.Combine(_outputDirectory, $"ReadingTest_{lines}lines.txt");
            _generatedTest = CalibrationService.GenerateReadingTestFile(filePath, lines);

            try { Clipboard.SetText(_generatedTest.Prompt); } catch { /* clipboard may be busy */ }

            GeneratedTestCard.Visibility = Visibility.Visible;
            GeneratedFilePathText.Text = $"Created: {_generatedTest.FilePath} ({_generatedTest.TotalLines:N0} lines, ~{_generatedTest.TotalTokens:N0} tokens, {_generatedTest.TotalChars / 1024.0:0.0} KB)";
            GeneratedPromptText.Text = $"Prompt copied to clipboard: \"{_generatedTest.Prompt}\"";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not generate reading test file: {ex.Message}", "Calibration", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ParseReadingTest_Click(object sender, RoutedEventArgs e)
    {
        int totalLines = _generatedTest?.TotalLines ?? GetSelectedTestLines();
        int totalChars = _generatedTest?.TotalChars ?? totalLines * 72;
        int totalTokens = _generatedTest?.TotalTokens ?? totalChars / 4;

        var result = CalibrationService.ParseReadingTestReply(
            ReadingTestReplyBox.Text,
            totalLines,
            totalChars,
            totalTokens,
            _readingMode);

        TestResultCard.Visibility = Visibility.Visible;
        TestResultMessage.Text = result.Message;

        if (result.Success && result.Record is not null)
        {
            _parsedTestRecord = result.Record;
            ApplyTestSafeBtn.IsEnabled = true;
            TestResultSafePreview.Text = FormatSafePreview(result.Record);
        }
        else
        {
            _parsedTestRecord = null;
            ApplyTestSafeBtn.IsEnabled = false;
            TestResultSafePreview.Text = string.Empty;
        }
    }

    private void ApplyTestSafe_Click(object sender, RoutedEventArgs e)
    {
        if (_parsedTestRecord is null) return;
        AppliedRecord = _parsedTestRecord;
        ApplySafeFactor = true;
        DialogResult = true;
        Close();
    }

    private int GetSelectedTestLines()
    {
        if (TestLengthCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int parsed))
            return parsed;
        return 2000;
    }

    private static string FormatSafePreview(CalibrationRecord rec)
    {
        int safeLines = Math.Max(50, (int)Math.Floor(rec.MeasuredLines * 0.8));
        int safeTokens = Math.Max(500, (int)Math.Floor(rec.MeasuredTokens * 0.8));
        double safeKb = Math.Round(rec.MeasuredChars * 0.8 / 1024.0, 1);
        return $"Safe limits (× 0.8): {safeLines:N0} lines · ~{safeTokens:N0} tokens · {safeKb:0.0} KB ({Math.Round(safeKb / 1024.0, 3):0.###} MB).";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
