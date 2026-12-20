using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Lightweight, dependency-free, conservative best-effort code outline extractor (signatures + line numbers, no bodies).
/// Supports C#, TypeScript/JavaScript (including Angular @Component selectors), Python, Java, Go, Rust, and PHP.
/// Note: Approximate structural extractor, not a full compiler AST parser.
/// </summary>
public static partial class CodeOutlineExtractor
{
    public static bool IsSupportedExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".cs" or ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs"
            or ".py" or ".java" or ".go" or ".rs" or ".php" => true,
        _ => false
    };

    public static CodeOutlineResult Extract(
        string filePath,
        string content,
        bool includePrivate = false,
        bool includeDocComments = false,
        int maxMembers = 50)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (!IsSupportedExtension(ext))
        {
            return new CodeOutlineResult(false, "Unsupported", [], Note: "outline unsupported for this file type");
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return new CodeOutlineResult(true, ext.TrimStart('.'), []);
        }

        try
        {
            var rawLines = content.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            var (lang, members) = ext switch
            {
                ".cs" => ("C#", ExtractCSharp(rawLines, includePrivate, includeDocComments)),
                ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs" => ("TS/JS", ExtractTypeScriptJs(rawLines, includePrivate, includeDocComments)),
                ".py" => ("Python", ExtractPython(rawLines, includePrivate, includeDocComments)),
                ".java" => ("Java", ExtractJava(rawLines, includePrivate, includeDocComments)),
                ".go" => ("Go", ExtractGo(rawLines, includePrivate, includeDocComments)),
                ".rs" => ("Rust", ExtractRust(rawLines, includePrivate, includeDocComments)),
                ".php" => ("PHP", ExtractPhp(rawLines, includePrivate, includeDocComments)),
                _ => ("Unsupported", new List<CodeOutlineMember>())
            };

            int limit = Math.Max(1, maxMembers);
            if (members.Count > limit)
            {
                int truncated = members.Count - limit;
                return new CodeOutlineResult(true, lang, members.Take(limit).ToList(), TruncatedCount: truncated);
            }

            return new CodeOutlineResult(true, lang, members);
        }
        catch
        {
            return new CodeOutlineResult(false, ext.TrimStart('.'), [], Note: "outline skipped (unparseable)");
        }
    }

    /// <summary>
    /// Masks string literals and comments with spaces while preserving line structure and braces outside strings/comments,
    /// so braces or keywords inside strings/comments never corrupt brace depth or trigger false declarations.
    /// </summary>
    private static string[] MaskCStyleStringsAndComments(string[] lines, out string[] docCommentBeforeLine)
    {
        docCommentBeforeLine = new string[lines.Length];
        var masked = new string[lines.Length];
        bool inBlock = false;
        string? pendingDoc = null;

        for (int row = 0; row < lines.Length; row++)
        {
            var line = lines[row];
            var trimmed = line.Trim();

            // Capture first doc-comment line (/// or /**)
            if (trimmed.StartsWith("///", StringComparison.Ordinal))
            {
                var docText = CleanDocLine(trimmed[3..]);
                if (!string.IsNullOrEmpty(docText) && pendingDoc is null) pendingDoc = docText;
            }
            else if (trimmed.StartsWith("/**", StringComparison.Ordinal))
            {
                var docText = CleanDocLine(trimmed[3..].TrimEnd('*', '/'));
                if (!string.IsNullOrEmpty(docText) && pendingDoc is null) pendingDoc = docText;
            }
            else if (inBlock && trimmed.StartsWith('*') && pendingDoc is null)
            {
                var docText = CleanDocLine(trimmed.TrimStart('*').TrimEnd('/'));
                if (!string.IsNullOrEmpty(docText)) pendingDoc = docText;
            }
            else if (!string.IsNullOrWhiteSpace(trimmed) && !trimmed.StartsWith('[') && !trimmed.StartsWith('@') && !trimmed.StartsWith("//"))
            {
                docCommentBeforeLine[row] = pendingDoc ?? string.Empty;
                pendingDoc = null;
            }

            var sb = new StringBuilder(line.Length);
            bool inSingle = false, inDouble = false, inBacktick = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                char next = i + 1 < line.Length ? line[i + 1] : '\0';

                if (inBlock)
                {
                    if (c == '*' && next == '/') { inBlock = false; sb.Append("  "); i++; }
                    else sb.Append(' ');
                    continue;
                }
                if (inSingle)
                {
                    if (c == '\\' && i + 1 < line.Length) { sb.Append("  "); i++; continue; }
                    if (c == '\'') inSingle = false;
                    sb.Append(' ');
                    continue;
                }
                if (inDouble)
                {
                    if (c == '\\' && i + 1 < line.Length) { sb.Append("  "); i++; continue; }
                    if (c == '"') inDouble = false;
                    sb.Append(' ');
                    continue;
                }
                if (inBacktick)
                {
                    if (c == '\\' && i + 1 < line.Length) { sb.Append("  "); i++; continue; }
                    if (c == '`') inBacktick = false;
                    sb.Append(' ');
                    continue;
                }

                if (c == '/' && next == '/') { sb.Append(' ', line.Length - i); break; }
                if (c == '/' && next == '*') { inBlock = true; sb.Append("  "); i++; continue; }
                if (c == '\'') { inSingle = true; sb.Append(' '); continue; }
                if (c == '"') { inDouble = true; sb.Append(' '); continue; }
                if (c == '`') { inBacktick = true; sb.Append(' '); continue; }

                sb.Append(c);
            }

            masked[row] = sb.ToString();
        }

        return masked;
    }

    private static string CleanDocLine(string s)
    {
        var t = Regex.Replace(s, @"<[^>]+>", "").Trim();
        return t.Length > 100 ? t[..97] + "..." : t;
    }

    private static int CountNetBraces(string maskedLine)
    {
        int delta = 0;
        foreach (char c in maskedLine)
        {
            if (c == '{') delta++;
            else if (c == '}') delta--;
        }
        return delta;
    }

    // ==================== C# ====================
    [GeneratedRegex(@"^\s*namespace\s+([A-Za-z_][\w.]*)", RegexOptions.Compiled)]
    private static partial Regex CsNamespaceRx();

    [GeneratedRegex(@"^\s*(?:(?:public|internal|protected|private|sealed|abstract|static|partial|readonly|file|new)\s+)*(class|interface|struct|record(?:\s+(?:class|struct))?|enum)\s+([A-Za-z_]\w*(?:<[^>{]+>)?)", RegexOptions.Compiled)]
    private static partial Regex CsTypeRx();

    [GeneratedRegex(@"^\s*(?:(?:public|internal|protected|private|static|virtual|override|abstract|async|sealed|extern|unsafe|new|partial)\s+)+([A-Za-z_][\w.<>,\s\?\[\]\(\)]+?)\s+([A-Za-z_]\w*(?:<[^>]+>)?)\s*\(([^)]*)\)", RegexOptions.Compiled)]
    private static partial Regex CsMethodRx();

    private static List<CodeOutlineMember> ExtractCSharp(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;
        var typeDepths = new Stack<int>();

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var trimmed = mLine.Trim();
            while (typeDepths.Count > 0 && braceDepth <= typeDepths.Peek()) typeDepths.Pop();

            if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith('['))
            {
                var nsMatch = CsNamespaceRx().Match(trimmed);
                if (nsMatch.Success)
                {
                    members.Add(new CodeOutlineMember($"namespace {nsMatch.Groups[1].Value}", i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, 0));
                }
                else
                {
                    var typeMatch = CsTypeRx().Match(trimmed);
                    if (typeMatch.Success)
                    {
                        bool isPrivate = trimmed.StartsWith("private ", StringComparison.Ordinal);
                        if (includePrivate || !isPrivate)
                        {
                            int indent = typeDepths.Count;
                            var sig = TrimBodyTail(rawLines[i].Trim());
                            members.Add(new CodeOutlineMember(sig, i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, indent));
                        }
                        if (mLine.Contains('{') || (i + 1 < masked.Length && masked[i + 1].TrimStart().StartsWith('{')))
                            typeDepths.Push(braceDepth);
                    }
                    else if (typeDepths.Count > 0 && braceDepth == typeDepths.Peek() + 1)
                    {
                        var methMatch = CsMethodRx().Match(trimmed);
                        if (methMatch.Success && !IsControlKeyword(methMatch.Groups[2].Value))
                        {
                            bool isPrivate = trimmed.StartsWith("private ", StringComparison.Ordinal);
                            if (includePrivate || !isPrivate)
                            {
                                var sig = TrimBodyTail(rawLines[i].Trim());
                                members.Add(new CodeOutlineMember(sig, i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, typeDepths.Count));
                            }
                        }
                    }
                }
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }

        return members;
    }

    // ==================== TypeScript / JavaScript (with Angular @Component selector) ====================
    [GeneratedRegex(@"^\s*(?:export\s+)?(?:default\s+)?(?:abstract\s+)?(?:declare\s+)?(class|interface|enum|type)\s+([A-Za-z_$][\w$]*(?:<[^>{]+>)?)", RegexOptions.Compiled)]
    private static partial Regex TsTypeRx();

    [GeneratedRegex(@"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*(?:<[^>]+>)?)\s*\(([^)]*)\)", RegexOptions.Compiled)]
    private static partial Regex TsFuncRx();

    [GeneratedRegex(@"^\s*(?:(?:public|protected|private|readonly|static|async|override|get|set)\s+)*([A-Za-z_$#][\w$]*)\s*(?:<[^>]+>)?\s*\(([^)]*)\)\s*(?::\s*[^={;]+)?\s*\{", RegexOptions.Compiled)]
    private static partial Regex TsMethodRx();

    [GeneratedRegex(@"selector\s*:\s*['""]([^'""]+)['""]", RegexOptions.Compiled)]
    private static partial Regex AngularSelectorRx();

    private static List<CodeOutlineMember> ExtractTypeScriptJs(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;
        var classDepths = new Stack<int>();
        string? pendingDecorator = null;

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var rawTrim = rawLines[i].Trim();
            var trimmed = mLine.Trim();
            while (classDepths.Count > 0 && braceDepth <= classDepths.Peek()) classDepths.Pop();

            // Capture Angular decorators (@Component with selector, @Injectable, @Directive, @Pipe, @NgModule)
            if (rawTrim.StartsWith("@Component", StringComparison.Ordinal) ||
                rawTrim.StartsWith("@Directive", StringComparison.Ordinal) ||
                rawTrim.StartsWith("@Injectable", StringComparison.Ordinal) ||
                rawTrim.StartsWith("@Pipe", StringComparison.Ordinal) ||
                rawTrim.StartsWith("@NgModule", StringComparison.Ordinal))
            {
                var decName = rawTrim.Split('(')[0].Trim();
                // Look ahead up to 10 lines for selector: '...'
                string? selector = null;
                for (int k = i; k < Math.Min(rawLines.Length, i + 12); k++)
                {
                    var sm = AngularSelectorRx().Match(rawLines[k]);
                    if (sm.Success) { selector = sm.Groups[1].Value; break; }
                    if (rawLines[k].Contains("class ")) break;
                }
                pendingDecorator = selector is not null ? $"{decName}(selector: '{selector}')" : decName;
            }
            else if (!string.IsNullOrEmpty(trimmed))
            {
                var tm = TsTypeRx().Match(trimmed);
                if (tm.Success)
                {
                    var sig = TrimBodyTail(rawTrim);
                    if (pendingDecorator is not null) { sig = $"{pendingDecorator} {sig}"; pendingDecorator = null; }
                    members.Add(new CodeOutlineMember(sig, i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, classDepths.Count));
                    if (tm.Groups[1].Value is "class" or "interface" && mLine.Contains('{'))
                        classDepths.Push(braceDepth);
                }
                else if (classDepths.Count == 0 && braceDepth == 0)
                {
                    var fm = TsFuncRx().Match(trimmed);
                    if (fm.Success)
                    {
                        pendingDecorator = null;
                        members.Add(new CodeOutlineMember(TrimBodyTail(rawTrim), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, 0));
                    }
                }
                else if (classDepths.Count > 0 && braceDepth == classDepths.Peek() + 1)
                {
                    var mm = TsMethodRx().Match(trimmed);
                    if (mm.Success && !IsControlKeyword(mm.Groups[1].Value))
                    {
                        var name = mm.Groups[1].Value;
                        bool isPrivate = trimmed.StartsWith("private ", StringComparison.Ordinal) || name.StartsWith('#');
                        if (includePrivate || !isPrivate)
                        {
                            members.Add(new CodeOutlineMember(TrimBodyTail(rawTrim), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, classDepths.Count));
                        }
                    }
                }
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }

        return members;
    }

    // ==================== Python ====================
    [GeneratedRegex(@"^(\s*)(?:async\s+)?(class|def)\s+([A-Za-z_]\w*)\s*(?:\([^)]*\))?(?:\s*->\s*[^:]+)?\s*:", RegexOptions.Compiled)]
    private static partial Regex PyDeclRx();

    private static List<CodeOutlineMember> ExtractPython(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var members = new List<CodeOutlineMember>();
        bool inTriple = false;
        string tripleQuote = "\"\"\"";

        for (int i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i];
            var trimmed = line.Trim();

            if (inTriple)
            {
                if (trimmed.Contains(tripleQuote, StringComparison.Ordinal)) inTriple = false;
                continue;
            }

            if (trimmed.StartsWith("\"\"\"") || trimmed.StartsWith("'''"))
            {
                tripleQuote = trimmed[..3];
                if (trimmed.IndexOf(tripleQuote, 3, StringComparison.Ordinal) < 0) inTriple = true;
                continue;
            }

            var m = PyDeclRx().Match(line);
            if (m.Success)
            {
                var indent = m.Groups[1].Value.Length;
                var name = m.Groups[3].Value;
                bool isPrivate = name.StartsWith('_') && !(name.StartsWith("__") && name.EndsWith("__"));
                if (!includePrivate && isPrivate) continue;

                string? doc = null;
                if (includeDocs && i + 1 < rawLines.Length)
                {
                    var nextTrim = rawLines[i + 1].Trim();
                    if (nextTrim.StartsWith("\"\"\"") || nextTrim.StartsWith("'''"))
                    {
                        doc = nextTrim.Trim('"', '\'').Trim();
                    }
                }

                members.Add(new CodeOutlineMember(trimmed.TrimEnd(':'), i + 1, NullIfEmpty(doc), indent > 0 ? 1 : 0));
            }
        }
        return members;
    }

    // ==================== Java ====================
    [GeneratedRegex(@"^\s*(?:(?:public|protected|private|abstract|static|final|sealed|non-sealed)\s+)*(class|interface|enum|record)\s+([A-Za-z_]\w*(?:<[^>{]+>)?)", RegexOptions.Compiled)]
    private static partial Regex JavaTypeRx();

    private static List<CodeOutlineMember> ExtractJava(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;
        var typeDepths = new Stack<int>();

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var trimmed = mLine.Trim();
            while (typeDepths.Count > 0 && braceDepth <= typeDepths.Peek()) typeDepths.Pop();

            if (trimmed.StartsWith("package ", StringComparison.Ordinal))
            {
                members.Add(new CodeOutlineMember(rawLines[i].Trim().TrimEnd(';'), i + 1, null, 0));
            }
            else if (JavaTypeRx().IsMatch(trimmed))
            {
                bool isPriv = trimmed.StartsWith("private ", StringComparison.Ordinal);
                if (includePrivate || !isPriv)
                    members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, typeDepths.Count));
                if (mLine.Contains('{')) typeDepths.Push(braceDepth);
            }
            else if (typeDepths.Count > 0 && braceDepth == typeDepths.Peek() + 1)
            {
                var mm = CsMethodRx().Match(trimmed);
                if (mm.Success && !IsControlKeyword(mm.Groups[2].Value))
                {
                    bool isPriv = trimmed.StartsWith("private ", StringComparison.Ordinal);
                    if (includePrivate || !isPriv)
                        members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, typeDepths.Count));
                }
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }
        return members;
    }

    // ==================== Go ====================
    [GeneratedRegex(@"^\s*type\s+([A-Za-z_]\w*)\s+(struct|interface)\b", RegexOptions.Compiled)]
    private static partial Regex GoTypeRx();

    [GeneratedRegex(@"^\s*func\s+(?:\([^)]+\)\s*)?([A-Za-z_]\w*)\s*\(", RegexOptions.Compiled)]
    private static partial Regex GoFuncRx();

    private static List<CodeOutlineMember> ExtractGo(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var trimmed = mLine.Trim();

            if (braceDepth == 0)
            {
                if (trimmed.StartsWith("package ", StringComparison.Ordinal))
                {
                    members.Add(new CodeOutlineMember(rawLines[i].Trim(), i + 1, null, 0));
                }
                else
                {
                    var tm = GoTypeRx().Match(trimmed);
                    if (tm.Success)
                    {
                        var name = tm.Groups[1].Value;
                        if (includePrivate || char.IsUpper(name[0]))
                            members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, 0));
                    }
                    else
                    {
                        var fm = GoFuncRx().Match(trimmed);
                        if (fm.Success)
                        {
                            var name = fm.Groups[1].Value;
                            if (includePrivate || char.IsUpper(name[0]) || name == "main" || name == "init")
                                members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, 0));
                        }
                    }
                }
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }
        return members;
    }

    // ==================== Rust ====================
    [GeneratedRegex(@"^\s*(pub(?:\([^)]*\))?\s+)?(?:async\s+)?(struct|enum|trait|impl|fn|mod)\s+([A-Za-z_]\w*)", RegexOptions.Compiled)]
    private static partial Regex RustDeclRx();

    private static List<CodeOutlineMember> ExtractRust(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var trimmed = mLine.Trim();

            if (braceDepth <= 1)
            {
                var rm = RustDeclRx().Match(trimmed);
                if (rm.Success)
                {
                    bool isPub = rm.Groups[1].Success || rm.Groups[2].Value == "impl";
                    if (includePrivate || isPub || rm.Groups[3].Value == "main")
                    {
                        members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, braceDepth));
                    }
                }
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }
        return members;
    }

    // ==================== PHP ====================
    [GeneratedRegex(@"^\s*(?:(?:abstract|final|readonly)\s+)*(class|interface|trait|enum)\s+([A-Za-z_]\w*)", RegexOptions.Compiled)]
    private static partial Regex PhpTypeRx();

    [GeneratedRegex(@"^\s*(?:(?:public|protected|private|static|final|abstract)\s+)*function\s+([A-Za-z_]\w*)\s*\(", RegexOptions.Compiled)]
    private static partial Regex PhpFuncRx();

    private static List<CodeOutlineMember> ExtractPhp(string[] rawLines, bool includePrivate, bool includeDocs)
    {
        var masked = MaskCStyleStringsAndComments(rawLines, out var docs);
        var members = new List<CodeOutlineMember>();
        int braceDepth = 0;
        var typeDepths = new Stack<int>();

        for (int i = 0; i < masked.Length; i++)
        {
            var mLine = masked[i];
            var trimmed = mLine.Trim();
            while (typeDepths.Count > 0 && braceDepth <= typeDepths.Peek()) typeDepths.Pop();

            if (trimmed.StartsWith("namespace ", StringComparison.Ordinal))
            {
                members.Add(new CodeOutlineMember(rawLines[i].Trim().TrimEnd(';', '{').Trim(), i + 1, null, 0));
            }
            else if (PhpTypeRx().IsMatch(trimmed))
            {
                members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, typeDepths.Count));
                if (mLine.Contains('{')) typeDepths.Push(braceDepth);
            }
            else if (PhpFuncRx().IsMatch(trimmed))
            {
                bool isPriv = trimmed.StartsWith("private ", StringComparison.Ordinal);
                if (includePrivate || !isPriv)
                    members.Add(new CodeOutlineMember(TrimBodyTail(rawLines[i].Trim()), i + 1, includeDocs ? NullIfEmpty(docs[i]) : null, typeDepths.Count));
            }

            braceDepth = Math.Max(0, braceDepth + CountNetBraces(mLine));
        }
        return members;
    }

    private static string TrimBodyTail(string sig)
    {
        int brace = sig.IndexOf('{');
        if (brace > 0) sig = sig[..brace].TrimEnd();
        int arrow = sig.IndexOf("=>", StringComparison.Ordinal);
        if (arrow > 0) sig = sig[..arrow].TrimEnd();
        return sig.TrimEnd(';').Trim();
    }

    private static bool IsControlKeyword(string name) => name is
        "if" or "for" or "foreach" or "while" or "switch" or "catch" or "using" or "lock" or "return" or "new" or "throw" or "else";

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
