# Project Exporter

**A fast, 100% offline Windows desktop app for exporting project source code and directory structures into LLM-ready bundles — with empirically calibrated Target Model Profiles, Raw Pack ZIPs, Secrets Protection, and Calibration Tools.**

<div dir="rtl" align="right">

**تطبيق سطح مكتب سريع ومحلي 100% لنظام Windows لتصدير ملفات المشاريع وشجرة المجلدات إلى حزم جاهزة لنماذج الذكاء الاصطناعي — مع الإعدادات المسبقة للنماذج، وحزم `Raw Pack`، وحماية الأسرار، وأدوات المعايرة.**

</div>

---

## Download / التحميل

Download **v1.1.0** (Windows 10 1809+ / Windows 11, `win-x64`) from **[GitHub Releases](https://github.com/Abdulrhman774/ProjectExporter/releases)**:
- `ProjectExporter-Setup-1.1.0.exe` — Windows installer (per-user or all-users, English & العربية, no .NET runtime required)
- `ProjectExporter-1.1.0-portable.zip` — Self-contained .NET 10 portable ZIP (extract & run, no prerequisites)
- `ProjectExporter.exe` (`publish-small`) — `< 1 MB` framework-dependent build (requires **.NET 10 Desktop Runtime**)
- `SHA256SUMS.txt` — SHA-256 verification checksums

> **Note**: The `1.1.0` installer and EXE are unsigned, so Windows SmartScreen may prompt (*More info → Run anyway*). Verify `SHA256SUMS.txt` first.

---

## What's New in 1.1.0

- **Full Arabic / RTL UI & Independent Output Language**: Live `English` / `العربية` UI switch without restart, localized dropdowns across all 20 enum types, optional Arabic-Indic UI digits, independent AI prompt output language, and bundled Arabic installer (`Arabic.isl`).
- **Optional Model Presets & Unified Panel**: New installs and Reset start with **None / Manual** (no hidden effects); consolidated **Splitting, Ordering, Format & Tree** panel with separate **Token Budget Preset**, **Max Tokens / File**, and **Safety Margin (%)** controls, **Effective Settings** table, and inline **Conflict Checker**.
- **Unified Selection & Safer Exclusion Packs**: Unticked files in **Scan & Preview** are respected by **Run**, **Export All**, and **Raw Pack** (*Exclusion* vs *Exact list* mode), plus 13 data-driven **Exclusion Packs** (`packs.json`) with per-pack **Preview** and non-silent project detection.
- **.NET 10 & Windows 10 1809+**: Retargeted to `net10.0-windows` with guarded DWM calls for Windows 10/11.

---

## Quick Start

1. Launch **Project Exporter** and drag-and-drop your project folder into **Source Paths**.
2. Pick an extension preset (e.g., `★ ASP.NET + Angular (Full Stack)`). `.gitignore` and build-folder exclusions are ON by default, and optional **Exclusion Packs** (with root-anchored safe matching & project detection) can be previewed and toggled in one click.
3. Configure **Splitting, Ordering, Format & Tree** directly, or optionally expand the **Target Model Profile** preset at the bottom (default: **None / Manual** with neutral defaults — or DeepSeek, Gemini, ChatGPT, Manus, Claude, Generic, or your own custom model).
4. Press `Ctrl+P` (**Scan & Preview**) to inspect files, untick what you don't need (or switch to **Exact list mode**), and review estimated tokens, inline conflict warnings, and secret findings.
5. Press `Ctrl+R` (**Run**) — your active selection is respected automatically across **Run**, **Export Selected**, **Export All**, and **Raw Pack**. Click **Open output folder** or **Copy file(s) as attachment**.

---

## Documentation / التوثيق

- **English User Guide** *(includes "For Developers" build & architecture guide)*: [docs/USER_GUIDE.en.md](docs/USER_GUIDE.en.md)
- **دليل الاستخدام بالعربية (Arabic User Guide)**: [docs/USER_GUIDE.ar.md](docs/USER_GUIDE.ar.md) · [PDF (AR)](docs/ProjectExporter-User-Guide-AR.pdf)
- **Live Arabic/RTL UI (English & العربية)**: Switch **Settings → Interface Language** instantly (no restart) across the main window and all dialogs, with independent **Output Language**, **UI Number Format** (Western / Arabic-Indic), and bundled English/Arabic Inno Setup installer (`installer/Languages/Arabic.isl`).
- **Changelog**: [CHANGELOG.md](CHANGELOG.md)
- **Security & Privacy**: [SECURITY.md](SECURITY.md)

---

*Copyright (c) 2026 ByteCore. All rights reserved. See [LICENSE.md](LICENSE.md).*
