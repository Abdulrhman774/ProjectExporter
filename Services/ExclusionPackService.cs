using System.IO;
using System.Reflection;
using System.Text.Json;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Loads embedded built-in exclusion packs + optional user overrides from %APPDATA%\ProjectExporter\packs.json,
/// detects suggested packs from root marker files, and performs safe root-anchored/marker-confirmed matching.
/// </summary>
public sealed class ExclusionPackService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string UserPacksPath { get; }
    public string? LastLoadWarning { get; private set; }

    public ExclusionPackService(string? customUserPacksPath = null)
    {
        UserPacksPath = string.IsNullOrWhiteSpace(customUserPacksPath)
            ? Path.Combine(Defaults.GetAppDataDirectory(), "packs.json")
            : customUserPacksPath;
    }

    public static List<ExclusionPackDefinition> LoadBuiltInPacks()
    {
        var asm = Assembly.GetExecutingAssembly();
        var resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("packs.json", StringComparison.OrdinalIgnoreCase));

        if (resName is not null)
        {
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var parsed = JsonSerializer.Deserialize<List<ExclusionPackDefinition>>(json, JsonOptions);
                if (parsed is { Count: > 0 }) return NormalizePacks(parsed);
            }
        }

        // Fallback if run from an environment without embedded resource
        var diskFallback = Path.Combine(AppContext.BaseDirectory, "Resources", "packs.json");
        if (File.Exists(diskFallback))
        {
            var parsed = JsonSerializer.Deserialize<List<ExclusionPackDefinition>>(File.ReadAllText(diskFallback), JsonOptions);
            if (parsed is { Count: > 0 }) return NormalizePacks(parsed);
        }

        return [];
    }

    public List<ExclusionPackDefinition> LoadAllPacks()
    {
        LastLoadWarning = null;
        var builtIn = LoadBuiltInPacks();

        if (!File.Exists(UserPacksPath))
            return builtIn;

        try
        {
            var json = File.ReadAllText(UserPacksPath);
            var userPacks = JsonSerializer.Deserialize<List<ExclusionPackDefinition>>(json, JsonOptions);
            if (userPacks is null)
                throw new InvalidDataException("packs.json deserialized to null.");

            userPacks = NormalizePacks(userPacks);

            // Merge: user packs override built-in by Id, or add new packs
            var merged = new List<ExclusionPackDefinition>(builtIn);
            foreach (var up in userPacks)
            {
                if (string.IsNullOrWhiteSpace(up.Id)) continue;
                int idx = merged.FindIndex(p => p.Id.Equals(up.Id, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) merged[idx] = up;
                else merged.Add(up);
            }
            return merged;
        }
        catch (Exception ex)
        {
            var bakPath = UserPacksPath + ".bak";
            try { File.Copy(UserPacksPath, bakPath, overwrite: true); } catch { }
            LastLoadWarning = $"packs.json is invalid ({ex.Message}). Backed up to packs.json.bak and restored built-in packs.";
            AppLogger.Write(LogLevel.Warning, LastLoadWarning);
            return builtIn;
        }
    }

    public void EnsureUserPacksFileExists()
    {
        if (File.Exists(UserPacksPath)) return;
        var dir = Path.GetDirectoryName(UserPacksPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(UserPacksPath, JsonSerializer.Serialize(LoadBuiltInPacks(), JsonOptions));
    }

    public void RestoreBuiltInUserPacks()
    {
        var dir = Path.GetDirectoryName(UserPacksPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(UserPacksPath, JsonSerializer.Serialize(LoadBuiltInPacks(), JsonOptions));
    }

    public static List<ExclusionPackDefinition> FlattenWithSubpacks(IEnumerable<ExclusionPackDefinition> packs)
    {
        var list = new List<ExclusionPackDefinition>();
        foreach (var p in packs)
        {
            list.Add(p);
            if (p.Subpacks is { Count: > 0 })
                list.AddRange(p.Subpacks);
        }
        return list;
    }

    public static List<PackDetectionSuggestion> DetectSuggestedPacks(
        IReadOnlyList<string> sourceRoots,
        IReadOnlyList<ExclusionPackDefinition> allPacks)
    {
        var suggestions = new List<PackDetectionSuggestion>();
        var suggestedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in sourceRoots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            var normRoot = SelectionResolver.NormalizeRootKey(root);

            foreach (var pack in allPacks)
            {
                if (pack.Markers.Count == 0) continue;
                var matched = FindMatchingMarkerInRoot(normRoot, pack.Markers);
                if (matched is null) continue;

                if (suggestedIds.Add(pack.Id))
                    suggestions.Add(new PackDetectionSuggestion(pack.Id, pack.Name, matched, normRoot, pack.SuggestOnly));

                // Also suggest companion packs (e.g. "lock-files")
                foreach (var companionId in pack.AlsoSuggestPackIds)
                {
                    if (!suggestedIds.Add(companionId)) continue;
                    var comp = allPacks.FirstOrDefault(p => p.Id.Equals(companionId, StringComparison.OrdinalIgnoreCase));
                    if (comp is not null)
                        suggestions.Add(new PackDetectionSuggestion(comp.Id, comp.Name, matched, normRoot, comp.SuggestOnly));
                }
            }
        }

        return suggestions;
    }

    public static string? FindMatchingMarkerInRoot(string rootDir, IReadOnlyList<string> markers)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir) || markers.Count == 0) return null;
        try
        {
            foreach (var marker in markers)
            {
                if (string.IsNullOrWhiteSpace(marker)) continue;
                if (marker.Contains('*') || marker.Contains('?'))
                {
                    if (Directory.EnumerateFileSystemEntries(rootDir, marker, SearchOption.TopDirectoryOnly).Any())
                        return marker;
                }
                else
                {
                    var full = Path.Combine(rootDir, marker);
                    if (File.Exists(full) || Directory.Exists(full))
                        return marker;
                }
            }
        }
        catch { }
        return null;
    }

    private static List<ExclusionPackDefinition> NormalizePacks(List<ExclusionPackDefinition> packs)
    {
        foreach (var p in packs)
        {
            p.Markers ??= [];
            p.AlsoSuggestPackIds ??= [];
            p.Directories ??= [];
            p.AnchoredOnly ??= [];
            p.Files ??= [];
            p.Subpacks ??= [];
            foreach (var sub in p.Subpacks)
            {
                sub.Markers ??= [];
                sub.AlsoSuggestPackIds ??= [];
                sub.Directories ??= [];
                sub.AnchoredOnly ??= [];
                sub.Files ??= [];
                sub.Subpacks ??= [];
            }
        }
        return packs;
    }
}

/// <summary>
/// Evaluates active exclusion packs safely against candidate directories and files,
/// enforcing root-anchoring + marker confirmation for ambiguous folder names and tracking per-pack hit counts.
/// </summary>
public sealed class ExclusionPackMatcher
{
    private readonly List<CompiledPack> _compiled = [];

    private sealed class CompiledPack
    {
        public required ExclusionPackDefinition Definition { get; init; }
        public required GlobMatcher DirMatcher { get; init; }
        public required GlobMatcher FileMatcher { get; init; }
        public required HashSet<string> AnchoredSet { get; init; }
        public Dictionary<string, bool> RootMarkerConfirmed { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public bool HasActivePacks => _compiled.Count > 0;

    public ExclusionPackMatcher(
        IReadOnlyCollection<string>? activePackIds,
        IReadOnlyList<ExclusionPackDefinition>? catalog = null)
    {
        if (activePackIds is null || activePackIds.Count == 0) return;

        var allFlat = ExclusionPackService.FlattenWithSubpacks(catalog ?? ExclusionPackService.LoadBuiltInPacks());
        var activeSet = new HashSet<string>(activePackIds, StringComparer.OrdinalIgnoreCase);

        foreach (var def in allFlat)
        {
            if (!activeSet.Contains(def.Id)) continue;
            _compiled.Add(new CompiledPack
            {
                Definition = def,
                DirMatcher = new GlobMatcher(def.Directories),
                FileMatcher = new GlobMatcher(def.Files),
                AnchoredSet = new HashSet<string>(
                    def.AnchoredOnly.Select(a => a.Trim().Trim('/').Replace('\\', '/')),
                    StringComparer.OrdinalIgnoreCase)
            });
        }
    }

    /// <summary>
    /// Returns the matching pack Id/Name if the directory should be excluded under this root; null otherwise.
    /// Ambiguous names in AnchoredOnly only match at the root level AND when a pack marker (or pyvenv.cfg) confirms it.
    /// </summary>
    public (string PackId, string PackName)? MatchDirectory(string rootDir, string fullDirPath)
    {
        if (_compiled.Count == 0) return null;
        var normRoot = SelectionResolver.NormalizeRootKey(rootDir);
        var rel = SelectionResolver.NormalizeRelativePath(Path.GetRelativePath(normRoot, fullDirPath));
        if (string.IsNullOrEmpty(rel) || rel == ".") return null;
        var dirName = Path.GetFileName(fullDirPath.TrimEnd('\\', '/'));

        foreach (var cp in _compiled)
        {
            // 1. Always-safe non-ambiguous directories (e.g. node_modules, __pycache__, obj, .angular)
            if (cp.Definition.Directories.Count > 0 &&
                (cp.DirMatcher.IsMatch(rel) || cp.DirMatcher.IsMatch(dirName)))
            {
                return (cp.Definition.Id, cp.Definition.Name);
            }

            // 2. Ambiguous root-anchored directories (e.g. build, dist, bin, target, venv, env, volumes, logs)
            if (cp.AnchoredSet.Count > 0 && cp.AnchoredSet.Contains(rel))
            {
                // Special check: Python virtualenvs self-identify with pyvenv.cfg inside the folder
                if (cp.Definition.Id.Equals("python", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(Path.Combine(fullDirPath, "pyvenv.cfg")))
                {
                    return (cp.Definition.Id, cp.Definition.Name);
                }

                // If the pack defines markers, require at least one marker in the project root
                if (cp.Definition.Markers.Count > 0)
                {
                    if (!cp.RootMarkerConfirmed.TryGetValue(normRoot, out bool confirmed))
                    {
                        confirmed = ExclusionPackService.FindMatchingMarkerInRoot(normRoot, cp.Definition.Markers) is not null;
                        cp.RootMarkerConfirmed[normRoot] = confirmed;
                    }
                    if (confirmed) return (cp.Definition.Id, cp.Definition.Name);
                }
                else
                {
                    // Packs without markers (e.g. suggest-only generic-build explicitly enabled by user) still require root-anchoring!
                    return (cp.Definition.Id, cp.Definition.Name);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the matching pack Id/Name if the file matches any active pack's directory or file patterns; null otherwise.
    /// </summary>
    public (string PackId, string PackName)? MatchFile(string rootDir, string fullFilePath)
    {
        if (_compiled.Count == 0) return null;
        var normRoot = SelectionResolver.NormalizeRootKey(rootDir);
        var rel = SelectionResolver.NormalizeRelativePath(Path.GetRelativePath(normRoot, fullFilePath));
        var fileName = Path.GetFileName(fullFilePath);

        // Check parent directories first (handles nested files under an excluded dir)
        var dir = Path.GetDirectoryName(fullFilePath);
        while (!string.IsNullOrEmpty(dir) && dir.Length > normRoot.Length)
        {
            var dirMatch = MatchDirectory(normRoot, dir);
            if (dirMatch is not null) return dirMatch;
            dir = Path.GetDirectoryName(dir);
        }

        foreach (var cp in _compiled)
        {
            if (cp.Definition.Files.Count > 0 &&
                (cp.FileMatcher.IsMatch(rel) || cp.FileMatcher.IsMatch(fileName)))
            {
                return (cp.Definition.Id, cp.Definition.Name);
            }
        }

        return null;
    }
}
