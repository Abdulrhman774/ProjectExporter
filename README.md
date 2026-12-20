# Project Exporter

**A fast, 100% offline Windows desktop app for exporting project source code and directory structures into LLM-ready bundles — with empirically calibrated Target Model Profiles, Raw Pack ZIPs, Secrets Protection, and Calibration Tools.**

<div dir="rtl" align="right">

**تطبيق سطح مكتب سريع ومحلي 100% لنظام Windows لتصدير ملفات المشاريع وشجرة المجلدات إلى حزم جاهزة لنماذج الذكاء الاصطناعي — مع ملفات تعريف النماذج، وحزم `Raw Pack`، وحماية الأسرار، وأدوات المعايرة.**

</div>

---

## Download / التحميل

Download the latest Windows installer or portable ZIP from **GitHub Releases**:
- **[Releases (Project Exporter v1.0.0)](https://github.com/Abdulrhman774/ProjectExporter/releases)** *(placeholder URL until published)*
  - `ProjectExporter-Setup-1.0.0.exe` — Windows 10/11 installer (English & Arabic, per-user or all-users)
  - `ProjectExporter-1.0.0-portable.zip` — Self-contained portable ZIP (no install required)
  - `SHA256SUMS.txt` — SHA-256 verification checksums

> **Note**: The `1.0.0` installer is unsigned, so Windows SmartScreen may prompt (*More info → Run anyway*). Verify `SHA256SUMS.txt` first.

---

## Quick Start

1. Launch **Project Exporter** and drag-and-drop your project folder into **Source Paths**.
2. Pick an extension preset (e.g., `★ ASP.NET + Angular (Full Stack)`). `.gitignore` and build-folder exclusions are ON by default.
3. Choose a **Target Model Profile** (DeepSeek, Gemini, ChatGPT, Manus, Claude, Generic, or your own custom model).
4. Press `Ctrl+P` (**Scan & Preview**) to inspect files, estimated tokens, and secret warnings.
5. Press `Ctrl+R` (**Run**) to export, then click **Open output folder** or **Copy file(s) as attachment**.

---

## Documentation / التوثيق

- **English User Guide** *(includes "For Developers" build & architecture guide)*: [docs/USER_GUIDE.en.md](docs/USER_GUIDE.en.md)
- **دليل الاستخدام بالعربية (Arabic User Guide)**: [docs/USER_GUIDE.ar.md](docs/USER_GUIDE.ar.md)
- **Changelog**: [CHANGELOG.md](CHANGELOG.md)
- **Security & Privacy**: [SECURITY.md](SECURITY.md)

---

*Copyright (c) 2026 ByteCore. All rights reserved. See [LICENSE.md](LICENSE.md).*
