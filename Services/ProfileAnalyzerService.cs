using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Computes informational profile warnings (never blocking), chat-cap hints,
/// reading-mode warnings, wrapper token overhead reports, and side-by-side profile comparisons.
/// </summary>
public static class ProfileAnalyzerService
{
    public static int GetEffectiveTokenBudget(int rawBudget, int safetyMarginPercent)
    {
        int clampedMargin = Math.Clamp(safetyMarginPercent, 0, 60);
        return Math.Max(100, (int)Math.Floor(rawBudget * (100.0 - clampedMargin) / 100.0));
    }

    public static OverheadReport CalculateOverhead(
        IReadOnlyList<ScannedFileItem> files,
        OutputFormat format,
        XmlSchemaKind xmlSchema,
        HeaderMetadataOptions meta,
        ITokenEstimator estimator,
        ExportDeliveryMode deliveryMode = ExportDeliveryMode.BundledFiles)
    {
        long contentTokens = files.Sum(f => (long)f.EstimatedTokens);
        if (deliveryMode == ExportDeliveryMode.RawPack)
        {
            // Zero per-file wrappers in Raw Pack (only MANIFEST.md overhead)
            long manifestTok = Math.Max(20, files.Count * 10);
            long tot = contentTokens + manifestTok;
            return new OverheadReport(contentTokens, manifestTok, tot, tot > 0 ? Math.Round(100.0 * manifestTok / tot, 2) : 0);
        }

        long wrapperTokens = 0;
        int perFileChars = format switch
        {
            OutputFormat.Xml when xmlSchema == XmlSchemaKind.ClaudeDocuments => 125,
            OutputFormat.Xml => 70,
            OutputFormat.MarkdownXmlHybrid => 75,
            OutputFormat.Markdown => 35,
            OutputFormat.Json => 95,
            _ => 155
        };

        int metaChars = 0;
        if (meta.IncludeSize) metaChars += 18;
        if (meta.IncludeLines) metaChars += 14;
        if (meta.IncludeTokens) metaChars += 18;
        if (meta.IncludeLastModified) metaChars += 32;
        if (meta.IncludeSha256) metaChars += 24;

        foreach (var f in files)
        {
            int pathLen = meta.UseRelativePaths ? f.RelativePath.Length : f.FullPath.Length;
            wrapperTokens += estimator.EstimateTokensFromBytes(perFileChars + metaChars + pathLen);
        }

        wrapperTokens += format is OutputFormat.Xml or OutputFormat.Json ? 20 : 10;
        long total = contentTokens + wrapperTokens;
        double pct = total > 0 ? Math.Round(100.0 * wrapperTokens / total, 2) : 0;
        return new OverheadReport(contentTokens, wrapperTokens, total, pct);
    }

    public static string? BuildChatCapInfoHint(int outputFileCount, int? maxFilesPerChat)
    {
        if (maxFilesPerChat is not > 0 || outputFileCount <= 0) return null;
        int chats = (int)Math.Ceiling((double)outputFileCount / maxFilesPerChat.Value);
        return $"{outputFileCount} file(s), about {chats} chat(s) at this cap ({maxFilesPerChat.Value} files/chat — info only, output remains flat).";
    }

    public static List<List<CreatedOutputFile>> GroupOutputsByTotalSize(
        IReadOnlyList<CreatedOutputFile> outputs,
        double? maxTotalKbPerChat,
        int? maxTotalTokensPerChat)
    {
        if (outputs.Count == 0) return [];
        bool hasKb = maxTotalKbPerChat is > 0;
        bool hasTok = maxTotalTokensPerChat is > 0;
        if (!hasKb && !hasTok)
            return [[.. outputs]];

        var groups = new List<List<CreatedOutputFile>>();
        var current = new List<CreatedOutputFile>();
        double curKb = 0;
        long curTok = 0;

        foreach (var o in outputs)
        {
            bool overKb = hasKb && current.Count > 0 && (curKb + o.SizeKb) > maxTotalKbPerChat!.Value;
            bool overTok = hasTok && current.Count > 0 && (curTok + o.EstimatedTokens) > maxTotalTokensPerChat!.Value;
            if (overKb || overTok)
            {
                groups.Add(current);
                current = [];
                curKb = 0;
                curTok = 0;
            }
            current.Add(o);
            curKb += o.SizeKb;
            curTok += o.EstimatedTokens;
        }
        if (current.Count > 0) groups.Add(current);
        return groups;
    }

    public static List<ProfileWarning> AnalyzeWarnings(
        TargetProfile profile,
        IReadOnlyList<ScannedFileItem> files,
        IReadOnlyList<CreatedOutputFile>? createdOutputs,
        OutputFormat effectiveFormat,
        ProfileReadingMode effectiveReadingMode,
        ExportDeliveryMode effectiveDeliveryMode,
        int? effectiveMaxLines,
        int? effectiveMaxTokens,
        int? effectiveMaxChars,
        double? effectiveMaxSizeMb,
        int? effectiveMaxFilesPerChat,
        int effectiveOutputCount,
        long totalTokens,
        int firstFileTreeAndWrapperLines = 0,
        double? effectiveMaxTotalKbPerChat = null,
        int? effectiveMaxTotalTokensPerChat = null)
    {
        var warnings = new List<ProfileWarning>();

        // 1. Calibration / unverified limits status (informational only)
        if (!profile.IsCustom)
        {
            if (profile.MeasuredLimits is { } m)
            {
                warnings.Add(new ProfileWarning("MEASURED_LIMITS", "Info", $"Calibrated {m.DisplaySummary}"));
            }
            else if (!profile.LimitsVerified)
            {
                warnings.Add(new ProfileWarning(
                    "UNVERIFIED_LIMITS",
                    "Info",
                    "Rough limits (measured 2026-12-20, unverified) — use Calibrate... or Save to Profile to set your exact values."));
            }
        }

        // 2. Optional Max files / total KB / total tokens per chat — INFO ONLY
        int chatsByFiles = 0, chatsByKb = 0, chatsByTok = 0;
        var chatHint = BuildChatCapInfoHint(effectiveOutputCount, effectiveMaxFilesPerChat);
        if (chatHint is not null)
        {
            chatsByFiles = (int)Math.Ceiling((double)effectiveOutputCount / effectiveMaxFilesPerChat!.Value);
            warnings.Add(new ProfileWarning("FILES_PER_CHAT_INFO", "Info", chatHint));
        }

        double totalExportKb = createdOutputs is { Count: > 0 }
            ? createdOutputs.Sum(o => o.SizeKb)
            : files.Sum(f => f.SizeBytes) / 1024.0;

        if (effectiveMaxTotalKbPerChat is > 0 && totalExportKb > 0)
        {
            chatsByKb = Math.Max(1, (int)Math.Ceiling(totalExportKb / effectiveMaxTotalKbPerChat.Value));
            warnings.Add(new ProfileWarning(
                "TOTAL_KB_PER_CHAT_INFO",
                "Info",
                $"This export is about {chatsByKb} chat(s) at this cap ({totalExportKb:0.0} KB total / {effectiveMaxTotalKbPerChat.Value:0.#} KB per chat — info only, output remains flat)."));
        }

        if (effectiveMaxTotalTokensPerChat is > 0 && totalTokens > 0)
        {
            chatsByTok = Math.Max(1, (int)Math.Ceiling((double)totalTokens / effectiveMaxTotalTokensPerChat.Value));
            warnings.Add(new ProfileWarning(
                "TOTAL_TOKENS_PER_CHAT_INFO",
                "Info",
                $"This export is about {chatsByTok} chat(s) at this cap (~{totalTokens:N0} tok total / {effectiveMaxTotalTokensPerChat.Value:N0} tok per chat — info only, output remains flat)."));
        }

        // 2b. Big export warning (> 5 chats' worth at any cap, or > 100 files)
        int maxEstChats = Math.Max(chatsByFiles, Math.Max(chatsByKb, chatsByTok));
        if (maxEstChats > 5 || files.Count > 100 || effectiveOutputCount > 100)
        {
            var chatDetail = maxEstChats > 5 ? $", ~{maxEstChats} chats at your cap" : string.Empty;
            warnings.Add(new ProfileWarning(
                "BIG_EXPORT",
                "Warning",
                $"Big export ({files.Count:N0} source file(s), {effectiveOutputCount:N0} output file(s){chatDetail}). Consider using Pick Files (Export Structure), Outline mode, Git changed-only filter, or excluding large folders."));
        }

        // 3. Sandbox-tool + XML -> suggest Raw Pack (wrapper is pure overhead there)
        if (effectiveReadingMode == ProfileReadingMode.SandboxTool &&
            effectiveDeliveryMode == ExportDeliveryMode.BundledFiles &&
            effectiveFormat == OutputFormat.Xml)
        {
            warnings.Add(new ProfileWarning(
                "SANDBOX_SUGGEST_RAWPACK",
                "Info",
                $"This profile uses {effectiveReadingMode} (reads files via code). XML wrappers are pure overhead — consider Raw Pack ZIP with original folder structure.",
                "Use Raw Pack",
                "use_raw_pack"));
        }

        // 4. Tree + wrapper exceeds 30% of line limit -> suggest separate TREE.md
        if (effectiveMaxLines is > 0 && firstFileTreeAndWrapperLines > effectiveMaxLines.Value * 0.30)
        {
            warnings.Add(new ProfileWarning(
                "TREE_EXCEEDS_30PCT",
                "Warning",
                $"Tree + wrapper lines ({firstFileTreeAndWrapperLines:N0}) take more than 30% of your {effectiveMaxLines.Value:N0}-line limit. Use a separate TREE.md instead.",
                "Use separate TREE.md",
                "use_separate_tree"));
        }

        if (files.Count == 0) return warnings;

        // 5. Per-output checks (strict truncation warning for inline-context; soft warning for sandbox-tool)
        if (createdOutputs is { Count: > 0 })
        {
            foreach (var o in createdOutputs)
            {
                bool overLines = effectiveMaxLines is > 0 && o.LineCount > effectiveMaxLines.Value;
                bool overTok = effectiveMaxTokens is > 0 && o.EstimatedTokens > effectiveMaxTokens.Value;
                bool overMb = effectiveMaxSizeMb is > 0 && (o.SizeKb / 1024.0) > effectiveMaxSizeMb.Value;

                if (overLines || overTok || overMb)
                {
                    if (effectiveReadingMode == ProfileReadingMode.InlineContext)
                    {
                        warnings.Add(new ProfileWarning(
                            "LIKELY_TRUNCATED",
                            "Warning",
                            $"Likely to be truncated by this app: \"{System.IO.Path.GetFileName(o.FilePath)}\" ({o.LineCount:N0} lines, {o.SizeKb:0.0} KB, ~{o.EstimatedTokens:N0} tok) exceeds profile limit."));
                    }
                    else
                    {
                        warnings.Add(new ProfileWarning(
                            "SANDBOX_SOFT_LIMIT",
                            "Info",
                            $"Soft size notice (sandbox-tool): \"{System.IO.Path.GetFileName(o.FilePath)}\" is {o.SizeKb / 1024.0:0.00} MB ({o.LineCount:N0} lines). Readable by code tools, though smaller files load faster."));
                    }
                }
            }
        }

        if (profile.IsCustom) return warnings;

        // 6. Instruction files warning
        var instructionFiles = files.Where(f => InstructionFileDetector.IsInstructionFile(f.RelativePath)).ToList();
        if (profile.WarnOnInstructionFiles && instructionFiles.Count > 0)
        {
            var names = string.Join(", ", instructionFiles.Take(4).Select(f => f.RelativePath));
            if (instructionFiles.Count > 4) names += $" (+{instructionFiles.Count - 4} more)";
            warnings.Add(new ProfileWarning(
                "INSTRUCTION_FILES",
                "Warning",
                $"Detected {instructionFiles.Count} instruction/rule file(s) ({names}). Repo instructions can conflict with your task.",
                "Exclude instruction files",
                "exclude_instruction_files"));
        }

        // 7. Claude XML-heavy check
        if (profile.Id.Equals("claude", StringComparison.OrdinalIgnoreCase) &&
            effectiveDeliveryMode == ExportDeliveryMode.BundledFiles &&
            effectiveFormat == OutputFormat.Xml)
        {
            long totalBytes = Math.Max(1, files.Sum(f => f.SizeBytes));
            long xmlBytes = files.Where(f => InstructionFileDetector.IsXmlLikeFile(f.FullPath)).Sum(f => f.SizeBytes);
            if ((double)xmlBytes / totalBytes > 0.30)
            {
                warnings.Add(new ProfileWarning(
                    "CLAUDE_XML_HEAVY",
                    "Warning",
                    $"{100.0 * xmlBytes / totalBytes:0}% of selected content by size is XML/HTML/SVG/XAML.",
                    "Switch to Markdown",
                    "switch_markdown"));
            }
        }

        // 8. Manus scripts warning
        if (profile.Id.Equals("manus", StringComparison.OrdinalIgnoreCase))
        {
            var scripts = files.Where(f => InstructionFileDetector.IsExecutableOrScript(f.FullPath)).ToList();
            if (scripts.Count > 0)
            {
                warnings.Add(new ProfileWarning(
                    "MANUS_SCRIPTS",
                    "Warning",
                    $"Selection contains {scripts.Count} script/executable file(s) (e.g. {scripts[0].RelativePath}) — automatically skipped in Manus Raw Pack."));
            }
        }

        return warnings;
    }

    public static List<ProfileComparisonRow> CompareProfiles(
        IReadOnlyList<TargetProfile> profiles,
        IReadOnlyList<ScannedFileItem> files,
        ITokenEstimator estimator)
    {
        var rows = new List<ProfileComparisonRow>();
        var list = files.ToList();

        foreach (var p in profiles.Where(p => !p.IsCustom))
        {
            var meta = new HeaderMetadataOptions
            {
                IncludeTokens = p.PerFileMetadata.IncludeTokens,
                IncludeLines = p.PerFileMetadata.IncludeLines,
                UseRelativePaths = p.UseRelativePaths
            };

            var overhead = CalculateOverhead(list, p.OutputFormat, p.XmlSchema, meta, estimator, p.DeliveryMode);
            int totalOutputs;
            if (p.DeliveryMode == ExportDeliveryMode.RawPack)
            {
                totalOutputs = 1; // 1 Raw Pack ZIP
            }
            else if (p.ReadingMode == ProfileReadingMode.SandboxTool)
            {
                totalOutputs = p.SplitStrategy == SplitMode.ByFolder
                    ? FileExporterService.SplitFiles(list, new ExportFilesOptions { SplitMode = SplitMode.ByFolder }).Count
                    : 1;
            }
            else
            {
                var tempOpt = new ExportFilesOptions
                {
                    SplitMode = p.SplitStrategy,
                    MaxLinesPerOutputFile = p.MaxLinesPerOutputFile,
                    MaxTokensPerOutputFile = p.MaxTokensPerOutputFile,
                    MaxCharsPerOutputFile = p.MaxCharsPerOutputFile,
                    MaxSizeMbPerOutputFile = p.MaxSizeMbPerOutputFile,
                    SafetyMarginPercent = p.SafetyMarginPercent,
                    OutputFileCount = 1
                };
                totalOutputs = FileExporterService.SplitFiles(list, tempOpt).Count;
            }

            string fmtLabel = p.DeliveryMode == ExportDeliveryMode.RawPack
                ? "Raw Pack (ZIP)"
                : p.OutputFormat switch
                {
                    OutputFormat.Xml when p.XmlSchema == XmlSchemaKind.ClaudeDocuments => "XML (Claude Docs)",
                    OutputFormat.Xml => "XML (Simple Tags)",
                    OutputFormat.MarkdownXmlHybrid => "MD + XML Hybrid",
                    _ => p.OutputFormat.ToString()
                };

            rows.Add(new ProfileComparisonRow(
                p.Id,
                p.Name,
                fmtLabel,
                totalOutputs,
                overhead.ContentTokens,
                overhead.WrapperTokens,
                overhead.TotalTokens,
                overhead.OverheadPercent,
                p.LimitsStatusBadge));
        }

        return rows;
    }
}
