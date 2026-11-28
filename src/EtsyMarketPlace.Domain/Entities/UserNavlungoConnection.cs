namespace EtsyMarketPlace.Domain.Entities;

using System;

/// <summary>
/// Kullanıcı bazlı şifreli Resmî Navlungo Store API OAuth2 bağlantısı (PostgreSQL: user_navlungo_connections).
/// AspNetUsers("Id") ile 1:1 yabancı anahtar (ON DELETE CASCADE) ilişkisine sahiptir.
/// </summary>
public class UserNavlungoConnection
{
    public string UserId { get; set; } = string.Empty;
    public string Environment { get; set; } = "Qa";
    public string EncryptedAccessToken { get; set; } = string.Empty;
    public string EncryptedRefreshToken { get; set; } = string.Empty;
    public DateTime AccessTokenExpiresAtUtc { get; set; } = DateTime.UtcNow;
    public string StoreId { get; set; } = string.Empty;
    public string StoreName { get; set; } = string.Empty;
    public string IossNumber { get; set; } = string.Empty;
    public string ConnectionStatus { get; set; } = "Disconnected";
    public string? LastError { get; set; }
    public DateTime ConnectedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// SaaS platformu düzeyinde Resmî Navlungo Store API uygulama kimlik bilgileri (PostgreSQL: navlungo_app_configs).
/// Admin panelinden QA/Production geçişi ve şifreli ClientSecret yönetimi için kullanılır.
/// </summary>
public class NavlungoAppConfigEntity
{
    public string Id { get; set; } = "default";
    public string Environment { get; set; } = "Qa";
    public string ClientId { get; set; } = string.Empty;
    public string EncryptedClientSecret { get; set; } = string.Empty;
    public string CallbackUrl { get; set; } = string.Empty;
    public string FrontendReturnUrl { get; set; } = "/orders";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
