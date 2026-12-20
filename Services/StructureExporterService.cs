using System.IO;
using System.Security.Cryptography;
using System.Text;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Pure C# Structure Exporter supporting:
/// - Plain tree (exact default behavior when all Advanced options are OFF)
/// - Bounded-parallel per-node metrics (size, lines, tokens) & folder aggregation
/// - Git markers ([M],[A],[D],[R],[?],[!]), branch/dirty header & Git filter modes
/// - Code Outline mode (inline under files or separate section) + tokens saved
/// - Big-folder collapsing & excluded-folder summary lines
/// - Insights report (largest files, top token folders, empty folders, duplicates, long files, minified/generated)
/// - Profile-aware line-limit splitting at folder boundaries with "File N of M" headers
/// </summary>
public sealed class StructureExporterService
{
    private const string ChLast = "\u2514\u2500\u2500 ";  // "└── "
    private const string ChMid = "\u251C\u2500\u2500 ";   // "├── "
    private const string ChPipe = "\u2502   ";            // "│   "
    private const string ChBlank = "    ";
    private const int MaxPreviewChars = 500_000;

    private static readonly string SeparatorBar = new('=', 60);
    private static readonly string SeparatorDash = new('-', 60);
    private readonly GitService _gitService = new();

    public Task<ExportStructureResult> ExportAsync(
        ExportStructureOptions options,
        IProgress<ExportProgress>? progress = null,
        IProgress<LogEntry>? log = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ExportCoreAsync(options, writeToDisk: true, progress, log, cancellationToken), cancellationToken);
    }

    public Task<ExportStructureResult> GenerateTreeTextAsync(
        ExportStructureOptions options,
        IProgress<ExportProgress>? progress = null,
        IProgress<LogEntry>? log = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ExportCoreAsync(options, writeToDisk: false, progress, log, cancellationToken), cancellationToken);
    }

    private async Task<ExportStructureResult> ExportCoreAsync(
        ExportStructureOptions options,
        bool writeToDisk,
        IProgress<ExportProgress>? progress,
        IProgress<LogEntry>? log,
        CancellationToken cancellationToken)
    {
        void Log(LogLevel level, string msg)
        {
            AppLogger.Write(level, msg);
            log?.Report(new LogEntry(DateTime.Now, level, msg));
        }

        var resolvedPaths = new List<string>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in options.SourcePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            var cleaned = rawPath.Trim().Trim('"');
            if (!File.Exists(cleaned) && !Directory.Exists(cleaned))
            {
                Log(LogLevel.Warning, $"Path not found, skipping: {cleaned}");
                continue;
            }
            var full = Path.GetFullPath(cleaned);
            if (seenRoots.Add(full)) resolvedPaths.Add(full);
        }

        if (resolvedPaths.Count == 0)
        {
            const string msg = "No valid source paths were provided.";
            Log(LogLevel.Warning, msg);
            return new ExportStructureResult { Success = false, WarningOrError = msg, OutputFilePath = options.OutputFilePath };
        }

        var excludedDirMatcher = new GlobMatcher(options.ExcludedDirectories);
        var excludedFileMatcher = new GlobMatcher(options.ExcludedFiles);
        var includeGlobMatcher = new GlobMatcher(options.IncludeGlobs);

        int? maxDepth = options.MaxDepth is >= 1 ? options.MaxDepth : null;
        var outputPath = string.IsNullOrWhiteSpace(options.OutputFilePath)
            ? Defaults.GetDefaultStructureOutputFile()
            : options.OutputFilePath.Trim().Trim('"');
        if (!Path.IsPathRooted(outputPath)) outputPath = Path.GetFullPath(outputPath);

        Log(LogLevel.Info, $"Generating project structure for {resolvedPaths.Count} root(s)...");
        progress?.Report(new ExportProgress(0, "Scanning directory tree...", IsIndeterminate: true));

        bool needContentRead = options.ShowLineCount || options.ShowTokens ||
                               options.OutputMode != StructureOutputMode.Tree ||
                               options.AppendInsightsReport;
        bool needMetrics = options.ShowSize || options.ShowLineCount || options.ShowTokens ||
                           options.CollapseBigFolders || options.AppendInsightsReport;

        var estimator = TokenEstimatorFactory.Create(options.TokenEstimatorKind);

        int dirCount = 0, fileCount = 0, deepestLevel = 0, skippedLinks = 0, skippedGitIgnore = 0, accessDenied = 0;
        var rootNodes = new List<StructureTreeNode>();
        var rootGitStatuses = new Dictionary<string, GitRepoStatus>(StringComparer.OrdinalIgnoreCase);
        var allFileNodes = new List<StructureTreeNode>();
        var allDirNodes = new List<StructureTreeNode>();

        // PHASE 1: Walk directory trees into StructureTreeNode hierarchy
        foreach (var rootPath in resolvedPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            GitRepoStatus? gitStatus = null;
            Dictionary<string, string>? gitMarkers = null;
            HashSet<string>? gitAllowed = null;

            if (Directory.Exists(rootPath))
            {
                if (options.ShowGitMarkers || options.GitFilterMode != GitFilterMode.All)
                {
                    gitStatus = _gitService.GetRepoStatus(rootPath);
                    if (gitStatus.IsGitRepo)
                    {
                        rootGitStatuses[rootPath] = gitStatus;
                        if (options.ShowGitMarkers)
                            gitMarkers = _gitService.GetStatusMarkers(rootPath, options.ShowGitIgnored);
                        if (options.GitFilterMode != GitFilterMode.All)
                            gitAllowed = _gitService.GetFilteredFiles(rootPath, options.GitFilterMode, options.GitSinceRef, options.GitLastNCommits);
                    }
                }

                var gitIgnore = new GitIgnoreMatcher();
                if (options.RespectGitIgnore) gitIgnore.LoadRootGitIgnoreAndExclude(rootPath);

                var dirInfo = new DirectoryInfo(rootPath);
                var rootNode = new StructureTreeNode
                {
                    Name = dirInfo.Name.TrimEnd('\\', '/'),
                    FullPath = dirInfo.FullName,
                    RelativePath = ".",
                    RootPath = rootPath,
                    IsDirectory = true
                };

                BuildNodeChildren(
                    rootPath, rootNode, 0, maxDepth, options,
                    excludedDirMatcher, excludedFileMatcher, includeGlobMatcher,
                    gitIgnore, gitMarkers, gitAllowed,
                    allDirNodes, allFileNodes,
                    ref dirCount, ref fileCount, ref deepestLevel, ref skippedLinks, ref skippedGitIgnore, ref accessDenied,
                    cancellationToken);

                // In filtered git modes, prune empty directories that have no matching changed files
                if (gitAllowed is not null)
                {
                    PruneEmptyDirectories(rootNode);
                    RecountTree(rootNode, out int dc, out int fc);
                    // Adjust counts accurately
                    dirCount = dc;
                    fileCount = fc;
                }

                rootNodes.Add(rootNode);
            }
            else
            {
                var fi = new FileInfo(rootPath);
                fileCount++;
                var fNode = new StructureTreeNode
                {
                    Name = fi.Name,
                    FullPath = fi.FullName,
                    RelativePath = fi.Name,
                    RootPath = Path.GetDirectoryName(fi.FullName) ?? rootPath,
                    IsDirectory = false,
                    SizeBytes = fi.Length
                };
                allFileNodes.Add(fNode);
                rootNodes.Add(fNode);
            }
        }

        // PHASE 2: Bounded-parallel file analysis (ONLY when Metrics, Outline, or Insights are ON!)
        if (needContentRead && allFileNodes.Count > 0)
        {
            int done = 0, total = allFileNodes.Count;
            progress?.Report(new ExportProgress(0, $"Analyzing {total} file(s) for metrics/outline...", IsIndeterminate: false));

            await Parallel.ForEachAsync(
                allFileNodes,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.MaxParallelism, 1, 16), CancellationToken = cancellationToken },
                (node, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (EncodingDetector.IsBinaryFile(node.FullPath))
                        {
                            node.IsBinary = true;
                        }
                        else
                        {
                            var (text, _) = EncodingDetector.ReadAllTextSmart(node.FullPath);
                            node.LineCount = CountLines(text);
                            node.EstimatedTokens = estimator.EstimateTokens(text);

                            if (options.AppendInsightsReport)
                            {
                                node.Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
                                var (isNoise, _) = NoiseDetector.Detect(node.FullPath, text);
                                node.IsMinifiedOrGenerated = isNoise;
                            }

                            if (options.OutputMode != StructureOutputMode.Tree)
                            {
                                node.Outline = CodeOutlineExtractor.Extract(
                                    node.FullPath, text,
                                    options.OutlineIncludePrivate,
                                    options.OutlineIncludeDocComments,
                                    options.OutlineMaxMembersPerFile);
                            }
                        }
                    }
                    catch { }

                    int c = Interlocked.Increment(ref done);
                    if (c % 25 == 0 || c == total)
                        progress?.Report(new ExportProgress((int)Math.Round(100.0 * c / total), $"Analyzed {c} / {total} file(s)..."));

                    return ValueTask.CompletedTask;
                });
        }

        // PHASE 3: Bottom-up aggregation (folder totals + git change propagation)
        long totalBytes = 0, totalSourceTokens = 0;
        foreach (var root in rootNodes)
        {
            AggregateNode(root);
            totalBytes += root.IsDirectory ? root.TotalBytes : root.SizeBytes;
            totalSourceTokens += root.IsDirectory ? root.TotalTokens : root.EstimatedTokens;
        }

        // PHASE 4: Render lines (structured into top-level blocks so profile line-limit splitting can split at folder boundaries!)
        var headerLines = new List<string>
        {
            SeparatorBar,
            options.OutputMode == StructureOutputMode.Tree ? "PROJECT STRUCTURE" : "PROJECT STRUCTURE & CODE OUTLINE",
            SeparatorBar,
            string.Empty,
            $"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            string.Empty
        };

        if (options.OutputMode != StructureOutputMode.Tree)
        {
            headerLines.Add("Note: Code outline is an approximate signature extractor, not a full compiler AST parser.");
            headerLines.Add(string.Empty);
        }

        // Top-level splittable blocks (each root header / top-level folder / section)
        var blocks = new List<List<string>>();

        foreach (var root in rootNodes)
        {
            var rootHeader = new List<string> { SeparatorDash };
            var rootTitle = $"ROOT: {root.FullPath}";
            if (rootGitStatuses.TryGetValue(root.FullPath, out var gs) && gs.IsGitRepo)
            {
                rootTitle += $"  [git: {gs.Branch}{(gs.IsDirty ? " *dirty" : " clean")}]";
            }
            rootHeader.Add(rootTitle);
            rootHeader.Add(SeparatorDash);
            rootHeader.Add(string.Empty);

            if (root.IsDirectory)
            {
                rootHeader.Add(FormatNodeLabel(root, options, needMetrics));
                blocks.Add(rootHeader);

                for (int i = 0; i < root.Children.Count; i++)
                {
                    var child = root.Children[i];
                    bool isLast = i == root.Children.Count - 1;
                    var block = new List<string>();
                    RenderNode(child, string.Empty, isLast, options, needMetrics, block);
                    blocks.Add(block);
                }

                blocks.Add([string.Empty, string.Empty]);
            }
            else
            {
                rootHeader.Add(FormatNodeLabel(root, options, needMetrics));
                rootHeader.Add(string.Empty);
                rootHeader.Add(string.Empty);
                blocks.Add(rootHeader);
            }
        }

        // Optional separate Outline section
        if (options.OutputMode == StructureOutputMode.OutlineSeparateSection)
        {
            var outlineBlock = new List<string>
            {
                SeparatorBar,
                "CODE OUTLINE (SIGNATURES ONLY)",
                SeparatorBar,
                string.Empty
            };

            foreach (var f in allFileNodes)
            {
                if (f.IsBinary) continue;
                if (f.Outline is null || !f.Outline.Supported)
                {
                    outlineBlock.Add($"{f.RelativePath}  ({f.Outline?.Note ?? "outline unsupported"})");
                    continue;
                }
                if (f.Outline.Members.Count == 0) continue;

                outlineBlock.Add($"{f.RelativePath}  [{f.Outline.Language}]");
                foreach (var m in f.Outline.Members)
                {
                    var pad = new string(' ', (m.IndentLevel + 1) * 2);
                    var doc = !string.IsNullOrEmpty(m.DocComment) ? $"  // {m.DocComment}" : "";
                    outlineBlock.Add($"{pad}L{m.LineNumber}: {m.Signature}{doc}");
                }
                if (f.Outline.TruncatedCount > 0)
                    outlineBlock.Add($"  ... (+{f.Outline.TruncatedCount} more members)");
                outlineBlock.Add(string.Empty);
            }
            blocks.Add(outlineBlock);
        }

        // Optional Insights report section
        if (options.AppendInsightsReport)
        {
            blocks.Add(BuildInsightsSection(allFileNodes, allDirNodes, options.InsightsLineThreshold));
        }

        // Summary block
        var summaryBlock = new List<string>
        {
            SeparatorBar,
            "SUMMARY",
            SeparatorBar,
            string.Empty,
            $"Roots       : {resolvedPaths.Count}",
            $"Directories : {dirCount}",
            $"Files       : {fileCount}",
            $"Max Depth   : {(maxDepth is null ? "Unlimited" : maxDepth.Value.ToString())}",
            $"Deepest     : {deepestLevel + 1}"
        };

        if (needMetrics)
        {
            summaryBlock.Add($"Total Size  : {StructureTreeNode.FormatSize(totalBytes)}");
            if (options.ShowTokens || options.OutputMode != StructureOutputMode.Tree)
                summaryBlock.Add($"Source Tok  : ~{totalSourceTokens:N0}");
        }

        // Compute output token estimate for Outline tokens-saved reporting
        long totalOutputChars = headerLines.Sum(l => (long)l.Length + 2) + blocks.Sum(b => b.Sum(l => (long)l.Length + 2)) + summaryBlock.Sum(l => (long)l.Length + 2);
        long totalOutputTokens = estimator.EstimateTokensFromBytes(totalOutputChars);
        if (options.OutputMode != StructureOutputMode.Tree && totalSourceTokens > 0)
        {
            long saved = Math.Max(0, totalSourceTokens - totalOutputTokens);
            summaryBlock.Add($"Outline Tok : ~{totalOutputTokens:N0} (saved ~{saved:N0} tokens vs full source)");
        }
        summaryBlock.Add(string.Empty);
        blocks.Add(summaryBlock);

        // Optional Task instructions (honoring profile placement)
        if (!string.IsNullOrWhiteSpace(options.TaskInstructions))
        {
            var taskBlock = new List<string>
            {
                SeparatorBar,
                "TASK / INSTRUCTIONS",
                SeparatorBar,
                string.Empty,
                options.TaskInstructions.Trim(),
                string.Empty
            };
            if (options.InstructionPlacement is InstructionPlacement.StartAndEnd or InstructionPlacement.StartAndEndShort)
                headerLines.AddRange(taskBlock);
            else
                blocks.Add(taskBlock);
        }

        // PHASE 5: Write UTF-8 WITH BOM (splitting into multiple files at folder boundaries if MaxLinesPerOutputFile is exceeded!)
        var createdFiles = new List<string>();
        var previewBuilder = new StringBuilder();
        bool previewTruncated = false;
        var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

        void AppendPreview(string line)
        {
            if (previewTruncated) return;
            if (!writeToDisk || previewBuilder.Length + line.Length + Environment.NewLine.Length <= MaxPreviewChars)
                previewBuilder.AppendLine(line);
            else
            {
                previewTruncated = true;
                previewBuilder.AppendLine("... [Preview truncated — open the output file to view the complete tree]");
            }
        }

        int totalRenderedLines = headerLines.Count + blocks.Sum(b => b.Count);
        bool shouldSplit = writeToDisk && options.MaxLinesPerOutputFile is > 15 && totalRenderedLines > options.MaxLinesPerOutputFile.Value;

        if (!shouldSplit)
        {
            if (writeToDisk)
            {
                var outDir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);
                using var writer = new StreamWriter(outputPath, append: false, utf8Bom);
                foreach (var l in headerLines) { writer.WriteLine(l); AppendPreview(l); }
                foreach (var b in blocks) foreach (var l in b) { writer.WriteLine(l); AppendPreview(l); }
                createdFiles.Add(outputPath);
            }
            else
            {
                foreach (var l in headerLines) AppendPreview(l);
                foreach (var b in blocks) foreach (var l in b) AppendPreview(l);
            }
        }
        else
        {
            int maxLines = options.MaxLinesPerOutputFile!.Value;
            int headerOverhead = options.IncludeFileOfMHeader ? 2 : 0;
            var parts = new List<List<string>>();
            var cur = new List<string>(headerLines);

            foreach (var block in blocks)
            {
                if (cur.Count + block.Count + headerOverhead > maxLines && cur.Count > headerOverhead)
                {
                    parts.Add(cur);
                    cur = [];
                }

                // If a single block itself exceeds maxLines, split it cleanly at line boundaries
                if (block.Count + headerOverhead > maxLines)
                {
                    int idx = 0;
                    int budget = Math.Max(1, maxLines - headerOverhead);
                    while (idx < block.Count)
                    {
                        int take = Math.Min(budget - cur.Count, block.Count - idx);
                        if (take <= 0) { parts.Add(cur); cur = []; take = Math.Min(budget, block.Count - idx); }
                        cur.AddRange(block.GetRange(idx, take));
                        idx += take;
                        if (idx < block.Count) { parts.Add(cur); cur = []; }
                    }
                }
                else
                {
                    cur.AddRange(block);
                }
            }
            if (cur.Count > 0) parts.Add(cur);

            var outDir = Path.GetDirectoryName(outputPath) ?? Environment.CurrentDirectory;
            Directory.CreateDirectory(outDir);
            var baseName = Path.GetFileNameWithoutExtension(outputPath);
            var ext = Path.GetExtension(outputPath);
            if (string.IsNullOrEmpty(ext)) ext = ".txt";

            for (int p = 0; p < parts.Count; p++)
            {
                var partPath = Path.Combine(outDir, $"{baseName}_{p + 1}{ext}");
                using var writer = new StreamWriter(partPath, append: false, utf8Bom);
                if (options.IncludeFileOfMHeader)
                {
                    var hdr = $"=== File {p + 1} of {parts.Count} ===";
                    writer.WriteLine(hdr);
                    writer.WriteLine();
                    if (p == 0) { AppendPreview(hdr); AppendPreview(string.Empty); }
                }
                foreach (var l in parts[p])
                {
                    writer.WriteLine(l);
                    if (p == 0) AppendPreview(l);
                }
                createdFiles.Add(partPath);
            }
            Log(LogLevel.Info, $"Tree exceeded {maxLines} lines; split into {parts.Count} files at folder boundaries.");
        }

        if (writeToDisk)
        {
            progress?.Report(new ExportProgress(100, $"Structure saved: {dirCount} directories, {fileCount} files."));
            Log(LogLevel.Success, $"Structure export completed: {dirCount} dirs, {fileCount} files -> {createdFiles.Count} file(s).");
        }

        return new ExportStructureResult
        {
            Success = true,
            RootCount = resolvedPaths.Count,
            DirectoryCount = dirCount,
            FileCount = fileCount,
            MaxDepth = maxDepth,
            DeepestLevel = deepestLevel + 1,
            SkippedLinks = skippedLinks,
            SkippedGitIgnore = skippedGitIgnore,
            AccessDenied = accessDenied,
            TotalBytes = totalBytes,
            TotalSourceTokens = totalSourceTokens,
            TotalOutputTokens = totalOutputTokens,
            OutputFilePath = createdFiles.FirstOrDefault() ?? outputPath,
            CreatedFiles = createdFiles,
            PreviewText = previewBuilder.ToString(),
            IsPreviewTruncated = previewTruncated,
            RootNodes = rootNodes
        };
    }

    private void BuildNodeChildren(
        string rootDir,
        StructureTreeNode parentNode,
        int level,
        int? maxDepth,
        ExportStructureOptions options,
        GlobMatcher excludedDirMatcher,
        GlobMatcher excludedFileMatcher,
        GlobMatcher includeGlobMatcher,
        GitIgnoreMatcher gitIgnore,
        Dictionary<string, string>? gitMarkers,
        HashSet<string>? gitAllowed,
        List<StructureTreeNode> allDirNodes,
        List<StructureTreeNode> allFileNodes,
        ref int dirCount,
        ref int fileCount,
        ref int deepestLevel,
        ref int skippedLinks,
        ref int skippedGitIgnore,
        ref int accessDenied,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (level > deepestLevel) deepestLevel = level;
        if (options.RespectGitIgnore && level > 0) gitIgnore.LoadDirectoryGitIgnore(parentNode.FullPath);

        List<DirectoryInfo> dirs;
        List<FileInfo> files = [];
        var excludedDirsSummary = new List<(string Name, int Count)>();

        try
        {
            var dirInfo = new DirectoryInfo(EncodingDetector.ToLongPath(parentNode.FullPath));

            dirs = [];
            foreach (var d in dirInfo.EnumerateDirectories().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var cleanSub = StripLongPathPrefix(d.FullName);
                var relSub = Path.GetRelativePath(rootDir, cleanSub).Replace('\\', '/');

                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) { skippedLinks++; continue; }

                bool isExcludedByPattern = excludedDirMatcher.IsMatch(relSub, d.Name);
                bool isIgnoredByGit = options.RespectGitIgnore && gitIgnore.IsIgnored(cleanSub, isDirectory: true);

                if (isExcludedByPattern)
                {
                    if (options.ShowExcludedFoldersSummary)
                    {
                        int count = CountFilesShallowSafe(cleanSub, ct);
                        excludedDirsSummary.Add((d.Name, count));
                    }
                    continue;
                }
                if (isIgnoredByGit && !(options.ShowGitMarkers && options.ShowGitIgnored))
                {
                    skippedGitIgnore++;
                    continue;
                }

                dirs.Add(d);
            }

            if (options.IncludeFiles)
            {
                foreach (var f in dirInfo.EnumerateFiles().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    var cleanFile = StripLongPathPrefix(f.FullName);
                    var relFile = Path.GetRelativePath(rootDir, cleanFile).Replace('\\', '/');

                    if (excludedFileMatcher.IsMatch(relFile, f.Name)) continue;
                    if (includeGlobMatcher.HasPatterns && !includeGlobMatcher.IsMatch(relFile, f.Name)) continue;
                    if ((f.Attributes & FileAttributes.ReparsePoint) != 0) { skippedLinks++; continue; }
                    if (gitAllowed is not null && !gitAllowed.Contains(cleanFile)) continue;

                    bool isIgnored = options.RespectGitIgnore && gitIgnore.IsIgnored(cleanFile, isDirectory: false);
                    if (isIgnored && !(options.ShowGitMarkers && options.ShowGitIgnored))
                    {
                        skippedGitIgnore++;
                        continue;
                    }

                    files.Add(f);
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            accessDenied++;
            parentNode.Children.Add(new StructureTreeNode
            {
                Name = "[ACCESS DENIED]",
                IsAccessDenied = true,
                Parent = parentNode
            });
            return;
        }

        // Add excluded-folder summary placeholder nodes if requested
        foreach (var (name, cnt) in excludedDirsSummary)
        {
            parentNode.Children.Add(new StructureTreeNode
            {
                Name = name,
                IsDirectory = true,
                IsExcludedSummary = true,
                TotalFiles = cnt,
                Parent = parentNode
            });
        }

        foreach (var d in dirs)
        {
            var cleanSub = StripLongPathPrefix(d.FullName);
            var relSub = Path.GetRelativePath(rootDir, cleanSub).Replace('\\', '/');
            dirCount++;

            var subNode = new StructureTreeNode
            {
                Name = d.Name,
                FullPath = cleanSub,
                RelativePath = relSub,
                RootPath = rootDir,
                IsDirectory = true,
                Parent = parentNode
            };
            parentNode.Children.Add(subNode);
            allDirNodes.Add(subNode);

            if (maxDepth is null || (level + 1) < maxDepth.Value)
            {
                BuildNodeChildren(
                    rootDir, subNode, level + 1, maxDepth, options,
                    excludedDirMatcher, excludedFileMatcher, includeGlobMatcher,
                    gitIgnore, gitMarkers, gitAllowed,
                    allDirNodes, allFileNodes,
                    ref dirCount, ref fileCount, ref deepestLevel, ref skippedLinks, ref skippedGitIgnore, ref accessDenied,
                    ct);
            }
        }

        foreach (var f in files)
        {
            var cleanFile = StripLongPathPrefix(f.FullName);
            var relFile = Path.GetRelativePath(rootDir, cleanFile).Replace('\\', '/');
            fileCount++;

            string marker = string.Empty;
            if (gitMarkers is not null && gitMarkers.TryGetValue(cleanFile, out var m))
                marker = m;

            var fNode = new StructureTreeNode
            {
                Name = f.Name,
                FullPath = cleanFile,
                RelativePath = relFile,
                RootPath = rootDir,
                IsDirectory = false,
                SizeBytes = f.Length,
                GitMarker = marker,
                Parent = parentNode
            };
            parentNode.Children.Add(fNode);
            allFileNodes.Add(fNode);
        }
    }

    private static int CountFilesShallowSafe(string dirPath, CancellationToken ct)
    {
        int count = 0;
        try
        {
            var stack = new Stack<string>();
            stack.Push(dirPath);
            while (stack.Count > 0 && count < 10_000)
            {
                ct.ThrowIfCancellationRequested();
                var cur = stack.Pop();
                var di = new DirectoryInfo(EncodingDetector.ToLongPath(cur));
                try
                {
                    count += di.EnumerateFiles().Count();
                    foreach (var sd in di.EnumerateDirectories())
                    {
                        if ((sd.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(StripLongPathPrefix(sd.FullName));
                    }
                }
                catch { }
            }
        }
        catch { }
        return count;
    }

    private static bool PruneEmptyDirectories(StructureTreeNode node)
    {
        if (!node.IsDirectory) return true;
        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            if (!PruneEmptyDirectories(node.Children[i]))
                node.Children.RemoveAt(i);
        }
        return node.Children.Count > 0;
    }

    private static void RecountTree(StructureTreeNode root, out int dirs, out int files)
    {
        int d = 0, f = 0;
        void Walk(StructureTreeNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.IsAccessDenied || c.IsExcludedSummary) continue;
                if (c.IsDirectory) { d++; Walk(c); }
                else f++;
            }
        }
        Walk(root);
        dirs = d;
        files = f;
    }

    private static void AggregateNode(StructureTreeNode node)
    {
        if (!node.IsDirectory || node.IsExcludedSummary || node.IsAccessDenied) return;

        int files = 0;
        long bytes = 0, tokens = 0;
        bool hasGit = false;

        foreach (var child in node.Children)
        {
            if (child.IsAccessDenied || child.IsExcludedSummary) continue;
            if (child.IsDirectory)
            {
                AggregateNode(child);
                files += child.TotalFiles;
                bytes += child.TotalBytes;
                tokens += child.TotalTokens;
                if (child.HasGitChanges) hasGit = true;
            }
            else
            {
                files++;
                bytes += child.SizeBytes;
                tokens += child.EstimatedTokens;
                if (!string.IsNullOrEmpty(child.GitMarker) && child.GitMarker != "[!]")
                    hasGit = true;
            }
        }

        node.TotalFiles = files;
        node.TotalBytes = bytes;
        node.TotalTokens = tokens;
        node.HasGitChanges = hasGit;
        if (hasGit && string.IsNullOrEmpty(node.GitMarker)) node.GitMarker = "[*]";
    }

    private static void RenderNode(
        StructureTreeNode node,
        string prefix,
        bool isLast,
        ExportStructureOptions options,
        bool needMetrics,
        List<string> lines)
    {
        string connector = isLast ? ChLast : ChMid;
        string nextPrefix = prefix + (isLast ? ChBlank : ChPipe);

        if (node.IsAccessDenied)
        {
            lines.Add(prefix + connector + "[ACCESS DENIED]");
            return;
        }

        if (node.IsExcludedSummary)
        {
            lines.Add($"{prefix}{connector}{node.Name}/  (excluded, {node.TotalFiles:N0} files)");
            return;
        }

        // Collapse big folders if enabled
        if (node.IsDirectory && options.CollapseBigFolders && node.TotalFiles > Math.Max(1, options.CollapseFolderThreshold))
        {
            var gitTag = options.ShowGitMarkers && !string.IsNullOrEmpty(node.GitMarker) ? $"{node.GitMarker} " : "";
            lines.Add($"{prefix}{connector}{gitTag}{node.Name}/  \u2026 {node.TotalFiles:N0} files ({StructureTreeNode.FormatSize(node.TotalBytes)})");

            if (options.CollapseShowTop3Largest)
            {
                var top3 = CollectDescendantFiles(node).OrderByDescending(f => f.SizeBytes).Take(3).ToList();
                for (int t = 0; t < top3.Count; t++)
                {
                    var tc = t == top3.Count - 1 ? ChLast : ChMid;
                    lines.Add($"{nextPrefix}{tc}{top3[t].RelativePath}  ({StructureTreeNode.FormatSize(top3[t].SizeBytes)})");
                }
            }
            return;
        }

        lines.Add($"{prefix}{connector}{FormatNodeLabel(node, options, needMetrics)}");

        // Inline Code Outline under file
        if (!node.IsDirectory && options.OutputMode == StructureOutputMode.OutlineInTree && !node.IsBinary && node.Outline is not null)
        {
            if (!node.Outline.Supported && !string.IsNullOrEmpty(node.Outline.Note))
            {
                lines.Add($"{nextPrefix}  ({node.Outline.Note})");
            }
            else
            {
                foreach (var m in node.Outline.Members)
                {
                    var pad = new string(' ', (m.IndentLevel + 1) * 2);
                    var doc = !string.IsNullOrEmpty(m.DocComment) ? $"  // {m.DocComment}" : "";
                    lines.Add($"{nextPrefix}{pad}L{m.LineNumber}: {m.Signature}{doc}");
                }
                if (node.Outline.TruncatedCount > 0)
                    lines.Add($"{nextPrefix}  ... (+{node.Outline.TruncatedCount} more)");
            }
        }

        if (node.IsDirectory)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                RenderNode(node.Children[i], nextPrefix, i == node.Children.Count - 1, options, needMetrics, lines);
            }
        }
    }

    private static string FormatNodeLabel(StructureTreeNode node, ExportStructureOptions options, bool needMetrics)
    {
        var sb = new StringBuilder();
        if (options.ShowGitMarkers && !string.IsNullOrEmpty(node.GitMarker))
            sb.Append(node.GitMarker).Append(' ');

        sb.Append(node.DisplayName);

        bool anyMetricToggle = options.ShowSize || options.ShowLineCount || options.ShowTokens;
        if (anyMetricToggle && needMetrics)
        {
            var parts = new List<string>();
            if (node.IsDirectory)
            {
                parts.Add($"{node.TotalFiles:N0} files");
                if (options.ShowSize) parts.Add(StructureTreeNode.FormatSize(node.TotalBytes));
                if (options.ShowTokens) parts.Add($"~{StructureTreeNode.FormatTokens(node.TotalTokens)} tok");
            }
            else if (node.IsBinary)
            {
                if (options.ShowSize) parts.Add(StructureTreeNode.FormatSize(node.SizeBytes));
            }
            else
            {
                if (options.ShowSize) parts.Add(StructureTreeNode.FormatSize(node.SizeBytes));
                if (options.ShowLineCount) parts.Add($"{node.LineCount:N0} lines");
                if (options.ShowTokens) parts.Add($"~{StructureTreeNode.FormatTokens(node.EstimatedTokens)} tok");
            }

            if (parts.Count > 0)
                sb.Append("  (").Append(string.Join(", ", parts)).Append(')');
        }

        return sb.ToString();
    }

    private static List<string> BuildInsightsSection(
        List<StructureTreeNode> files,
        List<StructureTreeNode> dirs,
        int lineThreshold)
    {
        var lines = new List<string>
        {
            SeparatorBar,
            "INSIGHTS REPORT",
            SeparatorBar,
            string.Empty
        };

        // 1. Largest 10 files
        lines.Add("Top 10 Largest Files:");
        foreach (var f in files.OrderByDescending(x => x.SizeBytes).Take(10))
            lines.Add($"  - {f.RelativePath}  ({StructureTreeNode.FormatSize(f.SizeBytes)}, {f.LineCount:N0} lines)");
        lines.Add(string.Empty);

        // 2. Top 10 folders by tokens
        var topFolders = dirs.Where(d => d.TotalTokens > 0).OrderByDescending(d => d.TotalTokens).Take(10).ToList();
        if (topFolders.Count > 0)
        {
            lines.Add("Top Folders by Estimated Tokens:");
            foreach (var d in topFolders)
                lines.Add($"  - {d.RelativePath}/  (~{d.TotalTokens:N0} tok, {d.TotalFiles:N0} files)");
            lines.Add(string.Empty);
        }

        // 3. Empty folders
        var emptyDirs = dirs.Where(d => d.TotalFiles == 0 && !d.IsExcludedSummary && !d.IsAccessDenied).ToList();
        lines.Add($"Empty Folders ({emptyDirs.Count}):");
        foreach (var d in emptyDirs.Take(20)) lines.Add($"  - {d.RelativePath}/");
        if (emptyDirs.Count > 20) lines.Add($"  ... (+{emptyDirs.Count - 20} more)");
        lines.Add(string.Empty);

        // 4. Duplicate files (same SHA-256)
        var dupGroups = files
            .Where(f => !string.IsNullOrEmpty(f.Sha256))
            .GroupBy(f => f.Sha256)
            .Where(g => g.Count() > 1)
            .ToList();
        lines.Add($"Duplicate Files ({dupGroups.Count} group(s)):");
        foreach (var g in dupGroups.Take(15))
            lines.Add($"  - [{g.Key[..10]}] {string.Join(" == ", g.Select(x => x.RelativePath))}");
        lines.Add(string.Empty);

        // 5. Files over lineThreshold lines
        var longFiles = files.Where(f => f.LineCount > lineThreshold).OrderByDescending(f => f.LineCount).ToList();
        lines.Add($"Files Over {lineThreshold:N0} Lines ({longFiles.Count}):");
        foreach (var f in longFiles.Take(20))
            lines.Add($"  - {f.RelativePath}  ({f.LineCount:N0} lines)");
        lines.Add(string.Empty);

        // 6. Generated / Minified files
        var genFiles = files.Where(f => f.IsMinifiedOrGenerated).ToList();
        lines.Add($"Probable Generated / Minified Files ({genFiles.Count}):");
        foreach (var f in genFiles.Take(20))
            lines.Add($"  - {f.RelativePath}  ({StructureTreeNode.FormatSize(f.SizeBytes)})");
        lines.Add(string.Empty);

        return lines;
    }

    private static List<StructureTreeNode> CollectDescendantFiles(StructureTreeNode folder)
    {
        var list = new List<StructureTreeNode>();
        void Walk(StructureTreeNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.IsAccessDenied || c.IsExcludedSummary) continue;
                if (c.IsDirectory) Walk(c);
                else list.Add(c);
            }
        }
        Walk(folder);
        return list;
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int lines = 1;
        foreach (char c in text) if (c == '\n') lines++;
        return lines;
    }

    private static string StripLongPathPrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + path[8..];
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path[4..];
        return path;
    }
}
