<#
.SYNOPSIS
    Merge edilmiş eski yerel Git dallarını güvenli şekilde (varsayılan: Dry-Run) listeler ve temizler.

.DESCRIPTION
    Belirtilen hedef dala (varsayılan: origin/development) tam olarak merge edilmiş yerel dalları bulur.
    Korumalı dalları (main, master, development, mevcut dal) ve herhangi bir aktif Git worktree içinde
    check-out edilmiş tüm dalları otomatik olarak hariç tutar.
    Varsayılan olarak yalnızca önizleme (Dry-Run) yapar; silme işlemi için -Execute anahtarı gereklidir.

.EXAMPLE
    .\deploy\cleanup_merged_branches.ps1
    Silinebilecek dalları listeler, hiçbir dalı silmez.

.EXAMPLE
    .\deploy\cleanup_merged_branches.ps1 -Execute
    Merge edilmiş ve herhangi bir worktree'de açık olmayan dalları `git branch -d` ile güvenle siler.
#>
[CmdletBinding()]
param(
    [string]$BaseRef = "origin/development",
    [switch]$Execute,
    [switch]$PruneRemote
)

$ErrorActionPreference = "Stop"

if ($PruneRemote) {
    Write-Host "Uzak referanslar guncelleniyor (git fetch --prune origin)..." -ForegroundColor Cyan
    git fetch --prune origin
    if ($LASTEXITCODE -ne 0) { throw "git fetch --prune origin basarisiz oldu." }
}

$protected = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($name in @("main", "master", "development")) {
    [void]$protected.Add($name)
}

$currentBranch = (git rev-parse --abbrev-ref HEAD).Trim()
if (-not [string]::IsNullOrWhiteSpace($currentBranch) -and $currentBranch -ne "HEAD") {
    [void]$protected.Add($currentBranch)
}

# Aktif worktree'lerde acik tum dallari koruma listesine ekle
$worktreeLines = git worktree list --porcelain
foreach ($line in $worktreeLines) {
    if ($line -match '^branch refs/heads/(.+)$') {
        [void]$protected.Add($Matches[1].Trim())
    }
}

$mergedBranches = @(git branch --merged $BaseRef --format="%(refname:short)" |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
    ForEach-Object { $_.Trim() })

$candidates = @($mergedBranches | Where-Object { -not $protected.Contains($_) } | Sort-Object)
$skipped = @($mergedBranches | Where-Object { $protected.Contains($_) } | Sort-Object)

Write-Host "Hedef Referans           : $BaseRef" -ForegroundColor Cyan
Write-Host "Merge edilmis toplam dal : $($mergedBranches.Count)" -ForegroundColor Gray
Write-Host "Korunan (worktree/ana)   : $($skipped.Count)" -ForegroundColor Yellow
Write-Host "Temizlenebilir aday dal  : $($candidates.Count)" -ForegroundColor Green

if ($candidates.Count -eq 0) {
    Write-Host "Temizlenecek yerel dal bulunamadi." -ForegroundColor Green
    exit 0
}

if (-not $Execute) {
    Write-Host "`n[DRY-RUN] Hicbir dal silinmedi. Ilk 20 aday:" -ForegroundColor Cyan
    $candidates | Select-Object -First 20 | ForEach-Object { Write-Host "  - $_" }
    if ($candidates.Count -gt 20) {
        Write-Host "  ... ve $($candidates.Count - 20) dal daha." -ForegroundColor DarkGray
    }
    Write-Host "`nGercek silme icin: .\deploy\cleanup_merged_branches.ps1 -Execute" -ForegroundColor Yellow
    exit 0
}

$deleted = 0
$failed = 0
foreach ($branch in $candidates) {
    git branch -d $branch 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) {
        $deleted++
    } else {
        Write-Warning "Silinemedi (atlandi): $branch"
        $failed++
    }
}

Write-Host "`nTamamlandi: $deleted dal guvenle silindi, $failed dal atlandi." -ForegroundColor Green
