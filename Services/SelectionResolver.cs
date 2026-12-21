using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Single source of truth for resolving active file selections across Run (Ctrl+R),
/// Export Selected, Export All, Raw Pack, and Headless CLI.
/// </summary>
public static class SelectionResolver
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string NormalizeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var norm = path.Trim().Replace('\\', '/');
        while (norm.StartsWith("./", StringComparison.Ordinal)) norm = norm[2..];
        norm = norm.TrimStart('/');
        return norm;
    }

    public static string NormalizeRootKey(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath)) return string.Empty;
        try { return Path.GetFullPath(rootPath.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return rootPath.Trim().TrimEnd('\\', '/'); }
    }

    public static bool HasAnyActiveSelection(IReadOnlyDictionary<string, RootSelectionState>? selectionsByRoot, IReadOnlyList<string>? activeRoots = null)
    {
        if (selectionsByRoot is null || selectionsByRoot.Count == 0) return false;
        if (activeRoots is null || activeRoots.Count == 0)
            return selectionsByRoot.Values.Any(s => s.IsActive);

        foreach (var root in activeRoots)
        {
            if (TryGetRootState(selectionsByRoot, root, out var state) && state is not null && state.IsActive)
                return true;
        }
        return false;
    }

    public static bool TryGetRootState(
        IReadOnlyDictionary<string, RootSelectionState>? selectionsByRoot,
        string rootPath,
        out RootSelectionState? state)
    {
        state = null;
        if (selectionsByRoot is null || selectionsByRoot.Count == 0 || string.IsNullOrWhiteSpace(rootPath))
            return false;

        var normKey = NormalizeRootKey(rootPath);
        if (selectionsByRoot.TryGetValue(normKey, out state)) return true;

        foreach (var kv in selectionsByRoot)
        {
            if (NormalizeRootKey(kv.Key).Equals(normKey, StringComparison.OrdinalIgnoreCase))
            {
                state = kv.Value;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Resolves the final selected file list from a fresh scan + per-root selection states.
    /// Also annotates ScannedFileItem.IsNewSinceLastPreview and IsManuallyExcluded for Preview UI.
    /// </summary>
    public static SelectionResolutionResult Resolve(
        IReadOnlyList<ScannedFileItem> scannedFiles,
        IReadOnlyDictionary<string, RootSelectionState>? selectionsByRoot,
        IReadOnlyList<string> sourceRoots,
        Func<string, string, ScannedFileItem?>? loadManualFile = null)
    {
        bool anyActive = HasAnyActiveSelection(selectionsByRoot, sourceRoots);
        if (!anyActive)
        {
            foreach (var f in scannedFiles)
            {
                f.IsSelected = true;
                f.IsManuallyExcluded = false;
                f.IsNewSinceLastPreview = false;
            }
            return new SelectionResolutionResult
            {
                SelectedFiles = [.. scannedFiles],
                TotalScannedFiles = scannedFiles.Count,
                HasActiveSelection = false,
                EffectiveMode = SelectionMode.Exclusion
            };
        }

        var selected = new List<ScannedFileItem>();
        var missingPaths = new List<string>();
        int manualExcluded = 0;
        int manualIncluded = 0;
        int newFilesIncluded = 0;
        bool anyExactMode = false;

        // Group scanned files by normalized root
        var byRoot = new Dictionary<string, List<ScannedFileItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in sourceRoots)
        {
            var rk = NormalizeRootKey(root);
            if (!byRoot.ContainsKey(rk)) byRoot[rk] = [];
        }
        foreach (var f in scannedFiles)
        {
            var rk = NormalizeRootKey(string.IsNullOrWhiteSpace(f.RootPath) ? Path.GetDirectoryName(f.FullPath) ?? "" : f.RootPath);
            if (!byRoot.TryGetValue(rk, out var list))
            {
                list = [];
                byRoot[rk] = list;
            }
            list.Add(f);
        }

        var addedFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rootKey, rootFiles) in byRoot)
        {
            TryGetRootState(selectionsByRoot, rootKey, out var state);

            if (state is null || !state.IsActive)
            {
                foreach (var f in rootFiles)
                {
                    f.IsSelected = true;
                    f.IsManuallyExcluded = false;
                    f.IsNewSinceLastPreview = false;
                    if (addedFullPaths.Add(f.FullPath)) selected.Add(f);
                }
                continue;
            }

            if (state.Mode == SelectionMode.ExactList)
            {
                anyExactMode = true;
                var exactSet = new HashSet<string>(
                    state.ExactRelativePaths.Select(NormalizeRelativePath).Where(p => p.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                var matchedExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var f in rootFiles)
                {
                    var rel = NormalizeRelativePath(f.RelativePath);
                    if (exactSet.Contains(rel))
                    {
                        f.IsSelected = true;
                        f.IsManuallyExcluded = false;
                        f.IsNewSinceLastPreview = false;
                        matchedExact.Add(rel);
                        if (addedFullPaths.Add(f.FullPath)) selected.Add(f);
                    }
                    else
                    {
                        f.IsSelected = false;
                        f.IsManuallyExcluded = true;
                        f.IsNewSinceLastPreview = state.KnownRelativePaths.Count > 0 &&
                            !state.KnownRelativePaths.Any(k => NormalizeRelativePath(k).Equals(rel, StringComparison.OrdinalIgnoreCase));
                    }
                }

                // Any exact path not in scannedFiles: try loading from disk (in case extension/filter excluded it), else report missing
                foreach (var exactRel in exactSet)
                {
                    if (matchedExact.Contains(exactRel)) continue;
                    var fullCandidate = Path.Combine(rootKey, exactRel.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(fullCandidate))
                    {
                        var loaded = loadManualFile?.Invoke(rootKey, exactRel);
                        if (loaded is not null && addedFullPaths.Add(loaded.FullPath))
                        {
                            loaded.IsSelected = true;
                            selected.Add(loaded);
                            manualIncluded++;
                        }
                    }
                    else
                    {
                        missingPaths.Add(exactRel);
                    }
                }
            }
            else // Exclusion mode (default)
            {
                var excludedSet = new HashSet<string>(
                    state.ExcludedRelativePaths.Select(NormalizeRelativePath).Where(p => p.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                var includedSet = new HashSet<string>(
                    state.IncludedRelativePaths.Select(NormalizeRelativePath).Where(p => p.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                var knownSet = new HashSet<string>(
                    state.KnownRelativePaths.Select(NormalizeRelativePath).Where(p => p.Length > 0),
                    StringComparer.OrdinalIgnoreCase);

                var seenInScan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var f in rootFiles)
                {
                    var rel = NormalizeRelativePath(f.RelativePath);
                    seenInScan.Add(rel);

                    bool isExcluded = excludedSet.Contains(rel) && !includedSet.Contains(rel);
                    bool isNew = knownSet.Count > 0 && !knownSet.Contains(rel);

                    if (isExcluded)
                    {
                        f.IsSelected = false;
                        f.IsManuallyExcluded = true;
                        f.IsNewSinceLastPreview = isNew;
                        manualExcluded++;
                    }
                    else
                    {
                        f.IsSelected = true;
                        f.IsManuallyExcluded = false;
                        f.IsNewSinceLastPreview = isNew;
                        if (isNew) newFilesIncluded++;
                        if (addedFullPaths.Add(f.FullPath)) selected.Add(f);
                    }
                }

                // Manual inclusions not already in scan
                foreach (var incRel in includedSet)
                {
                    if (seenInScan.Contains(incRel)) continue;
                    var fullCandidate = Path.Combine(rootKey, incRel.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(fullCandidate))
                    {
                        var loaded = loadManualFile?.Invoke(rootKey, incRel);
                        if (loaded is not null && addedFullPaths.Add(loaded.FullPath))
                        {
                            loaded.IsSelected = true;
                            selected.Add(loaded);
                            manualIncluded++;
                        }
                    }
                    else
                    {
                        missingPaths.Add(incRel);
                    }
                }
            }
        }

        return new SelectionResolutionResult
        {
            SelectedFiles = selected,
            TotalScannedFiles = scannedFiles.Count,
            ManualExclusionsApplied = manualExcluded,
            ManualInclusionsApplied = manualIncluded,
            NewFilesIncluded = newFilesIncluded,
            MissingFilesCount = missingPaths.Count,
            MissingRelativePaths = missingPaths,
            HasActiveSelection = true,
            EffectiveMode = anyExactMode ? SelectionMode.ExactList : SelectionMode.Exclusion
        };
    }

    public static int PruneStaleRoots(
        Dictionary<string, RootSelectionState> selectionsByRoot,
        IReadOnlyCollection<string> activeRoots,
        int maxAgeDays = 30,
        DateTime? nowUtc = null)
    {
        if (selectionsByRoot.Count == 0) return 0;
        var activeSet = new HashSet<string>(activeRoots.Select(NormalizeRootKey), StringComparer.OrdinalIgnoreCase);
        var cutoff = (nowUtc ?? DateTime.UtcNow).AddDays(-Math.Max(1, maxAgeDays));

        var toRemove = selectionsByRoot
            .Where(kv => !activeSet.Contains(NormalizeRootKey(kv.Key)) && kv.Value.LastUpdatedUtc < cutoff)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var k in toRemove) selectionsByRoot.Remove(k);
        return toRemove.Count;
    }

    public static bool TryLoadSelectionFile(string filePath, out SelectionFileDto? dto, out string? error)
    {
        dto = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"Selection file not found: {filePath}";
            return false;
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var parsed = JsonSerializer.Deserialize<SelectionFileDto>(json, JsonOptions);
            if (parsed is null)
            {
                error = "Selection file is empty or invalid JSON.";
                return false;
            }

            var mode = (parsed.Mode ?? "exclusion").Trim().ToLowerInvariant();
            if (mode is not ("exclusion" or "exact"))
            {
                error = $"Invalid selection mode '{parsed.Mode}'. Expected 'exclusion' or 'exact'.";
                return false;
            }

            parsed.Mode = mode;
            parsed.Excluded ??= [];
            parsed.Included ??= [];
            parsed.Files ??= [];

            foreach (var p in parsed.Excluded.Concat(parsed.Included).Concat(parsed.Files))
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                if (Path.IsPathRooted(p) || p.Contains("..", StringComparison.Ordinal))
                {
                    error = $"Selection paths must be relative to the source root without '..': '{p}'.";
                    return false;
                }
            }

            dto = parsed;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse selection JSON: {ex.Message}";
            return false;
        }
    }

    public static void SaveSelectionFile(string filePath, SelectionFileDto dto)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(filePath, JsonSerializer.Serialize(dto, JsonOptions));
    }

    public static Dictionary<string, RootSelectionState> BuildRootSelectionsFromDto(
        SelectionFileDto dto,
        IReadOnlyList<string> sourceRoots)
    {
        var mode = dto.Mode.Equals("exact", StringComparison.OrdinalIgnoreCase)
            ? SelectionMode.ExactList
            : SelectionMode.Exclusion;

        var result = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in sourceRoots)
        {
            var rk = NormalizeRootKey(root);
            result[rk] = new RootSelectionState
            {
                Mode = mode,
                ExcludedRelativePaths = [.. dto.Excluded.Select(NormalizeRelativePath).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                IncludedRelativePaths = [.. dto.Included.Select(NormalizeRelativePath).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                ExactRelativePaths = [.. dto.Files.Select(NormalizeRelativePath).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
                LastUpdatedUtc = DateTime.UtcNow
            };
        }
        return result;
    }

    public static SelectionFileDto ExportDtoFromRoots(
        IReadOnlyDictionary<string, RootSelectionState> selectionsByRoot,
        IReadOnlyList<string> activeRoots)
    {
        var activeStates = activeRoots
            .Select(r => TryGetRootState(selectionsByRoot, r, out var st) ? st : null)
            .Where(st => st is not null && st.IsActive)
            .Cast<RootSelectionState>()
            .ToList();

        bool isExact = activeStates.Any(s => s.Mode == SelectionMode.ExactList);
        return new SelectionFileDto
        {
            Mode = isExact ? "exact" : "exclusion",
            Excluded = [.. activeStates.SelectMany(s => s.ExcludedRelativePaths).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)],
            Included = [.. activeStates.SelectMany(s => s.IncludedRelativePaths).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)],
            Files = [.. activeStates.SelectMany(s => s.ExactRelativePaths).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)]
        };
    }
}
