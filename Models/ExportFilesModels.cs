namespace ProjectExporter.Models;

public sealed class ExportFilesOptions
{
    public IReadOnlyList<string> SourcePaths { get; init; } = [];
    public IReadOnlyList<string> Extensions { get; init; } = [];
    public int? MaxDepth { get; init; }
    public IReadOnlyList<string> ExcludedDirectories { get; init; } = [];
    public IReadOnlyList<string> ExcludedFiles { get; init; } = [];
    public IReadOnlyList<string> IncludeGlobs { get; init; } = [];
    public IReadOnlyList<string> ActiveExclusionPackIds { get; init; } = [];
    public IReadOnlyList<ExclusionPackDefinition>? ExclusionPackCatalog { get; init; }
    public bool RespectGitIgnore { get; init; } = true;
    public double MaxFileSizeMb { get; init; } = Defaults.DefaultMaxFileSizeMb;

    // Splitting & User-Defined Per-File Limits (whichever limit is hit first decides the split)
    public SplitMode SplitMode { get; init; } = SplitMode.ByFileCount;
    public int OutputFileCount { get; init; } = Defaults.DefaultOutputFileCount;
    public int? MaxLinesPerOutputFile { get; init; }
    public int? MaxTokensPerOutputFile { get; init; }
    public int? MaxCharsPerOutputFile { get; init; }
    public double? MaxSizeMbPerOutputFile { get; init; }
    public int? MaxFilesPerChat { get; init; } // INFO ONLY — never changes output layout
    public double? MaxTotalKbPerChat { get; init; } // INFO ONLY — never changes output layout
    public int? MaxTotalTokensPerChat { get; init; } // INFO ONLY — never changes output layout
    public int MaxTokensPerFile { get; init; } = 128_000;
    public int SafetyMarginPercent { get; init; } = 20;
    public bool KeepFoldersTogether { get; init; }
    public bool IncludeFileOfMHeader { get; init; } = true;

    public string OutputPrefix { get; init; } = Defaults.DefaultOutputPrefix;
    public string OutputDirectory { get; init; } = Defaults.GetDefaultExportFilesDirectory();

    // Protection, Cleanup, Format, Ordering
    public SecretProtectionMode SecretMode { get; init; } = SecretProtectionMode.SkipByNameRedactContent;
    public CleanupOptions Cleanup { get; init; } = new();
    public OutputFormat Format { get; init; } = OutputFormat.PlainText;
    public XmlSchemaKind XmlSchema { get; init; } = XmlSchemaKind.SimpleFileTags;
    public HeaderMetadataOptions Metadata { get; init; } = new();
    public FileSortOrder SortOrder { get; init; } = FileSortOrder.ByPath;
    public bool DeduplicateByHash { get; init; }
    public bool SkipMinifiedOrGenerated { get; init; }

    // Target Model Profile (preset only — all behaviors controlled by explicit fields below!)
    public string? ProfileId { get; init; }
    public TargetProfile? ActiveProfile { get; init; }
    public ProfileReadingMode ReadingMode { get; init; } = ProfileReadingMode.InlineContext;
    public LimitEnforcementMode LimitEnforcement { get; init; } = LimitEnforcementMode.Strict;
    public ExportDeliveryMode DeliveryMode { get; init; } = ExportDeliveryMode.BundledFiles;
    public bool RawPackCreateZip { get; init; } = true;
    public bool IncludeProfileTagInFilename { get; init; }
    public bool SkipExecutableScripts { get; init; }
    public bool WriteManifestFile { get; init; }
    public string? RawPackNote { get; init; }
    public bool SingleUserMessageTaskStyle { get; init; }
    public string? TaskAnchorPrefix { get; init; }
    public bool LeanMarkdownHeaders { get; init; }
    public StructureTreePlacement TreePlacement { get; init; } = StructureTreePlacement.None;
    public TreeInOutputMode TreeInOutput { get; init; } = TreeInOutputMode.None;
    public InstructionPlacement InstructionPlacement { get; init; } = InstructionPlacement.End;
    public bool IncludeEndMarker { get; init; }
    public bool IncludeTruncationCheckText { get; init; }
    public OutputLanguage OutputLanguage { get; init; } = OutputLanguage.English;
    public string? TaskInstructions { get; init; }
    public bool ClaudeAskToQuoteFirst { get; init; }
    public string? GeminiFinalConstraints { get; init; }
    public bool WarnOnInstructionFiles { get; init; }
    public InstructionFileHandling InstructionFileHandling { get; init; } = InstructionFileHandling.Warn;
    public bool NoSystemPromptHint { get; init; }
    public ChatGptPlan ChatGptPlan { get; init; } = ChatGptPlan.GoPlus;
    public bool IncludeFilesInTree { get; init; } = true;

    // Git
    public GitFilterMode GitFilterMode { get; init; } = GitFilterMode.All;
    public string? GitSinceRef { get; init; }
    public int GitLastNCommits { get; init; } = 5;
    public bool IncludeGitDiff { get; init; }
    public bool GitDiffSeparateFile { get; init; }

    // Performance & Incremental
    public bool SkipIfUnchanged { get; init; }
    public int MaxParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 8);
    public TokenEstimatorKind TokenEstimatorKind { get; init; } = TokenEstimatorKind.Heuristic;

    // Optional: used by Dry Run ("Export Selected") or Export All (prepended tree)
    public IReadOnlyList<ScannedFileItem>? PreselectedFiles { get; init; }
    public Dictionary<string, RootSelectionState>? SelectionsByRoot { get; init; }
    public string? PrependHeaderText { get; init; }
}

public sealed record CreatedOutputFile(
    string FilePath,
    int FileCount,
    double SizeKb,
    long EstimatedTokens = 0,
    double BudgetFillPercent = 0,
    int LineCount = 0,
    string DecidingLimit = "");

public sealed record ExportManifestEntry(
    string RelativePath,
    string OutputFileName,
    int StartLine,
    int EndLine,
    int CumulativeCharsEnd,
    int CumulativeTokensEnd,
    int FileIndex);

public sealed class ExportFilesResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public bool SkippedUnchanged { get; init; }
    public string? WarningOrError { get; init; }
    public int FilesExported { get; init; }
    public IReadOnlyList<CreatedOutputFile> CreatedFiles { get; init; } = [];
    public IReadOnlyList<ExportManifestEntry> CalibrationManifest { get; init; } = [];
    public int FirstFileTreeAndWrapperLines { get; init; }
    public string? RawPackFolderPath { get; init; }
    public string? RawPackZipPath { get; init; }
    public long TotalSourceBytes { get; init; }
    public double TotalSourceMb => Math.Round(TotalSourceBytes / (1024.0 * 1024.0), 2);
    public long TotalTokens { get; init; }
    public long TokensSaved { get; init; }
    public int SkippedBinary { get; init; }
    public int SkippedLarge { get; init; }
    public int SkippedLinks { get; init; }
    public int SkippedGitIgnore { get; init; }
    public int ExcludedByPacksCount { get; init; }
    public Dictionary<string, int> ExcludedByPackCounts { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int PackOverriddenByManualInclude { get; init; }
    public int SkippedSecrets { get; init; }
    public int SkippedMinified { get; init; }
    public int SkippedDuplicates { get; init; }
    public int SkippedInstructionFiles { get; init; }
    public int ManualExclusionsApplied { get; init; }
    public int NewFilesIncluded { get; init; }
    public int MissingFilesCount { get; init; }
    public IReadOnlyList<string> MissingRelativePaths { get; init; } = [];
    public bool HasActiveSelection { get; init; }
    public int SecretFindingsCount { get; init; }
    public int AccessDenied { get; init; }
    public int ReadErrors { get; init; }
    public string OutputDirectory { get; init; } = string.Empty;
    public ProjectInsights? Insights { get; init; }
    public OverheadReport? Overhead { get; init; }
    public IReadOnlyList<ProfileWarning> ProfileWarnings { get; init; } = [];
}
