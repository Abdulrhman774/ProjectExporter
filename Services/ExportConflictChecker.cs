using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Pure-C# conflict detector and effective-settings builder.
/// Uses LocalizationService templates (never concatenates sentences or raw enum names).
/// Always emits non-blocking warnings with suggested one-click fixes — never silently alters user settings.
/// </summary>
public static class ExportConflictChecker
{
    private static string EnumLabel<TEnum>(TEnum val) where TEnum : struct, Enum
    {
        var key = $"enum.{typeof(TEnum).Name}.{val}";
        var loc = LocalizationService.Instance.Get(key);
        return loc == key ? val.ToString() : loc;
    }

    public static List<ProfileWarning> DetectConflicts(
        ExportFilesOptions options,
        int estimatedTreeLines = 0)
    {
        var loc = LocalizationService.Instance;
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
                loc["conflict.rawpack_bundled"],
                loc["conflict.fix_bundled"],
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
                loc["conflict.soft_with_limits"],
                loc["conflict.fix_strict"],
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
                loc.Format("conflict.by_count_with_limits", options.OutputFileCount),
                loc["conflict.fix_by_limits"],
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
                loc.Format("conflict.by_folder_sort", EnumLabel(options.SortOrder))));
        }

        // 5. KeepFoldersTogether combined with non-Path sort order
        if (options.DeliveryMode == ExportDeliveryMode.BundledFiles &&
            options.KeepFoldersTogether &&
            options.SortOrder != FileSortOrder.ByPath)
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_KEEP_FOLDERS_AND_SORT",
                "Info",
                loc.Format("conflict.keep_folders_sort", EnumLabel(options.SortOrder)),
                loc["conflict.fix_sort_path"],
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
                loc.Format("conflict.tree_half_limit", estimatedTreeLines.ToString("N0"), options.MaxLinesPerOutputFile.Value.ToString("N0")),
                loc["conflict.fix_separate_tree"],
                "use_separate_tree"));
        }

        // 7. Exact list selection mode active (new files on disk will not be auto-included)
        if (options.SelectionsByRoot is { Count: > 0 } &&
            options.SelectionsByRoot.Values.Any(s => s.IsActive && s.Mode == SelectionMode.ExactList))
        {
            warnings.Add(new ProfileWarning(
                "CONFLICT_EXACT_SELECTION_MODE",
                "Info",
                loc["conflict.exact_selection"],
                loc["conflict.fix_exclusion_mode"],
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
        var loc = LocalizationService.Instance;
        bool hasPreset = activeProfile is { IsCustom: false };
        string presetLabel = hasPreset ? loc.Format("eff.src_profile", activeProfile!.Name) : loc["eff.src_default"];
        var manual = manualOverrides ?? [];
        var cli = cliOverrides ?? [];

        string SourceOf(string key, bool differsFromDefault)
        {
            if (cli.Contains(key)) return loc["eff.src_cli"];
            if (manual.Contains(key)) return loc["eff.src_manual"];
            if (hasPreset) return presetLabel;
            return differsFromDefault ? loc["eff.src_manual"] : loc["eff.src_default"];
        }

        var selectionDesc = loc["eff.val_none_all"];
        var selectionSource = cli.Contains("selection") ? loc["eff.src_cli"] : loc["eff.src_default"];
        if (options.SelectionsByRoot is { Count: > 0 })
        {
            var activeStates = options.SelectionsByRoot.Values.Where(s => s.IsActive).ToList();
            if (activeStates.Count > 0)
            {
                bool isExact = activeStates.Any(s => s.Mode == SelectionMode.ExactList);
                if (isExact)
                {
                    int exactCount = activeStates.Sum(s => s.ExactRelativePaths.Count);
                    selectionDesc = loc.Format("eff.val_exact_sel", exactCount);
                }
                else
                {
                    int exCount = activeStates.Sum(s => s.ExcludedRelativePaths.Count);
                    int inCount = activeStates.Sum(s => s.IncludedRelativePaths.Count);
                    selectionDesc = inCount > 0
                        ? loc.Format("eff.val_excl_incl_sel", exCount, inCount)
                        : loc.Format("eff.val_excl_sel", exCount);
                }
                if (!cli.Contains("selection")) selectionSource = loc["eff.src_manual"];
            }
        }

        return
        [
            new(loc["eff.cat_profile"], loc["eff.field_active_preset"], hasPreset ? activeProfile!.Name : loc["files.profile_none_name"], hasPreset ? presetLabel : loc["eff.src_default"]),
            new(loc["eff.cat_selection"], loc["eff.field_active_selection"], selectionDesc, selectionSource),
            new(loc["eff.cat_exclusions"], loc["eff.field_exclusion_packs"], options.ActiveExclusionPackIds.Count > 0 ? string.Join(", ", options.ActiveExclusionPackIds) : loc["eff.val_none"], cli.Contains("packs") ? loc["eff.src_cli"] : (options.ActiveExclusionPackIds.Count > 0 ? loc["eff.src_manual"] : loc["eff.src_default"])),
            new(loc["eff.cat_delivery"], loc["files.delivery_mode"], EnumLabel(options.DeliveryMode), SourceOf("deliveryMode", options.DeliveryMode != ExportDeliveryMode.BundledFiles)),
            new(loc["eff.cat_format"], loc["files.output_format"], options.DeliveryMode == ExportDeliveryMode.RawPack ? loc["eff.val_na_rawpack"] : EnumLabel(options.Format), SourceOf("outputFormat", options.Format != OutputFormat.PlainText)),
            new(loc["eff.cat_format"], loc["files.xml_schema"], options.Format == OutputFormat.Xml ? EnumLabel(options.XmlSchema) : loc["eff.val_na"], SourceOf("xmlSchema", options.XmlSchema != XmlSchemaKind.SimpleFileTags)),
            new(loc["eff.cat_splitting"], loc["files.split_mode"], EnumLabel(options.SplitMode), SourceOf("splitStrategy", options.SplitMode != SplitMode.ByFileCount)),
            new(loc["eff.cat_splitting"], loc["files.limit_enforcement"], EnumLabel(options.LimitEnforcement), SourceOf("limitEnforcement", options.LimitEnforcement != LimitEnforcementMode.Strict)),
            new(loc["eff.cat_limits"], loc["files.max_lines"], options.MaxLinesPerOutputFile.HasValue ? loc.FormatDigitsOrPlain(options.MaxLinesPerOutputFile.Value.ToString("N0")) : loc["eff.val_unlimited"], SourceOf("maxLinesPerOutputFile", options.MaxLinesPerOutputFile.HasValue)),
            new(loc["eff.cat_limits"], loc["files.max_tokens"], options.MaxTokensPerOutputFile.HasValue ? loc.FormatDigitsOrPlain(options.MaxTokensPerOutputFile.Value.ToString("N0")) : loc["eff.val_unlimited"], SourceOf("maxTokensPerOutputFile", options.MaxTokensPerOutputFile.HasValue)),
            new(loc["eff.cat_limits"], loc["files.max_chars"], options.MaxCharsPerOutputFile.HasValue ? loc.FormatDigitsOrPlain(options.MaxCharsPerOutputFile.Value.ToString("N0")) : loc["eff.val_unlimited"], SourceOf("maxCharsPerOutputFile", options.MaxCharsPerOutputFile.HasValue)),
            new(loc["eff.cat_limits"], loc["files.max_output_mb_label"], options.MaxSizeMbPerOutputFile.HasValue ? loc.FormatDigitsOrPlain(options.MaxSizeMbPerOutputFile.Value.ToString("0.###")) : loc["eff.val_unlimited"], SourceOf("maxSizeMbPerOutputFile", options.MaxSizeMbPerOutputFile.HasValue)),
            new(loc["eff.cat_ordering"], loc["files.file_ordering"], EnumLabel(options.SortOrder), SourceOf("defaultSortOrder", options.SortOrder != FileSortOrder.ByPath)),
            new(loc["eff.cat_ordering"], loc["files.keep_folders"], options.KeepFoldersTogether ? loc["eff.val_yes"] : loc["eff.val_no"], SourceOf("keepFoldersTogether", options.KeepFoldersTogether)),
            new(loc["eff.cat_tree"], loc["files.tree_in_output"], EnumLabel(options.TreeInOutput), SourceOf("treeInOutput", options.TreeInOutput != TreeInOutputMode.None)),
            new(loc["eff.cat_markers"], loc["files.include_file_of_m"], options.IncludeFileOfMHeader ? loc["eff.val_on"] : loc["eff.val_off"], SourceOf("includeFileOfMHeader", options.IncludeFileOfMHeader)),
            new(loc["eff.cat_markers"], loc["files.include_end_marker"], options.IncludeEndMarker ? loc["eff.val_on"] : loc["eff.val_off"], SourceOf("includeEndMarker", options.IncludeEndMarker)),
            new(loc["eff.cat_markers"], loc["files.include_truncation_check"], options.IncludeTruncationCheckText ? loc["eff.val_on"] : loc["eff.val_off"], SourceOf("includeTruncationCheckText", options.IncludeTruncationCheckText)),
            new(loc["eff.cat_naming"], loc["files.include_profile_tag"], options.IncludeProfileTagInFilename ? loc["eff.val_on"] : loc["eff.val_off"], SourceOf("includeProfileTagInFilename", options.IncludeProfileTagInFilename)),
            new(loc["eff.cat_safety"], loc["files.skip_scripts"], options.SkipExecutableScripts ? loc["eff.val_on"] : loc["eff.val_off"], SourceOf("skipExecutableScripts", options.SkipExecutableScripts))
        ];
    }
}
