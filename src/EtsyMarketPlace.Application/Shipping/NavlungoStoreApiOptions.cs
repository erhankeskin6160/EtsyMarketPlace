namespace EtsyMarketPlace.Application.Shipping;

using System;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// appsettings.json / appsettings.Local.json / Ortam Değişkeni tabanlı Resmî Navlungo Store API yapılandırması.
/// </summary>
public sealed class NavlungoStoreApiOptions
{
    public const string SectionName = "NavlungoStoreApi";

    /// <summary>"Qa" veya "Production".</summary>
    public string Environment { get; set; } = "Qa";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Navlungo'da kayıtlı OAuth2 callback URL (boş ise gelen isteğin host'undan üretilir).</summary>
    public string CallbackUrl { get; set; } = string.Empty;

    /// <summary>Callback sonrası kullanıcının yönlendirileceği SPA rotası (varsayılan /orders).</summary>
    public string FrontendReturnUrl { get; set; } = "/orders";

    /// <summary>Refresh token alabilmek için offline_access zorunludur.</summary>
    public string Scope { get; set; } = "openid offline_access";
}

/// <summary>
/// Admin veritabanı kaydı + appsettings/environment birleştirilerek çözümlenmiş etkin uygulama yapılandırması.
/// </summary>
public sealed record NavlungoResolvedAppConfig(
    NavlungoEnvironment Environment,
    string ClientId,
    string ClientSecret,
    string CallbackUrl,
    string FrontendReturnUrl,
    string Scope,
    string Source)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    public string EnvironmentName => NavlungoEnvironmentHelper.ToStorageString(Environment);
    public string AuthorizeBaseUrl => NavlungoEnvironmentHelper.GetAuthorizeBaseUrl(Environment);
    public string ApiBaseUrl => NavlungoEnvironmentHelper.GetApiBaseUrl(Environment);
    public string TokenUrl => NavlungoEnvironmentHelper.GetTokenEndpointUrl(Environment);
}

/// <summary>
/// Admin paneline dönen maskelenmiş Resmî Navlungo Store API uygulama yapılandırma özeti (secret asla düz metin dönmez).
/// </summary>
public sealed record NavlungoAdminAppConfigDto(
    string Environment,
    string ClientId,
    bool HasClientSecret,
    string ClientSecretMask,
    string CallbackUrl,
    string FrontendReturnUrl,
    bool IsConfigured,
    string Source,
    string AuthorizeBaseUrl,
    string ApiBaseUrl,
    DateTime? UpdatedAtUtc);

/// <summary>
/// Admin panelinden Resmî Navlungo Store API uygulama ayarlarını kaydetme isteği.
/// </summary>
public sealed class SaveNavlungoAdminAppConfigDto
{
    public string Environment { get; set; } = "Qa";
    public string ClientId { get; set; } = string.Empty;
    public string? ClientSecret { get; set; }
    public string CallbackUrl { get; set; } = string.Empty;
    public string FrontendReturnUrl { get; set; } = "/orders";
}
