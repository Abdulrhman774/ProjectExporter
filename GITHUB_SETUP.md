# GitHub Setup & Release Guide (`Abdulrhman774/ProjectExporter`)

This guide walks through publishing **Project Exporter** (published by **ByteCore**) to a **private** repository under **`Abdulrhman774`** and uploading the release binaries to **GitHub Releases**.

> **Note**: To publish under a different username or organization later, change `$OrgName` at the top of `publish-to-github.ps1`.

---

## 1. Prerequisites (Windows PowerShell)

### Privacy Guard Setup (Recommended)
Copy `.privacy-terms.local.example` to `.privacy-terms.local` (ignored by Git) and add any local usernames, machine names, or private project names you never want leaked. `publish-to-github.ps1` and `build-installer.bat` automatically run `.\scripts\privacy-check.ps1` and abort if any match is found across the working tree, Git history, or release binaries.

Install Git and the GitHub CLI if not already installed:

```powershell
winget install Git.Git GitHub.cli
```

Restart your terminal, then sign in to GitHub:

```powershell
gh auth login
```

Choose **GitHub.com -> HTTPS -> Login with a web browser**.

---

## 2. Build Release Artifacts First

Before publishing a release, build the installer, portable ZIP, and SHA-256 checksums:

```powershell
.\build-installer.bat
```

This creates:
- `dist\ProjectExporter-Setup-1.1.0.exe`
- `dist\ProjectExporter-1.1.0-portable.zip`
- `dist\SHA256SUMS.txt`

*(Large `.exe` / `.zip` binaries are ignored by `.gitignore` so they never bloat the Git repository — they are uploaded as GitHub Release assets instead.)*

---

## 3. Publishing a New Release (e.g. `v1.1.0`)

Never move or delete existing tags (such as `v1.0.0`). For a new release:

```powershell
# 1. Read-only checks first
git status
git log --oneline -5
gh release list --repo Abdulrhman774/ProjectExporter

# 2. Tag and push main + the new tag
git tag -a v1.1.0 -m "Project Exporter 1.1.0"
git push origin main
git push origin v1.1.0

# 3. Create the GitHub Release
gh release create v1.1.0 `
  dist\ProjectExporter-Setup-1.1.0.exe `
  dist\ProjectExporter-1.1.0-portable.zip `
  dist\SHA256SUMS.txt `
  --repo Abdulrhman774/ProjectExporter `
  --title "Project Exporter 1.1.0" `
  --notes-file RELEASE_NOTES_v1.1.0.md
```

1. Open `publish-to-github.ps1` and set `$GitUserName` and `$GitUserMail` (or leave them if your global Git identity is already set).
2. Run:

```powershell
.\publish-to-github.ps1
```

The script performs a **pre-flight check** (`git status` + full list of files to be committed) and asks you to type `YES` before committing or pushing anything.

---

## 4. Option B — Manual Step-by-Step Commands

```powershell
# 1. Initialize local repo on 'main'
git init -b main
git config user.name "Your Name"
git config user.email "you@bytecore.example"

# 2. Pre-flight check: review everything that will be committed
git add -A
git status

# 3. Initial commit
git commit -m "Release v1.0.0 — initial release of Project Exporter"

# 4. Create private repo under Abdulrhman774 and push
gh repo create Abdulrhman774/ProjectExporter --private `
  --description "Standalone Windows desktop tool for exporting project source code and directory structures into LLM-ready bundles with empirical model profiles and calibration." `
  --source . --remote origin --push

# 5. Add repository topics
gh repo edit Abdulrhman774/ProjectExporter --add-topic dotnet --add-topic wpf --add-topic windows --add-topic llm --add-topic developer-tools

# 6. Tag v1.0.0 and push the tag
git tag -a v1.0.0 -m "Project Exporter 1.0.0"
git push origin v1.0.0

# 7. Upload release binaries to GitHub Releases
gh release create v1.0.0 `
  dist\ProjectExporter-Setup-1.0.0.exe `
  dist\ProjectExporter-1.0.0-portable.zip `
  dist\SHA256SUMS.txt `
  --repo Abdulrhman774/ProjectExporter `
  --title "Project Exporter 1.0.0" `
  --notes-file CHANGELOG.md
```

---

## 5. Fallback (If CLI Repo Creation Fails)

1. Create an empty private repository at `https://github.com/new` named `ProjectExporter` under `Abdulrhman774` (do **not** initialize with README or License).
2. Connect your local repo and push:

```powershell
git remote add origin https://github.com/Abdulrhman774/ProjectExporter.git
git push -u origin main
git push origin v1.0.0
```

---

## 6. Making the Repository Public Later & Choosing an Open-Source License

- **Make public later**:
  ```powershell
  gh repo edit Abdulrhman774/ProjectExporter --visibility public --accept-visibility-change-consequences
  ```
- **Switch `LICENSE.md` to MIT or Apache-2.0**:
  - Replace `LICENSE.md` with the official [MIT License](https://choosealicense.com/licenses/mit/) or [Apache 2.0 License](https://choosealicense.com/licenses/apache-2.0/) text (copyright `ByteCore`).
  - Commit and push the license change before or immediately after making the repository public.

## 7. Optional CI Workflow

A disabled-by-default GitHub Actions workflow is included at `.github/workflows/release-build.yml.disabled`. Rename it to `release-build.yml` to automatically build Windows release artifacts whenever you push a `v*` tag.
