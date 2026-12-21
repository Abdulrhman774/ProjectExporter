<#
.SYNOPSIS
    Prepares and publishes Project Exporter (by ByteCore) to GitHub under $OrgName/$RepoName.
    Review all settings at the top of this script before running.
    This script NEVER runs automatically; run it manually in PowerShell when ready.
#>

$ErrorActionPreference = "Stop"

# ==================== CONFIGURATION (edit once) ====================
$OrgName     = "Abdulrhman774"
$RepoName    = "ProjectExporter"
$Visibility  = "private"   # private by default; change via 'gh repo edit --visibility public' later if desired
$GitUserName = "Your Name"
$GitUserMail = "you@bytecore.example"
$Description = "Standalone Windows desktop tool for exporting project source code and directory structures into LLM-ready bundles with empirical model profiles and calibration."
$Topics      = @("dotnet", "wpf", "windows", "llm", "developer-tools", "context-engineering")
# ===================================================================

Set-Location $PSScriptRoot

# Read version from single source of truth (ProjectExporter.csproj)
[xml]$csproj = Get-Content "ProjectExporter.csproj"
$Version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
$Tag = "v$Version"
$FullRepo = "$OrgName/$RepoName"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  ByteCore GitHub Publisher — $FullRepo ($Tag)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# 0. Run mandatory privacy guard before any commit or push
Write-Host "`n[0/7] Running privacy guard (scripts/privacy-check.ps1)..." -ForegroundColor Green
& (Join-Path $PSScriptRoot "scripts\privacy-check.ps1")
if ($LASTEXITCODE -ne 0) {
    Write-Host "[ABORTED] Privacy check failed. Fix all reported hits before publishing." -ForegroundColor Red
    exit 1
}

# 1. Check required CLI tools
$missing = @()
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { $missing += "Git.Git" }
if (-not (Get-Command gh  -ErrorAction SilentlyContinue)) { $missing += "GitHub.cli" }
if ($missing.Count -gt 0) {
    Write-Host "`n[MISSING TOOLS] Install with:" -ForegroundColor Yellow
    Write-Host "  winget install $($missing -join ' ')" -ForegroundColor White
    exit 1
}

# 2. Check gh authentication
Write-Host "`n[1/7] Checking GitHub CLI authentication..." -ForegroundColor Green
gh auth status
if ($LASTEXITCODE -ne 0) {
    Write-Host "Not signed in. Run: gh auth login" -ForegroundColor Yellow
    exit 1
}

# 3. Verify owner (user or org) exists & you have access
Write-Host "`n[2/7] Checking GitHub owner '$OrgName'..." -ForegroundColor Green
gh api "users/$OrgName" --silent 2>$null
if ($LASTEXITCODE -ne 0) {
    Write-Host "[WARN] Could not verify GitHub owner '$OrgName'. Confirm the username or org slug exists and that you have repo-creation rights." -ForegroundColor Yellow
}

# 4. Initialize git repo if needed
if (-not (Test-Path ".git")) {
    Write-Host "`n[3/7] Initializing Git repository on branch 'main'..." -ForegroundColor Green
    git init -b main
}

if ($GitUserName -eq "Your Name" -or $GitUserMail -eq "you@bytecore.example") {
    Write-Host "`n[INFO] Local git identity placeholders detected. Edit `$GitUserName and `$GitUserMail at the top of publish-to-github.ps1 (or rely on your global git config)." -ForegroundColor Yellow
} else {
    git config user.name  $GitUserName
    git config user.email $GitUserMail
}

# 5. Pre-flight check: stage & list every file that would be committed
Write-Host "`n[4/7] Pre-flight check — files to be committed:" -ForegroundColor Green
git add -A
git status --short
$stagedFiles = git diff --cached --name-only
Write-Host "`nTotal files staged: $($stagedFiles.Count)" -ForegroundColor Cyan
$confirm = Read-Host "Review the list above. Type YES to commit and push to $FullRepo ($Visibility)"
if ($confirm -ne "YES") {
    Write-Host "Aborted before commit/push. No remote changes were made." -ForegroundColor Yellow
    exit 0
}

# 6. Initial commit (if there are staged changes)
if ($stagedFiles.Count -gt 0) {
    git commit -m "Release $Tag — initial public release of Project Exporter"
}

# 7. Create repository if no origin remote exists, otherwise push current branch
$hasOrigin = $false
try { $null = git remote get-url origin 2>$null; if ($LASTEXITCODE -eq 0) { $hasOrigin = $true } } catch { }

if (-not $hasOrigin) {
    Write-Host "`n[5/7] Creating $Visibility repository $FullRepo and pushing..." -ForegroundColor Green
    gh repo create $FullRepo --$Visibility --description $Description --source . --remote origin --push
    if ($LASTEXITCODE -ne 0) {
        Write-Host "`n[FALLBACK] If you lack permission to create repos under '$OrgName' via CLI:" -ForegroundColor Yellow
        Write-Host "  1. Create '$FullRepo' manually on https://github.com/new" -ForegroundColor White
        Write-Host "  2. Run: git remote add origin https://github.com/$FullRepo.git" -ForegroundColor White
        Write-Host "  3. Run: git push -u origin main" -ForegroundColor White
        exit 1
    }
    foreach ($t in $Topics) {
        gh repo edit $FullRepo --add-topic $t | Out-Null
    }
} else {
    Write-Host "`n[5/7] Pushing branch to existing 'origin' remote..." -ForegroundColor Green
    git push origin main
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

# 8. Tag & push tag (never overwrite/delete existing tags)
Write-Host "`n[6/7] Tagging $Tag and pushing tag..." -ForegroundColor Green
$existingTag = git tag -l $Tag
if ($existingTag) {
    Write-Host "[ABORTED] Tag '$Tag' already exists locally. Bump <Version> in ProjectExporter.csproj instead of moving existing tags." -ForegroundColor Red
    exit 1
}
git tag -a $Tag -m "Project Exporter $Version"
git push origin $Tag
if ($LASTEXITCODE -ne 0) { exit 1 }

# 9. Publish GitHub Release with dist\ artifacts
Write-Host "`n[7/7] Creating GitHub Release $Tag..." -ForegroundColor Green
$setupExe    = "dist\ProjectExporter-Setup-$Version.exe"
$portableZip = "dist\ProjectExporter-$Version-portable.zip"
$checksums   = "dist\SHA256SUMS.txt"

$assets = @($setupExe, $portableZip, $checksums) | Where-Object { Test-Path $_ }
if ($assets.Count -eq 0) {
    Write-Host "[WARN] No release artifacts found in dist\. Run build-installer.bat first, then run gh release create." -ForegroundColor Yellow
    exit 0
}

# Prefer RELEASE_NOTES_vX.Y.Z.md if present, otherwise extract from CHANGELOG.md
$dedicatedNotes = Join-Path $PSScriptRoot "RELEASE_NOTES_$Tag.md"
$notesFile = Join-Path $env:TEMP "CHANGELOG-excerpt-$Version.md"
if (Test-Path $dedicatedNotes) {
    $notesToUse = $dedicatedNotes
} else {
    $changelog = Get-Content "CHANGELOG.md" -Raw
    if ($changelog -match "(?ms)(## \[$Version\].*?)(?=\r?\n## \[|\z)") {
        Set-Content -Path $notesFile -Value $Matches[1].Trim() -Encoding UTF8
    } else {
        Set-Content -Path $notesFile -Value "Project Exporter $Version release." -Encoding UTF8
    }
    $notesToUse = $notesFile
}

gh release create $Tag @assets --repo $FullRepo --title "Project Exporter $Version" --notes-file $notesToUse
Remove-Item $notesFile -ErrorAction SilentlyContinue

Write-Host "`nDONE! Release published to https://github.com/$FullRepo/releases/tag/$Tag" -ForegroundColor Green

