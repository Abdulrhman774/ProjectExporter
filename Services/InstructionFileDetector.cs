using System.IO;

namespace ProjectExporter.Services;

/// <summary>
/// Detects repository instruction / AI rule files that could conflict with the user's task prompt
/// (e.g. AGENTS.md, CLAUDE.md, GEMINI.md, .cursorrules, copilot-instructions.md, *.mdc).
/// </summary>
public static class InstructionFileDetector
{
    private static readonly GlobMatcher Matcher = new(
    [
        "AGENTS.md",
        "AGENT.md",
        "CLAUDE.md",
        "GEMINI.md",
        ".cursorrules",
        ".windsurfrules",
        ".clinerules",
        "copilot-instructions.md",
        ".github/copilot-instructions.md",
        "**/.github/copilot-instructions.md",
        "*.mdc",
        ".cursor/rules/**",
        "**/.cursor/rules/**"
    ]);

    public static bool IsInstructionFile(string relativePath, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var name = fileName ?? Path.GetFileName(relativePath);
        return Matcher.IsMatch(relativePath, name);
    }

    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".com", ".bat", ".cmd", ".sh", ".bash", ".zsh", ".ps1", ".psm1",
        ".vbs", ".vbe", ".msi", ".msp", ".dmg", ".pkg", ".appimage", ".scr"
    };

    public static bool IsExecutableOrScript(string path)
    {
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ExecutableExtensions.Contains(ext);
    }

    private static readonly HashSet<string> XmlLikeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xml", ".html", ".htm", ".xhtml", ".svg", ".xaml", ".csproj", ".vbproj", ".fsproj",
        ".props", ".targets", ".config", ".resx", ".nuspec", ".plist", ".cshtml", ".razor"
    };

    public static bool IsXmlLikeFile(string path)
    {
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && XmlLikeExtensions.Contains(ext);
    }
}
