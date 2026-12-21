namespace ProjectExporter.Models;

public sealed class TargetProfileHardLimits
{
    public int? MaxTokensPerFile { get; set; }
    public int? MaxFilesPerUpload { get; set; }
    public double? MaxMbPerFile { get; set; }
}

public sealed class TargetProfileMetadata
{
    public bool IncludeTokens { get; set; } = true;
    public bool IncludeLines { get; set; } = true;
    public bool IncludeSize { get; set; }
    public bool IncludeLastModified { get; set; }
    public bool IncludeSha256 { get; set; }
}

public sealed class CalibrationRecord
{
    public DateTime MeasuredUtc { get; set; } = DateTime.UtcNow;
    public ProfileReadingMode ReadingMode { get; set; } = ProfileReadingMode.InlineContext;
    public string SourceKind { get; set; } = "RealExport"; // RealExport | ReadingTest
    public int MeasuredLines { get; set; }
    public int MeasuredChars { get; set; }
    public int MeasuredTokens { get; set; }
    public int MeasuredFiles { get; set; }
    public double PercentRead { get; set; }
    public bool HasGaps { get; set; }
    public string Note { get; set; } = string.Empty;

    public string DisplaySummary =>
        $"{MeasuredUtc:yyyy-MM-dd} [{SourceKind}] — {MeasuredLines:N0} lines, ~{MeasuredTokens:N0} tok, {MeasuredChars / 1024.0:0.0} KB ({PercentRead:0.#}%){(HasGaps ? " [GAPS]" : "")}";
}

public sealed class TargetProfile : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void RefreshLocalizedDisplay()
    {
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DisplayName)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LocalizedDescription)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LimitsStatusBadge)));
    }
    public const int CurrentProfileSchemaVersion = 4;

    // Defaults to 0 so legacy JSON files without "SchemaVersion" always trigger safe migration
    public int SchemaVersion { get; set; } = 0;
    public string Id { get; set; } = "none";
    public string Name { get; set; } = "None / Manual";
    public string Description { get; set; } = string.Empty;
    public bool IsCustom { get; set; }
    public bool IsUserCreated { get; set; }
    public bool LimitsVerified { get; set; }

    // Reading mode, limit enforcement & delivery mode (all explicit, zero hidden profileId branches)
    public ProfileReadingMode ReadingMode { get; set; } = ProfileReadingMode.InlineContext;
    public LimitEnforcementMode LimitEnforcement { get; set; } = LimitEnforcementMode.Strict;
    public ExportDeliveryMode DeliveryMode { get; set; } = ExportDeliveryMode.BundledFiles;
    public bool RawPackCreateZip { get; set; } = true;
    public bool IncludeProfileTagInFilename { get; set; }
    public bool SkipExecutableScripts { get; set; }
    public bool WriteManifestFile { get; set; }
    public string? RawPackNote { get; set; }
    public bool SingleUserMessageTaskStyle { get; set; }
    public bool AskToQuoteFirst { get; set; }
    public string? TaskAnchorPrefix { get; set; }

    public OutputFormat OutputFormat { get; set; } = OutputFormat.PlainText;
    public bool LeanMarkdownHeaders { get; set; }
    public XmlSchemaKind XmlSchema { get; set; } = XmlSchemaKind.SimpleFileTags;
    public StructureTreePlacement StructureTreePlacement { get; set; } = StructureTreePlacement.FirstFile;
    public TreeInOutputMode TreeInOutput { get; set; } = TreeInOutputMode.Full;
    public InstructionPlacement InstructionPlacement { get; set; } = InstructionPlacement.End;
    public FileSortOrder DefaultSortOrder { get; set; } = FileSortOrder.ByPath;
    public bool UseRelativePaths { get; set; } = true;
    public TargetProfileMetadata PerFileMetadata { get; set; } = new();

    // User-defined per-file limits (empty/null = no limit)
    public int? MaxLinesPerOutputFile { get; set; }
    public int? MaxTokensPerOutputFile { get; set; }
    public int? MaxCharsPerOutputFile { get; set; }
    public double? MaxSizeMbPerOutputFile { get; set; }

    // Optional info-only hints (NEVER change output layout)
    public int? MaxFilesPerChat { get; set; }
    public double? MaxTotalKbPerChat { get; set; }
    public int? MaxTotalTokensPerChat { get; set; }

    // Legacy compatibility field
    public int? DefaultTokenBudgetPerOutput { get; set; }

    public int SafetyMarginPercent { get; set; } = 20;
    public bool KeepFoldersTogether { get; set; }
    public bool IncludeFileOfMHeader { get; set; } = true;
    public bool IncludeEndMarker { get; set; }
    public bool IncludeTruncationCheckText { get; set; }
    public TargetProfileHardLimits HardLimitWarnings { get; set; } = new();
    public SplitMode SplitStrategy { get; set; } = SplitMode.ByMaxTokens;
    public bool WarnOnInstructionFiles { get; set; }
    public bool NoSystemPromptHint { get; set; }
    public List<string> TaskTemplates { get; set; } = [];
    public Dictionary<string, string> Notes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Calibration results
    public CalibrationRecord? MeasuredLimits { get; set; }
    public List<CalibrationRecord> CalibrationHistory { get; set; } = [];

    public string GetNote(string key, string fallback = "") =>
        Notes.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;

    public bool HasMeasuredLimits => MeasuredLimits is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (Id.Equals("none", StringComparison.OrdinalIgnoreCase))
                return Services.LocalizationService.Instance["files.profile_none_name"];
            if (!IsUserCreated)
            {
                var key = $"profile.{Id.ToLowerInvariant()}.name";
                var loc = Services.LocalizationService.Instance.Get(key);
                if (loc != key) return loc;
            }
            return Name;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string LocalizedDescription
    {
        get
        {
            if (Id.Equals("none", StringComparison.OrdinalIgnoreCase))
                return Services.LocalizationService.Instance["profile.none.desc"];
            if (IsUserCreated || LimitsVerified)
                return Description;
            var key = $"profile.{Id.ToLowerInvariant()}.desc";
            var loc = Services.LocalizationService.Instance.Get(key);
            return loc == key ? Description : loc;
        }
    }

    public string LimitsStatusBadge =>
        IsCustom ? Services.LocalizationService.Instance["files.limits_badge_manual"] :
        MeasuredLimits is not null ? Services.LocalizationService.Instance.Format("files.limits_badge_measured", MeasuredLimits.MeasuredUtc.ToString("yyyy-MM-dd")) :
        LimitsVerified ? Services.LocalizationService.Instance["files.limits_badge_verified"] :
        Services.LocalizationService.Instance["files.limits_badge_unverified"];

    public bool HasAnyPerFileLimit =>
        MaxLinesPerOutputFile is > 0 ||
        MaxTokensPerOutputFile is > 0 ||
        MaxCharsPerOutputFile is > 0 ||
        MaxSizeMbPerOutputFile is > 0;

    public override string ToString() => Name;
}

public sealed record ProfileWarning(
    string Code,
    string Severity, // "Warning" | "Info"
    string Message,
    string? SuggestedActionLabel = null,
    string? SuggestedActionId = null);

public sealed record ProfileComparisonRow(
    string ProfileId,
    string ProfileName,
    string FormatLabel,
    int EstimatedOutputFiles,
    long ContentTokens,
    long OverheadTokens,
    long TotalTokens,
    double OverheadPercent,
    string WarningsSummary);

public sealed record OverheadReport(
    long ContentTokens,
    long WrapperTokens,
    long TotalTokens,
    double OverheadPercent);

public sealed record EffectiveSettingRow(
    string Category,
    string Field,
    string Value,
    string Source);
