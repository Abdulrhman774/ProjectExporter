using System.Diagnostics;
using System.IO;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

public sealed record GitRepoStatus(bool IsGitRepo, string Branch, bool IsDirty, string RepoRoot);

/// <summary>
/// Graceful Git integration using git.exe if available on PATH.
/// Never crashes if git is missing or a folder is not a repository.
/// </summary>
public sealed class GitService
{
    private static bool? _gitAvailable;

    public bool IsGitAvailable()
    {
        if (_gitAvailable.HasValue) return _gitAvailable.Value;
        try
        {
            var (code, _) = RunGit(".", "--version");
            _gitAvailable = code == 0;
        }
        catch
        {
            _gitAvailable = false;
        }
        return _gitAvailable.Value;
    }

    public GitRepoStatus GetRepoStatus(string path)
    {
        if (!IsGitAvailable()) return new GitRepoStatus(false, string.Empty, false, string.Empty);

        var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return new GitRepoStatus(false, string.Empty, false, string.Empty);

        var (rootCode, rootOut) = RunGit(dir, "rev-parse --show-toplevel");
        if (rootCode != 0 || string.IsNullOrWhiteSpace(rootOut))
            return new GitRepoStatus(false, string.Empty, false, string.Empty);

        var repoRoot = Path.GetFullPath(rootOut.Trim().Replace('/', Path.DirectorySeparatorChar));

        var (brCode, brOut) = RunGit(repoRoot, "rev-parse --abbrev-ref HEAD");
        var branch = brCode == 0 ? brOut.Trim() : "HEAD";

        var (stCode, stOut) = RunGit(repoRoot, "status --porcelain");
        bool dirty = stCode == 0 && !string.IsNullOrWhiteSpace(stOut);

        return new GitRepoStatus(true, branch, dirty, repoRoot);
    }

    /// <summary>
    /// Returns the set of full file paths matching the requested GitFilterMode for a root directory.
    /// Returns null when GitFilterMode.All or when git/repo is unavailable.
    /// </summary>
    public HashSet<string>? GetFilteredFiles(string rootDirectory, GitFilterMode mode, string? sinceRef, int lastNCommits)
    {
        if (mode == GitFilterMode.All || !IsGitAvailable()) return null;

        var status = GetRepoStatus(rootDirectory);
        if (!status.IsGitRepo) return null;

        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddRelativeLines(string output)
        {
            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var rel = line.Trim().Trim('"');
                if (string.IsNullOrEmpty(rel)) continue;
                var full = Path.GetFullPath(Path.Combine(status.RepoRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (File.Exists(full))
                {
                    files.Add(full);
                }
            }
        }

        switch (mode)
        {
            case GitFilterMode.Changed:
            {
                // Modified/staged tracked files + untracked non-ignored files
                var (c1, o1) = RunGit(status.RepoRoot, "diff --name-only HEAD");
                if (c1 == 0) AddRelativeLines(o1);
                var (c2, o2) = RunGit(status.RepoRoot, "ls-files --others --exclude-standard");
                if (c2 == 0) AddRelativeLines(o2);
                break;
            }
            case GitFilterMode.Staged:
            {
                var (c, o) = RunGit(status.RepoRoot, "diff --cached --name-only");
                if (c == 0) AddRelativeLines(o);
                break;
            }
            case GitFilterMode.SinceRef:
            {
                var targetRef = string.IsNullOrWhiteSpace(sinceRef) ? "HEAD~1" : sinceRef.Trim();
                var (c, o) = RunGit(status.RepoRoot, $"diff --name-only \"{targetRef}\"");
                if (c == 0) AddRelativeLines(o);
                break;
            }
            case GitFilterMode.LastNCommits:
            {
                int n = Math.Max(1, lastNCommits);
                var (c, o) = RunGit(status.RepoRoot, $"log -n {n} --name-only --pretty=format:");
                if (c == 0) AddRelativeLines(o);
                break;
            }
        }

        return files;
    }

    public Dictionary<string, string> GetStatusMarkers(string rootDirectory, bool includeIgnored = false)
    {
        if (!IsGitAvailable()) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var status = GetRepoStatus(rootDirectory);
        if (!status.IsGitRepo) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var args = includeIgnored ? "status --porcelain=v1 -uall --ignored" : "status --porcelain=v1 -uall";
        var (code, output) = RunGit(status.RepoRoot, args);
        if (code != 0 || string.IsNullOrWhiteSpace(output))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return ParsePorcelainStatus(status.RepoRoot, output);
    }

    public static Dictionary<string, string> ParsePorcelainStatus(string repoRoot, string porcelainOutput)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(porcelainOutput)) return map;

        foreach (var rawLine in porcelainOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.Length < 4) continue;
            char x = rawLine[0];
            char y = rawLine[1];
            var pathPart = rawLine[3..].Trim();

            // Rename format: "old/path -> new/path"
            int arrow = pathPart.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) pathPart = pathPart[(arrow + 4)..];
            pathPart = pathPart.Trim('"');

            string marker;
            if (x == '?' && y == '?') marker = "[?]";
            else if (x == '!' && y == '!') marker = "[!]";
            else if (x == 'R' || y == 'R') marker = "[R]";
            else if (x == 'D' || y == 'D') marker = "[D]";
            else if (x == 'A' || y == 'A') marker = "[A]";
            else if (x == 'M' || y == 'M') marker = "[M]";
            else marker = "[M]";

            var full = Path.GetFullPath(Path.Combine(repoRoot, pathPart.Replace('/', Path.DirectorySeparatorChar)));
            map[full] = marker;
        }

        return map;
    }

    public string? GetGitDiff(string rootDirectory, GitFilterMode mode, string? sinceRef, int lastNCommits)
    {
        if (!IsGitAvailable()) return null;
        var status = GetRepoStatus(rootDirectory);
        if (!status.IsGitRepo) return null;

        string args = mode switch
        {
            GitFilterMode.Staged => "diff --cached",
            GitFilterMode.SinceRef when !string.IsNullOrWhiteSpace(sinceRef) => $"diff \"{sinceRef.Trim()}\"",
            GitFilterMode.LastNCommits => $"diff HEAD~{Math.Max(1, lastNCommits)} HEAD",
            _ => "diff HEAD"
        };

        var (code, output) = RunGit(status.RepoRoot, args);
        return code == 0 && !string.IsNullOrWhiteSpace(output) ? output : null;
    }

    private static (int ExitCode, string Output) RunGit(string workingDir, string arguments)
    {
        try
        {
            using var proc = new Process();
            proc.StartInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = workingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            proc.Start();
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(10_000);
            return (proc.ExitCode, output);
        }
        catch
        {
            return (-1, string.Empty);
        }
    }
}
