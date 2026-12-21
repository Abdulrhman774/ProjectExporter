using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ProjectExporter.Models;

public sealed record SecretFinding(string RuleName, string FilePath, bool IsFileNameMatch, int LineNumber = 0);

public sealed class ScannedFileItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public string FullPath { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public double SizeKb => Math.Round(SizeBytes / 1024.0, 1);
    public int LineCount { get; init; }
    public int EstimatedTokens { get; init; }
    public string EncodingName { get; init; } = "UTF-8";
    public string Sha256 { get; init; } = string.Empty;
    public DateTime LastModifiedUtc { get; init; }
    public bool IsSecretByName { get; init; }
    public bool IsMinifiedOrGenerated { get; init; }
    public bool IsDuplicate { get; init; }
    public List<SecretFinding> SecretFindings { get; init; } = [];
    public string Status { get; init; } = "OK";
    public string WarningTooltip { get; init; } = string.Empty;
    public bool IsSuspicious => !string.IsNullOrEmpty(WarningTooltip);

    private bool _isNewSinceLastPreview;
    public bool IsNewSinceLastPreview
    {
        get => _isNewSinceLastPreview;
        set
        {
            if (_isNewSinceLastPreview != value)
            {
                _isNewSinceLastPreview = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectionBadge));
            }
        }
    }

    private bool _isManuallyExcluded;
    public bool IsManuallyExcluded
    {
        get => _isManuallyExcluded;
        set
        {
            if (_isManuallyExcluded != value)
            {
                _isManuallyExcluded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectionBadge));
            }
        }
    }

    public string SelectionBadge =>
        IsNewSinceLastPreview ? "NEW" :
        IsManuallyExcluded ? "Excluded" :
        string.Empty;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record ExtensionStat(string Extension, int FileCount, long TotalBytes, long TotalTokens, double BarPercent)
{
    public double TotalKb => Math.Round(TotalBytes / 1024.0, 1);
}

public sealed record FileMetricRow(string RelativePath, long SizeBytes, int EstimatedTokens, int LineCount)
{
    public double SizeKb => Math.Round(SizeBytes / 1024.0, 1);
}

public sealed class ProjectInsights
{
    public IReadOnlyList<ExtensionStat> ExtensionBreakdown { get; init; } = [];
    public IReadOnlyList<FileMetricRow> TopLargestFiles { get; init; } = [];
    public IReadOnlyList<FileMetricRow> TopTokenHeavyFiles { get; init; } = [];
    public IReadOnlyList<string> DetectedFrameworks { get; init; } = [];
    public long TotalLinesOfCode { get; init; }
    public long TotalTokens { get; init; }
    public long TotalBytes { get; init; }
    public int TotalFiles { get; init; }
}

public sealed class ScanResult
{
    public bool Success { get; init; }
    public string? WarningOrError { get; init; }
    public List<ScannedFileItem> Files { get; init; } = [];
    public ProjectInsights Insights { get; init; } = new();
    public int SkippedBinary { get; init; }
    public int SkippedLarge { get; init; }
    public int SkippedLinks { get; init; }
    public int SkippedGitIgnore { get; init; }
    public int ExcludedByPacksCount { get; init; }
    public Dictionary<string, int> ExcludedByPackCounts { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int SkippedMinified { get; init; }
    public int SkippedDuplicates { get; init; }
    public int SkippedSecrets { get; init; }
    public int AccessDenied { get; init; }
    public int TotalSecretFindings { get; init; }
    public bool HasSensitiveFindings => TotalSecretFindings > 0;
}

public sealed class HistoryEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string ToolName { get; set; } = string.Empty;
    public List<string> Roots { get; set; } = [];
    public string PresetName { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public long TotalTokens { get; set; }
    public string OutputLocation { get; set; } = string.Empty;
    public ExportFilesSettings? FilesSnapshot { get; set; }
    public ExportStructureSettings? StructureSnapshot { get; set; }
    public Dictionary<int, bool> BatchGroupsSent { get; set; } = [];

    public string FormattedTimestamp => Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
    public string RootsDisplay => string.Join("; ", Roots);
}
