using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Manages built-in (empirically calibrated 2026-12-20) and user-created Target Model Profiles
/// in %APPDATA%\ProjectExporter\profiles.json.
/// Schema v2 migration updates ONLY unverified built-in profiles and NEVER overwrites
/// user-verified ("Save to Profile") or user-created custom profiles.
/// </summary>
public sealed class TargetProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ProfilesPath { get; }

    public TargetProfileService(string? customProfilesPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customProfilesPath))
        {
            ProfilesPath = customProfilesPath;
        }
        else
        {
            ProfilesPath = Path.Combine(Defaults.GetAppDataDirectory(), "profiles.json");
        }
    }

    public List<TargetProfile> LoadProfiles(Action<LogLevel, string>? log = null)
    {
        var defaults = CreateBuiltInProfiles();

        try
        {
            if (!File.Exists(ProfilesPath))
            {
                SaveProfiles(defaults);
                return defaults;
            }

            var json = File.ReadAllText(ProfilesPath);
            var loaded = JsonSerializer.Deserialize<List<TargetProfile>>(json, JsonOptions);
            if (loaded is null || loaded.Count == 0)
            {
                log?.Invoke(LogLevel.Warning, "profiles.json was empty; falling back to built-in profiles.");
                return defaults;
            }

            var defaultsById = defaults.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
            var valid = new List<TargetProfile>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool anyMigrated = false;

            foreach (var p in loaded)
            {
                if (string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Name))
                {
                    log?.Invoke(LogLevel.Warning, "Skipped invalid profile entry (missing Id or Name) in profiles.json.");
                    continue;
                }
                if (!seenIds.Add(p.Id)) continue;

                if (MigrateProfile(p, defaultsById))
                    anyMigrated = true;

                valid.Add(p);
            }

            if (valid.Count == 0)
            {
                log?.Invoke(LogLevel.Warning, "No valid profiles found in profiles.json; falling back to built-in profiles.");
                return defaults;
            }

            if (!seenIds.Contains("none") && !seenIds.Contains("custom"))
            {
                valid.Insert(0, defaults.First(d => d.IsCustom));
                anyMigrated = true;
            }

            if (anyMigrated)
            {
                var bakPath = ProfilesPath + $".pre-v{TargetProfile.CurrentProfileSchemaVersion}.bak";
                try
                {
                    if (File.Exists(ProfilesPath) && !File.Exists(bakPath))
                        File.Copy(ProfilesPath, bakPath, overwrite: false);
                }
                catch { /* best-effort pre-migration backup */ }

                SaveProfiles(valid);
                log?.Invoke(LogLevel.Info, $"Migrated profiles.json to schema v{TargetProfile.CurrentProfileSchemaVersion} (backup saved to {Path.GetFileName(bakPath)}; preserved verified, calibrated & custom profiles).");
            }

            return valid;
        }
        catch (Exception ex)
        {
            string bakNote = string.Empty;
            try
            {
                if (File.Exists(ProfilesPath))
                {
                    var bakPath = ProfilesPath + ".bak";
                    File.Copy(ProfilesPath, bakPath, overwrite: true);
                    bakNote = $" A backup of the broken file was saved to '{bakPath}'.";
                }
            }
            catch { /* best effort backup */ }

            var msg = $"Failed to parse profiles.json ({ex.Message}); falling back to built-in profiles.{bakNote}";
            AppLogger.Write(LogLevel.Warning, msg);
            log?.Invoke(LogLevel.Warning, msg);
            return defaults;
        }
    }

    /// <summary>
    /// Migrates a single profile to the latest schema.
    /// Returns true if the profile was upgraded.
    /// NEVER overwrites values on verified (LimitsVerified=true), calibrated (MeasuredLimits!=null), or user-created profiles!
    /// </summary>
    public static bool MigrateProfile(TargetProfile p, IReadOnlyDictionary<string, TargetProfile>? builtInDefaults = null)
    {
        p.PerFileMetadata ??= new TargetProfileMetadata();
        p.HardLimitWarnings ??= new TargetProfileHardLimits();
        p.TaskTemplates ??= [];
        p.Notes ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        p.CalibrationHistory ??= [];
        p.SafetyMarginPercent = Math.Clamp(p.SafetyMarginPercent, 0, 60);

        if (p.MaxTokensPerOutputFile is null && p.DefaultTokenBudgetPerOutput is >= 100 && !p.IsCustom)
        {
            p.MaxTokensPerOutputFile = p.DefaultTokenBudgetPerOutput;
        }

        if (p.SchemaVersion < TargetProfile.CurrentProfileSchemaVersion)
        {
            // Map legacy "custom" profile entry to "none" ("None / Manual")
            if (p.IsCustom && p.Id.Equals("custom", StringComparison.OrdinalIgnoreCase))
            {
                p.Id = "none";
                p.Name = "None / Manual";
                p.Description = "No profile preset active — neutral factory defaults with full manual control.";
                p.TreeInOutput = TreeInOutputMode.None;
                p.IncludeFileOfMHeader = false;
                p.IncludeProfileTagInFilename = false;
                p.LimitEnforcement = LimitEnforcementMode.Strict;
            }
            // Only replace full defaults on UNVERIFIED, UNCALIBRATED, non-custom built-in profiles
            else if (!p.IsCustom && !p.IsUserCreated && !p.LimitsVerified && p.MeasuredLimits is null &&
                builtInDefaults is not null && builtInDefaults.TryGetValue(p.Id, out var fresh))
            {
                p.Description = fresh.Description;
                p.ReadingMode = fresh.ReadingMode;
                p.LimitEnforcement = fresh.LimitEnforcement;
                p.DeliveryMode = fresh.DeliveryMode;
                p.RawPackCreateZip = fresh.RawPackCreateZip;
                p.IncludeProfileTagInFilename = fresh.IncludeProfileTagInFilename;
                p.SkipExecutableScripts = fresh.SkipExecutableScripts;
                p.WriteManifestFile = fresh.WriteManifestFile;
                p.RawPackNote = fresh.RawPackNote;
                p.SingleUserMessageTaskStyle = fresh.SingleUserMessageTaskStyle;
                p.AskToQuoteFirst = fresh.AskToQuoteFirst;
                p.TaskAnchorPrefix = fresh.TaskAnchorPrefix;
                p.OutputFormat = fresh.OutputFormat;
                p.LeanMarkdownHeaders = fresh.LeanMarkdownHeaders;
                p.XmlSchema = fresh.XmlSchema;
                p.StructureTreePlacement = fresh.StructureTreePlacement;
                p.TreeInOutput = fresh.TreeInOutput;
                p.InstructionPlacement = fresh.InstructionPlacement;
                p.DefaultSortOrder = fresh.DefaultSortOrder;
                p.PerFileMetadata = fresh.PerFileMetadata;
                p.MaxLinesPerOutputFile = fresh.MaxLinesPerOutputFile;
                p.MaxTokensPerOutputFile = fresh.MaxTokensPerOutputFile;
                p.MaxCharsPerOutputFile = fresh.MaxCharsPerOutputFile;
                p.MaxSizeMbPerOutputFile = fresh.MaxSizeMbPerOutputFile;
                p.MaxFilesPerChat = fresh.MaxFilesPerChat;
                p.MaxTotalKbPerChat = fresh.MaxTotalKbPerChat;
                p.MaxTotalTokensPerChat = fresh.MaxTotalTokensPerChat;
                p.IncludeEndMarker = fresh.IncludeEndMarker;
                p.IncludeTruncationCheckText = fresh.IncludeTruncationCheckText;
                p.SplitStrategy = fresh.SplitStrategy;
                p.Notes = new Dictionary<string, string>(fresh.Notes, StringComparer.OrdinalIgnoreCase);
            }
            else if (p.SchemaVersion < 4 && !p.IsCustom)
            {
                // Populate ONLY brand-new v4 explicit fields on verified/calibrated/user-created profiles without touching user-saved values!
                p.LimitEnforcement = p.ReadingMode == ProfileReadingMode.InlineContext
                    ? LimitEnforcementMode.Strict
                    : LimitEnforcementMode.SoftWarningsOnly;
                p.IncludeProfileTagInFilename = true;
                if (p.NoSystemPromptHint) p.SingleUserMessageTaskStyle = true;
                if (p.Id.Equals("gemini", StringComparison.OrdinalIgnoreCase))
                {
                    if (p.XmlSchema == XmlSchemaKind.SimpleFileTags) p.XmlSchema = XmlSchemaKind.GeminiPromptContext;
                    p.TaskAnchorPrefix ??= "Based on the information above,";
                }
                else if (p.Id.Equals("manus", StringComparison.OrdinalIgnoreCase))
                {
                    p.SkipExecutableScripts = true;
                    p.WriteManifestFile = true;
                    p.RawPackNote ??= "Manus in-app viewer displays only the first ~1,500 lines (display only; full file is readable by code). Uploads expire after 48 hours.";
                }
            }

            p.SchemaVersion = TargetProfile.CurrentProfileSchemaVersion;
            return true;
        }

        return false;
    }

    public void SaveProfiles(IReadOnlyList<TargetProfile> profiles)
    {
        try
        {
            var dir = Path.GetDirectoryName(ProfilesPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(profiles, JsonOptions));
        }
        catch (Exception ex)
        {
            AppLogger.Write(LogLevel.Warning, $"Failed to save profiles.json: {ex.Message}");
        }
    }

    public List<TargetProfile> RestoreBuiltInProfiles(IEnumerable<TargetProfile>? existingProfiles = null)
    {
        var defaults = CreateBuiltInProfiles();
        if (existingProfiles is not null)
        {
            // Preserve user-created custom models when restoring built-in defaults
            var userModels = existingProfiles.Where(p => p.IsUserCreated && !p.IsCustom).ToList();
            int customIdx = defaults.FindIndex(p => p.IsCustom);
            foreach (var um in userModels)
            {
                if (customIdx >= 0) defaults.Insert(customIdx++, um);
                else defaults.Add(um);
            }
        }
        SaveProfiles(defaults);
        return defaults;
    }

    public bool RestoreSingleBuiltInProfile(IList<TargetProfile> profiles, string profileId)
    {
        var fresh = CreateBuiltInProfiles().FirstOrDefault(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (fresh is null) return false;
        int idx = profiles.ToList().FindIndex(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) profiles[idx] = fresh;
        else profiles.Insert(0, fresh);
        SaveProfiles([.. profiles]);
        return true;
    }

    public TargetProfile AddModel(IList<TargetProfile> profiles, string name, TargetProfile cloneFrom)
    {
        var cloned = DeepClone(cloneFrom);
        cloned.Name = name.Trim();
        cloned.Id = GenerateUniqueId(profiles, cloned.Name);
        cloned.IsCustom = false;
        cloned.IsUserCreated = true;
        cloned.SchemaVersion = TargetProfile.CurrentProfileSchemaVersion;
        cloned.Description = $"Custom model profile cloned from {cloneFrom.Name}.";

        int customIdx = profiles.ToList().FindIndex(p => p.IsCustom);
        if (customIdx >= 0) profiles.Insert(customIdx, cloned);
        else profiles.Add(cloned);

        SaveProfiles([.. profiles]);
        return cloned;
    }

    public TargetProfile DuplicateModel(IList<TargetProfile> profiles, TargetProfile source, string? newName = null)
        => AddModel(profiles, string.IsNullOrWhiteSpace(newName) ? $"{source.Name} (Copy)" : newName.Trim(), source);

    public void RenameModel(IList<TargetProfile> profiles, TargetProfile profile, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        profile.Name = newName.Trim();
        SaveProfiles([.. profiles]);
    }

    public bool DeleteModel(IList<TargetProfile> profiles, TargetProfile profile)
    {
        if (profile.IsCustom) return false;
        bool removed = profiles.Remove(profile);
        if (removed) SaveProfiles([.. profiles]);
        return removed;
    }

    public void ExportProfileToJson(TargetProfile profile, string filePath)
        => File.WriteAllText(filePath, JsonSerializer.Serialize(profile, JsonOptions));

    public TargetProfile ImportProfileFromJson(IList<TargetProfile> profiles, string filePath)
    {
        var json = File.ReadAllText(filePath);
        var imported = JsonSerializer.Deserialize<TargetProfile>(json, JsonOptions)
                       ?? throw new InvalidDataException("JSON file did not contain a valid TargetProfile.");
        if (string.IsNullOrWhiteSpace(imported.Name))
            throw new InvalidDataException("Imported profile is missing a Name.");

        MigrateProfile(imported);
        imported.IsCustom = false;
        imported.IsUserCreated = true;

        if (string.IsNullOrWhiteSpace(imported.Id) ||
            profiles.Any(p => p.Id.Equals(imported.Id, StringComparison.OrdinalIgnoreCase)))
        {
            imported.Id = GenerateUniqueId(profiles, imported.Name);
        }

        int customIdx = profiles.ToList().FindIndex(p => p.IsCustom);
        if (customIdx >= 0) profiles.Insert(customIdx, imported);
        else profiles.Add(imported);

        SaveProfiles([.. profiles]);
        return imported;
    }

    private static TargetProfile DeepClone(TargetProfile source)
        => JsonSerializer.Deserialize<TargetProfile>(JsonSerializer.Serialize(source, JsonOptions), JsonOptions)!;

    private static string GenerateUniqueId(IList<TargetProfile> existing, string name)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
        if (string.IsNullOrEmpty(slug)) slug = "model";
        var candidate = slug;
        int n = 2;
        while (existing.Any(p => p.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = $"{slug}_{n++}";
        return candidate;
    }

    public static List<TargetProfile> CreateBuiltInProfiles() =>
    [
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "deepseek",
            Name = "DeepSeek (Chat App)",
            Description = "Inline-context chat app (truncated ~50 KB in real tests). Lean Markdown, 40 KB / 1,200 lines / 12k tok defaults — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.InlineContext,
            LimitEnforcement = LimitEnforcementMode.Strict,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            IncludeProfileTagInFilename = true,
            SingleUserMessageTaskStyle = true,
            OutputFormat = OutputFormat.Markdown,
            LeanMarkdownHeaders = true,
            StructureTreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts,
            InstructionPlacement = InstructionPlacement.StartAndEnd,
            DefaultSortOrder = FileSortOrder.ByImportance,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = false, IncludeLines = false },
            MaxLinesPerOutputFile = 1200,
            MaxTokensPerOutputFile = 12_000,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 0.04, // ~40 KB
            MaxFilesPerChat = 50,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = true,
            IncludeTruncationCheckText = true,
            SplitStrategy = SplitMode.ByMaxTokens,
            NoSystemPromptHint = true,
            TaskTemplates =
            [
                "Review this code and provide concise, actionable fixes.",
                "Identify bugs and edge cases with exact file paths.",
                "Summarize the project architecture and module boundaries."
            ],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "inline-context: DeepSeek chat injects uploaded file text directly and truncates around ~50 KB (~6% of 861 KB in real test). Per-file limits apply strictly.",
                ["outputFormat"] = "Lean Markdown (minimal ### path headers, no extra metadata) maximizes real code per 40 KB file.",
                ["limits"] = "Rough, measured 2026-12-20, calibrate: 40 KB / 1,200 lines / 12k tokens per file, optional info 50 files/chat.",
                ["structureTreePlacement"] = "Directories-only tree capped at 10% of file 1's line limit + full TREE.md separately; never repeated in file 2+."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "gemini",
            Name = "Gemini (App)",
            Description = "Inline-context app (cut mid-file ~8,814 lines / ~90k tok in real test). Single structure, 60k tok / 5,000 lines / 250 KB — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.InlineContext,
            LimitEnforcement = LimitEnforcementMode.Strict,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            IncludeProfileTagInFilename = true,
            TaskAnchorPrefix = "Based on the information above,",
            OutputFormat = OutputFormat.Xml,
            XmlSchema = XmlSchemaKind.GeminiPromptContext,
            StructureTreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts,
            InstructionPlacement = InstructionPlacement.End,
            DefaultSortOrder = FileSortOrder.ByImportance,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = true, IncludeLines = true },
            MaxLinesPerOutputFile = 5000,
            MaxTokensPerOutputFile = 60_000,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 0.25, // ~250 KB
            MaxFilesPerChat = null,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = true,
            IncludeTruncationCheckText = true,
            SplitStrategy = SplitMode.ByMaxTokens,
            TaskTemplates =
            [
                "Review the entire codebase for bugs, design flaws, and simplification opportunities.",
                "Find bugs and trace root causes across the files provided.",
                "Explain the full system architecture, dependencies, and entry points."
            ],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "inline-context: Gemini app cut at ~8,814 lines (~90k est. tokens) in real testing. Per-file limits apply strictly.",
                ["outputFormat"] = "Single consistent structure only (pure XML or pure Markdown, never mixed).",
                ["limits"] = "Rough, measured 2026-12-20, calibrate: 60k tokens / 5,000 lines / 250 KB per file.",
                ["instructionPlacement"] = "Context first, task last starting with 'Based on the information above,' and constraints on the final line."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "chatgpt",
            Name = "ChatGPT (Sandbox Tool)",
            Description = "Sandbox-tool app (reads files with code, no truncation). Default: Raw Pack ZIP preserving original folder structure — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.SandboxTool,
            LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly,
            DeliveryMode = ExportDeliveryMode.RawPack,
            RawPackCreateZip = true,
            IncludeProfileTagInFilename = true,
            OutputFormat = OutputFormat.MarkdownXmlHybrid,
            XmlSchema = XmlSchemaKind.SimpleFileTags,
            StructureTreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.Full,
            InstructionPlacement = InstructionPlacement.StartAndEndShort,
            DefaultSortOrder = FileSortOrder.ByPath,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = true, IncludeLines = true },
            MaxLinesPerOutputFile = null,
            MaxTokensPerOutputFile = null,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 1.0, // Soft warning above 1 MB for single-file outputs
            MaxFilesPerChat = null,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = false,
            IncludeTruncationCheckText = false,
            SplitStrategy = SplitMode.ByMaxSizeMb,
            WarnOnInstructionFiles = true,
            TaskTemplates =
            [
                "Inspect MANIFEST.md first, then read the relevant files in the archive to review this codebase.",
                "Find bugs, null-safety issues, or performance bottlenecks in this project.",
                "Explain the architecture and how the main components interact."
            ],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "sandbox-tool: ChatGPT stores uploads in a code sandbox and reads them via Python/tools with no inline truncation. Raw Pack ZIP is cleaner than one giant XML.",
                ["outputFormat"] = "Defaults to Raw Pack ZIP (+ MANIFEST.md & TASK.md). Markdown+XML hybrid remains available for single-file output.",
                ["limits"] = "Rough, measured 2026-12-20, calibrate: soft warning above 1 MB for single-file outputs.",
                ["warnOnInstructionFiles"] = "Warns when repo instruction files (AGENTS.md, .cursorrules, copilot-instructions.md) are present."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "manus",
            Name = "Manus (Sandbox Tool)",
            Description = "Sandbox-tool agent. Default: Raw Pack + MANIFEST.md + TASK.md (viewer displays ~1,500 lines, file is fully readable by code) — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.SandboxTool,
            LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly,
            DeliveryMode = ExportDeliveryMode.RawPack,
            RawPackCreateZip = true,
            IncludeProfileTagInFilename = true,
            SkipExecutableScripts = true,
            WriteManifestFile = true,
            RawPackNote = "Manus in-app viewer displays only the first ~1,500 lines (display only; full file is readable by code). Uploads expire after 48 hours.",
            OutputFormat = OutputFormat.Markdown,
            XmlSchema = XmlSchemaKind.SimpleFileTags,
            StructureTreePlacement = StructureTreePlacement.SeparateFile,
            TreeInOutput = TreeInOutputMode.SeparateManifestFile,
            InstructionPlacement = InstructionPlacement.SeparateFile,
            DefaultSortOrder = FileSortOrder.ByPath,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = true, IncludeLines = true },
            MaxLinesPerOutputFile = null,
            MaxTokensPerOutputFile = null,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 1.0,
            MaxFilesPerChat = null,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = false,
            IncludeTruncationCheckText = false,
            SplitStrategy = SplitMode.ByFolder,
            TaskTemplates =
            [
                "Inspect MANIFEST.md first, then open only the relevant source files to review the codebase.",
                "Use MANIFEST.md to locate the relevant modules and diagnose the bug."
            ],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "sandbox-tool: Manus reads uploaded files from its workspace via code. Note: its in-app viewer displays only the first ~1,500 lines (display only; full file is readable).",
                ["limits"] = "Rough, measured 2026-12-20, calibrate. Never includes script/executable files; uploads expire after 48 hours."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "claude",
            Name = "Claude (Sandbox Tool)",
            Description = "Sandbox-tool chat app (observed OK at 861 KB with no truncation). Anthropic <documents> XML default, Raw Pack available — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.SandboxTool,
            LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            RawPackCreateZip = true,
            IncludeProfileTagInFilename = true,
            OutputFormat = OutputFormat.Xml,
            XmlSchema = XmlSchemaKind.ClaudeDocuments,
            StructureTreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.Full,
            InstructionPlacement = InstructionPlacement.End,
            DefaultSortOrder = FileSortOrder.ByPath,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = true, IncludeLines = true },
            MaxLinesPerOutputFile = null,
            MaxTokensPerOutputFile = null,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 1.0, // Soft warning above 1 MB
            MaxFilesPerChat = null,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = false,
            IncludeTruncationCheckText = false,
            SplitStrategy = SplitMode.ByMaxSizeMb,
            TaskTemplates =
            [
                "Review this codebase for architecture, security, and maintainability issues.",
                "Find potential bugs, race conditions, and edge-case failures in the documents above.",
                "Explain the architecture, data flow, and key abstractions of this project."
            ],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "sandbox-tool: Observed OK at 861 KB (20,976 lines) with no truncation. Soft warning above 1 MB; Raw Pack is also available.",
                ["outputFormat"] = "Anthropic <documents> XML schema by default; switch to Raw Pack if you prefer a ZIP with original folder structure.",
                ["limits"] = "Rough, measured 2026-12-20, calibrate: soft warning above 1 MB."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "generic",
            Name = "Generic (Inline Context)",
            Description = "Conservative inline-context baseline: 60 KB / 1,500 lines per file, importance ordering, end markers — rough, measured 2026-12-20, calibrate.",
            LimitsVerified = false,
            ReadingMode = ProfileReadingMode.InlineContext,
            LimitEnforcement = LimitEnforcementMode.Strict,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            IncludeProfileTagInFilename = true,
            OutputFormat = OutputFormat.Xml,
            XmlSchema = XmlSchemaKind.SimpleFileTags,
            StructureTreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts,
            InstructionPlacement = InstructionPlacement.End,
            DefaultSortOrder = FileSortOrder.ByImportance,
            UseRelativePaths = true,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = true, IncludeLines = true },
            MaxLinesPerOutputFile = 1500,
            MaxTokensPerOutputFile = null,
            MaxCharsPerOutputFile = null,
            MaxSizeMbPerOutputFile = 0.06, // ~60 KB
            MaxFilesPerChat = null,
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = true,
            IncludeTruncationCheckText = true,
            SplitStrategy = SplitMode.ByMaxTokens,
            TaskTemplates = ["Review this codebase and suggest improvements.", "Find bugs and potential edge cases."],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["readingMode"] = "inline-context: Conservative limits (60 KB / 1,500 lines) safe for unknown chat apps.",
                ["limits"] = "Rough, measured 2026-12-20, calibrate."
            }
        },
        new TargetProfile
        {
            SchemaVersion = TargetProfile.CurrentProfileSchemaVersion,
            Id = "none",
            Name = "None / Manual",
            Description = "No profile preset active — neutral factory defaults with full manual control.",
            IsCustom = true,
            LimitsVerified = true,
            ReadingMode = ProfileReadingMode.InlineContext,
            LimitEnforcement = LimitEnforcementMode.Strict,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            IncludeProfileTagInFilename = false,
            SkipExecutableScripts = false,
            WriteManifestFile = false,
            SingleUserMessageTaskStyle = false,
            AskToQuoteFirst = false,
            TaskAnchorPrefix = null,
            OutputFormat = OutputFormat.PlainText,
            XmlSchema = XmlSchemaKind.SimpleFileTags,
            StructureTreePlacement = StructureTreePlacement.None,
            TreeInOutput = TreeInOutputMode.None,
            InstructionPlacement = InstructionPlacement.End,
            DefaultSortOrder = FileSortOrder.ByPath,
            UseRelativePaths = false,
            PerFileMetadata = new TargetProfileMetadata { IncludeTokens = false, IncludeLines = false },
            SafetyMarginPercent = 20,
            IncludeFileOfMHeader = false,
            IncludeEndMarker = false,
            IncludeTruncationCheckText = false,
            SplitStrategy = SplitMode.ByFileCount,
            TaskTemplates = ["Review this codebase.", "Find bugs.", "Explain architecture."],
            Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["general"] = "No profile preset is applied; every setting uses neutral factory defaults unless you change it."
            }
        }
    ];
}
