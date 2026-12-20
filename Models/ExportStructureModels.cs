using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ProjectExporter.Models;

public enum StructureOutputMode
{
    Tree,
    OutlineInTree,
    OutlineSeparateSection
}

public sealed record CodeOutlineMember(string Signature, int LineNumber, string? DocComment = null, int IndentLevel = 0);

public sealed record CodeOutlineResult(bool Supported, string Language, List<CodeOutlineMember> Members, int TruncatedCount = 0, string? Note = null);

public sealed class StructureTreeNode : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public bool IsExcludedSummary { get; init; }
    public bool IsAccessDenied { get; init; }
    public bool IsBinary { get; set; }
    public long SizeBytes { get; set; }
    public int LineCount { get; set; }
    public int EstimatedTokens { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public bool IsMinifiedOrGenerated { get; set; }
    public string GitMarker { get; set; } = string.Empty;
    public CodeOutlineResult? Outline { get; set; }

    // Aggregated totals for directories
    public int TotalFiles { get; set; }
    public long TotalBytes { get; set; }
    public long TotalTokens { get; set; }
    public bool HasGitChanges { get; set; }

    public StructureTreeNode? Parent { get; set; }
    public ObservableCollection<StructureTreeNode> Children { get; } = [];

    private bool? _isChecked = true;
    private bool _suppressPropagation;

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            OnPropertyChanged();

            if (!_suppressPropagation && value.HasValue)
            {
                foreach (var child in Children)
                    child.SetCheckedFromParent(value.Value);
            }

            if (!_suppressPropagation)
                Parent?.RecalculateCheckedFromChildren();
        }
    }

    private bool _isExpanded = true;
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; OnPropertyChanged(); } }
    }

    private bool _isVisible = true;
    public bool IsVisible
    {
        get => _isVisible;
        set { if (_isVisible != value) { _isVisible = value; OnPropertyChanged(); } }
    }

    public string DisplayName => IsDirectory ? Name + "/" : Name;

    public string MetricsBadge
    {
        get
        {
            if (IsDirectory)
            {
                if (TotalFiles == 0 && TotalBytes == 0) return string.Empty;
                return TotalTokens > 0
                    ? $"({TotalFiles} files, {FormatSize(TotalBytes)}, ~{FormatTokens(TotalTokens)} tok)"
                    : $"({TotalFiles} files, {FormatSize(TotalBytes)})";
            }
            if (SizeBytes == 0 && LineCount == 0 && EstimatedTokens == 0) return string.Empty;
            if (IsBinary) return $"({FormatSize(SizeBytes)})";
            var parts = new List<string> { FormatSize(SizeBytes) };
            if (LineCount > 0) parts.Add($"{LineCount:N0} lines");
            if (EstimatedTokens > 0) parts.Add($"~{FormatTokens(EstimatedTokens)} tok");
            return $"({string.Join(", ", parts)})";
        }
    }

    public void SetCheckedFromParent(bool value)
    {
        _suppressPropagation = true;
        try
        {
            _isChecked = value;
            OnPropertyChanged(nameof(IsChecked));
            foreach (var child in Children)
                child.SetCheckedFromParent(value);
        }
        finally
        {
            _suppressPropagation = false;
        }
    }

    public void RecalculateCheckedFromChildren()
    {
        if (Children.Count == 0) return;

        bool allTrue = true;
        bool allFalse = true;
        foreach (var child in Children)
        {
            if (child.IsChecked != true) allTrue = false;
            if (child.IsChecked != false) allFalse = false;
        }

        bool? next = allTrue ? true : allFalse ? false : null;
        if (_isChecked != next)
        {
            _suppressPropagation = true;
            try
            {
                _isChecked = next;
                OnPropertyChanged(nameof(IsChecked));
            }
            finally
            {
                _suppressPropagation = false;
            }
            Parent?.RecalculateCheckedFromChildren();
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }

    public static string FormatTokens(long tokens)
    {
        if (tokens >= 1_000_000) return $"{tokens / 1_000_000.0:0.0}M";
        if (tokens >= 1_000) return $"{tokens / 1_000.0:0.#}k";
        return tokens.ToString("N0");
    }

    private void OnPropertyChanged([CallerMemberName] string? prop = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
}

public sealed class ExportStructureOptions
{
    public IReadOnlyList<string> SourcePaths { get; init; } = [];
    public int? MaxDepth { get; init; }
    public IReadOnlyList<string> ExcludedDirectories { get; init; } = [];
    public IReadOnlyList<string> ExcludedFiles { get; init; } = [];
    public IReadOnlyList<string> IncludeGlobs { get; init; } = [];
    public bool RespectGitIgnore { get; init; } = true;
    public bool IncludeFiles { get; init; } = true;
    public string OutputFilePath { get; init; } = Defaults.GetDefaultStructureOutputFile();

    // Advanced options (all OFF by default so plain tree stays identical)
    public bool ShowSize { get; init; }
    public bool ShowLineCount { get; init; }
    public bool ShowTokens { get; init; }
    public TokenEstimatorKind TokenEstimatorKind { get; init; } = TokenEstimatorKind.Heuristic;
    public int MaxParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 8);

    // Git markers & filtering
    public bool ShowGitMarkers { get; init; }
    public bool ShowGitIgnored { get; init; }
    public GitFilterMode GitFilterMode { get; init; } = GitFilterMode.All;
    public string? GitSinceRef { get; init; }
    public int GitLastNCommits { get; init; } = 5;

    // Code Outline mode
    public StructureOutputMode OutputMode { get; init; } = StructureOutputMode.Tree;
    public bool OutlineIncludePrivate { get; init; }
    public bool OutlineIncludeDocComments { get; init; }
    public int OutlineMaxMembersPerFile { get; init; } = 50;

    // Collapse big folders & excluded folder summary
    public bool CollapseBigFolders { get; init; }
    public int CollapseFolderThreshold { get; init; } = 50;
    public bool CollapseShowTop3Largest { get; init; }
    public bool ShowExcludedFoldersSummary { get; init; }

    // Insights report
    public bool AppendInsightsReport { get; init; }
    public int InsightsLineThreshold { get; init; } = 500;

    // Profile integration (line-limit tree splitting & task placement)
    public int? MaxLinesPerOutputFile { get; init; }
    public bool IncludeFileOfMHeader { get; init; } = true;
    public string? TaskInstructions { get; init; }
    public InstructionPlacement InstructionPlacement { get; init; } = InstructionPlacement.End;
    public string? ProfileId { get; init; }
}

public sealed class ExportStructureResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public string? WarningOrError { get; init; }
    public int RootCount { get; init; }
    public int DirectoryCount { get; init; }
    public int FileCount { get; init; }
    public int? MaxDepth { get; init; }
    public int DeepestLevel { get; init; }
    public int SkippedLinks { get; init; }
    public int SkippedGitIgnore { get; init; }
    public int AccessDenied { get; init; }
    public long TotalBytes { get; init; }
    public long TotalSourceTokens { get; init; }
    public long TotalOutputTokens { get; init; }
    public long OutlineTokensSaved => Math.Max(0, TotalSourceTokens - TotalOutputTokens);
    public string OutputFilePath { get; init; } = string.Empty;
    public IReadOnlyList<string> CreatedFiles { get; init; } = [];
    public string PreviewText { get; init; } = string.Empty;
    public bool IsPreviewTruncated { get; init; }
    public IReadOnlyList<StructureTreeNode> RootNodes { get; init; } = [];
}

public sealed class ExportAllOptions
{
    public required ExportFilesOptions FilesOptions { get; init; }
    public bool IncludeFilesInTree { get; init; } = true;
    public bool TreeInSeparateFile { get; init; }
    public string? SeparateTreeFileName { get; init; }
}

public sealed class ExportAllResult
{
    public bool Success { get; init; }
    public string? WarningOrError { get; init; }
    public ExportStructureResult? StructureResult { get; init; }
    public ExportFilesResult? FilesResult { get; init; }
    public string OutputDirectory { get; init; } = string.Empty;
}
