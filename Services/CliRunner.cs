using System.IO;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

public sealed class CliArguments
{
    public List<string> Paths { get; } = [];
    public string? Tab { get; set; } // files | structure | all
    public bool AutoRun { get; set; }
    public string? PresetName { get; set; }
    public string? ProfileId { get; set; } // claude | chatgpt | gemini | deepseek | manus | generic | custom
    public string? TaskText { get; set; }
    public string? TaskFilePath { get; set; }
    public string? OutputPath { get; set; }
    public OutputFormat? FormatOverride { get; set; }
    public int? MaxLinesOverride { get; set; }
    public int? MaxTokensOverride { get; set; }
    public int? MaxCharsOverride { get; set; }
    public LimitEnforcementMode? LimitEnforcementOverride { get; set; }
    public string? SelectionFilePath { get; set; }
    public List<string> PackIdsOverride { get; } = [];
    public bool SuggestPacksOnly { get; set; }
    public bool Silent { get; set; }

    public string? ResolveTaskText()
    {
        if (!string.IsNullOrWhiteSpace(TaskFilePath) && File.Exists(TaskFilePath))
        {
            try { return File.ReadAllText(TaskFilePath).Trim(); } catch { }
        }
        return TaskText;
    }

    public static CliArguments Parse(string[] args)
    {
        var parsed = new CliArguments();
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg)) continue;

            if (arg.Equals("--tab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.Tab = args[++i].Trim().ToLowerInvariant();
            else if (arg.Equals("--run", StringComparison.OrdinalIgnoreCase))
                parsed.AutoRun = true;
            else if (arg.Equals("--silent", StringComparison.OrdinalIgnoreCase))
                parsed.Silent = true;
            else if (arg.Equals("--preset", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.PresetName = args[++i].Trim().Trim('"');
            else if (arg.Equals("--profile", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.ProfileId = args[++i].Trim().ToLowerInvariant();
            else if (arg.Equals("--task", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.TaskText = args[++i];
            else if (arg.Equals("--task-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.TaskFilePath = args[++i].Trim().Trim('"');
            else if (arg.Equals("--output", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.OutputPath = args[++i].Trim().Trim('"');
            else if (arg.Equals("--format", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                     Enum.TryParse<OutputFormat>(args[++i], ignoreCase: true, out var fmt))
                parsed.FormatOverride = fmt;
            else if (arg.Equals("--max-lines", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                     int.TryParse(args[++i], out int ml) && ml >= 10)
                parsed.MaxLinesOverride = ml;
            else if (arg.Equals("--max-tokens", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                     int.TryParse(args[++i], out int mt) && mt >= 100)
                parsed.MaxTokensOverride = mt;
            else if (arg.Equals("--max-chars", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length &&
                     int.TryParse(args[++i], out int mc) && mc >= 200)
                parsed.MaxCharsOverride = mc;
            else if (arg.Equals("--limit-enforcement", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var val = args[++i].Trim();
                if (val.Equals("strict", StringComparison.OrdinalIgnoreCase)) parsed.LimitEnforcementOverride = LimitEnforcementMode.Strict;
                else if (val.Equals("soft", StringComparison.OrdinalIgnoreCase) || val.Equals("softwarningsonly", StringComparison.OrdinalIgnoreCase))
                    parsed.LimitEnforcementOverride = LimitEnforcementMode.SoftWarningsOnly;
            }
            else if (arg.Equals("--selection", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                parsed.SelectionFilePath = args[++i].Trim().Trim('"');
            else if (arg.Equals("--packs", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                foreach (var id in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    parsed.PackIdsOverride.Add(id);
            }
            else if (arg.Equals("--suggest-packs", StringComparison.OrdinalIgnoreCase))
                parsed.SuggestPacksOnly = true;
            else if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                var p = arg.Trim().Trim('"');
                if (File.Exists(p) || Directory.Exists(p))
                {
                    parsed.Paths.Add(Path.GetFullPath(p));
                }
            }
        }
        return parsed;
    }
}

/// <summary>
/// Resolves effective export options for headless CLI execution (--silent --run),
/// honoring Profile defaults overridden by explicit CLI flags.
/// </summary>
public static class CliRunner
{
    public static ExportFilesOptions BuildEffectiveFilesOptions(
        CliArguments cli,
        AppSettings settings,
        IReadOnlyList<TargetProfile> profiles)
    {
        var fs = settings.ExportFiles;

        // 1. Apply preset if specified
        if (!string.IsNullOrWhiteSpace(cli.PresetName))
        {
            var preset = settings.Presets.FirstOrDefault(p =>
                string.Equals(p.Name, cli.PresetName, StringComparison.OrdinalIgnoreCase));
            if (preset is not null)
            {
                fs.TargetProfileId = preset.TargetProfileId;
                if (preset.SourcePaths.Count > 0) fs.SourcePaths = [.. preset.SourcePaths];
                if (preset.Extensions.Count > 0) fs.Extensions = [.. preset.Extensions];
                if (preset.ExcludedDirectories.Count > 0) fs.ExcludedDirectories = [.. preset.ExcludedDirectories];
                fs.ExcludedFiles = [.. preset.ExcludedFiles];
                fs.IncludeGlobs = [.. preset.IncludeGlobs];
                fs.ActiveExclusionPackIds = [.. preset.ActiveExclusionPackIds];
                fs.RespectGitIgnore = preset.RespectGitIgnore;
                fs.UnlimitedDepth = preset.MaxDepth is null;
                if (preset.MaxDepth is >= 1) fs.MaxDepth = preset.MaxDepth.Value;
                fs.MaxFileSizeMb = preset.MaxFileSizeMb;
                fs.SplitMode = preset.SplitMode;
                fs.OutputFileCount = preset.OutputFileCount;
                fs.MaxTokensPerFile = preset.MaxTokensPerFile;
                fs.SafetyMarginPercent = preset.SafetyMarginPercent;
                fs.MaxSizeMbPerOutputFile = preset.MaxSizeMbPerOutputFile;
                fs.OutputPrefix = preset.OutputPrefix;
                fs.OutputFormat = preset.OutputFormat;
                fs.XmlSchema = preset.XmlSchema;
                fs.TreePlacement = preset.TreePlacement;
                fs.InstructionPlacement = preset.InstructionPlacement;
                fs.SecretMode = preset.SecretMode;
                fs.SortOrder = preset.SortOrder;
                if (preset.SelectionsByRoot is { Count: > 0 })
                    fs.SelectionsByRoot = preset.SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(preset.TaskInstructions)) fs.TaskInstructions = preset.TaskInstructions;
            }
        }

        // 2. Apply Target Model Profile if specified on CLI (sets defaults before explicit CLI overrides)
        var effectiveProfileId = cli.ProfileId ?? fs.TargetProfileId;
        var profile = profiles.FirstOrDefault(p => p.Id.Equals(effectiveProfileId, StringComparison.OrdinalIgnoreCase));
        if (profile is not null && !profile.IsCustom && !string.IsNullOrWhiteSpace(cli.ProfileId))
        {
            fs.TargetProfileId = profile.Id;
            fs.ReadingMode = profile.ReadingMode;
            fs.LimitEnforcement = profile.LimitEnforcement;
            fs.DeliveryMode = profile.DeliveryMode;
            fs.RawPackCreateZip = profile.RawPackCreateZip;
            fs.IncludeProfileTagInFilename = profile.IncludeProfileTagInFilename;
            fs.SkipExecutableScripts = profile.SkipExecutableScripts;
            fs.WriteManifestFile = profile.WriteManifestFile;
            fs.SingleUserMessageTaskStyle = profile.SingleUserMessageTaskStyle;
            fs.ClaudeAskToQuoteFirst = profile.AskToQuoteFirst;
            fs.TaskAnchorPrefix = profile.TaskAnchorPrefix ?? string.Empty;
            fs.LeanMarkdownHeaders = profile.LeanMarkdownHeaders;
            fs.OutputFormat = profile.OutputFormat;
            fs.XmlSchema = profile.XmlSchema;
            fs.TreePlacement = profile.StructureTreePlacement;
            fs.TreeInOutput = profile.TreeInOutput;
            fs.InstructionPlacement = profile.InstructionPlacement;
            fs.SortOrder = profile.DefaultSortOrder;
            fs.IncludeEndMarker = profile.IncludeEndMarker;
            fs.IncludeTruncationCheckText = profile.IncludeTruncationCheckText;
            fs.Metadata.UseRelativePaths = profile.UseRelativePaths;
            fs.Metadata.IncludeTokens = profile.PerFileMetadata.IncludeTokens;
            fs.Metadata.IncludeLines = profile.PerFileMetadata.IncludeLines;
            fs.MaxLinesPerOutputFile = profile.MaxLinesPerOutputFile;
            fs.MaxTokensPerOutputFile = profile.MaxTokensPerOutputFile;
            fs.MaxCharsPerOutputFile = profile.MaxCharsPerOutputFile;
            fs.MaxSizeMbPerOutputFile = profile.MaxSizeMbPerOutputFile;
            fs.MaxFilesPerChat = profile.MaxFilesPerChat;
            fs.MaxTotalKbPerChat = profile.MaxTotalKbPerChat;
            fs.MaxTotalTokensPerChat = profile.MaxTotalTokensPerChat;
            fs.MaxTokensPerFile = profile.MaxTokensPerOutputFile ?? 128_000;
            fs.SafetyMarginPercent = profile.SafetyMarginPercent;
            fs.KeepFoldersTogether = profile.KeepFoldersTogether;
            fs.IncludeFileOfMHeader = profile.IncludeFileOfMHeader;
            fs.SplitMode = profile.SplitStrategy;
            fs.WarnOnInstructionFiles = profile.WarnOnInstructionFiles;
        }

        // 3. Explicit CLI flag overrides win over the profile
        // Rule A: Any manually supplied per-file limit on CLI is ALWAYS strictly enforced unless --limit-enforcement soft is explicitly passed!
        bool cliSetAnyLimit = cli.MaxLinesOverride.HasValue || cli.MaxTokensOverride.HasValue || cli.MaxCharsOverride.HasValue;
        if (cli.Paths.Count > 0) fs.SourcePaths = [.. cli.Paths];
        if (!string.IsNullOrWhiteSpace(cli.OutputPath)) fs.OutputDirectory = cli.OutputPath;
        if (cli.FormatOverride.HasValue) fs.OutputFormat = cli.FormatOverride.Value;
        if (cli.MaxLinesOverride.HasValue) fs.MaxLinesPerOutputFile = cli.MaxLinesOverride.Value;
        if (cli.MaxTokensOverride.HasValue)
        {
            fs.MaxTokensPerOutputFile = cli.MaxTokensOverride.Value;
            fs.MaxTokensPerFile = cli.MaxTokensOverride.Value;
        }
        if (cli.MaxCharsOverride.HasValue) fs.MaxCharsPerOutputFile = cli.MaxCharsOverride.Value;
        if (cli.LimitEnforcementOverride.HasValue) fs.LimitEnforcement = cli.LimitEnforcementOverride.Value;
        else if (cliSetAnyLimit) fs.LimitEnforcement = LimitEnforcementMode.Strict;

        var task = cli.ResolveTaskText();
        if (!string.IsNullOrWhiteSpace(task)) fs.TaskInstructions = task;

        // 4. Optional --selection <file.json> overrides saved selections
        var effectiveSelections = fs.SelectionsByRoot;
        if (!string.IsNullOrWhiteSpace(cli.SelectionFilePath))
        {
            if (!SelectionResolver.TryLoadSelectionFile(cli.SelectionFilePath, out var dto, out var selErr) || dto is null)
                throw new InvalidOperationException($"Invalid --selection file: {selErr}");
            effectiveSelections = SelectionResolver.BuildRootSelectionsFromDto(dto, fs.SourcePaths);
        }

        if (cli.PackIdsOverride.Count > 0)
            fs.ActiveExclusionPackIds = [.. cli.PackIdsOverride];

        return new ExportFilesOptions
        {
            SourcePaths = fs.SourcePaths,
            Extensions = fs.Extensions,
            MaxDepth = fs.UnlimitedDepth ? null : fs.MaxDepth,
            ExcludedDirectories = fs.ExcludedDirectories,
            ExcludedFiles = fs.ExcludedFiles,
            IncludeGlobs = fs.IncludeGlobs,
            ActiveExclusionPackIds = fs.ActiveExclusionPackIds,
            RespectGitIgnore = fs.RespectGitIgnore,
            MaxFileSizeMb = fs.MaxFileSizeMb,
            SplitMode = fs.SplitMode,
            OutputFileCount = fs.OutputFileCount,
            MaxLinesPerOutputFile = fs.MaxLinesPerOutputFile,
            MaxTokensPerOutputFile = fs.MaxTokensPerOutputFile,
            MaxCharsPerOutputFile = fs.MaxCharsPerOutputFile,
            MaxSizeMbPerOutputFile = fs.MaxSizeMbPerOutputFile,
            MaxFilesPerChat = fs.MaxFilesPerChat,
            MaxTokensPerFile = fs.MaxTokensPerFile,
            SafetyMarginPercent = fs.SafetyMarginPercent,
            KeepFoldersTogether = fs.KeepFoldersTogether,
            IncludeFileOfMHeader = fs.IncludeFileOfMHeader,
            OutputPrefix = fs.OutputPrefix,
            OutputDirectory = fs.OutputDirectory,
            SecretMode = fs.SecretMode,
            Cleanup = fs.Cleanup,
            Format = fs.OutputFormat,
            XmlSchema = fs.XmlSchema,
            Metadata = fs.Metadata,
            SortOrder = fs.SortOrder,
            DeduplicateByHash = fs.DeduplicateByHash,
            SkipMinifiedOrGenerated = fs.SkipMinifiedOrGenerated,
            ProfileId = fs.TargetProfileId,
            ActiveProfile = profile,
            ReadingMode = fs.ReadingMode,
            LimitEnforcement = fs.LimitEnforcement,
            DeliveryMode = fs.DeliveryMode,
            RawPackCreateZip = fs.RawPackCreateZip,
            IncludeProfileTagInFilename = fs.IncludeProfileTagInFilename,
            SkipExecutableScripts = fs.SkipExecutableScripts,
            WriteManifestFile = fs.WriteManifestFile,
            RawPackNote = profile?.RawPackNote,
            SingleUserMessageTaskStyle = fs.SingleUserMessageTaskStyle,
            TaskAnchorPrefix = fs.TaskAnchorPrefix,
            LeanMarkdownHeaders = fs.LeanMarkdownHeaders,
            TreePlacement = fs.TreePlacement,
            TreeInOutput = fs.TreeInOutput,
            InstructionPlacement = fs.InstructionPlacement,
            IncludeEndMarker = fs.IncludeEndMarker,
            IncludeTruncationCheckText = fs.IncludeTruncationCheckText,
            OutputLanguage = settings.OutputLanguage,
            TaskInstructions = fs.TaskInstructions,
            ClaudeAskToQuoteFirst = fs.ClaudeAskToQuoteFirst,
            GeminiFinalConstraints = fs.GeminiFinalConstraints,
            WarnOnInstructionFiles = fs.WarnOnInstructionFiles,
            InstructionFileHandling = fs.InstructionFileHandling,
            NoSystemPromptHint = profile?.NoSystemPromptHint ?? false,
            ChatGptPlan = fs.ChatGptPlan,
            GitFilterMode = fs.GitFilterMode,
            GitSinceRef = fs.GitSinceRef,
            GitLastNCommits = fs.GitLastNCommits,
            IncludeGitDiff = fs.IncludeGitDiff,
            GitDiffSeparateFile = fs.GitDiffSeparateFile,
            SkipIfUnchanged = fs.SkipIfUnchanged,
            MaxParallelism = settings.MaxParallelism,
            TokenEstimatorKind = settings.TokenEstimator,
            SelectionsByRoot = effectiveSelections is { Count: > 0 } ? effectiveSelections : null
        };
    }

    public static async Task<int> RunSilentAsync(CliArguments cli)
    {
        AppLogger.Write(LogLevel.Info, $"Starting silent CLI export (tab={cli.Tab ?? "files"}, profile={cli.ProfileId ?? "(saved)"}, preset={cli.PresetName ?? "(none)"})...");

        var settingsService = new SettingsService();
        var settings = settingsService.Load();
        var profileService = new TargetProfileService();
        var profiles = profileService.LoadProfiles();

        if (cli.SuggestPacksOnly)
        {
            var roots = cli.Paths.Count > 0 ? cli.Paths : settings.ExportFiles.SourcePaths;
            var packService = new ExclusionPackService();
            var catalog = packService.LoadAllPacks();
            var suggestions = ExclusionPackService.DetectSuggestedPacks(roots, catalog);
            if (suggestions.Count == 0)
                Console.WriteLine("No exclusion packs detected for the provided root(s).");
            else
            {
                Console.WriteLine("Suggested exclusion packs:");
                foreach (var s in suggestions)
                    Console.WriteLine($"  - {s.PackId} ({s.PackName}) [marker: {s.MatchedMarker}]");
            }
            return 0;
        }

        if (!string.IsNullOrWhiteSpace(cli.PresetName) &&
            !settings.Presets.Any(p => p.Name.Equals(cli.PresetName, StringComparison.OrdinalIgnoreCase)))
        {
            AppLogger.Write(LogLevel.Error, $"CLI: Preset not found: \"{cli.PresetName}\"");
            return 1;
        }

        var mode = cli.Tab ?? "files";
        try
        {
            if (mode == "structure")
            {
                var ss = settings.ExportStructure;
                if (cli.Paths.Count > 0) ss.SourcePaths = [.. cli.Paths];
                if (!string.IsNullOrWhiteSpace(cli.OutputPath))
                {
                    ss.OutputFilePath = Directory.Exists(cli.OutputPath)
                        ? Path.Combine(cli.OutputPath, "Project-Structure.txt")
                        : cli.OutputPath;
                }

                var svc = new StructureExporterService();
                var res = await svc.ExportAsync(new ExportStructureOptions
                {
                    SourcePaths = ss.SourcePaths,
                    MaxDepth = ss.UnlimitedDepth ? null : ss.MaxDepth,
                    ExcludedDirectories = ss.ExcludedDirectories,
                    ExcludedFiles = ss.ExcludedFiles,
                    IncludeGlobs = ss.IncludeGlobs,
                    RespectGitIgnore = ss.RespectGitIgnore,
                    IncludeFiles = ss.IncludeFiles,
                    OutputFilePath = ss.OutputFilePath
                });
                return res.Success ? 0 : 1;
            }

            var filesOpt = BuildEffectiveFilesOptions(cli, settings, profiles);
            if (mode == "all")
            {
                var allSvc = new ExportAllService();
                var res = await allSvc.ExportAllAsync(new ExportAllOptions
                {
                    FilesOptions = filesOpt,
                    IncludeFilesInTree = settings.ExportStructure.IncludeFiles,
                    TreeInSeparateFile = filesOpt.TreePlacement == StructureTreePlacement.SeparateFile
                });
                return res.Success ? 0 : 1;
            }
            else
            {
                var fileSvc = new FileExporterService();
                var res = await fileSvc.ExportAsync(filesOpt);
                return res.Success ? 0 : 1;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write(LogLevel.Error, $"CLI export failed: {ex}");
            return 1;
        }
    }
}
