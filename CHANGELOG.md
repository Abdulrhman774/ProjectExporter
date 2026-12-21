# Changelog

All notable changes to **Project Exporter** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).


## [Unreleased]

## [1.1.0] - 2026-12-21

### Added
- **Arabic / RTL interface** (English and العربية, live switch in **Settings** without restart): bundled `locales/en.json` + `locales/ar.json` with key parity, optional per-key user overrides in `%APPDATA%\ProjectExporter\locales\` (corrupt override files fall back safely with a `.bak` copy), Arabic plural rules, directional isolates for paths/numbers inside Arabic text, optional Arabic-Indic digits (UI only, never file content), and pseudo-localization for testing. Paths, globs, chips, code, logs and tree previews always stay left-to-right.
- Independent **Output language** (English or Arabic) for text sent to AI models (task templates, truncation-check sentence, `File N of M`, `END OF EXPORT` marker, batch messages). Calibration parsers understand both languages.
- Localized display names for every dropdown value (delivery mode, split mode, limit enforcement, formats, tree mode, ordering, secrets mode, reading mode, Git filter, etc.); saved JSON and CLI values keep their original names.
- **Selection model**: whatever you untick in **Scan & Preview** is respected by **Run**, **Export Selected**, **Export All** and **Raw Pack**. Two modes (*Exclusion*, default, flags `NEW` files; *Exact list*, used by **Pick Files**), a visible banner with **Review** / **Clear selection** (6-second Undo), per-root persistence in settings, presets and History, and CLI `--selection <file.json>`.
- **Exclusion Packs** (13 data-driven packs plus optional sub-packs, all editable via `packs.json`): safe root-anchored matching for ambiguous folder names, per-pack **Preview** before enabling, tagged chips, dismissible project-detection suggestions (never applied silently), CLI `--packs` / `--suggest-packs`, and a per-pack breakdown in the summary.
- **Effective settings** table (value + source: CLI / Manual / Preset / Default) and an inline **conflict checker** with one-click fixes (never silent overrides).
- Separate labeled controls for **Token Budget Preset**, **Max Tokens / File** and **Safety Margin (%)**, and unmistakable **Max Output File Size (MB)** vs **Max Source File Size to Read (MB)** fields.
- Bundled `installer/Languages/Arabic.isl` (Arabic installer wizard, attribution in `THIRD-PARTY-NOTICES.md`).
- `tests/ProjectExporter.UiTests`: renders every tab/dialog offscreen (English, Arabic, pseudo-localized; 100% and 150%), expands every expander, and fails on any untranslated Latin word outside a small documented allowlist. `scripts/privacy-check.ps1` now also scans PDF metadata.

### Changed
- **Target model is now optional.** New installs and **Reset** start with **None / Manual** (neutral defaults, no limits, no hidden behavior). A preset only pre-fills visible fields; precedence is CLI flag > your manual value > preset > factory default. A per-file limit you type is always enforced strictly unless you set **Limit enforcement** to *Soft*.
- One **Splitting, Ordering, Format & Tree** panel replaces duplicated controls; `Tree placement` and `Tree in output` merged into a single **Tree in output** setting; Raw Pack disables bundled-only controls with a visible note; the preset card is collapsed by default at the bottom of each tab.
- Terminology: *profile* is now *model preset* (`الإعداد المسبق للنموذج`) throughout the UI and docs.
- Retargeted to **.NET 10** (`net10.0-windows`), supported on Windows 10 1809+ and Windows 11 (Windows 11-only title-bar effects are guarded). Installer `MinVersion=10.0.17763`.
- Self-tests moved into `tests/ProjectExporter.SelfTests` (23 suites + golden snapshots) with synthetic, privacy-safe fixtures.
- Exclusion pack refinements: Docker keeps `.docker/` and plain `*.log` files, Java keeps `.mvn/`, Go uses `coverage.out` instead of `*.out`.
- `scripts/privacy-check.ps1` prints a clear notice when `.privacy-terms.local` is missing (built-in checks only) instead of reporting a plain pass.

### Fixed
- Selecting **Max Tokens / File** no longer shows a stale preset (e.g. "128k tokens") while the field is empty.
- Arabic UI: untranslated labels, tooltips, conflict messages, enum values, theme names and dialog text; clipped combo values; overlapping *UI Scale* header.

### Upgrading
- **Settings migrate automatically** (`settings.json` to the current schema, `profiles.json` to schema v4). Before the first migration the app creates one-time backups next to the originals: `settings.json.pre-v10.bak` and `profiles.json.pre-v4.bak`. Corrupt `profiles.json`, `packs.json` or locale override files are preserved as `*.bak` and the app falls back to built-in defaults.
- **Existing users keep their selected profile/preset.** New installs and **Reset** start with **None / Manual**.
- The self-contained exe and the installer need nothing else. The small build (`publish-small`) requires the **.NET 10 Desktop Runtime**.
- The installer and exe are **unsigned**: Windows SmartScreen will warn on first run (More info, then Run anyway). Verify the file against `SHA256SUMS.txt` from the release.
- Note: release `v1.0.1` was never tagged on GitHub; 1.1.0 follows the published `v1.0.0` tag.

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

[1.1.0]: https://github.com/Abdulrhman774/ProjectExporter/releases/tag/v1.1.0
[1.0.0]: https://github.com/Abdulrhman774/ProjectExporter/releases/tag/v1.0.0
