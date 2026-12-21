using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Pure-C# conflict detector and effective-settings builder.
/// Always emits non-blocking warnings with suggested one-click fixes — never silently alters user settings.
/// </summary>
public static class ExportConflictChecker
{
    public static List<ProfileWarning> DetectConflicts(
        ExportFilesOptions options,
        int estimatedTreeLines = 0)
    {
        var warnings = new List<ProfileWarning>();

        bool hasAnyPerFileLimit =
            options.MaxLinesPerOutputFile is > 0 ||
            options.MaxTokensPerOutputFile is > 0 ||
            options.MaxCharsPerOutputFile is > 0 ||
            options.MaxSizeMbPerOutputFile is > 0;

        // 1. Raw Pack selected while bundled-only formatting or limits are configured
        if (options.DeliveryMode == ExportDeliveryMode.RawPack &&
            (hasAnyPerFileLimit || options.Format != OutputFormat.PlainText))
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_RAWPACK_BUNDLED_OPTIONS",
                "Info",
                "Raw Pack copies original source files unmodified into folders (+ optional .zip); Output Format and per-file splitting limits apply to Bundled Files only.",
                "Switch to Bundled Files",
                "use_bundled_files"));
        }

        // 2. SoftWarningsOnly while per-file limits are filled
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.LimitEnforcement == LimitEnforcementMode.SoftWarningsOnly &&
            hasAnyPerFileLimit)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_SOFT_ENFORCEMENT_WITH_LIMITS",
                "Warning",
                "Per-file limits are set, but Limit Enforcement is 'SoftWarningsOnly' — files will NOT be split at those limits.",
                "Switch to Strict",
                "use_strict_enforcement"));
        }

        // 3. Fixed file count (ByFileCount) while strict per-file limits are also set
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.SplitMode == SplitMode.ByFileCount &&
            options.OutputFileCount > 1 &&
            options.LimitEnforcement == LimitEnforcementMode.Strict &&
            hasAnyPerFileLimit)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_BY_FILE_COUNT_AND_LIMITS",
                "Warning",
                $"Split Mode is 'ByFileCount ({options.OutputFileCount})', but active strict per-file limits take precedence and decide splits first.",
                "Switch to By Limits",
                "use_split_by_limits"));
        }

        // 4. ByFolder splitting combined with non-Path sort order
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.SplitMode == SplitMode.ByFolder &&
            options.SortOrder != FileSortOrder.ByPath)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_BY_FOLDER_AND_SORT",
                "Info",
                $"Split Mode 'ByFolder' groups files by directory first; Sort Order '{options.SortOrder}' applies within each folder rather than globally."));
        }

        // 5. KeepFoldersTogether combined with non-Path sort order
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.KeepFoldersTogether &&
            options.SortOrder != FileSortOrder.ByPath)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_KEEP_FOLDERS_AND_SORT",
                "Info",
                $"'Keep folders together' works best with 'ByPath' ordering (currently '{options.SortOrder}' interleaves folders).",
                "Sort By Path",
                "sort_by_path"));
        }

        // 6. Full inline tree exceeds 50% of strict MaxLinesPerOutputFile
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.TreeInOutput == TreeInOutputMode.Full &&
            options.LimitEnforcement == LimitEnforcementMode.Strict &&
            options.MaxLinesPerOutputFile is > 0 &&
            estimatedTreeLines > options.MaxLinesPerOutputFile.Value * 0.50)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_TREE_EXCEEDS_HALF_LIMIT",
                "Warning",
                $"Full inline tree (~{estimatedTreeLines:N0} lines) exceeds 50% of your {options.MaxLinesPerOutputFile.Value:N0}-line limit and will be offloaded to TREE.md.",
                "Use Separate TREE.md",
                "use_separate_tree"));
        }

        // 7. Exact list selection mode active (new files on disk will not be auto-included)
        if (options.SelectionsByRoot is { Count: > 0 } &&
            options.SelectionsByRoot.Values.Any(s => s.IsActive && s.Mode == SelectionMode.ExactList))
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_EXACT_SELECTION_MODE",
                "Info",
                "Exact list selection mode is active — new files added to disk will NOT be included automatically. Switch to Exclusion mode if you want new files included.",
                "Switch to Exclusion Mode",
                "use_exclusion_selection_mode"));
        }

        return warnings;
    }

    public static List<EffectiveSettingRow> BuildEffectiveSettings(
        ExportFilesOptions options,
        TargetProfile? activeProfile,
        IReadOnlyCollection<string>? manualOverrides = null,
        IReadOnlyCollection<string>? cliOverrides = null)
    {
        bool hasPreset = activeProfile is { IsCustom: false };
        string presetLabel = hasPreset ? $"Profile: {activeProfile!.Name}" : "Default";
        var manual = manualOverrides ?? [];
        var cli = cliOverrides ?? [];

        string SourceOf(string key, bool differsFromDefault)
        {
            if (cli.Contains(key)) return "CLI flag";
            if (manual.Contains(key)) return "Manual";
            if (hasPreset) return presetLabel;
            return differsFromDefault ? "Manual" : "Default";
        }

        var selectionDesc = "None (all matching files)";
        var selectionSource = cli.Contains("selection") ? "CLI flag" : "Default";
        if (options.SelectionsByRoot is { Count: > 0 })
        {
            var activeStates = options.SelectionsByRoot.Values.Where(s => s.IsActive).ToList();
            if (activeStates.Count > 0)
            {
                bool isExact = activeStates.Any(s => s.Mode == SelectionMode.ExactList);
                if (isExact)
                {
                    int exactCount = activeStates.Sum(s => s.ExactRelativePaths.Count);
                    selectionDesc = $"Exact list mode ({exactCount} file(s))";
                }
                else
                {
                    int exCount = activeStates.Sum(s => s.ExcludedRelativePaths.Count);
                    int inCount = activeStates.Sum(s => s.IncludedRelativePaths.Count);
                    selectionDesc = inCount > 0
                        ? $"Exclusion mode ({exCount} excluded, {inCount} included)"
                        : $"Exclusion mode ({exCount} manual exclusion(s))";
                }
                if (!cli.Contains("selection")) selectionSource = "Manual";
            }
        }

        return
        [
            new("Profile", "Active Preset", hasPreset ? activeProfile!.Name : "None / Manual", hasPreset ? presetLabel : "Default"),
            new("Selection", "Active File Selection", selectionDesc, selectionSource),
            new("Exclusions", "Exclusion Packs", options.ActiveExclusionPackIds.Count > 0 ? string.Join(", ", options.ActiveExclusionPackIds) : "None", cli.Contains("packs") ? "CLI flag" : (options.ActiveExclusionPackIds.Count > 0 ? "Manual" : "Default")),
            new("Delivery", "Delivery Mode", options.DeliveryMode.ToString(), SourceOf("deliveryMode", options.DeliveryMode != ExportDeliveryMode.BundledFiles)),
            new("Format", "Output Format", options.DeliveryMode == ExportDeliveryMode.RawPack ? "(N/A — Raw Pack)" : options.Format.ToString(), SourceOf("outputFormat", options.Format != OutputFormat.PlainText)),
            new("Format", "XML Schema", options.Format == OutputFormat.Xml ? options.XmlSchema.ToString() : "(N/A)", SourceOf("xmlSchema", options.XmlSchema != XmlSchemaKind.SimpleFileTags)),
            new("Splitting", "Split Mode", options.SplitMode.ToString(), SourceOf("splitStrategy", options.SplitMode != SplitMode.ByFileCount)),
            new("Splitting", "Limit Enforcement", options.LimitEnforcement.ToString(), SourceOf("limitEnforcement", options.LimitEnforcement != LimitEnforcementMode.Strict)),
            new("Limits", "Max Lines / File", options.MaxLinesPerOutputFile?.ToString("N0") ?? "Unlimited", SourceOf("maxLinesPerOutputFile", options.MaxLinesPerOutputFile.HasValue)),
            new("Limits", "Max Tokens / File", options.MaxTokensPerOutputFile?.ToString("N0") ?? "Unlimited", SourceOf("maxTokensPerOutputFile", options.MaxTokensPerOutputFile.HasValue)),
            new("Limits", "Max Chars / File", options.MaxCharsPerOutputFile?.ToString("N0") ?? "Unlimited", SourceOf("maxCharsPerOutputFile", options.MaxCharsPerOutputFile.HasValue)),
            new("Limits", "Max Size MB / File", options.MaxSizeMbPerOutputFile?.ToString("0.###") ?? "Unlimited", SourceOf("maxSizeMbPerOutputFile", options.MaxSizeMbPerOutputFile.HasValue)),
            new("Ordering", "Sort Order", options.SortOrder.ToString(), SourceOf("defaultSortOrder", options.SortOrder != FileSortOrder.ByPath)),
            new("Ordering", "Keep Folders Together", options.KeepFoldersTogether ? "Yes" : "No", SourceOf("keepFoldersTogether", options.KeepFoldersTogether)),
            new("Tree", "Tree in Output", options.TreeInOutput.ToString(), SourceOf("treeInOutput", options.TreeInOutput != TreeInOutputMode.None)),
            new("Markers", "File N of M Header", options.IncludeFileOfMHeader ? "On" : "Off", SourceOf("includeFileOfMHeader", options.IncludeFileOfMHeader)),
            new("Markers", "END OF EXPORT Marker", options.IncludeEndMarker ? "On" : "Off", SourceOf("includeEndMarker", options.IncludeEndMarker)),
            new("Markers", "Truncation Check Sentence", options.IncludeTruncationCheckText ? "On" : "Off", SourceOf("includeTruncationCheckText", options.IncludeTruncationCheckText)),
            new("Naming", "Profile Tag in Filename", options.IncludeProfileTagInFilename ? "On" : "Off", SourceOf("includeProfileTagInFilename", options.IncludeProfileTagInFilename)),
            new("Safety", "Skip Executable Scripts", options.SkipExecutableScripts ? "On" : "Off", SourceOf("skipExecutableScripts", options.SkipExecutableScripts))
        ];
    }
}
