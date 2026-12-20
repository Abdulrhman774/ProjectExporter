using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

public interface ITokenEstimator
{
    string Name { get; }
    int EstimateTokens(string text);
    int EstimateTokensFromBytes(long byteLength);
}

/// <summary>
/// Fast heuristic estimator (~chars / 4) with a density adjustment for code-heavy text
/// (punctuation, brackets, operators typically tokenize into more tokens per character).
/// </summary>
public sealed class HeuristicTokenEstimator : ITokenEstimator
{
    public string Name => "Fast Heuristic (~chars/4, code-adjusted)";

    public int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        int len = text.Length;
        int sampleLen = Math.Min(len, 4096);
        int codeSymbols = 0;

        for (int i = 0; i < sampleLen; i++)
        {
            char c = text[i];
            if (c is '{' or '}' or '(' or ')' or '[' or ']' or ';' or '=' or '<' or '>' or '.' or ',' or ':' or '/' or '\\')
            {
                codeSymbols++;
            }
        }

        // Standard prose ~ 4.0 chars/token; dense code ~ 3.2 - 3.6 chars/token
        double symbolRatio = (double)codeSymbols / sampleLen;
        double charsPerToken = Math.Clamp(4.0 - (symbolRatio * 4.5), 3.1, 4.0);
        return Math.Max(1, (int)Math.Ceiling(len / charsPerToken));
    }

    public int EstimateTokensFromBytes(long byteLength)
    {
        if (byteLength <= 0) return 0;
        return (int)Math.Ceiling(byteLength / 3.7);
    }
}

/// <summary>
/// Offline code-aware BPE approximation: splits words, camelCase/digits, punctuation, and whitespace
/// to closely approximate cl100k_base/o200k_base without external vocabulary downloads.
/// </summary>
public sealed partial class CodeAwareTokenEstimator : ITokenEstimator
{
    public string Name => "Code-Aware BPE Approximation (Offline)";

    [GeneratedRegex(@"[A-Za-z]+|\d{1,3}|\s+|[^\sA-Za-z\d]", RegexOptions.Compiled)]
    private static partial Regex TokenChunkRegex();

    public int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        int tokens = 0;
        foreach (Match m in TokenChunkRegex().Matches(text))
        {
            int len = m.Length;
            if (len <= 4)
            {
                tokens += 1;
            }
            else
            {
                tokens += (int)Math.Ceiling(len / 4.5);
            }
        }

        return Math.Max(1, tokens);
    }

    public int EstimateTokensFromBytes(long byteLength)
    {
        if (byteLength <= 0) return 0;
        return (int)Math.Ceiling(byteLength / 3.5);
    }
}

public static class TokenEstimatorFactory
{
    public static ITokenEstimator Create(TokenEstimatorKind kind) => kind switch
    {
        TokenEstimatorKind.CodeAware => new CodeAwareTokenEstimator(),
        _ => new HeuristicTokenEstimator()
    };
}
