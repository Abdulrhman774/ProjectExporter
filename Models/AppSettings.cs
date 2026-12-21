namespace ProjectExporter.Models;

public enum ThemeMode
{
    System,
    Dark,
    Light,
    Burgundy,
    MidnightBlue,
    ForestGreen,
    AmethystPurple,
    SunsetAmber,
    SlateGray
}

public sealed class Preset
{
    public string Name { get; set; } = string.Empty;
    public string TargetProfileId { get; set; } = "none";
    public List<string> ManualOverrides { get; set; } = [];
    public List<string> SourcePaths { get; set; } = [];
    public List<string> Extensions { get; set; } = [];
    public List<string> ExcludedDirectories { get; set; } = [];
    public List<string> ExcludedFiles { get; set; } = [];
    public List<string> IncludeGlobs { get; set; } = [];
    public List<string> ActiveExclusionPackIds { get; set; } = [];
    public bool RespectGitIgnore { get; set; } = true;
    public int? MaxDepth { get; set; }
    public double MaxFileSizeMb { get; set; } = Defaults.DefaultMaxFileSizeMb;
    public SplitMode SplitMode { get; set; } = SplitMode.ByFileCount;
    public int OutputFileCount { get; set; } = Defaults.DefaultOutputFileCount;
    public int? MaxLinesPerOutputFile { get; set; }
    public int? MaxTokensPerOutputFile { get; set; }
    public int? MaxCharsPerOutputFile { get; set; }
    public double? MaxSizeMbPerOutputFile { get; set; }
    public int? MaxFilesPerChat { get; set; }
    public double? MaxTotalKbPerChat { get; set; }
    public int? MaxTotalTokensPerChat { get; set; }
    public int MaxTokensPerFile { get; set; } = 128_000;
    public int SafetyMarginPercent { get; set; } = 20;
    public bool KeepFoldersTogether { get; set; }
    public bool IncludeFileOfMHeader { get; set; }
    public LimitEnforcementMode LimitEnforcement { get; set; } = LimitEnforcementMode.Strict;
    public bool IncludeProfileTagInFilename { get; set; }
    public bool SkipExecutableScripts { get; set; }
    public bool WriteManifestFile { get; set; }
    public bool SingleUserMessageTaskStyle { get; set; }
    public string TaskAnchorPrefix { get; set; } = string.Empty;
    public string OutputPrefix { get; set; } = Defaults.DefaultOutputPrefix;
    public OutputFormat OutputFormat { get; set; } = OutputFormat.PlainText;
    public XmlSchemaKind XmlSchema { get; set; } = XmlSchemaKind.SimpleFileTags;
    public StructureTreePlacement TreePlacement { get; set; } = StructureTreePlacement.FirstFile;
    public InstructionPlacement InstructionPlacement { get; set; } = InstructionPlacement.End;
    public SecretProtectionMode SecretMode { get; set; } = SecretProtectionMode.SkipByNameRedactContent;
    public FileSortOrder SortOrder { get; set; } = FileSortOrder.ByPath;
    public bool IncludeFiles { get; set; } = true;
    public string TaskInstructions { get; set; } = string.Empty;
    public Dictionary<string, RootSelectionState> SelectionsByRoot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ExportFilesSettings
{
    public string TargetProfileId { get; set; } = "none";
    public List<string> ManualOverrides { get; set; } = [];
    public List<string> SourcePaths { get; set; } = [];
    public List<string> Extensions { get; set; } = [".cs", ".ts", ".html", ".scss", ".json"];
    public bool UnlimitedDepth { get; set; } = true;
    public int MaxDepth { get; set; } = 3;
    public List<string> ExcludedDirectories { get; set; } = [.. Defaults.ExcludedDirectories];
    public List<string> ExcludedFiles { get; set; } = [];
    public List<string> IncludeGlobs { get; set; } = [];
    public List<string> ActiveExclusionPackIds { get; set; } = [];
    public Dictionary<string, List<string>> DismissedPackSuggestionsByRoot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool RespectGitIgnore { get; set; } = true;
    public double MaxFileSizeMb { get; set; } = Defaults.DefaultMaxFileSizeMb;

    public SplitMode SplitMode { get; set; } = SplitMode.ByFileCount;
    public int OutputFileCount { get; set; } = Defaults.DefaultOutputFileCount;
    public int? MaxLinesPerOutputFile { get; set; }
    public int? MaxTokensPerOutputFile { get; set; }
    public int? MaxCharsPerOutputFile { get; set; }
    public double? MaxSizeMbPerOutputFile { get; set; }
    public int? MaxFilesPerChat { get; set; }
    public double? MaxTotalKbPerChat { get; set; }
    public int? MaxTotalTokensPerChat { get; set; }
    public int MaxTokensPerFile { get; set; } = 128_000;
    public int SafetyMarginPercent { get; set; } = 20;
    public bool KeepFoldersTogether { get; set; }
    public bool IncludeFileOfMHeader { get; set; }
    public LimitEnforcementMode LimitEnforcement { get; set; } = LimitEnforcementMode.Strict;
    public bool IncludeProfileTagInFilename { get; set; }
    public bool SkipExecutableScripts { get; set; }
    public bool WriteManifestFile { get; set; }
    public bool SingleUserMessageTaskStyle { get; set; }
    public string TaskAnchorPrefix { get; set; } = string.Empty;

    public string OutputPrefix { get; set; } = Defaults.DefaultOutputPrefix;
    public string OutputDirectory { get; set; } = Defaults.GetDefaultExportFilesDirectory();

    public SecretProtectionMode SecretMode { get; set; } = SecretProtectionMode.SkipByNameRedactContent;
    public CleanupOptions Cleanup { get; set; } = new();
    public OutputFormat OutputFormat { get; set; } = OutputFormat.PlainText;
    public ProfileReadingMode ReadingMode { get; set; } = ProfileReadingMode.InlineContext;
    public ExportDeliveryMode DeliveryMode { get; set; } = ExportDeliveryMode.BundledFiles;
    public bool RawPackCreateZip { get; set; } = true;
    public bool LeanMarkdownHeaders { get; set; }
    public XmlSchemaKind XmlSchema { get; set; } = XmlSchemaKind.SimpleFileTags;
    public StructureTreePlacement TreePlacement { get; set; } = StructureTreePlacement.None;
    public TreeInOutputMode TreeInOutput { get; set; } = TreeInOutputMode.None;
    public InstructionPlacement InstructionPlacement { get; set; } = InstructionPlacement.End;
    public bool IncludeEndMarker { get; set; }
    public bool IncludeTruncationCheckText { get; set; }
    public HeaderMetadataOptions Metadata { get; set; } = new();
    public FileSortOrder SortOrder { get; set; } = FileSortOrder.ByPath;
    public bool DeduplicateByHash { get; set; }
    public bool SkipMinifiedOrGenerated { get; set; }

    // Task & profile-specific extras
    public string TaskInstructions { get; set; } = string.Empty;
    public bool ClaudeAskToQuoteFirst { get; set; }
    public string GeminiFinalConstraints { get; set; } = string.Empty;
    public bool WarnOnInstructionFiles { get; set; }
    public InstructionFileHandling InstructionFileHandling { get; set; } = InstructionFileHandling.Warn;
    public ChatGptPlan ChatGptPlan { get; set; } = ChatGptPlan.GoPlus;

    public GitFilterMode GitFilterMode { get; set; } = GitFilterMode.All;
    public string GitSinceRef { get; set; } = "HEAD~1";
    public int GitLastNCommits { get; set; } = 5;
    public bool IncludeGitDiff { get; set; }
    public bool GitDiffSeparateFile { get; set; }
    public bool SkipIfUnchanged { get; set; }
    public bool TreeInSeparateFile { get; set; }
    public Dictionary<string, RootSelectionState> SelectionsByRoot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ExportStructureSettings
{
    public List<string> SourcePaths { get; set; } = [];
    public bool UnlimitedDepth { get; set; } = true;
    public int MaxDepth { get; set; } = 3;
    public List<string> ExcludedDirectories { get; set; } = [.. Defaults.ExcludedDirectories];
    public List<string> ExcludedFiles { get; set; } = [];
    public List<string> IncludeGlobs { get; set; } = [];
    public List<string> ActiveExclusionPackIds { get; set; } = [];
    public Dictionary<string, List<string>> DismissedPackSuggestionsByRoot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool RespectGitIgnore { get; set; } = true;
    public bool IncludeFiles { get; set; } = true;
    public string OutputFilePath { get; set; } = Defaults.GetDefaultStructureOutputFile();

    // Advanced options (all OFF by default)
    public bool AdvancedOptionsExpanded { get; set; }
    public bool ShowSize { get; set; }
    public bool ShowLineCount { get; set; }
    public bool ShowTokens { get; set; }
    public bool ShowGitMarkers { get; set; }
    public bool ShowGitIgnored { get; set; }
    public GitFilterMode GitFilterMode { get; set; } = GitFilterMode.All;
    public string GitSinceRef { get; set; } = "HEAD~1";
    public int GitLastNCommits { get; set; } = 5;
    public StructureOutputMode OutputMode { get; set; } = StructureOutputMode.Tree;
    public bool OutlineIncludePrivate { get; set; }
    public bool OutlineIncludeDocComments { get; set; }
    public int OutlineMaxMembersPerFile { get; set; } = 50;
    public bool CollapseBigFolders { get; set; }
    public int CollapseFolderThreshold { get; set; } = 50;
    public bool CollapseShowTop3Largest { get; set; }
    public bool ShowExcludedFoldersSummary { get; set; }
    public bool AppendInsightsReport { get; set; }
    public int InsightsLineThreshold { get; set; } = 500;
    public Dictionary<string, List<string>> RememberedSelectionsByRoot { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AppSettings
{
    public const int CurrentVersion = 10;

    public int SettingsVersion { get; set; } = CurrentVersion;
    public UiLanguage UiLanguage { get; set; } = UiLanguage.English;
    public DigitStyle DigitStyle { get; set; } = DigitStyle.Western;
    public OutputLanguage OutputLanguage { get; set; } = OutputLanguage.English;
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public string? CustomAccentHex { get; set; }
    public TextSizePreset TextSize { get; set; } = TextSizePreset.Medium;
    public double UiScalePercent { get; set; } = 100.0;
    public string UiFontFamily { get; set; } = "Segoe UI Variable Text";
    public string MonoFontFamily { get; set; } = "Cascadia Code";
    public double MonoFontSize { get; set; } = 13.0;

    public int SelectedTabIndex { get; set; } = 0;
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 860;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    // Global preferences (Settings page)
    public string DefaultOutputDirectory { get; set; } = Defaults.GetDefaultExportFilesDirectory();
    public TokenEstimatorKind TokenEstimator { get; set; } = TokenEstimatorKind.Heuristic;
    public bool ConfirmBeforeOverwrite { get; set; }
    public int MaxParallelism { get; set; } = Math.Clamp(Environment.ProcessorCount, 2, 8);
    public bool AutoOpenOutputFolder { get; set; }
    public bool ToastWhenMinimized { get; set; } = true;

    public ExportFilesSettings ExportFiles { get; set; } = new();
    public ExportStructureSettings ExportStructure { get; set; } = new();
    public List<Preset> Presets { get; set; } = Defaults.CreateDefaultPresets();
    public List<HistoryEntry> History { get; set; } = [];
}
