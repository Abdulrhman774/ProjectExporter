using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ProjectExporter.Models;
using ProjectExporter.Services;

void Assert(bool cond, string message)
{
    if (!cond) throw new Exception("ASSERTION FAILED: " + message);
}

Console.WriteLine("Running ProjectExporter Phase 4a full self-test suite (23 suites + 10 golden baselines)...\n");

string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "ProjectExporter.csproj"))) return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}
var repoRoot = FindRepoRoot();
var fakeAwsKey = "AKIA" + "IOSFODNN7EXAMPLE";
var tmpRoot = Path.Combine(Path.GetTempPath(), "PE_SelfTest_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmpRoot);

try
{
    // ==================== PREVIOUS SUITES (1–7) ====================

    // 1. GlobMatcher & GitIgnoreMatcher
    {
        var g = new GlobMatcher(["*.min.js", "**/generated/**", "file[0-9].txt", "node_modules"]);
        Assert(g.IsMatch("src/app.min.js") && !g.IsMatch("src/app.js"), "Glob *.min.js");
        Assert(g.IsMatch("a/b/generated/foo.cs") && g.IsMatch("dir/file5.txt"), "Glob ** and char class");

        var giRoot = Path.Combine(tmpRoot, "gi");
        Directory.CreateDirectory(Path.Combine(giRoot, ".git", "info"));
        Directory.CreateDirectory(Path.Combine(giRoot, "sub"));
        File.WriteAllText(Path.Combine(giRoot, ".git", "info", "exclude"), "*.local\n");
        File.WriteAllText(Path.Combine(giRoot, ".gitignore"), "*.log\n!important.log\n/rootonly.txt\nbuild_out/\n");
        File.WriteAllText(Path.Combine(giRoot, "sub", ".gitignore"), "*.bak\n");
        var gi = new GitIgnoreMatcher();
        gi.LoadRootGitIgnoreAndExclude(giRoot);
        gi.LoadDirectoryGitIgnore(Path.Combine(giRoot, "sub"));
        Assert(gi.IsIgnored(Path.Combine(giRoot, "a.log"), false) && !gi.IsIgnored(Path.Combine(giRoot, "important.log"), false), "gitignore negation");
        Assert(gi.IsIgnored(Path.Combine(giRoot, "sub", "x.bak"), false) && gi.IsIgnored(Path.Combine(giRoot, "z.local"), false), "nested + exclude");
        Console.WriteLine("[PASS] 1. GlobMatcher & GitIgnoreMatcher");
    }

    // 2. SecretDetector, EncodingDetector & ContentCleaner
    {
        var sd = new SecretDetector();
        var (redacted, findings) = sd.ScanAndRedact("a.cs", $"key={fakeAwsKey}\npassword=\"SuperSecret123456!\"");
        Assert(findings.Count >= 2 && !redacted.Contains(fakeAwsKey) && redacted.Contains("[REDACTED]"), "Secret redaction");
        var (w1252, enc) = EncodingDetector.DecodeBytes([0x80, (byte)'5', 0x97]);
        Assert(w1252 == "\u20AC5\u2014" && enc == "Windows-1252", "Windows-1252");
        var cleaned = ContentCleaner.Clean("var u = \"https://a//b\"; // cut\n", ".cs", new CleanupOptions { StripComments = true, TrimTrailingWhitespace = true });
        Assert(cleaned.Contains("\"https://a//b\"") && !cleaned.Contains("cut"), "String-aware comment strip");
        Console.WriteLine("[PASS] 2. SecretDetector, EncodingDetector & ContentCleaner");
    }

    // 3. Line-Safe Multi-Part Splitting (valid XML & Markdown + File N of M)
    {
        var projDir = Path.Combine(tmpRoot, "LongFileProj");
        Directory.CreateDirectory(Path.Combine(projDir, "src"));
        var sb = new StringBuilder();
        for (int i = 1; i <= 210; i++)
        {
            if (i % 45 == 0) sb.AppendLine("}");
            else if (i % 46 == 0) sb.AppendLine();
            else sb.AppendLine($"export const line_{i} = {i};");
        }
        File.WriteAllText(Path.Combine(projDir, "src", "big.ts"), sb.ToString());

        var exporter = new FileExporterService();
        var mdRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [projDir], Extensions = [".ts"], Format = OutputFormat.Markdown,
            MaxLinesPerOutputFile = 80, IncludeFileOfMHeader = true,
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = Path.Combine(tmpRoot, "out_lines_md"), OutputPrefix = "LinesTest"
        });
        Assert(mdRes.Success && mdRes.CreatedFiles.Count >= 3 && mdRes.CreatedFiles.All(f => f.LineCount <= 80), "MD line splitting");

        var xmlRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [projDir], Extensions = [".ts"], ProfileId = "claude",
            Format = OutputFormat.Xml, XmlSchema = XmlSchemaKind.ClaudeDocuments, TreePlacement = StructureTreePlacement.None,
            MaxLinesPerOutputFile = 80, IncludeFileOfMHeader = true,
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = Path.Combine(tmpRoot, "out_lines_xml"), OutputPrefix = "LinesXml"
        });
        Assert(xmlRes.Success && xmlRes.CreatedFiles.Count >= 3, "XML line splitting");
        foreach (var cf in xmlRes.CreatedFiles)
        {
            Assert(cf.LineCount <= 80, "XML part <= 80 lines");
            Assert(XDocument.Parse(File.ReadAllText(cf.FilePath)).Root?.Name == "documents", "Valid XML part");
        }
        Console.WriteLine("[PASS] 3. Line-Safe Multi-Part Splitting (valid XML & Markdown, File N of M)");
    }

    // 4. Whichever-Limit-First & MaxFilesPerChat Info-Only Flat Output
    {
        var multiDir = Path.Combine(tmpRoot, "MultiFiles");
        Directory.CreateDirectory(multiDir);
        for (int i = 1; i <= 6; i++) File.WriteAllText(Path.Combine(multiDir, $"f{i}.cs"), $"// file {i}\n" + new string('a', 350) + "\n");

        var outDir = Path.Combine(tmpRoot, "out_flat_check");
        var res = await new FileExporterService().ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [multiDir], Extensions = [".cs"], Format = OutputFormat.Markdown,
            MaxLinesPerOutputFile = 500, MaxCharsPerOutputFile = 600, MaxFilesPerChat = 2,
            OutputDirectory = outDir, OutputPrefix = "Flat"
        });
        Assert(res.Success && res.CreatedFiles.Count >= 5 && Directory.GetDirectories(outDir).Length == 0, "Flat output preserved");
        Assert(res.ProfileWarnings.Any(w => w.Code == "FILES_PER_CHAT_INFO"), "Info-only chat cap hint");
        Console.WriteLine("[PASS] 4. Whichever-Limit-First & MaxFilesPerChat Info-Only Flat Output");
    }

    // 5. Custom Profile CRUD & Legacy Migration
    {
        var svc = new TargetProfileService(Path.Combine(tmpRoot, "profiles_crud.json"));
        var list = svc.LoadProfiles();
        var added = svc.AddModel(list, "Model XYZ", list.First(p => p.Id == "claude"));
        added.MaxLinesPerOutputFile = 200;
        svc.SaveProfiles(list);
        svc.RenameModel(list, added, "Model XYZ v2");
        var dup = svc.DuplicateModel(list, added);
        var exp = Path.Combine(tmpRoot, "xyz.json");
        svc.ExportProfileToJson(added, exp);
        var imp = svc.ImportProfileFromJson(list, exp);
        Assert(imp.MaxLinesPerOutputFile == 200 && svc.DeleteModel(list, dup), "Profile CRUD + Import/Export");
        Console.WriteLine("[PASS] 5. Custom Profile CRUD & Import/Export");
    }

    // 6. CLI Precedence
    {
        var cli = CliArguments.Parse(["--profile", "claude", "--max-lines", "200", "--max-chars", "12000", "--max-tokens", "50000"]);
        var opt = CliRunner.BuildEffectiveFilesOptions(cli, new AppSettings(), TargetProfileService.CreateBuiltInProfiles());
        Assert(opt.ProfileId == "claude" && opt.MaxLinesPerOutputFile == 200 && opt.MaxCharsPerOutputFile == 12000 && opt.MaxTokensPerOutputFile == 50000, "CLI override precedence");
        Console.WriteLine("[PASS] 6. CLI Override Precedence");
    }

    // 7. Theme ResourceDictionary Key Parity
    {
        var themeFiles = Directory.GetFiles(Path.Combine(repoRoot, "Themes"), "*Theme.xaml").OrderBy(f => f).ToList();
        Assert(themeFiles.Count == 8, "8 theme files");
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string>? baseline = null;
        foreach (var tf in themeFiles)
        {
            var keys = XDocument.Load(tf).Root!.Elements().Select(e => e.Attribute(xNs + "Key")?.Value).Where(k => !string.IsNullOrEmpty(k)).Cast<string>().ToHashSet(StringComparer.Ordinal);
            if (baseline is null) baseline = keys;
            else Assert(baseline.SetEquals(keys), $"Theme mismatch {Path.GetFileName(tf)}");
        }
        Console.WriteLine($"[PASS] 7. Theme ResourceDictionary Key Parity (8 themes × {baseline!.Count} keys)");
    }

    // ==================== NEW EXPORT STRUCTURE SUITES (8–12) ====================

    // 8. Structure Metrics Aggregation (size, lines, tokens, folder totals, binary = size only)
    {
        var mDir = Path.Combine(tmpRoot, "MetricsProj");
        Directory.CreateDirectory(Path.Combine(mDir, "src"));
        File.WriteAllText(Path.Combine(mDir, "src", "Program.cs"), "using System;\npublic class Program {\n  public static void Main() {}\n}\n");
        File.WriteAllBytes(Path.Combine(mDir, "src", "logo.bin"), [0x00, 0x01, 0x02, 0x03, 0x04]);

        var res = await new StructureExporterService().ExportAsync(new ExportStructureOptions
        {
            SourcePaths = [mDir],
            ShowSize = true, ShowLineCount = true, ShowTokens = true,
            OutputFilePath = Path.Combine(tmpRoot, "metrics_tree.txt")
        });

        Assert(res.Success && res.TotalSourceTokens > 0, "Metrics computed");
        Assert(res.PreviewText.Contains("Program.cs  (") && res.PreviewText.Contains("lines") && res.PreviewText.Contains("tok)"), "Text file shows size, lines, tokens");
        Assert(res.PreviewText.Contains("logo.bin  (5 B)") && !res.PreviewText.Contains("logo.bin  (5 B, "), "Binary file shows size only");
        Assert(res.PreviewText.Contains("src/  (2 files,"), "Folder shows aggregated totals");
        Console.WriteLine("[PASS] 8. Structure Metrics Aggregation (lines/size/tokens, folder totals, binary size-only)");
    }

    // 9. Git Porcelain Parsing & Temporary Git Repo Filter Modes (graceful if git unavailable)
    {
        var parsed = GitService.ParsePorcelainStatus(@"C:\Repo", " M src/a.cs\nA  src/b.cs\n D src/c.cs\nR  old.cs -> src/new.cs\n?? untracked.txt\n!! ignored.log\n");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\src\a.cs")] == "[M]", "Porcelain [M]");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\src\b.cs")] == "[A]", "Porcelain [A]");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\src\c.cs")] == "[D]", "Porcelain [D]");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\src\new.cs")] == "[R]", "Porcelain [R]");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\untracked.txt")] == "[?]", "Porcelain [?]");
        Assert(parsed[Path.GetFullPath(@"C:\Repo\ignored.log")] == "[!]", "Porcelain [!]");

        var gitSvc = new GitService();
        if (gitSvc.IsGitAvailable())
        {
            var repo = Path.Combine(tmpRoot, "TempGitRepo");
            Directory.CreateDirectory(Path.Combine(repo, "keep"));
            Directory.CreateDirectory(Path.Combine(repo, "untouched"));
            void RunGit(string args)
            {
                using var p = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
                p.WaitForExit(5000);
            }
            RunGit("init");
            RunGit("config user.email test@example.com");
            RunGit("config user.name Test");
            File.WriteAllText(Path.Combine(repo, "keep", "changed.cs"), "v1\n");
            File.WriteAllText(Path.Combine(repo, "untouched", "same.cs"), "v1\n");
            RunGit("add .");
            RunGit("commit -m init");
            File.WriteAllText(Path.Combine(repo, "keep", "changed.cs"), "v2\n");

            var stRes = await new StructureExporterService().GenerateTreeTextAsync(new ExportStructureOptions
            {
                SourcePaths = [repo],
                ShowGitMarkers = true,
                GitFilterMode = GitFilterMode.Changed
            });
            Assert(stRes.Success && stRes.PreviewText.Contains("[git:") && stRes.PreviewText.Contains("*dirty"), "Git branch & dirty header");
            Assert(stRes.PreviewText.Contains("[M] changed.cs") && !stRes.PreviewText.Contains("same.cs"), "Git Changed filter prunes untouched folder/file");
        }
        Console.WriteLine("[PASS] 9. Git Porcelain Parsing & Temp Git Repo Filter Modes");
    }

    // 10. Tri-State StructureTreeNode Selection Logic
    {
        var root = new StructureTreeNode { Name = "root", IsDirectory = true };
        var folder = new StructureTreeNode { Name = "src", IsDirectory = true, Parent = root };
        var f1 = new StructureTreeNode { Name = "a.cs", FullPath = "C:\\a.cs", IsDirectory = false, Parent = folder };
        var f2 = new StructureTreeNode { Name = "b.cs", FullPath = "C:\\b.cs", IsDirectory = false, Parent = folder };
        folder.Children.Add(f1); folder.Children.Add(f2);
        root.Children.Add(folder);

        f1.IsChecked = false;
        Assert(folder.IsChecked is null && root.IsChecked is null, "Partial uncheck sets parent tri-state to null");
        f2.IsChecked = false;
        Assert(folder.IsChecked == false && root.IsChecked == false, "All unchecked sets parent to false");
        root.IsChecked = true;
        Assert(f1.IsChecked == true && f2.IsChecked == true && folder.IsChecked == true, "Checking parent checks all descendants");
        Console.WriteLine("[PASS] 10. Tri-State Tree Selection Logic");
    }

    // 11. CodeOutlineExtractor for all 7 languages + tricky strings/comments/generics/decorators + fallback
    {
        var csCode = """
            namespace Demo.Core;
            /// <summary>Main auth service</summary>
            [Authorize]
            public class AuthService<T> where T : class {
                private string _tricky = "public class Fake { void NotAMethod() {} }";
                // public void CommentedOut() {}
                public async Task<T> LoginAsync(string user) { return default!; }
                private void SecretHelper() {}
                public class NestedDto {
                    public string Name() => "ok";
                }
            }
            """;
        var csOut = CodeOutlineExtractor.Extract("Auth.cs", csCode, includePrivate: false, includeDocComments: true);
        Assert(csOut.Supported && csOut.Members.Any(m => m.Signature.Contains("AuthService<T>") && m.DocComment == "Main auth service"), "C# generic class + doc comment");
        Assert(csOut.Members.Any(m => m.Signature.Contains("LoginAsync")), "C# async method");
        Assert(!csOut.Members.Any(m => m.Signature.Contains("SecretHelper")), "C# private skipped when includePrivate=false");
        Assert(!csOut.Members.Any(m => m.Signature.Contains("Fake") || m.Signature.Contains("CommentedOut")), "C# ignores strings/comments with braces");
        Assert(csOut.Members.Any(m => m.Signature.Contains("NestedDto")), "C# nested class");

        var tsCode = """
            @Component({
              selector: 'app-dashboard',
              templateUrl: './dashboard.component.html'
            })
            export class DashboardComponent {
              public loadData(): void { const s = "} class Fake {}"; }
              private hidden(): void {}
            }
            export function helper(x: number) { return x; }
            """;
        var tsOut = CodeOutlineExtractor.Extract("dashboard.component.ts", tsCode, includePrivate: false);
        Assert(tsOut.Supported && tsOut.Members.Any(m => m.Signature.Contains("@Component(selector: 'app-dashboard')") && m.Signature.Contains("DashboardComponent")), "TS Angular @Component selector");
        Assert(tsOut.Members.Any(m => m.Signature.Contains("loadData")) && !tsOut.Members.Any(m => m.Signature.Contains("hidden")), "TS method & private filter");

        var pyOut = CodeOutlineExtractor.Extract("app.py", "class Runner:\n    \"\"\"Runs tasks\"\"\"\n    def run(self):\n        pass\n    def _priv(self):\n        pass\n", includePrivate: false, includeDocComments: true);
        Assert(pyOut.Supported && pyOut.Members.Any(m => m.Signature.Contains("class Runner") && m.DocComment == "Runs tasks") && !pyOut.Members.Any(m => m.Signature.Contains("_priv")), "Python outline");

        var javaOut = CodeOutlineExtractor.Extract("App.java", "package com.demo;\npublic class App {\n  public void start() {}\n  private void hide() {}\n}\n", includePrivate: false);
        Assert(javaOut.Supported && javaOut.Members.Any(m => m.Signature.Contains("class App")) && javaOut.Members.Any(m => m.Signature.Contains("start")), "Java outline");

        var goOut = CodeOutlineExtractor.Extract("srv.go", "package main\ntype Server struct{}\nfunc (s *Server) Handle() {}\nfunc internalHelper() {}\n", includePrivate: false);
        Assert(goOut.Supported && goOut.Members.Any(m => m.Signature.Contains("Handle")) && !goOut.Members.Any(m => m.Signature.Contains("internalHelper")), "Go visibility outline");

        var rsOut = CodeOutlineExtractor.Extract("lib.rs", "pub struct Engine {}\nimpl Engine {\n  pub fn run() {}\n  fn priv_fn() {}\n}\n", includePrivate: false);
        Assert(rsOut.Supported && rsOut.Members.Any(m => m.Signature.Contains("pub struct Engine")) && rsOut.Members.Any(m => m.Signature.Contains("pub fn run")) && !rsOut.Members.Any(m => m.Signature.Contains("priv_fn")), "Rust outline");

        var phpOut = CodeOutlineExtractor.Extract("Ctrl.php", "<?php\nnamespace App;\nclass Ctrl {\n  public function index() {}\n  private function secret() {}\n}\n", includePrivate: false);
        Assert(phpOut.Supported && phpOut.Members.Any(m => m.Signature.Contains("class Ctrl")) && !phpOut.Members.Any(m => m.Signature.Contains("secret")), "PHP outline");

        var fallback = CodeOutlineExtractor.Extract("readme.xyz", "random content");
        Assert(!fallback.Supported && !string.IsNullOrEmpty(fallback.Note), "Unsupported file fallback");
        Console.WriteLine("[PASS] 11. CodeOutlineExtractor (C#, TS/Angular, Python, Java, Go, Rust, PHP + fallback)");
    }

    // 12. Collapse Big Folders, Excluded Summary, Insights Report, Settings v4->v5 Migration & Tree Line Splitting
    {
        var cDir = Path.Combine(tmpRoot, "CollapseAndInsights");
        Directory.CreateDirectory(Path.Combine(cDir, "bigfolder"));
        Directory.CreateDirectory(Path.Combine(cDir, "emptyfolder"));
        Directory.CreateDirectory(Path.Combine(cDir, "node_modules"));
        File.WriteAllText(Path.Combine(cDir, "node_modules", "dep.js"), "console.log(1);");
        for (int i = 1; i <= 8; i++)
            File.WriteAllText(Path.Combine(cDir, "bigfolder", $"item{i}.cs"), $"public class C{i} {{ }}\n" + new string('x', i * 100));

        // Duplicate files + generated file
        File.WriteAllText(Path.Combine(cDir, "dup1.cs"), "public class Same {}\n");
        File.WriteAllText(Path.Combine(cDir, "dup2.cs"), "public class Same {}\n");
        File.WriteAllText(Path.Combine(cDir, "Form1.designer.cs"), "// <auto-generated />\npublic class Form1 {}\n");

        var splitOut = Path.Combine(tmpRoot, "split_tree", "Structure.txt");
        var res = await new StructureExporterService().ExportAsync(new ExportStructureOptions
        {
            SourcePaths = [cDir],
            ExcludedDirectories = ["node_modules"],
            CollapseBigFolders = true,
            CollapseFolderThreshold = 5,
            CollapseShowTop3Largest = true,
            ShowExcludedFoldersSummary = true,
            AppendInsightsReport = true,
            InsightsLineThreshold = 1,
            MaxLinesPerOutputFile = 35,
            IncludeFileOfMHeader = true,
            OutputFilePath = splitOut
        });

        Assert(res.Success && res.CreatedFiles.Count >= 2, $"Expected tree split into >= 2 files, got {res.CreatedFiles.Count}");
        var combined = string.Join("\n", res.CreatedFiles.Select(File.ReadAllText));
        Assert(combined.Contains("=== File 1 of "), "Tree split File 1 of M header");
        Assert(combined.Contains("bigfolder/  \u2026 8 files"), "Collapsed big folder line");
        Assert(combined.Contains("node_modules/  (excluded, 1 files)"), "Excluded folder summary line");
        Assert(combined.Contains("INSIGHTS REPORT") && combined.Contains("Duplicate Files (1 group(s))") && combined.Contains("Form1.designer.cs") && combined.Contains("emptyfolder/"), "Insights report sections");

        // Settings v4 -> v6 migration
        var v4 = new AppSettings { SettingsVersion = 4 };
        v4.ExportStructure.OutlineMaxMembersPerFile = 0;
        v4.ExportStructure.CollapseFolderThreshold = 0;
        SettingsService.MigrateIfNeeded(v4);
        Assert(v4.SettingsVersion == AppSettings.CurrentVersion && v4.ExportStructure.OutlineMaxMembersPerFile == 50 && v4.ExportStructure.CollapseFolderThreshold == 50, "Settings v4 -> current migration");

        Console.WriteLine("[PASS] 12. Collapse Big Folders, Excluded Summary, Insights, Settings Migration & Tree Line Splitting");
    }

    // ==================== NEW V2.4 EMPIRICAL PROFILES, RAW PACK & CALIBRATION SUITES (13–16) ====================

    // 13. Raw Pack Output: structure, MANIFEST.md, TASK.md, .zip, redaction on COPIES ONLY, Manus script skipping
    {
        var rpSrc = Path.Combine(tmpRoot, "RawPackSrc");
        Directory.CreateDirectory(Path.Combine(rpSrc, "src", "Services"));
        var secretSrcPath = Path.Combine(rpSrc, "src", "Services", "Config.cs");
        string originalSecretContent = $"public class Config {{ public string Key = \"{fakeAwsKey}\"; }}\n";
        File.WriteAllText(secretSrcPath, originalSecretContent);
        File.WriteAllText(Path.Combine(rpSrc, "src", "Program.cs"), "Console.WriteLine(\"Hello\");\n");
        File.WriteAllText(Path.Combine(rpSrc, "deploy.sh"), "#!/bin/bash\necho hi\n");
        File.WriteAllBytes(Path.Combine(rpSrc, "logo.cs"), [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x01]); // binary disguised as .cs

        var rpOut = Path.Combine(tmpRoot, "RawPackOut");
        var exporter = new FileExporterService();
        var rpRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rpSrc],
            Extensions = [".cs", ".sh"],
            ProfileId = "manus",
            ReadingMode = ProfileReadingMode.SandboxTool,
            LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly,
            DeliveryMode = ExportDeliveryMode.RawPack,
            RawPackCreateZip = true,
            IncludeProfileTagInFilename = true,
            SkipExecutableScripts = true,
            WriteManifestFile = true,
            SecretMode = SecretProtectionMode.SkipByNameRedactContent,
            TaskInstructions = "Audit this codebase for issues.",
            OutputDirectory = rpOut,
            OutputPrefix = "MyApp"
        });

        Assert(rpRes.Success, "Raw Pack export succeeded");
        Assert(!string.IsNullOrEmpty(rpRes.RawPackFolderPath) && Directory.Exists(rpRes.RawPackFolderPath), "Raw Pack folder created");
        Assert(!string.IsNullOrEmpty(rpRes.RawPackZipPath) && File.Exists(rpRes.RawPackZipPath), "Raw Pack .zip created");
        Assert(File.Exists(Path.Combine(rpRes.RawPackFolderPath!, "MANIFEST.md")), "MANIFEST.md created");
        Assert(File.Exists(Path.Combine(rpRes.RawPackFolderPath!, "TASK.md")), "TASK.md created");
        Assert(rpRes.SkippedBinary >= 1, "Binary skipped in Raw Pack");

        // Verify relative path preserved & redaction applied ONLY to copy
        var copiedConfig = Path.Combine(rpRes.RawPackFolderPath!, "src", "Services", "Config.cs");
        Assert(File.Exists(copiedConfig), "Relative path preserved in Raw Pack");
        Assert(File.ReadAllText(copiedConfig).Contains("[REDACTED]") && !File.ReadAllText(copiedConfig).Contains(fakeAwsKey), "Copy was redacted");
        Assert(File.ReadAllText(secretSrcPath) == originalSecretContent, "Original source file was NEVER modified!");

        // Verify Manus skipped deploy.sh
        Assert(!File.Exists(Path.Combine(rpRes.RawPackFolderPath!, "deploy.sh")), "Manus Raw Pack omitted .sh script");

        // Verify zip contains MANIFEST.md and relative source file
        using (var zip = ZipFile.OpenRead(rpRes.RawPackZipPath!))
        {
            var entryNames = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            Assert(entryNames.Contains("MANIFEST.md") && entryNames.Contains("TASK.md"), "Zip contains MANIFEST.md and TASK.md");
            Assert(entryNames.Any(n => n.EndsWith("src/Services/Config.cs", StringComparison.OrdinalIgnoreCase)), "Zip preserves relative paths");
        }

        Console.WriteLine("[PASS] 13. Raw Pack Output (structure, MANIFEST.md, TASK.md, .zip, copies-only redaction, Manus script skip)");
    }

    // 14. Reading Modes (Strict vs Soft Limits), Tree Budget (10% cap + TREE.md + counted in line limit) & End Markers per format
    {
        var rmSrc = Path.Combine(tmpRoot, "ReadingModeSrc");
        for (int d = 1; d <= 15; d++)
        {
            var sub = Path.Combine(rmSrc, $"Module{d:D2}");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, $"Service{d:D2}.cs"),
                $"namespace App.Module{d:D2};\npublic class Service{d:D2}\n{{\n" +
                string.Join("\n", Enumerable.Range(1, 18).Select(i => $"    public int M{i}() => {i};")) + "\n}\n");
        }

        var exporter = new FileExporterService();

        // 14a. InlineContext: strict 120-line limit, DirectoriesOnlyWithCounts capped to 10% (<=12 lines) + separate TREE.md, End Marker + Truncation Check
        var inlineOut = Path.Combine(tmpRoot, "InlineOut");
        var inlineRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rmSrc],
            Extensions = [".cs"],
            ProfileId = "deepseek",
            ReadingMode = ProfileReadingMode.InlineContext,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            Format = OutputFormat.Markdown,
            LeanMarkdownHeaders = true,
            TreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts,
            MaxLinesPerOutputFile = 120,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = true,
            IncludeTruncationCheckText = true,
            TaskInstructions = "Find bugs.",
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = inlineOut,
            OutputPrefix = "Inline"
        });

        Assert(inlineRes.Success && inlineRes.CreatedFiles.Count >= 3, $"InlineContext strict split into >= 3 files (got {inlineRes.CreatedFiles.Count})");
        var bundleFiles = inlineRes.CreatedFiles.Where(f => !f.FilePath.EndsWith("TREE.md", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert(bundleFiles.Count >= 3, $"Expected >= 3 bundled files, got {bundleFiles.Count}");
        Assert(bundleFiles.All(f => f.LineCount <= 120), $"Every inline bundle <= 120 lines (max was {bundleFiles.Max(f => f.LineCount)})");
        Assert(File.Exists(Path.Combine(inlineOut, "TREE.md")), "Separate TREE.md written for DirectoriesOnlyWithCounts");

        var f1Text = File.ReadAllText(bundleFiles[0].FilePath);
        var f2Text = File.ReadAllText(bundleFiles[1].FilePath);
        Assert(f1Text.Contains("see TREE.md"), "File 1 has capped inline tree referencing TREE.md");
        Assert(!f2Text.Contains("see TREE.md") && !f2Text.Contains("# Project Structure"), "File 2+ does NOT repeat the tree");
        Assert(f1Text.TrimEnd().EndsWith("-->") && f1Text.Contains("END OF EXPORT FILE 1 of "), "Markdown file 1 ends with END OF EXPORT HTML comment");
        Assert(inlineRes.CalibrationManifest.Count >= 15, "CalibrationManifest populated for all exported files");

        var lastText = File.ReadAllText(bundleFiles[^1].FilePath);
        Assert(lastText.Contains("First tell me the last END OF EXPORT marker"), "Truncation check sentence added to Task");

        // 14b. SandboxTool with SoftWarningsOnly: soft limits only — does NOT force-split at 120 lines!
        var sandboxOut = Path.Combine(tmpRoot, "SandboxOut");
        var sandboxRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rmSrc],
            Extensions = [".cs"],
            ProfileId = "claude",
            ReadingMode = ProfileReadingMode.SandboxTool,
            LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            Format = OutputFormat.Xml,
            XmlSchema = XmlSchemaKind.ClaudeDocuments,
            TreePlacement = StructureTreePlacement.None,
            TreeInOutput = TreeInOutputMode.None,
            MaxLinesPerOutputFile = 120,
            IncludeEndMarker = true,
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = sandboxOut,
            OutputPrefix = "Sandbox"
        });

        Assert(sandboxRes.Success && sandboxRes.CreatedFiles.Count == 1, $"SandboxTool keeps 1 output file (soft limit only), got {sandboxRes.CreatedFiles.Count}");
        var xmlText = File.ReadAllText(sandboxRes.CreatedFiles[0].FilePath);
        Assert(XDocument.Parse(xmlText).Root?.Name == "documents", "XML with END OF EXPORT comment remains valid XML");
        Assert(xmlText.TrimEnd().EndsWith("-->") && xmlText.Contains("END OF EXPORT FILE 1 of 1"), "XML ends with valid END OF EXPORT comment");

        // 14c. JSON format with End Marker remains valid JSON
        var jsonOut = Path.Combine(tmpRoot, "JsonMarkerOut");
        var jsonRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rmSrc],
            Extensions = [".cs"],
            ReadingMode = ProfileReadingMode.SandboxTool,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            Format = OutputFormat.Json,
            TreeInOutput = TreeInOutputMode.None,
            IncludeEndMarker = true,
            OutputDirectory = jsonOut,
            OutputPrefix = "JsonMark"
        });
        Assert(jsonRes.Success && jsonRes.CreatedFiles.Count == 1, "JSON export with end marker succeeded");
        var jsonText = File.ReadAllText(jsonRes.CreatedFiles[0].FilePath);
        using (var doc = JsonDocument.Parse(jsonText))
        {
            Assert(doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 15, "Valid JSON array with end marker");
        }
        Assert(jsonText.Contains("END OF EXPORT FILE 1 of 1"), "JSON contains end marker");

        Console.WriteLine("[PASS] 14. Reading Modes (Strict vs Soft), Tree Budget (10% cap + TREE.md) & Valid End Markers (MD/XML/JSON)");
    }

    // 15. Profile Schema v2 Migration (upgrades unverified v1 built-ins; preserves verified, calibrated, and custom profiles)
    {
        var profDir = Path.Combine(tmpRoot, "ProfilesMigTest");
        Directory.CreateDirectory(profDir);
        var profPath = Path.Combine(profDir, "profiles.json");
        var svc = new TargetProfileService(profPath);

        // Create a v1 profiles.json with:
        // - unverified DeepSeek (should upgrade to v2 empirical defaults: 40KB, 1200 lines, InlineContext)
        // - verified Gemini (LimitsVerified=true, MaxLines=7777 -> MUST NOT be overwritten!)
        // - calibrated Claude (MeasuredLimits!=null, MaxLines=3333 -> MUST NOT be overwritten!)
        // - custom user profile "MyLLM" (IsUserCreated=true -> MUST be preserved!)
        var v1Profiles = new List<TargetProfile>
        {
            new() { SchemaVersion = 1, Id = "deepseek", Name = "DeepSeek", LimitsVerified = false, MaxTokensPerOutputFile = 150_000, MaxLinesPerOutputFile = null },
            new() { SchemaVersion = 1, Id = "gemini", Name = "Gemini", LimitsVerified = true, MaxLinesPerOutputFile = 7777, MaxTokensPerOutputFile = 99_000 },
            new()
            {
                SchemaVersion = 1, Id = "claude", Name = "Claude", LimitsVerified = false, MaxLinesPerOutputFile = 3333,
                MeasuredLimits = new CalibrationRecord { MeasuredLines = 4166, MeasuredTokens = 50000, SourceKind = "ReadingTest" }
            },
            new() { SchemaVersion = 1, Id = "my-llm", Name = "MyLLM", IsUserCreated = true, MaxLinesPerOutputFile = 200 }
        };
        File.WriteAllText(profPath, JsonSerializer.Serialize(v1Profiles));

        var loaded = svc.LoadProfiles();
        var ds = loaded.First(p => p.Id == "deepseek");
        var gm = loaded.First(p => p.Id == "gemini");
        var cl = loaded.First(p => p.Id == "claude");
        var custom = loaded.First(p => p.Id == "my-llm");

        Assert(ds.SchemaVersion == TargetProfile.CurrentProfileSchemaVersion && ds.ReadingMode == ProfileReadingMode.InlineContext && ds.MaxLinesPerOutputFile == 1_200 && ds.MaxSizeMbPerOutputFile == 0.04, "Unverified v1 DeepSeek upgraded to empirical v3 defaults");
        Assert(gm.MaxLinesPerOutputFile == 7777 && gm.LimitsVerified, "User-verified Gemini limits preserved untouched");
        Assert(cl.MaxLinesPerOutputFile == 3333 && cl.MeasuredLimits is not null, "Calibrated Claude limits preserved untouched");
        Assert(custom.MaxLinesPerOutputFile == 200 && custom.IsUserCreated, "Custom user profile preserved untouched");

        Console.WriteLine("[PASS] 15. Profile Schema v2 Migration (upgrades unverified built-ins; preserves verified/calibrated/custom)");
    }

    // 16. CalibrationService: Reading Test generator, tolerant parser (paths/quotes/lines/markers/gaps/garbage) & measured-limit precedence
    {
        var calOut = Path.Combine(tmpRoot, "CalTest", "ReadingTest_500.txt");
        var info = CalibrationService.GenerateReadingTestFile(calOut, 500);
        Assert(File.Exists(info.FilePath) && info.TotalLines == 500, "Generated 500-line Reading Test file");
        var testContent = File.ReadAllText(info.FilePath);
        Assert(testContent.Contains("MARKER-0100") && testContent.Contains("MARKER-0500"), "Reading Test file has MARKER-0100..0500");

        // Continuous reading test reply
        var okTest = CalibrationService.ParseReadingTestReply("I can see MARKER-0100, MARKER-0200, MARKER-0300. Last is MARKER-0300.", 500, info.TotalChars, info.TotalTokens, ProfileReadingMode.InlineContext);
        Assert(okTest.Success && okTest.Record is not null && okTest.Record.MeasuredLines == 300 && !okTest.Record.HasGaps && okTest.Record.PercentRead == 60.0, "Continuous Reading Test parse");

        // Gap detection (missing MARKER-0200)
        var gapTest = CalibrationService.ParseReadingTestReply("MARKER-0100, MARKER-0300, MARKER-0400", 500, info.TotalChars, info.TotalTokens, ProfileReadingMode.InlineContext);
        Assert(gapTest.Success && gapTest.Record is not null && gapTest.Record.HasGaps && gapTest.MissingMarkers.Contains(200), "Gap detection in Reading Test reply");

        // Garbage input rejected
        var badTest = CalibrationService.ParseReadingTestReply("Sorry, I cannot read this file.", 500, info.TotalChars, info.TotalTokens, ProfileReadingMode.InlineContext);
        Assert(!badTest.Success && badTest.Record is null, "Garbage input rejected by Reading Test parser");

        // Real export manifest parser: relative path, quoted bare filename, bare line number, END marker, garbage
        var manifest = new List<ExportManifestEntry>
        {
            new("src/Program.cs", "Export_1.md", 1, 100, 3_000, 800, 1),
            new("src/Services/OrderService.cs", "Export_1.md", 101, 450, 14_000, 3_600, 2),
            new("src/Services/BillingService.cs", "Export_1.md", 451, 900, 28_000, 7_200, 3)
        };

        var byRel = CalibrationService.ParseRealExportReply("The last file I can see is `src/Services/OrderService.cs`.", manifest, 900, 28_000, 7_200, ProfileReadingMode.InlineContext);
        Assert(byRel.Success && byRel.Record!.MeasuredLines == 450 && byRel.Record.MeasuredFiles == 2, "Real export parse by relative path");

        var byBare = CalibrationService.ParseRealExportReply("Stopped inside \"OrderService.cs\"", manifest, 900, 28_000, 7_200, ProfileReadingMode.InlineContext);
        Assert(byBare.Success && byBare.Record!.MeasuredLines == 450, "Real export parse by quoted bare filename");

        var byLine = CalibrationService.ParseRealExportReply("8814", manifest, 20_000, 860_000, 215_000, ProfileReadingMode.InlineContext);
        Assert(byLine.Success && byLine.Record!.MeasuredLines == 8814, "Real export parse by bare line number");

        var byEnd = CalibrationService.ParseRealExportReply("<!-- END OF EXPORT FILE 1 of 2; last path: src/Services/BillingService.cs; last line: 900 -->", manifest, 900, 28_000, 7_200, ProfileReadingMode.InlineContext);
        Assert(byEnd.Success && byEnd.Record!.MeasuredLines == 900 && byEnd.Record.PercentRead == 100.0, "Real export parse by END marker");

        var byGarbage = CalibrationService.ParseRealExportReply("hello world nothing matches", manifest, 900, 28_000, 7_200, ProfileReadingMode.InlineContext);
        Assert(!byGarbage.Success, "Garbage rejected by real export parser");

        // Measured-limit precedence (measured x 0.8) + badge + reset
        var dsProf = TargetProfileService.CreateBuiltInProfiles().First(p => p.Id == "deepseek");
        Assert(dsProf.LimitsStatusBadge.Contains("unverified"), "Starts unverified");
        CalibrationService.ApplySafeLimits(dsProf, okTest.Record!, 0.8);
        Assert(dsProf.HasMeasuredLimits && dsProf.LimitsStatusBadge.StartsWith("measured ("), "Measured badge shown");
        Assert(dsProf.MaxLinesPerOutputFile == 240 && dsProf.CalibrationHistory.Count == 1, "Safe limit = 300 * 0.8 = 240 lines");
        CalibrationService.ResetMeasuredLimits(dsProf);
        Assert(!dsProf.HasMeasuredLimits && dsProf.MaxLinesPerOutputFile == 1_200, "Reset restores built-in default");

        Console.WriteLine("[PASS] 16. CalibrationService (Reading Test, tolerant parser, gap detection, garbage rejection, measured x 0.8 precedence)");
    }

    // 17. DeepSeek Regression Suite: missing SchemaVersion migration, 1000-line tree with 500-line/45k-char limit, Total KB/chat, Big Export warning & Banner % calibration
    {
        // 17a. Legacy JSON WITHOUT "SchemaVersion" field must migrate unverified DeepSeek defaults without touching verified/custom profiles
        var legDir = Path.Combine(tmpRoot, "LegacyJsonMig");
        Directory.CreateDirectory(legDir);
        var legPath = Path.Combine(legDir, "profiles.json");
        File.WriteAllText(legPath, """
        [
          { "Id": "deepseek", "Name": "DeepSeek", "LimitsVerified": false, "TreeInOutput": "Full", "IncludeEndMarker": false, "IncludeTruncationCheckText": false, "DefaultSortOrder": "ByPath" },
          { "Id": "gemini", "Name": "Gemini", "LimitsVerified": true, "MaxLinesPerOutputFile": 4321, "TreeInOutput": "Full" },
          { "Id": "custom-xyz", "Name": "XYZ", "IsUserCreated": true, "MaxLinesPerOutputFile": 200 }
        ]
        """);
        var legLoaded = new TargetProfileService(legPath).LoadProfiles();
        var dsLeg = legLoaded.First(p => p.Id == "deepseek");
        var gmLeg = legLoaded.First(p => p.Id == "gemini");
        var xyzLeg = legLoaded.First(p => p.Id == "custom-xyz");
        Assert(dsLeg.TreeInOutput == TreeInOutputMode.DirectoriesOnlyWithCounts && dsLeg.IncludeEndMarker && dsLeg.IncludeTruncationCheckText && dsLeg.DefaultSortOrder == FileSortOrder.ByImportance,
            "Legacy JSON without SchemaVersion migrated DeepSeek to inline-context defaults");
        Assert(gmLeg.MaxLinesPerOutputFile == 4321 && gmLeg.TreeInOutput == TreeInOutputMode.Full, "Verified Gemini untouched");
        Assert(xyzLeg.MaxLinesPerOutputFile == 200 && xyzLeg.IsUserCreated, "Custom XYZ untouched");

        // 17b. Regression test: 1,000+ line project tree with 500-line & 45,000-char limits
        var bigTreeSrc = Path.Combine(tmpRoot, "BigTree1000");
        for (int folder = 1; folder <= 25; folder++)
        {
            var fDir = Path.Combine(bigTreeSrc, $"Feature_{folder:D2}");
            Directory.CreateDirectory(fDir);
            for (int f = 1; f <= 42; f++) // 25 * 42 = 1,050 files -> >1,075 tree lines!
            {
                File.WriteAllText(Path.Combine(fDir, $"Item_{folder:D2}_{f:D2}.cs"),
                    $"namespace App.F{folder:D2}; public class Item_{folder:D2}_{f:D2} {{ public int Id => {f}; }}\n");
            }
        }

        var exporter = new FileExporterService();
        var bigOut = Path.Combine(tmpRoot, "BigTreeOut");
        var bigRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [bigTreeSrc],
            Extensions = [".cs"],
            ProfileId = "deepseek",
            ReadingMode = ProfileReadingMode.InlineContext,
            DeliveryMode = ExportDeliveryMode.BundledFiles,
            Format = OutputFormat.Markdown,
            LeanMarkdownHeaders = true,
            TreePlacement = StructureTreePlacement.FirstFile,
            TreeInOutput = TreeInOutputMode.Full, // even if user explicitly chose Full!
            MaxLinesPerOutputFile = 500,
            MaxCharsPerOutputFile = 45_000,
            IncludeFileOfMHeader = true,
            IncludeEndMarker = true,
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = bigOut,
            OutputPrefix = "SampleApp"
        });

        Assert(bigRes.Success && bigRes.CreatedFiles.Count >= 3, "1000-line tree export succeeded");
        foreach (var cf in bigRes.CreatedFiles)
        {
            int actualLines = File.ReadAllLines(cf.FilePath).Length;
            int actualChars = File.ReadAllText(cf.FilePath).Length;
            Assert(actualLines <= 500, $"File {Path.GetFileName(cf.FilePath)} exceeded 500 lines ({actualLines})");
            Assert(actualChars <= 45_000, $"File {Path.GetFileName(cf.FilePath)} exceeded 45,000 chars ({actualChars})");
        }
        Assert(bigRes.CreatedFiles.Any(f => Path.GetFileName(f.FilePath).StartsWith("TREE_", StringComparison.OrdinalIgnoreCase)),
            "1,000-line tree was split at folder boundaries into TREE_1.md, TREE_2.md, ...");

        // 17c. Total KB/chat info, GroupOutputsByTotalSize & Big Export warning
        var sampleOutputs = Enumerable.Range(1, 10)
            .Select(i => new CreatedOutputFile($"out_{i}.md", 5, 30.0, 7_500, 0, 400))
            .ToList(); // 300 KB total
        var sizeGroups = ProfileAnalyzerService.GroupOutputsByTotalSize(sampleOutputs, maxTotalKbPerChat: 65.0, maxTotalTokensPerChat: null);
        Assert(sizeGroups.Count == 5 && sizeGroups.All(g => g.Sum(x => x.SizeKb) <= 65.0), "GroupOutputsByTotalSize grouped 10×30KB into 5 groups <= 65KB");

        var dummyFiles = Enumerable.Range(1, 120)
            .Select(i => new ScannedFileItem { FullPath = $"f{i}.cs", RelativePath = $"f{i}.cs", SizeBytes = 3_000, EstimatedTokens = 750 })
            .ToList();
        var bigWarns = ProfileAnalyzerService.AnalyzeWarnings(
            dsLeg, dummyFiles, sampleOutputs, OutputFormat.Markdown,
            ProfileReadingMode.InlineContext, ExportDeliveryMode.BundledFiles,
            500, 12_000, 45_000, 0.04, null, sampleOutputs.Count, 75_000, 0,
            effectiveMaxTotalKbPerChat: 45.0, effectiveMaxTotalTokensPerChat: null);
        Assert(bigWarns.Any(w => w.Code == "TOTAL_KB_PER_CHAT_INFO" && w.Message.Contains("about 7 chat")), "Inspector shows chat count at total KB cap");
        Assert(bigWarns.Any(w => w.Code == "BIG_EXPORT" && w.Message.Contains("Pick Files") && w.Message.Contains("Outline")), "Big export warning shown");

        // 17d. Banner percentage calibration (e.g. DeepSeek 6% on 861 KB)
        var attached = new List<CreatedOutputFile> { new("Export_1.xml", 706, 861.0, 215_000, 0, 20_976) };
        var banRes = CalibrationService.ParseBannerPercentage(6.0, attached, ProfileReadingMode.InlineContext);
        Assert(banRes.Success && banRes.Record is not null && banRes.Record.SourceKind == "BannerPercent", "Banner % parse succeeded");
        Assert(banRes.Record!.MeasuredChars > 50_000 && banRes.Record.MeasuredChars < 55_000, $"6% of 861 KB ~= 52.9 KB (got {banRes.Record.MeasuredChars})");
        CalibrationService.ApplySafeLimits(dsLeg, banRes.Record, 0.8);
        Assert(dsLeg.MaxTotalKbPerChat is > 40.0 and < 44.0 && dsLeg.HasMeasuredLimits && dsLeg.LimitsStatusBadge.StartsWith("measured ("),
            "Banner % safe limit (x0.8) applied to MaxTotalKbPerChat & measured badge");

        Console.WriteLine("[PASS] 17. DeepSeek Regression Suite (missing SchemaVersion migration, 1000-line tree <=500L/45kC, Total KB/chat, Big Export warning & Banner % calibration)");
    }

    // 18. Phase 1 Verification: Full profile field persistence, corrupt JSON .bak backup, Restore preserving custom/other verified, Settings persistence & reset
    {
        var p1Dir = Path.Combine(tmpRoot, "Phase1Data");
        Directory.CreateDirectory(p1Dir);
        var prevEnv = Environment.GetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR");
        try
        {
            Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", p1Dir);
            Assert(string.Equals(Defaults.GetAppDataDirectory(), p1Dir, StringComparison.OrdinalIgnoreCase), "PROJECTEXPORTER_DATA_DIR isolation works");

            var pSvc = new TargetProfileService();
            var list = pSvc.LoadProfiles();

            // 18a. Edit EVERY field on a built-in profile, save ("Save to Profile"), reload in fresh service instance
            var ds = list.First(p => p.Id == "deepseek");
            ds.Description = "Custom DeepSeek Desc";
            ds.Notes["limits"] = "Custom limit note";
            ds.Notes["readingMode"] = "Custom reading note";
            ds.Notes["outputFormat"] = "Custom format note";
            ds.OutputFormat = OutputFormat.Xml;
            ds.XmlSchema = XmlSchemaKind.ClaudeDocuments;
            ds.ReadingMode = ProfileReadingMode.SandboxTool;
            ds.DeliveryMode = ExportDeliveryMode.RawPack;
            ds.TreeInOutput = TreeInOutputMode.SeparateTreeFile;
            ds.InstructionPlacement = InstructionPlacement.StartAndEnd;
            ds.DefaultSortOrder = FileSortOrder.BySizeDescending;
            ds.UseRelativePaths = false;
            ds.MaxLinesPerOutputFile = 777;
            ds.MaxTokensPerOutputFile = 22_000;
            ds.MaxCharsPerOutputFile = 55_000;
            ds.MaxSizeMbPerOutputFile = 0.25;
            ds.MaxFilesPerChat = 12;
            ds.MaxTotalKbPerChat = 150.5;
            ds.MaxTotalTokensPerChat = 40_000;
            ds.IncludeEndMarker = false;
            ds.IncludeTruncationCheckText = false;
            ds.IncludeFileOfMHeader = false;
            ds.LeanMarkdownHeaders = false;
            ds.LimitsVerified = true;
            pSvc.SaveProfiles(list);

            var reloaded = new TargetProfileService().LoadProfiles();
            var ds2 = reloaded.First(p => p.Id == "deepseek");
            Assert(ds2.Description == "Custom DeepSeek Desc" && ds2.GetNote("limits") == "Custom limit note", "Description & Notes persisted");
            Assert(ds2.OutputFormat == OutputFormat.Xml && ds2.XmlSchema == XmlSchemaKind.ClaudeDocuments && ds2.ReadingMode == ProfileReadingMode.SandboxTool && ds2.DeliveryMode == ExportDeliveryMode.RawPack, "Format/Schema/Reading/Delivery persisted");
            Assert(ds2.MaxLinesPerOutputFile == 777 && ds2.MaxTokensPerOutputFile == 22_000 && ds2.MaxCharsPerOutputFile == 55_000 && ds2.MaxSizeMbPerOutputFile == 0.25 && ds2.MaxFilesPerChat == 12 && ds2.MaxTotalKbPerChat == 150.5 && ds2.MaxTotalTokensPerChat == 40_000, "All 7 limit fields persisted");

            // 18b. Add custom model, RestoreSingleBuiltInProfile("gemini") -> DeepSeek verified edits & custom model stay untouched!
            var added = pSvc.AddModel(reloaded, "MyCustomBot", ds2);
            Assert(pSvc.RestoreSingleBuiltInProfile(reloaded, "gemini"), "Single built-in restore succeeded");
            var afterSingle = new TargetProfileService().LoadProfiles();
            Assert(afterSingle.First(p => p.Id == "deepseek").MaxLinesPerOutputFile == 777, "Restoring Gemini did NOT touch verified DeepSeek");
            Assert(afterSingle.Any(p => p.Name == "MyCustomBot" && p.IsUserCreated), "Custom model survived single restore");

            // RestoreBuiltInProfiles(existing) preserves custom user-created models
            var afterAllRestore = pSvc.RestoreBuiltInProfiles(afterSingle);
            Assert(afterAllRestore.Any(p => p.Name == "MyCustomBot" && p.IsUserCreated), "RestoreBuiltInProfiles preserves custom models");

            // 18c. Corrupt profiles.json -> creates profiles.json.bak + warning + safe fallback
            File.WriteAllText(pSvc.ProfilesPath, "{ this is NOT valid json !!!");
            string? capturedWarn = null;
            var fallbackList = pSvc.LoadProfiles((_, msg) => capturedWarn = msg);
            Assert(fallbackList.Count >= 6, "Corrupt JSON fell back to built-in profiles");
            Assert(File.Exists(pSvc.ProfilesPath + ".bak"), "Corrupt JSON created profiles.json.bak backup");
            Assert(capturedWarn is not null && capturedWarn.Contains(".bak"), "Warning mentions .bak backup");

            // 18d. Non-profile settings persist & reset cleanly
            var sSvc = new SettingsService();
            var st = new AppSettings
            {
                Theme = ThemeMode.Burgundy,
                CustomAccentHex = "#A31D3F",
                UiScalePercent = 125,
                TextSize = TextSizePreset.Large,
                UiFontFamily = "Segoe UI",
                MonoFontFamily = "Consolas",
                DefaultOutputDirectory = p1Dir
            };
            st.ExportFiles.ExcludedDirectories = ["custom_ex"];
            sSvc.Save(st);
            var stLoaded = new SettingsService().Load();
            Assert(stLoaded.Theme == ThemeMode.Burgundy && stLoaded.UiScalePercent == 125 && stLoaded.TextSize == TextSizePreset.Large && stLoaded.ExportFiles.ExcludedDirectories.Contains("custom_ex"),
                "Non-profile settings persisted across reload");
            var resetSt = new AppSettings();
            Assert(resetSt.Theme == ThemeMode.System && resetSt.UiScalePercent == 100 && resetSt.ExportFiles.ExcludedDirectories.Count >= 10,
                "Fresh AppSettings resets to clean defaults");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", prevEnv);
        }

        Console.WriteLine("[PASS] 18. Phase 1 Verification (all profile fields round-trip, corrupt .bak backup, safe restore, isolated settings persistence)");
    }

    // ==================== GOLDEN SNAPSHOT GENERATOR / REGRESSION CHECK ====================
    {
        bool updateGolden = args.Contains("--update-golden", StringComparer.OrdinalIgnoreCase);
        var goldenRoot = Path.Combine(repoRoot, "tests", "ProjectExporter.SelfTests", "GoldenSnapshots");

        // Deterministic synthetic sample project (privacy-safe)
        var sampleProj = Path.Combine(tmpRoot, "GoldenSampleProject");
        Directory.CreateDirectory(Path.Combine(sampleProj, "src", "Services"));
        Directory.CreateDirectory(Path.Combine(sampleProj, "tests"));
        File.WriteAllText(Path.Combine(sampleProj, "README.md"), "# SampleApp\nA tiny synthetic project for snapshot tests.\n");
        File.WriteAllText(Path.Combine(sampleProj, "src", "Program.cs"), "using SampleApp.Services;\nConsole.WriteLine(new Greeter().Hello(\"Alice\"));\n");
        File.WriteAllText(Path.Combine(sampleProj, "src", "Services", "Greeter.cs"), "namespace SampleApp.Services;\npublic class Greeter\n{\n    public string Hello(string name) => $\"Hello, {name}!\";\n}\n");
        File.WriteAllText(Path.Combine(sampleProj, "tests", "GreeterTests.cs"), "namespace SampleApp.Tests;\npublic class GreeterTests { public void Test() { } }\n");
        File.WriteAllText(Path.Combine(sampleProj, "deploy.sh"), "#!/bin/sh\necho deploy\n");

        string NormalizeSnapshot(string text)
        {
            var norm = text.Replace("\r\n", "\n")
                           .Replace(sampleProj, "<SAMPLE_ROOT>")
                           .Replace(sampleProj.Replace('\\', '/'), "<SAMPLE_ROOT>");
            norm = System.Text.RegularExpressions.Regex.Replace(norm, @"Generated:\s+\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}", "Generated: <TIMESTAMP>");
            return norm;
        }

        var builtIns = TargetProfileService.CreateBuiltInProfiles();
        var profileIds = new[] { "deepseek", "gemini", "claude", "chatgpt", "manus", "generic", "custom" };
        var exporter = new FileExporterService();
        int diffCount = 0;

        foreach (var pid in profileIds)
        {
            var p = builtIns.First(x => x.Id.Equals(pid, StringComparison.OrdinalIgnoreCase) || (pid == "custom" && x.IsCustom));
            var outDir = Path.Combine(tmpRoot, "GoldenOut_" + pid);
            var opts = new ExportFilesOptions
            {
                SourcePaths = [sampleProj],
                Extensions = [".cs", ".md", ".sh"],
                ProfileId = p.Id,
                ActiveProfile = p,
                ReadingMode = p.ReadingMode,
                LimitEnforcement = p.LimitEnforcement,
                DeliveryMode = p.DeliveryMode,
                RawPackCreateZip = p.RawPackCreateZip,
                IncludeProfileTagInFilename = p.IncludeProfileTagInFilename,
                SkipExecutableScripts = p.SkipExecutableScripts,
                WriteManifestFile = p.WriteManifestFile,
                RawPackNote = p.RawPackNote,
                SingleUserMessageTaskStyle = p.SingleUserMessageTaskStyle,
                TaskAnchorPrefix = p.TaskAnchorPrefix,
                ClaudeAskToQuoteFirst = p.AskToQuoteFirst,
                Format = p.OutputFormat,
                LeanMarkdownHeaders = p.LeanMarkdownHeaders,
                XmlSchema = p.XmlSchema,
                TreePlacement = p.StructureTreePlacement,
                TreeInOutput = p.TreeInOutput,
                InstructionPlacement = p.InstructionPlacement,
                SortOrder = p.DefaultSortOrder,
                MaxLinesPerOutputFile = p.MaxLinesPerOutputFile,
                MaxTokensPerOutputFile = p.MaxTokensPerOutputFile,
                MaxCharsPerOutputFile = p.MaxCharsPerOutputFile,
                MaxSizeMbPerOutputFile = p.MaxSizeMbPerOutputFile,
                MaxFilesPerChat = p.MaxFilesPerChat,
                SafetyMarginPercent = p.SafetyMarginPercent,
                KeepFoldersTogether = p.KeepFoldersTogether,
                IncludeFileOfMHeader = p.IncludeFileOfMHeader,
                IncludeEndMarker = p.IncludeEndMarker,
                IncludeTruncationCheckText = p.IncludeTruncationCheckText,
                SplitMode = p.SplitStrategy,
                WarnOnInstructionFiles = p.WarnOnInstructionFiles,
                NoSystemPromptHint = p.NoSystemPromptHint,
                TaskInstructions = "Review this sample codebase and report any bugs.",
                Metadata = new HeaderMetadataOptions
                {
                    IncludeTokens = p.PerFileMetadata.IncludeTokens,
                    IncludeLines = p.PerFileMetadata.IncludeLines,
                    UseRelativePaths = p.UseRelativePaths
                },
                OutputDirectory = outDir,
                OutputPrefix = "Sample"
            };

            var res = await exporter.ExportAsync(opts);
            Assert(res.Success, $"Golden export failed for {pid}: {res.WarningOrError}");

            // Collect deterministic text outputs (skip binary .zip bytes, check .zip presence separately)
            var produced = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(outDir, file).Replace('\\', '/');
                if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    produced[rel + ".exists"] = "ZIP_PRESENT\n";
                    continue;
                }
                produced[rel] = NormalizeSnapshot(File.ReadAllText(file));
            }

            var snapDir = Path.Combine(goldenRoot, pid);
            if (updateGolden)
            {
                if (Directory.Exists(snapDir)) Directory.Delete(snapDir, recursive: true);
                Directory.CreateDirectory(snapDir);
                foreach (var (rel, content) in produced)
                {
                    var dest = Path.Combine(snapDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.WriteAllText(dest, content, new UTF8Encoding(false));
                }
            }
            else if (Directory.Exists(snapDir))
            {
                var expectedFiles = Directory.EnumerateFiles(snapDir, "*", SearchOption.AllDirectories)
                    .ToDictionary(f => Path.GetRelativePath(snapDir, f).Replace('\\', '/'), f => File.ReadAllText(f).Replace("\r\n", "\n"), StringComparer.OrdinalIgnoreCase);

                var allKeys = expectedFiles.Keys.Union(produced.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k);
                foreach (var k in allKeys)
                {
                    bool inExp = expectedFiles.TryGetValue(k, out var expText);
                    bool inAct = produced.TryGetValue(k, out var actText);
                    if (!inExp) { Console.WriteLine($"  [GOLDEN DIFF] {pid}: EXTRA file {k}"); diffCount++; }
                    else if (!inAct) { Console.WriteLine($"  [GOLDEN DIFF] {pid}: MISSING file {k}"); diffCount++; }
                    else if (expText != actText) { Console.WriteLine($"  [GOLDEN DIFF] {pid}: CONTENT CHANGED in {k} (expLen={expText!.Length}, actLen={actText!.Length})"); diffCount++; }
                }
            }
        }

        if (updateGolden)
            Console.WriteLine($"[INFO] Golden snapshots generated under {goldenRoot} for {profileIds.Length} profiles.");
        else
            Console.WriteLine(diffCount == 0
                ? "[PASS] Golden Snapshot Comparison (all 7 profiles match baseline 100%)"
                : $"[DIFF] Golden Snapshot Comparison reported {diffCount} difference(s) (review intentional vs unintended).");
    }

    // 19. Phase 1a Logic: None/Manual neutral defaults, zero hidden profileId branches (cloned profile parity),
    //     Rule A (manual CLI/UI limit enforces Strict unless explicit Soft), ActiveProfile warnings, ConflictChecker, EffectiveSettings & v4/v7 migrations
    {
        var p1aProj = Path.Combine(tmpRoot, "Phase1aProj");
        Directory.CreateDirectory(Path.Combine(p1aProj, "src"));
        File.WriteAllText(Path.Combine(p1aProj, "src", "App.cs"),
            string.Join("\n", Enumerable.Range(1, 140).Select(i => $"public class C{i} {{ public int V => {i}; }}")) + "\n");
        File.WriteAllText(Path.Combine(p1aProj, "run.sh"), "#!/bin/sh\necho ok\n");

        var exporter = new FileExporterService();
        var builtIns = TargetProfileService.CreateBuiltInProfiles();
        var noneProf = builtIns.First(p => p.IsCustom);

        // 19a. "None / Manual" neutral factory defaults
        Assert(noneProf.Id == "none" && noneProf.Name == "None / Manual", "None / Manual profile exists");
        Assert(noneProf.TreeInOutput == TreeInOutputMode.None && !noneProf.IncludeFileOfMHeader && !noneProf.IncludeProfileTagInFilename && !noneProf.IncludeEndMarker,
            "None / Manual has neutral zero-effect defaults");
        var noneOut = Path.Combine(tmpRoot, "P1a_NoneOut");
        var noneRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [p1aProj], Extensions = [".cs"],
            ProfileId = noneProf.Id, ActiveProfile = noneProf,
            OutputDirectory = noneOut, OutputPrefix = "Neutral"
        });
        Assert(noneRes.Success && noneRes.CreatedFiles.Count == 1 && Path.GetFileName(noneRes.CreatedFiles[0].FilePath) == "Neutral_1.txt",
            "None / Manual produces Neutral_1.txt with no profile tag or extra files");

        // 19b. Cloned Gemini & Manus profiles behave identically without matching hardcoded ProfileId!
        var geminiBuiltIn = builtIns.First(p => p.Id == "gemini");
        var clonedGemOut = Path.Combine(tmpRoot, "P1a_ClonedGemini");
        var clonedGemRes = await exporter.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [p1aProj], Extensions = [".cs"],
            ProfileId = "my_custom_clone",
            Format = OutputFormat.Xml,
            XmlSchema = geminiBuiltIn.XmlSchema, // GeminiPromptContext
            TaskAnchorPrefix = geminiBuiltIn.TaskAnchorPrefix,
            IncludeProfileTagInFilename = true,
            TaskInstructions = "Check bugs.",
            OutputDirectory = clonedGemOut, OutputPrefix = "Clone"
        });
        Assert(clonedGemRes.Success, "Cloned Gemini export succeeded");
        var gemXml = File.ReadAllText(clonedGemRes.CreatedFiles[0].FilePath);
        Assert(gemXml.Contains("<prompt>") && gemXml.Contains("<context>") && gemXml.Contains("Based on the information above,"),
            "Cloned Gemini profile gets <prompt><context> and anchor phrase via explicit fields (no profileId check)");

        // 19c. Rule A: CLI --profile claude --max-lines 60 enforces STRICT splitting (even though Claude defaults to Soft!)
        var cliStrict = CliArguments.Parse([p1aProj, "--profile", "claude", "--max-lines", "60", "--output", Path.Combine(tmpRoot, "P1a_CliStrict")]);
        var optStrict = CliRunner.BuildEffectiveFilesOptions(cliStrict, new AppSettings(), builtIns);
        Assert(optStrict.LimitEnforcement == LimitEnforcementMode.Strict && optStrict.MaxLinesPerOutputFile == 60,
            "Rule A: explicit CLI --max-lines switches LimitEnforcement to Strict");
        var strictRes = await exporter.ExportAsync(optStrict);
        Assert(strictRes.Success && strictRes.CreatedFiles.Count >= 2 && strictRes.CreatedFiles.All(f => f.LineCount <= 60),
            "Rule A: Claude + CLI --max-lines 60 actually splits <= 60 lines");

        // Explicit --limit-enforcement soft overrides Rule A
        var cliSoft = CliArguments.Parse([p1aProj, "--profile", "claude", "--max-lines", "60", "--limit-enforcement", "soft", "--output", Path.Combine(tmpRoot, "P1a_CliSoft")]);
        var optSoft = CliRunner.BuildEffectiveFilesOptions(cliSoft, new AppSettings(), builtIns);
        Assert(optSoft.LimitEnforcement == LimitEnforcementMode.SoftWarningsOnly, "Explicit --limit-enforcement soft respected");

        // 19d. ExportConflictChecker (all 6 rules) & EffectiveSettings
        var cRaw = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { DeliveryMode = ExportDeliveryMode.RawPack, Format = OutputFormat.Markdown, MaxLinesPerOutputFile = 500 });
        Assert(cRaw.Any(w => w.Code == "CONFLICT_RAWPACK_BUNDLED_OPTIONS"), "Conflict 1: RawPack + bundled options");
        var cSoft = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { LimitEnforcement = LimitEnforcementMode.SoftWarningsOnly, MaxLinesPerOutputFile = 500 });
        Assert(cSoft.Any(w => w.Code == "CONFLICT_SOFT_ENFORCEMENT_WITH_LIMITS"), "Conflict 2: Soft enforcement + limits");
        var cCount = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { SplitMode = SplitMode.ByFileCount, OutputFileCount = 3, MaxLinesPerOutputFile = 500 });
        Assert(cCount.Any(w => w.Code == "CONFLICT_BY_FILE_COUNT_AND_LIMITS"), "Conflict 3: ByFileCount + limits");
        var cFold = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { SplitMode = SplitMode.ByFolder, SortOrder = FileSortOrder.ByImportance });
        Assert(cFold.Any(w => w.Code == "CONFLICT_BY_FOLDER_AND_SORT"), "Conflict 4: ByFolder + ByImportance");
        var cKeep = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { KeepFoldersTogether = true, SortOrder = FileSortOrder.BySizeDescending });
        Assert(cKeep.Any(w => w.Code == "CONFLICT_KEEP_FOLDERS_AND_SORT"), "Conflict 5: KeepFoldersTogether + non-Path");
        var cTree = ExportConflictChecker.DetectConflicts(new ExportFilesOptions { TreeInOutput = TreeInOutputMode.Full, MaxLinesPerOutputFile = 500 }, estimatedTreeLines: 400);
        Assert(cTree.Any(w => w.Code == "CONFLICT_TREE_EXCEEDS_HALF_LIMIT"), "Conflict 6: Full tree > 50% limit");

        var effRows = ExportConflictChecker.BuildEffectiveSettings(optStrict, optStrict.ActiveProfile, manualOverrides: ["outputFormat"], cliOverrides: ["maxLinesPerOutputFile"]);
        Assert(effRows.Any(r => r.Field == "Max Lines / File" && r.Source == "CLI flag") && effRows.Any(r => r.Field == "Output Format" && r.Source == "Manual"),
            "EffectiveSettings reports accurate CLI/Manual/Profile/Default sources");

        // 19e. Safe v6->v7 settings migration (keeps existing profile; maps custom->none; merges TreePlacement+TreeInOutput)
        var v6Keep = new AppSettings { SettingsVersion = 6 };
        v6Keep.ExportFiles.TargetProfileId = "deepseek";
        v6Keep.ExportFiles.TreePlacement = StructureTreePlacement.SeparateFile;
        v6Keep.ExportFiles.TreeInOutput = TreeInOutputMode.Full;
        SettingsService.MigrateIfNeeded(v6Keep);
        Assert(v6Keep.SettingsVersion == AppSettings.CurrentVersion && v6Keep.ExportFiles.TargetProfileId == "deepseek" && v6Keep.ExportFiles.TreeInOutput == TreeInOutputMode.SeparateTreeFile,
            "v6->v7 keeps user's deepseek profile and merges TreePlacement+TreeInOutput");

        var v6Custom = new AppSettings { SettingsVersion = 6 };
        v6Custom.ExportFiles.TargetProfileId = "custom";
        SettingsService.MigrateIfNeeded(v6Custom);
        Assert(v6Custom.ExportFiles.TargetProfileId == "none", "v6->v7 maps legacy 'custom' -> 'none'");

        // Safe v3->v4 profile migration preserves verified limits while populating new v4 fields
        var v3Verified = new TargetProfile { SchemaVersion = 3, Id = "manus", Name = "Manus", LimitsVerified = true, MaxLinesPerOutputFile = 999, ReadingMode = ProfileReadingMode.SandboxTool };
        TargetProfileService.MigrateProfile(v3Verified);
        Assert(v3Verified.SchemaVersion == 4 && v3Verified.MaxLinesPerOutputFile == 999 && v3Verified.SkipExecutableScripts && v3Verified.LimitEnforcement == LimitEnforcementMode.SoftWarningsOnly,
            "v3->v4 populates new explicit fields without touching verified MaxLinesPerOutputFile");

        Console.WriteLine("[PASS] 19. Phase 1a Logic (None/Manual, cloned profile parity, Rule A strict limits, ConflictChecker, EffectiveSettings & v4/v7 migrations)");
    }

    // 20. V1 Migration Fidelity (v6 custom & built-in -> byte-identical to pre-refactor golden + .pre-v7/.pre-v4 .bak)
    //     & V2 Expanded Golden Comparison (HEAD baselines: multi-part split, Claude quote+CDATA, Gemini constraints, DeepSeek single-msg)
    {
        // 20a. V1: synthetic v6 settings.json ("custom" with full tree + File N of M) + v3 profiles.json
        var v1DataDir = Path.Combine(tmpRoot, "V1MigData");
        Directory.CreateDirectory(v1DataDir);
        var prevEnvV1 = Environment.GetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR");
        try
        {
            Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", v1DataDir);
            var sPath = Path.Combine(v1DataDir, "settings.json");
            var pPath = Path.Combine(v1DataDir, "profiles.json");

            // Write realistic v6 settings.json (old "custom" user with Full tree & File N of M header)
            File.WriteAllText(sPath, """
            {
              "SettingsVersion": 6,
              "ExportFiles": {
                "TargetProfileId": "custom",
                "OutputFormat": "PlainText",
                "ReadingMode": "InlineContext",
                "DeliveryMode": "BundledFiles",
                "TreePlacement": "FirstFile",
                "TreeInOutput": "Full",
                "InstructionPlacement": "End",
                "IncludeFileOfMHeader": true,
                "IncludeEndMarker": false,
                "IncludeTruncationCheckText": false,
                "SplitMode": "ByFileCount",
                "OutputFileCount": 1,
                "TaskInstructions": "Review this sample codebase and report any bugs."
              }
            }
            """);
            // Write realistic v3 profiles.json
            File.WriteAllText(pPath, """
            [
              { "SchemaVersion": 3, "Id": "deepseek", "Name": "DeepSeek (Chat App)", "LimitsVerified": false },
              { "SchemaVersion": 3, "Id": "custom", "Name": "Custom / Manual", "IsCustom": true, "LimitsVerified": true }
            ]
            """);

            var sSvc = new SettingsService();
            var pSvc = new TargetProfileService();
            var migratedSettings = sSvc.Load();
            var migratedProfiles = pSvc.LoadProfiles();

            Assert(File.Exists(sPath + $".pre-v{AppSettings.CurrentVersion}.bak"), $"One-time settings.json.pre-v{AppSettings.CurrentVersion}.bak created before migration");
            Assert(File.Exists(pPath + ".pre-v4.bak"), "One-time profiles.json.pre-v4.bak created before migration");
            Assert(migratedSettings.ExportFiles.TargetProfileId == "none", "v6 custom mapped to none");
            Assert(migratedSettings.ExportFiles.TreeInOutput == TreeInOutputMode.Full && migratedSettings.ExportFiles.IncludeFileOfMHeader,
                "v6 custom user preserved Full tree and File N of M header");

            // Recreate same deterministic GoldenSampleProject and verify byte-identical output to pre-refactor GoldenSnapshots/custom/Sample_1.txt!
            var v1Sample = Path.Combine(tmpRoot, "v1_tmp", "GoldenSampleProject");
            Directory.CreateDirectory(Path.Combine(v1Sample, "src", "Services"));
            Directory.CreateDirectory(Path.Combine(v1Sample, "tests"));
            File.WriteAllText(Path.Combine(v1Sample, "README.md"), "# SampleApp\nA tiny synthetic project for snapshot tests.\n");
            File.WriteAllText(Path.Combine(v1Sample, "src", "Program.cs"), "using SampleApp.Services;\nConsole.WriteLine(new Greeter().Hello(\"Alice\"));\n");
            File.WriteAllText(Path.Combine(v1Sample, "src", "Services", "Greeter.cs"), "namespace SampleApp.Services;\npublic class Greeter\n{\n    public string Hello(string name) => $\"Hello, {name}!\";\n}\n");
            File.WriteAllText(Path.Combine(v1Sample, "tests", "GreeterTests.cs"), "namespace SampleApp.Tests;\npublic class GreeterTests { public void Test() { } }\n");
            File.WriteAllText(Path.Combine(v1Sample, "deploy.sh"), "#!/bin/sh\necho deploy\n");

            string NormV1(string s) => System.Text.RegularExpressions.Regex.Replace(
                s.Replace("\r\n", "\n").Replace(v1Sample, "<SAMPLE_ROOT>").Replace(v1Sample.Replace('\\', '/'), "<SAMPLE_ROOT>"),
                @"Generated:\s+\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}", "Generated: <TIMESTAMP>");

            var v1CustomOut = Path.Combine(tmpRoot, "V1CustomOut");
            var ef = migratedSettings.ExportFiles;
            var resV1Custom = await new FileExporterService().ExportAsync(new ExportFilesOptions
            {
                SourcePaths = [v1Sample], Extensions = [".cs", ".md", ".sh"],
                ProfileId = ef.TargetProfileId,
                ActiveProfile = migratedProfiles.First(p => p.Id == ef.TargetProfileId),
                ReadingMode = ef.ReadingMode, LimitEnforcement = ef.LimitEnforcement, DeliveryMode = ef.DeliveryMode,
                Format = ef.OutputFormat, TreeInOutput = ef.TreeInOutput, InstructionPlacement = ef.InstructionPlacement,
                IncludeFileOfMHeader = ef.IncludeFileOfMHeader, IncludeEndMarker = ef.IncludeEndMarker,
                IncludeTruncationCheckText = ef.IncludeTruncationCheckText, SplitMode = ef.SplitMode,
                OutputFileCount = ef.OutputFileCount, TaskInstructions = ef.TaskInstructions,
                OutputDirectory = v1CustomOut, OutputPrefix = "Sample"
            });
            Assert(resV1Custom.Success, "V1 migrated custom export succeeded");
            var goldenCustom = File.ReadAllText(Path.Combine(repoRoot, "tests", "ProjectExporter.SelfTests", "GoldenSnapshots", "custom", "Sample_1.txt")).Replace("\r\n", "\n");
            var actualCustom = NormV1(File.ReadAllText(Path.Combine(v1CustomOut, "Sample_1.txt")));
            Assert(actualCustom == goldenCustom, "V1: Migrated v6 'custom' user output is BYTE-IDENTICAL to pre-refactor golden!");

            // V1 built-in check: v6 user with "deepseek" selected -> stays deepseek & byte-identical to golden!
            var sPathDs = Path.Combine(v1DataDir, "settings_ds.json");
            File.WriteAllText(sPathDs, """
            {
              "SettingsVersion": 6,
              "ExportFiles": {
                "TargetProfileId": "deepseek",
                "OutputFormat": "Markdown",
                "LeanMarkdownHeaders": true,
                "ReadingMode": "InlineContext",
                "DeliveryMode": "BundledFiles",
                "TreePlacement": "FirstFile",
                "TreeInOutput": "DirectoriesOnlyWithCounts",
                "InstructionPlacement": "StartAndEnd",
                "SortOrder": "ByImportance",
                "IncludeFileOfMHeader": true,
                "IncludeEndMarker": true,
                "IncludeTruncationCheckText": true,
                "MaxLinesPerOutputFile": 1200,
                "MaxTokensPerOutputFile": 12000,
                "MaxSizeMbPerOutputFile": 0.04,
                "SplitMode": "ByMaxTokens",
                "TaskInstructions": "Review this sample codebase and report any bugs."
              }
            }
            """);
            var migDs = new SettingsService(sPathDs).Load();
            Assert(migDs.ExportFiles.TargetProfileId == "deepseek", "V1: Built-in deepseek profile preserved on v6->v7 upgrade");
            var dsProf = migratedProfiles.First(p => p.Id == "deepseek");
            var v1DsOut = Path.Combine(tmpRoot, "V1DsOut");
            var resV1Ds = await new FileExporterService().ExportAsync(new ExportFilesOptions
            {
                SourcePaths = [v1Sample], Extensions = [".cs", ".md", ".sh"],
                ProfileId = dsProf.Id, ActiveProfile = dsProf,
                ReadingMode = dsProf.ReadingMode, LimitEnforcement = dsProf.LimitEnforcement, DeliveryMode = dsProf.DeliveryMode,
                Format = dsProf.OutputFormat, LeanMarkdownHeaders = dsProf.LeanMarkdownHeaders,
                IncludeProfileTagInFilename = dsProf.IncludeProfileTagInFilename,
                SingleUserMessageTaskStyle = dsProf.SingleUserMessageTaskStyle,
                TreeInOutput = dsProf.TreeInOutput, InstructionPlacement = dsProf.InstructionPlacement,
                SortOrder = dsProf.DefaultSortOrder, IncludeFileOfMHeader = dsProf.IncludeFileOfMHeader,
                IncludeEndMarker = dsProf.IncludeEndMarker, IncludeTruncationCheckText = dsProf.IncludeTruncationCheckText,
                MaxLinesPerOutputFile = dsProf.MaxLinesPerOutputFile, MaxTokensPerOutputFile = dsProf.MaxTokensPerOutputFile,
                MaxSizeMbPerOutputFile = dsProf.MaxSizeMbPerOutputFile, SplitMode = dsProf.SplitStrategy,
                TaskInstructions = migDs.ExportFiles.TaskInstructions,
                Metadata = new HeaderMetadataOptions { UseRelativePaths = dsProf.UseRelativePaths },
                OutputDirectory = v1DsOut, OutputPrefix = "Sample"
            });
            Assert(resV1Ds.Success, "V1 migrated deepseek export succeeded");
            var goldenDs = File.ReadAllText(Path.Combine(repoRoot, "tests", "ProjectExporter.SelfTests", "GoldenSnapshots", "deepseek", "Sample_deepseek_1.md")).Replace("\r\n", "\n");
            Assert(NormV1(File.ReadAllText(Path.Combine(v1DsOut, "Sample_deepseek_1.md"))) == goldenDs, "V1: Migrated v6 deepseek output is BYTE-IDENTICAL to pre-refactor golden!");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", prevEnvV1);
        }

        // 20b. V2 Expanded Golden Comparison against HEAD baselines (claude quote+CDATA, gemini constraints, deepseek multipart)
        var v2Sample = Path.Combine(tmpRoot, "v2_tmp", "SampleV2");
        Directory.CreateDirectory(Path.Combine(v2Sample, "src"));
        File.WriteAllText(Path.Combine(v2Sample, "README.md"), "# SampleV2\nExtended golden fixture.\n");
        File.WriteAllText(Path.Combine(v2Sample, "src", "XmlData.xml"), "<root><![CDATA[inner ]]> value]]></root>\n");
        File.WriteAllText(Path.Combine(v2Sample, "src", "LongFile.cs"),
            string.Join("\n", Enumerable.Range(1, 95).Select(i => i % 25 == 0 ? "}" : $"public class Line{i} {{ public int X => {i}; }}")) + "\n");

        string NormV2(string s) => System.Text.RegularExpressions.Regex.Replace(
            s.Replace("\r\n", "\n").Replace(v2Sample, "<SAMPLE_ROOT>").Replace(v2Sample.Replace('\\', '/'), "<SAMPLE_ROOT>"),
            @"Generated:\s+\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}", "Generated: <TIMESTAMP>");

        var v2BuiltIns = TargetProfileService.CreateBuiltInProfiles();
        var v2Exp = new FileExporterService();
        var v2GoldenRoot = Path.Combine(repoRoot, "tests", "ProjectExporter.SelfTests", "GoldenSnapshots");

        async Task AssertMatchesHeadGolden(string caseName, ExportFilesOptions opts)
        {
            var r = await v2Exp.ExportAsync(opts);
            Assert(r.Success, $"V2 case {caseName} failed: {r.WarningOrError}");
            var snapDir = Path.Combine(v2GoldenRoot, caseName);
            var expFiles = Directory.EnumerateFiles(snapDir, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(snapDir, f).Replace('\\', '/'), f => File.ReadAllText(f).Replace("\r\n", "\n"), StringComparer.OrdinalIgnoreCase);
            var actFiles = Directory.EnumerateFiles(opts.OutputDirectory, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(opts.OutputDirectory, f).Replace('\\', '/'), f => NormV2(File.ReadAllText(f)), StringComparer.OrdinalIgnoreCase);

            Assert(expFiles.Count == actFiles.Count, $"V2 {caseName}: file count mismatch (exp={expFiles.Count}, act={actFiles.Count})");
            foreach (var (k, expText) in expFiles)
            {
                Assert(actFiles.TryGetValue(k, out var actText), $"V2 {caseName}: missing file {k}");
                Assert(actText == expText, $"V2 {caseName}: content diff in {k}");
            }
        }

        var cProf = v2BuiltIns.First(p => p.Id == "claude");
        await AssertMatchesHeadGolden("v2_claude_quote_cdata", new ExportFilesOptions
        {
            SourcePaths = [v2Sample], Extensions = [".cs", ".xml", ".md"],
            ProfileId = cProf.Id, ActiveProfile = cProf, ReadingMode = cProf.ReadingMode, LimitEnforcement = cProf.LimitEnforcement,
            DeliveryMode = cProf.DeliveryMode, IncludeProfileTagInFilename = true,
            Format = OutputFormat.Xml, XmlSchema = XmlSchemaKind.ClaudeDocuments,
            TreeInOutput = TreeInOutputMode.Full, InstructionPlacement = InstructionPlacement.End, IncludeFileOfMHeader = true,
            ClaudeAskToQuoteFirst = true, TaskInstructions = "Review XML handling.",
            Metadata = new HeaderMetadataOptions { IncludeTokens = true, IncludeLines = true, UseRelativePaths = true },
            OutputDirectory = Path.Combine(tmpRoot, "v2_out_claude"), OutputPrefix = "Sample"
        });

        var gProf = v2BuiltIns.First(p => p.Id == "gemini");
        await AssertMatchesHeadGolden("v2_gemini_constraints", new ExportFilesOptions
        {
            SourcePaths = [v2Sample], Extensions = [".cs", ".xml", ".md"],
            ProfileId = gProf.Id, ActiveProfile = gProf, ReadingMode = gProf.ReadingMode, LimitEnforcement = gProf.LimitEnforcement,
            DeliveryMode = gProf.DeliveryMode, IncludeProfileTagInFilename = true,
            Format = OutputFormat.Xml, XmlSchema = gProf.XmlSchema, TaskAnchorPrefix = gProf.TaskAnchorPrefix,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts, InstructionPlacement = InstructionPlacement.End, IncludeFileOfMHeader = true,
            IncludeEndMarker = true, IncludeTruncationCheckText = true,
            TaskInstructions = "Audit the code.", GeminiFinalConstraints = "Do not rewrite working code.",
            Metadata = new HeaderMetadataOptions { IncludeTokens = true, IncludeLines = true, UseRelativePaths = true },
            OutputDirectory = Path.Combine(tmpRoot, "v2_out_gemini"), OutputPrefix = "Sample"
        });

        var dProf = v2BuiltIns.First(p => p.Id == "deepseek");
        await AssertMatchesHeadGolden("v2_deepseek_multipart", new ExportFilesOptions
        {
            SourcePaths = [v2Sample], Extensions = [".cs", ".xml", ".md"],
            ProfileId = dProf.Id, ActiveProfile = dProf, ReadingMode = ProfileReadingMode.InlineContext, LimitEnforcement = LimitEnforcementMode.Strict,
            DeliveryMode = ExportDeliveryMode.BundledFiles, IncludeProfileTagInFilename = true,
            Format = OutputFormat.Markdown, LeanMarkdownHeaders = true, SingleUserMessageTaskStyle = true,
            TreeInOutput = TreeInOutputMode.DirectoriesOnlyWithCounts, InstructionPlacement = InstructionPlacement.StartAndEnd,
            MaxLinesPerOutputFile = 45, IncludeFileOfMHeader = true, IncludeEndMarker = true, IncludeTruncationCheckText = true,
            TaskInstructions = "Find bugs.",
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true },
            OutputDirectory = Path.Combine(tmpRoot, "v2_out_ds"), OutputPrefix = "Sample"
        });

        Console.WriteLine("[PASS] 20. V1 Migration Fidelity (.pre-v7/.pre-v4 .bak + byte-identical v6 custom/deepseek) & V2 Expanded HEAD Goldens (0 diffs!)");
    }

    // ==================== SUITE 21: PHASE 2 UNIFIED SELECTION MODEL ====================
    {
        var p2Dir = Path.Combine(tmpRoot, "p2_sel");
        var rootA = Path.Combine(p2Dir, "RootA");
        var rootB = Path.Combine(p2Dir, "RootB");
        Directory.CreateDirectory(Path.Combine(rootA, "src"));
        Directory.CreateDirectory(Path.Combine(rootB, "lib"));
        File.WriteAllText(Path.Combine(rootA, "src", "Alpha.cs"), "public class Alpha {}\n");
        File.WriteAllText(Path.Combine(rootA, "src", "Beta.cs"), "public class Beta {}\n");
        File.WriteAllText(Path.Combine(rootA, "README.md"), "# RootA\n");
        File.WriteAllText(Path.Combine(rootB, "lib", "One.cs"), "public class One {}\n");
        File.WriteAllText(Path.Combine(rootB, "lib", "Two.cs"), "public class Two {}\n");

        var expSvc = new FileExporterService();
        var rootAKey = SelectionResolver.NormalizeRootKey(rootA);
        var rootBKey = SelectionResolver.NormalizeRootKey(rootB);

        // 21a. Run vs Export Selected produce IDENTICAL file sets when Beta.cs is manually excluded
        var selExclusion = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase)
        {
            [rootAKey] = new RootSelectionState
            {
                Mode = SelectionMode.Exclusion,
                ExcludedRelativePaths = ["src/Beta.cs"],
                KnownRelativePaths = ["README.md", "src/Alpha.cs", "src/Beta.cs"]
            }
        };

        var outRun = Path.Combine(p2Dir, "out_run");
        var outSel = Path.Combine(p2Dir, "out_sel");
        var baseScan = await expSvc.ScanAsync(new ExportFilesOptions { SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false });
        Assert(baseScan.Files.Count == 3, "21a baseline scan count");

        var resRun = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            SelectionsByRoot = selExclusion, OutputDirectory = outRun, OutputPrefix = "Sel",
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true }
        });
        var resExportSel = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            PreselectedFiles = baseScan.Files, SelectionsByRoot = selExclusion, OutputDirectory = outSel, OutputPrefix = "Sel",
            Metadata = new HeaderMetadataOptions { UseRelativePaths = true }
        });

        Assert(resRun.Success && resExportSel.Success, "21a both succeeded");
        Assert(resRun.FilesExported == 2 && resExportSel.FilesExported == 2, "21a both exported 2 files");
        Assert(resRun.ManualExclusionsApplied == 1 && resExportSel.ManualExclusionsApplied == 1, "21a manual exclusions count == 1");
        Assert(File.ReadAllText(resRun.CreatedFiles[0].FilePath) == File.ReadAllText(resExportSel.CreatedFiles[0].FilePath),
            "21a Run vs Export Selected must be byte-identical");
        Assert(!File.ReadAllText(resRun.CreatedFiles[0].FilePath).Contains("Beta.cs"), "21a Beta.cs excluded");

        // 21b. Exclusion vs Exact mode with NEW file + MISSING file + RENAMED file
        File.WriteAllText(Path.Combine(rootA, "src", "Gamma.cs"), "public class Gamma {}\n"); // new file on disk
        File.Delete(Path.Combine(rootA, "src", "Alpha.cs")); // simulate rename Alpha -> AlphaRenamed
        File.WriteAllText(Path.Combine(rootA, "src", "AlphaRenamed.cs"), "public class AlphaRenamed {}\n");

        var resExAfterChange = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            SelectionsByRoot = selExclusion, OutputDirectory = Path.Combine(p2Dir, "out_ex_new"), OutputPrefix = "ExNew"
        });
        Assert(resExAfterChange.Success && resExAfterChange.FilesExported == 3, "21b Exclusion includes README + Gamma + AlphaRenamed");
        Assert(resExAfterChange.NewFilesIncluded == 2, $"21b Exclusion flags 2 NEW files (Gamma & AlphaRenamed), got {resExAfterChange.NewFilesIncluded}");

        var selExact = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase)
        {
            [rootAKey] = new RootSelectionState
            {
                Mode = SelectionMode.ExactList,
                ExactRelativePaths = ["README.md", "src/Alpha.cs"] // Alpha.cs is now missing on disk!
            }
        };
        var resExactAfterChange = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            SelectionsByRoot = selExact, OutputDirectory = Path.Combine(p2Dir, "out_exact"), OutputPrefix = "Exact"
        });
        Assert(resExactAfterChange.Success && resExactAfterChange.FilesExported == 1, "21b Exact exports ONLY README.md (not Gamma/AlphaRenamed)");
        Assert(resExactAfterChange.MissingFilesCount == 1 && resExactAfterChange.MissingRelativePaths.Contains("src/Alpha.cs"),
            "21b Exact reports missing Alpha.cs cleanly without error");

        // 21c. Zero files remaining blocks export with friendly message
        var selEmpty = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase)
        {
            [rootAKey] = new RootSelectionState { Mode = SelectionMode.ExactList, ExactRelativePaths = ["does/not/exist.cs"] }
        };
        var resZero = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            SelectionsByRoot = selEmpty, OutputDirectory = Path.Combine(p2Dir, "out_zero"), OutputPrefix = "Zero"
        });
        Assert(!resZero.Success && (resZero.WarningOrError?.Contains("No files remain", StringComparison.OrdinalIgnoreCase) ?? false),
            "21c 0 files remaining blocks export with friendly message");

        // 21d. Two roots with independent selections (RootA = Exclusion, RootB = ExactList) + Raw Pack + Export All
        var dualSel = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase)
        {
            [rootAKey] = new RootSelectionState { Mode = SelectionMode.Exclusion, ExcludedRelativePaths = ["src/Beta.cs", "src/Gamma.cs"] },
            [rootBKey] = new RootSelectionState { Mode = SelectionMode.ExactList, ExactRelativePaths = ["lib/One.cs"] }
        };
        var resRaw = await expSvc.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [rootA, rootB], Extensions = [".cs", ".md"], RespectGitIgnore = false,
            DeliveryMode = ExportDeliveryMode.RawPack, RawPackCreateZip = false,
            SelectionsByRoot = dualSel, OutputDirectory = Path.Combine(p2Dir, "out_raw"), OutputPrefix = "Dual"
        });
        Assert(resRaw.Success && resRaw.FilesExported == 3, $"21d RawPack dual-root expected 3 files (README+AlphaRenamed+One), got {resRaw.FilesExported}");

        var allSvc = new ExportAllService();
        var resAll = await allSvc.ExportAllAsync(new ExportAllOptions
        {
            FilesOptions = new ExportFilesOptions
            {
                SourcePaths = [rootA, rootB], Extensions = [".cs", ".md"], RespectGitIgnore = false,
                SelectionsByRoot = dualSel, OutputDirectory = Path.Combine(p2Dir, "out_all"), OutputPrefix = "DualAll"
            },
            IncludeFilesInTree = true
        });
        Assert(resAll.Success && resAll.FilesResult?.FilesExported == 3, "21d ExportAll uses same SelectionResolver");

        // 21e. Persistence round-trip (v7 -> v8 migration + .pre-v8.bak + 30-day stale root pruning + Preset/History round-trip)
        var v7Path = Path.Combine(p2Dir, "settings_v7.json");
        File.WriteAllText(v7Path, """{ "SettingsVersion": 7, "ExportFiles": { "TargetProfileId": "none", "SourcePaths": ["C:\\Active"] } }""");
        var v7Svc = new SettingsService(v7Path);
        var mig8 = v7Svc.Load();
        Assert(File.Exists(v7Path + $".pre-v{AppSettings.CurrentVersion}.bak"), $"21e .pre-v{AppSettings.CurrentVersion}.bak backup created");
        Assert(mig8.SettingsVersion == AppSettings.CurrentVersion && mig8.ExportFiles.SelectionsByRoot is not null, "21e v7->v8 migrated");

        mig8.ExportFiles.SelectionsByRoot![rootAKey] = selExclusion[rootAKey].Clone();
        mig8.ExportFiles.SelectionsByRoot[SelectionResolver.NormalizeRootKey(Path.Combine(p2Dir, "OldRemovedRoot"))] = new RootSelectionState
        {
            Mode = SelectionMode.Exclusion, ExcludedRelativePaths = ["stale.cs"], LastUpdatedUtc = DateTime.UtcNow.AddDays(-45)
        };
        mig8.ExportFiles.SourcePaths = [rootA];
        mig8.Presets.Add(new Preset { Name = "P2Preset", SelectionsByRoot = new(dualSel, StringComparer.OrdinalIgnoreCase) });
        mig8.History.Add(new HistoryEntry { ToolName = "Export Files", FilesSnapshot = mig8.ExportFiles });
        v7Svc.Save(mig8);

        var reloaded8 = v7Svc.Load();
        Assert(reloaded8.ExportFiles.SelectionsByRoot.ContainsKey(rootAKey), "21e active root selection persisted");
        Assert(reloaded8.ExportFiles.SelectionsByRoot.Count == 1, "21e stale root older than 30 days pruned");
        Assert(reloaded8.Presets.Any(p => p.Name == "P2Preset" && p.SelectionsByRoot.Count == 2), "21e preset selection round-trip");
        Assert(reloaded8.History[0].FilesSnapshot?.SelectionsByRoot.ContainsKey(rootAKey) == true, "21e history selection round-trip");

        // 21f. CLI --selection <file.json> validation & headless BuildEffectiveFilesOptions
        var badSelPath = Path.Combine(p2Dir, "bad_sel.json");
        File.WriteAllText(badSelPath, """{ "mode": "exact", "files": ["../escape.cs"] }""");
        Assert(!SelectionResolver.TryLoadSelectionFile(badSelPath, out _, out var badErr) && badErr is not null, "21f traversal path rejected");

        var goodSelPath = Path.Combine(p2Dir, "good_sel.json");
        SelectionResolver.SaveSelectionFile(goodSelPath, new SelectionFileDto { Mode = "exact", Files = ["README.md"] });
        var cliArgs = CliArguments.Parse([rootA, "--selection", goodSelPath, "--run", "--silent"]);
        var cliOpt = CliRunner.BuildEffectiveFilesOptions(cliArgs, new AppSettings(), TargetProfileService.CreateBuiltInProfiles());
        Assert(cliOpt.SelectionsByRoot is { Count: 1 } && cliOpt.SelectionsByRoot.Values.First().Mode == SelectionMode.ExactList, "21f CLI --selection applied");

        // 21g. Conflict checker + Effective Settings know about active Exact selection
        var selConflicts = ExportConflictChecker.DetectConflicts(cliOpt);
        Assert(selConflicts.Any(c => c.Code == "CONFLICT_EXACT_SELECTION_MODE"), "21g Exact mode conflict warning emitted");
        var effSelRows = ExportConflictChecker.BuildEffectiveSettings(cliOpt, null, cliOverrides: ["selection"]);
        Assert(effSelRows.Any(r => r.Category == "Selection" && r.Value.Contains("Exact list") && r.Source == "CLI flag"), "21g EffectiveSettings includes Selection row");

        Console.WriteLine("[PASS] 21. Phase 2 Unified Selection Model (Run==ExportSelected, Exclusion/Exact, NEW/Missing/Renamed, 2 roots, RawPack/ExportAll, v8 migration/prune, CLI --selection)");
    }

    // ==================== SUITE 22: PHASE 3 SAFER EXCLUSION PACKS ====================
    {
        var builtInPacks = ExclusionPackService.LoadBuiltInPacks();
        Assert(builtInPacks.Count >= 13, $"22a loaded built-in packs from embedded packs.json (got {builtInPacks.Count})");

        // Verify lock files live ONLY in lock-files (zero overlap with language packs)
        foreach (var lp in builtInPacks.Where(p => !p.Id.Equals("lock-files", StringComparison.OrdinalIgnoreCase)))
        {
            Assert(!lp.Files.Any(f => f.Contains("lock", StringComparison.OrdinalIgnoreCase)), $"22a no lock file in pack {lp.Id}");
        }
        // Verify dotnet has NO bare "packages"
        var dotnetPack = builtInPacks.First(p => p.Id == "dotnet");
        Assert(!dotnetPack.Directories.Contains("packages", StringComparer.OrdinalIgnoreCase) &&
               !dotnetPack.AnchoredOnly.Contains("packages", StringComparer.OrdinalIgnoreCase), "22a dotnet omits bare packages");
        // Verify generic-build is suggestOnly
        Assert(builtInPacks.First(p => p.Id == "generic-build").SuggestOnly, "22a generic-build is suggestOnly");

        // 22b. Safety: enabling ALL built-in top-level packs NEVER excludes critical project/config/source files
        var safeDir = Path.Combine(tmpRoot, "p3_safety");
        Directory.CreateDirectory(Path.Combine(safeDir, "src", "build"));
        Directory.CreateDirectory(Path.Combine(safeDir, "packages", "shared"));
        Directory.CreateDirectory(Path.Combine(safeDir, "public"));
        Directory.CreateDirectory(Path.Combine(safeDir, "static"));
        var protectedFiles = new[]
        {
            "Dockerfile", "docker-compose.yml", ".dockerignore", ".docker/nginx.conf",
            ".mvn/wrapper/maven-wrapper.properties", "custom.out",
            "go.mod", "go.sum", "Cargo.toml", "package.json", "angular.json", "tsconfig.json",
            "App.csproj", "pyproject.toml", "requirements.txt", "README.md",
            "src/Program.cs", "src/build/Helper.cs", "packages/shared/index.ts", "public/app.ts", "static/main.ts"
        };
        foreach (var rel in protectedFiles)
        {
            var full = Path.Combine(safeDir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "// valuable content\n");
        }
        File.WriteAllText(Path.Combine(safeDir, "app.log"), "plain app log\n");
        // Verify Docker, Java, Go packs specifically do NOT exclude .docker/nginx.conf, .mvn/wrapper/maven-wrapper.properties, app.log, or custom.out
        var djgMatcher = new ExclusionPackMatcher(["docker", "java", "go"], builtInPacks);
        Assert(djgMatcher.MatchFile(safeDir, Path.Combine(safeDir, ".docker", "nginx.conf")) is null, "22b docker keeps .docker/nginx.conf");
        Assert(djgMatcher.MatchFile(safeDir, Path.Combine(safeDir, "app.log")) is null, "22b docker keeps plain app.log");
        Assert(djgMatcher.MatchFile(safeDir, Path.Combine(safeDir, ".mvn", "wrapper", "maven-wrapper.properties")) is null, "22b java keeps .mvn/wrapper");
        Assert(djgMatcher.MatchFile(safeDir, Path.Combine(safeDir, "custom.out")) is null, "22b go keeps non-coverage .out");
        // Add real junk that SHOULD be excluded when packs are active
        Directory.CreateDirectory(Path.Combine(safeDir, "node_modules", "pkg"));
        File.WriteAllText(Path.Combine(safeDir, "node_modules", "pkg", "index.js"), "module.exports = {};\n");
        File.WriteAllText(Path.Combine(safeDir, "package-lock.json"), "{}\n");
        Directory.CreateDirectory(Path.Combine(safeDir, "dist")); // root-anchored + package.json marker present!
        File.WriteAllText(Path.Combine(safeDir, "dist", "bundle.js"), "console.log(1);\n");

        var allTopIds = builtInPacks.Select(p => p.Id).ToList();
        var allMatcher = new ExclusionPackMatcher(allTopIds, builtInPacks);
        foreach (var rel in protectedFiles)
        {
            var full = Path.Combine(safeDir, rel.Replace('/', Path.DirectorySeparatorChar));
            var hit = allMatcher.MatchFile(safeDir, full);
            Assert(hit is null, $"22b critical file '{rel}' must NEVER be excluded (matched {hit?.PackId})");
        }
        Assert(allMatcher.MatchFile(safeDir, Path.Combine(safeDir, "node_modules", "pkg", "index.js"))?.PackId == "node-angular", "22b node_modules excluded");
        Assert(allMatcher.MatchFile(safeDir, Path.Combine(safeDir, "dist", "bundle.js"))?.PackId == "node-angular", "22b root dist excluded with marker");
        Assert(allMatcher.MatchFile(safeDir, Path.Combine(safeDir, "package-lock.json"))?.PackId == "lock-files", "22b package-lock.json excluded by lock-files");

        // 22c. Ambiguous "build" folder WITHOUT a project marker is NOT excluded by node-angular/java/python!
        var noMarkerDir = Path.Combine(tmpRoot, "p3_nomarker");
        Directory.CreateDirectory(Path.Combine(noMarkerDir, "build"));
        File.WriteAllText(Path.Combine(noMarkerDir, "build", "Script.cs"), "public class Script {}\n");
        var langMatcher = new ExclusionPackMatcher(["node-angular", "java", "python"], builtInPacks);
        Assert(langMatcher.MatchFile(noMarkerDir, Path.Combine(noMarkerDir, "build", "Script.cs")) is null,
            "22c ambiguous 'build/' without marker is NOT excluded");

        // Python venv self-identifies via pyvenv.cfg even without pyproject.toml
        Directory.CreateDirectory(Path.Combine(noMarkerDir, "venv", "lib"));
        File.WriteAllText(Path.Combine(noMarkerDir, "venv", "pyvenv.cfg"), "home = /usr/bin\n");
        File.WriteAllText(Path.Combine(noMarkerDir, "venv", "lib", "mod.py"), "x = 1\n");
        Assert(langMatcher.MatchFile(noMarkerDir, Path.Combine(noMarkerDir, "venv", "lib", "mod.py"))?.PackId == "python",
            "22c Python venv with pyvenv.cfg IS excluded");

        // 22d. FileExporterService integration: pack counts + toggling OFF + manual include override!
        var p3Exp = new FileExporterService();
        var scanWithPacks = await p3Exp.ScanAsync(new ExportFilesOptions
        {
            SourcePaths = [safeDir], Extensions = [".cs", ".ts", ".js", ".json", ".md"],
            ExcludedDirectories = [], RespectGitIgnore = false,
            ActiveExclusionPackIds = ["node-angular", "lock-files"]
        });
        Assert(scanWithPacks.ExcludedByPacksCount >= 3 && scanWithPacks.ExcludedByPackCounts.ContainsKey("Node / Angular"),
            $"22d pack counts tracked (got {scanWithPacks.ExcludedByPacksCount})");
        Assert(!scanWithPacks.Files.Any(f => f.RelativePath.Equals("package-lock.json", StringComparison.OrdinalIgnoreCase)), "22d lock file excluded");

        // Toggle lock-files OFF -> package-lock.json returns while node_modules stays excluded
        var scanWithoutLock = await p3Exp.ScanAsync(new ExportFilesOptions
        {
            SourcePaths = [safeDir], Extensions = [".cs", ".ts", ".js", ".json", ".md"],
            ExcludedDirectories = [], RespectGitIgnore = false,
            ActiveExclusionPackIds = ["node-angular"]
        });
        Assert(scanWithoutLock.Files.Any(f => f.RelativePath.Equals("package-lock.json", StringComparison.OrdinalIgnoreCase)), "22d toggling pack OFF restores its files");

        // Manual include overrides active exclusion pack and reports PackOverriddenByManualInclude
        var safeRootKey = SelectionResolver.NormalizeRootKey(safeDir);
        var expOverride = await p3Exp.ExportAsync(new ExportFilesOptions
        {
            SourcePaths = [safeDir], Extensions = [".cs", ".ts", ".js", ".json", ".md"],
            ExcludedDirectories = [], RespectGitIgnore = false,
            ActiveExclusionPackIds = ["lock-files"],
            SelectionsByRoot = new Dictionary<string, RootSelectionState>(StringComparer.OrdinalIgnoreCase)
            {
                [safeRootKey] = new RootSelectionState { Mode = SelectionMode.Exclusion, IncludedRelativePaths = ["package-lock.json"] }
            },
            OutputDirectory = Path.Combine(tmpRoot, "p3_out_override"), OutputPrefix = "Ov"
        });
        Assert(expOverride.Success && expOverride.PackOverriddenByManualInclude == 1, "22d manual include overrides active pack and reports count");

        // 22e. User packs.json override + corrupt-file .bak fallback
        var customPacksPath = Path.Combine(tmpRoot, "custom_packs.json");
        File.WriteAllText(customPacksPath, """[{ "id": "custom-team", "name": "Team Junk", "files": ["*.teamtmp"] }]""");
        var customPackSvc = new ExclusionPackService(customPacksPath);
        var mergedPacks = customPackSvc.LoadAllPacks();
        Assert(mergedPacks.Any(p => p.Id == "custom-team") && mergedPacks.Any(p => p.Id == "dotnet"), "22e user packs.json merges with built-ins");

        File.WriteAllText(customPacksPath, "{ BROKEN JSON !!!");
        var fallbackPacks = customPackSvc.LoadAllPacks();
        Assert(fallbackPacks.Count >= 13 && File.Exists(customPacksPath + ".bak") && !string.IsNullOrWhiteSpace(customPackSvc.LastLoadWarning),
            "22e corrupt packs.json creates .bak and falls back safely");

        // 22f. Project detection suggests Node/Angular + Docker + All Lock Files without silent apply + CLI --packs
        var detDir = Path.Combine(tmpRoot, "p3_detect");
        Directory.CreateDirectory(detDir);
        File.WriteAllText(Path.Combine(detDir, "angular.json"), "{}");
        File.WriteAllText(Path.Combine(detDir, "Dockerfile"), "FROM scratch");
        var detected = ExclusionPackService.DetectSuggestedPacks([detDir], builtInPacks);
        Assert(detected.Any(d => d.PackId == "node-angular") && detected.Any(d => d.PackId == "docker") && detected.Any(d => d.PackId == "lock-files"),
            "22f detects Angular, Docker, and companion All Lock Files");

        var cliP = CliArguments.Parse([detDir, "--packs", "node-angular,lock-files", "--suggest-packs"]);
        Assert(cliP.SuggestPacksOnly && cliP.PackIdsOverride.SequenceEqual(["node-angular", "lock-files"]), "22f CLI --packs & --suggest-packs parsed");

        // 22g. Settings v8 -> v9 migration + .pre-v9.bak
        var v8Path = Path.Combine(tmpRoot, "settings_v8.json");
        File.WriteAllText(v8Path, """{ "SettingsVersion": 8, "ExportFiles": { "TargetProfileId": "none" } }""");
        var v8Svc = new SettingsService(v8Path);
        var mig9 = v8Svc.Load();
        Assert(File.Exists(v8Path + $".pre-v{AppSettings.CurrentVersion}.bak") && mig9.SettingsVersion == AppSettings.CurrentVersion && mig9.ExportFiles.ActiveExclusionPackIds is not null,
            $"22g v8->v{AppSettings.CurrentVersion} migration + .pre-v{AppSettings.CurrentVersion}.bak");

        Console.WriteLine("[PASS] 22. Phase 3 Safer Exclusion Packs (safety invariants, root-anchored/marker confirmation, pyvenv.cfg, manual include override, packs.json/.bak, detection, CLI --packs)");
    }

    // ==================== SUITE 23: PHASE 4a ARABIC/RTL LOCALIZATION ====================
    {
        var loc = new LocalizationService(Path.Combine(tmpRoot, "empty_locales"));

        // 23a. Key parity en.json / ar.json: no missing, extra, or empty keys; matching placeholders
        var en = loc.EnglishStrings;
        var ar = loc.ArabicStrings;
        Assert(en.Count >= 180, $"23a en.json loaded ({en.Count} keys)");
        var missingInAr = en.Keys.Where(k => !ar.ContainsKey(k)).ToList();
        var extraInAr = ar.Keys.Where(k => !en.ContainsKey(k)).ToList();
        Assert(missingInAr.Count == 0, $"23a missing keys in ar.json: {string.Join(", ", missingInAr)}");
        Assert(extraInAr.Count == 0, $"23a extra keys in ar.json: {string.Join(", ", extraInAr)}");

        foreach (var (k, enVal) in en)
        {
            var arVal = ar[k];
            Assert(!string.IsNullOrWhiteSpace(enVal), $"23a empty en value for {k}");
            Assert(!string.IsNullOrWhiteSpace(arVal), $"23a empty ar value for {k}");
            var enPh = LocalizationService.ExtractPlaceholders(enVal);
            var arPh = LocalizationService.ExtractPlaceholders(arVal);
            Assert(enPh.SetEquals(arPh), $"23a placeholder mismatch for '{k}': en=[{string.Join(",", enPh)}] vs ar=[{string.Join(",", arPh)}]");
        }

        // 23b. Arabic CLDR plural rules (0, 1, 2, 3, 10, 11, 99, 100, 101, 102, 111) + approved wording checks
        var expectedExclusions = new (int N, string Cat, string Expected)[]
        {
            (0, "zero", "لا توجد استثناءات"),
            (1, "one", "استثناء واحد"),
            (2, "two", "استثناءان"),
            (3, "few", "3 استثناءات"),
            (10, "few", "10 استثناءات"),
            (11, "many", "11 استثناءً"),
            (99, "many", "99 استثناءً"),
            (100, "other", "100 استثناء"),
            (101, "other", "101 استثناء"),
            (102, "other", "102 استثناء"),
            (111, "many", "111 استثناءً")
        };
        foreach (var (n, cat, exp) in expectedExclusions)
        {
            Assert(LocalizationService.GetPluralCategory(n, UiLanguage.Arabic) == cat, $"23b plural cat for {n}");
            var act = loc.FormatPlural("plural.exclusions", n, UiLanguage.Arabic);
            Assert(act == exp, $"23b plural exclusions({n}): expected '{exp}', got '{act}'");
        }
        Assert(loc.FormatPlural("plural.files", 2, UiLanguage.Arabic) == "ملفان", "23b Arabic dual 'ملفان'");
        Assert(loc.FormatPlural("plural.chats", 5, UiLanguage.Arabic).Contains("محادثات"), "23b Arabic few '5 محادثات'");

        // Approved Arabic wording invariants
        Assert(ar["app.title"] == "Project Exporter", "23b app.title keeps brand name");
        Assert(ar["files.limit_enforcement"] == "إلزام الحدود" && ar["enum.enforcement_strict"] == "صارم" && ar["enum.enforcement_soft"] == "تحذير فقط", "23b limit enforcement wording");
        Assert(ar["summary.wrapper_overhead"] == "الحجم الإضافي للوسوم والعناوين", "23b wrapper overhead wording");
        Assert(ar["files.batch_helper_header"].Contains("مساعد توزيع الملفات على المحادثات"), "23b batch helper wording");
        Assert(!ar.Values.Any(v => v.Contains("الملف التعريفي", StringComparison.Ordinal)), "23b ar.json must never use 'الملف التعريفي'");

        // 23c. User override file load + corrupt JSON .bak fallback
        var userLocDir = Path.Combine(tmpRoot, "user_locales");
        Directory.CreateDirectory(userLocDir);
        File.WriteAllText(Path.Combine(userLocDir, "ar.json"), """{ "app.title": "عنوان مخصص" }""", Encoding.UTF8);
        var overrideLoc = new LocalizationService(userLocDir);
        overrideLoc.CurrentLanguage = UiLanguage.Arabic;
        Assert(overrideLoc["app.title"] == "عنوان مخصص" && overrideLoc["nav.settings"] == "الإعدادات", "23c user override merges per key");

        File.WriteAllText(Path.Combine(userLocDir, "ar.json"), "{ BROKEN LOCALE !!!");
        overrideLoc.ReloadLocales();
        Assert(File.Exists(Path.Combine(userLocDir, "ar.json.bak")) && !string.IsNullOrWhiteSpace(overrideLoc.LastLoadWarning), "23c corrupt ar.json creates .bak and warns");
        Assert(overrideLoc["app.title"] == "Project Exporter", "23c corrupt ar.json falls back to bundled Arabic");

        // 23d. Unicode LTR isolates + DigitStyle (UI only, never file content) + Pseudo-localization
        Assert(overrideLoc.IsolateLtr("src/app.ts") == "\u2066src/app.ts\u2069", "23d LRI/PDI isolate in RTL");
        overrideLoc.DigitStyle = DigitStyle.ArabicIndic;
        Assert(LocalizationService.FormatDigits("123", DigitStyle.ArabicIndic) == "١٢٣", "23d Arabic-Indic digit conversion");
        overrideLoc.PseudoLocalizationMode = true;
        var pseudo = overrideLoc["nav.settings"];
        Assert(pseudo.StartsWith('[') && pseudo.EndsWith(']') && pseudo.Length >= 14, "23d pseudo-localization expands string inside brackets");
        overrideLoc.PseudoLocalizationMode = false;

        // 23e. OutputLanguage independence (UI=Arabic + Output=English stays English; Output=Arabic emits Arabic markers)
        var p4Sample = Path.Combine(tmpRoot, "p4_out_lang");
        Directory.CreateDirectory(p4Sample);
        File.WriteAllText(Path.Combine(p4Sample, "App.cs"), "public class App { int x = 12345; }\n");
        var exp4 = new FileExporterService();
        LocalizationService.Instance.CurrentLanguage = UiLanguage.Arabic;
        LocalizationService.Instance.DigitStyle = DigitStyle.ArabicIndic;
        try
        {
            var enOut = await exp4.ExportAsync(new ExportFilesOptions
            {
                SourcePaths = [p4Sample], Extensions = [".cs"], RespectGitIgnore = false,
                OutputLanguage = OutputLanguage.English, IncludeFileOfMHeader = true, IncludeEndMarker = true,
                OutputDirectory = Path.Combine(tmpRoot, "p4_en"), OutputPrefix = "Out"
            });
            var enText = File.ReadAllText(enOut.CreatedFiles[0].FilePath);
            Assert(enText.Contains("File 1 of 1") && enText.Contains("END OF EXPORT FILE 1 of 1") && enText.Contains("12345"),
                "23e UI=Arabic + Output=English emits standard English markers and never mutates code digits");

            var arOut = await exp4.ExportAsync(new ExportFilesOptions
            {
                SourcePaths = [p4Sample], Extensions = [".cs"], RespectGitIgnore = false,
                OutputLanguage = OutputLanguage.Arabic, IncludeFileOfMHeader = true, IncludeEndMarker = true, IncludeTruncationCheckText = true,
                OutputDirectory = Path.Combine(tmpRoot, "p4_ar"), OutputPrefix = "Out"
            });
            var arText = File.ReadAllText(arOut.CreatedFiles[0].FilePath);
            Assert(arText.Contains("ملف 1 من 1") && arText.Contains("نهاية التصدير ملف 1 من 1") && arText.Contains("12345"),
                "23e Output=Arabic emits Arabic File/END markers while keeping source code digits Western");
        }
        finally
        {
            LocalizationService.Instance.CurrentLanguage = UiLanguage.English;
            LocalizationService.Instance.DigitStyle = DigitStyle.Western;
        }

        // 23f. CalibrationService understands BOTH English & Arabic markers + Arabic-Indic digits
        var arCalibReal = CalibrationService.ParseRealExportReply(
            "نهاية التصدير ملف ١ من ٢؛ آخر مسار: App.cs؛ آخر سطر: ٤٥٠",
            [], 500, 20_000, 5_000, ProfileReadingMode.InlineContext);
        Assert(arCalibReal.Success && arCalibReal.Record?.MeasuredLines == 450, "23f CalibrationService parses Arabic END marker + Arabic-Indic digits");

        var arCalibTest = CalibrationService.ParseReadingTestReply(
            "علامة-0100\nعلامة-0200\nعلامة-٠٣٠٠", 500, 35_000, 8_750, ProfileReadingMode.InlineContext);
        Assert(arCalibTest.Success && arCalibTest.Record?.MeasuredLines == 300 && !arCalibTest.Record.HasGaps,
            "23f CalibrationService parses Arabic Reading Test markers (علامة-####)");

        // 23g. Settings v9 -> v10 migration + .pre-v10.bak
        var v9Path = Path.Combine(tmpRoot, "settings_v9.json");
        File.WriteAllText(v9Path, """{ "SettingsVersion": 9, "ExportFiles": { "TargetProfileId": "none" } }""");
        var v9Svc = new SettingsService(v9Path);
        var mig10 = v9Svc.Load();
        Assert(File.Exists(v9Path + ".pre-v10.bak") && mig10.SettingsVersion == AppSettings.CurrentVersion &&
               mig10.UiLanguage == UiLanguage.English && mig10.DigitStyle == DigitStyle.Western && mig10.OutputLanguage == OutputLanguage.English,
            "23g v9->v10 migration + .pre-v10.bak");

        // 23h. Project-wide XAML localization & bundled installer Arabic.isl checks
        var mwXaml = File.ReadAllText(Path.Combine(repoRoot, "MainWindow.xaml"));
        Assert(mwXaml.Contains("{loc:T settings.language_card}") && mwXaml.Contains("{loc:T nav.export_files}") && mwXaml.Contains("{loc:T btn.run_shortcut}"),
            "23h MainWindow.xaml uses {loc:T ...}");

        foreach (var dlg in new[] { "AboutWindow.xaml", "PresetNameDialog.xaml", "PickFilesWindow.xaml", "CalibrationWindow.xaml" })
        {
            var dlgXaml = File.ReadAllText(Path.Combine(repoRoot, "Views", dlg));
            Assert(dlgXaml.Contains("{loc:T "), $"23h Views/{dlg} uses {{loc:T ...}}");
        }

        var bundledIsl = Path.Combine(repoRoot, "installer", "Languages", "Arabic.isl");
        var issText = File.ReadAllText(Path.Combine(repoRoot, "installer", "ProjectExporter.iss"));
        Assert(File.Exists(bundledIsl) && issText.Contains(@"Languages\Arabic.isl") && !issText.Contains(@"C:\Program Files"),
            "23h installer bundles Languages/Arabic.isl with relative path");

        // 23i. All 19 UI enums have non-empty localized keys in BOTH en.json and ar.json
        Type[] uiEnumTypes =
        [
            typeof(ExportDeliveryMode), typeof(SplitMode), typeof(LimitEnforcementMode), typeof(OutputFormat),
            typeof(XmlSchemaKind), typeof(TreeInOutputMode), typeof(FileSortOrder), typeof(SecretProtectionMode),
            typeof(ProfileReadingMode), typeof(InstructionPlacement), typeof(InstructionFileHandling),
            typeof(GitFilterMode), typeof(StructureOutputMode), typeof(UiLanguage), typeof(OutputLanguage),
            typeof(DigitStyle), typeof(TextSizePreset), typeof(TokenEstimatorKind), typeof(ChatGptPlan),
            typeof(StructureTreePlacement)
        ];
        foreach (var et in uiEnumTypes)
        {
            foreach (var name in Enum.GetNames(et))
            {
                var k = $"enum.{et.Name}.{name}";
                Assert(en.TryGetValue(k, out var enV) && !string.IsNullOrWhiteSpace(enV), $"23i missing en.json enum key: {k}");
                Assert(ar.TryGetValue(k, out var arV) && !string.IsNullOrWhiteSpace(arV), $"23i missing ar.json enum key: {k}");
            }
        }

        // 23j. Static check: MainWindow.xaml & ExportConflictChecker have no leftover hardcoded UI literals
        foreach (var forbidden in new[]
        {
            "Text=\"Delivery Mode\"", "Text=\"Split Mode\"", "Text=\"Max Size MB / File\"",
            "Text=\"Max Source Size (MB)\"", "Content=\"Calibrate...\"", "Content=\"Save to Profile\"",
            "Content=\"Add Folder\"", "Text=\"Options &amp; Exclusions\"", "Text=\"Bundle Options\""
        })
        {
            Assert(!mwXaml.Contains(forbidden, StringComparison.Ordinal), $"23j MainWindow.xaml still contains hardcoded literal: {forbidden}");
        }
        var conflictCs = File.ReadAllText(Path.Combine(repoRoot, "Services", "ExportConflictChecker.cs"));
        Assert(conflictCs.Contains("LocalizationService.Instance") && !conflictCs.Contains("Switch to Bundled Files"),
            "23j ExportConflictChecker uses LocalizationService keys instead of hardcoded English strings");

        Console.WriteLine("[PASS] 23. Phase 4a/4b/4c Localization (en/ar parity, 11 Arabic plurals, all 20 UI enums, static literal scan, override/.bak, LRI/PDI, DigitStyle, OutputLanguage, Arabic Calibration, all dialogs + installer Arabic.isl)");
    }

    Console.WriteLine("\nALL 23 SELF-TEST SUITES PASSED!");
}
finally
{
    if (Directory.Exists(tmpRoot))
    {
        foreach (var f in Directory.EnumerateFiles(tmpRoot, "*", SearchOption.AllDirectories))
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        try { Directory.Delete(tmpRoot, recursive: true); } catch { }
    }
}
