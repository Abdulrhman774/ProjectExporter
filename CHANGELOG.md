# Changelog

All notable changes to **Project Exporter** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- **Phase 1a (Optional Profiles & Zero Hidden Effects)**:
  - Added `"None / Manual"` (`id: "none"`) as the neutral default for new installs and Reset (existing users keep their current profile on upgrade).
  - Removed all hardcoded `profileId` branches from `FileExporterService`; every profile behavior is now an explicit, clonable setting (`LimitEnforcement`, `IncludeProfileTagInFilename`, `SkipExecutableScripts`, `WriteManifestFile`, `SingleUserMessageTaskStyle`, `TaskAnchorPrefix`, `XmlSchemaKind.GeminiPromptContext`, `SortOrder` manual override).
  - Rule A: Any manually typed per-file limit (UI or CLI) is now always enforced strictly unless `LimitEnforcement` is explicitly set to `SoftWarningsOnly` (`--limit-enforcement soft`).
  - Merged `TreePlacement` + `TreeInOutput` into a single `TreeInOutput` setting (with safe `settings.json` v6→v7 and `profiles.json` v3→v4 migrations, plus automatic one-time `settings.json.pre-v7.bak` and `profiles.json.pre-v4.bak` backups created before upgrading existing user files).
  - Added `ExportConflictChecker` (6 non-blocking conflict rules) and `BuildEffectiveSettings` source attribution, plus golden-file snapshot regression tests under `tests/ProjectExporter.SelfTests/GoldenSnapshots/`.
- **Phase 1b (Consolidated UI, Effective Settings & Inline Conflict Checker)**:
  - Replaced duplicated splitting/format/tree/limit controls with one single **Splitting, Ordering, Format & Tree** panel (removed deprecated `TreePlacement` and duplicate `MaxTokens`/`MaxSizeMb` fields).
  - Selecting **Raw Pack** now disables bundled-only splitting/format/wrapper controls with a visible `"Applies to Bundled Files only"` note.
  - Visually separated info-only **Chat Planning Hints** (`Max Files / Chat`, `Max Total KB / Chat`, `Max Total Tokens / Chat`) so they are clearly distinct from per-file splitting limits.
  - Collapsed the **Target Model Profile** card by default (`Target Model Profile: <name> (optional preset)`) on all tabs, while keeping the top clickable summary bar that expands and scrolls directly to it.
  - Added an inline **Conflict Checker** warning panel with one-click fix buttons and a live read-only **Effective Settings** table (`Category`, `Setting`, `Effective Value`, `Source`: `CLI flag` / `Manual` / `Profile` / `Default`).
  - Added `auto`/`manual` badges and `↺` reset arrows to `Limit Enforcement`, `XML Schema`, `File Ordering`, `Include profile tag`, `Skip executable scripts`, `Write MANIFEST.md`, `END OF EXPORT marker`, and `Truncation check`.
- **Phase 2 (Unified Scan & Preview Selection Model)**:
  - **Run (`Ctrl+R`)**, **Export Selected**, **Export All**, **Raw Pack**, and **Headless CLI** now all use the same `SelectionResolver`. Unticking files in Scan & Preview is respected by Run.
  - Per-root path-based selections with two switchable modes: **Exclusion mode** (default — fresh walk minus manual exclusions; new files on disk are included and flagged `NEW`) and **Exact list mode** (used by **Pick Files** and Preview's `"Use exactly these files"` — only listed files are exported; missing files are reported cleanly without crashing).
  - Added an **Active Selection Banner** on Export Files and Export All (visible only when a selection is active) with mode toggle, **Review**, and **Clear selection** (with 6-second Undo / `Ctrl+Z`).
  - Enhanced Scan & Preview with `NEW` / `Excluded` flags, filter dropdown (`All`, `Only Manual Exclusions`, `Only NEW`), `"Use exactly these files"`, `"Export selection.json"`, and an `"out of date"` indicator with `[Re-scan]` when filters change.
  - Added CLI `--selection <file.json>` flag, `settings.json` v7→v8 migration (with one-time `settings.json.pre-v8.bak` backup and 30-day stale-root pruning), Preset/History selection persistence, summary metrics (`Manual Exclusions`, `New Files Included`, `Missing Files`), and Exact-mode awareness in **Effective Settings** and **Conflict Checker**.
- **Phase 3 (Safer Exclusion Packs) & PDF Metadata Privacy Guard**:
  - Added 13 data-driven **Exclusion Packs** (+ 3 optional OFF-by-default sub-packs: `Angular / JS Tests`, `VS Code Settings (.vscode)`, `SVG & Vendor Libs (wwwroot/lib)`) stored in embedded `packs.json` + optional user `%APPDATA%\ProjectExporter\packs.json` (with `.bak` fallback on corrupt JSON).
  - Safe matching: ambiguous names (`bin`, `env`, `venv`, `build`, `out`, `dist`, `target`, `tmp`, `temp`, `logs`, `volumes`) are excluded only when anchored at the project root AND confirmed by a marker file (or `pyvenv.cfg`); `.NET` omits bare `packages`; lock files live exclusively in `All Lock Files`; `Generic Build / Cache / Logs` is suggest-only.
  - Added compact **Exclusion Packs** UI with exact-entry tooltips, per-pack **Preview** (shows files & KB before enabling), read-only `[Pack Name]` tagged chips, Clear + Undo support, and a dismissible **Project Detection** banner (remembered per root; never auto-applied).
  - Added CLI `--packs id1,id2` and `--suggest-packs`, `settings.json` v8→v9 migration (`.pre-v9.bak`), per-pack summary breakdown (`Excluded by Packs: N (Pack: count)`), and manual-include override reporting.
  - Extended `scripts/privacy-check.ps1` to scan PDF Info dictionary and XMP metadata (including UTF-16BE/hex encoded strings).
  - Refined Exclusion Packs: Docker keeps `.docker/` and plain `*.log`, Java keeps `.mvn/`, Go replaces `*.out` with `coverage.out`.
- **Phase 4a (Arabic/RTL Localization Infrastructure, Main Window & Settings)**:
  - Added `LocalizationService` with bundled `locales/en.json` + `locales/ar.json` (key parity verified), optional user overrides in `%APPDATA%\ProjectExporter\locales\` (with `.bak` fallback on corrupt JSON), Arabic CLDR plural rules (`zero`/`one`/`two`/`few`/`many`/`other`), Unicode LRI/PDI isolates, and pseudo-localization testing mode.
  - Added live **Interface Language** switch (`English` | `Arabic`) with instant RTL `FlowDirection` mirroring (keeping paths, globs, chips, code, logs, tree preview, and hex inputs LTR), **UI Number Format** (`Western` | `ArabicIndic`, UI-only), and independent **Output Language** (`English` | `Arabic`) for AI prompt headers, `File N of M`, `END OF EXPORT` markers, truncation-check sentences, and Batch Helper messages.
  - Extended `CalibrationService` to parse both English and Arabic markers (`نهاية التصدير`, `علامة-####`) and Arabic-Indic digits.
  - Bumped `settings.json` v9→v10 (with automatic one-time `settings.json.pre-v10.bak` backup).
- **Phase 4b (Complete Dialog Localization, Bundled Installer `Arabic.isl` & Visual UI Tests)**:
  - Completed Arabic/RTL localization across all secondary dialogs (`AboutWindow`, `PresetNameDialog`, `PickFilesWindow`, `CalibrationWindow`, `ToastWindow`) and inner `MainWindow` panels with consistent Modern Standard Arabic terminology (`Project Exporter`, `إلزام الحدود`, `الحجم الإضافي للوسوم والعناوين`, `الإعداد المسبق للنموذج`, `مساعد توزيع الملفات على المحادثات`).
  - Bundled `installer/Languages/Arabic.isl` inside the repo referenced by relative path in `installer/ProjectExporter.iss` (with attribution in `THIRD-PARTY-NOTICES.md`), eliminating machine-dependent installer paths.
  - Added `tests/ProjectExporter.UiTests` (`net10.0-windows` WPF `RenderTargetBitmap` test project) rendering all windows in English, Arabic RTL, and Pseudo-localization at 90%/100%/150% scale to a temp folder outside the repo.
- **Phase 4c (Complete Arabic UI Coverage, Localized Enums, Layout Polish & Runtime Visual-Tree Scanner)**:
  - Added `EnumDisplayConverter` and `LocalizedEnumItemTemplate` so all 20 UI enum types render human-readable localized names in both English and Arabic (while keeping saved JSON and CLI flags unchanged).
  - Localized all remaining controls, tooltips, `ExportConflictChecker` messages, `Effective Settings` rows, built-in preset display names/descriptions, theme/accent swatches, `ChipInputControl` buttons, and secondary dialog code-behind strings.
  - Replaced the cramped unlabeled token-limit row with three separately labeled fields (**Token Budget Preset**, **Max Tokens / File**, **Safety Margin (%)**), cleared `SelectedTokenBudgetPreset` whenever `Max Tokens / File` is empty, and clarified **Max Output File Size (MB)** vs **Max Source File Size to Read (MB)**.
  - Fixed `UI Scale` header overlap in Settings and upgraded `ProjectExporter.UiTests` with live offscreen rendering, full-height scrollable screenshots, BiDi checks, and a runtime Arabic literal scanner asserting 0 untranslated strings across every expanded tab and dialog.
- Retargeted project and self-tests to **.NET 10** (`net10.0-windows` / `net10.0`).
- Hardened **Windows 10 1809+ (build 17763+)** compatibility: guarded Windows 11-only rounded-corner DWM attribute (`DWMWA_WINDOW_CORNER_PREFERENCE`, build 22000+), added Win10 1809–1909 dark title bar fallback (attribute `19` vs `20`), and set `MinVersion=10.0.17763` in `installer/ProjectExporter.iss`.
- Moved the 18-suite self-test harness into the repository at `tests/ProjectExporter.SelfTests/` using relative paths and synthetic privacy-safe fixtures only.

## [1.0.1] - 2026-12-20

### Security / Privacy
- Privacy hardening: removed build paths from binaries (`Deterministic=true`, `PathMap`, `IncludeSourceRevisionInInformationalVersion=false`, `DebugType=none`), and added local privacy-check guard script (`scripts/privacy-check.ps1`).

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

[1.0.1]: https://github.com/Abdulrhman774/ProjectExporter/releases/tag/v1.0.1
[1.0.0]: https://github.com/Abdulrhman774/ProjectExporter/releases/tag/v1.0.0
