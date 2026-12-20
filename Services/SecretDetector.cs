using System.IO;
using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Detects sensitive filenames and secret patterns inside file contents,
/// with optional redaction that replaces only the secret value with [REDACTED].
/// Never logs or exposes the raw secret value.
/// </summary>
public sealed partial class SecretDetector
{
    private sealed record ContentRule(string Name, Regex Pattern, bool ReplaceWholeMatch);

    private static readonly GlobMatcher SensitiveFileNameMatcher = new(
    [
        ".env",
        ".env.*",
        "*.env",
        "*.pem",
        "*.key",
        "*.pfx",
        "*.p12",
        "*.jks",
        "id_rsa",
        "id_rsa.*",
        "id_ed25519",
        "id_ed25519.*",
        "id_ecdsa*",
        "*credentials*.json",
        "*secrets*.json",
        "*secret*.yml",
        "*secret*.yaml",
        "secrets.xml",
        ".npmrc",
        ".pypirc",
        ".netrc",
        "service-account*.json"
    ]);

    private static readonly IReadOnlyList<ContentRule> ContentRules =
    [
        new("AWS Access Key", AwsAccessKeyRegex(), true),
        new("GitHub Token", GitHubTokenRegex(), true),
        new("Google API Key", GoogleApiKeyRegex(), true),
        new("Slack Token", SlackTokenRegex(), true),
        new("Private Key Header", PrivateKeyBlockRegex(), true),
        new("JWT Token", JwtRegex(), true),
        new("Generic Secret Assignment", GenericSecretRegex(), false)
    ];

    public bool IsSensitiveFileName(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(name)) return false;

        // Allow safe template files like .env.example or .env.sample
        if (name.EndsWith(".example", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".sample", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".template", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return SensitiveFileNameMatcher.IsMatch(name, name);
    }

    public List<SecretFinding> ScanContent(string filePath, string content)
    {
        var findings = new List<SecretFinding>();
        if (string.IsNullOrEmpty(content)) return findings;

        foreach (var rule in ContentRules)
        {
            var matches = rule.Pattern.Matches(content);
            if (matches.Count > 0)
            {
                int firstLine = GetLineNumber(content, matches[0].Index);
                findings.Add(new SecretFinding(rule.Name, filePath, IsFileNameMatch: false, LineNumber: firstLine));
            }
        }

        return findings;
    }

    public (string RedactedText, List<SecretFinding> Findings) ScanAndRedact(string filePath, string content)
    {
        var findings = new List<SecretFinding>();
        if (string.IsNullOrEmpty(content)) return (content, findings);

        string result = content;
        foreach (var rule in ContentRules)
        {
            bool found = false;
            int firstLine = 0;

            result = rule.Pattern.Replace(result, m =>
            {
                if (!found)
                {
                    found = true;
                    firstLine = GetLineNumber(content, Math.Min(m.Index, content.Length));
                }

                if (rule.ReplaceWholeMatch)
                {
                    return "[REDACTED]";
                }

                // Generic Secret Assignment: preserve key/operator prefix (Group 1) and quotes if any, replace value (Group 2)
                if (m.Groups.Count >= 3 && m.Groups[1].Success && m.Groups[2].Success)
                {
                    return m.Groups[1].Value + "[REDACTED]";
                }

                return "[REDACTED]";
            });

            if (found)
            {
                findings.Add(new SecretFinding(rule.Name, filePath, IsFileNameMatch: false, LineNumber: firstLine));
            }
        }

        return (result, findings);
    }

    private static int GetLineNumber(string text, int index)
    {
        int line = 1;
        int limit = Math.Min(index, text.Length);
        for (int i = 0; i < limit; i++)
        {
            if (text[i] == '\n') line++;
        }
        return line;
    }

    [GeneratedRegex(@"\b(?:AKIA|ASIA|AIDA|AROA)[0-9A-Z]{16}\b", RegexOptions.Compiled)]
    private static partial Regex AwsAccessKeyRegex();

    [GeneratedRegex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,255}\b|\bgithub_pat_[A-Za-z0-9_]{20,255}\b", RegexOptions.Compiled)]
    private static partial Regex GitHubTokenRegex();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z\-_]{35}\b", RegexOptions.Compiled)]
    private static partial Regex GoogleApiKeyRegex();

    [GeneratedRegex(@"\bxox[baprs]-[0-9A-Za-z\-]{10,255}\b", RegexOptions.Compiled)]
    private static partial Regex SlackTokenRegex();

    [GeneratedRegex(@"-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----[\s\S]*?-----END (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----|-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----", RegexOptions.Compiled)]
    private static partial Regex PrivateKeyBlockRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"((?:password|passwd|pwd|secret|api[_-]?key|access[_-]?token|auth[_-]?token|client[_-]?secret|private[_-]?key)\s*[=:]\s*[""']?)([A-Za-z0-9+/=_\-!@#$%^&*]{12,})(?=[""'\s,;)}\]]|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex GenericSecretRegex();
}
