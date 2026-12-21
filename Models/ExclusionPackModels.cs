namespace ProjectExporter.Models;

public sealed class ExclusionPackDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool SuggestOnly { get; set; }
    public List<string> Markers { get; set; } = [];
    public List<string> AlsoSuggestPackIds { get; set; } = [];
    public List<string> Directories { get; set; } = [];
    public List<string> AnchoredOnly { get; set; } = [];
    public List<string> Files { get; set; } = [];
    public List<ExclusionPackDefinition> Subpacks { get; set; } = [];

    public string FormatTooltip()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Description)) parts.Add(Description);
        if (Directories.Count > 0) parts.Add($"Dirs: {string.Join(", ", Directories)}");
        if (AnchoredOnly.Count > 0) parts.Add($"Root-anchored (marker-confirmed): {string.Join(", ", AnchoredOnly)}");
        if (Files.Count > 0) parts.Add($"Files: {string.Join(", ", Files)}");
        if (Markers.Count > 0) parts.Add($"Detected by: {string.Join(", ", Markers)}");
        return string.Join("\n", parts);
    }
}

public sealed record PackDetectionSuggestion(
    string PackId,
    string PackName,
    string MatchedMarker,
    string RootPath,
    bool IsSuggestOnly);

public sealed record PackPreviewImpact(
    string PackId,
    string PackName,
    int MatchedFileCount,
    long MatchedBytes)
{
    public string SummaryText => MatchedFileCount == 0
        ? $"{PackName}: would exclude 0 additional files."
        : $"{PackName}: would exclude {MatchedFileCount:N0} file(s) ({MatchedBytes / 1024.0:0.0} KB).";
}
