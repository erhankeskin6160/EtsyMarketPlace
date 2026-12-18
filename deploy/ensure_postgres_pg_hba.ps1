<#
.SYNOPSIS
    VDS PostgreSQL pg_hba.conf Yerel Loopback ve Uzak Erişim Sıkılaştırma Betiği
.DESCRIPTION
    PostgreSQL'in 127.0.0.1/32 ve ::1/128 yerel bağlantıları 'pg_hba.conf ... reddetti, no encryption'
    (SQLSTATE 28000) hatasıyla reddetmesini önlemek için:
    1. Aktif PostgreSQL servisinin veri dizinindeki pg_hba.conf dosyasını bulur.
    2. Değişiklik yapmadan önce zaman damgalı yedek alır.
    3. Tüm kullanıcı/veritabanları için genel IPv4/IPv6 allow kurallarını reject'e çevirir,
       daha önce tanımlanmış özel IP izinlerini korur.
    4. Dosyanın en başına yalnızca loopback (127.0.0.1/32 ve ::1/128) için SCRAM kurallarını ekler.
    5. UTF-8 BOM'suz kaydeder ve PostgreSQL servisini yeniden başlatır.
#>

[CmdletBinding()]
param(
    [int]$Port = 5432
)

$ErrorActionPreference = "Stop"

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "   🛡️ PostgreSQL pg_hba.conf Yerel Erişim Kontrolü" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

function Find-PgHbaPath {
    # 1. Aktif PostgreSQL Windows servisinin -D <data_dir> parametresinden kesin yolu bul
    try {
        $pgServices = Get-CimInstance Win32_Service -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like "postgresql*" }
        foreach ($svc in $pgServices) {
            if ($svc.PathName -match '-D\s+"([^"]+)"') {
                $candidate = Join-Path $Matches[1] "pg_hba.conf"
                if (Test-Path $candidate) { return $candidate }
            } elseif ($svc.PathName -match '-D\s+(\S+)') {
                $candidate = Join-Path $Matches[1] "pg_hba.conf"
                if (Test-Path $candidate) { return $candidate }
            }
        }
    } catch { }

    # 2. Standart Windows kurulum dizinlerini tara
    $searchRoots = @(
        "C:\Program Files\PostgreSQL",
        "C:\PostgreSQL"
    )
    foreach ($root in $searchRoots) {
        if (Test-Path $root) {
            $found = Get-ChildItem -Path $root -Recurse -Filter "pg_hba.conf" -ErrorAction SilentlyContinue |
                Sort-Object FullName -Descending |
                Select-Object -First 1 -ExpandProperty FullName
            if ($found) { return $found }
        }
    }

    return $null
}

$hbaPath = Find-PgHbaPath
if (-not $hbaPath) {
    throw "VDS üzerinde pg_hba.conf bulunamadı; PostgreSQL erişim kuralları doğrulanamadığı için dağıtım durduruldu."
}

Write-Host "Bulunan pg_hba.conf: $hbaPath" -ForegroundColor Gray

$beginMarker = "# BEGIN ETSYMARKETPLACE LOCAL ACCESS"
$endMarker   = "# END ETSYMARKETPLACE LOCAL ACCESS"

$desiredBlock = @(
    $beginMarker,
    "host    all             all             127.0.0.1/32            scram-sha-256",
    "host    all             all             ::1/128                 scram-sha-256",
    $endMarker
) -join "`n"

$originalContent = [System.IO.File]::ReadAllText($hbaPath)
$normalized = $originalContent -replace "`r`n", "`n"

$globalAllowPattern = '(?im)^(?<indent>[ \t]*)(?<prefix>host(?:ssl|nossl)?[ \t]+all[ \t]+all[ \t]+)(?<address>0\.0\.0\.0/0|::/0)(?<separator>[ \t]+)(?<method>(?!reject\b)\S+)(?<comment>[ \t]*(?:#.*)?)$'
$globalAllowRulesFound = [System.Text.RegularExpressions.Regex]::IsMatch($normalized, $globalAllowPattern)
if ($globalAllowRulesFound) {
    $normalized = [System.Text.RegularExpressions.Regex]::Replace($normalized, $globalAllowPattern, {
        param($match)
        "{0}{1}{2}{3}reject{4}" -f `
            $match.Groups["indent"].Value, `
            $match.Groups["prefix"].Value, `
            $match.Groups["address"].Value, `
            $match.Groups["separator"].Value, `
            $match.Groups["comment"].Value
    })
    Write-Warning "Genel IPv4/IPv6 allow kuralları reject olarak değiştirilecek; özel IP izinleri korunur."
}

# Zaten dosyanın başında (aktif kural olmadan önce) ve birebir aynı blok varsa dokunma
$alreadyAtTop = $false
if ($normalized.StartsWith($desiredBlock)) {
    $alreadyAtTop = $true
}

if ($alreadyAtTop -and -not $globalAllowRulesFound) {
    Write-Host "   ✅ pg_hba.conf yerel loopback kuralları zaten dosyanın en başında ve güncel." -ForegroundColor Green
    exit 0
}

# Zaman damgalı yedek al
$timestamp = Get-Date -Format "yyyyMMddHHmmss"
$backupPath = "$hbaPath.bak.$timestamp"
Copy-Item -Path $hbaPath -Destination $backupPath -Force
Write-Host "   💾 Yedek alındı: $backupPath" -ForegroundColor Yellow

# Varsa eski işaretçi bloğunu temizle
$pattern = "(?s)# BEGIN ETSYMARKETPLACE LOCAL ACCESS.*?# END ETSYMARKETPLACE LOCAL ACCESS\n*"
$cleaned = [System.Text.RegularExpressions.Regex]::Replace($normalized, $pattern, "").TrimStart("`n")

$newContent = $desiredBlock + "`n`n" + $cleaned

# UTF-8 BOM olmadan yaz (BOM, PostgreSQL pg_hba.conf 1. satırını bozar!)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($hbaPath, $newContent, $utf8NoBom)
Write-Host "   ✅ pg_hba.conf güncellendi (127.0.0.1/32 & ::1/128 -> scram-sha-256)." -ForegroundColor Green

# PostgreSQL servisini yeniden başlat
$services = Get-Service -Name "postgresql*" -ErrorAction SilentlyContinue
if ($services) {
    foreach ($svc in $services) {
        Write-Host "   🔄 Servis yeniden başlatılıyor: $($svc.Name)..." -ForegroundColor Cyan
        Restart-Service -Name $svc.Name -Force
        $svc.WaitForStatus("Running", [TimeSpan]::FromSeconds(30))
        Write-Host "   ✅ Servis çalışıyor: $($svc.Name)" -ForegroundColor Green
    }
} else {
    throw "PostgreSQL Windows servisi bulunamadı; pg_hba.conf değişikliğinin etkinliği doğrulanamadığı için dağıtım durduruldu."
}

# 127.0.0.1:5432 TCP erişilebilirliğini doğrula
$tcpOk = $false
for ($i = 1; $i -le 15; $i++) {
    try {
        $client = New-Object System.Net.Sockets.TcpClient
        $async = $client.BeginConnect("127.0.0.1", $Port, $null, $null)
        if ($async.AsyncWaitHandle.WaitOne(1000, $false) -and $client.Connected) {
            $client.Close()
            $tcpOk = $true
            break
        }
        $client.Close()
    } catch { }
    Start-Sleep -Seconds 1
}

if ($tcpOk) {
    Write-Host "   ✅ PostgreSQL 127.0.0.1:$Port bağlantıya hazır." -ForegroundColor Green
} else {
    throw "PostgreSQL 127.0.0.1:$Port 15 saniye içinde TCP yanıtı vermedi; dağıtım durduruldu."
}
