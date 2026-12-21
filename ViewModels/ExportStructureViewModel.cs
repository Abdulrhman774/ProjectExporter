using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using ProjectExporter.Models;

namespace ProjectExporter.ViewModels;

public sealed class ExportStructureViewModel : ObservableObject
{
    public ObservableCollection<string> SourcePaths { get; } = [];
    public ObservableCollection<string> ExcludedDirectories { get; } = [];
    public ObservableCollection<string> ExcludedFiles { get; } = [];
    public ObservableCollection<string> IncludeGlobs { get; } = [];
    public IReadOnlyList<string> DefaultExcludedDirectories => Defaults.ExcludedDirectories;

    public IReadOnlyList<StructureOutputMode> OutputModes { get; } =
        [StructureOutputMode.Tree, StructureOutputMode.OutlineInTree, StructureOutputMode.OutlineSeparateSection];
    public IReadOnlyList<GitFilterMode> GitFilterModes { get; } =
        [GitFilterMode.All, GitFilterMode.Changed, GitFilterMode.Staged, GitFilterMode.SinceRef, GitFilterMode.LastNCommits];

    public Dictionary<string, List<string>> RememberedSelectionsByRoot { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string SourcePathsCountDisplay => Services.LocalizationService.Instance.FormatPlural("plural.items", SourcePaths.Count);

    public void RefreshLocalizedStrings()
    {
        OnPropertyChanged(nameof(SourcePathsCountDisplay));
        if (_copyButtonText is "Copy" or "نسخ")
            CopyButtonText = Services.LocalizationService.Instance["btn.copy"];
    }

    private string? _selectedSourcePath;
    public string? SelectedSourcePath { get => _selectedSourcePath; set => SetProperty(ref _selectedSourcePath, value); }

    private string _manualPathText = string.Empty;
    public string ManualPathText { get => _manualPathText; set { if (SetProperty(ref _manualPathText, value)) ManualPathError = null; } }

    private string? _manualPathError;
    public string? ManualPathError { get => _manualPathError; set => SetProperty(ref _manualPathError, value); }

    private bool _respectGitIgnore = true;
    public bool RespectGitIgnore { get => _respectGitIgnore; set => SetProperty(ref _respectGitIgnore, value); }

    private bool _unlimitedDepth = true;
    public bool UnlimitedDepth { get => _unlimitedDepth; set { if (SetProperty(ref _unlimitedDepth, value)) OnPropertyChanged(nameof(MaxDepthError)); } }

    private string _maxDepthText = "3";
    public string MaxDepthText { get => _maxDepthText; set { if (SetProperty(ref _maxDepthText, value)) OnPropertyChanged(nameof(MaxDepthError)); } }
    public string? MaxDepthError => UnlimitedDepth || (int.TryParse(MaxDepthText, out int d) && d >= 1) ? null : "Enter an integer >= 1";

    private bool _includeFiles = true;
    public bool IncludeFiles { get => _includeFiles; set => SetProperty(ref _includeFiles, value); }

    private string _outputFilePath = Defaults.GetDefaultStructureOutputFile();
    public string OutputFilePath { get => _outputFilePath; set => SetProperty(ref _outputFilePath, value); }

    // ==================== ADVANCED OPTIONS (all OFF by default, collapsed by default) ====================

    private bool _advancedOptionsExpanded;
    public bool AdvancedOptionsExpanded { get => _advancedOptionsExpanded; set => SetProperty(ref _advancedOptionsExpanded, value); }

    // 1. Metrics
    private bool _showSize;
    public bool ShowSize { get => _showSize; set => SetProperty(ref _showSize, value); }
    private bool _showLineCount;
    public bool ShowLineCount { get => _showLineCount; set => SetProperty(ref _showLineCount, value); }
    private bool _showTokens;
    public bool ShowTokens { get => _showTokens; set => SetProperty(ref _showTokens, value); }

    // 2. Git markers & filter
    private bool _showGitMarkers;
    public bool ShowGitMarkers { get => _showGitMarkers; set => SetProperty(ref _showGitMarkers, value); }
    private bool _showGitIgnored;
    public bool ShowGitIgnored { get => _showGitIgnored; set => SetProperty(ref _showGitIgnored, value); }

    private GitFilterMode _gitFilterMode = GitFilterMode.All;
    public GitFilterMode GitFilterMode
    {
        get => _gitFilterMode;
        set
        {
            if (SetProperty(ref _gitFilterMode, value))
            {
                OnPropertyChanged(nameof(IsGitSinceRef));
                OnPropertyChanged(nameof(IsGitLastN));
            }
        }
    }
    public bool IsGitSinceRef => GitFilterMode == GitFilterMode.SinceRef;
    public bool IsGitLastN => GitFilterMode == GitFilterMode.LastNCommits;

    private string _gitSinceRef = "HEAD~1";
    public string GitSinceRef { get => _gitSinceRef; set => SetProperty(ref _gitSinceRef, value); }
    private string _gitLastNCommitsText = "5";
    public string GitLastNCommitsText { get => _gitLastNCommitsText; set => SetProperty(ref _gitLastNCommitsText, value); }

    // 4. Code Outline
    private StructureOutputMode _outputMode = StructureOutputMode.Tree;
    public StructureOutputMode OutputMode
    {
        get => _outputMode;
        set
        {
            if (SetProperty(ref _outputMode, value))
                OnPropertyChanged(nameof(IsOutlineMode));
        }
    }
    public bool IsOutlineMode => OutputMode != StructureOutputMode.Tree;

    private bool _outlineIncludePrivate;
    public bool OutlineIncludePrivate { get => _outlineIncludePrivate; set => SetProperty(ref _outlineIncludePrivate, value); }
    private bool _outlineIncludeDocComments;
    public bool OutlineIncludeDocComments { get => _outlineIncludeDocComments; set => SetProperty(ref _outlineIncludeDocComments, value); }
    private string _outlineMaxMembersText = "50";
    public string OutlineMaxMembersText { get => _outlineMaxMembersText; set => SetProperty(ref _outlineMaxMembersText, value); }

    // 6. Collapse big folders & excluded summary
    private bool _collapseBigFolders;
    public bool CollapseBigFolders { get => _collapseBigFolders; set => SetProperty(ref _collapseBigFolders, value); }
    private string _collapseFolderThresholdText = "50";
    public string CollapseFolderThresholdText { get => _collapseFolderThresholdText; set => SetProperty(ref _collapseFolderThresholdText, value); }
    private bool _collapseShowTop3Largest;
    public bool CollapseShowTop3Largest { get => _collapseShowTop3Largest; set => SetProperty(ref _collapseShowTop3Largest, value); }
    private bool _showExcludedFoldersSummary;
    public bool ShowExcludedFoldersSummary { get => _showExcludedFoldersSummary; set => SetProperty(ref _showExcludedFoldersSummary, value); }

    // 7. Insights report
    private bool _appendInsightsReport;
    public bool AppendInsightsReport { get => _appendInsightsReport; set => SetProperty(ref _appendInsightsReport, value); }
    private string _insightsLineThresholdText = "500";
    public string InsightsLineThresholdText { get => _insightsLineThresholdText; set => SetProperty(ref _insightsLineThresholdText, value); }

    // Preview
    private string _previewText = string.Empty;
    public string PreviewText { get => _previewText; set { if (SetProperty(ref _previewText, value)) OnPropertyChanged(nameof(HasPreview)); } }
    public bool HasPreview => !string.IsNullOrEmpty(PreviewText);

    private string _copyButtonText = Services.LocalizationService.Instance["btn.copy"];
    public string CopyButtonText { get => _copyButtonText; set => SetProperty(ref _copyButtonText, value); }

    public int AddPaths(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var cleaned = raw.Trim().Trim('"');
            if (!File.Exists(cleaned) && !Directory.Exists(cleaned)) continue;
            var full = Path.GetFullPath(cleaned);
            if (!SourcePaths.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)))
            {
                SourcePaths.Add(full);
                added++;
            }
        }
        return added;
    }

    public bool TryAddManualPath(out string? addedPath, out string? error)
    {
        addedPath = null;
        var raw = ManualPathText?.Trim().Trim('"') ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) { error = "Enter a file or folder path."; ManualPathError = error; return false; }
        try
        {
            if (!Directory.Exists(raw) && !File.Exists(raw)) { error = $"Path not found: {raw}"; ManualPathError = error; return false; }
            var full = Path.GetFullPath(raw);
            if (SourcePaths.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase))) { error = "Path is already in the list."; ManualPathError = error; return false; }
            SourcePaths.Add(full);
            ManualPathText = string.Empty;
            ManualPathError = null;
            addedPath = full;
            error = null;
            return true;
        }
        catch (Exception ex) { error = $"Invalid path: {ex.Message}"; ManualPathError = error; return false; }
    }

    public void RemoveSelectedPath()
    {
        if (SelectedSourcePath is not null)
        {
            SourcePaths.Remove(SelectedSourcePath);
            SelectedSourcePath = null;
        }
    }

    public void ResetToDefaults()
    {
        SourcePaths.Clear();
        UnlimitedDepth = true;
        MaxDepthText = "3";
        ReplaceCollection(ExcludedDirectories, Defaults.ExcludedDirectories);
        ExcludedFiles.Clear();
        IncludeGlobs.Clear();
        RespectGitIgnore = true;
        IncludeFiles = true;
        OutputFilePath = Defaults.GetDefaultStructureOutputFile();
        PreviewText = string.Empty;

        ShowSize = ShowLineCount = ShowTokens = false;
        ShowGitMarkers = ShowGitIgnored = false;
        GitFilterMode = GitFilterMode.All;
        GitSinceRef = "HEAD~1";
        GitLastNCommitsText = "5";
        OutputMode = StructureOutputMode.Tree;
        OutlineIncludePrivate = OutlineIncludeDocComments = false;
        OutlineMaxMembersText = "50";
        CollapseBigFolders = CollapseShowTop3Largest = ShowExcludedFoldersSummary = false;
        CollapseFolderThresholdText = "50";
        AppendInsightsReport = false;
        InsightsLineThresholdText = "500";
        RememberedSelectionsByRoot.Clear();
    }

    public void LoadFromSettings(ExportStructureSettings s)
    {
        ReplaceCollection(SourcePaths, s.SourcePaths);
        UnlimitedDepth = s.UnlimitedDepth;
        MaxDepthText = (s.MaxDepth >= 1 ? s.MaxDepth : 3).ToString(CultureInfo.InvariantCulture);
        ReplaceCollection(ExcludedDirectories, s.ExcludedDirectories.Count > 0 ? s.ExcludedDirectories : Defaults.ExcludedDirectories);
        ReplaceCollection(ExcludedFiles, s.ExcludedFiles);
        ReplaceCollection(IncludeGlobs, s.IncludeGlobs);
        RespectGitIgnore = s.RespectGitIgnore;
        IncludeFiles = s.IncludeFiles;
        OutputFilePath = string.IsNullOrWhiteSpace(s.OutputFilePath) ? Defaults.GetDefaultStructureOutputFile() : s.OutputFilePath;

        AdvancedOptionsExpanded = s.AdvancedOptionsExpanded;
        ShowSize = s.ShowSize;
        ShowLineCount = s.ShowLineCount;
        ShowTokens = s.ShowTokens;
        ShowGitMarkers = s.ShowGitMarkers;
        ShowGitIgnored = s.ShowGitIgnored;
        GitFilterMode = s.GitFilterMode;
        GitSinceRef = string.IsNullOrWhiteSpace(s.GitSinceRef) ? "HEAD~1" : s.GitSinceRef;
        GitLastNCommitsText = Math.Max(1, s.GitLastNCommits).ToString(CultureInfo.InvariantCulture);
        OutputMode = s.OutputMode;
        OutlineIncludePrivate = s.OutlineIncludePrivate;
        OutlineIncludeDocComments = s.OutlineIncludeDocComments;
        OutlineMaxMembersText = Math.Max(1, s.OutlineMaxMembersPerFile).ToString(CultureInfo.InvariantCulture);
        CollapseBigFolders = s.CollapseBigFolders;
        CollapseFolderThresholdText = Math.Max(2, s.CollapseFolderThreshold).ToString(CultureInfo.InvariantCulture);
        CollapseShowTop3Largest = s.CollapseShowTop3Largest;
        ShowExcludedFoldersSummary = s.ShowExcludedFoldersSummary;
        AppendInsightsReport = s.AppendInsightsReport;
        InsightsLineThresholdText = Math.Max(10, s.InsightsLineThreshold).ToString(CultureInfo.InvariantCulture);

        RememberedSelectionsByRoot.Clear();
        if (s.RememberedSelectionsByRoot is not null)
        {
            foreach (var kv in s.RememberedSelectionsByRoot)
                RememberedSelectionsByRoot[kv.Key] = [.. kv.Value];
        }
    }

    public ExportStructureSettings ToSettings() => new()
    {
        SourcePaths = [.. SourcePaths],
        UnlimitedDepth = UnlimitedDepth,
        MaxDepth = int.TryParse(MaxDepthText, out int d) && d >= 1 ? d : 3,
        ExcludedDirectories = [.. ExcludedDirectories],
        ExcludedFiles = [.. ExcludedFiles],
        IncludeGlobs = [.. IncludeGlobs],
        RespectGitIgnore = RespectGitIgnore,
        IncludeFiles = IncludeFiles,
        OutputFilePath = string.IsNullOrWhiteSpace(OutputFilePath) ? Defaults.GetDefaultStructureOutputFile() : OutputFilePath.Trim(),
        AdvancedOptionsExpanded = AdvancedOptionsExpanded,
        ShowSize = ShowSize,
        ShowLineCount = ShowLineCount,
        ShowTokens = ShowTokens,
        ShowGitMarkers = ShowGitMarkers,
        ShowGitIgnored = ShowGitIgnored,
        GitFilterMode = GitFilterMode,
        GitSinceRef = GitSinceRef,
        GitLastNCommits = int.TryParse(GitLastNCommitsText, out int ln) && ln >= 1 ? ln : 5,
        OutputMode = OutputMode,
        OutlineIncludePrivate = OutlineIncludePrivate,
        OutlineIncludeDocComments = OutlineIncludeDocComments,
        OutlineMaxMembersPerFile = int.TryParse(OutlineMaxMembersText, out int om) && om >= 1 ? om : 50,
        CollapseBigFolders = CollapseBigFolders,
        CollapseFolderThreshold = int.TryParse(CollapseFolderThresholdText, out int ct) && ct >= 2 ? ct : 50,
        CollapseShowTop3Largest = CollapseShowTop3Largest,
        ShowExcludedFoldersSummary = ShowExcludedFoldersSummary,
        AppendInsightsReport = AppendInsightsReport,
        InsightsLineThreshold = int.TryParse(InsightsLineThresholdText, out int il) && il >= 10 ? il : 500,
        RememberedSelectionsByRoot = RememberedSelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase)
    };

    public void ApplyPreset(Preset preset)
    {
        if (preset.SourcePaths.Count > 0) ReplaceCollection(SourcePaths, preset.SourcePaths);
        if (preset.ExcludedDirectories.Count > 0) ReplaceCollection(ExcludedDirectories, preset.ExcludedDirectories);
        ReplaceCollection(ExcludedFiles, preset.ExcludedFiles);
        ReplaceCollection(IncludeGlobs, preset.IncludeGlobs);
        RespectGitIgnore = preset.RespectGitIgnore;
        UnlimitedDepth = preset.MaxDepth is null;
        if (preset.MaxDepth is >= 1) MaxDepthText = preset.MaxDepth.Value.ToString(CultureInfo.InvariantCulture);
        IncludeFiles = preset.IncludeFiles;
    }

    public bool TryBuildOptions(
        TokenEstimatorKind estimatorKind,
        int maxParallelism,
        int? profileMaxLines,
        bool includeFileOfMHeader,
        string? taskInstructions,
        InstructionPlacement instructionPlacement,
        string? profileId,
        out ExportStructureOptions? options,
        out string? validationError)
    {
        if (MaxDepthError is not null)
        {
            options = null;
            validationError = $"Max Depth: {MaxDepthError}";
            return false;
        }

        options = new ExportStructureOptions
        {
            SourcePaths = [.. SourcePaths],
            MaxDepth = UnlimitedDepth ? null : int.Parse(MaxDepthText, CultureInfo.InvariantCulture),
            ExcludedDirectories = [.. ExcludedDirectories],
            ExcludedFiles = [.. ExcludedFiles],
            IncludeGlobs = [.. IncludeGlobs],
            RespectGitIgnore = RespectGitIgnore,
            IncludeFiles = IncludeFiles,
            OutputFilePath = string.IsNullOrWhiteSpace(OutputFilePath) ? Defaults.GetDefaultStructureOutputFile() : OutputFilePath.Trim(),
            ShowSize = ShowSize,
            ShowLineCount = ShowLineCount,
            ShowTokens = ShowTokens,
            TokenEstimatorKind = estimatorKind,
            MaxParallelism = maxParallelism,
            ShowGitMarkers = ShowGitMarkers,
            ShowGitIgnored = ShowGitIgnored,
            GitFilterMode = GitFilterMode,
            GitSinceRef = GitSinceRef,
            GitLastNCommits = int.TryParse(GitLastNCommitsText, out int ln) && ln >= 1 ? ln : 5,
            OutputMode = OutputMode,
            OutlineIncludePrivate = OutlineIncludePrivate,
            OutlineIncludeDocComments = OutlineIncludeDocComments,
            OutlineMaxMembersPerFile = int.TryParse(OutlineMaxMembersText, out int om) && om >= 1 ? om : 50,
            CollapseBigFolders = CollapseBigFolders,
            CollapseFolderThreshold = int.TryParse(CollapseFolderThresholdText, out int ct) && ct >= 2 ? ct : 50,
            CollapseShowTop3Largest = CollapseShowTop3Largest,
            ShowExcludedFoldersSummary = ShowExcludedFoldersSummary,
            AppendInsightsReport = AppendInsightsReport,
            InsightsLineThreshold = int.TryParse(InsightsLineThresholdText, out int il) && il >= 10 ? il : 500,
            MaxLinesPerOutputFile = profileMaxLines,
            IncludeFileOfMHeader = includeFileOfMHeader,
            TaskInstructions = taskInstructions,
            InstructionPlacement = instructionPlacement,
            ProfileId = profileId
        };
        validationError = null;
        return true;
    }

    private static void ReplaceCollection(ObservableCollection<string> target, IEnumerable<string> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item) && !target.Any(x => string.Equals(x, item, StringComparison.OrdinalIgnoreCase)))
                target.Add(item);
        }
    }
}
