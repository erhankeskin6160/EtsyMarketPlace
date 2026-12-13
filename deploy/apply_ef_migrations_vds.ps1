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
foreach ($f in $candidates) {
    if (Test-Path $f) {
        try {
            $j = Get-Content $f -Raw | ConvertFrom-Json
            if ($j.ConnectionStrings -and $j.ConnectionStrings.PostgreSql) {
                $conn = $j.ConnectionStrings.PostgreSql
                Write-Host ('PostgreSQL baglantisi okudu: ' + $f)
                break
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
