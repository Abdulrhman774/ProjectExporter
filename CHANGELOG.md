# Changelog

All notable changes to **Project Exporter** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-20

### Added
- **Standalone Windows 11 WPF Desktop App** (.NET 8, single-file `win-x64` EXE, no console window, zero external NuGet dependencies).
- **Export Files**: iterative directory walker, `.gitignore` + `.git/info/exclude` support, wildcard/glob exclusions and inclusions, binary/large/symlink skipping, encoding auto-detection (UTF-8, UTF-16, Windows-1252), line-safe multi-part splitting (`File N of M`), and Dry Run / Scan & Preview (`Ctrl+P`).
- **Export Structure**: Unicode tree export with optional **Advanced Options** (per-node size/line/token metrics, Git status markers & filters, interactive **Pick Files** tri-state tree handoff, approximate **Code Outline** mode for C#/TS/JS/Angular/Python/Java/Go/Rust/PHP, big-folder collapsing, Insights report, and profile-aware tree splitting).
- **Export All**: one-click combined tree + source export.
- **Target Model Profiles & Empirical Reading Modes**:
  - Built-in profiles (DeepSeek, Gemini, ChatGPT, Manus, Claude, Generic, Custom) + full custom model CRUD (Add, Rename, Duplicate, Delete, Import/Export JSON, `Save to Profile`, `Reload profiles`, external-edit file watcher, and corrupt-file `.bak` recovery).
  - Reading Modes (`InlineContext`, `SandboxTool`, `IdeAgent`), **Raw Pack** folder + `.zip` delivery (`MANIFEST.md` + `TASK.md`, copies-only secret redaction), Tree Budget (`DirectoriesOnlyWithCounts` 10% cap + separate/split `TREE.md`), `END OF EXPORT` truncation markers, and **Calibration Tools** (marker/path/line parser, App Banner `%` calculator, and Reading Test generator).
  - Optional info-only chat caps (`Max Files/Chat`, `Max Total KB/Chat`, `Max Total Tok/Chat`), Big Export warnings, and an opt-in collapsed **Batch Helper** (`Group by Chat Cap`, `Group by total size`, manual group folders & copyable part messages).
- **Secrets Protection & Cleanup**: best-effort filename + content secret detection/redaction, string-aware comment stripping, whitespace/blank-line cleanup, duplicate & minified file detection.
- **Appearance & UX**: 9 instant themes (including **Burgundy**, Dark, Light, Follow System, Midnight Blue, Forest Green, Amethyst Purple, Sunset Amber, Slate Gray), custom accent color picker, 90%–150% UI scale (`Ctrl+Plus`/`Ctrl+Minus`/`Ctrl+0`), instant Clear + Undo (`Ctrl+Z`), History (last 50 exports), Watch mode, CLI headless mode (`--silent --run`), single-instance forwarding, and per-user Windows Explorer right-click integration.
- **Installer & Bilingual Documentation**: Inno Setup 6 installer (`ProjectExporter-Setup-1.0.0.exe`), portable ZIP, SHA-256 checksums, and complete English + Arabic user guides (`docs/USER_GUIDE.en.md` and `docs/USER_GUIDE.ar.md`).

[1.0.0]: https://github.com/Abdulrhman774/ProjectExporter/releases/tag/v1.0.0
