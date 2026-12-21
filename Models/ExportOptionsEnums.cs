namespace ProjectExporter.Models;

public enum SplitMode
{
    ByFileCount,
    ByMaxTokens,
    ByMaxSizeMb,
    ByFolder
}

public enum SecretProtectionMode
{
    SkipByNameRedactContent,
    SkipFile,
    RedactContent,
    WarnOnly,
    Off
}

public enum OutputFormat
{
    PlainText,
    Markdown,
    MarkdownXmlHybrid,
    Xml,
    Json
}

public enum XmlSchemaKind
{
    SimpleFileTags,
    ClaudeDocuments,
    GeminiPromptContext
}

public enum LimitEnforcementMode
{
    Strict,
    SoftWarningsOnly
}

public enum StructureTreePlacement
{
    FirstFile,
    SeparateFile,
    None
}

public enum InstructionPlacement
{
    End,
    StartAndEnd,
    StartAndEndShort,
    SeparateFile
}

public enum ChatGptPlan
{
    Free,
    GoPlus,
    ProEnterprise
}

public enum InstructionFileHandling
{
    Warn,
    Exclude,
    SeparateSection
}

public enum TextSizePreset
{
    Small,
    Medium,
    Large,
    ExtraLarge
}

public enum ProfileReadingMode
{
    InlineContext,
    SandboxTool,
    IdeAgent
}

public enum ExportDeliveryMode
{
    BundledFiles,
    RawPack
}

public enum TreeInOutputMode
{
    Full,
    DirectoriesOnlyWithCounts,
    SeparateTreeFile,
    SeparateManifestFile,
    None
}

public enum FileSortOrder
{
    ByPath,
    ByImportance,
    BySizeDescending,
    ByExtension
}

public enum GitFilterMode
{
    All,
    Changed,
    Staged,
    SinceRef,
    LastNCommits
}

public enum TokenEstimatorKind
{
    Heuristic,
    CodeAware
}

public enum UiLanguage
{
    English,
    Arabic
}

public enum DigitStyle
{
    Western,
    ArabicIndic
}

public enum OutputLanguage
{
    English,
    Arabic
}

public sealed class CleanupOptions
{
    public bool RemoveBlankLines { get; set; }
    public bool CollapseBlankLines { get; set; }
    public bool TrimTrailingWhitespace { get; set; }
    public bool StripComments { get; set; }
    public bool NormalizeLineEndings { get; set; }
    public bool ConvertTabsToSpaces { get; set; }
    public int TabSize { get; set; } = 4;

    public bool AnyEnabled =>
        RemoveBlankLines || CollapseBlankLines || TrimTrailingWhitespace ||
        StripComments || NormalizeLineEndings || ConvertTabsToSpaces;
}

public sealed class HeaderMetadataOptions
{
    public bool IncludeSize { get; set; }
    public bool IncludeLines { get; set; }
    public bool IncludeLastModified { get; set; }
    public bool IncludeTokens { get; set; }
    public bool IncludeSha256 { get; set; }
    public bool IncludeLineNumbers { get; set; }
    public bool UseRelativePaths { get; set; }
}
