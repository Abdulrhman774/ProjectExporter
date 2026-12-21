<#
.SYNOPSIS
    Privacy guard for Project Exporter.
    Scans the working tree, full Git history (read-only), and build/release artifacts (publish/, dist/)
    for forbidden terms loaded from the untracked local file ".privacy-terms.local", plus built-in
    secret/path checks. Scans binaries in both ASCII/UTF-8 and UTF-16LE.
    Exits 0 if clean, 1 if any hit is found.
#>

param(
    [switch]$SkipArtifacts,
    [switch]$SkipGitHistory,
    [switch]$RequireTerms
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $RepoRoot

$termsFile = Join-Path $RepoRoot ".privacy-terms.local"
$forbiddenTerms = [System.Collections.Generic.List[string]]::new()

if (Test-Path $termsFile) {
    foreach ($raw in Get-Content $termsFile) {
        $t = $raw.Trim()
        if ($t.Length -gt 0 -and -not $t.StartsWith("#")) {
            $forbiddenTerms.Add($t)
        }
    }
    Write-Host "[privacy-check] Loaded $($forbiddenTerms.Count) term(s) from .privacy-terms.local" -ForegroundColor Cyan
} else {
    Write-Host "[privacy-check] Note: .privacy-terms.local not found (copy .privacy-terms.local.example to add custom terms). Running built-in checks only." -ForegroundColor Yellow
}

$termsLoaded = $forbiddenTerms.Count

# Built-in generic secret & machine-path patterns (always active)
$builtInRegexes = @(
    @{ Name = "WinUserPath";   Pattern = "(?i)C:\\Users\\[^\\/\s`"']+" },
    @{ Name = "PrivateKey";    Pattern = "BEGIN [A-Z ]*PRIVATE KEY" },
    @{ Name = "AwsKey";        Pattern = "AKIA[0-9A-Z]{16}" },
    @{ Name = "GitHubToken";   Pattern = "ghp_[A-Za-z0-9]{20,}" }
)

$hits = [System.Collections.Generic.List[string]]::new()

function Test-StringMatchesTerm([string]$text, [string]$term) {
    if ($term.Length -le 8 -and $term -match '^[A-Za-z0-9]+$') {
        # Short alphanumeric word: require non-letter boundaries to avoid false positives inside runtime words (e.g. enzymes+simple)
        return $text -match ("(?i)(?<![A-Za-z])" + [regex]::Escape($term) + "(?![A-Za-z])")
    }
    return $text.IndexOf($term, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Test-BufferForTerms([byte[]]$bytes, [string]$label) {
    if ($bytes.Length -eq 0) { return }
    $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
    $utf16 = [System.Text.Encoding]::Unicode.GetString($bytes)

    foreach ($term in $forbiddenTerms) {
        if (Test-StringMatchesTerm $ascii $term) {
            $hits.Add("[BINARY/ASCII] $label matched forbidden term (len=$($term.Length))")
        }
        if (Test-StringMatchesTerm $utf16 $term) {
            $hits.Add("[BINARY/UTF16] $label matched forbidden term (len=$($term.Length))")
        }
    }
    foreach ($rx in $builtInRegexes) {
        if ($ascii -match $rx.Pattern) {
            $hits.Add("[BINARY/ASCII:$($rx.Name)] $label matched $($rx.Name)")
        }
        if ($utf16 -match $rx.Pattern) {
            $hits.Add("[BINARY/UTF16:$($rx.Name)] $label matched $($rx.Name)")
        }
    }
}

function Decode-PdfHexString([string]$hexToken) {
    $hex = ($hexToken.Trim('<', '>') -replace '\s', '')
    if ($hex.Length -lt 2 -or ($hex.Length % 2) -ne 0) { return $hexToken }
    try {
        if ($hex.Length -ge 4 -and $hex.ToUpperInvariant().StartsWith("FEFF")) {
            $b = New-Object byte[] (($hex.Length - 4) / 2)
            for ($i = 0; $i -lt $b.Length; $i++) { $b[$i] = [Convert]::ToByte($hex.Substring(4 + $i * 2, 2), 16) }
            return [System.Text.Encoding]::BigEndianUnicode.GetString($b)
        }
        if ($hex.Length -ge 4 -and $hex.ToUpperInvariant().StartsWith("FFFE")) {
            $b = New-Object byte[] (($hex.Length - 4) / 2)
            for ($i = 0; $i -lt $b.Length; $i++) { $b[$i] = [Convert]::ToByte($hex.Substring(4 + $i * 2, 2), 16) }
            return [System.Text.Encoding]::Unicode.GetString($b)
        }
        $b = New-Object byte[] ($hex.Length / 2)
        for ($i = 0; $i -lt $b.Length; $i++) { $b[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16) }
        return [System.Text.Encoding]::UTF8.GetString($b)
    } catch { return $hexToken }
}

function Test-PdfMetadata([string]$filePath, [string]$rel) {
    $bytes = [System.IO.File]::ReadAllBytes($filePath)
    if ($bytes.Length -eq 0) { return }
    $latin = [System.Text.Encoding]::GetEncoding(28591).GetString($bytes)
    $chunks = [System.Collections.Generic.List[string]]::new()

    # Extract Info dictionary entries (parenthesized or hex/UTF-16 strings)
    $infoMatches = [regex]::Matches($latin, '/(Title|Author|Subject|Keywords|Creator|Producer|CreationDate|ModDate)\s*(\((?:\\.|[^\)])*\)|<[0-9A-Fa-f\s]+>)')
    foreach ($m in $infoMatches) {
        $key = $m.Groups[1].Value
        $val = $m.Groups[2].Value
        if ($val.StartsWith('<')) { $val = Decode-PdfHexString $val }
        $chunks.Add("Info/$key=$val")
    }

    # Extract XMP metadata packets if present
    $xmpMatches = [regex]::Matches($latin, '(?s)<x:xmpmeta.*?</x:xmpmeta>')
    foreach ($xm in $xmpMatches) {
        $chunks.Add("XMP=$($xm.Value)")
    }

    foreach ($chunk in $chunks) {
        foreach ($term in $forbiddenTerms) {
            if (Test-StringMatchesTerm $chunk $term) {
                $hits.Add("[PDF-META] $rel matched forbidden term (len=$($term.Length))")
            }
        }
        foreach ($rx in $builtInRegexes) {
            if ($chunk -match $rx.Pattern) {
                $hits.Add("[PDF-META:$($rx.Name)] $rel matched $($rx.Name)")
            }
        }
    }
}

# 1. Working tree text scan (+ PDF metadata scan)
Write-Host "[privacy-check] Scanning working tree (including PDF metadata)..." -ForegroundColor Gray
$skipDirs = @("\bin\", "\obj\", "\.vs\", "\publish\", "\publish-small\", "\dist\", "\.git\")
$binaryExts = @(".ico", ".bmp", ".png", ".jpg", ".exe", ".dll", ".zip", ".pdb", ".pfx", ".pdf")
$skipNames = @(".privacy-terms.local", ".privacy-terms.local.example", "privacy-check.ps1")

foreach ($pdf in (Get-ChildItem -Recurse -File -Filter "*.pdf" | Where-Object {
    $full = $_.FullName
    foreach ($d in $skipDirs) { if ($full -like "*$d*") { return $false } }
    return $true
})) {
    $rel = $pdf.FullName.Substring($RepoRoot.Length + 1)
    Test-PdfMetadata $pdf.FullName $rel
}

$workFiles = Get-ChildItem -Recurse -File | Where-Object {
    $full = $_.FullName
    if ($skipNames -contains $_.Name) { return $false }
    if ($binaryExts -contains $_.Extension.ToLowerInvariant()) { return $false }
    foreach ($d in $skipDirs) { if ($full -like "*$d*") { return $false } }
    return $true
}

foreach ($f in $workFiles) {
    $rel = $f.FullName.Substring($RepoRoot.Length + 1)
    $lines = @(Get-Content $f.FullName -ErrorAction SilentlyContinue)
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        foreach ($term in $forbiddenTerms) {
            if ($line.IndexOf($term, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $hits.Add("[WORKTREE] ${rel}:$($i+1) matched forbidden term")
            }
        }
        foreach ($rx in $builtInRegexes) {
            if ($line -match $rx.Pattern) {
                $hits.Add("[WORKTREE:$($rx.Name)] ${rel}:$($i+1)")
            }
        }
    }
}

# 2. Full Git history scan (read-only)
if (-not $SkipGitHistory -and (Test-Path (Join-Path $RepoRoot ".git")) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Host "[privacy-check] Scanning full git history (read-only)..." -ForegroundColor Gray
    $revs = git rev-list --all 2>$null
    foreach ($rev in $revs) {
        foreach ($term in $forbiddenTerms) {
            $out = git grep -n -I -i -F -- $term $rev -- ":!.privacy-terms.local.example" ":!scripts/privacy-check.ps1" 2>$null
            if ($out) {
                foreach ($o in $out) { $hits.Add("[GITHISTORY] $o") }
            }
        }
        foreach ($rx in $builtInRegexes) {
            $pat = $rx.Pattern -replace '^\(\?i\)', ''
            $out = git grep -n -I -i -E -- $pat $rev -- ":!.privacy-terms.local.example" ":!scripts/privacy-check.ps1" 2>$null
            if ($out) {
                foreach ($o in $out) { $hits.Add("[GITHISTORY:$($rx.Name)] $o") }
            }
        }
    }
}

# 3. Artifacts scan (publish/, publish-small/, dist/ including ZIP entries)
if (-not $SkipArtifacts) {
    Write-Host "[privacy-check] Scanning publish/ and dist/ artifacts (ASCII + UTF-16LE)..." -ForegroundColor Gray
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($dirName in @("publish", "publish-small", "dist")) {
        $dirPath = Join-Path $RepoRoot $dirName
        if (-not (Test-Path $dirPath)) { continue }
        foreach ($file in Get-ChildItem $dirPath -File) {
            $rel = "$dirName\$($file.Name)"
            if ($file.Extension.Equals(".zip", [System.StringComparison]::OrdinalIgnoreCase)) {
                $zip = [System.IO.Compression.ZipFile]::OpenRead($file.FullName)
                try {
                    foreach ($entry in $zip.Entries) {
                        if ($entry.Length -le 0) { continue }
                        $ms = New-Object System.IO.MemoryStream
                        $es = $entry.Open()
                        try { $es.CopyTo($ms) } finally { $es.Dispose() }
                        Test-BufferForTerms $ms.ToArray() "${rel}::$($entry.FullName)"
                        $ms.Dispose()
                    }
                } finally {
                    $zip.Dispose()
                }
            } else {
                $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
                Test-BufferForTerms $bytes $rel
            }
        }
    }
}

if ($hits.Count -gt 0) {
    Write-Host "`n[FAIL] privacy-check found $($hits.Count) hit(s):" -ForegroundColor Red
    foreach ($h in $hits) { Write-Host "  - $h" -ForegroundColor Red }
    exit 1
}

if ($termsLoaded -eq 0) {
    Write-Host "[PASS-PARTIAL] privacy-check: built-in checks (secrets, machine paths, PDF metadata) found 0 hits." -ForegroundColor Yellow
    Write-Host "[NOTICE] NO custom forbidden terms were checked because .privacy-terms.local is missing or empty. Personal-term protection was NOT verified." -ForegroundColor Yellow
    if ($RequireTerms) { Write-Host "[FAIL] -RequireTerms was set but no terms were loaded." -ForegroundColor Red; exit 1 }
    exit 0
}

Write-Host "[PASS] privacy-check: 0 hits ($termsLoaded custom term(s) + built-in checks) across working tree, git history, and artifacts." -ForegroundColor Green
exit 0
