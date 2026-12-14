[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Workspace
)

$ErrorActionPreference = "Stop"

$bundle = Join-Path $Workspace 'publish-api-vds\efbundle.exe'
if (-not (Test-Path $bundle)) {
    Write-Warning 'efbundle.exe bulunamadi, EF migration adimi atlandi.'
    exit 0
}

$candidates = @(
    'C:\Users\Administrator\Desktop\EtsyM\Api\appsettings.Local.json',
    'C:\Users\Administrator\Desktop\EtsyM\Api\appsettings.Production.json',
    'C:\Users\Administrator\Desktop\EtsyM\Api\appsettings.json',
    (Join-Path $Workspace 'publish-api-vds\appsettings.json')
)

$conn = $null
if (-not [string]::IsNullOrWhiteSpace($env:ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING)) {
    $conn = $env:ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING.Trim()
    Write-Host 'PostgreSQL baglantisi ortam degiskeninden (ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING) okundu.'
} else {
    foreach ($f in $candidates) {
        if (Test-Path $f) {
            try {
                $j = Get-Content $f -Raw | ConvertFrom-Json
                if ($j.ConnectionStrings -and $j.ConnectionStrings.PostgreSql) {
                    $conn = [string]$j.ConnectionStrings.PostgreSql
                    Write-Host ('PostgreSQL baglantisi okudu: ' + $f)
                    break
                }
            } catch { }
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($env:ETSYMARKETPLACE_POSTGRES_PASSWORD)) {
        try {
            $csb = New-Object System.Data.Common.DbConnectionStringBuilder
            $csb.psbase.ConnectionString = if ([string]::IsNullOrWhiteSpace($conn)) {
                'Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin'
            } else {
                $conn
            }
            $hasExistingPwd = ($csb.ContainsKey('Password') -and -not [string]::IsNullOrWhiteSpace([string]$csb['Password'])) -or
                              ($csb.ContainsKey('Pwd') -and -not [string]::IsNullOrWhiteSpace([string]$csb['Pwd']))
            if (-not $hasExistingPwd) {
                $csb['Password'] = $env:ETSYMARKETPLACE_POSTGRES_PASSWORD
                $conn = $csb.psbase.ConnectionString
                Write-Host 'PostgreSQL parolasi ortam degiskeninden (ETSYMARKETPLACE_POSTGRES_PASSWORD) eklendi.'
            }
        } catch { }
    }
}

if ([string]::IsNullOrWhiteSpace($conn)) {
    Write-Warning 'PostgreSql ConnectionString bulunamadi; API baslangic MigrateAsync adimina birakildi.'
    exit 0
}

try {
    $env:ConnectionStrings__PostgreSql = $conn
    Write-Host 'EF Core PostgreSQL migration bundle calistiriliyor...'
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $bundle --verbose 2>&1 | ForEach-Object { Write-Host $_ }
    } finally {
        $ErrorActionPreference = $prevEap
    }
    if ($LASTEXITCODE -ne 0) {
        Write-Warning ('efbundle cikis kodu: ' + $LASTEXITCODE + ' (mevcut sema olabilir; API idempotent bootstrapper ile devam edilecek).')
    } else {
        Write-Host 'EF Core PostgreSQL migration basariyla uygulandi.'
    }
} catch {
    Write-Warning ('efbundle hatasi (API idempotent bootstrapper ile devam edilecek): ' + $_.Exception.Message)
} finally {
    Remove-Item Env:\ConnectionStrings__PostgreSql -ErrorAction SilentlyContinue
}

exit 0
