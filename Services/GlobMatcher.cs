using System.Text;
using System.Text.RegularExpressions;

namespace ProjectExporter.Services;

/// <summary>
/// Shared glob pattern matcher supporting *, ?, **, [abc]/[!abc]/[a-z],
/// plain names (e.g. "node_modules", "package-lock.json"), and path patterns
/// (e.g. "**/generated/**", "tests/**/*.snap", "*.min.js").
/// </summary>
public sealed class GlobMatcher
{
    private readonly List<CompiledPattern> _patterns = [];

    private sealed record CompiledPattern(string Raw, Regex Regex, bool MatchFullPath);

    public GlobMatcher(IEnumerable<string> patterns, bool caseInsensitive = true)
    {
        var options = RegexOptions.Compiled | (caseInsensitive ? RegexOptions.IgnoreCase : RegexOptions.None);

        foreach (var raw in patterns)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var normalized = trimmed.Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(normalized)) continue;

            bool hasSlash = normalized.Contains('/');
            var regexPattern = ConvertGlobToRegex(normalized, hasSlash);
            _patterns.Add(new CompiledPattern(normalized, new Regex(regexPattern, options), hasSlash));
        }
    }

    public bool HasPatterns => _patterns.Count > 0;

    /// <summary>
    /// Tests whether a relative path (using '/' or '\') or its filename matches any pattern.
    /// </summary>
    public bool IsMatch(string relativePath, string? fileOrDirName = null)
    {
        if (_patterns.Count == 0) return false;

        var normPath = relativePath.Replace('\\', '/').TrimStart('/');
        var name = fileOrDirName ?? GetLastSegment(normPath);

        foreach (var p in _patterns)
        {
            if (p.MatchFullPath)
            {
                if (p.Regex.IsMatch(normPath)) return true;
            }
            else
            {
                if (p.Regex.IsMatch(name)) return true;
            }
        }

        return false;
    }

    public static bool IsMatchSingle(string pattern, string relativePath, bool caseInsensitive = true)
    {
        var matcher = new GlobMatcher([pattern], caseInsensitive);
        return matcher.IsMatch(relativePath);
    }

    private static string GetLastSegment(string normPath)
    {
        int idx = normPath.LastIndexOf('/');
        return idx >= 0 ? normPath[(idx + 1)..] : normPath;
    }

    internal static string ConvertGlobToRegex(string glob, bool matchPath)
    {
        var sb = new StringBuilder();
        sb.Append('^');

        int i = 0;
        if (matchPath && glob.StartsWith('/'))
        {
            i = 1;
        }

        while (i < glob.Length)
        {
            char c = glob[i];

            if (c == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    // ** matches across directory boundaries
                    if (i + 2 < glob.Length && glob[i + 2] == '/')
                    {
                        // **/ matches zero or more directories
                        sb.Append("(?:.*/)?");
                        i += 3;
                    }
                    else
                    {
                        sb.Append(".*");
                        i += 2;
                    }
                }
                else
                {
                    sb.Append("[^/]*");
                    i++;
                }
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
                i++;
            }
            else if (c == '[')
            {
                int close = FindClosingBracket(glob, i + 1);
                if (close > i)
                {
                    sb.Append('[');
                    int j = i + 1;
                    if (j < close && (glob[j] == '!' || glob[j] == '^'))
                    {
                        sb.Append('^');
                        j++;
                    }
                    while (j < close)
                    {
                        if (glob[j] == '\\')
                        {
                            sb.Append(@"\\");
                        }
                        else
                        {
                            sb.Append(glob[j]);
                        }
                        j++;
                    }
                    sb.Append(']');
                    i = close + 1;
                }
                else
                {
                    sb.Append(@"\[");
                    i++;
                }
            }
            else if (c == '\\' && i + 1 < glob.Length)
            {
                sb.Append(Regex.Escape(glob[i + 1].ToString()));
                i += 2;
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
                i++;
            }
        }

        sb.Append('$');
        return sb.ToString();
    }

    private static int FindClosingBracket(string s, int start)
    {
        for (int i = start; i < s.Length; i++)
        {
            if (s[i] == ']' && i > start)
                return i;
        }
        return -1;
    }
}
