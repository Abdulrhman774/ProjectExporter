namespace ProjectExporter.Models;

public enum SelectionMode
{
    Exclusion,
    ExactList
}

/// <summary>
/// Per-root path-based selection state (relative paths, normalized with '/').
/// </summary>
public sealed class RootSelectionState
{
    public SelectionMode Mode { get; set; } = SelectionMode.Exclusion;
    public List<string> ExcludedRelativePaths { get; set; } = [];
    public List<string> IncludedRelativePaths { get; set; } = [];
    public List<string> ExactRelativePaths { get; set; } = [];
    public List<string> KnownRelativePaths { get; set; } = [];
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;

    public bool IsActive =>
        Mode == SelectionMode.ExactList ||
        ExcludedRelativePaths.Count > 0 ||
        IncludedRelativePaths.Count > 0;

    public RootSelectionState Clone() => new()
    {
        Mode = Mode,
        ExcludedRelativePaths = [.. ExcludedRelativePaths],
        IncludedRelativePaths = [.. IncludedRelativePaths],
        ExactRelativePaths = [.. ExactRelativePaths],
        KnownRelativePaths = [.. KnownRelativePaths],
        LastUpdatedUtc = LastUpdatedUtc
    };
}

/// <summary>
/// Portable JSON schema for --selection &lt;file.json&gt; and "Export selection.json".
/// Paths are relative to each source root.
/// </summary>
public sealed class SelectionFileDto
{
    public string Mode { get; set; } = "exclusion"; // "exclusion" | "exact"
    public List<string> Excluded { get; set; } = [];
    public List<string> Included { get; set; } = [];
    public List<string> Files { get; set; } = [];
}

public sealed class SelectionResolutionResult
{
    public List<ScannedFileItem> SelectedFiles { get; init; } = [];
    public int TotalScannedFiles { get; init; }
    public int ManualExclusionsApplied { get; init; }
    public int ManualInclusionsApplied { get; init; }
    public int NewFilesIncluded { get; init; }
    public int MissingFilesCount { get; init; }
    public List<string> MissingRelativePaths { get; init; } = [];
    public bool HasActiveSelection { get; init; }
    public SelectionMode EffectiveMode { get; init; } = SelectionMode.Exclusion;
}
