# Project Exporter — User Guide (English)

**Version**: `1.1.0` · **Publisher**: ByteCore · **Platform**: Windows 10 (1809+) / Windows 11 (`win-x64`) · **Repository**: [Abdulrhman774/ProjectExporter](https://github.com/Abdulrhman774/ProjectExporter)

---

## 1. What Project Exporter Is & Why It Exists

When you paste or upload a software project to an AI chat app (Claude, ChatGPT, Gemini, DeepSeek, Manus, or others), three problems happen fast:
1. **Wasted tokens**: build outputs (`bin/`, `obj/`, `node_modules/`), lock files, minified bundles, and binaries burn context space without helping the model.
2. **Silent truncation**: some chat apps quietly cut off uploaded text past a product-specific cap without telling you clearly where they stopped.
3. **Wrong format for the tool**: some models work best with clean XML/Markdown bundles, while sandboxed models with code tools (ChatGPT, Manus, Claude with file tools) read a **Raw Pack** folder/ZIP directly with zero wrapper overhead.

**Project Exporter** is a standalone Windows desktop app (no PowerShell window, no console prompts) that lets you control **exactly** which files leave your machine, strip noise and secrets, format and split cleanly per target model, and verify whether the model actually read everything.

---

## 2. Installation, Updating, Uninstalling & Data Locations

### Install Options
- **Windows Installer (`ProjectExporter-Setup-1.1.0.exe`)**:
  - Installs per-user by default (`%LOCALAPPDATA%\Programs\ByteCore\ProjectExporter`) with an option to install for all users.
  - Creates Start Menu shortcuts (including shortcuts to both User Guides), optional Desktop shortcut, and optional Windows Explorer right-click menu integration.
  - Supports **English** (default) and **Arabic** installer languages.
- **Portable ZIP (`ProjectExporter-1.1.0-portable.zip`)**:
  - Extract anywhere and double-click `ProjectExporter.exe`. No installation required; requires no separate .NET runtime (self-contained `win-x64`).
- **Small EXE (`publish-small\ProjectExporter.exe`)**:
  - Under 1 MB, but requires the **.NET 10 Desktop Runtime** installed on Windows 10 (1809+) or Windows 11.

> **Windows SmartScreen Note**: Because the `1.1.0` release is currently unsigned, Windows SmartScreen may show *"Windows protected your PC"*. Click **More info → Run anyway** after verifying the file's SHA-256 hash against `SHA256SUMS.txt` from the GitHub Release.

### What's New in 1.1.0
- **Full Arabic / RTL UI** (`English` | `العربية`, instant live switch) with localized dropdown labels for all 20 enum types, optional Arabic-Indic UI digits, independent **Output Language**, and bundled Arabic installer (`Arabic.isl`).
- **Optional Model Presets & Unified Panel**: New installs and **Reset** start on **None / Manual**; one **Splitting, Ordering, Format & Tree** panel with separate **Token Budget Preset**, **Max Tokens / File**, **Safety Margin (%)**, **Max Output File Size (MB)** vs **Max Source File Size to Read (MB)**, **Effective Settings** table, and inline **Conflict Checker**.
- **Unified Selection & Safer Exclusion Packs**: Scan & Preview selections apply to **Run**, **Export All**, and **Raw Pack**; 13 data-driven **Exclusion Packs** (`packs.json`) with per-pack **Preview** and project detection.
- **.NET 10 & Windows 10 1809+** support.

### Updating & Uninstalling
- **Updating**: Run the newer installer directly — it upgrades in place without deleting your settings, profiles, or export history.
- **Uninstalling**: Use Windows *Apps & Features* or the Start Menu uninstaller. It automatically removes any HKCU Explorer right-click menu entries and asks whether to delete `%APPDATA%\ProjectExporter` (**default: No**, keeping your settings and profiles safe).

### Where Your Data Lives
All configuration stays locally in `%APPDATA%\ProjectExporter\`:
- `settings.json` — app settings, window layout, themes, presets, and history.
- `profiles.json` — editable Target Model Profiles and calibration records.
- `logs\` — rolling daily log files.
- `cache\` — incremental export hash cache.

*(Advanced: set environment variable `PROJECTEXPORTER_DATA_DIR` or pass `--data-dir "<path>"` to store data in a custom folder.)*

---

## 3. Quick Start in 5 Steps

Example: exporting an ASP.NET Core + Angular repository (`D:\Work\ShopApp`) for DeepSeek.

1. **Add your project**: Open the **Export Files** tab and drag-and-drop `D:\Work\ShopApp` into **Source Paths** (or click **Add Folder**).
2. **Pick extensions**: In the **Extensions** dropdown, pick `★ ASP.NET + Angular (Full Stack)` (or type custom extensions). `.gitignore` and default exclusions (`node_modules`, `bin`, `obj`, `dist`, `.git`) are already ON.
3. **Choose a Target Model Profile**: Click the top summary bar (or scroll to the bottom **Target Model Profile** card) and select **DeepSeek**. Notice that `Reading Mode = InlineContext`, `Tree in Output = DirectoriesOnlyWithCounts`, `END OF EXPORT marker`, and `Truncation check sentence` auto-configure with `auto` badges.
4. **Preview first (`Ctrl+P`)**: Click **Scan & Preview** to inspect the exact file list, estimated tokens, and any secret/noise warnings. Uncheck anything you don't need.
5. **Export (`Ctrl+R`)**: Click **Export Selected** (or **Run**). Click **Open output folder** or **Copy file(s) as attachment** to paste straight into your chat app.

---

## 4. Tab-by-Tab Walkthrough

### Export Files
- **Source Paths**: Add folders/files, paste/type a manual path (validated on disk), drag-and-drop from Explorer, or clear all with instant Undo (`Ctrl+Z`). Git repos show branch and dirty (`*`) badges.
- **Filters, Exclusions & Exclusion Packs**: Chip inputs with paste-splitting (`node_modules, dist, .git`), instant `✕` Clear + Undo, separate `↺ Defaults` for Excluded Directories, wildcard globs (`*.min.js`, `**/generated/**`), optional **Include only paths matching** globs, **Respect `.gitignore`** (root, nested subdirectories, and `.git/info/exclude`), and additive **Exclusion Packs** (data-driven via `%APPDATA%\ProjectExporter\packs.json`) with per-pack **Preview** (files & KB before enabling), `[Pack Name]` tagged chips, and a dismissible **Project Detection** banner that never auto-applies silently. Manually re-included files in the Selection model stay included even if an active pack would exclude them.
- **Output, Format, Split, Cleanup & Git**: Choose format, sorting (`ByPath`, `ByImportance`, `BySizeDescending`, `ByExtension`), cleanup/minify toggles, duplicate/minified skipping, Git filter modes (`All`, `Changed`, `Staged`, `SinceRef`, `LastNCommits`, optional `git diff`), and incremental `"Re-export only if changed"` or **Watch mode**.
- **Scan & Preview (`Ctrl+P`) & Unified Selection Model**: Sortable DataGrid with search box, filter (`All` / `Only Manual Exclusions` / `Only NEW`), `NEW` / `Excluded` flags, suspicious-row tooltips, right-click *Exclude folder* / *Exclude extension*, `"Use exactly these files"`, and `"Export selection.json"`. Unticking files is stored per source root and respected identically by **Run (`Ctrl+R`)**, **Export Selected**, **Export All**, and **Raw Pack**:
  - **Exclusion mode** *(default)*: fresh walk minus manual exclusions; new files added on disk are included automatically and flagged `NEW`.
  - **Exact list mode** *(also used by Pick Files)*: only the listed files are exported; new files are not added, and missing files are reported cleanly without errors.
  - When a selection is active, an **Active Selection Banner** appears with `[Mode: Exclusion/Exact]`, `[Review]`, and `[Clear selection]` (with 6-second Undo / `Ctrl+Z`). Changing filters marks Preview out of date with a `[Re-scan]` button while preserving your path decisions. Selections are saved per root in `settings.json` (stale removed roots pruned after 30 days), presets, and History.

### Export Structure
- By default produces a clean Unicode tree (`├── `, `└── `, `│   `, UTF-8 with BOM) with a live preview pane and **Copy** button.
- Expanding **Advanced options** (collapsed and OFF by default) unlocks:
  - **Metrics**: per-node size, line count, and estimated tokens (folders show totals; binaries show size only).
  - **Git markers & filters**: `[M]`, `[A]`, `[D]`, `[R]`, `[?]`, optional `[!]` ignored, folder `[*]` marker, and Git change filters.
  - **Pick Files (`Pick Files...`)**: interactive searchable tree with tri-state folder checkboxes and **Send Selection to Export Files**.
  - **Code Outline mode**: lists top-level declarations (namespaces, classes, interfaces, enums, functions, methods) with signatures and line numbers (no bodies) for C#, TypeScript/JavaScript (including Angular `@Component` selectors), Python, Java, Go, Rust, and PHP. *(Approximate extractor, not a full compiler AST parser.)*
  - **Collapse big folders** (e.g. `folder/ … 300 files (4.2 MB)`) & **Excluded folders summary**.
  - **Insights report**: top 10 largest files, token-heavy folders, empty folders, SHA-256 duplicates, long files, and generated/minified files.
  - **Profile-aware tree splitting**: splits long trees at folder boundaries with `File N of M` headers when a line limit is active.

### Export All
- Combines **Export Structure** and **Export Files** in one click using your shared paths, exclusions, `.gitignore`, and active profile.

### History
- Stores the last 50 exports (timestamp, tool, roots, preset/profile, file count, estimated tokens, output folder). Double-click to open the output folder or click **Re-run with same settings**.

### Settings
- **Language, Output Language & Digits**: Live **Interface Language** switch (`English` | `Arabic`) with instant RTL mirroring across the main window and all dialogs (`About`, `Calibration`, `Pick Files`, `Save Preset`, `Toast`) while keeping paths, globs, chips, logs, and tree previews LTR; optional user locale overrides in `%APPDATA%\ProjectExporter\locales\`; **UI Number Format** (`Western` default or `ArabicIndic`, UI only — never modifies exported code); and an independent **Output Language** (`English` default or `Arabic`) for AI prompt headers (`File N of M`, `END OF EXPORT` markers, truncation check, Batch Helper messages). The installer bundles both English and Arabic wizard languages (`installer/Languages/Arabic.isl`).
- **Appearance**: 9 themes (**Burgundy**, Dark, Light, Follow System, Midnight Blue, Forest Green, Amethyst Purple, Sunset Amber, Slate Gray), custom accent hex color, Text Size presets, 90%–150% UI Scale, UI font, and monospace Log/Preview font & size.
- **Defaults & Performance**: default output directory, token estimator, max scan parallelism, confirm overwrite, auto-open output folder, minimized toast notification.
- **Windows Explorer Integration**: one-click add/remove per-user right-click menu (`HKCU\Software\Classes`, no admin required).
- **Reset**: reset individual settings or **Reset All Settings**, and open the log folder (`%APPDATA%\ProjectExporter\logs\`).

---

## 5. Target Model Profiles in Depth

### Why Chat Apps Truncate (Reading Modes)
A model's published API context window (e.g. 128k or 1M tokens) is **not** always what its consumer web/desktop chat app feeds from an uploaded file:
- **`InlineContext`** *(DeepSeek chat, Gemini app, Generic)*: the chat app extracts text from your attachment and injects it into the prompt, silently truncating past a product-specific cap. Per-file limits are enforced **strictly**, importance ordering is ON, `END OF EXPORT` markers are ON, and the inline tree in file 1 is capped to **10% of the line limit** (with the full tree in `TREE.md`).
- **`SandboxTool`** *(ChatGPT, Manus, Claude with file tools)*: the chat app stores your upload in a sandbox and reads it using code tools (search/parse/count). Per-file limits act as **soft informational warnings**, and **Raw Pack** ZIP is recommended.
- **`IdeAgent`**: reads your workspace directly; use Raw Pack or a plain structure tree.

### Editable Limits, Consolidated Panel, Effective Settings & Conflict Checker
- All splitting, ordering, format, XML schema, delivery mode (`BundledFiles` vs `RawPack`), single **Tree in Output** mode, limit enforcement (`Strict` vs `SoftWarningsOnly`), and per-file limits live in one **Splitting, Ordering, Format & Tree** panel (no duplicate controls).
- Switching to **Raw Pack** disables bundled-only splitting/format/wrapper controls with a visible note (*"Applies to Bundled Files only"*).
- **Chat Planning Hints** (**Max Files / Chat**, **Max Total KB / Chat**, **Max Total Tokens / Chat**) are visually separated and **info-only**: outputs always remain **flat** in one folder unless you explicitly open and click buttons in the collapsed **Batch Helper**.
- The **Target Model Profile** card is collapsed by default (`Target Model Profile: <name> (optional preset)`) at the bottom of the form; click the compact summary bar at the top to expand and jump to it. New installs and Reset default to **None / Manual** (no profile effects).
- Inside the Profile card, the **Effective Settings** table shows every resolved option and its exact source (`CLI flag`, `Manual`, `Profile: <name>`, or `Default`), and inline **Conflict Checker** banners flag contradictory combinations with one-click fixes (never silent overrides).
- Changing any profile-controlled field flips its badge from `auto` to `manual` with a `↺` reset arrow. Any per-file limit you type manually (in UI or CLI) is enforced **strictly** unless you explicitly set Limit Enforcement to `SoftWarningsOnly`. Click **Save to Profile** to persist your edits (including Description & Tooltip Notes) into `profiles.json` and mark limits as verified.
- Before migrating older `settings.json` or `profiles.json` schemas, the app automatically saves one-time backups (`settings.json.pre-v10.bak` and `profiles.json.pre-v4.bak`) in `%APPDATA%\ProjectExporter\`. Existing users keep their selected model preset; new installs and Reset start with **None / Manual**.
- Click **+ Add Model**, **Rename**, **Duplicate**, **Delete**, **Import**, **Export**, **profiles.json**, **Reload profiles** (also auto-detected by a file watcher), or **Restore built-in** (preserves your custom models).

### Rough Built-In Defaults & Calibration
Built-in limits are **rough starting defaults** (marked `unverified (rough 2026-12-20)`) based on real chat-app observations — vendor limits change frequently, so always calibrate for your own account:
- Click **Calibrate...** on any profile:
  1. **Calibrate from Last Export**: paste the model's reply to the truncation check (`END OF EXPORT` marker, last visible file path, or bare line number).
  2. **App Banner %**: if the chat app displayed a banner like *"can only read 6%"*, tick which output files you attached, enter `6`, and calculate the exact chat capacity.
  3. **Reading Test File**: generate a 300 / 900 / 2000 / 5000-line file with `MARKER-0100`, `MARKER-0200`, … every 100 lines, copy the prompt, upload, and paste the reply (also detects skipped middle sections as `[GAPS]`).
- Click **Apply Safe Limit (measured × 0.8)** to store the `measured (yyyy-MM-dd)` badge, record it in **Calibration History**, and apply safe 80% limits.

---

## 6. Output Formats & When to Use Each

- **Raw Pack (`Delivery Mode = RawPack`)**: Copies selected files preserving original relative paths + `MANIFEST.md` + optional `TASK.md` + optional `.zip`. **Best for ChatGPT, Manus, and any `SandboxTool` / `IdeAgent` workflow** (zero wrapper overhead).
- **XML (`ClaudeDocuments` or `SimpleFileTags`)**: Clean structural boundaries (`<document index="N">` or `<file path="...">`) with CDATA escaping. **Best for Claude** and pure-XML **Gemini** prompts.
- **Markdown** *(including Lean Markdown `### path`)*: Compact fenced code blocks (automatically uses longer backtick fences if file content contains ```` ``` ````). **Best for DeepSeek** and pure-Markdown **Gemini**.
- **Markdown + XML Hybrid**: Markdown section headings with `<file>` tags + fenced code blocks. Available for ChatGPT single-file exports.
- **Plain Text**: Classic `==== PATH: ... ====` format compatible with any editor.
- **JSON**: Structured JSON array (`path`, `size`, `lines`, `tokens`, `content`) for programmatic pipelines.

---

## 7. Workflows That Save Tokens

1. **Tree first, code second**: Run **Export Structure** (or **Outline mode**) first, ask the AI which files it needs, then use **Pick Files** to export only those files.
2. **Git changed-only**: Set Git filter to **Changed**, **Staged**, or **Last N Commits** when reviewing a PR or debugging a regression.
3. **Exclude noise**: Keep `.gitignore` ON, enable **Skip minified/generated** and **Deduplicate by SHA-256**, and exclude test snapshots/assets.
4. **Relative paths & cleanup**: Enable **Relative paths** (saves tokens and hides local usernames) and optional **Collapse blank lines** / **Strip comments**.
5. **Heed the Big Export warning**: If your export exceeds 5 chats or 100 files, narrow the scope before uploading.

---

## 8. Secrets Protection & Privacy

- **100% Local & Offline**: Verified directly in the source code — Project Exporter contains **zero HTTP/network clients** and makes **no network or telemetry calls**. Nothing leaves your machine unless you manually upload an exported file.
- **Secrets Protection**: Detects sensitive filenames (`.env*`, `*.pem`, `*.key`, `*.pfx`, `id_rsa*`, etc.) and content patterns (AWS keys, GitHub/Slack/Google tokens, private key headers, JWTs, generic `password/secret/api_key/token` assignments). Default mode skips secret-by-name files and replaces content matches with `[REDACTED]` **in the exported copies only — original files are never modified**.
- **Important limit**: Regex-based secret detection is **best-effort** and cannot catch every custom or obfuscated secret. Always review exports before sharing.

---

## 9. Command-Line & Explorer Integration

Launching `ProjectExporter.exe` while already running forwards paths to the active window (single-instance via named mutex + named pipe).

```powershell
ProjectExporter.exe "D:\MyApp" --profile deepseek --task "Find null reference bugs" --output "D:\Out" --run --silent
```

Flags:
- `<folder or file>` — one or more source paths
- `--tab files|structure|all` — select active tab
- `--profile claude|chatgpt|gemini|deepseek|manus|generic|custom` — apply profile
- `--preset "<name>"` — load saved preset
- `--task "<text>"` / `--task-file "<path>"` — set Task / Instructions
- `--format PlainText|Markdown|MarkdownXmlHybrid|Xml|Json` — override format
- `--max-lines <N>` / `--max-tokens <N>` / `--max-chars <N>` — override limits (automatically enforced strictly unless `--limit-enforcement soft` is passed)
- `--limit-enforcement strict|soft` — enforce strict splitting or soft warnings only
- `--selection "<file.json>"` — apply a saved selection JSON (`{"mode":"exclusion"|"exact","excluded":[...],"included":[...],"files":[...]}` with paths relative to each root)
- `--packs <id1,id2>` — enable specific exclusion packs (e.g. `--packs node-angular,lock-files`)
- `--suggest-packs` — detect and print suggested exclusion packs for the given root(s) and exit

---

### Built-In Exclusion Packs Reference (`packs.json`)

> **Note:** `Respect .gitignore` already covers many of these folders. Ambiguous folder names (`bin`, `env`, `venv`, `build`, `out`, `dist`, `target`, `tmp`, `temp`, `logs`, `volumes`) are excluded **only when anchored at the project root AND confirmed by a marker file** (or `pyvenv.cfg` for Python virtualenvs). Critical config files (`Dockerfile`, `docker-compose*.yml`, `.dockerignore`, `go.mod`, `go.sum`, `Cargo.toml`, `package.json`, `angular.json`, `tsconfig.json`, `*.csproj`, `pyproject.toml`, `requirements.txt`, `README*`) are never excluded.

| Pack ID | Name | Markers | Directories | Root-Anchored (Marker-Confirmed) | Files |
|---|---|---|---|---|---|
| `node-angular` | Node / Angular *(+ `node-angular-tests` sub-pack: `*.spec.*`, `*.test.*`, `*.snap`, OFF by default)* | `package.json`, `angular.json`, `nx.json` *(also suggests `lock-files`)* | `node_modules`, `.angular`, `.nx`, `.npm`, `.yarn`, `.pnpm-store`, `.parcel-cache`, `.next`, `.nuxt`, `.svelte-kit`, `.turbo`, `coverage` | `dist`, `build`, `out` | `*.map`, `*.min.js`, `*.min.css`, `*.tsbuildinfo`, `npm-debug.log*`, `yarn-*.log*` |
| `dotnet` | .NET / C# | `*.csproj`, `*.sln`, `*.slnx`, `*.fsproj`, `Directory.Build.props` *(also suggests `lock-files`)* | `obj`, `.vs`, `TestResults`, `BenchmarkDotNet.Artifacts` *(no bare `packages`)* | `bin`, `publish`, `publish-small` | `*.user`, `*.suo`, `*.userosscache`, `*.sln.docstates`, `*.nupkg`, `*.snupkg`, `*.pdb`, `*.cache`, `*.dll`, `*.exe` |
| `python` | Python | `pyproject.toml`, `requirements.txt`, `setup.py`, `Pipfile`, `pyvenv.cfg` *(also suggests `lock-files`)* | `__pycache__`, `.venv`, `.mypy_cache`, `.pytest_cache`, `.ruff_cache`, `.tox`, `.nox`, `.hypothesis`, `.ipynb_checkpoints`, `*.egg-info`, `htmlcov` | `venv`, `env`, `build`, `dist` | `*.pyc`, `*.pyo`, `*.pyd`, `.coverage`, `.coverage.*` |
| `docker` | Docker (Conservative) | `Dockerfile`, `docker-compose.yml/yaml`, `compose.yml/yaml` | *(none — keeps `.docker/`)* | `volumes`, `pgdata`, `mysql-data`, `redis-data`, `docker-data`, `logs` | *(none)* |
| `java` | Java / Gradle / Maven | `pom.xml`, `build.gradle`, `build.gradle.kts`, `settings.gradle*` | `.gradle` *(keeps `.mvn/`)* | `target`, `build`, `out` | `*.class`, `*.jar`, `*.war`, `*.ear`, `hs_err_pid*` |
| `go` | Go | `go.mod` | `vendor` | `bin`, `dist` | `*.test`, `coverage.out` |
| `rust` | Rust | `Cargo.toml` *(also suggests `lock-files`)* | *(none)* | `target` | `*.rlib`, `*.rmeta` |
| `php` | PHP / Composer | `composer.json` *(also suggests `lock-files`)* | `vendor`, `.phpunit.cache` | `storage/framework/cache`, `storage/logs` | `.phpunit.result.cache` |
| `ide-files` | IDE & Editor Junk *(+ `vscode-settings` sub-pack: `.vscode`, OFF by default)* | `.idea`, `.vscode` | `.idea`, `.fleet`, `.settings`, `.metadata` | *(none)* | `*.iml`, `*.swp`, `*.swo`, `*~`, `*.sublime-workspace`, `.project`, `.classpath` |
| `git-os` | Git & OS Junk | `.git` | `.git`, `__MACOSX` | *(none)* | `.DS_Store`, `Thumbs.db`, `desktop.ini`, `._*`, `*.lnk` |
| `assets-media` | Assets & Media *(+ `assets-svg-vendor` sub-pack: `wwwroot/lib`, `*.svg`, OFF by default)* | *(manual opt-in)* | *(none)* | *(none)* | `*.png`, `*.jpg`, `*.jpeg`, `*.gif`, `*.webp`, `*.bmp`, `*.ico`, `*.tiff`, `*.mp4`, `*.mov`, `*.avi`, `*.mkv`, `*.mp3`, `*.wav`, `*.ogg`, `*.flac`, `*.woff*`, `*.ttf`, `*.eot`, `*.otf`, `*.pdf`, `*.zip`, `*.tar`, `*.gz`, `*.7z`, `*.rar` |
| `lock-files` | All Lock Files | `package-lock.json`, `yarn.lock`, `pnpm-lock.yaml`, `poetry.lock`, `Cargo.lock`, `composer.lock`, `packages.lock.json` | *(none)* | *(none)* | `package-lock.json`, `yarn.lock`, `pnpm-lock.yaml`, `bun.lockb`, `bun.lock`, `packages.lock.json`, `poetry.lock`, `Pipfile.lock`, `uv.lock`, `Cargo.lock`, `composer.lock`, `Gemfile.lock`, `flake.lock`, `mix.lock` |
| `generic-build` | Generic Build / Cache / Logs *(suggest-only; never auto-applied)* | *(none)* | `.cache`, `.temp`, `.tmp` | `tmp`, `temp`, `logs`, `out`, `build`, `dist` | `*.log`, `*.tmp`, `*.bak`, `*.orig` |
- `--limit-enforcement strict|soft` — explicitly choose strict splitting vs. soft warnings only
- `--output "<path>"` — override output folder or structure file
- `--data-dir "<path>"` — use a custom data directory instead of `%APPDATA%\ProjectExporter`
- `--run` + `--silent` — headless CLI export (no window, writes log, exits `0` or `1`)
- `--install-context-menu` / `--uninstall-context-menu` — register/unregister per-user Explorer right-click menu

---

## 10. Themes, Typography & Keyboard Shortcuts

- **9 Themes**: Burgundy, Dark, Light, Follow System, Midnight Blue, Forest Green, Amethyst Purple, Sunset Amber, Slate Gray — plus Custom Accent Color, Text Size (`Small`–`ExtraLarge`), and 90%–150% UI Scale.

| Shortcut | Action |
| --- | --- |
| `Ctrl+R` | Run active exporter |
| `Ctrl+P` | Scan & Preview (Dry Run) |
| `Ctrl+O` | Add source folder |
| `Ctrl+Z` | Undo last Clear / Reset action |
| `Ctrl+Plus` / `Ctrl+Minus` / `Ctrl+0` | Zoom UI scale in / out / reset to 100% |
| `Esc` | Cancel active run |

---

## 11. Troubleshooting, FAQ & Known Limitations

- **"The model only read part of my files"**: Enable `END OF EXPORT` markers and `Truncation check sentence`, then use **Calibrate...** (or **App Banner %**) to measure the true limit and apply `measured × 0.8`.
- **"Why is the standalone EXE ~68 MB?"**: It bundles the entire .NET 10 Windows Desktop Runtime so it runs with zero prerequisites on Windows 10 (1809+) and Windows 11. If you already have .NET 10 Desktop Runtime installed, use the `< 1 MB` small build (`build-small.bat`).
- **"Windows SmartScreen warned me"**: The release is currently unsigned. Verify `SHA256SUMS.txt` and click *More info → Run anyway*.
- **"My settings or profiles.json broke"**: Corrupt `profiles.json` files are automatically backed up to `profiles.json.bak` and safely replaced with built-in defaults.
- **"Git features say Git not found"**: Install Git for Windows (`winget install Git.Git`) and ensure `git.exe` is in `PATH`. All non-Git features work normally without Git.
- **Known Limitations**:
  - Token counts are fast offline heuristic estimates (`~chars/4`, code-adjusted), not exact vendor tokenizer counts.
  - **Code Outline** is a lightweight, dependency-free approximate extractor, not a full compiler AST parser.
  - Built-in model limits are rough starting points until calibrated in your own chat app.

---

## 12. Glossary

- **Token**: A chunk of text (roughly 3–4 characters in English/code) that an AI model processes.
- **Context Window**: The maximum number of tokens a model can consider at once.
- **Truncation**: When a chat app silently cuts off uploaded text beyond its internal limit.
- **Reading Mode**: How a chat app ingests files (`InlineContext` pastes text into the prompt; `SandboxTool` stores files in a sandbox read by code; `IdeAgent` reads your disk directly).
- **Target Model Profile**: A saved bundle of formatting, tree, task-placement, and limit preferences tailored to a specific AI app.
- **Raw Pack**: A folder (and optional `.zip`) preserving original relative paths with `MANIFEST.md` and `TASK.md` instead of wrapping files in XML/Markdown.

---

## For Developers

- **Tech Stack**: C# / .NET 10 WPF (`net10.0-windows`, Windows 10 1809+ / Windows 11), MVVM-light, **zero external NuGet packages**.
- **Project Structure**:
  - `Models/` — pure-C# options, settings, scan, and profile records.
  - `Services/` — pure-C# exporters (`FileExporterService`, `StructureExporterService`, `ExportAllService`), `TargetProfileService`, `CalibrationService`, `ProfileAnalyzerService`, `GitIgnoreMatcher`, `GlobMatcher`, `SecretDetector`, `CodeOutlineExtractor`, `SettingsService`, `CliRunner`.
  - `ViewModels/` & `Views/` — WPF UI layer, themes (`Themes/`), custom chip controls (`Controls/`).
  - `tests/ProjectExporter.SelfTests/` — in-repo self-test harness (`dotnet run --project tests/ProjectExporter.SelfTests`).
  - `installer/` — Inno Setup 6 script (`ProjectExporter.iss`, `MinVersion=10.0.17763`) and Burgundy wizard images.
- **Version Single Source of Truth**: Bump `<Version>` in `ProjectExporter.csproj` — MSBuild, the EXE file properties, the About window, `build-installer.bat`, and `publish-to-github.ps1` all read it automatically.
- **Build Commands**:
  - `dotnet build ProjectExporter.csproj -c Release` (must pass with 0 warnings)
  - `build.bat` (self-contained single-file EXE in `publish\`)
  - `build-small.bat` (framework-dependent `< 1 MB` EXE in `publish-small\`)
  - `build-installer.bat` (builds EXE, portable ZIP, Inno Setup installer, and `dist\SHA256SUMS.txt`)
