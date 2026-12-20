using System.IO;
using System.Text.RegularExpressions;

namespace ProjectExporter.Services;

/// <summary>
/// Pure C# .gitignore matcher supporting hierarchical nested .gitignore files,
/// .git/info/exclude, comments, blank lines, negation (!), leading '/' anchoring,
/// trailing '/' directory-only rules, *, ?, **, and character classes [...].
/// </summary>
public sealed class GitIgnoreMatcher
{
    private readonly List<RuleScope> _scopes = [];

    private sealed class RuleScope
    {
        public string BaseDirFull { get; }
        public string BaseDirPrefix { get; }
        public List<IgnoreRule> Rules { get; } = [];

        public RuleScope(string baseDir)
        {
            BaseDirFull = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            BaseDirPrefix = BaseDirFull + Path.DirectorySeparatorChar;
        }
    }

    private sealed record IgnoreRule(
        string RawPattern,
        Regex Regex,
        bool IsNegation,
        bool DirectoryOnly,
        bool AnchoredOrHasSlash);

    public void AddRulesFromFile(string baseDirectory, string gitIgnoreFilePath)
    {
        if (!File.Exists(gitIgnoreFilePath)) return;
        try
        {
            var lines = File.ReadAllLines(gitIgnoreFilePath);
            AddRules(baseDirectory, lines);
        }
        catch
        {
            // Ignore unreadable .gitignore files
        }
    }

    public void LoadRootGitIgnoreAndExclude(string rootDirectory)
    {
        if (!Directory.Exists(rootDirectory)) return;

        // .git/info/exclude has lower precedence than .gitignore in the root
        var excludePath = Path.Combine(rootDirectory, ".git", "info", "exclude");
        if (File.Exists(excludePath))
        {
            AddRulesFromFile(rootDirectory, excludePath);
        }

        var rootIgnore = Path.Combine(rootDirectory, ".gitignore");
        if (File.Exists(rootIgnore))
        {
            AddRulesFromFile(rootDirectory, rootIgnore);
        }
    }

    public void LoadDirectoryGitIgnore(string directoryPath)
    {
        var ignorePath = Path.Combine(directoryPath, ".gitignore");
        if (File.Exists(ignorePath))
        {
            AddRulesFromFile(directoryPath, ignorePath);
        }
    }

    public void AddRules(string baseDirectory, IEnumerable<string> lines)
    {
        var scope = new RuleScope(baseDirectory);
        foreach (var rawLine in lines)
        {
            var rule = ParseRule(rawLine);
            if (rule is not null)
            {
                scope.Rules.Add(rule);
            }
        }

        if (scope.Rules.Count > 0)
        {
            // Avoid duplicating exact same base directory if loaded twice
            var existing = _scopes.FirstOrDefault(s =>
                string.Equals(s.BaseDirFull, scope.BaseDirFull, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Rules.AddRange(scope.Rules);
            }
            else
            {
                _scopes.Add(scope);
                // Keep outer scopes before inner scopes so deeper .gitignore overrides outer ones
                _scopes.Sort((a, b) => a.BaseDirFull.Length.CompareTo(b.BaseDirFull.Length));
            }
        }
    }

    public bool IsIgnored(string fullPath, bool isDirectory)
    {
        if (_scopes.Count == 0) return false;

        var normalizedFull = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool ignored = false;

        foreach (var scope in _scopes)
        {
            if (!normalizedFull.StartsWith(scope.BaseDirPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var relPath = normalizedFull[scope.BaseDirPrefix.Length..].Replace('\\', '/');
            var fileName = Path.GetFileName(normalizedFull);

            foreach (var rule in scope.Rules)
            {
                if (rule.DirectoryOnly && !isDirectory)
                    continue;

                bool matched = rule.AnchoredOrHasSlash
                    ? rule.Regex.IsMatch(relPath)
                    : rule.Regex.IsMatch(fileName) || rule.Regex.IsMatch(relPath);

                if (matched)
                {
                    ignored = !rule.IsNegation;
                }
            }
        }

        return ignored;
    }

    private static IgnoreRule? ParseRule(string rawLine)
    {
        if (string.IsNullOrWhiteSpace(rawLine)) return null;

        // Strip unescaped trailing spaces
        var line = TrimTrailingUnescapedSpaces(rawLine.TrimEnd('\r', '\n'));
        if (string.IsNullOrEmpty(line)) return null;

        // Comment line (unless escaped with \#)
        if (line.StartsWith('#')) return null;

        bool isNegation = false;
        if (line.StartsWith('!'))
        {
            isNegation = true;
            line = line[1..];
        }
        else if (line.StartsWith(@"\#") || line.StartsWith(@"\!"))
        {
            line = line[1..];
        }

        if (string.IsNullOrEmpty(line)) return null;

        bool dirOnly = false;
        if (line.EndsWith('/'))
        {
            dirOnly = true;
            line = line.TrimEnd('/');
        }

        if (string.IsNullOrEmpty(line)) return null;

        bool anchored = line.StartsWith('/');
        if (anchored)
        {
            line = line[1..];
        }

        bool hasSlash = anchored || line.Contains('/');

        string regexPattern;
        if (hasSlash)
        {
            regexPattern = GlobMatcher.ConvertGlobToRegex(line, matchPath: true);
        }
        else
        {
            regexPattern = GlobMatcher.ConvertGlobToRegex(line, matchPath: false);
        }

        var regex = new Regex(regexPattern, RegexOptions.Compiled | RegexOptions.IgnoreCase);
        return new IgnoreRule(rawLine, regex, isNegation, dirOnly, hasSlash);
    }

    private static string TrimTrailingUnescapedSpaces(string line)
    {
        int end = line.Length - 1;
        while (end >= 0 && line[end] == ' ')
        {
            if (end > 0 && line[end - 1] == '\\')
            {
                // Escaped trailing space: keep it and unescape
                return line[..(end - 1)] + " ";
            }
            end--;
        }
        return line[..(end + 1)];
    }
}
