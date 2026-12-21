using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsPath { get; }

    public SettingsService(string? customSettingsPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsPath))
        {
            SettingsPath = customSettingsPath;
        }
        else
        {
            SettingsPath = Path.Combine(Defaults.GetAppDataDirectory(), "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    if (loaded.SettingsVersion < AppSettings.CurrentVersion)
                    {
                        var bakPath = SettingsPath + $".pre-v{AppSettings.CurrentVersion}.bak";
                        try
                        {
                            if (!File.Exists(bakPath))
                                File.Copy(SettingsPath, bakPath, overwrite: false);
                        }
                        catch { /* best-effort pre-migration backup */ }
                    }
                    MigrateIfNeeded(loaded);
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Write(LogLevel.Warning, $"Failed to load settings.json, using defaults: {ex.Message}");
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            settings.SettingsVersion = AppSettings.CurrentVersion;
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch (Exception ex)
        {
            AppLogger.Write(LogLevel.Warning, $"Failed to save settings.json: {ex.Message}");
        }
    }

    public static void MigrateIfNeeded(AppSettings s)
    {
        s.ExportFiles ??= new ExportFilesSettings();
        s.ExportFiles.Cleanup ??= new CleanupOptions();
        s.ExportFiles.Metadata ??= new HeaderMetadataOptions();
        s.ExportFiles.IncludeGlobs ??= [];
        s.ExportFiles.ManualOverrides ??= [];
        s.ExportFiles.SelectionsByRoot ??= new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase);
        s.ExportFiles.ActiveExclusionPackIds ??= [];
        s.ExportFiles.DismissedPackSuggestionsByRoot ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        s.ExportStructure ??= new ExportStructureSettings();
        s.ExportStructure.IncludeGlobs ??= [];
        s.Presets ??= Defaults.CreateDefaultPresets();
        s.History ??= [];

        if (s.SettingsVersion < 2)
        {
            if (s.ExportFiles.MaxTokensPerFile <= 0) s.ExportFiles.MaxTokensPerFile = 128_000;
            if (s.ExportFiles.MaxSizeMbPerOutputFile <= 0) s.ExportFiles.MaxSizeMbPerOutputFile = 2.0;
            if (s.ExportFiles.GitLastNCommits <= 0) s.ExportFiles.GitLastNCommits = 5;
            if (string.IsNullOrWhiteSpace(s.ExportFiles.GitSinceRef)) s.ExportFiles.GitSinceRef = "HEAD~1";
            if (string.IsNullOrWhiteSpace(s.DefaultOutputDirectory)) s.DefaultOutputDirectory = Defaults.GetDefaultExportFilesDirectory();
            if (s.MaxParallelism < 1) s.MaxParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8);
        }

        if (s.SettingsVersion < 3)
        {
            if (string.IsNullOrWhiteSpace(s.ExportFiles.TargetProfileId)) s.ExportFiles.TargetProfileId = "custom";
            if (s.ExportFiles.SafetyMarginPercent is < 0 or > 60) s.ExportFiles.SafetyMarginPercent = 20;
            if (s.UiScalePercent is < 90 or > 150) s.UiScalePercent = 100.0;
            if (string.IsNullOrWhiteSpace(s.UiFontFamily)) s.UiFontFamily = "Segoe UI Variable Text";
            if (string.IsNullOrWhiteSpace(s.MonoFontFamily)) s.MonoFontFamily = "Cascadia Code";
            if (s.MonoFontSize is < 9 or > 28) s.MonoFontSize = 13.0;
        }

        if (s.SettingsVersion < 4)
        {
            if (s.ExportFiles.MaxTokensPerOutputFile is null && s.ExportFiles.SplitMode == SplitMode.ByMaxTokens && s.ExportFiles.MaxTokensPerFile >= 100)
            {
                s.ExportFiles.MaxTokensPerOutputFile = s.ExportFiles.MaxTokensPerFile;
            }
        }

        if (s.SettingsVersion < 5)
        {
            s.ExportStructure.RememberedSelectionsByRoot ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (s.ExportStructure.OutlineMaxMembersPerFile < 1) s.ExportStructure.OutlineMaxMembersPerFile = 50;
            if (s.ExportStructure.CollapseFolderThreshold < 2) s.ExportStructure.CollapseFolderThreshold = 50;
            if (s.ExportStructure.InsightsLineThreshold < 10) s.ExportStructure.InsightsLineThreshold = 500;
            if (string.IsNullOrWhiteSpace(s.ExportStructure.GitSinceRef)) s.ExportStructure.GitSinceRef = "HEAD~1";
            if (s.ExportStructure.GitLastNCommits < 1) s.ExportStructure.GitLastNCommits = 5;
        }

        if (s.SettingsVersion < 7)
        {
            // Keep existing user's active profile on upgrade; map legacy "custom" -> "none" ("None / Manual")
            if (string.IsNullOrWhiteSpace(s.ExportFiles.TargetProfileId) ||
                s.ExportFiles.TargetProfileId.Equals("custom", StringComparison.OrdinalIgnoreCase))
            {
                s.ExportFiles.TargetProfileId = "none";
            }

            // Merge legacy TreePlacement + TreeInOutput into single TreeInOutput setting
            if (s.ExportFiles.TreePlacement == StructureTreePlacement.None &&
                s.ExportFiles.TreeInOutput == TreeInOutputMode.Full)
            {
                s.ExportFiles.TreeInOutput = TreeInOutputMode.None;
            }
            else if (s.ExportFiles.TreePlacement == StructureTreePlacement.SeparateFile &&
                     s.ExportFiles.TreeInOutput == TreeInOutputMode.Full)
            {
                s.ExportFiles.TreeInOutput = TreeInOutputMode.SeparateTreeFile;
            }

            // Preserve previous implicit limit enforcement unless user manually overrode a limit
            bool hasManualLimitOverride = s.ExportFiles.ManualOverrides.Any(k =>
                k.Equals("maxLinesPerOutputFile", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("maxTokensPerOutputFile", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("maxCharsPerOutputFile", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("maxSizeMbPerOutputFile", StringComparison.OrdinalIgnoreCase));

            s.ExportFiles.LimitEnforcement = !hasManualLimitOverride && s.ExportFiles.ReadingMode != ProfileReadingMode.InlineContext
                ? LimitEnforcementMode.SoftWarningsOnly
                : LimitEnforcementMode.Strict;
        }

        if (s.SettingsVersion < 8)
        {
            s.ExportFiles.SelectionsByRoot ??= new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in s.Presets)
                p.SelectionsByRoot ??= new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase);
        }

        if (s.SettingsVersion < 9)
        {
            s.ExportFiles.ActiveExclusionPackIds ??= [];
            s.ExportFiles.DismissedPackSuggestionsByRoot ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in s.Presets)
                p.ActiveExclusionPackIds ??= [];
        }

        if (s.SettingsVersion < 10)
        {
            // Defaults: English UI, Western digits, English output language (preserves 100% golden compatibility)
            if (!Enum.IsDefined(s.UiLanguage)) s.UiLanguage = UiLanguage.English;
            if (!Enum.IsDefined(s.DigitStyle)) s.DigitStyle = DigitStyle.Western;
            if (!Enum.IsDefined(s.OutputLanguage)) s.OutputLanguage = OutputLanguage.English;
        }

        // Prune removed-root selections older than 30 days
        SelectionResolver.PruneStaleRoots(s.ExportFiles.SelectionsByRoot, s.ExportFiles.SourcePaths, maxAgeDays: 30);

        s.SettingsVersion = AppSettings.CurrentVersion;
    }
}
