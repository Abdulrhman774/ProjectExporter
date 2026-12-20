using System.IO;

namespace ProjectExporter.Models;

public sealed record ExtensionOption(string Label, IReadOnlyList<string> Extensions)
{
    public override string ToString() => Label;
}

public static class Defaults
{
    public static readonly IReadOnlyList<ExtensionOption> QuickExtensionOptions =
    [
        new("★ ASP.NET + Angular (Full Stack)", [".cs", ".ts", ".html", ".scss", ".css", ".json", ".csproj", ".razor", ".sql"]),
        new("★ ASP.NET Core Backend", [".cs", ".csproj", ".json", ".sln", ".sql", ".razor", ".cshtml"]),
        new("★ Angular Frontend", [".ts", ".html", ".scss", ".css", ".json"]),
        new(".cs  —  C# (ASP.NET Core)", [".cs"]),
        new(".ts  —  TypeScript (Angular)", [".ts"]),
        new(".html  —  Angular Templates / HTML", [".html"]),
        new(".scss  —  Angular Styles (SCSS)", [".scss"]),
        new(".css  —  Stylesheets (CSS)", [".css"]),
        new(".json  —  JSON (appsettings / package / angular.json)", [".json"]),
        new(".csproj  —  .NET Project File", [".csproj"]),
        new(".razor  —  Razor / Blazor Component", [".razor"]),
        new(".cshtml  —  ASP.NET Razor View", [".cshtml"]),
        new(".sql  —  SQL Script", [".sql"]),
        new(".sln  —  Visual Studio Solution", [".sln"]),
        new(".js  —  JavaScript", [".js"]),
        new(".http  —  ASP.NET HTTP Request File", [".http"]),
        new(".xml  —  XML", [".xml"]),
        new(".config  —  Configuration File", [".config"]),
        new(".yml  —  YAML (CI / Docker)", [".yml"]),
        new(".yaml  —  YAML", [".yaml"]),
        new(".md  —  Markdown", [".md"])
    ];

    public static readonly IReadOnlyList<string> ExcludedDirectories =
    [
        "node_modules", ".git", ".svn", ".hg", "bin", "obj", "dist", "build", "out",
        ".next", ".nuxt", ".output", "coverage", ".turbo", ".cache", ".parcel-cache",
        ".idea", ".vs", "__pycache__", ".pytest_cache", "venv", ".venv"
    ];

    public const double DefaultMaxFileSizeMb = 5.0;
    public const int DefaultOutputFileCount = 1;
    public const string DefaultOutputPrefix = "Export";
    public const string PublisherName = "ByteCore";
    public const string RepositoryUrl = "https://github.com/Abdulrhman774/ProjectExporter";

    public static string GetAppDataDirectory()
    {
        var overrideDir = Environment.GetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDir))
            return Path.GetFullPath(overrideDir.Trim());

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "ProjectExporter");
    }

    public static string GetDefaultExportFilesDirectory()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        if (string.IsNullOrWhiteSpace(desktop))
        {
            desktop = Environment.CurrentDirectory;
        }
        return Path.Combine(desktop, "ExportedTxt");
    }

    public static string GetDefaultStructureOutputFile()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        if (string.IsNullOrWhiteSpace(desktop))
        {
            desktop = Environment.CurrentDirectory;
        }
        return Path.Combine(desktop, "Project-Structure.txt");
    }

    public static List<Preset> CreateDefaultPresets() =>
    [
        new Preset
        {
            Name = ".NET Project",
            Extensions = [".cs", ".csproj", ".xaml", ".json", ".sln"],
            ExcludedDirectories = [.. ExcludedDirectories, "packages", "TestResults"],
            ExcludedFiles = ["appsettings.Development.json"],
            MaxFileSizeMb = 5.0,
            OutputFileCount = 2,
            OutputPrefix = "DotNetExport",
            MaxDepth = null,
            IncludeFiles = true
        },
        new Preset
        {
            Name = "React / TypeScript",
            Extensions = [".ts", ".tsx", ".js", ".jsx", ".css", ".scss", ".json", ".html"],
            ExcludedDirectories = [.. ExcludedDirectories, ".storybook"],
            ExcludedFiles = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml"],
            MaxFileSizeMb = 5.0,
            OutputFileCount = 2,
            OutputPrefix = "ReactExport",
            MaxDepth = null,
            IncludeFiles = true
        }
    ];
}
