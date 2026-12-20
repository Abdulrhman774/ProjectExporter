using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Stores lightweight export fingerprints in %APPDATA%\ProjectExporter\cache\
/// so repeated exports of unchanged projects can be skipped when incremental mode is enabled.
/// </summary>
public sealed class IncrementalCacheService
{
    private readonly string _cacheFilePath;

    public IncrementalCacheService()
    {
        var cacheDir = Path.Combine(Defaults.GetAppDataDirectory(), "cache");
        _cacheFilePath = Path.Combine(cacheDir, "export-cache.json");
    }

    public string ComputeFingerprint(string configKey, IEnumerable<(string FullPath, long Length, DateTime LastWriteUtc)> files)
    {
        var sb = new StringBuilder();
        sb.AppendLine(configKey);
        foreach (var f in files.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(f.FullPath).Append('|').Append(f.Length).Append('|').Append(f.LastWriteUtc.Ticks).Append('\n');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash);
    }

    public bool IsUnchanged(string cacheKey, string fingerprint, IEnumerable<string> expectedOutputPaths)
    {
        var cache = Load();
        if (!cache.TryGetValue(cacheKey, out var entry)) return false;
        if (!string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)) return false;

        // Also ensure output files still exist on disk
        foreach (var path in expectedOutputPaths)
        {
            if (!File.Exists(path)) return false;
        }
        return entry.OutputPaths.Count > 0 && entry.OutputPaths.All(File.Exists);
    }

    public void SaveEntry(string cacheKey, string fingerprint, IEnumerable<string> outputPaths)
    {
        try
        {
            var cache = Load();
            cache[cacheKey] = new CacheRecord
            {
                Fingerprint = fingerprint,
                UpdatedUtc = DateTime.UtcNow,
                OutputPaths = [.. outputPaths]
            };

            // Keep cache bounded to 100 entries
            if (cache.Count > 100)
            {
                foreach (var oldest in cache.OrderBy(kv => kv.Value.UpdatedUtc).Take(cache.Count - 100).ToList())
                {
                    cache.Remove(oldest.Key);
                }
            }

            var dir = Path.GetDirectoryName(_cacheFilePath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_cacheFilePath, JsonSerializer.Serialize(cache, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Cache write failures are non-fatal
        }
    }

    private Dictionary<string, CacheRecord> Load()
    {
        try
        {
            if (File.Exists(_cacheFilePath))
            {
                var json = File.ReadAllText(_cacheFilePath);
                return JsonSerializer.Deserialize<Dictionary<string, CacheRecord>>(json) ?? [];
            }
        }
        catch
        {
            // Ignore corrupt cache
        }
        return [];
    }

    private sealed class CacheRecord
    {
        public string Fingerprint { get; set; } = string.Empty;
        public DateTime UpdatedUtc { get; set; }
        public List<string> OutputPaths { get; set; } = [];
    }
}
