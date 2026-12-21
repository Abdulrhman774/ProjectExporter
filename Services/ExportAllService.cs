using System.IO;
using ProjectExporter.Models;

namespace ProjectExporter.Services;

/// <summary>
/// Combines Export Structure + Export Files in one click ("Export All").
/// Preserves all Target Model Profile settings, tree placement, and task instructions.
/// </summary>
public sealed class ExportAllService
{
    private readonly StructureExporterService _structureExporter = new();
    private readonly FileExporterService _fileExporter = new();

    public async Task<ExportAllResult> ExportAllAsync(
        ExportAllOptions options,
        IProgress<ExportProgress>? progress = null,
        IProgress<LogEntry>? log = null,
        CancellationToken cancellationToken = default)
    {
        var filesOpt = options.FilesOptions;
        var outDir = string.IsNullOrWhiteSpace(filesOpt.OutputDirectory)
            ? Defaults.GetDefaultExportFilesDirectory()
            : filesOpt.OutputDirectory;

        Directory.CreateDirectory(outDir);

        var treeFileName = string.IsNullOrWhiteSpace(options.SeparateTreeFileName)
            ? $"{(string.IsNullOrWhiteSpace(filesOpt.OutputPrefix) ? "Export" : filesOpt.OutputPrefix.Trim())}_Structure.txt"
            : options.SeparateTreeFileName;

        var structureOptions = new ExportStructureOptions
        {
            SourcePaths = filesOpt.SourcePaths,
            MaxDepth = filesOpt.MaxDepth,
            ExcludedDirectories = filesOpt.ExcludedDirectories,
            ExcludedFiles = filesOpt.ExcludedFiles,
            IncludeGlobs = filesOpt.IncludeGlobs,
            RespectGitIgnore = filesOpt.RespectGitIgnore,
            IncludeFiles = options.IncludeFilesInTree,
            OutputFilePath = Path.Combine(outDir, treeFileName)
        };

        // If WriteManifestFile is enabled (or SeparateManifestFile), FileExporterService writes MANIFEST.md with tree + index table
        bool usesManifest = filesOpt.WriteManifestFile || filesOpt.TreeInOutput == TreeInOutputMode.SeparateManifestFile;
        ExportStructureResult structResult = options.TreeInSeparateFile && !usesManifest
            ? await _structureExporter.ExportAsync(structureOptions, progress, log, cancellationToken)
            : await _structureExporter.GenerateTreeTextAsync(structureOptions, progress, log, cancellationToken);

        if (!structResult.Success)
        {
            return new ExportAllResult
            {
                Success = false,
                WarningOrError = structResult.WarningOrError,
                StructureResult = structResult,
                OutputDirectory = outDir
            };
        }

        var effectiveTreePlacement = options.TreeInSeparateFile
            ? StructureTreePlacement.SeparateFile
            : StructureTreePlacement.FirstFile;

        var effectiveFilesOptions = new ExportFilesOptions
        {
            SourcePaths = filesOpt.SourcePaths,
            Extensions = filesOpt.Extensions,
            MaxDepth = filesOpt.MaxDepth,
            ExcludedDirectories = filesOpt.ExcludedDirectories,
            ExcludedFiles = filesOpt.ExcludedFiles,
            IncludeGlobs = filesOpt.IncludeGlobs,
            ActiveExclusionPackIds = filesOpt.ActiveExclusionPackIds,
            ExclusionPackCatalog = filesOpt.ExclusionPackCatalog,
            RespectGitIgnore = filesOpt.RespectGitIgnore,
            MaxFileSizeMb = filesOpt.MaxFileSizeMb,
            SplitMode = filesOpt.SplitMode,
            OutputFileCount = filesOpt.OutputFileCount,
            MaxLinesPerOutputFile = filesOpt.MaxLinesPerOutputFile,
            MaxTokensPerOutputFile = filesOpt.MaxTokensPerOutputFile,
            MaxCharsPerOutputFile = filesOpt.MaxCharsPerOutputFile,
            MaxSizeMbPerOutputFile = filesOpt.MaxSizeMbPerOutputFile,
            MaxFilesPerChat = filesOpt.MaxFilesPerChat,
            MaxTotalKbPerChat = filesOpt.MaxTotalKbPerChat,
            MaxTotalTokensPerChat = filesOpt.MaxTotalTokensPerChat,
            MaxTokensPerFile = filesOpt.MaxTokensPerFile,
            SafetyMarginPercent = filesOpt.SafetyMarginPercent,
            KeepFoldersTogether = filesOpt.KeepFoldersTogether,
            IncludeFileOfMHeader = filesOpt.IncludeFileOfMHeader,
            OutputPrefix = filesOpt.OutputPrefix,
            OutputDirectory = outDir,
            SecretMode = filesOpt.SecretMode,
            Cleanup = filesOpt.Cleanup,
            Format = filesOpt.Format,
            XmlSchema = filesOpt.XmlSchema,
            Metadata = filesOpt.Metadata,
            SortOrder = filesOpt.SortOrder,
            DeduplicateByHash = filesOpt.DeduplicateByHash,
            SkipMinifiedOrGenerated = filesOpt.SkipMinifiedOrGenerated,
            ProfileId = filesOpt.ProfileId,
            ActiveProfile = filesOpt.ActiveProfile,
            ReadingMode = filesOpt.ReadingMode,
            LimitEnforcement = filesOpt.LimitEnforcement,
            DeliveryMode = filesOpt.DeliveryMode,
            RawPackCreateZip = filesOpt.RawPackCreateZip,
            IncludeProfileTagInFilename = filesOpt.IncludeProfileTagInFilename,
            SkipExecutableScripts = filesOpt.SkipExecutableScripts,
            WriteManifestFile = filesOpt.WriteManifestFile,
            RawPackNote = filesOpt.RawPackNote,
            SingleUserMessageTaskStyle = filesOpt.SingleUserMessageTaskStyle,
            TaskAnchorPrefix = filesOpt.TaskAnchorPrefix,
            LeanMarkdownHeaders = filesOpt.LeanMarkdownHeaders,
            TreePlacement = usesManifest ? StructureTreePlacement.SeparateFile : effectiveTreePlacement,
            TreeInOutput = filesOpt.TreeInOutput,
            InstructionPlacement = filesOpt.InstructionPlacement,
            IncludeEndMarker = filesOpt.IncludeEndMarker,
            IncludeTruncationCheckText = filesOpt.IncludeTruncationCheckText,
            OutputLanguage = filesOpt.OutputLanguage,
            TaskInstructions = filesOpt.TaskInstructions,
            ClaudeAskToQuoteFirst = filesOpt.ClaudeAskToQuoteFirst,
            GeminiFinalConstraints = filesOpt.GeminiFinalConstraints,
            WarnOnInstructionFiles = filesOpt.WarnOnInstructionFiles,
            InstructionFileHandling = filesOpt.InstructionFileHandling,
            NoSystemPromptHint = filesOpt.NoSystemPromptHint,
            ChatGptPlan = filesOpt.ChatGptPlan,
            IncludeFilesInTree = options.IncludeFilesInTree,
            GitFilterMode = filesOpt.GitFilterMode,
            GitSinceRef = filesOpt.GitSinceRef,
            GitLastNCommits = filesOpt.GitLastNCommits,
            IncludeGitDiff = filesOpt.IncludeGitDiff,
            GitDiffSeparateFile = filesOpt.GitDiffSeparateFile,
            SkipIfUnchanged = filesOpt.SkipIfUnchanged,
            MaxParallelism = filesOpt.MaxParallelism,
            TokenEstimatorKind = filesOpt.TokenEstimatorKind,
            PreselectedFiles = filesOpt.PreselectedFiles,
            SelectionsByRoot = filesOpt.SelectionsByRoot,
            PrependHeaderText = structResult.PreviewText
        };

        var filesResult = await _fileExporter.ExportAsync(effectiveFilesOptions, progress, log, cancellationToken);

        return new ExportAllResult
        {
            Success = filesResult.Success,
            WarningOrError = filesResult.WarningOrError,
            StructureResult = structResult,
            FilesResult = filesResult,
            OutputDirectory = outDir
        };
    }
}
