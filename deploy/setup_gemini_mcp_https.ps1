<#
.SYNOPSIS
    EtsyMarketPlace VDS API icin Gemini MCP OAuth 2.0 ortam degiskenlerini uretir
    ve domainsiz HTTPS (5-180-81-148.sslip.io + Caddy) kurulum adimlarini gosterir.
.EXAMPLE
    .\deploy\setup_gemini_mcp_https.ps1 -PublicHost "5-180-81-148.sslip.io"
#>
param(
    [string]$PublicHost = "5-180-81-148.sslip.io",
    [string]$ClientId = "gemini-etsymarketplace-mcp",
    [switch]$PersistMachineEnv
)

$ErrorActionPreference = "Stop"

# Guclu, kriptografik olarak rastgele 32 byte Client Secret uret (kodda sabit sir tutulmaz)
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$clientSecret = [Convert]::ToBase64String($bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=')
$publicBaseUrl = "https://$PublicHost"

if ($PersistMachineEnv) {
    [Environment]::SetEnvironmentVariable("ETSYMARKETPLACE_MCP_OAUTH_CLIENT_ID", $ClientId, "Machine")
    [Environment]::SetEnvironmentVariable("ETSYMARKETPLACE_MCP_OAUTH_CLIENT_SECRET", $clientSecret, "Machine")
    [Environment]::SetEnvironmentVariable("ETSYMARKETPLACE_MCP_PUBLIC_BASE_URL", $publicBaseUrl, "Machine")
    Write-Host "[OK] Ortam degiskenleri Machine seviyesine kaydedildi. API servisini yeniden baslatin." -ForegroundColor Green
}
else {
    Write-Host "[BILGI] Kalici kaydetmek icin -PersistMachineEnv parametresiyle calistirin." -ForegroundColor Yellow
}

Write-Host ""
Write-Host "=== GEMINI WEB BAGLAYICI BILGILERI ===" -ForegroundColor Cyan
Write-Host "MCP Sunucu URL'si     : $publicBaseUrl/api/v1/etsy/mcp"
Write-Host "OAuth Istemci Kimligi : $ClientId"
Write-Host "OAuth Istemci Sirri   : $clientSecret"
Write-Host "Metadata (OAuth)      : $publicBaseUrl/.well-known/oauth-authorization-server"
Write-Host "Metadata (Resource)   : $publicBaseUrl/.well-known/oauth-protected-resource"
Write-Host ""
Write-Host "=== HTTPS SECENEGI 1: Caddy (Sabit URL, 80/443 acik olmali) ===" -ForegroundColor Cyan
Write-Host "1) Caddy indirin: winget install CaddyServer.Caddy"
Write-Host "2) deploy\Caddyfile.mcp.example dosyasini Caddyfile olarak kopyalayin"
Write-Host "3) Calistirin: caddy run --config .\Caddyfile"
Write-Host ""
Write-Host "=== HTTPS SECENEGI 2: Cloudflare Quick Tunnel (Port acmaya gerek yok) ===" -ForegroundColor Cyan
Write-Host "1) winget install Cloudflare.cloudflared"
Write-Host "2) cloudflared tunnel --url http://localhost:5263"
Write-Host "   Verilen https://*.trycloudflare.com adresinin sonuna /api/v1/etsy/mcp ekleyin."
