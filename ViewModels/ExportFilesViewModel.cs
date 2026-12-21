using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using ProjectExporter.Models;
using ProjectExporter.Services;

namespace ProjectExporter.ViewModels;

public sealed record TokenBudgetPreset(string Label, int? Tokens)
{
    public override string ToString() => Label;
}

public sealed record SourcePathItem(string Path, string GitBadge)
{
    public bool HasGitBadge => !string.IsNullOrEmpty(GitBadge);
}

public sealed class ExclusionPackItemVm : ObservableObject
{
    public ExclusionPackDefinition Definition { get; }
    public string Id => Definition.Id;
    public string LocalizedName
    {
        get
        {
            var key = $"pack.{Definition.Id}.name";
            var loc = LocalizationService.Instance.Get(key);
            return loc == key ? Definition.Name : loc;
        }
    }
    public string Name => IsSubpack ? $"↳ {LocalizedName}" : LocalizedName;
    public string Tooltip
    {
        get
        {
            var descKey = $"pack.{Definition.Id}.desc";
            var locDesc = LocalizationService.Instance.Get(descKey);
            var effectiveDesc = locDesc == descKey ? Definition.Description : locDesc;
            var parts = new List<string>();
            var loc = LocalizationService.Instance;
            if (!string.IsNullOrWhiteSpace(effectiveDesc)) parts.Add(effectiveDesc);
            if (Definition.Directories.Count > 0) parts.Add($"{loc["pack.tip_dirs"]}: {string.Join(", ", Definition.Directories)}");
            if (Definition.AnchoredOnly.Count > 0) parts.Add($"{loc["pack.tip_anchored"]}: {string.Join(", ", Definition.AnchoredOnly)}");
            if (Definition.Files.Count > 0) parts.Add($"{loc["pack.tip_files"]}: {string.Join(", ", Definition.Files)}");
            if (Definition.Markers.Count > 0) parts.Add($"{loc["pack.tip_markers"]}: {string.Join(", ", Definition.Markers)}");
            return string.Join("\n", parts);
        }
    }
    public bool IsSubpack { get; }
    public bool IsSuggestOnly => Definition.SuggestOnly;

    public void RefreshLocalizedLabels()
    {
        OnPropertyChanged(nameof(LocalizedName));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Tooltip));
    }

    private bool _isEnabled;
    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    private string _previewText = string.Empty;
    public string PreviewText
    {
        get => _previewText;
        set { if (SetProperty(ref _previewText, value)) OnPropertyChanged(nameof(HasPreviewText)); }
    }

    public bool HasPreviewText => !string.IsNullOrWhiteSpace(PreviewText);

    public ExclusionPackItemVm(ExclusionPackDefinition def, bool isSubpack)
    {
        Definition = def;
        IsSubpack = isSubpack;
    }
}

public sealed class ExportFilesViewModel : ObservableObject
{
    private readonly GitService _gitService = new();
    private bool _isApplyingProfile;
    private readonly HashSet<string> _manualOverrides = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<string> SourcePaths { get; } = [];
    public ObservableCollection<SourcePathItem> SourcePathItems { get; } = [];
    public ObservableCollection<string> Extensions { get; } = [];
    public ObservableCollection<string> ExcludedDirectories { get; } = [];
    public ObservableCollection<string> ExcludedFiles { get; } = [];
    public ObservableCollection<string> IncludeGlobs { get; } = [];
    public ObservableCollection<TargetProfile> TargetProfiles { get; } = [];
    public ObservableCollection<string> TaskTemplates { get; } = [];
    public ObservableCollection<ExclusionPackItemVm> ExclusionPacks { get; } = [];
    public ObservableCollection<string> ActivePackTaggedChips { get; } = [];
    public IReadOnlyList<ExclusionPackDefinition> LoadedPackCatalog { get; private set; } = [];
    public Dictionary<string, List<string>> DismissedPackSuggestionsByRoot { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasActivePackChips => ActivePackTaggedChips.Count > 0;
    public string ExclusionPacksHeaderSummary =>
        LocalizationService.Instance.Format("banner.packs_expander", ExclusionPacks.Count(p => p.IsEnabled));

    public void RefreshLocalizedStrings()
    {
        foreach (var p in ExclusionPacks) p.RefreshLocalizedLabels();
        SyncActivePackChips();
        NotifySelectionChanged();
        NotifyOverridePropertiesChanged();
        OnPropertyChanged(nameof(ProfileExpanderHeader));
        OnPropertyChanged(nameof(ExclusionPacksHeaderSummary));
        OnPropertyChanged(nameof(EffectiveTokenBudgetDisplay));
        OnPropertyChanged(nameof(OverriddenFieldsSummary));
        OnPropertyChanged(nameof(CompactProfileSummary));
        OnPropertyChanged(nameof(LimitsStatusBadge));
        OnPropertyChanged(nameof(SelectedProfileLocalizedDescription));
        OnPropertyChanged(nameof(SourcePathsCountDisplay));
        OnPropertyChanged(nameof(ExportAllSummaryLine));
        OnPropertyChanged(nameof(ExportAllOutputDirLine));
        OnPropertyChanged(nameof(MaxLinesNote));
        OnPropertyChanged(nameof(MaxCharsNote));
        OnPropertyChanged(nameof(MaxSizeMbNote));
        OnPropertyChanged(nameof(MaxFilesPerChatNote));
        OnPropertyChanged(nameof(MaxTotalKbPerChatNote));
        OnPropertyChanged(nameof(MaxTotalTokensPerChatNote));
        OnPropertyChanged(nameof(IncludeEndMarkerNote));
        OnPropertyChanged(nameof(IncludeTruncationCheckNote));
        foreach (var p in TargetProfiles) p.RefreshLocalizedDisplay();
        NotifyProfileStateChanged();
    }

    public event Action? ExclusionPacksChanged;

    public void LoadExclusionPacks(IReadOnlyList<ExclusionPackDefinition> catalog, IEnumerable<string>? activeIds = null)
    {
        LoadedPackCatalog = catalog;
        var activeSet = new HashSet<string>(activeIds ?? GetActivePackIds(), StringComparer.OrdinalIgnoreCase);
        ExclusionPacks.Clear();

        foreach (var p in catalog)
        {
            var vm = new ExclusionPackItemVm(p, isSubpack: false) { IsEnabled = activeSet.Contains(p.Id) };
            vm.PropertyChanged += OnPackItemChanged;
            ExclusionPacks.Add(vm);
            foreach (var sub in p.Subpacks)
            {
                var svm = new ExclusionPackItemVm(sub, isSubpack: true) { IsEnabled = activeSet.Contains(sub.Id) };
                svm.PropertyChanged += OnPackItemChanged;
                ExclusionPacks.Add(svm);
            }
        }
        SyncActivePackChips();
    }

    private void OnPackItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExclusionPackItemVm.IsEnabled))
        {
            SyncActivePackChips();
            ExclusionPacksChanged?.Invoke();
        }
    }

    public List<string> GetActivePackIds() =>
        ExclusionPacks.Where(p => p.IsEnabled).Select(p => p.Id).ToList();

    public void SetActivePackIds(IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        foreach (var p in ExclusionPacks)
            p.IsEnabled = set.Contains(p.Id);
        SyncActivePackChips();
    }

    public List<string> ClearActivePacksAndGetSnapshot()
    {
        var prev = GetActivePackIds();
        foreach (var p in ExclusionPacks) p.IsEnabled = false;
        SyncActivePackChips();
        return prev;
    }

    public void SyncActivePackChips()
    {
        ActivePackTaggedChips.Clear();
        foreach (var p in ExclusionPacks.Where(x => x.IsEnabled))
        {
            var tag = p.Definition.Name;
            foreach (var d in p.Definition.Directories) ActivePackTaggedChips.Add($"{d}/ [{tag}]");
            foreach (var a in p.Definition.AnchoredOnly) ActivePackTaggedChips.Add($"/{a}/ [{tag}]");
            foreach (var f in p.Definition.Files) ActivePackTaggedChips.Add($"{f} [{tag}]");
        }
        OnPropertyChanged(nameof(HasActivePackChips));
        OnPropertyChanged(nameof(ExclusionPacksHeaderSummary));
    }

    // ==================== UNIFIED PER-ROOT SELECTION STATE (PHASE 2) ====================
    public Dictionary<string, RootSelectionState> SelectionsByRoot { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    private int _lastScannedTotalCount;
    private int _lastSelectedCount;

    public bool HasActiveSelection => SelectionResolver.HasAnyActiveSelection(SelectionsByRoot, SourcePaths);

    public SelectionMode ActiveSelectionMode
    {
        get
        {
            foreach (var r in SourcePaths)
            {
                if (SelectionResolver.TryGetRootState(SelectionsByRoot, r, out var st) && st is { IsActive: true, Mode: SelectionMode.ExactList })
                    return SelectionMode.ExactList;
            }
            return SelectionMode.Exclusion;
        }
    }

    public string SelectionModeButtonText => ActiveSelectionMode == SelectionMode.ExactList
        ? LocalizationService.Instance.Get("banner.selection_mode_exact")
        : LocalizationService.Instance.Get("banner.selection_mode_exclusion");

    public string SelectionBannerText
    {
        get
        {
            if (!HasActiveSelection) return string.Empty;
            var activeStates = SourcePaths
                .Select(r => SelectionResolver.TryGetRootState(SelectionsByRoot, r, out var st) ? st : null)
                .Where(st => st is { IsActive: true })
                .Cast<RootSelectionState>()
                .ToList();

            if (ActiveSelectionMode == SelectionMode.ExactList)
            {
                int exactCount = activeStates.Sum(s => s.ExactRelativePaths.Count);
                return LocalizationService.Instance.Format("banner.selection_exact", exactCount);
            }

            int excluded = activeStates.Sum(s => s.ExcludedRelativePaths.Count);
            if (_lastScannedTotalCount > 0)
                return LocalizationService.Instance.Format("banner.selection_exclusion", _lastSelectedCount, _lastScannedTotalCount, excluded);
            return LocalizationService.Instance.Format("banner.selection_exclusion", 0, 0, excluded);
        }
    }

    public void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(HasActiveSelection));
        OnPropertyChanged(nameof(ActiveSelectionMode));
        OnPropertyChanged(nameof(SelectionModeButtonText));
        OnPropertyChanged(nameof(SelectionBannerText));
    }

    public void UpdatePreviewCounts(int selectedCount, int totalCount)
    {
        _lastSelectedCount = selectedCount;
        _lastScannedTotalCount = totalCount;
        NotifySelectionChanged();
    }

    public void SyncSelectionFromPreview(IReadOnlyList<ScannedFileItem> previewItems, bool updateKnownSnapshot = false)
    {
        var byRoot = previewItems.GroupBy(
            f => SelectionResolver.NormalizeRootKey(string.IsNullOrWhiteSpace(f.RootPath) ? Path.GetDirectoryName(f.FullPath) ?? "" : f.RootPath),
            StringComparer.OrdinalIgnoreCase);

        foreach (var group in byRoot)
        {
            var rk = group.Key;
            if (string.IsNullOrEmpty(rk)) continue;
            if (!SelectionsByRoot.TryGetValue(rk, out var state))
            {
                state = new RootSelectionState { Mode = SelectionMode.Exclusion };
                SelectionsByRoot[rk] = state;
            }

            if (updateKnownSnapshot)
                state.KnownRelativePaths = [.. group.Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)];

            if (state.Mode == SelectionMode.ExactList)
            {
                state.ExactRelativePaths = [.. group.Where(f => f.IsSelected).Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)];
            }
            else
            {
                state.ExcludedRelativePaths = [.. group.Where(f => !f.IsSelected).Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)];
                foreach (var item in group) item.IsManuallyExcluded = !item.IsSelected;
            }
            state.LastUpdatedUtc = DateTime.UtcNow;
        }

        _lastScannedTotalCount = previewItems.Count;
        _lastSelectedCount = previewItems.Count(f => f.IsSelected);
        NotifySelectionChanged();
    }

    public void SwitchToExactListFromPreview(IReadOnlyList<ScannedFileItem> previewItems)
    {
        var byRoot = previewItems.GroupBy(
            f => SelectionResolver.NormalizeRootKey(string.IsNullOrWhiteSpace(f.RootPath) ? Path.GetDirectoryName(f.FullPath) ?? "" : f.RootPath),
            StringComparer.OrdinalIgnoreCase);

        foreach (var group in byRoot)
        {
            var rk = group.Key;
            if (string.IsNullOrEmpty(rk)) continue;
            SelectionsByRoot[rk] = new RootSelectionState
            {
                Mode = SelectionMode.ExactList,
                ExactRelativePaths = [.. group.Where(f => f.IsSelected).Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)],
                KnownRelativePaths = [.. group.Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)],
                LastUpdatedUtc = DateTime.UtcNow
            };
        }

        _lastScannedTotalCount = previewItems.Count;
        _lastSelectedCount = previewItems.Count(f => f.IsSelected);
        NotifySelectionChanged();
    }

    public void SetExactSelectionFromPickedPaths(IReadOnlyList<string> fullPaths)
    {
        var normalizedRoots = SourcePaths.Select(SelectionResolver.NormalizeRootKey).Where(r => r.Length > 0).ToList();
        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var fp in fullPaths)
        {
            var fullNorm = SelectionResolver.NormalizeRootKey(fp);
            string? matchedRoot = normalizedRoots.FirstOrDefault(r =>
                fullNorm.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                fullNorm.Equals(r, StringComparison.OrdinalIgnoreCase));
            matchedRoot ??= Path.GetDirectoryName(fullNorm) ?? fullNorm;

            if (!grouped.TryGetValue(matchedRoot, out var rels))
            {
                rels = [];
                grouped[matchedRoot] = rels;
            }
            var rel = fullNorm.Equals(matchedRoot, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(fullNorm)
                : SelectionResolver.NormalizeRelativePath(Path.GetRelativePath(matchedRoot, fullNorm));
            if (!string.IsNullOrEmpty(rel)) rels.Add(rel);
        }

        foreach (var (rk, rels) in grouped)
        {
            SelectionsByRoot[rk] = new RootSelectionState
            {
                Mode = SelectionMode.ExactList,
                ExactRelativePaths = [.. rels.Distinct(StringComparer.OrdinalIgnoreCase)],
                LastUpdatedUtc = DateTime.UtcNow
            };
        }

        _lastScannedTotalCount = 0;
        _lastSelectedCount = fullPaths.Count;
        NotifySelectionChanged();
    }

    public void SetSelectionModeForActiveRoots(SelectionMode targetMode, IReadOnlyList<ScannedFileItem>? previewItems = null)
    {
        if (targetMode == SelectionMode.ExactList && previewItems is { Count: > 0 })
        {
            SwitchToExactListFromPreview(previewItems);
            return;
        }

        foreach (var r in SourcePaths)
        {
            var rk = SelectionResolver.NormalizeRootKey(r);
            if (string.IsNullOrEmpty(rk)) continue;
            if (!SelectionsByRoot.TryGetValue(rk, out var st))
            {
                if (targetMode == SelectionMode.ExactList)
                {
                    st = new RootSelectionState { Mode = SelectionMode.ExactList, LastUpdatedUtc = DateTime.UtcNow };
                    SelectionsByRoot[rk] = st;
                }
                continue;
            }

            if (targetMode == SelectionMode.Exclusion && st.Mode == SelectionMode.ExactList)
            {
                st.Mode = SelectionMode.Exclusion;
                if (previewItems is { Count: > 0 })
                {
                    var rootItems = previewItems.Where(f => SelectionResolver.NormalizeRootKey(f.RootPath).Equals(rk, StringComparison.OrdinalIgnoreCase)).ToList();
                    st.ExcludedRelativePaths = [.. rootItems.Where(f => !f.IsSelected).Select(f => SelectionResolver.NormalizeRelativePath(f.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase)];
                }
                st.LastUpdatedUtc = DateTime.UtcNow;
            }
            else if (targetMode == SelectionMode.ExactList && st.Mode == SelectionMode.Exclusion)
            {
                st.Mode = SelectionMode.ExactList;
                if (st.ExactRelativePaths.Count == 0 && st.KnownRelativePaths.Count > 0)
                {
                    var ex = new HashSet<string>(st.ExcludedRelativePaths, StringComparer.OrdinalIgnoreCase);
                    st.ExactRelativePaths = [.. st.KnownRelativePaths.Where(k => !ex.Contains(k))];
                }
                st.LastUpdatedUtc = DateTime.UtcNow;
            }
        }
        NotifySelectionChanged();
    }

    public Dictionary<string, RootSelectionState> ClearSelectionAndGetSnapshot()
    {
        var snapshot = SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        SelectionsByRoot.Clear();
        _lastSelectedCount = _lastScannedTotalCount;
        NotifySelectionChanged();
        return snapshot;
    }

    public void RestoreSelectionSnapshot(Dictionary<string, RootSelectionState> snapshot)
    {
        SelectionsByRoot = snapshot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        NotifySelectionChanged();
    }

    public void SetSelectionsFromDictionary(Dictionary<string, RootSelectionState> selections)
    {
        SelectionsByRoot = selections.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        NotifySelectionChanged();
    }

    public IReadOnlyList<string> DefaultExcludedDirectories => Defaults.ExcludedDirectories;
    public IReadOnlyList<ExtensionOption> QuickExtensionOptions => Defaults.QuickExtensionOptions;
    public IReadOnlyList<SplitMode> SplitModes { get; } = [SplitMode.ByFileCount, SplitMode.ByMaxTokens, SplitMode.ByMaxSizeMb, SplitMode.ByFolder];
    public IReadOnlyList<OutputFormat> OutputFormats { get; } = [OutputFormat.PlainText, OutputFormat.Markdown, OutputFormat.MarkdownXmlHybrid, OutputFormat.Xml, OutputFormat.Json];
    public IReadOnlyList<ProfileReadingMode> ReadingModes { get; } = [ProfileReadingMode.InlineContext, ProfileReadingMode.SandboxTool, ProfileReadingMode.IdeAgent];
    public IReadOnlyList<LimitEnforcementMode> LimitEnforcementModes { get; } = [LimitEnforcementMode.Strict, LimitEnforcementMode.SoftWarningsOnly];
    public IReadOnlyList<ExportDeliveryMode> DeliveryModes { get; } = [ExportDeliveryMode.BundledFiles, ExportDeliveryMode.RawPack];
    public IReadOnlyList<TreeInOutputMode> TreeInOutputModes { get; } = [TreeInOutputMode.None, TreeInOutputMode.Full, TreeInOutputMode.DirectoriesOnlyWithCounts, TreeInOutputMode.SeparateTreeFile, TreeInOutputMode.SeparateManifestFile];
    public IReadOnlyList<XmlSchemaKind> XmlSchemas { get; } = [XmlSchemaKind.SimpleFileTags, XmlSchemaKind.ClaudeDocuments, XmlSchemaKind.GeminiPromptContext];
    public IReadOnlyList<StructureTreePlacement> TreePlacements { get; } = [StructureTreePlacement.None, StructureTreePlacement.FirstFile, StructureTreePlacement.SeparateFile];
    public IReadOnlyList<InstructionPlacement> InstructionPlacements { get; } = [InstructionPlacement.End, InstructionPlacement.StartAndEnd, InstructionPlacement.StartAndEndShort, InstructionPlacement.SeparateFile];
    public IReadOnlyList<FileSortOrder> SortOrders { get; } = [FileSortOrder.ByPath, FileSortOrder.ByImportance, FileSortOrder.BySizeDescending, FileSortOrder.ByExtension];
    public IReadOnlyList<ChatGptPlan> ChatGptPlans { get; } = [ChatGptPlan.Free, ChatGptPlan.GoPlus, ChatGptPlan.ProEnterprise];
    public IReadOnlyList<InstructionFileHandling> InstructionFileHandlings { get; } = [InstructionFileHandling.Warn, InstructionFileHandling.Exclude, InstructionFileHandling.SeparateSection];
    public IReadOnlyList<SecretProtectionMode> SecretModes { get; } =
    [
        SecretProtectionMode.SkipByNameRedactContent,
        SecretProtectionMode.SkipFile,
        SecretProtectionMode.RedactContent,
        SecretProtectionMode.WarnOnly,
        SecretProtectionMode.Off
    ];
    public IReadOnlyList<GitFilterMode> GitFilterModes { get; } =
    [
        GitFilterMode.All, GitFilterMode.Changed, GitFilterMode.Staged, GitFilterMode.SinceRef, GitFilterMode.LastNCommits
    ];
    public IReadOnlyList<TokenBudgetPreset> TokenBudgetPresets { get; } =
    [
        new("32k Tokens", 32_000),
        new("64k Tokens", 64_000),
        new("100k Tokens", 100_000),
        new("128k Tokens", 128_000),
        new("150k Tokens", 150_000),
        new("200k Tokens", 200_000),
        new("250k Tokens", 250_000),
        new("1M Tokens", 1_000_000)
    ];

    // ==================== TARGET MODEL PROFILE & OVERRIDES ====================

    private TargetProfile? _selectedTargetProfile;
    public TargetProfile? SelectedTargetProfile
    {
        get => _selectedTargetProfile;
        set
        {
            if (SetProperty(ref _selectedTargetProfile, value) && value is not null && !_isApplyingProfile)
            {
                ApplyTargetProfile(value, clearOverrides: true);
            }
        }
    }

    public bool IsProfileActive => SelectedTargetProfile is { IsCustom: false };
    public bool IsClaudeProfile => SelectedTargetProfile?.Id.Equals("claude", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsChatGptProfile => SelectedTargetProfile?.Id.Equals("chatgpt", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsGeminiProfile => SelectedTargetProfile?.Id.Equals("gemini", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsManusProfile => SelectedTargetProfile?.Id.Equals("manus", StringComparison.OrdinalIgnoreCase) == true;
    public bool IsXmlFormat => OutputFormat == OutputFormat.Xml;

    public IReadOnlyCollection<string> ManualOverrides => _manualOverrides;
    public bool HasAnyManualOverride => IsProfileActive && _manualOverrides.Count > 0;
    public string OverriddenFieldsSummary =>
        !IsProfileActive ? LocalizationService.Instance["files.custom_mode_summary"] :
        _manualOverrides.Count == 0 ? LocalizationService.Instance["files.all_auto_summary"] :
        LocalizationService.Instance.Format("files.manual_overrides_summary", _manualOverrides.Count, string.Join(", ", _manualOverrides.OrderBy(x => x)));

    private string GetLocalizedNote(string profileNoteKey, string locKey)
    {
        if (LocalizationService.Instance.CurrentLanguage == UiLanguage.Arabic && SelectedTargetProfile is not { IsUserCreated: true })
            return LocalizationService.Instance[locKey];
        return SelectedTargetProfile?.GetNote(profileNoteKey, LocalizationService.Instance[locKey]) ?? LocalizationService.Instance[locKey];
    }

    // Per-field auto/manual badge & reset states
    public bool IsOutputFormatManual => IsFieldManual("outputFormat");
    public string OutputFormatBadge => GetFieldBadge("outputFormat");
    public string OutputFormatNote => GetLocalizedNote("outputFormat", "note.output_format");

    public bool IsSplitModeManual => IsFieldManual("splitStrategy");
    public string SplitModeBadge => GetFieldBadge("splitStrategy");
    public string SplitModeNote => GetLocalizedNote("splitStrategy", "note.split_mode");

    public bool IsMaxTokensManual => IsFieldManual("maxTokensPerOutputFile");
    public string MaxTokensBadge => GetFieldBadge("maxTokensPerOutputFile");
    public string MaxTokensNote => GetLocalizedNote("limits", "note.max_tokens");

    public bool IsMaxLinesManual => IsFieldManual("maxLinesPerOutputFile");
    public string MaxLinesBadge => GetFieldBadge("maxLinesPerOutputFile");
    public string MaxLinesNote => LocalizationService.Instance["note.max_lines"];

    public bool IsMaxCharsManual => IsFieldManual("maxCharsPerOutputFile");
    public string MaxCharsBadge => GetFieldBadge("maxCharsPerOutputFile");
    public string MaxCharsNote => LocalizationService.Instance["note.max_chars"];

    public bool IsMaxSizeMbManual => IsFieldManual("maxSizeMbPerOutputFile");
    public string MaxSizeMbBadge => GetFieldBadge("maxSizeMbPerOutputFile");
    public string MaxSizeMbNote => LocalizationService.Instance["note.max_size_mb"];

    public bool IsMaxFilesPerChatManual => IsFieldManual("maxFilesPerChat");
    public string MaxFilesPerChatBadge => GetFieldBadge("maxFilesPerChat");
    public string MaxFilesPerChatNote => LocalizationService.Instance["note.max_files_chat"];

    public bool IsMaxTotalKbPerChatManual => IsFieldManual("maxTotalKbPerChat");
    public string MaxTotalKbPerChatBadge => GetFieldBadge("maxTotalKbPerChat");
    public string MaxTotalKbPerChatNote => LocalizationService.Instance["note.max_kb_chat"];

    public bool IsMaxTotalTokensPerChatManual => IsFieldManual("maxTotalTokensPerChat");
    public string MaxTotalTokensPerChatBadge => GetFieldBadge("maxTotalTokensPerChat");
    public string MaxTotalTokensPerChatNote => LocalizationService.Instance["note.max_tokens_chat"];

    public bool IsReadingModeManual => IsFieldManual("readingMode");
    public string ReadingModeBadge => GetFieldBadge("readingMode");
    public string ReadingModeNote => GetLocalizedNote("readingMode", "note.reading_mode");

    public bool IsDeliveryModeManual => IsFieldManual("deliveryMode");
    public string DeliveryModeBadge => GetFieldBadge("deliveryMode");
    public string DeliveryModeNote => GetLocalizedNote("deliveryMode", "note.delivery_mode");

    public bool IsTreeInOutputManual => IsFieldManual("treeInOutput");
    public string TreeInOutputBadge => GetFieldBadge("treeInOutput");
    public string TreeInOutputNote => GetLocalizedNote("treeInOutput", "note.tree_in_output");

    public bool IsIncludeEndMarkerManual => IsFieldManual("includeEndMarker");
    public string IncludeEndMarkerBadge => GetFieldBadge("includeEndMarker");
    public string IncludeEndMarkerNote => LocalizationService.Instance["note.end_marker"];

    public bool IsIncludeTruncationCheckManual => IsFieldManual("includeTruncationCheckText");
    public string IncludeTruncationCheckBadge => GetFieldBadge("includeTruncationCheckText");
    public string IncludeTruncationCheckNote => LocalizationService.Instance["note.truncation_check"];

    private string _profileDescription = string.Empty;
    public string ProfileDescription { get => _profileDescription; set => SetProperty(ref _profileDescription, value); }

    private string _profileLimitsNoteEdit = string.Empty;
    public string ProfileLimitsNoteEdit { get => _profileLimitsNoteEdit; set => SetProperty(ref _profileLimitsNoteEdit, value); }

    private string _profileReadingModeNoteEdit = string.Empty;
    public string ProfileReadingModeNoteEdit { get => _profileReadingModeNoteEdit; set => SetProperty(ref _profileReadingModeNoteEdit, value); }

    private string _profileOutputFormatNoteEdit = string.Empty;
    public string ProfileOutputFormatNoteEdit { get => _profileOutputFormatNoteEdit; set => SetProperty(ref _profileOutputFormatNoteEdit, value); }

    public string LimitsStatusBadge => SelectedTargetProfile?.LimitsStatusBadge ?? "manual";
    public bool HasMeasuredLimits => SelectedTargetProfile?.HasMeasuredLimits == true;
    public IReadOnlyList<CalibrationRecord> CalibrationHistory => SelectedTargetProfile?.CalibrationHistory ?? [];
    public bool HasCalibrationHistory => CalibrationHistory.Count > 0;

    public string SelectedProfileLocalizedDescription => SelectedTargetProfile?.LocalizedDescription ?? string.Empty;
    public string SourcePathsCountDisplay => LocalizationService.Instance.FormatPlural("plural.items", SourcePaths.Count);
    public string ExportAllSummaryLine => LocalizationService.Instance.Format(
        "all.summary_line",
        SelectedTargetProfile?.DisplayName ?? LocalizationService.Instance["files.profile_none_name"],
        LocalizationService.Instance.FormatNumber(SourcePaths.Count),
        Converters.EnumDisplayConverter.GetLocalizedEnumDisplay(OutputFormat),
        Converters.EnumDisplayConverter.GetLocalizedEnumDisplay(SplitMode));
    public string ExportAllOutputDirLine => LocalizationService.Instance.Format(
        "all.output_dir_label",
        LocalizationService.Instance.IsolateLtr(OutputDirectory));

    public string CompactProfileSummary
    {
        get
        {
            var loc = LocalizationService.Instance;
            var name = SelectedTargetProfile?.DisplayName ?? loc["files.profile_none_name"];
            var modeStr = Converters.EnumDisplayConverter.GetLocalizedEnumDisplay(ReadingMode);
            var fmt = DeliveryMode == ExportDeliveryMode.RawPack
                ? Converters.EnumDisplayConverter.GetLocalizedEnumDisplay(ExportDeliveryMode.RawPack)
                : Converters.EnumDisplayConverter.GetLocalizedEnumDisplay(OutputFormat);
            var limitParts = new List<string>();
            if (TryParsePositiveInt(MaxLinesPerOutputText, out int ml)) limitParts.Add($"{loc.FormatNumber(ml)} {loc["col.lines"]}");
            if (TryParsePositiveInt(MaxTokensPerFileText, out int mt)) limitParts.Add($"{loc.FormatNumber(mt)} Tokens");
            if (TryParsePositiveInt(MaxCharsPerOutputText, out int mc)) limitParts.Add($"{loc.FormatNumber(mc)} ch");
            if (TryParsePositiveDouble(MaxSizeMbPerOutputText, out double ms)) limitParts.Add($"{ms:0.##} MB");
            var limitStr = limitParts.Count > 0 ? string.Join(", ", limitParts) : loc["files.compact_no_limit"];
            var ovStr = IsProfileActive && _manualOverrides.Count > 0
                ? loc.Format("files.compact_overrides", loc.FormatNumber(_manualOverrides.Count))
                : string.Empty;
            return loc.Format("files.compact_summary", name, modeStr, fmt, limitStr, ovStr);
        }
    }

    public bool IsLimitEnforcementManual => IsFieldManual("limitEnforcement");
    public string LimitEnforcementBadge => GetFieldBadge("limitEnforcement");
    public bool IsSortOrderManual => IsFieldManual("defaultSortOrder");
    public string SortOrderBadge => GetFieldBadge("defaultSortOrder");
    public bool IsXmlSchemaManual => IsFieldManual("xmlSchema");
    public string XmlSchemaBadge => GetFieldBadge("xmlSchema");
    public bool IsIncludeProfileTagManual => IsFieldManual("includeProfileTagInFilename");
    public string IncludeProfileTagBadge => GetFieldBadge("includeProfileTagInFilename");
    public bool IsSkipScriptsManual => IsFieldManual("skipExecutableScripts");
    public string SkipScriptsBadge => GetFieldBadge("skipExecutableScripts");
    public bool IsWriteManifestManual => IsFieldManual("writeManifestFile");
    public string WriteManifestBadge => GetFieldBadge("writeManifestFile");

    public bool IsTreePlacementManual => IsFieldManual("structureTreePlacement");
    public string TreePlacementBadge => GetFieldBadge("structureTreePlacement");
    public string TreePlacementNote => GetLocalizedNote("structureTreePlacement", "note.tree_placement");

    public bool IsInstructionPlacementManual => IsFieldManual("instructionPlacement");
    public string InstructionPlacementBadge => GetFieldBadge("instructionPlacement");
    public string InstructionPlacementNote => GetLocalizedNote("instructionPlacement", "note.instruction_placement");

    public bool IsUseRelativePathsManual => IsFieldManual("useRelativePaths");
    public string UseRelativePathsBadge => GetFieldBadge("useRelativePaths");
    public string UseRelativePathsNote => GetLocalizedNote("useRelativePaths", "note.relative_paths");

    public bool IsWarnOnInstructionFilesManual => IsFieldManual("warnOnInstructionFiles");
    public string WarnOnInstructionFilesBadge => GetFieldBadge("warnOnInstructionFiles");
    public string WarnOnInstructionFilesNote => GetLocalizedNote("warnOnInstructionFiles", "note.warn_instr_files");

    public string HardLimitsNote => SelectedTargetProfile?.GetNote("hardLimitWarnings", "Vendor upload limits and guardrails.") ?? "";

    private bool IsFieldManual(string key) => IsProfileActive && _manualOverrides.Contains(key);
    private string GetFieldBadge(string key) => !IsProfileActive ? string.Empty : (_manualOverrides.Contains(key) ? LocalizationService.Instance["files.badge_manual"] : LocalizationService.Instance["files.badge_auto"]);

    public void MarkFieldManual(string key)
    {
        if (_isApplyingProfile || !IsProfileActive) return;
        if (_manualOverrides.Add(key))
            NotifyOverridePropertiesChanged();
    }

    public void LoadProfilesList(IEnumerable<TargetProfile> profiles, string? selectId = null)
    {
        _isApplyingProfile = true;
        try
        {
            TargetProfiles.Clear();
            foreach (var p in profiles) TargetProfiles.Add(p);
            var targetId = selectId ?? _selectedTargetProfile?.Id ?? "none";
            if (targetId.Equals("custom", StringComparison.OrdinalIgnoreCase)) targetId = "none";
            _selectedTargetProfile = TargetProfiles.FirstOrDefault(p => p.Id.Equals(targetId, StringComparison.OrdinalIgnoreCase))
                                     ?? TargetProfiles.FirstOrDefault(p => p.IsCustom)
                                     ?? TargetProfiles.LastOrDefault();
            RefreshTaskTemplates();
        }
        finally
        {
            _isApplyingProfile = false;
        }
        NotifyProfileStateChanged();
    }

    public void ApplyTargetProfile(TargetProfile profile, bool clearOverrides)
    {
        _isApplyingProfile = true;
        try
        {
            _selectedTargetProfile = profile;
            if (clearOverrides) _manualOverrides.Clear();

            if (!profile.IsCustom)
            {
                ProfileDescription = profile.Description;
                ProfileLimitsNoteEdit = profile.GetNote("limits");
                ProfileReadingModeNoteEdit = profile.GetNote("readingMode");
                ProfileOutputFormatNoteEdit = profile.GetNote("outputFormat");
                if (!_manualOverrides.Contains("readingMode")) ReadingMode = profile.ReadingMode;
                if (!_manualOverrides.Contains("limitEnforcement")) LimitEnforcement = profile.LimitEnforcement;
                if (!_manualOverrides.Contains("deliveryMode")) DeliveryMode = profile.DeliveryMode;
                if (!_manualOverrides.Contains("rawPackCreateZip")) RawPackCreateZip = profile.RawPackCreateZip;
                if (!_manualOverrides.Contains("includeProfileTagInFilename")) IncludeProfileTagInFilename = profile.IncludeProfileTagInFilename;
                if (!_manualOverrides.Contains("skipExecutableScripts")) SkipExecutableScripts = profile.SkipExecutableScripts;
                if (!_manualOverrides.Contains("writeManifestFile")) WriteManifestFile = profile.WriteManifestFile;
                if (!_manualOverrides.Contains("singleUserMessageTaskStyle")) SingleUserMessageTaskStyle = profile.SingleUserMessageTaskStyle;
                if (!_manualOverrides.Contains("askToQuoteFirst")) ClaudeAskToQuoteFirst = profile.AskToQuoteFirst;
                if (!_manualOverrides.Contains("taskAnchorPrefix")) TaskAnchorPrefix = profile.TaskAnchorPrefix ?? string.Empty;
                if (!_manualOverrides.Contains("outputFormat")) OutputFormat = profile.OutputFormat;
                if (!_manualOverrides.Contains("leanMarkdownHeaders")) LeanMarkdownHeaders = profile.LeanMarkdownHeaders;
                if (!_manualOverrides.Contains("xmlSchema")) XmlSchema = profile.XmlSchema;
                if (!_manualOverrides.Contains("structureTreePlacement")) TreePlacement = profile.StructureTreePlacement;
                if (!_manualOverrides.Contains("treeInOutput")) TreeInOutput = profile.TreeInOutput;
                if (!_manualOverrides.Contains("instructionPlacement")) InstructionPlacement = profile.InstructionPlacement;
                if (!_manualOverrides.Contains("defaultSortOrder")) SortOrder = profile.DefaultSortOrder;
                if (!_manualOverrides.Contains("useRelativePaths")) UseRelativePaths = profile.UseRelativePaths;
                if (!_manualOverrides.Contains("metaTokens")) MetaTokens = profile.PerFileMetadata.IncludeTokens;
                if (!_manualOverrides.Contains("metaLines")) MetaLines = profile.PerFileMetadata.IncludeLines;
                if (!_manualOverrides.Contains("maxLinesPerOutputFile")) MaxLinesPerOutputText = profile.MaxLinesPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxTokensPerOutputFile")) MaxTokensPerFileText = profile.MaxTokensPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxCharsPerOutputFile")) MaxCharsPerOutputText = profile.MaxCharsPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxSizeMbPerOutputFile")) MaxSizeMbPerOutputText = profile.MaxSizeMbPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxFilesPerChat")) MaxFilesPerChatText = profile.MaxFilesPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxTotalKbPerChat")) MaxTotalKbPerChatText = profile.MaxTotalKbPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("maxTotalTokensPerChat")) MaxTotalTokensPerChatText = profile.MaxTotalTokensPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (!_manualOverrides.Contains("safetyMarginPercent")) SafetyMarginPercent = profile.SafetyMarginPercent;
                if (!_manualOverrides.Contains("keepFoldersTogether")) KeepFoldersTogether = profile.KeepFoldersTogether;
                if (!_manualOverrides.Contains("includeFileOfMHeader")) IncludeFileOfMHeader = profile.IncludeFileOfMHeader;
                if (!_manualOverrides.Contains("includeEndMarker")) IncludeEndMarker = profile.IncludeEndMarker;
                if (!_manualOverrides.Contains("includeTruncationCheckText")) IncludeTruncationCheckText = profile.IncludeTruncationCheckText;
                if (!_manualOverrides.Contains("splitStrategy")) SplitMode = profile.SplitStrategy;
                if (!_manualOverrides.Contains("warnOnInstructionFiles")) WarnOnInstructionFiles = profile.WarnOnInstructionFiles;
            }

            RefreshTaskTemplates();
        }
        finally
        {
            _isApplyingProfile = false;
        }

        NotifyProfileStateChanged();
    }

    public void ResetFieldToProfile(string key)
    {
        if (SelectedTargetProfile is null || SelectedTargetProfile.IsCustom) return;
        _manualOverrides.Remove(key);
        ApplyTargetProfile(SelectedTargetProfile, clearOverrides: false);
    }

    public void ResetAllToProfile()
    {
        if (SelectedTargetProfile is null) return;
        ApplyTargetProfile(SelectedTargetProfile, clearOverrides: true);
    }

    private void RefreshTaskTemplates()
    {
        TaskTemplates.Clear();
        if (SelectedTargetProfile is not null)
        {
            foreach (var t in SelectedTargetProfile.TaskTemplates) TaskTemplates.Add(t);
        }
    }

    private void NotifyProfileStateChanged()
    {
        OnPropertyChanged(nameof(SelectedTargetProfile));
        OnPropertyChanged(nameof(SelectedProfileLocalizedDescription));
        OnPropertyChanged(nameof(ProfileExpanderHeader));
        OnPropertyChanged(nameof(ExportAllSummaryLine));
        OnPropertyChanged(nameof(IsProfileActive));
        OnPropertyChanged(nameof(IsClaudeProfile));
        OnPropertyChanged(nameof(IsChatGptProfile));
        OnPropertyChanged(nameof(IsGeminiProfile));
        OnPropertyChanged(nameof(IsManusProfile));
        OnPropertyChanged(nameof(OutputFormatNote));
        OnPropertyChanged(nameof(SplitModeNote));
        OnPropertyChanged(nameof(MaxTokensNote));
        OnPropertyChanged(nameof(TreePlacementNote));
        OnPropertyChanged(nameof(InstructionPlacementNote));
        OnPropertyChanged(nameof(UseRelativePathsNote));
        OnPropertyChanged(nameof(WarnOnInstructionFilesNote));
        OnPropertyChanged(nameof(HardLimitsNote));
        OnPropertyChanged(nameof(ReadingModeNote));
        OnPropertyChanged(nameof(DeliveryModeNote));
        OnPropertyChanged(nameof(TreeInOutputNote));
        OnPropertyChanged(nameof(LimitsStatusBadge));
        OnPropertyChanged(nameof(HasMeasuredLimits));
        OnPropertyChanged(nameof(CalibrationHistory));
        OnPropertyChanged(nameof(HasCalibrationHistory));
        NotifyOverridePropertiesChanged();
    }

    private void NotifyOverridePropertiesChanged()
    {
        OnPropertyChanged(nameof(HasAnyManualOverride));
        OnPropertyChanged(nameof(OverriddenFieldsSummary));
        OnPropertyChanged(nameof(CompactProfileSummary));
        OnPropertyChanged(nameof(IsReadingModeManual));
        OnPropertyChanged(nameof(ReadingModeBadge));
        OnPropertyChanged(nameof(IsLimitEnforcementManual));
        OnPropertyChanged(nameof(LimitEnforcementBadge));
        OnPropertyChanged(nameof(IsSortOrderManual));
        OnPropertyChanged(nameof(SortOrderBadge));
        OnPropertyChanged(nameof(IsXmlSchemaManual));
        OnPropertyChanged(nameof(XmlSchemaBadge));
        OnPropertyChanged(nameof(IsIncludeProfileTagManual));
        OnPropertyChanged(nameof(IncludeProfileTagBadge));
        OnPropertyChanged(nameof(IsSkipScriptsManual));
        OnPropertyChanged(nameof(SkipScriptsBadge));
        OnPropertyChanged(nameof(IsWriteManifestManual));
        OnPropertyChanged(nameof(WriteManifestBadge));
        OnPropertyChanged(nameof(IsDeliveryModeManual));
        OnPropertyChanged(nameof(DeliveryModeBadge));
        OnPropertyChanged(nameof(IsTreeInOutputManual));
        OnPropertyChanged(nameof(TreeInOutputBadge));
        OnPropertyChanged(nameof(IsIncludeEndMarkerManual));
        OnPropertyChanged(nameof(IncludeEndMarkerBadge));
        OnPropertyChanged(nameof(IsIncludeTruncationCheckManual));
        OnPropertyChanged(nameof(IncludeTruncationCheckBadge));
        OnPropertyChanged(nameof(IsOutputFormatManual));
        OnPropertyChanged(nameof(OutputFormatBadge));
        OnPropertyChanged(nameof(IsSplitModeManual));
        OnPropertyChanged(nameof(SplitModeBadge));
        OnPropertyChanged(nameof(IsMaxLinesManual));
        OnPropertyChanged(nameof(MaxLinesBadge));
        OnPropertyChanged(nameof(IsMaxTokensManual));
        OnPropertyChanged(nameof(MaxTokensBadge));
        OnPropertyChanged(nameof(IsMaxCharsManual));
        OnPropertyChanged(nameof(MaxCharsBadge));
        OnPropertyChanged(nameof(IsMaxSizeMbManual));
        OnPropertyChanged(nameof(MaxSizeMbBadge));
        OnPropertyChanged(nameof(IsMaxFilesPerChatManual));
        OnPropertyChanged(nameof(MaxFilesPerChatBadge));
        OnPropertyChanged(nameof(IsMaxTotalKbPerChatManual));
        OnPropertyChanged(nameof(MaxTotalKbPerChatBadge));
        OnPropertyChanged(nameof(IsMaxTotalTokensPerChatManual));
        OnPropertyChanged(nameof(MaxTotalTokensPerChatBadge));
        OnPropertyChanged(nameof(IsTreePlacementManual));
        OnPropertyChanged(nameof(TreePlacementBadge));
        OnPropertyChanged(nameof(IsInstructionPlacementManual));
        OnPropertyChanged(nameof(InstructionPlacementBadge));
        OnPropertyChanged(nameof(IsUseRelativePathsManual));
        OnPropertyChanged(nameof(UseRelativePathsBadge));
        OnPropertyChanged(nameof(IsWarnOnInstructionFilesManual));
        OnPropertyChanged(nameof(WarnOnInstructionFilesBadge));
    }

    // ==================== STANDARD & PROFILE-BOUND PROPERTIES ====================

    private SourcePathItem? _selectedSourcePathItem;
    public SourcePathItem? SelectedSourcePathItem { get => _selectedSourcePathItem; set => SetProperty(ref _selectedSourcePathItem, value); }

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

    private string _maxFileSizeMbText = Defaults.DefaultMaxFileSizeMb.ToString(CultureInfo.InvariantCulture);
    public string MaxFileSizeMbText { get => _maxFileSizeMbText; set { if (SetProperty(ref _maxFileSizeMbText, value)) OnPropertyChanged(nameof(MaxFileSizeError)); } }
    public string? MaxFileSizeError => double.TryParse(MaxFileSizeMbText, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? null : "Enter a number > 0";

    private SplitMode _splitMode = SplitMode.ByFileCount;
    public SplitMode SplitMode
    {
        get => _splitMode;
        set
        {
            if (SetProperty(ref _splitMode, value))
            {
                MarkFieldManual("splitStrategy");
                OnPropertyChanged(nameof(IsSplitByCount));
                OnPropertyChanged(nameof(IsSplitByTokens));
                OnPropertyChanged(nameof(IsSplitBySize));
                OnPropertyChanged(nameof(IsSplitByFolder));
            }
        }
    }

    public bool IsSplitByCount => SplitMode == SplitMode.ByFileCount;
    public bool IsSplitByTokens => SplitMode is SplitMode.ByMaxTokens or SplitMode.ByFolder;
    public bool IsSplitBySize => SplitMode == SplitMode.ByMaxSizeMb;
    public bool IsSplitByFolder => SplitMode == SplitMode.ByFolder;

    private string _outputFileCountText = Defaults.DefaultOutputFileCount.ToString(CultureInfo.InvariantCulture);
    public string OutputFileCountText { get => _outputFileCountText; set { if (SetProperty(ref _outputFileCountText, value)) OnPropertyChanged(nameof(OutputFileCountError)); } }
    public string? OutputFileCountError => !IsSplitByCount || (int.TryParse(OutputFileCountText, out int n) && n >= 1) ? null : "Enter an integer >= 1";

    private TokenBudgetPreset? _selectedTokenBudgetPreset;
    public TokenBudgetPreset? SelectedTokenBudgetPreset
    {
        get => _selectedTokenBudgetPreset;
        set
        {
            if (SetProperty(ref _selectedTokenBudgetPreset, value) && value?.Tokens is int t)
                MaxTokensPerFileText = t.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void EnsureStrictEnforcementForManualLimit()
    {
        // Rule A: A manually typed per-file limit is ALWAYS enforced strictly unless user explicitly set LimitEnforcement to Soft
        if (!_isApplyingProfile && !_manualOverrides.Contains("limitEnforcement") && _limitEnforcement != LimitEnforcementMode.Strict)
        {
            _limitEnforcement = LimitEnforcementMode.Strict;
            OnPropertyChanged(nameof(LimitEnforcement));
        }
    }

    private string _maxLinesPerOutputText = string.Empty;
    public string MaxLinesPerOutputText
    {
        get => _maxLinesPerOutputText;
        set
        {
            if (SetProperty(ref _maxLinesPerOutputText, value))
            {
                MarkFieldManual("maxLinesPerOutputFile");
                if (TryParsePositiveInt(value, out _)) EnsureStrictEnforcementForManualLimit();
                OnPropertyChanged(nameof(MaxLinesError));
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }
    public string? MaxLinesError => string.IsNullOrWhiteSpace(MaxLinesPerOutputText) || TryParsePositiveInt(MaxLinesPerOutputText, out int v) && v >= 10 ? null : "Empty or >= 10";

    private string _maxTokensPerFileText = string.Empty;
    public string MaxTokensPerFileText
    {
        get => _maxTokensPerFileText;
        set
        {
            if (SetProperty(ref _maxTokensPerFileText, value))
            {
                MarkFieldManual("maxTokensPerOutputFile");
                if (TryParsePositiveInt(value, out int parsedTok))
                {
                    EnsureStrictEnforcementForManualLimit();
                    _selectedTokenBudgetPreset = TokenBudgetPresets.FirstOrDefault(p => p.Tokens == parsedTok);
                }
                else
                {
                    _selectedTokenBudgetPreset = null;
                }
                OnPropertyChanged(nameof(SelectedTokenBudgetPreset));
                OnPropertyChanged(nameof(MaxTokensError));
                OnPropertyChanged(nameof(EffectiveTokenBudgetDisplay));
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }

    public string? MaxTokensError => string.IsNullOrWhiteSpace(MaxTokensPerFileText) || (TryParsePositiveInt(MaxTokensPerFileText, out int t) && t >= 100) ? null : "Empty or >= 100";

    private string _maxCharsPerOutputText = string.Empty;
    public string MaxCharsPerOutputText
    {
        get => _maxCharsPerOutputText;
        set
        {
            if (SetProperty(ref _maxCharsPerOutputText, value))
            {
                MarkFieldManual("maxCharsPerOutputFile");
                if (TryParsePositiveInt(value, out _)) EnsureStrictEnforcementForManualLimit();
                OnPropertyChanged(nameof(MaxCharsError));
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }
    public string? MaxCharsError => string.IsNullOrWhiteSpace(MaxCharsPerOutputText) || (TryParsePositiveInt(MaxCharsPerOutputText, out int c) && c >= 200) ? null : "Empty or >= 200";

    private string _maxFilesPerChatText = string.Empty;
    public string MaxFilesPerChatText
    {
        get => _maxFilesPerChatText;
        set
        {
            if (SetProperty(ref _maxFilesPerChatText, value))
            {
                MarkFieldManual("maxFilesPerChat");
                OnPropertyChanged(nameof(MaxFilesPerChatError));
            }
        }
    }
    public string? MaxFilesPerChatError => string.IsNullOrWhiteSpace(MaxFilesPerChatText) || TryParsePositiveInt(MaxFilesPerChatText, out _) ? null : "Empty or >= 1";

    private string _maxTotalKbPerChatText = string.Empty;
    public string MaxTotalKbPerChatText
    {
        get => _maxTotalKbPerChatText;
        set
        {
            if (SetProperty(ref _maxTotalKbPerChatText, value))
            {
                MarkFieldManual("maxTotalKbPerChat");
                OnPropertyChanged(nameof(MaxTotalKbPerChatError));
            }
        }
    }
    public string? MaxTotalKbPerChatError => string.IsNullOrWhiteSpace(MaxTotalKbPerChatText) || TryParsePositiveDouble(MaxTotalKbPerChatText, out _) ? null : "Empty or > 0 KB";

    private string _maxTotalTokensPerChatText = string.Empty;
    public string MaxTotalTokensPerChatText
    {
        get => _maxTotalTokensPerChatText;
        set
        {
            if (SetProperty(ref _maxTotalTokensPerChatText, value))
            {
                MarkFieldManual("maxTotalTokensPerChat");
                OnPropertyChanged(nameof(MaxTotalTokensPerChatError));
            }
        }
    }
    public string? MaxTotalTokensPerChatError => string.IsNullOrWhiteSpace(MaxTotalTokensPerChatText) || TryParsePositiveInt(MaxTotalTokensPerChatText, out _) ? null : "Empty or >= 1";

    private bool _keepFoldersTogether;
    public bool KeepFoldersTogether
    {
        get => _keepFoldersTogether;
        set { if (SetProperty(ref _keepFoldersTogether, value)) MarkFieldManual("keepFoldersTogether"); }
    }

    private bool _includeFileOfMHeader = true;
    public bool IncludeFileOfMHeader
    {
        get => _includeFileOfMHeader;
        set { if (SetProperty(ref _includeFileOfMHeader, value)) MarkFieldManual("includeFileOfMHeader"); }
    }

    private int _safetyMarginPercent = 20;
    public int SafetyMarginPercent
    {
        get => _safetyMarginPercent;
        set
        {
            if (SetProperty(ref _safetyMarginPercent, Math.Clamp(value, 0, 60)))
            {
                MarkFieldManual("safetyMarginPercent");
                OnPropertyChanged(nameof(EffectiveTokenBudgetDisplay));
            }
        }
    }

    public string EffectiveTokenBudgetDisplay
    {
        get
        {
            if (!TryParsePositiveInt(MaxTokensPerFileText, out int raw)) return LocalizationService.Instance["files.no_token_limit"];
            int eff = ProfileAnalyzerService.GetEffectiveTokenBudget(raw, SafetyMarginPercent);
            return LocalizationService.Instance.Format("files.effective_token_cap", eff.ToString("N0"), SafetyMarginPercent);
        }
    }

    private string _maxSizeMbPerOutputText = string.Empty;
    public string MaxSizeMbPerOutputText
    {
        get => _maxSizeMbPerOutputText;
        set
        {
            if (SetProperty(ref _maxSizeMbPerOutputText, value))
            {
                MarkFieldManual("maxSizeMbPerOutputFile");
                if (TryParsePositiveDouble(value, out _)) EnsureStrictEnforcementForManualLimit();
                OnPropertyChanged(nameof(MaxOutputSizeError));
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }
    public string? MaxOutputSizeError => string.IsNullOrWhiteSpace(MaxSizeMbPerOutputText) || TryParsePositiveDouble(MaxSizeMbPerOutputText, out _) ? null : "Empty or > 0 MB";

    public static bool TryParsePositiveInt(string? text, out int value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text) && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    public static bool TryParsePositiveDouble(string? text, out double value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(text) && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    public void SaveCurrentValuesIntoSelectedProfile()
    {
        if (SelectedTargetProfile is null || SelectedTargetProfile.IsCustom) return;
        SelectedTargetProfile.Description = ProfileDescription?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(ProfileLimitsNoteEdit)) SelectedTargetProfile.Notes["limits"] = ProfileLimitsNoteEdit.Trim();
        if (!string.IsNullOrWhiteSpace(ProfileReadingModeNoteEdit)) SelectedTargetProfile.Notes["readingMode"] = ProfileReadingModeNoteEdit.Trim();
        if (!string.IsNullOrWhiteSpace(ProfileOutputFormatNoteEdit)) SelectedTargetProfile.Notes["outputFormat"] = ProfileOutputFormatNoteEdit.Trim();
        SelectedTargetProfile.ReadingMode = ReadingMode;
        SelectedTargetProfile.LimitEnforcement = LimitEnforcement;
        SelectedTargetProfile.DeliveryMode = DeliveryMode;
        SelectedTargetProfile.RawPackCreateZip = RawPackCreateZip;
        SelectedTargetProfile.IncludeProfileTagInFilename = IncludeProfileTagInFilename;
        SelectedTargetProfile.SkipExecutableScripts = SkipExecutableScripts;
        SelectedTargetProfile.WriteManifestFile = WriteManifestFile;
        SelectedTargetProfile.SingleUserMessageTaskStyle = SingleUserMessageTaskStyle;
        SelectedTargetProfile.AskToQuoteFirst = ClaudeAskToQuoteFirst;
        SelectedTargetProfile.TaskAnchorPrefix = string.IsNullOrWhiteSpace(TaskAnchorPrefix) ? null : TaskAnchorPrefix.Trim();
        SelectedTargetProfile.OutputFormat = OutputFormat;
        SelectedTargetProfile.LeanMarkdownHeaders = LeanMarkdownHeaders;
        SelectedTargetProfile.XmlSchema = XmlSchema;
        SelectedTargetProfile.StructureTreePlacement = TreePlacement;
        SelectedTargetProfile.TreeInOutput = TreeInOutput;
        SelectedTargetProfile.InstructionPlacement = InstructionPlacement;
        SelectedTargetProfile.DefaultSortOrder = SortOrder;
        SelectedTargetProfile.UseRelativePaths = UseRelativePaths;
        SelectedTargetProfile.PerFileMetadata.IncludeTokens = MetaTokens;
        SelectedTargetProfile.PerFileMetadata.IncludeLines = MetaLines;
        SelectedTargetProfile.MaxLinesPerOutputFile = TryParsePositiveInt(MaxLinesPerOutputText, out int ml) ? ml : null;
        SelectedTargetProfile.MaxTokensPerOutputFile = TryParsePositiveInt(MaxTokensPerFileText, out int mt) ? mt : null;
        SelectedTargetProfile.MaxCharsPerOutputFile = TryParsePositiveInt(MaxCharsPerOutputText, out int mc) ? mc : null;
        SelectedTargetProfile.MaxSizeMbPerOutputFile = TryParsePositiveDouble(MaxSizeMbPerOutputText, out double ms) ? ms : null;
        SelectedTargetProfile.MaxFilesPerChat = TryParsePositiveInt(MaxFilesPerChatText, out int mf) ? mf : null;
        SelectedTargetProfile.MaxTotalKbPerChat = TryParsePositiveDouble(MaxTotalKbPerChatText, out double mtkb) ? mtkb : null;
        SelectedTargetProfile.MaxTotalTokensPerChat = TryParsePositiveInt(MaxTotalTokensPerChatText, out int mttok) ? mttok : null;
        SelectedTargetProfile.SafetyMarginPercent = SafetyMarginPercent;
        SelectedTargetProfile.KeepFoldersTogether = KeepFoldersTogether;
        SelectedTargetProfile.IncludeFileOfMHeader = IncludeFileOfMHeader;
        SelectedTargetProfile.IncludeEndMarker = IncludeEndMarker;
        SelectedTargetProfile.IncludeTruncationCheckText = IncludeTruncationCheckText;
        SelectedTargetProfile.SplitStrategy = SplitMode;
        SelectedTargetProfile.WarnOnInstructionFiles = WarnOnInstructionFiles;
        SelectedTargetProfile.LimitsVerified = true;
        _manualOverrides.Clear();
        NotifyProfileStateChanged();
    }

    private string _outputPrefix = Defaults.DefaultOutputPrefix;
    public string OutputPrefix { get => _outputPrefix; set => SetProperty(ref _outputPrefix, value); }

    private string _outputDirectory = Defaults.GetDefaultExportFilesDirectory();
    public string OutputDirectory { get => _outputDirectory; set => SetProperty(ref _outputDirectory, value); }

    private ProfileReadingMode _readingMode = ProfileReadingMode.InlineContext;
    public ProfileReadingMode ReadingMode
    {
        get => _readingMode;
        set
        {
            if (SetProperty(ref _readingMode, value))
            {
                MarkFieldManual("readingMode");
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }

    private ExportDeliveryMode _deliveryMode = ExportDeliveryMode.BundledFiles;
    public ExportDeliveryMode DeliveryMode
    {
        get => _deliveryMode;
        set
        {
            if (SetProperty(ref _deliveryMode, value))
            {
                MarkFieldManual("deliveryMode");
                OnPropertyChanged(nameof(IsRawPackDelivery));
                OnPropertyChanged(nameof(IsBundledDelivery));
                OnPropertyChanged(nameof(CompactProfileSummary));
            }
        }
    }
    public string ProfileExpanderHeader =>
        LocalizationService.Instance.Format(
            "banner.profile_expander",
            SelectedTargetProfile is { IsCustom: false } p ? p.Name : LocalizationService.Instance["files.profile_none_name"]);

    public bool IsBundledDelivery => DeliveryMode == ExportDeliveryMode.BundledFiles;
    public bool IsRawPackDelivery => DeliveryMode == ExportDeliveryMode.RawPack;

    private bool _rawPackCreateZip = true;
    public bool RawPackCreateZip
    {
        get => _rawPackCreateZip;
        set { if (SetProperty(ref _rawPackCreateZip, value)) MarkFieldManual("rawPackCreateZip"); }
    }

    private bool _leanMarkdownHeaders;
    public bool LeanMarkdownHeaders
    {
        get => _leanMarkdownHeaders;
        set { if (SetProperty(ref _leanMarkdownHeaders, value)) MarkFieldManual("leanMarkdownHeaders"); }
    }

    private LimitEnforcementMode _limitEnforcement = LimitEnforcementMode.Strict;
    public LimitEnforcementMode LimitEnforcement
    {
        get => _limitEnforcement;
        set { if (SetProperty(ref _limitEnforcement, value)) MarkFieldManual("limitEnforcement"); }
    }

    private bool _includeProfileTagInFilename;
    public bool IncludeProfileTagInFilename
    {
        get => _includeProfileTagInFilename;
        set { if (SetProperty(ref _includeProfileTagInFilename, value)) MarkFieldManual("includeProfileTagInFilename"); }
    }

    private bool _skipExecutableScripts;
    public bool SkipExecutableScripts
    {
        get => _skipExecutableScripts;
        set { if (SetProperty(ref _skipExecutableScripts, value)) MarkFieldManual("skipExecutableScripts"); }
    }

    private bool _writeManifestFile;
    public bool WriteManifestFile
    {
        get => _writeManifestFile;
        set { if (SetProperty(ref _writeManifestFile, value)) MarkFieldManual("writeManifestFile"); }
    }

    private bool _singleUserMessageTaskStyle;
    public bool SingleUserMessageTaskStyle
    {
        get => _singleUserMessageTaskStyle;
        set { if (SetProperty(ref _singleUserMessageTaskStyle, value)) MarkFieldManual("singleUserMessageTaskStyle"); }
    }

    private string _taskAnchorPrefix = string.Empty;
    public string TaskAnchorPrefix
    {
        get => _taskAnchorPrefix;
        set { if (SetProperty(ref _taskAnchorPrefix, value)) MarkFieldManual("taskAnchorPrefix"); }
    }

    private TreeInOutputMode _treeInOutput = TreeInOutputMode.None;
    public TreeInOutputMode TreeInOutput
    {
        get => _treeInOutput;
        set { if (SetProperty(ref _treeInOutput, value)) MarkFieldManual("treeInOutput"); }
    }

    private bool _includeEndMarker;
    public bool IncludeEndMarker
    {
        get => _includeEndMarker;
        set { if (SetProperty(ref _includeEndMarker, value)) MarkFieldManual("includeEndMarker"); }
    }

    private bool _includeTruncationCheckText;
    public bool IncludeTruncationCheckText
    {
        get => _includeTruncationCheckText;
        set { if (SetProperty(ref _includeTruncationCheckText, value)) MarkFieldManual("includeTruncationCheckText"); }
    }

    private OutputFormat _outputFormat = OutputFormat.PlainText;
    public OutputFormat OutputFormat
    {
        get => _outputFormat;
        set
        {
            if (SetProperty(ref _outputFormat, value))
            {
                MarkFieldManual("outputFormat");
                OnPropertyChanged(nameof(IsXmlFormat));
            }
        }
    }

    private XmlSchemaKind _xmlSchema = XmlSchemaKind.SimpleFileTags;
    public XmlSchemaKind XmlSchema
    {
        get => _xmlSchema;
        set { if (SetProperty(ref _xmlSchema, value)) MarkFieldManual("xmlSchema"); }
    }

    private StructureTreePlacement _treePlacement = StructureTreePlacement.None;
    public StructureTreePlacement TreePlacement
    {
        get => _treePlacement;
        set { if (SetProperty(ref _treePlacement, value)) MarkFieldManual("structureTreePlacement"); }
    }

    private InstructionPlacement _instructionPlacement = InstructionPlacement.End;
    public InstructionPlacement InstructionPlacement
    {
        get => _instructionPlacement;
        set { if (SetProperty(ref _instructionPlacement, value)) MarkFieldManual("instructionPlacement"); }
    }

    private FileSortOrder _sortOrder = FileSortOrder.ByPath;
    public FileSortOrder SortOrder
    {
        get => _sortOrder;
        set { if (SetProperty(ref _sortOrder, value)) MarkFieldManual("defaultSortOrder"); }
    }

    private SecretProtectionMode _secretMode = SecretProtectionMode.SkipByNameRedactContent;
    public SecretProtectionMode SecretMode { get => _secretMode; set => SetProperty(ref _secretMode, value); }

    // Task / Instructions box + profile-specific extras
    private string _taskInstructions = string.Empty;
    public string TaskInstructions { get => _taskInstructions; set => SetProperty(ref _taskInstructions, value); }

    private bool _claudeAskToQuoteFirst;
    public bool ClaudeAskToQuoteFirst { get => _claudeAskToQuoteFirst; set => SetProperty(ref _claudeAskToQuoteFirst, value); }

    private string _geminiFinalConstraints = string.Empty;
    public string GeminiFinalConstraints { get => _geminiFinalConstraints; set => SetProperty(ref _geminiFinalConstraints, value); }

    private bool _warnOnInstructionFiles;
    public bool WarnOnInstructionFiles
    {
        get => _warnOnInstructionFiles;
        set { if (SetProperty(ref _warnOnInstructionFiles, value)) MarkFieldManual("warnOnInstructionFiles"); }
    }

    private InstructionFileHandling _instructionFileHandling = InstructionFileHandling.Warn;
    public InstructionFileHandling InstructionFileHandling { get => _instructionFileHandling; set => SetProperty(ref _instructionFileHandling, value); }

    private ChatGptPlan _chatGptPlan = ChatGptPlan.GoPlus;
    public ChatGptPlan ChatGptPlan { get => _chatGptPlan; set => SetProperty(ref _chatGptPlan, value); }

    // Cleanup options
    private bool _removeBlankLines;
    public bool RemoveBlankLines { get => _removeBlankLines; set => SetProperty(ref _removeBlankLines, value); }
    private bool _collapseBlankLines;
    public bool CollapseBlankLines { get => _collapseBlankLines; set => SetProperty(ref _collapseBlankLines, value); }
    private bool _trimTrailingWhitespace;
    public bool TrimTrailingWhitespace { get => _trimTrailingWhitespace; set => SetProperty(ref _trimTrailingWhitespace, value); }
    private bool _stripComments;
    public bool StripComments { get => _stripComments; set => SetProperty(ref _stripComments, value); }
    private bool _normalizeLineEndings;
    public bool NormalizeLineEndings { get => _normalizeLineEndings; set => SetProperty(ref _normalizeLineEndings, value); }
    private bool _convertTabsToSpaces;
    public bool ConvertTabsToSpaces { get => _convertTabsToSpaces; set => SetProperty(ref _convertTabsToSpaces, value); }

    // Metadata options
    private bool _metaSize;
    public bool MetaSize { get => _metaSize; set => SetProperty(ref _metaSize, value); }
    private bool _metaLines;
    public bool MetaLines { get => _metaLines; set { if (SetProperty(ref _metaLines, value)) MarkFieldManual("metaLines"); } }
    private bool _metaLastModified;
    public bool MetaLastModified { get => _metaLastModified; set => SetProperty(ref _metaLastModified, value); }
    private bool _metaTokens;
    public bool MetaTokens { get => _metaTokens; set { if (SetProperty(ref _metaTokens, value)) MarkFieldManual("metaTokens"); } }
    private bool _metaSha256;
    public bool MetaSha256 { get => _metaSha256; set => SetProperty(ref _metaSha256, value); }
    private bool _includeLineNumbers;
    public bool IncludeLineNumbers { get => _includeLineNumbers; set => SetProperty(ref _includeLineNumbers, value); }
    private bool _useRelativePaths;
    public bool UseRelativePaths { get => _useRelativePaths; set { if (SetProperty(ref _useRelativePaths, value)) MarkFieldManual("useRelativePaths"); } }

    // Noise & Dedupe
    private bool _deduplicateByHash;
    public bool DeduplicateByHash { get => _deduplicateByHash; set => SetProperty(ref _deduplicateByHash, value); }
    private bool _skipMinifiedOrGenerated;
    public bool SkipMinifiedOrGenerated { get => _skipMinifiedOrGenerated; set => SetProperty(ref _skipMinifiedOrGenerated, value); }

    // Git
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
    private bool _includeGitDiff;
    public bool IncludeGitDiff { get => _includeGitDiff; set => SetProperty(ref _includeGitDiff, value); }
    private bool _gitDiffSeparateFile;
    public bool GitDiffSeparateFile { get => _gitDiffSeparateFile; set => SetProperty(ref _gitDiffSeparateFile, value); }

    private bool _skipIfUnchanged;
    public bool SkipIfUnchanged { get => _skipIfUnchanged; set => SetProperty(ref _skipIfUnchanged, value); }
    private bool _treeInSeparateFile;
    public bool TreeInSeparateFile { get => _treeInSeparateFile; set => SetProperty(ref _treeInSeparateFile, value); }

    public ExportFilesViewModel()
    {
        _selectedTokenBudgetPreset = null;
    }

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
                SourcePathItems.Add(CreatePathItem(full));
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
            SourcePathItems.Add(CreatePathItem(full));
            ManualPathText = string.Empty;
            ManualPathError = null;
            addedPath = full;
            error = null;
            return true;
        }
        catch (Exception ex) { error = $"Invalid path: {ex.Message}"; ManualPathError = error; return false; }
    }

    public int AddExtensions(IEnumerable<string> extensions)
    {
        int added = 0;
        foreach (var raw in extensions)
        {
            var val = raw?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(val)) continue;
            if (!val.StartsWith('.')) val = "." + val;
            if (!Extensions.Any(e => string.Equals(e, val, StringComparison.OrdinalIgnoreCase))) { Extensions.Add(val); added++; }
        }
        return added;
    }

    public void RemoveSelectedPath()
    {
        if (SelectedSourcePathItem is not null)
        {
            SourcePaths.Remove(SelectedSourcePathItem.Path);
            SourcePathItems.Remove(SelectedSourcePathItem);
            SelectedSourcePathItem = null;
        }
    }

    public void ClearAllPaths()
    {
        SourcePaths.Clear();
        SourcePathItems.Clear();
        SelectedSourcePathItem = null;
    }

    public void RestorePaths(IEnumerable<string> paths)
    {
        ClearAllPaths();
        foreach (var p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p) && !SourcePaths.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
            {
                SourcePaths.Add(p);
                SourcePathItems.Add(CreatePathItem(p));
            }
        }
    }

    private SourcePathItem CreatePathItem(string path)
    {
        var st = _gitService.GetRepoStatus(path);
        var badge = st.IsGitRepo ? $"git: {st.Branch}{(st.IsDirty ? " *" : "")}" : string.Empty;
        return new SourcePathItem(path, badge);
    }

    public void ResetToDefaults(string? defaultOutDir = null)
    {
        _isApplyingProfile = true;
        try
        {
            ClearAllPaths();
            ReplaceCollection(Extensions, [".cs", ".ts", ".html", ".scss", ".json"]);
            UnlimitedDepth = true;
            MaxDepthText = "3";
            ReplaceCollection(ExcludedDirectories, Defaults.ExcludedDirectories);
            ExcludedFiles.Clear();
            IncludeGlobs.Clear();
            RespectGitIgnore = true;
            MaxFileSizeMbText = Defaults.DefaultMaxFileSizeMb.ToString(CultureInfo.InvariantCulture);
            OutputFileCountText = Defaults.DefaultOutputFileCount.ToString(CultureInfo.InvariantCulture);
            MaxLinesPerOutputText = string.Empty;
            MaxTokensPerFileText = string.Empty;
            MaxCharsPerOutputText = string.Empty;
            MaxSizeMbPerOutputText = string.Empty;
            MaxFilesPerChatText = string.Empty;
            MaxTotalKbPerChatText = string.Empty;
            MaxTotalTokensPerChatText = string.Empty;
            OutputPrefix = Defaults.DefaultOutputPrefix;
            OutputDirectory = string.IsNullOrWhiteSpace(defaultOutDir) ? Defaults.GetDefaultExportFilesDirectory() : defaultOutDir;
            SortOrder = FileSortOrder.ByPath;
            SecretMode = SecretProtectionMode.SkipByNameRedactContent;
            TaskInstructions = string.Empty;
            ClaudeAskToQuoteFirst = false;
            GeminiFinalConstraints = string.Empty;
            TaskAnchorPrefix = string.Empty;
            SingleUserMessageTaskStyle = false;
            InstructionFileHandling = InstructionFileHandling.Warn;
            RemoveBlankLines = CollapseBlankLines = TrimTrailingWhitespace = StripComments = NormalizeLineEndings = ConvertTabsToSpaces = false;
            MetaSize = MetaLastModified = MetaSha256 = IncludeLineNumbers = false;
            DeduplicateByHash = SkipMinifiedOrGenerated = false;
            GitFilterMode = GitFilterMode.All;
            GitSinceRef = "HEAD~1";
            GitLastNCommitsText = "5";
            IncludeGitDiff = GitDiffSeparateFile = SkipIfUnchanged = TreeInSeparateFile = false;
        }
        finally
        {
            _isApplyingProfile = false;
        }

        if (SelectedTargetProfile is not null && !SelectedTargetProfile.IsCustom)
        {
            ApplyTargetProfile(SelectedTargetProfile, clearOverrides: true);
        }
        else
        {
            _manualOverrides.Clear();
            ReadingMode = ProfileReadingMode.InlineContext;
            LimitEnforcement = LimitEnforcementMode.Strict;
            DeliveryMode = ExportDeliveryMode.BundledFiles;
            IncludeProfileTagInFilename = false;
            SkipExecutableScripts = false;
            WriteManifestFile = false;
            SplitMode = SplitMode.ByFileCount;
            OutputFormat = OutputFormat.PlainText;
            LeanMarkdownHeaders = false;
            XmlSchema = XmlSchemaKind.SimpleFileTags;
            TreePlacement = StructureTreePlacement.None;
            TreeInOutput = TreeInOutputMode.None;
            InstructionPlacement = InstructionPlacement.End;
            UseRelativePaths = false;
            MetaTokens = MetaLines = false;
            KeepFoldersTogether = false;
            IncludeFileOfMHeader = false;
            IncludeEndMarker = false;
            IncludeTruncationCheckText = false;
            SafetyMarginPercent = 20;
            WarnOnInstructionFiles = false;
            NotifyProfileStateChanged();
        }
    }

    public void LoadFromSettings(ExportFilesSettings s)
    {
        _isApplyingProfile = true;
        try
        {
            RestorePaths(s.SourcePaths);
            ReplaceCollection(Extensions, s.Extensions.Count > 0 ? s.Extensions : [".cs", ".ts", ".html", ".scss", ".json"]);
            UnlimitedDepth = s.UnlimitedDepth;
            MaxDepthText = (s.MaxDepth >= 1 ? s.MaxDepth : 3).ToString(CultureInfo.InvariantCulture);
            ReplaceCollection(ExcludedDirectories, s.ExcludedDirectories.Count > 0 ? s.ExcludedDirectories : Defaults.ExcludedDirectories);
            ReplaceCollection(ExcludedFiles, s.ExcludedFiles);
            ReplaceCollection(IncludeGlobs, s.IncludeGlobs);
            SetActivePackIds(s.ActiveExclusionPackIds ?? []);
            DismissedPackSuggestionsByRoot = s.DismissedPackSuggestionsByRoot is { Count: > 0 }
                ? s.DismissedPackSuggestionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            RespectGitIgnore = s.RespectGitIgnore;
            MaxFileSizeMbText = (s.MaxFileSizeMb > 0 ? s.MaxFileSizeMb : Defaults.DefaultMaxFileSizeMb).ToString(CultureInfo.InvariantCulture);
            SplitMode = s.SplitMode;
            OutputFileCountText = (s.OutputFileCount >= 1 ? s.OutputFileCount : 1).ToString(CultureInfo.InvariantCulture);
            MaxLinesPerOutputText = s.MaxLinesPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxTokensPerFileText = s.MaxTokensPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxCharsPerOutputText = s.MaxCharsPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxSizeMbPerOutputText = s.MaxSizeMbPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxFilesPerChatText = s.MaxFilesPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxTotalKbPerChatText = s.MaxTotalKbPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxTotalTokensPerChatText = s.MaxTotalTokensPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            SafetyMarginPercent = Math.Clamp(s.SafetyMarginPercent, 0, 60);
            KeepFoldersTogether = s.KeepFoldersTogether;
            IncludeFileOfMHeader = s.IncludeFileOfMHeader;
            OutputPrefix = string.IsNullOrWhiteSpace(s.OutputPrefix) ? Defaults.DefaultOutputPrefix : s.OutputPrefix;
            OutputDirectory = string.IsNullOrWhiteSpace(s.OutputDirectory) ? Defaults.GetDefaultExportFilesDirectory() : s.OutputDirectory;
            ReadingMode = s.ReadingMode;
            LimitEnforcement = s.LimitEnforcement;
            DeliveryMode = s.DeliveryMode;
            RawPackCreateZip = s.RawPackCreateZip;
            IncludeProfileTagInFilename = s.IncludeProfileTagInFilename;
            SkipExecutableScripts = s.SkipExecutableScripts;
            WriteManifestFile = s.WriteManifestFile;
            SingleUserMessageTaskStyle = s.SingleUserMessageTaskStyle;
            TaskAnchorPrefix = s.TaskAnchorPrefix ?? string.Empty;
            LeanMarkdownHeaders = s.LeanMarkdownHeaders;
            TreeInOutput = s.TreeInOutput;
            IncludeEndMarker = s.IncludeEndMarker;
            IncludeTruncationCheckText = s.IncludeTruncationCheckText;
            OutputFormat = s.OutputFormat;
            XmlSchema = s.XmlSchema;
            TreePlacement = s.TreePlacement;
            InstructionPlacement = s.InstructionPlacement;
            SortOrder = s.SortOrder;
            SecretMode = s.SecretMode;

            TaskInstructions = s.TaskInstructions ?? string.Empty;
            ClaudeAskToQuoteFirst = s.ClaudeAskToQuoteFirst;
            GeminiFinalConstraints = s.GeminiFinalConstraints ?? string.Empty;
            WarnOnInstructionFiles = s.WarnOnInstructionFiles;
            InstructionFileHandling = s.InstructionFileHandling;
            ChatGptPlan = s.ChatGptPlan;

            RemoveBlankLines = s.Cleanup.RemoveBlankLines;
            CollapseBlankLines = s.Cleanup.CollapseBlankLines;
            TrimTrailingWhitespace = s.Cleanup.TrimTrailingWhitespace;
            StripComments = s.Cleanup.StripComments;
            NormalizeLineEndings = s.Cleanup.NormalizeLineEndings;
            ConvertTabsToSpaces = s.Cleanup.ConvertTabsToSpaces;

            MetaSize = s.Metadata.IncludeSize;
            MetaLines = s.Metadata.IncludeLines;
            MetaLastModified = s.Metadata.IncludeLastModified;
            MetaTokens = s.Metadata.IncludeTokens;
            MetaSha256 = s.Metadata.IncludeSha256;
            IncludeLineNumbers = s.Metadata.IncludeLineNumbers;
            UseRelativePaths = s.Metadata.UseRelativePaths;

            DeduplicateByHash = s.DeduplicateByHash;
            SkipMinifiedOrGenerated = s.SkipMinifiedOrGenerated;
            GitFilterMode = s.GitFilterMode;
            GitSinceRef = string.IsNullOrWhiteSpace(s.GitSinceRef) ? "HEAD~1" : s.GitSinceRef;
            GitLastNCommitsText = Math.Max(1, s.GitLastNCommits).ToString(CultureInfo.InvariantCulture);
            IncludeGitDiff = s.IncludeGitDiff;
            GitDiffSeparateFile = s.GitDiffSeparateFile;
            SkipIfUnchanged = s.SkipIfUnchanged;
            TreeInSeparateFile = s.TreeInSeparateFile;
            SelectionsByRoot = s.SelectionsByRoot is { Count: > 0 }
                ? s.SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase);

            _manualOverrides.Clear();
            foreach (var ov in s.ManualOverrides) _manualOverrides.Add(ov);

            if (TargetProfiles.Count > 0)
            {
                var pid = string.IsNullOrWhiteSpace(s.TargetProfileId) || s.TargetProfileId.Equals("custom", StringComparison.OrdinalIgnoreCase)
                    ? "none"
                    : s.TargetProfileId;
                _selectedTargetProfile = TargetProfiles.FirstOrDefault(p => p.Id.Equals(pid, StringComparison.OrdinalIgnoreCase))
                                         ?? TargetProfiles.FirstOrDefault(p => p.IsCustom)
                                         ?? TargetProfiles.Last();
                RefreshTaskTemplates();
            }
        }
        finally
        {
            _isApplyingProfile = false;
        }

        // Re-sync all non-overridden ("auto") fields from the active profile so migrated defaults take effect immediately
        if (_selectedTargetProfile is { IsCustom: false })
        {
            ApplyTargetProfile(_selectedTargetProfile, clearOverrides: false);
        }
        else
        {
            NotifyProfileStateChanged();
        }
    }

    public ExportFilesSettings ToSettings() => new()
    {
        TargetProfileId = SelectedTargetProfile?.Id ?? "none",
        ManualOverrides = [.. _manualOverrides],
        SourcePaths = [.. SourcePaths],
        Extensions = [.. Extensions],
        UnlimitedDepth = UnlimitedDepth,
        MaxDepth = int.TryParse(MaxDepthText, out int d) && d >= 1 ? d : 3,
        ExcludedDirectories = [.. ExcludedDirectories],
        ExcludedFiles = [.. ExcludedFiles],
        IncludeGlobs = [.. IncludeGlobs],
        ActiveExclusionPackIds = GetActivePackIds(),
        DismissedPackSuggestionsByRoot = DismissedPackSuggestionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase),
        RespectGitIgnore = RespectGitIgnore,
        MaxFileSizeMb = double.TryParse(MaxFileSizeMbText, NumberStyles.Float, CultureInfo.InvariantCulture, out double sz) && sz > 0 ? sz : Defaults.DefaultMaxFileSizeMb,
        SplitMode = SplitMode,
        OutputFileCount = int.TryParse(OutputFileCountText, out int cnt) && cnt >= 1 ? cnt : 1,
        MaxLinesPerOutputFile = TryParsePositiveInt(MaxLinesPerOutputText, out int ml) ? ml : null,
        MaxTokensPerOutputFile = TryParsePositiveInt(MaxTokensPerFileText, out int mt) ? mt : null,
        MaxCharsPerOutputFile = TryParsePositiveInt(MaxCharsPerOutputText, out int mc) ? mc : null,
        MaxSizeMbPerOutputFile = TryParsePositiveDouble(MaxSizeMbPerOutputText, out double ms) ? ms : null,
        MaxFilesPerChat = TryParsePositiveInt(MaxFilesPerChatText, out int mf) ? mf : null,
        MaxTotalKbPerChat = TryParsePositiveDouble(MaxTotalKbPerChatText, out double mtkb) ? mtkb : null,
        MaxTotalTokensPerChat = TryParsePositiveInt(MaxTotalTokensPerChatText, out int mttok) ? mttok : null,
        MaxTokensPerFile = TryParsePositiveInt(MaxTokensPerFileText, out int mt2) ? mt2 : 128_000,
        SafetyMarginPercent = SafetyMarginPercent,
        KeepFoldersTogether = KeepFoldersTogether,
        IncludeFileOfMHeader = IncludeFileOfMHeader,
        OutputPrefix = string.IsNullOrWhiteSpace(OutputPrefix) ? Defaults.DefaultOutputPrefix : OutputPrefix.Trim(),
        OutputDirectory = string.IsNullOrWhiteSpace(OutputDirectory) ? Defaults.GetDefaultExportFilesDirectory() : OutputDirectory.Trim(),
        ReadingMode = ReadingMode,
        LimitEnforcement = LimitEnforcement,
        DeliveryMode = DeliveryMode,
        RawPackCreateZip = RawPackCreateZip,
        IncludeProfileTagInFilename = IncludeProfileTagInFilename,
        SkipExecutableScripts = SkipExecutableScripts,
        WriteManifestFile = WriteManifestFile,
        SingleUserMessageTaskStyle = SingleUserMessageTaskStyle,
        TaskAnchorPrefix = TaskAnchorPrefix,
        LeanMarkdownHeaders = LeanMarkdownHeaders,
        TreeInOutput = TreeInOutput,
        IncludeEndMarker = IncludeEndMarker,
        IncludeTruncationCheckText = IncludeTruncationCheckText,
        OutputFormat = OutputFormat,
        XmlSchema = XmlSchema,
        TreePlacement = TreePlacement,
        InstructionPlacement = InstructionPlacement,
        SortOrder = SortOrder,
        SecretMode = SecretMode,
        TaskInstructions = TaskInstructions,
        ClaudeAskToQuoteFirst = ClaudeAskToQuoteFirst,
        GeminiFinalConstraints = GeminiFinalConstraints,
        WarnOnInstructionFiles = WarnOnInstructionFiles,
        InstructionFileHandling = InstructionFileHandling,
        ChatGptPlan = ChatGptPlan,
        Cleanup = new CleanupOptions
        {
            RemoveBlankLines = RemoveBlankLines,
            CollapseBlankLines = CollapseBlankLines,
            TrimTrailingWhitespace = TrimTrailingWhitespace,
            StripComments = StripComments,
            NormalizeLineEndings = NormalizeLineEndings,
            ConvertTabsToSpaces = ConvertTabsToSpaces
        },
        Metadata = new HeaderMetadataOptions
        {
            IncludeSize = MetaSize,
            IncludeLines = MetaLines,
            IncludeLastModified = MetaLastModified,
            IncludeTokens = MetaTokens,
            IncludeSha256 = MetaSha256,
            IncludeLineNumbers = IncludeLineNumbers,
            UseRelativePaths = UseRelativePaths
        },
        DeduplicateByHash = DeduplicateByHash,
        SkipMinifiedOrGenerated = SkipMinifiedOrGenerated,
        GitFilterMode = GitFilterMode,
        GitSinceRef = GitSinceRef,
        GitLastNCommits = int.TryParse(GitLastNCommitsText, out int ln) && ln >= 1 ? ln : 5,
        IncludeGitDiff = IncludeGitDiff,
        GitDiffSeparateFile = GitDiffSeparateFile,
        SkipIfUnchanged = SkipIfUnchanged,
        TreeInSeparateFile = TreeInSeparateFile,
        SelectionsByRoot = SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
    };

    public void ApplyPreset(Preset preset)
    {
        _isApplyingProfile = true;
        try
        {
            if (preset.SourcePaths.Count > 0) RestorePaths(preset.SourcePaths);
            if (preset.Extensions.Count > 0) ReplaceCollection(Extensions, preset.Extensions);
            if (preset.ExcludedDirectories.Count > 0) ReplaceCollection(ExcludedDirectories, preset.ExcludedDirectories);
            ReplaceCollection(ExcludedFiles, preset.ExcludedFiles);
            ReplaceCollection(IncludeGlobs, preset.IncludeGlobs);
            SetActivePackIds(preset.ActiveExclusionPackIds ?? []);
            RespectGitIgnore = preset.RespectGitIgnore;
            UnlimitedDepth = preset.MaxDepth is null;
            if (preset.MaxDepth is >= 1) MaxDepthText = preset.MaxDepth.Value.ToString(CultureInfo.InvariantCulture);
            MaxFileSizeMbText = (preset.MaxFileSizeMb > 0 ? preset.MaxFileSizeMb : Defaults.DefaultMaxFileSizeMb).ToString(CultureInfo.InvariantCulture);
            SplitMode = preset.SplitMode;
            OutputFileCountText = (preset.OutputFileCount >= 1 ? preset.OutputFileCount : 1).ToString(CultureInfo.InvariantCulture);
            MaxLinesPerOutputText = preset.MaxLinesPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxTokensPerFileText = preset.MaxTokensPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxCharsPerOutputText = preset.MaxCharsPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxSizeMbPerOutputText = preset.MaxSizeMbPerOutputFile?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            MaxFilesPerChatText = preset.MaxFilesPerChat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            SafetyMarginPercent = Math.Clamp(preset.SafetyMarginPercent, 0, 60);
            KeepFoldersTogether = preset.KeepFoldersTogether;
            IncludeFileOfMHeader = preset.IncludeFileOfMHeader;
            if (!string.IsNullOrWhiteSpace(preset.OutputPrefix)) OutputPrefix = preset.OutputPrefix;
            OutputFormat = preset.OutputFormat;
            XmlSchema = preset.XmlSchema;
            TreePlacement = preset.TreePlacement;
            InstructionPlacement = preset.InstructionPlacement;
            SecretMode = preset.SecretMode;
            SortOrder = preset.SortOrder;
            if (!string.IsNullOrWhiteSpace(preset.TaskInstructions)) TaskInstructions = preset.TaskInstructions;
            if (preset.SelectionsByRoot is { Count: > 0 })
                SelectionsByRoot = preset.SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
            else
                SelectionsByRoot.Clear();

            _manualOverrides.Clear();
            foreach (var ov in preset.ManualOverrides) _manualOverrides.Add(ov);
            var pMatch = TargetProfiles.FirstOrDefault(p => p.Id.Equals(preset.TargetProfileId, StringComparison.OrdinalIgnoreCase));
            if (pMatch is not null) _selectedTargetProfile = pMatch;
            RefreshTaskTemplates();
        }
        finally
        {
            _isApplyingProfile = false;
        }
        NotifyProfileStateChanged();
    }

    public bool TryBuildOptions(
        int maxParallelism,
        TokenEstimatorKind estimatorKind,
        IReadOnlyList<ScannedFileItem>? preselected,
        bool includeFilesInTree,
        out ExportFilesOptions? options,
        out string? validationError,
        OutputLanguage outputLanguage = OutputLanguage.English)
    {
        if (MaxDepthError is not null) { options = null; validationError = $"Max Depth: {MaxDepthError}"; return false; }
        if (MaxFileSizeError is not null) { options = null; validationError = $"Max File Size: {MaxFileSizeError}"; return false; }
        if (OutputFileCountError is not null) { options = null; validationError = $"Output Files: {OutputFileCountError}"; return false; }
        if (MaxLinesError is not null) { options = null; validationError = $"Max Lines: {MaxLinesError}"; return false; }
        if (MaxTokensError is not null) { options = null; validationError = $"Max Tokens: {MaxTokensError}"; return false; }
        if (MaxCharsError is not null) { options = null; validationError = $"Max Chars: {MaxCharsError}"; return false; }
        if (MaxOutputSizeError is not null) { options = null; validationError = $"Max Output Size: {MaxOutputSizeError}"; return false; }
        if (MaxFilesPerChatError is not null) { options = null; validationError = $"Max Files/Chat: {MaxFilesPerChatError}"; return false; }

        int? maxTokOpt = TryParsePositiveInt(MaxTokensPerFileText, out int mt) ? mt : null;

        options = new ExportFilesOptions
        {
            SourcePaths = [.. SourcePaths],
            Extensions = [.. Extensions],
            MaxDepth = UnlimitedDepth ? null : int.Parse(MaxDepthText, CultureInfo.InvariantCulture),
            ExcludedDirectories = [.. ExcludedDirectories],
            ExcludedFiles = [.. ExcludedFiles],
            IncludeGlobs = [.. IncludeGlobs],
            ActiveExclusionPackIds = GetActivePackIds(),
            ExclusionPackCatalog = LoadedPackCatalog.Count > 0 ? LoadedPackCatalog : null,
            RespectGitIgnore = RespectGitIgnore,
            MaxFileSizeMb = double.Parse(MaxFileSizeMbText, NumberStyles.Float, CultureInfo.InvariantCulture),
            SplitMode = SplitMode,
            OutputFileCount = int.TryParse(OutputFileCountText, out int c) && c >= 1 ? c : 1,
            MaxLinesPerOutputFile = TryParsePositiveInt(MaxLinesPerOutputText, out int ml) ? ml : null,
            MaxTokensPerOutputFile = maxTokOpt,
            MaxCharsPerOutputFile = TryParsePositiveInt(MaxCharsPerOutputText, out int mc) ? mc : null,
            MaxSizeMbPerOutputFile = TryParsePositiveDouble(MaxSizeMbPerOutputText, out double ms) ? ms : null,
            MaxFilesPerChat = TryParsePositiveInt(MaxFilesPerChatText, out int mf) ? mf : null,
        MaxTotalKbPerChat = TryParsePositiveDouble(MaxTotalKbPerChatText, out double mtkb) ? mtkb : null,
        MaxTotalTokensPerChat = TryParsePositiveInt(MaxTotalTokensPerChatText, out int mttok) ? mttok : null,
            MaxTokensPerFile = maxTokOpt ?? 128_000,
            SafetyMarginPercent = SafetyMarginPercent,
            KeepFoldersTogether = KeepFoldersTogether,
            IncludeFileOfMHeader = IncludeFileOfMHeader,
            OutputPrefix = string.IsNullOrWhiteSpace(OutputPrefix) ? Defaults.DefaultOutputPrefix : OutputPrefix.Trim(),
            OutputDirectory = string.IsNullOrWhiteSpace(OutputDirectory) ? Defaults.GetDefaultExportFilesDirectory() : OutputDirectory.Trim(),
            Format = OutputFormat,
            XmlSchema = XmlSchema,
            SortOrder = SortOrder,
            SecretMode = SecretMode,
            ProfileId = SelectedTargetProfile?.Id ?? "none",
            ActiveProfile = SelectedTargetProfile,
            ReadingMode = ReadingMode,
            LimitEnforcement = LimitEnforcement,
            DeliveryMode = DeliveryMode,
            RawPackCreateZip = RawPackCreateZip,
            IncludeProfileTagInFilename = IncludeProfileTagInFilename,
            SkipExecutableScripts = SkipExecutableScripts,
            WriteManifestFile = WriteManifestFile,
            RawPackNote = SelectedTargetProfile?.RawPackNote,
            SingleUserMessageTaskStyle = SingleUserMessageTaskStyle,
            TaskAnchorPrefix = TaskAnchorPrefix,
            LeanMarkdownHeaders = LeanMarkdownHeaders,
            TreePlacement = TreePlacement,
            TreeInOutput = TreeInOutput,
            InstructionPlacement = InstructionPlacement,
            IncludeEndMarker = IncludeEndMarker,
            IncludeTruncationCheckText = IncludeTruncationCheckText,
            OutputLanguage = outputLanguage,
            TaskInstructions = TaskInstructions,
            ClaudeAskToQuoteFirst = ClaudeAskToQuoteFirst,
            GeminiFinalConstraints = GeminiFinalConstraints,
            WarnOnInstructionFiles = WarnOnInstructionFiles,
            InstructionFileHandling = InstructionFileHandling,
            NoSystemPromptHint = SelectedTargetProfile?.NoSystemPromptHint ?? false,
            ChatGptPlan = ChatGptPlan,
            IncludeFilesInTree = includeFilesInTree,
            Cleanup = new CleanupOptions
            {
                RemoveBlankLines = RemoveBlankLines,
                CollapseBlankLines = CollapseBlankLines,
                TrimTrailingWhitespace = TrimTrailingWhitespace,
                StripComments = StripComments,
                NormalizeLineEndings = NormalizeLineEndings,
                ConvertTabsToSpaces = ConvertTabsToSpaces
            },
            Metadata = new HeaderMetadataOptions
            {
                IncludeSize = MetaSize,
                IncludeLines = MetaLines,
                IncludeLastModified = MetaLastModified,
                IncludeTokens = MetaTokens,
                IncludeSha256 = MetaSha256,
                IncludeLineNumbers = IncludeLineNumbers,
                UseRelativePaths = UseRelativePaths
            },
            DeduplicateByHash = DeduplicateByHash,
            SkipMinifiedOrGenerated = SkipMinifiedOrGenerated,
            GitFilterMode = GitFilterMode,
            GitSinceRef = GitSinceRef,
            GitLastNCommits = int.TryParse(GitLastNCommitsText, out int ln) && ln >= 1 ? ln : 5,
            IncludeGitDiff = IncludeGitDiff,
            GitDiffSeparateFile = GitDiffSeparateFile,
            SkipIfUnchanged = SkipIfUnchanged,
            MaxParallelism = maxParallelism,
            TokenEstimatorKind = estimatorKind,
            PreselectedFiles = preselected,
            SelectionsByRoot = SelectionsByRoot.Count > 0
                ? SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
                : null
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
