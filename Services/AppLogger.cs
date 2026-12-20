using System.IO;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Thread-safe rolling daily file logger writing to %APPDATA%\ProjectExporter\logs\.
/// Retains the most recent 14 daily log files.
/// </summary>
public static class AppLogger
{
    private static readonly object Sync = new();

    public static string LogDirectory => Path.Combine(Defaults.GetAppDataDirectory(), "logs");

    public static void Write(LogLevel level, string message)
    {
        try
        {
            lock (Sync)
            {
                var dir = LogDirectory;
                Directory.CreateDirectory(dir);
                var filePath = Path.Combine(dir, $"ProjectExporter-{DateTime.Now:yyyy-MM-dd}.log");
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level.ToString().ToUpperInvariant()}] {message}{Environment.NewLine}";
                File.AppendAllText(filePath, line);
            }
        }
        catch
        {
            // Never crash on logging failure
        }
    }

    public static void PruneOldLogs(int retainDays = 14)
    {
        try
        {
            var dir = LogDirectory;
            if (!Directory.Exists(dir)) return;
            var cutoff = DateTime.Now.AddDays(-retainDays);
            foreach (var file in Directory.EnumerateFiles(dir, "ProjectExporter-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // Ignore prune failures
        }
    }
}
