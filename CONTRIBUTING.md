# Contributing to Project Exporter

Thank you for contributing to **Project Exporter** (published by **ByteCore**, repository: [Abdulrhman774/ProjectExporter](https://github.com/Abdulrhman774/ProjectExporter)).

## Development Setup
- **SDK**: .NET 10 SDK (or newer) on Windows 10 (1809+) / Windows 11 (`win-x64`)
- **Build**: `dotnet build ProjectExporter.csproj -c Release` (must compile with **0 warnings and 0 errors**)
- **Self-Tests**: `dotnet run --project tests/ProjectExporter.SelfTests`
- **Single-file EXEs**: run `build.bat` (self-contained) or `build-small.bat` (framework-dependent)
- **Installer & Portable ZIP**: run `build-installer.bat` (requires Inno Setup 6)

## Architecture Guidelines
- Keep exporter, parser, matcher, and calibration logic in pure C# under `Services/` and `Models/` with **zero WPF dependencies** so it remains directly unit-testable.
- Keep zero external NuGet dependencies unless strictly justified and offline-compatible.
- Do not commit build outputs (`bin/`, `obj/`, `publish/`, `dist/`) or large binaries.
- **Privacy Guard**: Copy `.privacy-terms.local.example` to `.privacy-terms.local` (gitignored) and add any local machine/private terms you want blocked. Run `.\scripts\privacy-check.ps1` before opening a PR or releasing; it scans the working tree, full Git history, and built artifacts in both ASCII and UTF-16.
- Update `CHANGELOG.md` and run all self-test suites before opening a pull request.
