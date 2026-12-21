using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

public sealed record ReadingTestFileInfo(
    string FilePath,
    int TotalLines,
    int TotalChars,
    int TotalTokens,
    string Prompt);

public sealed record CalibrationParseResult(
    bool Success,
    CalibrationRecord? Record,
    string Message,
    IReadOnlyList<int> MissingMarkers);

public static partial class CalibrationService
{
    public const string ReadingTestPrompt =
        "List every MARKER-#### you can see in order and name the last one. Do not guess.";

    public static ReadingTestFileInfo GenerateReadingTestFile(
        string outputPath,
        int totalLines,
        ITokenEstimator? tokenEstimator = null)
    {
        totalLines = Math.Clamp(totalLines, 100, 100_000);
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var estimator = tokenEstimator ?? TokenEstimatorFactory.Create(TokenEstimatorKind.Heuristic);
        var sb = new StringBuilder(totalLines * 72);

        for (int line = 1; line <= totalLines; line++)
        {
            if (line % 100 == 0 || line == totalLines)
            {
                sb.AppendLine($"MARKER-{line:D4} // line {line} of {totalLines} — calibration checkpoint");
            }
            else if (line == 1)
            {
                sb.AppendLine($"// ProjectExporter Reading Test ({totalLines} lines). Markers appear every 100 lines.");
            }
            else
            {
                sb.AppendLine($"public static int SampleLine_{line:D4}(int value) => value + {line % 97}; // filler text for line {line}");
            }
        }

        var content = sb.ToString();
        File.WriteAllText(outputPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        int totalTokens = estimator.EstimateTokens(content);
        return new ReadingTestFileInfo(outputPath, totalLines, content.Length, totalTokens, ReadingTestPrompt);
    }

    public static CalibrationParseResult ParseReadingTestReply(
        string? replyText,
        int totalTestLines,
        int totalTestChars,
        int totalTestTokens,
        ProfileReadingMode readingMode)
    {
        if (string.IsNullOrWhiteSpace(replyText))
            return new CalibrationParseResult(false, null, "Reply text is empty. Paste the model's response first.", []);

        if (totalTestLines <= 0)
            return new CalibrationParseResult(false, null, "Total test lines must be positive.", []);

        replyText = NormalizeArabicIndicDigits(replyText);
        var matches = MarkerRegex().Matches(replyText);
        var found = new List<int>();
        foreach (Match m in matches)
        {
            if (int.TryParse(m.Groups[1].Value, out int num) && num >= 1 && num <= totalTestLines)
            {
                if (!found.Contains(num))
                    found.Add(num);
            }
        }

        if (found.Count == 0)
        {
            return new CalibrationParseResult(
                false,
                null,
                "No valid MARKER-#### values found in the reply. Make sure the model replied with markers like MARKER-0100, MARKER-0200, etc.",
                []);
        }

        found.Sort();
        int highest = found[^1];

        // Detect gaps among expected 100-line checkpoints up to highest
        var missing = new List<int>();
        for (int expected = 100; expected < highest; expected += 100)
        {
            if (!found.Contains(expected))
                missing.Add(expected);
        }

        bool hasGaps = missing.Count > 0;
        double ratio = Math.Clamp((double)highest / totalTestLines, 0.0, 1.0);
        int estChars = totalTestChars > 0 ? (int)Math.Round(totalTestChars * ratio) : highest * 70;
        int estTokens = totalTestTokens > 0 ? (int)Math.Round(totalTestTokens * ratio) : estChars / 4;
        double pct = Math.Round(ratio * 100.0, 1);

        var note = hasGaps
            ? $"Last marker MARKER-{highest:D4} of {totalTestLines} lines ({missing.Count} gap(s): {string.Join(", ", missing.Take(5).Select(x => $"MARKER-{x:D4}"))})."
            : $"Continuous markers up to MARKER-{highest:D4} of {totalTestLines} lines.";

        var record = new CalibrationRecord
        {
            MeasuredUtc = DateTime.UtcNow,
            ReadingMode = readingMode,
            SourceKind = "ReadingTest",
            MeasuredLines = highest,
            MeasuredChars = estChars,
            MeasuredTokens = estTokens,
            MeasuredFiles = 1,
            PercentRead = pct,
            HasGaps = hasGaps,
            Note = note
        };

        var msg = hasGaps
            ? $"Measured {highest:N0} / {totalTestLines:N0} lines ({pct:0.#}%, ~{estTokens:N0} tokens) — WARNING: {missing.Count} missing marker(s) detected (model may have skipped middle sections)."
            : $"Measured {highest:N0} / {totalTestLines:N0} lines ({pct:0.#}%, ~{estTokens:N0} tokens, {estChars / 1024.0:0.0} KB).";

        return new CalibrationParseResult(true, record, msg, missing);
    }

    public static CalibrationParseResult ParseRealExportReply(
        string? replyText,
        IReadOnlyList<ExportManifestEntry> manifest,
        int totalExportLines,
        int totalExportChars,
        int totalExportTokens,
        ProfileReadingMode readingMode)
    {
        if (string.IsNullOrWhiteSpace(replyText))
            return new CalibrationParseResult(false, null, "Reply text is empty. Paste the model's response first.", []);

        var trimmed = NormalizeArabicIndicDigits(replyText.Trim());

        // 1) Check for END OF EXPORT FILE marker (indicates full file was read)
        var endMarkerMatch = EndMarkerRegex().Match(trimmed);
        if (endMarkerMatch.Success)
        {
            int markerLine = totalExportLines;
            if (endMarkerMatch.Groups["line"].Success &&
                int.TryParse(endMarkerMatch.Groups["line"].Value, out int parsedLine) &&
                parsedLine > 0)
            {
                markerLine = totalExportLines > 0 ? Math.Min(parsedLine, totalExportLines) : parsedLine;
            }

            double ratio = totalExportLines > 0 ? Math.Clamp((double)markerLine / totalExportLines, 0.0, 1.0) : 1.0;
            int chars = totalExportChars > 0 ? (int)Math.Round(totalExportChars * ratio) : markerLine * 60;
            int tokens = totalExportTokens > 0 ? (int)Math.Round(totalExportTokens * ratio) : chars / 4;
            int filesCount = manifest.Count > 0
                ? manifest.Count(e => e.StartLine <= markerLine)
                : 1;

            var record = new CalibrationRecord
            {
                MeasuredUtc = DateTime.UtcNow,
                ReadingMode = readingMode,
                SourceKind = "RealExport",
                MeasuredLines = markerLine,
                MeasuredChars = chars,
                MeasuredTokens = tokens,
                MeasuredFiles = Math.Max(1, filesCount),
                PercentRead = Math.Round(ratio * 100.0, 1),
                HasGaps = false,
                Note = $"Model saw the END OF EXPORT marker (line {markerLine:N0})."
            };

            return new CalibrationParseResult(
                true,
                record,
                $"Full file read confirmed via END marker: {markerLine:N0} lines, ~{tokens:N0} tokens, {chars / 1024.0:0.0} KB ({record.PercentRead:0.#}%).",
                []);
        }

        // 2) Try matching a file path from the manifest (tolerant: full relative path, partial path, or bare filename, with/without quotes/backticks)
        if (manifest.Count > 0)
        {
            var matchedEntry = MatchManifestEntry(trimmed, manifest);
            if (matchedEntry is not null)
            {
                int lines = matchedEntry.EndLine;
                int chars = matchedEntry.CumulativeCharsEnd;
                int tokens = matchedEntry.CumulativeTokensEnd;
                int files = matchedEntry.FileIndex;
                double pct = totalExportLines > 0
                    ? Math.Round(Math.Clamp((double)lines / totalExportLines * 100.0, 0.0, 100.0), 1)
                    : 100.0;

                var record = new CalibrationRecord
                {
                    MeasuredUtc = DateTime.UtcNow,
                    ReadingMode = readingMode,
                    SourceKind = "RealExport",
                    MeasuredLines = lines,
                    MeasuredChars = chars,
                    MeasuredTokens = tokens,
                    MeasuredFiles = files,
                    PercentRead = pct,
                    HasGaps = false,
                    Note = $"Matched last visible file '{matchedEntry.RelativePath}' (line {lines:N0}, file #{files})."
                };

                return new CalibrationParseResult(
                    true,
                    record,
                    $"Matched '{matchedEntry.RelativePath}': {lines:N0} lines, ~{tokens:N0} tokens, {chars / 1024.0:0.0} KB, {files} files ({pct:0.#}%).",
                    []);
            }
        }

        // 3) Try bare or labelled line number (e.g. "8814", "line 8814", "last line: 8,814")
        var lineMatch = LineNumberRegex().Match(trimmed);
        if (lineMatch.Success)
        {
            var digits = lineMatch.Groups[1].Value.Replace(",", "");
            if (int.TryParse(digits, out int lineNum) && lineNum >= 10)
            {
                int effectiveTotalLines = Math.Max(totalExportLines, lineNum);
                int clampedLines = totalExportLines > 0 ? Math.Min(lineNum, totalExportLines) : lineNum;
                double ratio = effectiveTotalLines > 0 ? Math.Clamp((double)clampedLines / effectiveTotalLines, 0.0, 1.0) : 1.0;

                int chars;
                int tokens;
                int files;

                if (manifest.Count > 0)
                {
                    var upTo = manifest.Where(e => e.StartLine <= clampedLines).ToList();
                    files = upTo.Count;
                    var last = upTo.LastOrDefault();
                    if (last is not null && last.EndLine > 0)
                    {
                        double subRatio = Math.Clamp((double)clampedLines / Math.Max(1, last.EndLine), 0.1, 1.0);
                        chars = (int)Math.Round(last.CumulativeCharsEnd * subRatio);
                        tokens = (int)Math.Round(last.CumulativeTokensEnd * subRatio);
                    }
                    else
                    {
                        chars = totalExportChars > 0 ? (int)Math.Round(totalExportChars * ratio) : clampedLines * 60;
                        tokens = totalExportTokens > 0 ? (int)Math.Round(totalExportTokens * ratio) : chars / 4;
                    }
                }
                else
                {
                    files = 1;
                    chars = totalExportChars > 0 ? (int)Math.Round(totalExportChars * ratio) : clampedLines * 60;
                    tokens = totalExportTokens > 0 ? (int)Math.Round(totalExportTokens * ratio) : chars / 4;
                }

                double pct = totalExportLines > 0 ? Math.Round((double)clampedLines / totalExportLines * 100.0, 1) : 100.0;
                var record = new CalibrationRecord
                {
                    MeasuredUtc = DateTime.UtcNow,
                    ReadingMode = readingMode,
                    SourceKind = "RealExport",
                    MeasuredLines = clampedLines,
                    MeasuredChars = chars,
                    MeasuredTokens = tokens,
                    MeasuredFiles = Math.Max(1, files),
                    PercentRead = pct,
                    HasGaps = false,
                    Note = $"Parsed line number {clampedLines:N0}."
                };

                return new CalibrationParseResult(
                    true,
                    record,
                    $"Parsed line {clampedLines:N0}: ~{tokens:N0} tokens, {chars / 1024.0:0.0} KB, {record.MeasuredFiles} file(s) ({pct:0.#}%).",
                    []);
            }
        }

        return new CalibrationParseResult(
            false,
            null,
            "Could not match any END marker, exported file path, or line number in the pasted text.",
            []);
    }

    /// <summary>
    /// Computes measured total chat reading capacity from an app truncation banner percentage
    /// (e.g. DeepSeek "can only read 6%") combined with the specific output file(s) attached.
    /// </summary>
    public static CalibrationParseResult ParseBannerPercentage(
        double bannerPercent,
        IReadOnlyList<CreatedOutputFile> attachedFiles,
        ProfileReadingMode readingMode)
    {
        if (double.IsNaN(bannerPercent) || double.IsInfinity(bannerPercent) || bannerPercent <= 0 || bannerPercent > 100)
            return new CalibrationParseResult(false, null, "Enter a valid banner percentage between 0.1 and 100.", []);

        if (attachedFiles.Count == 0)
            return new CalibrationParseResult(false, null, "Select at least one attached output file from the last export.", []);

        double totalAttachedKb = attachedFiles.Sum(f => Math.Max(0, f.SizeKb));
        int totalAttachedChars = (int)Math.Min(int.MaxValue, Math.Round(totalAttachedKb * 1024.0));
        int totalAttachedTokens = (int)Math.Min(int.MaxValue, attachedFiles.Sum(f => Math.Max(0, f.EstimatedTokens)));
        int totalAttachedLines = attachedFiles.Sum(f => Math.Max(0, f.LineCount));

        if (totalAttachedChars <= 0 && totalAttachedTokens <= 0)
            return new CalibrationParseResult(false, null, "Selected files have zero measured size.", []);

        double ratio = bannerPercent / 100.0;
        int measuredChars = Math.Max(100, (int)Math.Round(totalAttachedChars * ratio));
        int measuredTokens = totalAttachedTokens > 0
            ? Math.Max(25, (int)Math.Round(totalAttachedTokens * ratio))
            : Math.Max(25, measuredChars / 4);
        int measuredLines = totalAttachedLines > 0
            ? Math.Max(10, (int)Math.Round(totalAttachedLines * ratio))
            : Math.Max(10, measuredChars / 60);

        double pct = Math.Round(bannerPercent, 1);
        var record = new CalibrationRecord
        {
            MeasuredUtc = DateTime.UtcNow,
            ReadingMode = readingMode,
            SourceKind = "BannerPercent",
            MeasuredLines = measuredLines,
            MeasuredChars = measuredChars,
            MeasuredTokens = measuredTokens,
            MeasuredFiles = attachedFiles.Count,
            PercentRead = pct,
            HasGaps = false,
            Note = $"App banner {pct:0.#}% across {attachedFiles.Count} attached file(s) ({totalAttachedKb:0.0} KB total)."
        };

        var msg = $"Measured chat capacity at {pct:0.#}% of {totalAttachedKb:0.0} KB ({attachedFiles.Count} file(s)): " +
                  $"{measuredChars / 1024.0:0.0} KB ({measuredChars:N0} chars), ~{measuredTokens:N0} tokens, ~{measuredLines:N0} lines.";

        return new CalibrationParseResult(true, record, msg, []);
    }

    public static void ApplySafeLimits(TargetProfile profile, CalibrationRecord record, double safetyFactor = 0.8)
    {
        safetyFactor = Math.Clamp(safetyFactor, 0.3, 1.0);
        profile.MeasuredLimits = record;

        profile.CalibrationHistory ??= [];
        profile.CalibrationHistory.Insert(0, record);
        if (profile.CalibrationHistory.Count > 20)
            profile.CalibrationHistory.RemoveRange(20, profile.CalibrationHistory.Count - 20);

        if (string.Equals(record.SourceKind, "BannerPercent", StringComparison.OrdinalIgnoreCase))
        {
            if (record.MeasuredChars > 0)
                profile.MaxTotalKbPerChat = Math.Round(Math.Max(1.0, (record.MeasuredChars * safetyFactor) / 1024.0), 1);
            if (record.MeasuredTokens > 0)
                profile.MaxTotalTokensPerChat = Math.Max(500, (int)Math.Floor(record.MeasuredTokens * safetyFactor));
        }

        if (record.MeasuredLines > 0)
            profile.MaxLinesPerOutputFile = Math.Max(50, (int)Math.Floor(record.MeasuredLines * safetyFactor));
        if (record.MeasuredTokens > 0)
            profile.MaxTokensPerOutputFile = Math.Max(500, (int)Math.Floor(record.MeasuredTokens * safetyFactor));
        if (record.MeasuredChars > 0)
        {
            profile.MaxCharsPerOutputFile = Math.Max(1_000, (int)Math.Floor(record.MeasuredChars * safetyFactor));
            profile.MaxSizeMbPerOutputFile = Math.Round(Math.Max(0.01, (record.MeasuredChars * safetyFactor) / (1024.0 * 1024.0)), 3);
        }

        profile.LimitsVerified = true;
    }

    public static void ResetMeasuredLimits(TargetProfile profile, bool clearHistory = false)
    {
        profile.MeasuredLimits = null;
        if (clearHistory)
            profile.CalibrationHistory?.Clear();

        if (!profile.IsUserCreated && !profile.IsCustom)
        {
            var builtIn = TargetProfileService.CreateBuiltInProfiles()
                .FirstOrDefault(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase));
            if (builtIn is not null)
            {
                profile.MaxLinesPerOutputFile = builtIn.MaxLinesPerOutputFile;
                profile.MaxTokensPerOutputFile = builtIn.MaxTokensPerOutputFile;
                profile.MaxCharsPerOutputFile = builtIn.MaxCharsPerOutputFile;
                profile.MaxSizeMbPerOutputFile = builtIn.MaxSizeMbPerOutputFile;
                profile.LimitsVerified = false;
            }
        }
    }

    private static ExportManifestEntry? MatchManifestEntry(string replyText, IReadOnlyList<ExportManifestEntry> manifest)
    {
        // Normalize slashes and strip surrounding quotes/backticks for matching
        var normalizedReply = replyText.Replace('\\', '/');

        // Pass 1: exact relative path match (longest path first; if multiple appear in reply, pick the one appearing last in reply text)
        ExportManifestEntry? best = null;
        int bestPos = -1;
        int bestLen = -1;

        foreach (var entry in manifest)
        {
            var rel = entry.RelativePath.Replace('\\', '/');
            int pos = normalizedReply.LastIndexOf(rel, StringComparison.OrdinalIgnoreCase);
            if (pos >= 0)
            {
                if (pos > bestPos || (pos == bestPos && rel.Length > bestLen))
                {
                    best = entry;
                    bestPos = pos;
                    bestLen = rel.Length;
                }
            }
        }
        if (best is not null) return best;

        // Pass 2: bare filename match (e.g. "Program.cs" or "`OrderService.cs`")
        bestPos = -1;
        bestLen = -1;
        foreach (var entry in manifest)
        {
            var fileName = Path.GetFileName(entry.RelativePath.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length < 3) continue;
            int pos = normalizedReply.LastIndexOf(fileName, StringComparison.OrdinalIgnoreCase);
            if (pos >= 0)
            {
                // Ensure boundary around filename so "a.cs" doesn't match "data.cs"
                bool leftOk = pos == 0 || !char.IsLetterOrDigit(normalizedReply[pos - 1]);
                int endIdx = pos + fileName.Length;
                bool rightOk = endIdx >= normalizedReply.Length || !char.IsLetterOrDigit(normalizedReply[endIdx]);
                if (leftOk && rightOk && (pos > bestPos || (pos == bestPos && fileName.Length > bestLen)))
                {
                    best = entry;
                    bestPos = pos;
                    bestLen = fileName.Length;
                }
            }
        }

        return best;
    }

    private static string NormalizeArabicIndicDigits(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            sb.Append(c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c);
        return sb.ToString();
    }

    [GeneratedRegex(@"(?:MARKER|علامة)[\s\-_]?(\d{2,6})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkerRegex();

    [GeneratedRegex(@"(?:END\s+OF\s+EXPORT\s+FILE\s+\d+\s+of\s+\d+(?:.*?last\s+line\s*:\s*(?<line>\d+))?|نهاية\s+التصدير\s+ملف\s+\d+\s+من\s+\d+(?:.*?آخر\s+سطر\s*:\s*(?<line>\d+))?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EndMarkerRegex();

    [GeneratedRegex(@"(?:(?:(?:last\s+)?line(?:\s+number)?|آخر\s+سطر|سطر)\s*[:=#]?\s*|^)(\d{2,7}(?:,\d{3})*)(?:\s*$|\s*(?:lines?|سطر|أسطر)\b)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LineNumberRegex();
}
