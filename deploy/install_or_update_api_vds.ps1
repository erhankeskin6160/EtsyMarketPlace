[CmdletBinding()]
param(
	[Parameter(Mandatory = $true)]
	[string]$PackagePath,
	[string]$InstallPath = "C:\Users\Administrator\Desktop\EtsyM\Api",
	[int]$Port = 5263,
	[string]$ApiKey = $env:ETSYMARKETPLACE_API_KEY,
	[string]$PostgresConnectionString = $env:ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING,
	[string]$PostgresPassword = $env:ETSYMARKETPLACE_POSTGRES_PASSWORD,
	[string]$EtsyApiKey = $env:ETSY_API_KEY,
	[string]$EtsySharedSecret = $env:ETSY_SHARED_SECRET,
	[string]$EtsyRedirectUri = $env:ETSY_REDIRECT_URI
)

$ErrorActionPreference = "Continue"

function Test-PgConnectionStringHasPassword {
	param([string]$ConnectionString)
	if ([string]::IsNullOrWhiteSpace($ConnectionString)) { return $false }
	try {
		$csb = New-Object System.Data.Common.DbConnectionStringBuilder
		$csb.psbase.ConnectionString = $ConnectionString
		foreach ($key in @("Password", "Pwd")) {
			if ($csb.ContainsKey($key) -and -not [string]::IsNullOrWhiteSpace([string]$csb[$key])) {
				return $true
			}
		}
		return $false
	} catch {
		return $false
	}
}

function Merge-PgConnectionStringPassword {
	param(
		[string]$BaseConnectionString,
		[string]$Password
	)
	$effectiveBase = if ([string]::IsNullOrWhiteSpace($BaseConnectionString)) {
		"Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin"
	} else {
		$BaseConnectionString
	}
	$csb = New-Object System.Data.Common.DbConnectionStringBuilder
	$csb.psbase.ConnectionString = $effectiveBase
	$csb["Password"] = $Password
	return $csb.psbase.ConnectionString
}

if ([string]::IsNullOrWhiteSpace($ApiKey)) {
	throw "ETSYMARKETPLACE_API_KEY ortam değişkenini ayarlayın veya -ApiKey parametresi sağlayın."
}

$exeName = "EtsyMarketPlace.Api.exe"

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "   🚀 VDS API Dağıtım Betiği Başlatılıyor" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "Gelen PackagePath: $PackagePath" -ForegroundColor Gray
Write-Host "Hedef InstallPath: $InstallPath" -ForegroundColor Gray
Write-Host "Port: $Port" -ForegroundColor Gray

if (-not $ApiKey) {
    throw "API anahtarı (ApiKey) sağlanmadı. Lütfen ETSYMARKETPLACE_API_KEY ortam değişkenini ayarlayın."
}

# 1. PackagePath kontrolü ve alt klasör arama
if (-not (Test-Path (Join-Path $PackagePath $exeName))) {
	Write-Host "Ana dizinde $exeName bulunamadı, alt dizinler taranıyor..." -ForegroundColor Yellow
	$found = Get-ChildItem -Path $PackagePath -Filter $exeName -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
	if ($found) {
		$PackagePath = $found.DirectoryName
		Write-Host "   ✅ Paket klasörü bulundu: $PackagePath" -ForegroundColor Green
	} else {
		Write-Host "Klasör içeriği:" -ForegroundColor Red
		Get-ChildItem -Path $PackagePath -Recurse -ErrorAction SilentlyContinue | Select-Object -First 20 FullName | Out-String | Write-Host -ForegroundColor Red
		throw "API publish paketi bulunamadı: $exeName ($PackagePath içinde)"
	}
}

$targetExe = Join-Path $InstallPath $exeName
New-Item -ItemType Directory -Force -Path $InstallPath -ErrorAction SilentlyContinue | Out-Null
New-Item -ItemType Directory -Force -Path "C:\ProgramData\EtsyMarketPlace\keys" -ErrorAction SilentlyContinue | Out-Null

# 2. Port ve Süreç Temizliği (Güvenli & Zorlamalı)
Write-Host "[1/5] Port $Port dinleyen ve çalışan API süreçleri durduruluyor..." -ForegroundColor Cyan

# 2.1. taskkill ile kesin sonlandırma
try {
	taskkill.exe /F /IM $exeName /T 2>&1 | Out-Null
} catch { }

# 2.2. Port 5263'ü dinleyen PID'leri kapatma
try {
	$listeningPids = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique
	foreach ($pidToKill in $listeningPids) {
		if ($pidToKill -gt 4) {
			Write-Host "      Port $Port dinleyen PID durduruluyor: $pidToKill" -ForegroundColor Yellow
			Stop-Process -Id $pidToKill -Force -ErrorAction SilentlyContinue
		}
	}
} catch { }

# 2.3. Win32_Process taraması
try {
	$procs = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object { 
		$_.Name -eq $exeName -or 
		($_.Name -eq "dotnet.exe" -and $_.CommandLine -like "*EtsyMarketPlace.Api*")
	}
	foreach ($process in $procs) {
		Write-Host "      API süreci durduruluyor: $($process.Name) (PID: $($process.ProcessId))..." -ForegroundColor Yellow
		Stop-Process -Id $process.ProcessId -Force -ErrorAction SilentlyContinue
	}
} catch { }

Start-Sleep -Seconds 2

# 2.4. Hedef dosya kilidinin serbest kalmasını bekleme
for ($wait = 1; $wait -le 10; $wait++) {
	if (-not (Test-Path $targetExe)) { break }
	try {
		$stream = [System.IO.File]::Open($targetExe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
		if ($stream) {
			$stream.Close()
			$stream.Dispose()
			break
		}
	} catch {
		Write-Host "      Hedef dosya kilitli, serbest kalması bekleniyor ($wait/10)..." -ForegroundColor Yellow
		try { taskkill.exe /F /IM $exeName /T 2>&1 | Out-Null } catch { }
		Start-Sleep -Seconds 1
	}
}

# 3. appsettings.Production.json yedeğini al
Write-Host "[2/5] Mevcut ayarlar kontrol ediliyor..." -ForegroundColor Cyan
$appSettings = Join-Path $InstallPath "appsettings.Production.json"
$savedProdSettings = $null
if (Test-Path $appSettings) {
	$savedProdSettings = Get-Content $appSettings -Raw -ErrorAction SilentlyContinue
}

# 4. Dosyaları kopyala
Write-Host "[3/5] Yeni API dosyaları kopyalanıyor..." -ForegroundColor Cyan
$copySuccess = $false
for ($attempt = 1; $attempt -le 5; $attempt++) {
	try {
		$sourceItems = Get-ChildItem -Path $PackagePath
		foreach ($item in $sourceItems) {
			Copy-Item -Path $item.FullName -Destination $InstallPath -Recurse -Force -ErrorAction Stop
		}
		$copySuccess = $true
		break
	} catch {
		Write-Warning "Dosya kopyalama denemesi $attempt/5 başarısız: $($_.Exception.Message). 2 sn bekleniyor..."
		try { taskkill.exe /F /IM $exeName /T 2>&1 | Out-Null } catch { }
		Start-Sleep -Seconds 2
	}
}

if (-not $copySuccess) {
	throw "API dosyaları kopyalanamadı: $InstallPath"
}

$sourceWwwroot = Join-Path $PackagePath "wwwroot"
$targetWwwroot = Join-Path $InstallPath "wwwroot"
$generatedAssetPattern = '^(main|polyfills|styles|chunk|runtime)-[A-Z0-9]+\.js$|^styles-[A-Z0-9]+\.css$'
$staleAssetCutoffUtc = (Get-Date).ToUniversalTime().AddHours(-24)
if ((Test-Path (Join-Path $sourceWwwroot "index.html")) -and (Test-Path $targetWwwroot)) {
	$staleAssets = @(Get-ChildItem -LiteralPath $targetWwwroot -File | Where-Object {
		$_.Name -match $generatedAssetPattern -and
		-not (Test-Path -LiteralPath (Join-Path $sourceWwwroot $_.Name)) -and
		$_.LastWriteTimeUtc -lt $staleAssetCutoffUtc
	})
	foreach ($staleAsset in $staleAssets) {
		Remove-Item -LiteralPath $staleAsset.FullName -Force -ErrorAction Stop
	}
}

# 5. Ayarları geri yükle ve PostgreSQL bağlantı dizesini doğrula
$localSettingsPath = Join-Path $InstallPath "appsettings.Local.json"
$baseSettingsPath = Join-Path $InstallPath "appsettings.json"

$existingLocalPgConn = $null
if (Test-Path $localSettingsPath) {
	try {
		$localObj = Get-Content $localSettingsPath -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
		if ($localObj.ConnectionStrings -and $localObj.ConnectionStrings.PostgreSql) {
			$existingLocalPgConn = [string]$localObj.ConnectionStrings.PostgreSql
		}
	} catch { }
}

$basePgConn = $null
if (Test-Path $baseSettingsPath) {
	try {
		$baseObj = Get-Content $baseSettingsPath -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
		if ($baseObj.ConnectionStrings -and $baseObj.ConnectionStrings.PostgreSql) {
			$basePgConn = [string]$baseObj.ConnectionStrings.PostgreSql
		}
	} catch { }
}

$jsonObj = $null
if ($savedProdSettings) {
	try {
		$jsonObj = $savedProdSettings | ConvertFrom-Json
	} catch {
		$jsonObj = $null
	}
}
if (-not $jsonObj) {
	$jsonObj = [PSCustomObject]@{
		EtsyIntegration = [PSCustomObject]@{ DatabasePath = "%ProgramData%\\EtsyMarketPlace\\etsy-finance.db" }
		Security = [PSCustomObject]@{ ApiKey = $ApiKey; AllowedShopIds = @() }
	}
}

if (-not $jsonObj.Security) { $jsonObj | Add-Member -MemberType NoteProperty -Name "Security" -Value ([PSCustomObject]@{}) }
$jsonObj.Security.ApiKey = $ApiKey
if ($jsonObj.Security.PSObject.Properties["AllowedShopIds"] -and $jsonObj.Security.AllowedShopIds) {
	$healedShops = @(
		$jsonObj.Security.AllowedShopIds |
		ForEach-Object { if ("$_".Trim() -eq "523236321") { "53236321" } else { "$_".Trim() } } |
		Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
		Select-Object -Unique
	)
	if ($healedShops.Count -eq 1 -and $healedShops[0] -eq "53236321") {
		$jsonObj.Security.AllowedShopIds = @()
		Write-Host "   ℹ️ Eski tek-mağaza Security:AllowedShopIds ([53236321]) çoklu kiracılı SaaS için temizlendi." -ForegroundColor Cyan
	} else {
		$jsonObj.Security.AllowedShopIds = @($healedShops)
	}
}

$existingProdPgConn = $null
if ($jsonObj.PSObject.Properties["ConnectionStrings"] -and $jsonObj.ConnectionStrings -and $jsonObj.ConnectionStrings.PSObject.Properties["PostgreSql"]) {
	$existingProdPgConn = [string]$jsonObj.ConnectionStrings.PostgreSql
}

$resolvedPgConn = $null
if (-not [string]::IsNullOrWhiteSpace($PostgresConnectionString)) {
	$resolvedPgConn = $PostgresConnectionString.Trim()
	Write-Host "   ✅ PostgreSQL bağlantı dizesi dağıtım gizli değişkeninden (ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING) yapılandırılıyor." -ForegroundColor Green
} elseif (-not [string]::IsNullOrWhiteSpace($PostgresPassword)) {
	$templateConn = if (-not [string]::IsNullOrWhiteSpace($existingProdPgConn)) {
		$existingProdPgConn
	} elseif (-not [string]::IsNullOrWhiteSpace($existingLocalPgConn)) {
		$existingLocalPgConn
	} else {
		$basePgConn
	}
	$resolvedPgConn = Merge-PgConnectionStringPassword -BaseConnectionString $templateConn -Password $PostgresPassword
	Write-Host "   ✅ PostgreSQL parolası dağıtım gizli değişkeninden (ETSYMARKETPLACE_POSTGRES_PASSWORD) yapılandırılıyor." -ForegroundColor Green
}

if (-not [string]::IsNullOrWhiteSpace($resolvedPgConn)) {
	if (-not $jsonObj.PSObject.Properties["ConnectionStrings"] -or -not $jsonObj.ConnectionStrings) {
		$jsonObj | Add-Member -MemberType NoteProperty -Name "ConnectionStrings" -Value ([PSCustomObject]@{}) -Force
	}
	$jsonObj.ConnectionStrings | Add-Member -MemberType NoteProperty -Name "PostgreSql" -Value $resolvedPgConn -Force
	$existingProdPgConn = $resolvedPgConn
}

$machinePgConn = [Environment]::GetEnvironmentVariable("ConnectionStrings__PostgreSql", "Machine")
$machinePgPass = [Environment]::GetEnvironmentVariable("ETSYMARKETPLACE_POSTGRES_PASSWORD", "Machine")
$hasEffectivePgPassword = (Test-PgConnectionStringHasPassword $existingProdPgConn) -or
	(Test-PgConnectionStringHasPassword $existingLocalPgConn) -or
	(Test-PgConnectionStringHasPassword $machinePgConn) -or
	(-not [string]::IsNullOrWhiteSpace($machinePgPass))

if (-not $hasEffectivePgPassword) {
	throw "PostgreSQL bağlantı parolası bulunamadı! GitHub 'production' ortamında ETSYMARKETPLACE_POSTGRES_PASSWORD (veya ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING) secret'ını tanımlayın ya da VDS üzerindeki '$appSettings' / '$localSettingsPath' dosyasına parolalı ConnectionStrings:PostgreSql ekleyin."
}

if (-not [string]::IsNullOrWhiteSpace($EtsyApiKey) -or -not [string]::IsNullOrWhiteSpace($EtsySharedSecret) -or -not [string]::IsNullOrWhiteSpace($EtsyRedirectUri)) {
	if (-not $jsonObj.PSObject.Properties["Etsy"] -or -not $jsonObj.Etsy) {
		$jsonObj | Add-Member -MemberType NoteProperty -Name "Etsy" -Value ([PSCustomObject]@{}) -Force
	}
	if (-not [string]::IsNullOrWhiteSpace($EtsyApiKey)) {
		$jsonObj.Etsy | Add-Member -MemberType NoteProperty -Name "ApiKey" -Value $EtsyApiKey.Trim() -Force
	}
	if (-not [string]::IsNullOrWhiteSpace($EtsySharedSecret)) {
		$jsonObj.Etsy | Add-Member -MemberType NoteProperty -Name "SharedSecret" -Value $EtsySharedSecret.Trim() -Force
	}
	if (-not [string]::IsNullOrWhiteSpace($EtsyRedirectUri)) {
		$jsonObj.Etsy | Add-Member -MemberType NoteProperty -Name "RedirectUri" -Value $EtsyRedirectUri.Trim() -Force
	}
	Write-Host "   ✅ Etsy Developer uygulama anahtarları dağıtım gizli değişkenlerinden (ETSY_API_KEY / ETSY_SHARED_SECRET) yapılandırıldı." -ForegroundColor Green
}

$savedProdSettings = $jsonObj | ConvertTo-Json -Depth 5
Set-Content $appSettings -Value $savedProdSettings -Encoding UTF8 -ErrorAction SilentlyContinue

# 6. Güvenlik duvarı kuralı
try {
	if (-not (Get-NetFirewallRule -DisplayName "EtsyMarketPlace API $Port" -ErrorAction SilentlyContinue)) {
		New-NetFirewallRule -DisplayName "EtsyMarketPlace API $Port" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow -ErrorAction SilentlyContinue | Out-Null
	}
} catch { }

# 7. API'yi başlat (GitHub Actions Runner orphan temizliğinden izole)
Write-Host "[4/5] API başlatılıyor (arka plan servisi olarak)..." -ForegroundColor Cyan
$env:ASPNETCORE_ENVIRONMENT = "Production"
$env:RUNNER_TRACKING_ID = ""
$arguments = "--urls http://0.0.0.0:$Port"
$logOut = Join-Path $InstallPath "api_startup.log"
$logErr = Join-Path $InstallPath "api_startup_err.log"

$startParams = @{
	CommandLine = "cmd.exe /c `"`"$targetExe`" $arguments > `"$logOut`" 2> `"$logErr`"`""
	CurrentDirectory = $InstallPath
}
$createResult = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments $startParams
if ($createResult.ReturnValue -ne 0) {
	Write-Warning "Win32_Process Create dönüş kodu: $($createResult.ReturnValue). Start-Process ile deneniyor..."
	Start-Process -FilePath $targetExe -ArgumentList $arguments -WorkingDirectory $InstallPath -WindowStyle Hidden
}

# 8. Sağlık kontrolü (45 saniye toleranslı)
Write-Host "[5/5] Sağlık kontrolü yapılıyor (http://127.0.0.1:$Port/health)..." -ForegroundColor Cyan
$healthy = $false
$lastError = ""
for ($i = 1; $i -le 45; $i++) {
	Start-Sleep -Seconds 1
	try {
		$health = Invoke-RestMethod "http://127.0.0.1:$Port/health" -TimeoutSec 3
		if ($health.status -in @("Healthy", "Degraded")) {
			$healthy = $true
			Write-Host "   ✅ API sağlık durumu doğrulandı: $($health.status)" -ForegroundColor Green
			break
		}
	} catch {
		$lastError = $_.Exception.Message
		if ($_.Exception.Response) {
			try {
				$stream = $_.Exception.Response.GetResponseStream()
				$reader = New-Object System.IO.StreamReader($stream)
				$body = $reader.ReadToEnd()
				$lastError = "$($_.Exception.Message) -> $body"
			} catch { }
		}
		if ($i % 5 -eq 0) {
			Write-Host "   API sağlık kontrolü bekleniyor ($i/45)... ($lastError)" -ForegroundColor DarkGray
		}
	}
}

if (-not $healthy) {
	if (Test-Path $logErr) {
		Write-Host "=== API HATA GÜNLÜĞÜ (api_startup_err.log) ===" -ForegroundColor Red
		Get-Content $logErr -Tail 30 -ErrorAction SilentlyContinue | Write-Host -ForegroundColor Red
	}
	if (Test-Path $logOut) {
		Write-Host "=== API ÇIKTI GÜNLÜĞÜ (api_startup.log) ===" -ForegroundColor Yellow
		Get-Content $logOut -Tail 30 -ErrorAction SilentlyContinue | Write-Host -ForegroundColor Yellow
	}
	throw "API 45 saniye içinde sağlıklı duruma geçmedi: $targetExe (Son hata: $lastError)"
}

Write-Host "   ✅ API başarıyla çalışıyor: http://0.0.0.0:$Port" -ForegroundColor Green
Write-Host "=================================================================" -ForegroundColor Green
