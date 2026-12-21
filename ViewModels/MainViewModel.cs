using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;
using ProjectExporter.Models;
using ProjectExporter.Services;
using ThemeMode = ProjectExporter.Models.ThemeMode;
using ProjectExporter.Views;

namespace ProjectExporter.ViewModels;

public sealed record SummaryMetric(string Label, string Value);

public sealed class BatchFileAssignment : ObservableObject
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);

    private int _groupNumber = 1;
    public int GroupNumber
    {
        get => _groupNumber;
        set => SetProperty(ref _groupNumber, Math.Max(1, value));
    }
}

public sealed class BatchGroupItem : ObservableObject
{
    public int GroupNumber { get; init; }
    public int TotalGroups { get; init; }
    public List<string> FilePaths { get; init; } = [];
    public string Header => $"Group {GroupNumber} of {TotalGroups} ({FilePaths.Count} file(s))";
    public string FilesListDisplay => string.Join(", ", FilePaths.Select(Path.GetFileName));

    private bool _isSent;
    public bool IsSent
    {
        get => _isSent;
        set => SetProperty(ref _isSent, value);
    }
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly FileExporterService _fileExporter = new();
    private readonly StructureExporterService _structureExporter = new();
    private readonly ExportAllService _exportAllService = new();
    private readonly SettingsService _settingsService = new();
    private readonly TargetProfileService _profileService = new();
    private readonly ExclusionPackService _packService = new();
    private List<PackDetectionSuggestion> _currentPackSuggestions = [];
    private readonly ClearUndoManager _undoManager = new();

    private CancellationTokenSource? _cts;
    private readonly List<FileSystemWatcher> _watchers = [];
    private System.Threading.Timer? _watchDebounceTimer;
    private FileSystemWatcher? _profilesFileWatcher;
    private DateTime _lastProfileSaveUtc = DateTime.MinValue;
    private readonly DispatcherTimer _undoBannerTimer;

    private bool _profilesChangedOnDisk;
    public bool ProfilesChangedOnDisk { get => _profilesChangedOnDisk; set => SetProperty(ref _profilesChangedOnDisk, value); }

    private IReadOnlyList<ExportManifestEntry> _lastCalibrationManifest = [];
    private int _lastExportLines;
    private int _lastExportChars;
    private int _lastExportTokens;
    private int _lastFirstFileTreeLines;

    public IReadOnlyList<ExportManifestEntry> LastCalibrationManifest => _lastCalibrationManifest;
    public int LastExportLines => _lastExportLines;
    public int LastExportChars => _lastExportChars;
    public int LastExportTokens => _lastExportTokens;

    public ExportFilesViewModel FilesVm { get; } = new();
    public ExportStructureViewModel StructureVm { get; } = new();

    public ObservableCollection<LogEntry> Logs { get; } = [];
    public ObservableCollection<Preset> Presets { get; } = [];
    public ObservableCollection<SummaryMetric> SummaryMetrics { get; } = [];
    public ObservableCollection<CreatedOutputFile> CreatedOutputs { get; } = [];
    public ObservableCollection<ScannedFileItem> PreviewFiles { get; } = [];
    public ObservableCollection<HistoryEntry> HistoryItems { get; } = [];
    public ObservableCollection<ProfileWarning> ProfileWarnings { get; } = [];
    public ObservableCollection<ProfileWarning> ConflictWarnings { get; } = [];
    public ObservableCollection<EffectiveSettingRow> EffectiveSettingsRows { get; } = [];
    public ObservableCollection<ProfileComparisonRow> ProfileComparisons { get; } = [];
    public ObservableCollection<BatchFileAssignment> BatchFileAssignments { get; } = [];
    public ObservableCollection<BatchGroupItem> BatchGroups { get; } = [];

    public ICollectionView FilteredPreviewFiles { get; }

    public IReadOnlyList<ThemeSwatchItem> AvailableThemes => ThemeService.AvailableThemes.ToList();
    public IReadOnlyList<AccentPreset> AccentPresets => ThemeService.AccentPresets.ToList();
    public IReadOnlyList<string> UiFontChoices => ThemeService.UiFontChoices;
    public IReadOnlyList<string> MonoFontChoices => ThemeService.MonoFontChoices;
    public IReadOnlyList<TextSizePreset> TextSizePresets { get; } = [TextSizePreset.Small, TextSizePreset.Medium, TextSizePreset.Large, TextSizePreset.ExtraLarge];
    public IReadOnlyList<TokenEstimatorKind> TokenEstimatorKinds { get; } = [TokenEstimatorKind.Heuristic, TokenEstimatorKind.CodeAware];

    // Tabs: 0=Export Files, 1=Export Structure, 2=Export All, 3=History, 4=Settings
    private int _selectedTabIndex;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnPropertyChanged(nameof(IsExportFilesTab));
                OnPropertyChanged(nameof(IsExportStructureTab));
                OnPropertyChanged(nameof(IsExportAllTab));
                OnPropertyChanged(nameof(IsHistoryTab));
                OnPropertyChanged(nameof(IsSettingsTab));
                OnPropertyChanged(nameof(CanScanPreview));
                RelayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsExportFilesTab => SelectedTabIndex == 0;
    public bool IsExportStructureTab => SelectedTabIndex == 1;
    public bool IsExportAllTab => SelectedTabIndex == 2;
    public bool IsHistoryTab => SelectedTabIndex == 3;
    public bool IsSettingsTab => SelectedTabIndex == 4;
    public bool CanScanPreview => SelectedTabIndex is 0 or 2;

    // ==================== APPEARANCE & TYPOGRAPHY ====================

    private ThemeMode _selectedTheme = ThemeMode.Burgundy;
    public ThemeMode SelectedTheme
    {
        get => _selectedTheme;
        set
        {
            if (SetProperty(ref _selectedTheme, value))
            {
                ThemeService.ApplyTheme(value, CustomAccentHex);
                OnPropertyChanged(nameof(CurrentThemeLabel));
                OnPropertyChanged(nameof(CurrentThemeButtonText));
            }
        }
    }

    public string CurrentThemeLabel => AvailableThemes.FirstOrDefault(t => t.Mode == SelectedTheme)?.Label ?? SelectedTheme.ToString();

    private string? _customAccentHex;
    public string? CustomAccentHex
    {
        get => _customAccentHex;
        set
        {
            if (SetProperty(ref _customAccentHex, value))
            {
                ThemeService.ApplyTheme(SelectedTheme, value);
            }
        }
    }

    private string _customAccentInput = "#A81E42";
    public string CustomAccentInput { get => _customAccentInput; set => SetProperty(ref _customAccentInput, value); }

    private TextSizePreset _selectedTextSize = TextSizePreset.Medium;
    public TextSizePreset SelectedTextSize
    {
        get => _selectedTextSize;
        set { if (SetProperty(ref _selectedTextSize, value)) ApplyCurrentTypography(); }
    }

    private double _uiScalePercent = 100.0;
    public double UiScalePercent
    {
        get => _uiScalePercent;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 90.0, 150.0);
            if (SetProperty(ref _uiScalePercent, clamped))
            {
                OnPropertyChanged(nameof(UiScaleFactor));
                OnPropertyChanged(nameof(UiScaleLabel));
            }
        }
    }

    public double UiScaleFactor => UiScalePercent / 100.0;
    public string UiScaleLabel => $"{UiScalePercent:0}%";

    private string _uiFontFamily = "Segoe UI Variable Text";
    public string UiFontFamily
    {
        get => _uiFontFamily;
        set { if (SetProperty(ref _uiFontFamily, value)) ApplyCurrentTypography(); }
    }

    private string _monoFontFamily = "Cascadia Code";
    public string MonoFontFamily
    {
        get => _monoFontFamily;
        set { if (SetProperty(ref _monoFontFamily, value)) ApplyCurrentTypography(); }
    }

    private double _monoFontSize = 13.0;
    public double MonoFontSize
    {
        get => _monoFontSize;
        set { if (SetProperty(ref _monoFontSize, Math.Clamp(value, 10.0, 22.0))) ApplyCurrentTypography(); }
    }

    private void ApplyCurrentTypography() =>
        ThemeService.ApplyTypography(SelectedTextSize, UiFontFamily, MonoFontFamily, MonoFontSize);

    // ==================== LANGUAGE, OUTPUT LANGUAGE & DIGIT STYLE (PHASE 4a) ====================
    public IReadOnlyList<UiLanguage> UiLanguages { get; } = [UiLanguage.English, UiLanguage.Arabic];
    public IReadOnlyList<OutputLanguage> OutputLanguages { get; } = [OutputLanguage.English, OutputLanguage.Arabic];
    public IReadOnlyList<DigitStyle> DigitStyles { get; } = [DigitStyle.Western, DigitStyle.ArabicIndic];

    private UiLanguage _selectedUiLanguage = UiLanguage.English;
    public UiLanguage SelectedUiLanguage
    {
        get => _selectedUiLanguage;
        set
        {
            if (SetProperty(ref _selectedUiLanguage, value))
            {
                LocalizationService.Instance.CurrentLanguage = value;
                ApplyFlowDirectionToAllWindows();
                FilesVm.RefreshLocalizedStrings();
                RefreshPackSuggestions();
                RefreshProfileAnalysis();
                OnPropertyChanged(nameof(UiScaleLabel));
                OnPropertyChanged(nameof(WatchButtonText));
                OnPropertyChanged(nameof(ExplorerStatusText));
                OnPropertyChanged(nameof(CurrentThemeButtonText));
                OnPropertyChanged(nameof(AvailableThemes));
                OnPropertyChanged(nameof(AccentPresets));
                StructureVm.RefreshLocalizedStrings();
                if (StatusText is "Ready" or "جاهز") StatusText = LocalizationService.Instance["status.ready"];
            }
        }
    }

    private OutputLanguage _selectedOutputLanguage = OutputLanguage.English;
    public OutputLanguage SelectedOutputLanguage
    {
        get => _selectedOutputLanguage;
        set => SetProperty(ref _selectedOutputLanguage, value);
    }

    private DigitStyle _selectedDigitStyle = DigitStyle.Western;
    public DigitStyle SelectedDigitStyle
    {
        get => _selectedDigitStyle;
        set
        {
            if (SetProperty(ref _selectedDigitStyle, value))
            {
                LocalizationService.Instance.DigitStyle = value;
                FilesVm.RefreshLocalizedStrings();
                OnPropertyChanged(nameof(UiScaleLabel));
            }
        }
    }

    public static void ApplyFlowDirectionToAllWindows()
    {
        var app = Application.Current;
        if (app is null) return;
        var dir = LocalizationService.Instance.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        foreach (Window win in app.Windows)
            win.FlowDirection = dir;
    }

    // ==================== GLOBAL SETTINGS ====================

    private string _defaultOutputDirectory = Defaults.GetDefaultExportFilesDirectory();
    public string DefaultOutputDirectory { get => _defaultOutputDirectory; set => SetProperty(ref _defaultOutputDirectory, value); }

    private TokenEstimatorKind _tokenEstimator = TokenEstimatorKind.Heuristic;
    public TokenEstimatorKind TokenEstimator { get => _tokenEstimator; set => SetProperty(ref _tokenEstimator, value); }

    private bool _confirmBeforeOverwrite;
    public bool ConfirmBeforeOverwrite { get => _confirmBeforeOverwrite; set => SetProperty(ref _confirmBeforeOverwrite, value); }

    private int _maxParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8);
    public int MaxParallelism { get => _maxParallelism; set => SetProperty(ref _maxParallelism, Math.Clamp(value, 1, 16)); }

    private bool _autoOpenOutputFolder;
    public bool AutoOpenOutputFolder { get => _autoOpenOutputFolder; set => SetProperty(ref _autoOpenOutputFolder, value); }

    private bool _toastWhenMinimized = true;
    public bool ToastWhenMinimized { get => _toastWhenMinimized; set => SetProperty(ref _toastWhenMinimized, value); }

    private bool _isExplorerRegistered;
    public bool IsExplorerRegistered
    {
        get => _isExplorerRegistered;
        set { if (SetProperty(ref _isExplorerRegistered, value)) OnPropertyChanged(nameof(ExplorerStatusText)); }
    }

    public string ExplorerStatusText => IsExplorerRegistered
        ? LocalizationService.Instance["settings.explorer_registered"]
        : LocalizationService.Instance["settings.explorer_not_registered"];

    public string CurrentThemeButtonText
    {
        get
        {
            var loc = LocalizationService.Instance;
            var key = $"theme.{SelectedTheme}";
            var themeName = loc.Get(key);
            if (themeName == key) themeName = CurrentThemeLabel;
            return loc.Format("nav.theme_prefix", themeName);
        }
    }

    // ==================== PROFILE INSPECTOR, OVERHEAD & UNDO BAR ====================

    private string _overheadSummaryText = string.Empty;
    public string OverheadSummaryText
    {
        get => _overheadSummaryText;
        set { if (SetProperty(ref _overheadSummaryText, value)) OnPropertyChanged(nameof(HasOverheadSummary)); }
    }

    public bool HasOverheadSummary => !string.IsNullOrWhiteSpace(OverheadSummaryText);
    public bool HasProfileWarnings => ProfileWarnings.Count > 0;
    public bool HasProfileComparisons => ProfileComparisons.Count > 0;

    private string? _undoBarMessage;
    public string? UndoBarMessage
    {
        get => _undoBarMessage;
        set { if (SetProperty(ref _undoBarMessage, value)) OnPropertyChanged(nameof(HasUndoBar)); }
    }

    public bool HasUndoBar => !string.IsNullOrWhiteSpace(UndoBarMessage);

    // Presets
    private Preset? _selectedPreset;
    public Preset? SelectedPreset
    {
        get => _selectedPreset;
        set { if (SetProperty(ref _selectedPreset, value)) RelayCommand.RaiseCanExecuteChanged(); }
    }

    // Dry Run / Preview
    private bool _hasPreviewFiles;
    public bool HasPreviewFiles { get => _hasPreviewFiles; set { if (SetProperty(ref _hasPreviewFiles, value)) RelayCommand.RaiseCanExecuteChanged(); } }

    private string _previewSearchText = string.Empty;
    public string PreviewSearchText { get => _previewSearchText; set { if (SetProperty(ref _previewSearchText, value)) FilteredPreviewFiles.Refresh(); } }

    public IReadOnlyList<string> PreviewFilterModes { get; } = ["All", "Only Manual Exclusions", "Only NEW"];
    private string _selectedPreviewFilterMode = "All";
    public string SelectedPreviewFilterMode
    {
        get => _selectedPreviewFilterMode;
        set { if (SetProperty(ref _selectedPreviewFilterMode, value)) FilteredPreviewFiles.Refresh(); }
    }

    private bool _isPreviewOutOfDate;
    public bool IsPreviewOutOfDate { get => _isPreviewOutOfDate; set => SetProperty(ref _isPreviewOutOfDate, value); }

    private string _packSuggestionsBannerText = string.Empty;
    public string PackSuggestionsBannerText
    {
        get => _packSuggestionsBannerText;
        set { if (SetProperty(ref _packSuggestionsBannerText, value)) OnPropertyChanged(nameof(HasPackSuggestions)); }
    }
    public bool HasPackSuggestions => !string.IsNullOrWhiteSpace(PackSuggestionsBannerText);

    private bool _suppressSelectionSync;

    private string _previewSelectedSummary = string.Empty;
    public string PreviewSelectedSummary { get => _previewSelectedSummary; set => SetProperty(ref _previewSelectedSummary, value); }

    // Insights
    private ProjectInsights? _currentInsights;
    public ProjectInsights? CurrentInsights { get => _currentInsights; set { if (SetProperty(ref _currentInsights, value)) OnPropertyChanged(nameof(HasInsights)); } }
    public bool HasInsights => CurrentInsights is { TotalFiles: > 0 };

    // History
    private HistoryEntry? _selectedHistoryEntry;
    public HistoryEntry? SelectedHistoryEntry { get => _selectedHistoryEntry; set { if (SetProperty(ref _selectedHistoryEntry, value)) RelayCommand.RaiseCanExecuteChanged(); } }

    // Watch mode
    private bool _isWatching;
    public bool IsWatching { get => _isWatching; set { if (SetProperty(ref _isWatching, value)) OnPropertyChanged(nameof(WatchButtonText)); } }
    public string WatchButtonText => IsWatching
        ? LocalizationService.Instance["files.watch_stop"]
        : LocalizationService.Instance["files.watch_start"];

    // Run / Progress / Banner / Summary
    private bool _isRunning;
    public bool IsRunning { get => _isRunning; set { if (SetProperty(ref _isRunning, value)) RelayCommand.RaiseCanExecuteChanged(); } }

    private int _progressPercent;
    public int ProgressPercent { get => _progressPercent; set => SetProperty(ref _progressPercent, value); }

    private bool _isProgressIndeterminate;
    public bool IsProgressIndeterminate { get => _isProgressIndeterminate; set => SetProperty(ref _isProgressIndeterminate, value); }

    private string _statusText = "Ready";
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }

    private string? _bannerMessage;
    public string? BannerMessage { get => _bannerMessage; set => SetProperty(ref _bannerMessage, value); }

    private bool _isBannerError;
    public bool IsBannerError { get => _isBannerError; set => SetProperty(ref _isBannerError, value); }

    private bool _hasSummary;
    public bool HasSummary { get => _hasSummary; set => SetProperty(ref _hasSummary, value); }

    private string _summaryTitle = string.Empty;
    public string SummaryTitle { get => _summaryTitle; set => SetProperty(ref _summaryTitle, value); }

    private string? _lastOutputFolder;
    public string? LastOutputFolder { get => _lastOutputFolder; set { if (SetProperty(ref _lastOutputFolder, value)) RelayCommand.RaiseCanExecuteChanged(); } }

    private List<string> _lastOutputFiles = [];
    public bool HasOutputFiles => _lastOutputFiles.Count > 0;

    // ==================== COMMANDS ====================
    public RelayCommand RunCommand { get; }
    public RelayCommand ScanPreviewCommand { get; }
    public RelayCommand ExportSelectedCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ClearAllFieldsCommand { get; }
    public RelayCommand UndoClearCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand DismissBannerCommand { get; }
    public RelayCommand DismissSummaryCommand { get; }

    public RelayCommand ResetAllToProfileCommand { get; }
    public RelayCommand ResetProfileFieldCommand { get; }
    public RelayCommand SaveEditsToProfileCommand { get; }
    public RelayCommand DuplicateModelCommand { get; }
    public RelayCommand DeleteModelCommand { get; }
    public RelayCommand ExportModelJsonCommand { get; }
    public RelayCommand ImportModelJsonCommand { get; }
    public RelayCommand OpenProfilesJsonCommand { get; }
    public RelayCommand ReloadProfilesCommand { get; }
    public RelayCommand RestoreBuiltInProfilesCommand { get; }
    public RelayCommand ApplyWarningActionCommand { get; }
    public RelayCommand GeminiUseMarkdownOnlyCommand { get; }
    public RelayCommand CopyTaskTextCommand { get; }
    public RelayCommand ResetMeasuredLimitsCommand { get; }

    // Opt-in Batch Helper commands (only run when user explicitly clicks them)
    public RelayCommand BuildBatchesByCapCommand { get; }
    public RelayCommand BuildBatchesByTotalSizeCommand { get; }
    public RelayCommand BuildBatchesManualCommand { get; }
    public RelayCommand CreateBatchFoldersCommand { get; }
    public RelayCommand CopyBatchGroupMessageCommand { get; }

    public RelayCommand SelectThemeCommand { get; }
    public RelayCommand CycleQuickThemeCommand { get; }
    public RelayCommand SelectAccentPresetCommand { get; }
    public RelayCommand ApplyCustomAccentCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand ZoomResetCommand { get; }

    public RelayCommand OpenOutputFolderCommand { get; }
    public RelayCommand RevealInExplorerCommand { get; }
    public RelayCommand CopyOutputToClipboardCommand { get; }
    public RelayCommand CopyFilesAsAttachmentCommand { get; }
    public RelayCommand ZipOutputsCommand { get; }

    public RelayCommand AddFolderCommand { get; }
    public RelayCommand AddFilesCommand { get; }
    public RelayCommand AddManualPathCommand { get; }
    public RelayCommand RemovePathCommand { get; }
    public RelayCommand ClearPathsCommand { get; }
    public RelayCommand BrowseOutputDirCommand { get; }
    public RelayCommand BrowseDefaultOutputDirCommand { get; }
    public RelayCommand BrowseStructureFileCommand { get; }
    public RelayCommand CopyPreviewCommand { get; }

    public RelayCommand SelectAllPreviewCommand { get; }
    public RelayCommand SelectNonePreviewCommand { get; }
    public RelayCommand InvertPreviewSelectionCommand { get; }
    public RelayCommand ToggleSelectionModeCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand UseExactSelectionFromPreviewCommand { get; }
    public RelayCommand ExportSelectionJsonCommand { get; }
    public RelayCommand ApplySuggestedPacksCommand { get; }
    public RelayCommand DismissPackSuggestionsCommand { get; }
    public RelayCommand PreviewPackCommand { get; }
    public RelayCommand OpenPacksJsonCommand { get; }
    public RelayCommand ReloadPacksCommand { get; }
    public RelayCommand RestoreBuiltInPacksCommand { get; }
    public RelayCommand ClearExclusionPacksCommand { get; }

    public RelayCommand LoadPresetCommand { get; }
    public RelayCommand DeletePresetCommand { get; }
    public RelayCommand ToggleWatchCommand { get; }

    public RelayCommand RerunHistoryCommand { get; }
    public RelayCommand ClearHistoryCommand { get; }

    public RelayCommand RegisterExplorerCommand { get; }
    public RelayCommand UnregisterExplorerCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }
    public RelayCommand OpenLocalesFolderCommand { get; }
    public RelayCommand ResetAllSettingsCommand { get; }

    public MainViewModel()
    {
        FilteredPreviewFiles = CollectionViewSource.GetDefaultView(PreviewFiles);
        FilteredPreviewFiles.Filter = FilterPreviewItem;

        _undoBannerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _undoBannerTimer.Tick += (_, _) =>
        {
            _undoBannerTimer.Stop();
            UndoBarMessage = null;
        };

        RunCommand = new RelayCommand(async () => await RunCurrentToolAsync(), () => !IsRunning);
        ScanPreviewCommand = new RelayCommand(async () => await ScanAndPreviewAsync(), () => !IsRunning && CanScanPreview);
        ExportSelectedCommand = new RelayCommand(async () => await ExportSelectedFromPreviewAsync(), () => !IsRunning && HasPreviewFiles);
        CancelCommand = new RelayCommand(CancelRun, () => IsRunning);
        ClearAllFieldsCommand = new RelayCommand(ClearAllFieldsForCurrentTab, () => !IsRunning);
        UndoClearCommand = new RelayCommand(UndoLastClear, () => _undoManager.CanUndo);
        ClearLogCommand = new RelayCommand(() => Logs.Clear());
        DismissBannerCommand = new RelayCommand(() => BannerMessage = null);
        DismissSummaryCommand = new RelayCommand(() => HasSummary = false);

        ResetAllToProfileCommand = new RelayCommand(() =>
        {
            FilesVm.ResetAllToProfile();
            AddLog(LogLevel.Info, $"Reset all fields to profile \"{FilesVm.SelectedTargetProfile?.Name}\".");
            RefreshProfileAnalysis();
        }, () => !IsRunning && FilesVm.IsProfileActive);

        ResetProfileFieldCommand = new RelayCommand(param =>
        {
            if (param is string key)
            {
                FilesVm.ResetFieldToProfile(key);
                AddLog(LogLevel.Info, $"Restored \"{key}\" to profile default.");
                RefreshProfileAnalysis();
            }
        });

        SaveEditsToProfileCommand = new RelayCommand(SaveEditsToCurrentProfile, () => !IsRunning && FilesVm.IsProfileActive);
        DuplicateModelCommand = new RelayCommand(DuplicateSelectedModel, () => !IsRunning && FilesVm.SelectedTargetProfile is not null);
        DeleteModelCommand = new RelayCommand(DeleteSelectedModel, () => !IsRunning && FilesVm.SelectedTargetProfile is { IsCustom: false });
        ExportModelJsonCommand = new RelayCommand(ExportSelectedModelJson, () => FilesVm.SelectedTargetProfile is not null);
        ImportModelJsonCommand = new RelayCommand(ImportModelJson, () => !IsRunning);

        OpenProfilesJsonCommand = new RelayCommand(OpenProfilesJson);
        ReloadProfilesCommand = new RelayCommand(ReloadProfilesFromDisk, () => !IsRunning);
        RestoreBuiltInProfilesCommand = new RelayCommand(RestoreBuiltInProfiles, () => !IsRunning);
        ApplyWarningActionCommand = new RelayCommand(param =>
        {
            if (param is string actionId) ApplyProfileWarningAction(actionId);
        });
        GeminiUseMarkdownOnlyCommand = new RelayCommand(() =>
        {
            FilesVm.OutputFormat = OutputFormat.Markdown;
            AddLog(LogLevel.Info, "Switched Gemini output to pure Markdown only (no XML tags mixed).");
            RefreshProfileAnalysis();
        });
        CopyTaskTextCommand = new RelayCommand(CopyTaskTextToClipboard);
        ResetMeasuredLimitsCommand = new RelayCommand(ResetSelectedProfileMeasuredLimits, () => !IsRunning && FilesVm.HasMeasuredLimits);

        BuildBatchesByCapCommand = new RelayCommand(BuildBatchesByCap, () => HasOutputFiles);
        BuildBatchesByTotalSizeCommand = new RelayCommand(BuildBatchesByTotalSize, () => HasOutputFiles);
        BuildBatchesManualCommand = new RelayCommand(BuildBatchesFromManualAssignments, () => BatchFileAssignments.Count > 0);
        CreateBatchFoldersCommand = new RelayCommand(CreateBatchFoldersOnDisk, () => BatchGroups.Count > 0);
        CopyBatchGroupMessageCommand = new RelayCommand(param =>
        {
            if (param is BatchGroupItem group) CopyBatchGroupMessage(group);
        });

        SelectThemeCommand = new RelayCommand(param =>
        {
            if (param is ThemeMode mode) SelectedTheme = mode;
        });
        CycleQuickThemeCommand = new RelayCommand(CycleQuickTheme);
        SelectAccentPresetCommand = new RelayCommand(param =>
        {
            if (param is AccentPreset preset)
            {
                CustomAccentHex = preset.HexColor;
                if (!string.IsNullOrWhiteSpace(preset.HexColor)) CustomAccentInput = preset.HexColor;
            }
        });
        ApplyCustomAccentCommand = new RelayCommand(() =>
        {
            if (ThemeService.TryParseColor(CustomAccentInput, out _))
            {
                CustomAccentHex = CustomAccentInput.Trim();
                AddLog(LogLevel.Info, $"Applied custom accent color {CustomAccentHex}.");
            }
            else
            {
                ShowBanner($"Invalid hex color: {CustomAccentInput}. Example: #A81E42", isError: true);
            }
        });

        ZoomInCommand = new RelayCommand(() => UiScalePercent += 10);
        ZoomOutCommand = new RelayCommand(() => UiScalePercent -= 10);
        ZoomResetCommand = new RelayCommand(() => UiScalePercent = 100);

        OpenOutputFolderCommand = new RelayCommand(OpenOutputFolder, () => !string.IsNullOrWhiteSpace(LastOutputFolder));
        RevealInExplorerCommand = new RelayCommand(RevealInExplorer, () => HasOutputFiles);
        CopyOutputToClipboardCommand = new RelayCommand(CopyOutputToClipboard, () => HasOutputFiles);
        CopyFilesAsAttachmentCommand = new RelayCommand(CopyFilesAsAttachment, () => HasOutputFiles);
        ZipOutputsCommand = new RelayCommand(ZipOutputs, () => HasOutputFiles);

        AddFolderCommand = new RelayCommand(AddFolder, () => !IsRunning);
        AddFilesCommand = new RelayCommand(AddFiles, () => !IsRunning);
        AddManualPathCommand = new RelayCommand(AddManualPath, () => !IsRunning);
        RemovePathCommand = new RelayCommand(RemoveSelectedPath, () => !IsRunning);
        ClearPathsCommand = new RelayCommand(ClearPathsWithUndo, () => !IsRunning);
        BrowseOutputDirCommand = new RelayCommand(BrowseOutputDir, () => !IsRunning);
        BrowseDefaultOutputDirCommand = new RelayCommand(BrowseDefaultOutputDir, () => !IsRunning);
        BrowseStructureFileCommand = new RelayCommand(BrowseStructureFile, () => !IsRunning);
        CopyPreviewCommand = new RelayCommand(async () => await CopyStructurePreviewAsync(), () => StructureVm.HasPreview);

        SelectAllPreviewCommand = new RelayCommand(() => SetPreviewSelection(true), () => HasPreviewFiles);
        SelectNonePreviewCommand = new RelayCommand(() => SetPreviewSelection(false), () => HasPreviewFiles);
        InvertPreviewSelectionCommand = new RelayCommand(InvertPreviewSelection, () => HasPreviewFiles);
        ToggleSelectionModeCommand = new RelayCommand(ToggleActiveSelectionMode, () => FilesVm.HasActiveSelection);
        ClearSelectionCommand = new RelayCommand(ClearSelectionWithUndo, () => FilesVm.HasActiveSelection);
        UseExactSelectionFromPreviewCommand = new RelayCommand(UseExactSelectionFromPreview, () => HasPreviewFiles);
        ExportSelectionJsonCommand = new RelayCommand(ExportSelectionToJson, () => HasPreviewFiles || FilesVm.HasActiveSelection);
        ApplySuggestedPacksCommand = new RelayCommand(ApplySuggestedPacks, () => HasPackSuggestions);
        DismissPackSuggestionsCommand = new RelayCommand(DismissPackSuggestions, () => HasPackSuggestions);
        PreviewPackCommand = new RelayCommand(async param => { if (param is ExclusionPackItemVm p) await PreviewSinglePackAsync(p); }, _ => !IsRunning);
        OpenPacksJsonCommand = new RelayCommand(OpenPacksJson);
        ReloadPacksCommand = new RelayCommand(ReloadPacksFromDisk);
        RestoreBuiltInPacksCommand = new RelayCommand(RestoreBuiltInPacks);
        ClearExclusionPacksCommand = new RelayCommand(ClearExclusionPacksWithUndo, () => FilesVm.HasActivePackChips);

        LoadPresetCommand = new RelayCommand(LoadSelectedPreset, () => SelectedPreset is not null && !IsRunning);
        DeletePresetCommand = new RelayCommand(DeleteSelectedPreset, () => SelectedPreset is not null && !IsRunning);
        ToggleWatchCommand = new RelayCommand(ToggleWatchMode);

        RerunHistoryCommand = new RelayCommand(async () => await RerunSelectedHistoryAsync(), () => SelectedHistoryEntry is not null && !IsRunning);
        ClearHistoryCommand = new RelayCommand(() => HistoryItems.Clear(), () => HistoryItems.Count > 0);

        RegisterExplorerCommand = new RelayCommand(RegisterExplorerMenu);
        UnregisterExplorerCommand = new RelayCommand(UnregisterExplorerMenu);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        OpenLocalesFolderCommand = new RelayCommand(OpenLocalesFolder);
        ResetAllSettingsCommand = new RelayCommand(ResetAllSettings, () => !IsRunning);
    }

    public AppSettings LoadSettings()
    {
        AppLogger.PruneOldLogs();
        var profiles = _profileService.LoadProfiles((lvl, msg) => AddLog(lvl, msg));
        FilesVm.LoadProfilesList(profiles, "none");
        StartProfilesFileWatcher();

        var packs = _packService.LoadAllPacks();
        FilesVm.LoadExclusionPacks(packs);
        if (!string.IsNullOrWhiteSpace(_packService.LastLoadWarning))
        {
            AddLog(LogLevel.Warning, _packService.LastLoadWarning);
            ShowBanner(_packService.LastLoadWarning, isError: false);
        }

        var settings = _settingsService.Load();

        _selectedUiLanguage = settings.UiLanguage;
        _selectedDigitStyle = settings.DigitStyle;
        _selectedOutputLanguage = settings.OutputLanguage;
        LocalizationService.Instance.DigitStyle = _selectedDigitStyle;
        LocalizationService.Instance.CurrentLanguage = _selectedUiLanguage;
        if (!string.IsNullOrWhiteSpace(LocalizationService.Instance.LastLoadWarning))
        {
            AddLog(LogLevel.Warning, LocalizationService.Instance.LastLoadWarning);
            ShowBanner(LocalizationService.Instance.LastLoadWarning, isError: false);
        }
        ApplyFlowDirectionToAllWindows();
        OnPropertyChanged(nameof(SelectedUiLanguage));
        OnPropertyChanged(nameof(SelectedDigitStyle));
        OnPropertyChanged(nameof(SelectedOutputLanguage));

        _customAccentHex = settings.CustomAccentHex;
        if (!string.IsNullOrWhiteSpace(_customAccentHex)) CustomAccentInput = _customAccentHex;
        SelectedTheme = settings.Theme;
        ThemeService.ApplyTheme(SelectedTheme, CustomAccentHex);

        _selectedTextSize = settings.TextSize;
        _uiFontFamily = settings.UiFontFamily;
        _monoFontFamily = settings.MonoFontFamily;
        _monoFontSize = settings.MonoFontSize;
        UiScalePercent = settings.UiScalePercent;
        ApplyCurrentTypography();

        SelectedTabIndex = settings.SelectedTabIndex is >= 0 and <= 4 ? settings.SelectedTabIndex : 0;
        DefaultOutputDirectory = settings.DefaultOutputDirectory;
        TokenEstimator = settings.TokenEstimator;
        ConfirmBeforeOverwrite = settings.ConfirmBeforeOverwrite;
        MaxParallelism = settings.MaxParallelism;
        AutoOpenOutputFolder = settings.AutoOpenOutputFolder;
        ToastWhenMinimized = settings.ToastWhenMinimized;
        IsExplorerRegistered = ExplorerIntegrationService.IsRegistered();

        FilesVm.LoadFromSettings(settings.ExportFiles);
        StructureVm.LoadFromSettings(settings.ExportStructure);

        FilesVm.PropertyChanged += OnFilesVmPropertyChangedForAnalysis;
        FilesVm.Extensions.CollectionChanged += (_, _) => MarkPreviewOutOfDateIfScanned();
        FilesVm.ExcludedDirectories.CollectionChanged += (_, _) => MarkPreviewOutOfDateIfScanned();
        FilesVm.ExcludedFiles.CollectionChanged += (_, _) => MarkPreviewOutOfDateIfScanned();
        FilesVm.IncludeGlobs.CollectionChanged += (_, _) => MarkPreviewOutOfDateIfScanned();
        FilesVm.SourcePaths.CollectionChanged += (_, _) => { FilesVm.NotifySelectionChanged(); MarkPreviewOutOfDateIfScanned(); RefreshPackSuggestions(); };
        FilesVm.ExclusionPacksChanged += () => { MarkPreviewOutOfDateIfScanned(); RefreshProfileAnalysis(); RefreshPackSuggestions(); RelayCommand.RaiseCanExecuteChanged(); };
        RefreshProfileAnalysis();
        RefreshPackSuggestions();

        Presets.Clear();
        foreach (var p in settings.Presets) Presets.Add(p);

        HistoryItems.Clear();
        foreach (var h in settings.History.Take(50)) HistoryItems.Add(h);

        AddLog(LogLevel.Info, "Project Exporter ready. Shortcuts: Ctrl+R Run | Ctrl+P Preview | Ctrl+O Folder | Ctrl+Z Undo Clear | Ctrl+/−/0 Zoom.");
        return settings;
    }

    public void SaveSettings(double width, double height, double left, double top, bool maximized)
    {
        var settings = new AppSettings
        {
            SettingsVersion = AppSettings.CurrentVersion,
            UiLanguage = SelectedUiLanguage,
            DigitStyle = SelectedDigitStyle,
            OutputLanguage = SelectedOutputLanguage,
            Theme = SelectedTheme,
            CustomAccentHex = CustomAccentHex,
            TextSize = SelectedTextSize,
            UiScalePercent = UiScalePercent,
            UiFontFamily = UiFontFamily,
            MonoFontFamily = MonoFontFamily,
            MonoFontSize = MonoFontSize,
            SelectedTabIndex = SelectedTabIndex,
            WindowWidth = width,
            WindowHeight = height,
            WindowLeft = left,
            WindowTop = top,
            WindowMaximized = maximized,
            DefaultOutputDirectory = DefaultOutputDirectory,
            TokenEstimator = TokenEstimator,
            ConfirmBeforeOverwrite = ConfirmBeforeOverwrite,
            MaxParallelism = MaxParallelism,
            AutoOpenOutputFolder = AutoOpenOutputFolder,
            ToastWhenMinimized = ToastWhenMinimized,
            ExportFiles = FilesVm.ToSettings(),
            ExportStructure = StructureVm.ToSettings(),
            Presets = [.. Presets],
            History = [.. HistoryItems.Take(50)]
        };
        _settingsService.Save(settings);
    }

    // ==================== UNDOABLE CLEAR ACTIONS ====================

    public void RegisterUndoableChipClear(string fieldLabel, IReadOnlyList<string> previousItems, ObservableCollection<string> target, bool wasResetToDefaults)
    {
        string desc = wasResetToDefaults ? $"Reset {fieldLabel} to defaults" : $"Cleared {fieldLabel}";
        _undoManager.Push(desc, () =>
        {
            target.Clear();
            foreach (var item in previousItems) target.Add(item);
        });
        ShowUndoBar($"{desc}.");
        AddLog(LogLevel.Info, $"{desc} ({previousItems.Count} item(s) saved for Undo).");
    }

    private void ClearPathsWithUndo()
    {
        if (IsExportStructureTab)
        {
            if (StructureVm.SourcePaths.Count == 0) return;
            var prev = StructureVm.SourcePaths.ToList();
            StructureVm.SourcePaths.Clear();
            _undoManager.Push("Cleared Source Paths", () =>
            {
                StructureVm.SourcePaths.Clear();
                foreach (var p in prev) StructureVm.SourcePaths.Add(p);
            });
            ShowUndoBar("Cleared Source Paths.");
        }
        else
        {
            if (FilesVm.SourcePaths.Count == 0) return;
            var prev = FilesVm.SourcePaths.ToList();
            FilesVm.ClearAllPaths();
            _undoManager.Push("Cleared Source Paths", () => FilesVm.RestorePaths(prev));
            ShowUndoBar("Cleared Source Paths.");
        }
    }

    private void ClearAllFieldsForCurrentTab()
    {
        if (IsExportStructureTab)
        {
            var snapshot = StructureVm.ToSettings();
            StructureVm.ResetToDefaults();
            _undoManager.Push("Reset Export Structure fields", () => StructureVm.LoadFromSettings(snapshot));
            ShowUndoBar("Reset Export Structure to defaults.");
            AddLog(LogLevel.Info, "Reset Export Structure form to defaults.");
        }
        else
        {
            var snapshot = FilesVm.ToSettings();
            FilesVm.ResetToDefaults(DefaultOutputDirectory);
            PreviewFiles.Clear();
            HasPreviewFiles = false;
            CurrentInsights = null;
            _undoManager.Push("Reset Export Files to profile defaults", () => FilesVm.LoadFromSettings(snapshot));
            ShowUndoBar($"Reset form to {FilesVm.SelectedTargetProfile?.Name ?? "default"} settings.");
            AddLog(LogLevel.Info, "Reset Export Files form to current profile defaults.");
        }
        BannerMessage = null;
        HasSummary = false;
    }

    public void UndoLastClear()
    {
        if (_undoManager.TryUndo(out var undone))
        {
            _undoBannerTimer.Stop();
            UndoBarMessage = null;
            AddLog(LogLevel.Success, $"Undone: {undone}.");
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    private void ShowUndoBar(string message)
    {
        UndoBarMessage = message;
        _undoBannerTimer.Stop();
        _undoBannerTimer.Start();
        RelayCommand.RaiseCanExecuteChanged();
    }

    // ==================== PROFILE INSPECTOR & COMPARISON ====================

    // ==================== CUSTOM MODEL CRUD & BATCH HELPER ====================

    private void SaveEditsToCurrentProfile()
    {
        if (FilesVm.SelectedTargetProfile is null || FilesVm.SelectedTargetProfile.IsCustom) return;
        FilesVm.SaveCurrentValuesIntoSelectedProfile();
        _lastProfileSaveUtc = DateTime.UtcNow;
        _profileService.SaveProfiles(FilesVm.TargetProfiles);
        AddLog(LogLevel.Success, $"Saved current limits & options to profile \"{FilesVm.SelectedTargetProfile.Name}\" in profiles.json.");
        RefreshProfileAnalysis();
    }

    public void AddCustomModel(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var baseProfile = FilesVm.SelectedTargetProfile ?? FilesVm.TargetProfiles.Last();
        var list = FilesVm.TargetProfiles.ToList();
        var created = _profileService.AddModel(list, name, baseProfile);
        FilesVm.LoadProfilesList(list, created.Id);
        FilesVm.ApplyTargetProfile(created, clearOverrides: true);
        AddLog(LogLevel.Success, $"Added custom model profile \"{created.Name}\" (cloned from {baseProfile.Name}).");
    }

    public void RenameSelectedModel(string newName)
    {
        if (FilesVm.SelectedTargetProfile is null || string.IsNullOrWhiteSpace(newName)) return;
        var list = FilesVm.TargetProfiles.ToList();
        var id = FilesVm.SelectedTargetProfile.Id;
        _profileService.RenameModel(list, FilesVm.SelectedTargetProfile, newName);
        FilesVm.LoadProfilesList(list, id);
        AddLog(LogLevel.Info, $"Renamed model profile to \"{newName.Trim()}\".");
    }

    private void DuplicateSelectedModel()
    {
        if (FilesVm.SelectedTargetProfile is null) return;
        var list = FilesVm.TargetProfiles.ToList();
        var copy = _profileService.DuplicateModel(list, FilesVm.SelectedTargetProfile);
        FilesVm.LoadProfilesList(list, copy.Id);
        FilesVm.ApplyTargetProfile(copy, clearOverrides: true);
        AddLog(LogLevel.Success, $"Duplicated profile as \"{copy.Name}\".");
    }

    private void DeleteSelectedModel()
    {
        if (FilesVm.SelectedTargetProfile is null || FilesVm.SelectedTargetProfile.IsCustom) return;
        var name = FilesVm.SelectedTargetProfile.Name;
        var list = FilesVm.TargetProfiles.ToList();
        if (_profileService.DeleteModel(list, FilesVm.SelectedTargetProfile))
        {
            FilesVm.LoadProfilesList(list, "none");
            AddLog(LogLevel.Info, $"Deleted model profile \"{name}\".");
        }
    }

    private void ExportSelectedModelJson()
    {
        if (FilesVm.SelectedTargetProfile is null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Model Profile as JSON",
            Filter = "JSON files (*.json)|*.json",
            FileName = $"{FilesVm.SelectedTargetProfile.Id}_profile.json"
        };
        if (dlg.ShowDialog() == true)
        {
            _profileService.ExportProfileToJson(FilesVm.SelectedTargetProfile, dlg.FileName);
            AddLog(LogLevel.Success, $"Exported profile \"{FilesVm.SelectedTargetProfile.Name}\" to {dlg.FileName}.");
        }
    }

    private void ImportModelJson()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Model Profile JSON",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                var list = FilesVm.TargetProfiles.ToList();
                var imported = _profileService.ImportProfileFromJson(list, dlg.FileName);
                FilesVm.LoadProfilesList(list, imported.Id);
                FilesVm.ApplyTargetProfile(imported, clearOverrides: true);
                AddLog(LogLevel.Success, $"Imported model profile \"{imported.Name}\".");
            }
            catch (Exception ex)
            {
                AddLog(LogLevel.Error, $"Failed to import profile: {ex.Message}");
                ShowBanner($"Import failed: {ex.Message}", isError: true);
            }
        }
    }

    private void SyncBatchFileAssignments()
    {
        BatchFileAssignments.Clear();
        BatchGroups.Clear();
        int cap = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxFilesPerChatText, out int c) ? c : Math.Max(1, _lastOutputFiles.Count);
        for (int i = 0; i < _lastOutputFiles.Count; i++)
        {
            BatchFileAssignments.Add(new BatchFileAssignment
            {
                FilePath = _lastOutputFiles[i],
                GroupNumber = (i / cap) + 1
            });
        }
    }

    private void BuildBatchesByCap()
    {
        if (_lastOutputFiles.Count == 0) return;
        int cap = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxFilesPerChatText, out int c) ? c : 5;
        BatchFileAssignments.Clear();
        for (int i = 0; i < _lastOutputFiles.Count; i++)
        {
            BatchFileAssignments.Add(new BatchFileAssignment { FilePath = _lastOutputFiles[i], GroupNumber = (i / cap) + 1 });
        }
        BuildBatchesFromManualAssignments();
    }

    private void BuildBatchesByTotalSize()
    {
        if (_lastOutputFiles.Count == 0) return;
        double? maxKb = ExportFilesViewModel.TryParsePositiveDouble(FilesVm.MaxTotalKbPerChatText, out double kb) ? kb : null;
        int? maxTok = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxTotalTokensPerChatText, out int tk) ? tk : null;

        if (maxKb is null && maxTok is null)
        {
            AddLog(LogLevel.Warning, "Set 'Max Total KB/Chat' or 'Max Total Tok/Chat' first before grouping by total size.");
            return;
        }

        var items = CreatedOutputs.Count > 0
            ? CreatedOutputs.ToList()
            : _lastOutputFiles.Select(p =>
            {
                var fi = File.Exists(p) ? new FileInfo(p) : null;
                double sKb = fi is not null ? Math.Round(fi.Length / 1024.0, 1) : 0;
                long estTok = fi is not null ? fi.Length / 4 : 0;
                return new CreatedOutputFile(p, 1, sKb, estTok);
            }).ToList();

        var groups = ProfileAnalyzerService.GroupOutputsByTotalSize(items, maxKb, maxTok);
        BatchFileAssignments.Clear();
        for (int g = 0; g < groups.Count; g++)
        {
            foreach (var f in groups[g])
                BatchFileAssignments.Add(new BatchFileAssignment { FilePath = f.FilePath, GroupNumber = g + 1 });
        }
        BuildBatchesFromManualAssignments();
    }

    private void BuildBatchesFromManualAssignments()
    {
        BatchGroups.Clear();
        var grouped = BatchFileAssignments
            .GroupBy(a => a.GroupNumber)
            .OrderBy(g => g.Key)
            .ToList();

        int total = grouped.Count;
        var latestHistory = HistoryItems.FirstOrDefault();

        int idx = 1;
        foreach (var grp in grouped)
        {
            int gNum = idx++;
            bool sent = latestHistory is not null && latestHistory.BatchGroupsSent.TryGetValue(gNum, out bool s) && s;
            var item = new BatchGroupItem
            {
                GroupNumber = gNum,
                TotalGroups = total,
                FilePaths = grp.Select(x => x.FilePath).ToList(),
                IsSent = sent
            };
            item.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(BatchGroupItem.IsSent) && HistoryItems.FirstOrDefault() is { } h)
                {
                    h.BatchGroupsSent[item.GroupNumber] = item.IsSent;
                }
            };
            BatchGroups.Add(item);
        }
        RelayCommand.RaiseCanExecuteChanged();
        AddLog(LogLevel.Info, $"Batch Helper prepared {BatchGroups.Count} manual group(s) (flat outputs unchanged).");
    }

    private void CreateBatchFoldersOnDisk()
    {
        if (BatchGroups.Count == 0 || string.IsNullOrWhiteSpace(LastOutputFolder)) return;
        try
        {
            foreach (var grp in BatchGroups)
            {
                var folder = Path.Combine(LastOutputFolder, $"Batch_{grp.GroupNumber}_of_{grp.TotalGroups}");
                Directory.CreateDirectory(folder);
                foreach (var src in grp.FilePaths.Where(File.Exists))
                {
                    File.Copy(src, Path.Combine(folder, Path.GetFileName(src)), overwrite: true);
                }
            }
            AddLog(LogLevel.Success, $"Batch Helper copied files into {BatchGroups.Count} group folder(s) under {LastOutputFolder}.");
        }
        catch (Exception ex)
        {
            AddLog(LogLevel.Error, $"Failed to create batch folders: {ex.Message}");
        }
    }

    private void CopyBatchGroupMessage(BatchGroupItem group)
    {
        string msg;
        if (group.GroupNumber < group.TotalGroups)
        {
            msg = LocalizationService.Instance.FormatForOutput("out.batch_part", SelectedOutputLanguage, group.GroupNumber, group.TotalGroups, group.FilePaths.Count, group.FilesListDisplay);
        }
        else
        {
            var task = string.IsNullOrWhiteSpace(FilesVm.TaskInstructions)
                ? (SelectedOutputLanguage == OutputLanguage.Arabic ? "يرجى المتابعة بتحليل جميع الأجزاء المرفوعة." : "Please proceed with analyzing all uploaded parts.")
                : FilesVm.TaskInstructions.Trim();
            if (FilesVm.IncludeTruncationCheckText && !task.Contains("END OF EXPORT", StringComparison.OrdinalIgnoreCase) && !task.Contains("نهاية التصدير", StringComparison.Ordinal))
            {
                var check = LocalizationService.Instance.GetForOutputLanguage("out.truncation_check", SelectedOutputLanguage);
                task = $"{check}\n\n{task}";
            }
            msg = LocalizationService.Instance.FormatForOutput("out.batch_final", SelectedOutputLanguage, group.GroupNumber, group.TotalGroups, group.FilesListDisplay, task);
        }
        try
        {
            Clipboard.SetText(msg);
            AddLog(LogLevel.Success, $"Copied message for Group {group.GroupNumber} of {group.TotalGroups} to clipboard.");
        }
        catch (Exception ex) { AddLog(LogLevel.Warning, $"Clipboard error: {ex.Message}"); }
    }

    private void OpenProfilesJson()
    {
        try
        {
            if (!File.Exists(_profileService.ProfilesPath))
                _profileService.SaveProfiles(FilesVm.TargetProfiles);

            Process.Start(new ProcessStartInfo(_profileService.ProfilesPath) { UseShellExecute = true });
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Could not open profiles.json: {ex.Message}"); }
    }

    private void StartProfilesFileWatcher()
    {
        try
        {
            var dir = Path.GetDirectoryName(_profileService.ProfilesPath);
            var file = Path.GetFileName(_profileService.ProfilesPath);
            if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(file)) return;
            Directory.CreateDirectory(dir);
            _profilesFileWatcher?.Dispose();
            _profilesFileWatcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            _profilesFileWatcher.Changed += (_, _) =>
            {
                if ((DateTime.UtcNow - _lastProfileSaveUtc).TotalSeconds < 1.5) return;
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    ProfilesChangedOnDisk = true;
                });
            };
        }
        catch { /* non-fatal */ }
    }

    private void ReloadProfilesFromDisk()
    {
        ProfilesChangedOnDisk = false;
        var reloaded = _profileService.LoadProfiles((lvl, msg) => AddLog(lvl, msg));
        FilesVm.LoadProfilesList(reloaded, FilesVm.SelectedTargetProfile?.Id);
        if (FilesVm.SelectedTargetProfile is { IsCustom: false } p)
            FilesVm.ApplyTargetProfile(p, clearOverrides: false);
        AddLog(LogLevel.Success, $"Reloaded {reloaded.Count} profile(s) from profiles.json.");
        RefreshProfileAnalysis();
    }

    private void RestoreBuiltInProfiles()
    {
        _lastProfileSaveUtc = DateTime.UtcNow;
        var restored = _profileService.RestoreBuiltInProfiles(FilesVm.TargetProfiles);
        FilesVm.LoadProfilesList(restored, FilesVm.SelectedTargetProfile?.Id);
        if (FilesVm.SelectedTargetProfile is not null)
            FilesVm.ApplyTargetProfile(FilesVm.SelectedTargetProfile, clearOverrides: true);
        AddLog(LogLevel.Success, "Restored built-in Target Model Profiles (preserved your custom models).");
        RefreshProfileAnalysis();
    }

    private void ApplyProfileWarningAction(string actionId)
    {
        switch (actionId)
        {
            case "switch_markdown":
                FilesVm.OutputFormat = OutputFormat.Markdown;
                AddLog(LogLevel.Info, "Switched output format to Markdown (marked as manual override).");
                break;
            case "switch_xml":
                FilesVm.OutputFormat = OutputFormat.Xml;
                AddLog(LogLevel.Info, "Switched output format to Pure XML.");
                break;
            case "exclude_instruction_files":
                FilesVm.InstructionFileHandling = InstructionFileHandling.Exclude;
                AddLog(LogLevel.Info, "Set instruction files handling to Exclude.");
                break;
            case "use_raw_pack":
                FilesVm.DeliveryMode = ExportDeliveryMode.RawPack;
                AddLog(LogLevel.Info, "Switched delivery mode to Raw Pack (folder + MANIFEST.md + optional .zip).");
                break;
            case "use_separate_tree":
                FilesVm.TreeInOutput = TreeInOutputMode.SeparateTreeFile;
                AddLog(LogLevel.Info, "Switched Tree in Output to Separate TREE.md file.");
                break;
            case "use_bundled_files":
                FilesVm.DeliveryMode = ExportDeliveryMode.BundledFiles;
                AddLog(LogLevel.Info, "Switched Delivery Mode to Bundled Files.");
                break;
            case "use_strict_enforcement":
                FilesVm.LimitEnforcement = LimitEnforcementMode.Strict;
                AddLog(LogLevel.Info, "Switched Limit Enforcement to Strict.");
                break;
            case "use_split_by_limits":
                FilesVm.SplitMode = SplitMode.ByMaxTokens;
                AddLog(LogLevel.Info, "Switched Split Mode to By per-file limits.");
                break;
            case "sort_by_path":
                FilesVm.SortOrder = FileSortOrder.ByPath;
                AddLog(LogLevel.Info, "Switched Sort Order to ByPath.");
                break;
            case "use_exclusion_selection_mode":
                FilesVm.SetSelectionModeForActiveRoots(SelectionMode.Exclusion, HasPreviewFiles ? PreviewFiles : null);
                AddLog(LogLevel.Info, "Switched active selection to Exclusion mode (new files on disk will be included).");
                break;
        }
        RefreshProfileAnalysis();
    }

    private void CopyTaskTextToClipboard()
    {
        var task = FilesVm.TaskInstructions?.Trim() ?? string.Empty;
        if (FilesVm.IncludeTruncationCheckText && !task.Contains("END OF EXPORT", StringComparison.OrdinalIgnoreCase))
        {
            task = string.IsNullOrWhiteSpace(task)
                ? FileExporterService.TruncationCheckSentence
                : $"{FileExporterService.TruncationCheckSentence}\n\n{task}";
        }

        if (string.IsNullOrWhiteSpace(task))
        {
            AddLog(LogLevel.Warning, "Task / Instructions box is empty.");
            return;
        }

        try
        {
            Clipboard.SetText(task);
            AddLog(LogLevel.Success, "Copied Task / Instructions text to clipboard.");
        }
        catch (Exception ex) { AddLog(LogLevel.Warning, $"Clipboard error: {ex.Message}"); }
    }

    public void ApplyCalibrationResult(CalibrationRecord record, bool applySafeFactor)
    {
        var profile = FilesVm.SelectedTargetProfile;
        if (profile is null) return;

        CalibrationService.ApplySafeLimits(profile, record, applySafeFactor ? 0.8 : 1.0);
        _profileService.SaveProfiles(FilesVm.TargetProfiles);

        // Apply the newly measured limits immediately to the UI
        FilesVm.ResetFieldToProfile("maxLinesPerOutputFile");
        FilesVm.ResetFieldToProfile("maxTokensPerOutputFile");
        FilesVm.ResetFieldToProfile("maxCharsPerOutputFile");
        FilesVm.ResetFieldToProfile("maxSizeMbPerOutputFile");
        FilesVm.ResetFieldToProfile("maxTotalKbPerChat");
        FilesVm.ResetFieldToProfile("maxTotalTokensPerChat");
        FilesVm.ApplyTargetProfile(profile, clearOverrides: false);

        AddLog(LogLevel.Success,
            $"Calibrated \"{profile.Name}\" ({record.DisplaySummary}). Applied safe limits: {profile.MaxLinesPerOutputFile:N0} lines, ~{profile.MaxTokensPerOutputFile:N0} tok, {profile.MaxSizeMbPerOutputFile:0.###} MB.");
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ResetSelectedProfileMeasuredLimits()
    {
        var profile = FilesVm.SelectedTargetProfile;
        if (profile is null) return;

        CalibrationService.ResetMeasuredLimits(profile);
        _profileService.SaveProfiles(FilesVm.TargetProfiles);
        FilesVm.ApplyTargetProfile(profile, clearOverrides: true);
        AddLog(LogLevel.Info, $"Reset measured limits for \"{profile.Name}\" back to built-in defaults.");
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
    }

    public bool HasConflictWarnings => ConflictWarnings.Count > 0;
    public bool HasEffectiveSettings => EffectiveSettingsRows.Count > 0;

    private static readonly HashSet<string> LiveAnalysisProperties = new(StringComparer.Ordinal)
    {
        nameof(ExportFilesViewModel.SelectedTargetProfile),
        nameof(ExportFilesViewModel.DeliveryMode),
        nameof(ExportFilesViewModel.RawPackCreateZip),
        nameof(ExportFilesViewModel.OutputFormat),
        nameof(ExportFilesViewModel.XmlSchema),
        nameof(ExportFilesViewModel.SplitMode),
        nameof(ExportFilesViewModel.OutputFileCountText),
        nameof(ExportFilesViewModel.LimitEnforcement),
        nameof(ExportFilesViewModel.MaxLinesPerOutputText),
        nameof(ExportFilesViewModel.MaxTokensPerFileText),
        nameof(ExportFilesViewModel.MaxCharsPerOutputText),
        nameof(ExportFilesViewModel.MaxSizeMbPerOutputText),
        nameof(ExportFilesViewModel.SafetyMarginPercent),
        nameof(ExportFilesViewModel.MaxFilesPerChatText),
        nameof(ExportFilesViewModel.MaxTotalKbPerChatText),
        nameof(ExportFilesViewModel.MaxTotalTokensPerChatText),
        nameof(ExportFilesViewModel.SortOrder),
        nameof(ExportFilesViewModel.KeepFoldersTogether),
        nameof(ExportFilesViewModel.TreeInOutput),
        nameof(ExportFilesViewModel.InstructionPlacement),
        nameof(ExportFilesViewModel.IncludeFileOfMHeader),
        nameof(ExportFilesViewModel.IncludeEndMarker),
        nameof(ExportFilesViewModel.IncludeTruncationCheckText),
        nameof(ExportFilesViewModel.LeanMarkdownHeaders),
        nameof(ExportFilesViewModel.IncludeProfileTagInFilename),
        nameof(ExportFilesViewModel.SkipExecutableScripts),
        nameof(ExportFilesViewModel.WriteManifestFile),
        nameof(ExportFilesViewModel.SingleUserMessageTaskStyle),
        nameof(ExportFilesViewModel.UseRelativePaths),
        nameof(ExportFilesViewModel.ReadingMode)
    };

    private void OnFilesVmPropertyChangedForAnalysis(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExportFilesViewModel.RespectGitIgnore) or nameof(ExportFilesViewModel.UnlimitedDepth) or nameof(ExportFilesViewModel.MaxDepthText) or nameof(ExportFilesViewModel.MaxFileSizeMbText) or nameof(ExportFilesViewModel.GitFilterMode) or nameof(ExportFilesViewModel.SkipMinifiedOrGenerated) or nameof(ExportFilesViewModel.DeduplicateByHash))
            MarkPreviewOutOfDateIfScanned();
        if (e.PropertyName is not null && LiveAnalysisProperties.Contains(e.PropertyName))
            RefreshProfileAnalysis();
    }

    private void MarkPreviewOutOfDateIfScanned()
    {
        if (HasPreviewFiles) IsPreviewOutOfDate = true;
    }

    // ==================== EXCLUSION PACKS (PHASE 3) ====================

    private void RefreshPackSuggestions()
    {
        var allSuggestions = ExclusionPackService.DetectSuggestedPacks(FilesVm.SourcePaths, FilesVm.LoadedPackCatalog);
        var activeIds = new HashSet<string>(FilesVm.GetActivePackIds(), StringComparer.OrdinalIgnoreCase);

        var filtered = new List<PackDetectionSuggestion>();
        foreach (var s in allSuggestions)
        {
            if (activeIds.Contains(s.PackId)) continue;
            if (FilesVm.DismissedPackSuggestionsByRoot.TryGetValue(s.RootPath, out var dismissed) &&
                dismissed.Any(d => d.Equals(s.PackId, StringComparison.OrdinalIgnoreCase)))
                continue;
            filtered.Add(s);
        }

        _currentPackSuggestions = filtered;
        if (filtered.Count == 0)
        {
            PackSuggestionsBannerText = string.Empty;
        }
        else
        {
            var names = string.Join(", ", filtered.Select(s =>
            {
                var k = $"pack.{s.PackId}.name";
                var loc = LocalizationService.Instance.Get(k);
                return LocalizationService.Instance.IsolateLtr(loc == k ? s.PackName : loc);
            }).Distinct(StringComparer.OrdinalIgnoreCase));
            PackSuggestionsBannerText = LocalizationService.Instance.Format("banner.packs_detected", names);
        }
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ApplySuggestedPacks()
    {
        if (_currentPackSuggestions.Count == 0) return;
        var prev = FilesVm.GetActivePackIds();
        var next = new HashSet<string>(prev, StringComparer.OrdinalIgnoreCase);
        var appliedNames = new List<string>();

        foreach (var s in _currentPackSuggestions)
        {
            if (s.IsSuggestOnly) continue; // Generic pack is never auto-applied
            if (next.Add(s.PackId)) appliedNames.Add(s.PackName);
        }

        FilesVm.SetActivePackIds(next);
        _undoManager.Push("Applied suggested exclusion packs", () => FilesVm.SetActivePackIds(prev));
        ShowUndoBar($"Enabled {appliedNames.Count} suggested pack(s): {string.Join(", ", appliedNames)}.");
        AddLog(LogLevel.Info, $"Applied suggested exclusion packs: {string.Join(", ", appliedNames)}.");
        RefreshPackSuggestions();
        RefreshProfileAnalysis();
    }

    private void DismissPackSuggestions()
    {
        foreach (var s in _currentPackSuggestions)
        {
            if (!FilesVm.DismissedPackSuggestionsByRoot.TryGetValue(s.RootPath, out var list))
            {
                list = [];
                FilesVm.DismissedPackSuggestionsByRoot[s.RootPath] = list;
            }
            if (!list.Any(x => x.Equals(s.PackId, StringComparison.OrdinalIgnoreCase)))
                list.Add(s.PackId);
        }
        _currentPackSuggestions = [];
        PackSuggestionsBannerText = string.Empty;
        RelayCommand.RaiseCanExecuteChanged();
    }

    private async Task PreviewSinglePackAsync(ExclusionPackItemVm packVm)
    {
        if (FilesVm.SourcePaths.Count == 0)
        {
            packVm.PreviewText = "Add a source folder first.";
            return;
        }
        if (!FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, null, StructureVm.IncludeFiles, out var opt, out _) || opt is null)
            return;

        packVm.PreviewText = "Scanning...";
        try
        {
            var impact = await _fileExporter.PreviewPackImpactAsync(packVm.Definition, opt);
            packVm.PreviewText = impact.SummaryText;
            AddLog(LogLevel.Info, $"[Pack Preview] {impact.SummaryText}");
        }
        catch (Exception ex)
        {
            packVm.PreviewText = $"Preview error: {ex.Message}";
        }
    }

    private void ClearExclusionPacksWithUndo()
    {
        var prev = FilesVm.ClearActivePacksAndGetSnapshot();
        if (prev.Count == 0) return;
        _undoManager.Push("Cleared active exclusion packs", () => FilesVm.SetActivePackIds(prev));
        ShowUndoBar($"Cleared {prev.Count} active exclusion pack(s).");
        RefreshProfileAnalysis();
        RefreshPackSuggestions();
    }

    private void OpenPacksJson()
    {
        try
        {
            _packService.EnsureUserPacksFileExists();
            Process.Start(new ProcessStartInfo(_packService.UserPacksPath) { UseShellExecute = true });
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Could not open packs.json: {ex.Message}"); }
    }

    private void ReloadPacksFromDisk()
    {
        var active = FilesVm.GetActivePackIds();
        var packs = _packService.LoadAllPacks();
        FilesVm.LoadExclusionPacks(packs, active);
        if (!string.IsNullOrWhiteSpace(_packService.LastLoadWarning))
        {
            AddLog(LogLevel.Warning, _packService.LastLoadWarning);
            ShowBanner(_packService.LastLoadWarning, isError: false);
        }
        else AddLog(LogLevel.Success, $"Reloaded {packs.Count} exclusion packs from disk.");
        RefreshPackSuggestions();
    }

    private void RestoreBuiltInPacks()
    {
        try
        {
            _packService.RestoreBuiltInUserPacks();
            var active = FilesVm.GetActivePackIds();
            FilesVm.LoadExclusionPacks(_packService.LoadAllPacks(), active);
            AddLog(LogLevel.Success, "Restored built-in exclusion packs to packs.json.");
            RefreshPackSuggestions();
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Failed to restore packs.json: {ex.Message}"); }
    }

    public void RefreshProfileAnalysis(IReadOnlyList<CreatedOutputFile>? createdOutputs = null)
    {
        // Always refresh Effective Settings & Conflict Checker (even before running a scan!)
        if (FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, null, StructureVm.IncludeFiles, out var liveOpt, out _) && liveOpt is not null)
        {
            ConflictWarnings.Clear();
            foreach (var cw in ExportConflictChecker.DetectConflicts(liveOpt, _lastFirstFileTreeLines))
                ConflictWarnings.Add(cw);

            EffectiveSettingsRows.Clear();
            foreach (var row in ExportConflictChecker.BuildEffectiveSettings(liveOpt, FilesVm.SelectedTargetProfile, FilesVm.ManualOverrides))
                EffectiveSettingsRows.Add(row);
        }
        OnPropertyChanged(nameof(HasConflictWarnings));
        OnPropertyChanged(nameof(HasEffectiveSettings));

        var files = PreviewFiles.Where(f => f.IsSelected).ToList();
        if (files.Count == 0)
        {
            ProfileWarnings.Clear();
            ProfileComparisons.Clear();
            OverheadSummaryText = string.Empty;
            NotifyProfileAnalysisProperties();
            return;
        }

        var estimator = TokenEstimatorFactory.Create(TokenEstimator);
        var meta = new HeaderMetadataOptions
        {
            IncludeSize = FilesVm.MetaSize,
            IncludeLines = FilesVm.MetaLines,
            IncludeLastModified = FilesVm.MetaLastModified,
            IncludeTokens = FilesVm.MetaTokens,
            IncludeSha256 = FilesVm.MetaSha256,
            UseRelativePaths = FilesVm.UseRelativePaths
        };

        var overhead = ProfileAnalyzerService.CalculateOverhead(files, FilesVm.OutputFormat, FilesVm.XmlSchema, meta, estimator);
        OverheadSummaryText = $"Content: ~{overhead.ContentTokens:N0} tok  •  Wrapper/Tags: ~{overhead.WrapperTokens:N0} tok ({overhead.OverheadPercent:0.0}% overhead)  •  Total: ~{overhead.TotalTokens:N0} tok";

        var activeProfile = FilesVm.SelectedTargetProfile ?? FilesVm.TargetProfiles.Last();
        int estOutputs = createdOutputs?.Count ?? 1;
        if (createdOutputs is null && FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, null, StructureVm.IncludeFiles, out var opt, out _) && opt is not null)
        {
            estOutputs = FileExporterService.SplitFiles(files, opt).Count;
        }

        int? effMaxLines = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxLinesPerOutputText, out int ml) ? ml : null;
        int? effMaxTokens = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxTokensPerFileText, out int mt) ? mt : null;
        int? effMaxChars = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxCharsPerOutputText, out int mc) ? mc : null;
        double? effMaxMb = ExportFilesViewModel.TryParsePositiveDouble(FilesVm.MaxSizeMbPerOutputText, out double ms) ? ms : null;
        int? effMaxFilesChat = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxFilesPerChatText, out int mf) ? mf : null;
        double? effMaxTotalKbChat = ExportFilesViewModel.TryParsePositiveDouble(FilesVm.MaxTotalKbPerChatText, out double mtkb) ? mtkb : null;
        int? effMaxTotalTokChat = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxTotalTokensPerChatText, out int mttok) ? mttok : null;

        ProfileWarnings.Clear();
        foreach (var w in ProfileAnalyzerService.AnalyzeWarnings(
            activeProfile, files, createdOutputs, FilesVm.OutputFormat,
            FilesVm.ReadingMode, FilesVm.DeliveryMode,
            effMaxLines, effMaxTokens, effMaxChars, effMaxMb, effMaxFilesChat,
            estOutputs, overhead.TotalTokens, _lastFirstFileTreeLines,
            effMaxTotalKbChat, effMaxTotalTokChat))
        {
            ProfileWarnings.Add(w);
        }

        ProfileComparisons.Clear();
        foreach (var row in ProfileAnalyzerService.CompareProfiles(FilesVm.TargetProfiles, files, estimator))
            ProfileComparisons.Add(row);

        NotifyProfileAnalysisProperties();
    }

    private void NotifyProfileAnalysisProperties()
    {
        OnPropertyChanged(nameof(HasProfileWarnings));
        OnPropertyChanged(nameof(HasProfileComparisons));
    }

    private void CycleQuickTheme()
    {
        var list = AvailableThemes;
        int idx = -1;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Mode == SelectedTheme) { idx = i; break; }
        SelectedTheme = list[(idx + 1) % list.Count].Mode;
    }

    // ==================== CLI ARGS ====================

    public async Task ApplyCliArgumentsAsync(CliArguments cli)
    {
        if (cli.Tab is "files") SelectedTabIndex = 0;
        else if (cli.Tab is "structure") SelectedTabIndex = 1;
        else if (cli.Tab is "all") SelectedTabIndex = 2;

        if (!string.IsNullOrWhiteSpace(cli.PresetName))
        {
            var preset = Presets.FirstOrDefault(p => string.Equals(p.Name, cli.PresetName, StringComparison.OrdinalIgnoreCase));
            if (preset is not null)
            {
                SelectedPreset = preset;
                FilesVm.ApplyPreset(preset);
                StructureVm.ApplyPreset(preset);
                AddLog(LogLevel.Info, $"Applied CLI preset \"{preset.Name}\".");
            }
            else AddLog(LogLevel.Warning, $"CLI preset not found: \"{cli.PresetName}\".");
        }

        if (!string.IsNullOrWhiteSpace(cli.ProfileId))
        {
            var p = FilesVm.TargetProfiles.FirstOrDefault(x => x.Id.Equals(cli.ProfileId, StringComparison.OrdinalIgnoreCase));
            if (p is not null)
            {
                FilesVm.ApplyTargetProfile(p, clearOverrides: true);
                AddLog(LogLevel.Info, $"Applied CLI profile \"{p.Name}\".");
            }
        }

        if (cli.FormatOverride.HasValue) FilesVm.OutputFormat = cli.FormatOverride.Value;
        if (cli.MaxLinesOverride.HasValue) FilesVm.MaxLinesPerOutputText = cli.MaxLinesOverride.Value.ToString();
        if (cli.PackIdsOverride.Count > 0)
        {
            FilesVm.SetActivePackIds(cli.PackIdsOverride);
            AddLog(LogLevel.Info, $"Applied CLI exclusion packs: {string.Join(", ", cli.PackIdsOverride)}");
        }
        if (!string.IsNullOrWhiteSpace(cli.SelectionFilePath))
        {
            if (SelectionResolver.TryLoadSelectionFile(cli.SelectionFilePath, out var dto, out var selErr) && dto is not null)
            {
                var roots = cli.Paths.Count > 0 ? cli.Paths : FilesVm.SourcePaths.ToList();
                FilesVm.SetSelectionsFromDictionary(SelectionResolver.BuildRootSelectionsFromDto(dto, roots));
                AddLog(LogLevel.Info, $"Applied CLI selection file ({dto.Mode} mode): {cli.SelectionFilePath}");
            }
            else
            {
                AddLog(LogLevel.Error, $"CLI --selection error: {selErr}");
                ShowBanner($"Invalid --selection file: {selErr}", isError: true);
            }
        }
        if (cli.MaxTokensOverride.HasValue) FilesVm.MaxTokensPerFileText = cli.MaxTokensOverride.Value.ToString();
        if (cli.MaxCharsOverride.HasValue) FilesVm.MaxCharsPerOutputText = cli.MaxCharsOverride.Value.ToString();

        var task = cli.ResolveTaskText();
        if (!string.IsNullOrWhiteSpace(task)) FilesVm.TaskInstructions = task;

        if (cli.Paths.Count > 0)
        {
            int a1 = FilesVm.AddPaths(cli.Paths);
            int a2 = StructureVm.AddPaths(cli.Paths);
            if (a1 > 0 || a2 > 0) AddLog(LogLevel.Info, $"Added {Math.Max(a1, a2)} path(s) from command line / Explorer.");
        }

        if (!string.IsNullOrWhiteSpace(cli.OutputPath))
        {
            FilesVm.OutputDirectory = cli.OutputPath;
            StructureVm.OutputFilePath = Directory.Exists(cli.OutputPath)
                ? Path.Combine(cli.OutputPath, "Project-Structure.txt")
                : cli.OutputPath;
        }

        if (cli.AutoRun && !IsRunning) await RunCurrentToolAsync();
    }

    public void AddDroppedPaths(IEnumerable<string> paths)
    {
        if (IsRunning) return;
        int added = IsExportStructureTab ? StructureVm.AddPaths(paths) : FilesVm.AddPaths(paths);
        if (added > 0) AddLog(LogLevel.Info, $"Added {added} path(s) via drag & drop.");
    }

    public void AddQuickExtensionOption(ExtensionOption option)
    {
        int added = FilesVm.AddExtensions(option.Extensions);
        if (added > 0) AddLog(LogLevel.Info, $"Added {added} extension(s) from \"{option.Label}\".");
    }

    public void SavePresetWithName(string name)
    {
        var trimmed = name.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        var fs = FilesVm.ToSettings();
        var ss = StructureVm.ToSettings();

        var preset = new Preset
        {
            Name = trimmed,
            TargetProfileId = fs.TargetProfileId,
            ManualOverrides = [.. fs.ManualOverrides],
            SourcePaths = IsExportStructureTab ? ss.SourcePaths : fs.SourcePaths,
            Extensions = fs.Extensions,
            ExcludedDirectories = IsExportStructureTab ? ss.ExcludedDirectories : fs.ExcludedDirectories,
            ExcludedFiles = IsExportStructureTab ? ss.ExcludedFiles : fs.ExcludedFiles,
            IncludeGlobs = IsExportStructureTab ? ss.IncludeGlobs : fs.IncludeGlobs,
            ActiveExclusionPackIds = [.. fs.ActiveExclusionPackIds],
            RespectGitIgnore = IsExportStructureTab ? ss.RespectGitIgnore : fs.RespectGitIgnore,
            MaxDepth = IsExportStructureTab ? (ss.UnlimitedDepth ? null : ss.MaxDepth) : (fs.UnlimitedDepth ? null : fs.MaxDepth),
            MaxFileSizeMb = fs.MaxFileSizeMb,
            SplitMode = fs.SplitMode,
            OutputFileCount = fs.OutputFileCount,
            MaxTokensPerFile = fs.MaxTokensPerFile,
            SafetyMarginPercent = fs.SafetyMarginPercent,
            MaxSizeMbPerOutputFile = fs.MaxSizeMbPerOutputFile,
            OutputPrefix = fs.OutputPrefix,
            OutputFormat = fs.OutputFormat,
            XmlSchema = fs.XmlSchema,
            TreePlacement = fs.TreePlacement,
            InstructionPlacement = fs.InstructionPlacement,
            SecretMode = fs.SecretMode,
            SortOrder = fs.SortOrder,
            IncludeFiles = ss.IncludeFiles,
            TaskInstructions = fs.TaskInstructions,
            SelectionsByRoot = fs.SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
        };

        var existing = Presets.FirstOrDefault(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) Presets[Presets.IndexOf(existing)] = preset;
        else Presets.Add(preset);

        SelectedPreset = preset;
        AddLog(LogLevel.Success, $"Saved preset \"{trimmed}\" (with profile \"{preset.TargetProfileId}\" & overrides).");
    }

    // ==================== DRY RUN / SCAN & PREVIEW ====================

    private bool FilterPreviewItem(object obj)
    {
        if (obj is not ScannedFileItem item) return false;
        if (SelectedPreviewFilterMode == "Only Manual Exclusions" && !item.IsManuallyExcluded) return false;
        if (SelectedPreviewFilterMode == "Only NEW" && !item.IsNewSinceLastPreview) return false;
        if (string.IsNullOrWhiteSpace(PreviewSearchText)) return true;
        var q = PreviewSearchText.Trim();
        return item.RelativePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               item.Extension.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               item.Status.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               item.SelectionBadge.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void ToggleActiveSelectionMode()
    {
        var next = FilesVm.ActiveSelectionMode == SelectionMode.ExactList ? SelectionMode.Exclusion : SelectionMode.ExactList;
        FilesVm.SetSelectionModeForActiveRoots(next, HasPreviewFiles ? PreviewFiles : null);
        AddLog(LogLevel.Info, $"Switched selection mode to {next}.");
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void ClearSelectionWithUndo()
    {
        var snapshot = FilesVm.ClearSelectionAndGetSnapshot();
        _suppressSelectionSync = true;
        try
        {
            foreach (var item in PreviewFiles)
            {
                item.IsSelected = true;
                item.IsManuallyExcluded = false;
            }
        }
        finally { _suppressSelectionSync = false; }

        UpdatePreviewSelectedSummary();
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();

        _undoManager.Push("Cleared active file selection", () =>
        {
            FilesVm.RestoreSelectionSnapshot(snapshot);
            if (PreviewFiles.Count > 0)
            {
                _suppressSelectionSync = true;
                try { SelectionResolver.Resolve(PreviewFiles, FilesVm.SelectionsByRoot, FilesVm.SourcePaths); }
                finally { _suppressSelectionSync = false; }
                UpdatePreviewSelectedSummary();
            }
            RefreshProfileAnalysis();
            RelayCommand.RaiseCanExecuteChanged();
        });
        ShowUndoBar("Cleared active selection.");
        AddLog(LogLevel.Info, "Cleared active file selection (Ctrl+Z to Undo).");
    }

    private void UseExactSelectionFromPreview()
    {
        if (PreviewFiles.Count == 0) return;
        FilesVm.SwitchToExactListFromPreview(PreviewFiles);
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
        AddLog(LogLevel.Info, $"Switched to Exact list mode ({PreviewFiles.Count(f => f.IsSelected)} file(s)). New files on disk will not be added automatically.");
    }

    private void ExportSelectionToJson()
    {
        if (PreviewFiles.Count > 0) FilesVm.SyncSelectionFromPreview(PreviewFiles, updateKnownSnapshot: false);
        var dto = SelectionResolver.ExportDtoFromRoots(FilesVm.SelectionsByRoot, FilesVm.SourcePaths);
        var dialog = new SaveFileDialog
        {
            Title = "Export Selection JSON (usable with --selection)",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            FileName = "selection.json"
        };
        if (dialog.ShowDialog() == true)
        {
            try
            {
                SelectionResolver.SaveSelectionFile(dialog.FileName, dto);
                AddLog(LogLevel.Success, $"Exported selection file ({dto.Mode} mode) to {dialog.FileName}");
            }
            catch (Exception ex)
            {
                AddLog(LogLevel.Error, $"Failed to export selection JSON: {ex.Message}");
            }
        }
    }

    private void UpdatePreviewSelectedSummary()
    {
        var selected = PreviewFiles.Where(f => f.IsSelected).ToList();
        long bytes = selected.Sum(f => f.SizeBytes);
        long tokens = selected.Sum(f => (long)f.EstimatedTokens);
        PreviewSelectedSummary = $"Selected: {selected.Count} / {PreviewFiles.Count} files  •  {bytes / (1024.0 * 1024.0):0.00} MB  •  ~{tokens:N0} tokens";
        FilesVm.UpdatePreviewCounts(selected.Count, PreviewFiles.Count);
    }

    private void SetPreviewSelection(bool isSelected)
    {
        _suppressSelectionSync = true;
        try
        {
            foreach (var item in FilteredPreviewFiles.Cast<ScannedFileItem>()) item.IsSelected = isSelected;
        }
        finally { _suppressSelectionSync = false; }
        FilesVm.SyncSelectionFromPreview(PreviewFiles);
        UpdatePreviewSelectedSummary();
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void InvertPreviewSelection()
    {
        _suppressSelectionSync = true;
        try
        {
            foreach (var item in FilteredPreviewFiles.Cast<ScannedFileItem>()) item.IsSelected = !item.IsSelected;
        }
        finally { _suppressSelectionSync = false; }
        FilesVm.SyncSelectionFromPreview(PreviewFiles);
        UpdatePreviewSelectedSummary();
        RefreshProfileAnalysis();
        RelayCommand.RaiseCanExecuteChanged();
    }

    public void ExcludePreviewFolder(ScannedFileItem item)
    {
        var dir = Path.GetDirectoryName(item.RelativePath)?.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(dir)) return;
        var topFolder = dir.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? dir;

        if (!FilesVm.ExcludedDirectories.Any(d => string.Equals(d, topFolder, StringComparison.OrdinalIgnoreCase)))
            FilesVm.ExcludedDirectories.Add(topFolder);

        foreach (var f in PreviewFiles.Where(p => p.RelativePath.Replace('\\', '/').Contains($"/{topFolder}/", StringComparison.OrdinalIgnoreCase) ||
                                                  p.RelativePath.Replace('\\', '/').StartsWith($"{topFolder}/", StringComparison.OrdinalIgnoreCase)).ToList())
            PreviewFiles.Remove(f);

        UpdatePreviewSelectedSummary();
        RefreshProfileAnalysis();
        AddLog(LogLevel.Info, $"Excluded folder \"{topFolder}\".");
    }

    public void ExcludePreviewExtension(ScannedFileItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Extension)) return;
        var ext = item.Extension;
        var match = FilesVm.Extensions.FirstOrDefault(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
        if (match is not null) FilesVm.Extensions.Remove(match);

        var glob = $"*{ext}";
        if (!FilesVm.ExcludedFiles.Any(e => string.Equals(e, glob, StringComparison.OrdinalIgnoreCase)))
            FilesVm.ExcludedFiles.Add(glob);

        foreach (var f in PreviewFiles.Where(p => string.Equals(p.Extension, ext, StringComparison.OrdinalIgnoreCase)).ToList())
            PreviewFiles.Remove(f);

        UpdatePreviewSelectedSummary();
        RefreshProfileAnalysis();
        AddLog(LogLevel.Info, $"Excluded extension \"{ext}\".");
    }

    private async Task ScanAndPreviewAsync()
    {
        if (IsRunning) return;
        if (!FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, null, StructureVm.IncludeFiles, out var options, out var err) || options is null)
        {
            ShowBanner(err ?? "Invalid settings.", isError: true);
            return;
        }

        BannerMessage = null;
        IsRunning = true;
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        StatusText = "Scanning files for preview...";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ExportProgress>(p => { IsProgressIndeterminate = p.IsIndeterminate; ProgressPercent = p.Percent; StatusText = p.Status; });
        var log = new Progress<LogEntry>(e => Logs.Add(e));

        try
        {
            var result = await _fileExporter.ScanAsync(options, progress, log, _cts.Token);
            PreviewFiles.Clear();

            if (!result.Success)
            {
                HasPreviewFiles = false;
                ShowBanner(result.WarningOrError ?? "No matching files found.", isError: false);
                return;
            }

            // Apply active per-root selection & flag NEW files since last preview
            _suppressSelectionSync = true;
            try
            {
                if (FilesVm.HasActiveSelection)
                    SelectionResolver.Resolve(result.Files, FilesVm.SelectionsByRoot, FilesVm.SourcePaths);

                foreach (var f in result.Files)
                {
                    f.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(ScannedFileItem.IsSelected) && !_suppressSelectionSync)
                        {
                            FilesVm.SyncSelectionFromPreview(PreviewFiles);
                            UpdatePreviewSelectedSummary();
                            RefreshProfileAnalysis();
                            RelayCommand.RaiseCanExecuteChanged();
                        }
                    };
                    PreviewFiles.Add(f);
                }

                // Update KnownRelativePaths snapshot for future NEW detection
                FilesVm.SyncSelectionFromPreview(PreviewFiles, updateKnownSnapshot: true);
            }
            finally { _suppressSelectionSync = false; }

            IsPreviewOutOfDate = false;
            HasPreviewFiles = PreviewFiles.Count > 0;
            CurrentInsights = result.Insights;
            UpdatePreviewSelectedSummary();
            RefreshProfileAnalysis();
            RelayCommand.RaiseCanExecuteChanged();

            if (result.HasSensitiveFindings)
                ShowBanner($"Sensitive data warning: {result.TotalSecretFindings} potential secret finding(s) detected. Review highlighted rows before exporting.", isError: true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan cancelled";
            AddLog(LogLevel.Warning, "Scan cancelled by user.");
        }
        catch (Exception ex)
        {
            StatusText = "Scan failed";
            AddLog(LogLevel.Error, $"Scan failed: {ex.Message}");
            ShowBanner($"Error: {ex.Message}", isError: true);
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task ExportSelectedFromPreviewAsync()
    {
        var selected = PreviewFiles.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0) { ShowBanner("No files are checked in the preview list.", isError: false); return; }
        if (IsExportAllTab) await RunExportAllAsync(selected);
        else await RunExportFilesAsync(selected);
    }

    // ==================== RUN EXPORTERS ====================

    private async Task RunCurrentToolAsync()
    {
        if (IsRunning) return;
        BannerMessage = null;
        HasSummary = false;
        SummaryMetrics.Clear();
        CreatedOutputs.Clear();

        if (IsExportFilesTab) await RunExportFilesAsync(null);
        else if (IsExportStructureTab) await RunExportStructureAsync();
        else if (IsExportAllTab) await RunExportAllAsync(null);
        else await RunExportFilesAsync(null);
    }

    private bool ConfirmOverwriteIfNeeded(string outputDir, string prefix, string? profileId, string ext)
    {
        if (!ConfirmBeforeOverwrite) return true;
        var tag = !string.IsNullOrWhiteSpace(profileId) &&
                  !profileId.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                  !profileId.Equals("custom", StringComparison.OrdinalIgnoreCase) ? $"_{profileId}" : "";
        var candidate = Path.Combine(outputDir, $"{prefix}{tag}_1{ext}");
        if (!File.Exists(candidate)) return true;

        var res = MessageBox.Show($"Output files already exist in:\n{outputDir}\n\nOverwrite existing files?", "Confirm Overwrite", MessageBoxButton.YesNo, MessageBoxImage.Question);
        return res == MessageBoxResult.Yes;
    }

    private async Task RunExportFilesAsync(IReadOnlyList<ScannedFileItem>? preselected)
    {
        if (!FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, preselected, StructureVm.IncludeFiles, out var options, out var err, SelectedOutputLanguage) || options is null)
        {
            ShowBanner(err ?? "Invalid settings.", isError: true);
            return;
        }

        if (!ConfirmOverwriteIfNeeded(options.OutputDirectory, options.OutputPrefix, options.ProfileId, FileExporterService.GetOutputExtension(options.Format)))
            return;

        IsRunning = true;
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        StatusText = "Starting Export Files...";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ExportProgress>(p => { IsProgressIndeterminate = p.IsIndeterminate; ProgressPercent = p.Percent; StatusText = p.Status; });
        var log = new Progress<LogEntry>(e => Logs.Add(e));

        try
        {
            var result = await _fileExporter.ExportAsync(options, progress, log, _cts.Token);
            if (!result.Success)
            {
                ShowBanner(result.WarningOrError ?? "Export did not complete.", isError: false);
                StatusText = result.WarningOrError ?? "Finished with warning";
                return;
            }

            ApplyFilesResultToUi("Export Files", result, options.SourcePaths);
            if (result.SecretFindingsCount > 0)
                ShowBanner($"Secrets protection: {result.SecretFindingsCount} sensitive finding(s) handled ({options.SecretMode}).", isError: false);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled";
            AddLog(LogLevel.Warning, "Export Files cancelled.");
            ShowBanner("Export was cancelled.", isError: false);
        }
        catch (Exception ex)
        {
            StatusText = "Error";
            AddLog(LogLevel.Error, $"Export Files failed: {ex.Message}");
            ShowBanner($"Error: {ex.Message}", isError: true);
        }
        finally
        {
            IsProgressIndeterminate = false;
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private IReadOnlyList<StructureTreeNode> _lastStructureRootNodes = [];

    public async Task<IReadOnlyList<StructureTreeNode>?> ScanStructureTreeForPickerAsync()
    {
        if (IsRunning) return null;
        int? profileMaxLines = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxLinesPerOutputText, out int ml) ? ml : null;
        if (!StructureVm.TryBuildOptions(TokenEstimator, MaxParallelism, profileMaxLines, FilesVm.IncludeFileOfMHeader, null, FilesVm.InstructionPlacement, FilesVm.SelectedTargetProfile?.Id, out var options, out var err) || options is null)
        {
            ShowBanner(err ?? "Invalid structure settings.", isError: true);
            return null;
        }

        IsRunning = true;
        IsProgressIndeterminate = true;
        StatusText = "Scanning tree for Pick Files...";
        _cts = new CancellationTokenSource();
        var progress = new Progress<ExportProgress>(p => { IsProgressIndeterminate = p.IsIndeterminate; ProgressPercent = p.Percent; StatusText = p.Status; });
        var log = new Progress<LogEntry>(e => Logs.Add(e));

        try
        {
            var res = await _structureExporter.GenerateTreeTextAsync(options, progress, log, _cts.Token);
            if (!res.Success)
            {
                ShowBanner(res.WarningOrError ?? "Could not scan tree.", isError: false);
                return null;
            }
            _lastStructureRootNodes = res.RootNodes;
            return _lastStructureRootNodes;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Pick Files scan failed: {ex.Message}"); return null; }
        finally { IsProgressIndeterminate = false; IsRunning = false; _cts?.Dispose(); _cts = null; }
    }

    public void SendPickedFilesToExportFiles(IReadOnlyList<string> selectedFilePaths)
    {
        if (selectedFilePaths.Count == 0)
        {
            ShowBanner("No files were selected.", isError: false);
            return;
        }

        // Remember selections per root
        foreach (var root in StructureVm.SourcePaths)
        {
            var rootPrefix = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var underRoot = selectedFilePaths
                .Where(f => f.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || f.Equals(root, StringComparison.OrdinalIgnoreCase))
                .ToList();
            StructureVm.RememberedSelectionsByRoot[root] = underRoot;
        }

        // Snapshot previous Export Files paths & selection for Undo!
        var prevPaths = FilesVm.SourcePaths.ToList();
        var prevSel = FilesVm.SelectionsByRoot.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);

        // Keep root folders in SourcePaths and store picked files as Exact List mode per root
        if (StructureVm.SourcePaths.Count > 0)
        {
            FilesVm.ClearAllPaths();
            FilesVm.AddPaths(StructureVm.SourcePaths);
        }
        FilesVm.SetExactSelectionFromPickedPaths(selectedFilePaths);

        // Ensure all picked extensions are present in Export Files so nothing is silently dropped
        var exts = selectedFilePaths
            .Select(Path.GetExtension)
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        FilesVm.AddExtensions(exts);

        _undoManager.Push($"Sent {selectedFilePaths.Count} picked file(s) to Export Files (Exact mode)", () =>
        {
            FilesVm.RestorePaths(prevPaths);
            FilesVm.RestoreSelectionSnapshot(prevSel);
            RefreshProfileAnalysis();
        });
        ShowUndoBar($"Loaded {selectedFilePaths.Count} picked file(s) in Exact list mode.");
        AddLog(LogLevel.Success, $"Sent {selectedFilePaths.Count} selected file(s) from Structure tree to Export Files (Exact list mode).");
        RefreshProfileAnalysis();
        SelectedTabIndex = 0; // Switch to Export Files tab!
    }

    private async Task RunExportStructureAsync()
    {
        int? profileMaxLines = ExportFilesViewModel.TryParsePositiveInt(FilesVm.MaxLinesPerOutputText, out int ml) ? ml : null;
        if (!StructureVm.TryBuildOptions(
                TokenEstimator, MaxParallelism, profileMaxLines, FilesVm.IncludeFileOfMHeader,
                FilesVm.TaskInstructions, FilesVm.InstructionPlacement, FilesVm.SelectedTargetProfile?.Id,
                out var options, out var err) || options is null)
        {
            ShowBanner(err ?? "Invalid settings.", isError: true);
            return;
        }

        if (ConfirmBeforeOverwrite && File.Exists(options.OutputFilePath))
        {
            var res = MessageBox.Show($"Overwrite existing file?\n{options.OutputFilePath}", "Confirm Overwrite", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;
        }

        IsRunning = true;
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        StatusText = "Generating project structure...";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ExportProgress>(p => { IsProgressIndeterminate = p.IsIndeterminate; ProgressPercent = p.Percent; StatusText = p.Status; });
        var log = new Progress<LogEntry>(e => Logs.Add(e));

        try
        {
            var result = await _structureExporter.ExportAsync(options, progress, log, _cts.Token);
            if (!result.Success) { ShowBanner(result.WarningOrError ?? "Structure export did not complete.", isError: false); return; }

            _lastStructureRootNodes = result.RootNodes;
            StructureVm.PreviewText = result.PreviewText;
            LastOutputFolder = Path.GetDirectoryName(result.OutputFilePath) ?? result.OutputFilePath;
            _lastOutputFiles = result.CreatedFiles.Count > 0 ? [.. result.CreatedFiles] : [result.OutputFilePath];
            SyncBatchFileAssignments();
            OnPropertyChanged(nameof(HasOutputFiles));
            RelayCommand.RaiseCanExecuteChanged();

            SummaryTitle = result.CreatedFiles.Count > 1
                ? $"Structure Export Completed — {result.CreatedFiles.Count} split files in {LastOutputFolder}"
                : $"Structure Export Completed — {result.OutputFilePath}";
            SummaryMetrics.Clear();
            CreatedOutputs.Clear();
            SummaryMetrics.Add(new SummaryMetric("Roots", result.RootCount.ToString()));
            SummaryMetrics.Add(new SummaryMetric("Directories", result.DirectoryCount.ToString()));
            SummaryMetrics.Add(new SummaryMetric("Files", result.FileCount.ToString()));
            SummaryMetrics.Add(new SummaryMetric("Max Depth", result.MaxDepth?.ToString() ?? "Unlimited"));
            SummaryMetrics.Add(new SummaryMetric("Deepest", result.DeepestLevel.ToString()));
            if (result.TotalSourceTokens > 0) SummaryMetrics.Add(new SummaryMetric("Source Tok", $"~{result.TotalSourceTokens:N0}"));
            if (options.OutputMode != StructureOutputMode.Tree && result.OutlineTokensSaved > 0)
                SummaryMetrics.Add(new SummaryMetric("Outline Saved", $"~{result.OutlineTokensSaved:N0} tok"));
            SummaryMetrics.Add(new SummaryMetric("Skipped (.gitignore)", result.SkippedGitIgnore.ToString()));
            SummaryMetrics.Add(new SummaryMetric("Skipped Links", result.SkippedLinks.ToString()));
            SummaryMetrics.Add(new SummaryMetric("Access Denied", result.AccessDenied.ToString()));
            HasSummary = true;

            RecordHistory("Export Structure", options.SourcePaths, result.FileCount, result.TotalOutputTokens, result.OutputFilePath);
            HandlePostExportNotifications("Structure Export Completed", $"{result.DirectoryCount} dirs, {result.FileCount} files saved.");
        }
        catch (OperationCanceledException) { StatusText = "Cancelled"; AddLog(LogLevel.Warning, "Structure export cancelled."); }
        catch (Exception ex) { StatusText = "Error"; AddLog(LogLevel.Error, $"Structure export failed: {ex.Message}"); ShowBanner($"Error: {ex.Message}", isError: true); }
        finally { IsProgressIndeterminate = false; IsRunning = false; _cts?.Dispose(); _cts = null; }
    }

    private async Task RunExportAllAsync(IReadOnlyList<ScannedFileItem>? preselected)
    {
        if (!FilesVm.TryBuildOptions(MaxParallelism, TokenEstimator, preselected, StructureVm.IncludeFiles, out var filesOpt, out var err, SelectedOutputLanguage) || filesOpt is null)
        {
            ShowBanner(err ?? "Invalid settings.", isError: true);
            return;
        }

        if (!ConfirmOverwriteIfNeeded(filesOpt.OutputDirectory, filesOpt.OutputPrefix, filesOpt.ProfileId, FileExporterService.GetOutputExtension(filesOpt.Format)))
            return;

        IsRunning = true;
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        StatusText = "Running Export All (Structure + Files)...";
        _cts = new CancellationTokenSource();

        var progress = new Progress<ExportProgress>(p => { IsProgressIndeterminate = p.IsIndeterminate; ProgressPercent = p.Percent; StatusText = p.Status; });
        var log = new Progress<LogEntry>(e => Logs.Add(e));

        try
        {
            var result = await _exportAllService.ExportAllAsync(new ExportAllOptions
            {
                FilesOptions = filesOpt,
                IncludeFilesInTree = StructureVm.IncludeFiles,
                TreeInSeparateFile = FilesVm.TreeInSeparateFile || FilesVm.TreeInOutput is TreeInOutputMode.SeparateTreeFile or TreeInOutputMode.SeparateManifestFile
            }, progress, log, _cts.Token);

            if (!result.Success || result.FilesResult is null)
            {
                ShowBanner(result.WarningOrError ?? "Export All did not complete.", isError: false);
                return;
            }

            if (result.StructureResult is not null) StructureVm.PreviewText = result.StructureResult.PreviewText;
            ApplyFilesResultToUi("Export All", result.FilesResult, filesOpt.SourcePaths);
            if (FilesVm.TreeInSeparateFile && result.StructureResult is not null && File.Exists(result.StructureResult.OutputFilePath) &&
                !_lastOutputFiles.Contains(result.StructureResult.OutputFilePath, StringComparer.OrdinalIgnoreCase))
            {
                _lastOutputFiles.Insert(0, result.StructureResult.OutputFilePath);
            }
        }
        catch (OperationCanceledException) { StatusText = "Cancelled"; AddLog(LogLevel.Warning, "Export All cancelled."); }
        catch (Exception ex) { StatusText = "Error"; AddLog(LogLevel.Error, $"Export All failed: {ex.Message}"); ShowBanner($"Error: {ex.Message}", isError: true); }
        finally { IsProgressIndeterminate = false; IsRunning = false; _cts?.Dispose(); _cts = null; }
    }

    private void ApplyFilesResultToUi(string toolName, ExportFilesResult result, IReadOnlyList<string> roots)
    {
        LastOutputFolder = result.OutputDirectory;
        _lastOutputFiles = result.CreatedFiles.Select(c => c.FilePath).ToList();
        _lastCalibrationManifest = result.CalibrationManifest;
        _lastFirstFileTreeLines = result.FirstFileTreeAndWrapperLines;
        if (result.CreatedFiles.Count > 0)
        {
            var first = result.CreatedFiles[0];
            _lastExportLines = first.LineCount;
            _lastExportChars = (int)Math.Round(first.SizeKb * 1024.0);
            _lastExportTokens = (int)Math.Min(int.MaxValue, first.EstimatedTokens);
        }
        else if (result.CalibrationManifest.Count > 0)
        {
            var lastEntry = result.CalibrationManifest[^1];
            _lastExportLines = lastEntry.EndLine;
            _lastExportChars = lastEntry.CumulativeCharsEnd;
            _lastExportTokens = lastEntry.CumulativeTokensEnd;
        }
        SyncBatchFileAssignments();
        OnPropertyChanged(nameof(HasOutputFiles));
        RelayCommand.RaiseCanExecuteChanged();

        CurrentInsights = result.Insights;
        if (result.Overhead is not null)
        {
            OverheadSummaryText = $"Content: ~{result.Overhead.ContentTokens:N0} tok  •  Wrapper/Tags: ~{result.Overhead.WrapperTokens:N0} tok ({result.Overhead.OverheadPercent:0.0}% overhead)  •  Total: ~{result.Overhead.TotalTokens:N0} tok";
        }
        ProfileWarnings.Clear();
        foreach (var w in result.ProfileWarnings) ProfileWarnings.Add(w);
        NotifyProfileAnalysisProperties();

        SummaryTitle = result.SkippedUnchanged
            ? $"{toolName} — Up to Date (No Changes Detected)"
            : $"{toolName} Completed — {result.OutputDirectory}";

        SummaryMetrics.Clear();
        CreatedOutputs.Clear();

        var loc = LocalizationService.Instance;
        SummaryMetrics.Add(new SummaryMetric(loc["summary.files_exported"], loc.FormatDigitsOrPlain(result.FilesExported.ToString("N0"))));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.output_files"], loc.FormatDigitsOrPlain(result.CreatedFiles.Count.ToString())));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.est_tokens"], loc.FormatDigitsOrPlain($"~{result.TotalTokens:N0}")));
        if (result.Overhead is not null) SummaryMetrics.Add(new SummaryMetric(loc["summary.wrapper_overhead"], loc.FormatDigitsOrPlain($"{result.Overhead.OverheadPercent:0.0}%")));
        if (result.TokensSaved > 0) SummaryMetrics.Add(new SummaryMetric(loc["summary.tokens_saved"], loc.FormatDigitsOrPlain($"{result.TokensSaved:N0}")));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.source_size"], loc.FormatDigitsOrPlain($"{result.TotalSourceMb:0.##} MB")));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.skipped_gitignore"], loc.FormatDigitsOrPlain(result.SkippedGitIgnore.ToString())));
        if (result.ExcludedByPacksCount > 0)
        {
            var packDetail = string.Join(", ", result.ExcludedByPackCounts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}: {kv.Value}"));
            SummaryMetrics.Add(new SummaryMetric(loc["summary.excluded_packs"], loc.FormatDigitsOrPlain($"{result.ExcludedByPacksCount:N0} ({packDetail})")));
        }
        if (result.PackOverriddenByManualInclude > 0)
            SummaryMetrics.Add(new SummaryMetric(loc["summary.manual_override_packs"], loc.FormatDigitsOrPlain(result.PackOverriddenByManualInclude.ToString())));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.skipped_binary"], loc.FormatDigitsOrPlain(result.SkippedBinary.ToString())));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.skipped_large"], loc.FormatDigitsOrPlain(result.SkippedLarge.ToString())));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.skipped_secrets"], loc.FormatDigitsOrPlain(result.SkippedSecrets.ToString())));
        if (result.SkippedInstructionFiles > 0) SummaryMetrics.Add(new SummaryMetric("Skipped (instr)", loc.FormatDigitsOrPlain(result.SkippedInstructionFiles.ToString())));
        if (result.SkippedMinified > 0) SummaryMetrics.Add(new SummaryMetric("Skipped (minified)", loc.FormatDigitsOrPlain(result.SkippedMinified.ToString())));
        if (result.SkippedDuplicates > 0) SummaryMetrics.Add(new SummaryMetric("Skipped (dupes)", loc.FormatDigitsOrPlain(result.SkippedDuplicates.ToString())));
        if (result.HasActiveSelection || result.ManualExclusionsApplied > 0 || result.NewFilesIncluded > 0 || result.MissingFilesCount > 0)
        {
            SummaryMetrics.Add(new SummaryMetric(loc["summary.manual_exclusions"], loc.FormatDigitsOrPlain(result.ManualExclusionsApplied.ToString())));
            SummaryMetrics.Add(new SummaryMetric(loc["summary.new_files"], loc.FormatDigitsOrPlain(result.NewFilesIncluded.ToString())));
            SummaryMetrics.Add(new SummaryMetric(loc["summary.missing_files"], loc.FormatDigitsOrPlain(result.MissingFilesCount.ToString())));
        }
        SummaryMetrics.Add(new SummaryMetric(loc["summary.access_denied"], loc.FormatDigitsOrPlain(result.AccessDenied.ToString())));
        SummaryMetrics.Add(new SummaryMetric(loc["summary.read_errors"], loc.FormatDigitsOrPlain(result.ReadErrors.ToString())));

        foreach (var cf in result.CreatedFiles) CreatedOutputs.Add(cf);
        HasSummary = true;

        RecordHistory(toolName, roots, result.FilesExported, result.TotalTokens, result.OutputDirectory);
        HandlePostExportNotifications($"{toolName} Completed", $"{result.FilesExported} files (~{result.TotalTokens:N0} tokens) exported.");
    }

    private void RecordHistory(string toolName, IReadOnlyList<string> roots, int fileCount, long totalTokens, string outputLocation)
    {
        HistoryItems.Insert(0, new HistoryEntry
        {
            Timestamp = DateTime.Now,
            ToolName = toolName,
            Roots = [.. roots],
            PresetName = SelectedPreset?.Name ?? FilesVm.SelectedTargetProfile?.Name ?? string.Empty,
            FileCount = fileCount,
            TotalTokens = totalTokens,
            OutputLocation = outputLocation,
            FilesSnapshot = FilesVm.ToSettings(),
            StructureSnapshot = StructureVm.ToSettings()
        });
        while (HistoryItems.Count > 50) HistoryItems.RemoveAt(HistoryItems.Count - 1);
        RelayCommand.RaiseCanExecuteChanged();
    }

    private void HandlePostExportNotifications(string title, string message)
    {
        if (AutoOpenOutputFolder) OpenOutputFolder();
        if (ToastWhenMinimized && Application.Current?.MainWindow?.WindowState == WindowState.Minimized)
            ToastWindow.ShowToast(title, message);
    }

    // ==================== POST-EXPORT CONVENIENCES ====================

    private void OpenOutputFolder()
    {
        if (string.IsNullOrWhiteSpace(LastOutputFolder)) return;
        try { if (Directory.Exists(LastOutputFolder)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LastOutputFolder}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Failed to open folder: {ex.Message}"); }
    }

    private void RevealInExplorer()
    {
        var first = _lastOutputFiles.FirstOrDefault(File.Exists);
        if (first is null) { OpenOutputFolder(); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{first}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Failed to reveal in Explorer: {ex.Message}"); }
    }

    private void CopyOutputToClipboard()
    {
        var first = _lastOutputFiles.FirstOrDefault(File.Exists);
        if (first is null) return;
        try
        {
            var info = new FileInfo(first);
            if (info.Length > 1_500_000)
            {
                var confirm = MessageBox.Show($"The output file is {info.Length / 1024.0:0.0} KB (~{info.Length / 4:N0} tokens).\nCopy entire contents to clipboard anyway?", "Large Output Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;
            }
            Clipboard.SetText(File.ReadAllText(first));
            AddLog(LogLevel.Success, $"Copied output text to clipboard ({Path.GetFileName(first)}).");
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Clipboard copy failed: {ex.Message}"); }
    }

    private void CopyFilesAsAttachment()
    {
        var existing = _lastOutputFiles.Where(File.Exists).ToList();
        if (existing.Count == 0) return;
        try
        {
            var dropList = new StringCollection();
            foreach (var f in existing) dropList.Add(f);
            Clipboard.SetFileDropList(dropList);
            AddLog(LogLevel.Success, $"Copied {existing.Count} file(s) to clipboard as attachment — press Ctrl+V in any chat or folder.");
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Copy files failed: {ex.Message}"); }
    }

    private void ZipOutputs()
    {
        var existing = _lastOutputFiles.Where(File.Exists).ToList();
        if (existing.Count == 0 || string.IsNullOrWhiteSpace(LastOutputFolder)) return;

        if (FilesVm.IsManusProfile && existing.Any(InstructionFileDetector.IsExecutableOrScript))
        {
            AddLog(LogLevel.Warning, "Manus profile warning: skipped executable/script files from zip archive.");
            existing = existing.Where(f => !InstructionFileDetector.IsExecutableOrScript(f)).ToList();
        }

        try
        {
            var prefix = string.IsNullOrWhiteSpace(FilesVm.OutputPrefix) ? "Export" : FilesVm.OutputPrefix.Trim();
            var zipPath = Path.Combine(LastOutputFolder, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
            if (File.Exists(zipPath)) File.Delete(zipPath);

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var file in existing)
                    archive.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
            }

            _lastOutputFiles.Add(zipPath);
            AddLog(LogLevel.Success, $"Created zip archive: {zipPath}");
            ShowBanner($"Zipped {existing.Count} output file(s) to {Path.GetFileName(zipPath)}.", isError: false);
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Zip creation failed: {ex.Message}"); ShowBanner($"Zip failed: {ex.Message}", isError: true); }
    }

    // ==================== WATCH MODE ====================

    private void ToggleWatchMode()
    {
        if (IsWatching) { StopWatchers(); AddLog(LogLevel.Info, "Watch mode stopped."); return; }

        var dirs = FilesVm.SourcePaths.Where(Directory.Exists).ToList();
        if (dirs.Count == 0) { ShowBanner("Add at least one folder to Source Paths before starting Watch mode.", isError: false); return; }

        try
        {
            foreach (var dir in dirs)
            {
                var watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                watcher.Changed += OnWatchedFileChanged;
                watcher.Created += OnWatchedFileChanged;
                watcher.Renamed += OnWatchedFileChanged;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            IsWatching = true;
            AddLog(LogLevel.Success, $"Watch mode active on {dirs.Count} folder(s) (1.2s debounce).");
        }
        catch (Exception ex) { StopWatchers(); AddLog(LogLevel.Error, $"Could not start Watch mode: {ex.Message}"); }
    }

    private void OnWatchedFileChanged(object sender, FileSystemEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(FilesVm.OutputDirectory) &&
            e.FullPath.StartsWith(FilesVm.OutputDirectory, StringComparison.OrdinalIgnoreCase))
            return;

        _watchDebounceTimer?.Dispose();
        _watchDebounceTimer = new System.Threading.Timer(_ =>
        {
            Application.Current?.Dispatcher.InvokeAsync(async () =>
            {
                if (IsWatching && !IsRunning)
                {
                    AddLog(LogLevel.Info, $"Change detected ({Path.GetFileName(e.FullPath)}); auto re-exporting...");
                    await RunCurrentToolAsync();
                }
            });
        }, null, dueTime: 1200, period: Timeout.Infinite);
    }

    private void StopWatchers()
    {
        _watchDebounceTimer?.Dispose();
        _watchDebounceTimer = null;
        foreach (var w in _watchers) { w.EnableRaisingEvents = false; w.Dispose(); }
        _watchers.Clear();
        IsWatching = false;
    }

    // ==================== HISTORY, SETTINGS & DIALOGS ====================

    public void OpenHistoryFolder(HistoryEntry entry)
    {
        var target = Directory.Exists(entry.OutputLocation) ? entry.OutputLocation : Path.GetDirectoryName(entry.OutputLocation);
        if (!string.IsNullOrWhiteSpace(target) && Directory.Exists(target))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
    }

    private async Task RerunSelectedHistoryAsync()
    {
        if (SelectedHistoryEntry is null) return;
        var entry = SelectedHistoryEntry;
        if (entry.FilesSnapshot is not null) FilesVm.LoadFromSettings(entry.FilesSnapshot);
        if (entry.StructureSnapshot is not null) StructureVm.LoadFromSettings(entry.StructureSnapshot);
        SelectedTabIndex = entry.ToolName switch { "Export Structure" => 1, "Export All" => 2, _ => 0 };
        await RunCurrentToolAsync();
    }

    private void RegisterExplorerMenu()
    {
        var (ok, msg) = ExplorerIntegrationService.Register();
        IsExplorerRegistered = ExplorerIntegrationService.IsRegistered();
        AddLog(ok ? LogLevel.Success : LogLevel.Error, msg);
        ShowBanner(msg, isError: !ok);
    }

    private void UnregisterExplorerMenu()
    {
        var (ok, msg) = ExplorerIntegrationService.Unregister();
        IsExplorerRegistered = ExplorerIntegrationService.IsRegistered();
        AddLog(ok ? LogLevel.Info : LogLevel.Error, msg);
        ShowBanner(msg, isError: !ok);
    }

    private void OpenLogFolder()
    {
        try { Directory.CreateDirectory(AppLogger.LogDirectory); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppLogger.LogDirectory}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Failed to open log folder: {ex.Message}"); }
    }

    private void ResetAllSettings()
    {
        var confirm = MessageBox.Show("Reset all settings (including presets, theme, typography, and overrides) to defaults?", "Reset All Settings", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var fresh = new AppSettings();
        CustomAccentHex = null;
        SelectedTheme = fresh.Theme;
        SelectedTextSize = fresh.TextSize;
        UiScalePercent = fresh.UiScalePercent;
        UiFontFamily = fresh.UiFontFamily;
        MonoFontFamily = fresh.MonoFontFamily;
        MonoFontSize = fresh.MonoFontSize;
        DefaultOutputDirectory = fresh.DefaultOutputDirectory;
        TokenEstimator = fresh.TokenEstimator;
        ConfirmBeforeOverwrite = fresh.ConfirmBeforeOverwrite;
        MaxParallelism = fresh.MaxParallelism;
        AutoOpenOutputFolder = fresh.AutoOpenOutputFolder;
        ToastWhenMinimized = fresh.ToastWhenMinimized;
        FilesVm.LoadFromSettings(fresh.ExportFiles);
        StructureVm.LoadFromSettings(fresh.ExportStructure);
        Presets.Clear();
        foreach (var p in fresh.Presets) Presets.Add(p);
        AddLog(LogLevel.Info, "All settings reset to defaults.");
    }

    private void LoadSelectedPreset()
    {
        if (SelectedPreset is null) return;
        if (IsExportStructureTab) StructureVm.ApplyPreset(SelectedPreset);
        else FilesVm.ApplyPreset(SelectedPreset);
        AddLog(LogLevel.Info, $"Applied preset \"{SelectedPreset.Name}\".");
    }

    private void DeleteSelectedPreset()
    {
        if (SelectedPreset is null) return;
        var name = SelectedPreset.Name;
        Presets.Remove(SelectedPreset);
        SelectedPreset = null;
        AddLog(LogLevel.Info, $"Deleted preset \"{name}\".");
    }

    private void AddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Select Source Folder", Multiselect = true };
        if (dialog.ShowDialog() == true)
        {
            var folders = dialog.FolderNames.Length > 0 ? dialog.FolderNames : [dialog.FolderName];
            int added = IsExportStructureTab ? StructureVm.AddPaths(folders) : FilesVm.AddPaths(folders);
            if (added > 0) AddLog(LogLevel.Info, $"Added {added} folder(s).");
        }
    }

    private void AddFiles()
    {
        var dialog = new OpenFileDialog { Title = "Select Source File(s)", Multiselect = true, Filter = "All files (*.*)|*.*" };
        if (dialog.ShowDialog() == true)
        {
            int added = IsExportStructureTab ? StructureVm.AddPaths(dialog.FileNames) : FilesVm.AddPaths(dialog.FileNames);
            if (added > 0) AddLog(LogLevel.Info, $"Added {added} file(s).");
        }
    }

    private void AddManualPath()
    {
        bool ok = IsExportStructureTab
            ? StructureVm.TryAddManualPath(out var addedPath, out var error)
            : FilesVm.TryAddManualPath(out addedPath, out error);

        if (ok && addedPath is not null) AddLog(LogLevel.Info, $"Added path: {addedPath}");
        else if (!string.IsNullOrWhiteSpace(error)) AddLog(LogLevel.Warning, error);
    }

    private void RemoveSelectedPath()
    {
        if (IsExportStructureTab) StructureVm.RemoveSelectedPath();
        else FilesVm.RemoveSelectedPath();
    }

    private void BrowseOutputDir()
    {
        var dialog = new OpenFolderDialog { Title = "Select Output Directory", InitialDirectory = Directory.Exists(FilesVm.OutputDirectory) ? FilesVm.OutputDirectory : Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };
        if (dialog.ShowDialog() == true) FilesVm.OutputDirectory = dialog.FolderName;
    }

    private void BrowseDefaultOutputDir()
    {
        var dialog = new OpenFolderDialog { Title = "Select Default Output Directory", InitialDirectory = Directory.Exists(DefaultOutputDirectory) ? DefaultOutputDirectory : Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };
        if (dialog.ShowDialog() == true) DefaultOutputDirectory = dialog.FolderName;
    }

    private void BrowseStructureFile()
    {
        var currentDir = Path.GetDirectoryName(StructureVm.OutputFilePath);
        var dialog = new SaveFileDialog
        {
            Title = "Save Structure As",
            Filter = "Text files (*.txt)|*.txt|Markdown files (*.md)|*.md|All files (*.*)|*.*",
            DefaultExt = ".txt",
            FileName = Path.GetFileName(StructureVm.OutputFilePath),
            InitialDirectory = !string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir) ? currentDir : Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (dialog.ShowDialog() == true) StructureVm.OutputFilePath = dialog.FileName;
    }

    private async Task CopyStructurePreviewAsync()
    {
        try
        {
            if (string.IsNullOrEmpty(StructureVm.PreviewText)) return;
            Clipboard.SetText(StructureVm.PreviewText);
            StructureVm.CopyButtonText = "Copied!";
            await Task.Delay(1500);
            StructureVm.CopyButtonText = "Copy";
        }
        catch (Exception ex) { AddLog(LogLevel.Warning, $"Could not copy to clipboard: {ex.Message}"); }
    }

    private void CancelRun()
    {
        if (_cts is not null && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
            StatusText = "Cancelling...";
            AddLog(LogLevel.Warning, "Cancellation requested...");
        }
    }

    private void OpenLocalesFolder()
    {
        try
        {
            var dir = LocalizationService.Instance.UserLocalesDirectory;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { AddLog(LogLevel.Error, $"Failed to open locales folder: {ex.Message}"); }
    }

    private void AddLog(LogLevel level, string message)
    {
        AppLogger.Write(level, message);
        Logs.Add(new LogEntry(DateTime.Now, level, message));
    }

    private void ShowBanner(string message, bool isError)
    {
        IsBannerError = isError;
        BannerMessage = message;
    }

    public void Dispose()
    {
        _undoBannerTimer.Stop();
        _profilesFileWatcher?.Dispose();
        StopWatchers();
        _cts?.Dispose();
    }
}
