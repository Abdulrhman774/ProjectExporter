using System.Text;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Optional text cleanup / minification utilities (all default OFF).
/// Comment stripping is string-literal-aware and conservative: if uncertain, leaves lines intact.
/// </summary>
public static class ContentCleaner
{
    private static readonly HashSet<string> CStyleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".java", ".c", ".cpp", ".h", ".hpp",
        ".go", ".rs", ".swift", ".kt", ".scss", ".less", ".css", ".jsonc", ".php", ".dart"
    };

    private static readonly HashSet<string> HashCommentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".py", ".ps1", ".psm1", ".sh", ".bash", ".zsh", ".yml", ".yaml", ".toml", ".rb", ".r", ".dockerfile"
    };

    private static readonly HashSet<string> HtmlCommentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".html", ".htm", ".xml", ".xaml", ".csproj", ".props", ".targets", ".svg", ".razor", ".cshtml", ".vue"
    };

    public static string Clean(string content, string extension, CleanupOptions? options)
    {
        if (string.IsNullOrEmpty(content) || options is null || !options.AnyEnabled)
            return content;

        string text = content;

        // Normalize to LF internally for processing
        bool hadCrLf = text.Contains("\r\n", StringComparison.Ordinal);
        text = text.Replace("\r\n", "\n").Replace("\r", "\n");

        if (options.StripComments)
        {
            text = StripCommentsConservative(text, extension);
        }

        if (options.ConvertTabsToSpaces)
        {
            int spaces = Math.Clamp(options.TabSize, 1, 16);
            text = text.Replace("\t", new string(' ', spaces));
        }

        if (options.TrimTrailingWhitespace || options.RemoveBlankLines || options.CollapseBlankLines)
        {
            var lines = text.Split('\n');
            var result = new List<string>(lines.Length);
            bool prevBlank = false;

            foreach (var rawLine in lines)
            {
                var line = options.TrimTrailingWhitespace ? rawLine.TrimEnd(' ', '\t') : rawLine;
                bool isBlank = string.IsNullOrWhiteSpace(line);

                if (options.RemoveBlankLines && isBlank)
                    continue;

                if (options.CollapseBlankLines && isBlank)
                {
                    if (prevBlank) continue;
                    result.Add(string.Empty);
                    prevBlank = true;
                    continue;
                }

                prevBlank = isBlank;
                result.Add(line);
            }

            text = string.Join('\n', result);
        }

        if (options.NormalizeLineEndings)
        {
            return text; // Always LF when normalized
        }

        return hadCrLf ? text.Replace("\n", "\r\n") : text;
    }

    public static string StripCommentsConservative(string text, string extension)
    {
        if (CStyleExtensions.Contains(extension))
        {
            return StripCStyleComments(text);
        }
        if (HashCommentExtensions.Contains(extension))
        {
            return StripHashComments(text);
        }
        if (HtmlCommentExtensions.Contains(extension))
        {
            return StripHtmlComments(text);
        }
        return text;
    }

    private static string StripCStyleComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        bool inSingle = false;
        bool inDouble = false;
        bool inBacktick = false;
        bool inBlockComment = false;

        while (i < text.Length)
        {
            char c = text[i];
            char next = i + 1 < text.Length ? text[i + 1] : '\0';

            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    inBlockComment = false;
                    i += 2;
                }
                else
                {
                    if (c == '\n') sb.Append('\n');
                    i++;
                }
                continue;
            }

            if (inSingle)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < text.Length) { sb.Append(next); i += 2; continue; }
                if (c == '\'' || c == '\n') inSingle = false;
                i++;
                continue;
            }

            if (inDouble)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < text.Length) { sb.Append(next); i += 2; continue; }
                if (c == '"' || c == '\n') inDouble = false;
                i++;
                continue;
            }

            if (inBacktick)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < text.Length) { sb.Append(next); i += 2; continue; }
                if (c == '`') inBacktick = false;
                i++;
                continue;
            }

            // Enter string literals
            if (c == '\'') { inSingle = true; sb.Append(c); i++; continue; }
            if (c == '"') { inDouble = true; sb.Append(c); i++; continue; }
            if (c == '`') { inBacktick = true; sb.Append(c); i++; continue; }

            // Line comment //
            if (c == '/' && next == '/')
            {
                // Skip until end of line
                while (i < text.Length && text[i] != '\n') i++;
                continue;
            }

            // Block comment /* ... */
            if (c == '/' && next == '*')
            {
                inBlockComment = true;
                i += 2;
                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    private static string StripHashComments(string text)
    {
        var lines = text.Split('\n');
        for (int idx = 0; idx < lines.Length; idx++)
        {
            var line = lines[idx];
            // Keep shebang on first line
            if (idx == 0 && line.StartsWith("#!", StringComparison.Ordinal))
                continue;

            bool inSingle = false;
            bool inDouble = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && (inSingle || inDouble)) { i++; continue; }
                if (c == '\'' && !inDouble) { inSingle = !inSingle; continue; }
                if (c == '"' && !inSingle) { inDouble = !inDouble; continue; }

                if (c == '#' && !inSingle && !inDouble)
                {
                    lines[idx] = line[..i].TrimEnd();
                    break;
                }
            }
        }
        return string.Join('\n', lines);
    }

    private static string StripHtmlComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (i + 3 < text.Length && text[i] == '<' && text[i + 1] == '!' && text[i + 2] == '-' && text[i + 3] == '-')
            {
                int end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (end >= 0)
                {
                    // Preserve newlines inside removed block so line counts stay sane unless blank lines are also removed
                    for (int k = i; k < end + 3; k++)
                    {
                        if (text[k] == '\n') sb.Append('\n');
                    }
                    i = end + 3;
                    continue;
                }
                else
                {
                    // Unclosed comment: conservative — leave intact
                    sb.Append(text[i..]);
                    break;
                }
            }
            sb.Append(text[i]);
            i++;
        }
        return sb.ToString();
    }
}
