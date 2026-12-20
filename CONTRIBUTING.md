# Contributing to Project Exporter

Thank you for contributing to **Project Exporter** (published by **ByteCore**, repository: [Abdulrhman774/ProjectExporter](https://github.com/Abdulrhman774/ProjectExporter)).

## Development Setup
- **SDK**: .NET 8 SDK on Windows (`win-x64`)
- **Build**: `dotnet build ProjectExporter.csproj -c Release` (must compile with **0 warnings and 0 errors**)
- **Single-file EXEs**: run `build.bat` (self-contained) or `build-small.bat` (framework-dependent)
- **Installer & Portable ZIP**: run `build-installer.bat` (requires Inno Setup 6)

## Architecture Guidelines
- Keep exporter, parser, matcher, and calibration logic in pure C# under `Services/` and `Models/` with **zero WPF dependencies** so it remains directly unit-testable.
- Keep zero external NuGet dependencies unless strictly justified and offline-compatible.
- Do not commit build outputs (`bin/`, `obj/`, `publish/`, `dist/`) or large binaries.
- Update `CHANGELOG.md` and run all self-test suites before opening a pull request.
