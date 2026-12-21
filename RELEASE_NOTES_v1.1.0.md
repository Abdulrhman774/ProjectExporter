# Project Exporter v1.1.0

**100% offline Windows 10 (1809+) / Windows 11 desktop utility** for exporting source code and project structure trees into LLM-ready bundles — now with a full **Arabic / RTL** interface, optional **Target Model Presets**, unified **Scan & Preview** selection, and safe **Exclusion Packs**.

---

## Highlights

- **Full Arabic / RTL Interface & Independent Output Language**:
  - Live switch between **English** and **العربية** in **Settings** (no restart) with full RTL mirroring while keeping file paths, globs, chips, logs, and tree previews left-to-right.
  - Localized display names for all 20 dropdown enum types, optional Arabic-Indic UI digits, per-key user locale overrides (`%APPDATA%\ProjectExporter\locales\`), and bundled Arabic Inno Setup installer (`Arabic.isl`).
  - Independent **Output Language** (`English` default or `Arabic`) for AI prompt headers, `File N of M`, `END OF EXPORT` markers, truncation checks, and Batch Helper messages.
- **Optional Model Presets & Unified Panel**:
  - New installs and **Reset** start on **None / Manual** with neutral defaults and zero hidden behavior (existing users keep their selected preset on upgrade).
  - Consolidated **Splitting, Ordering, Format & Tree** panel with separate **Token Budget Preset**, **Max Tokens / File**, and **Safety Margin (%)** fields, clear **Max Output File Size (MB)** vs **Max Source File Size to Read (MB)** labels, **Effective Settings** source table, and inline **Conflict Checker**.
  - Any per-file limit you type manually is enforced strictly unless you explicitly set **Limit Enforcement** to *Soft warnings only*.
- **Unified Selection Model**:
  - Files unticked in **Scan & Preview** (`Ctrl+P`) are respected identically by **Run (`Ctrl+R`)**, **Export Selected**, **Export All**, and **Raw Pack** (*Exclusion* mode vs *Exact list* mode).
- **Safer Exclusion Packs (`packs.json`)**:
  - 13 data-driven packs + 3 optional sub-packs with per-pack **Preview**, dismissible project detection, and root-anchored marker-confirmed matching for ambiguous folder names.
- **.NET 10 & Windows 10 1809+ Compatibility**:
  - Retargeted to `net10.0-windows` with guarded Windows 11-only DWM calls.

---

<div dir="rtl" align="right">

## ملخص الإصدار 1.1.0 (بالعربية)

- **واجهة عربية/RTL كاملة**: تبديل فوري بين العربية والإنجليزية دون إعادة تشغيل، مع تعريب كل القوائم المنسدلة، وخيار الأرقام العربية الهندية للواجهة، ولغة مستقلة لمخرجات الذكاء الاصطناعي، ومثبّت عربي مدمج.
- **الإعدادات المسبقة الاختيارية ولوحة موحّدة**: التثبيت الجديد يبدأ بـ **بلا إعداد مسبق / يدوي** (`None / Manual`) مع جدول الإعدادات الفعلية وفاحص التعارضات.
- **نموذج الاختيار الموحّد وحزم الاستثناء الآمنة**: احترام ما تلغيه في `Scan & Preview` عند التشغيل، مع 13 حزمة استثناء آمنة قابلة للمعاينة والتعديل.
- **الترقية تلقائية**: يحتفظ المستخدمون الحاليون بإعداداتهم مع نسخ احتياطية تلقائية (`settings.json.pre-v10.bak` و`profiles.json.pre-v4.bak`).

</div>

---

## Downloads & Verification

- `ProjectExporter-Setup-1.1.0.exe` — Windows installer (per-user or all-users, English & العربية, self-contained)
- `ProjectExporter-1.1.0-portable.zip` — Self-contained portable ZIP (extract & run, no .NET runtime needed)
- `SHA256SUMS.txt` — SHA-256 checksums for all release files

> **Windows SmartScreen Notice**: This release is **unsigned**, so Windows SmartScreen may show *"Windows protected your PC"* on first launch. Verify the file's SHA-256 hash against `SHA256SUMS.txt` above, then click **More info → Run anyway**.
>
> **Note**: The small `< 1.2 MB` framework-dependent build (`publish-small\ProjectExporter.exe`) requires the **.NET 10 Desktop Runtime**. The installer and portable ZIP are fully self-contained.
