namespace EtsyMarketPlace.Api.Controllers;

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MediatR;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Settings;

[ApiController]
[Route("api/v{version:apiVersion}")]
[Route("api")]
public class SettingsController : BaseApiController
{
    private readonly IConfiguration _config;
    private readonly IMediator _mediator;

    public SettingsController(
        IConfiguration config,
        IMediator mediator)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [HttpGet("settings/ai")]
    [SkipShopAccessCheck]
    [EndpointSummary("Aktif Kullanıcının AI Model ve API Anahtarlarını PostgreSQL'den Getir")]
    public async Task<IActionResult> GetAiSettings([FromQuery] string shopId = "53236321", CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isApiClient = string.Equals(userId, "api-client", StringComparison.OrdinalIgnoreCase);
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetAiSettingsRequest(resolvedShopId, userId, isApiClient), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("settings/ai")]
    [SkipShopAccessCheck]
    [EndpointSummary("Aktif Kullanıcının AI Model Ayarlarını ve API Anahtarlarını PostgreSQL'de Şifreli Sakla")]
    public async Task<IActionResult> SaveAiSettings([FromBody] SaveAiSettingsApiRequest request, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isApiClient = string.Equals(userId, "api-client", StringComparison.OrdinalIgnoreCase);
        var resolvedShopId = ResolveShopId(request.ShopId, _config);
        var response = await _mediator.Send(new SaveAiSettingsCommandRequest(resolvedShopId, request.SettingsJson, userId, isApiClient), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("settings/ai/summary")]
    [SkipShopAccessCheck]
    [EndpointSummary("Aktif Kullanıcının AI Model Özeti ve Maskeli Anahtar Durumunu Getir (Ham Anahtar İçermez)")]
    public async Task<IActionResult> GetAiSettingsSummary([FromQuery] string? shopId = null, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isApiClient = string.Equals(userId, "api-client", StringComparison.OrdinalIgnoreCase);
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetAiSettingsSummaryRequest(resolvedShopId, userId, isApiClient), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("settings/ai/migrate-keys")]
    [SkipShopAccessCheck]
    [EndpointSummary("Tarayıcıdaki Eski AI Anahtarlarını Sunucuya Tek Seferlik Güvenle Aktar (Ham Anahtar Döndürmez)")]
    public async Task<IActionResult> MigrateUserAiKeys([FromBody] MigrateUserAiKeysApiRequest request, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isApiClient = string.Equals(userId, "api-client", StringComparison.OrdinalIgnoreCase);
        var resolvedShopId = ResolveShopId(request.ShopId, _config);
        var response = await _mediator.Send(new MigrateUserAiKeysCommand(resolvedShopId, request.LegacySettingsJson, userId, isApiClient), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("etsy/settings/credentials")]
    [Authorize(Roles = EtsyMarketPlace.Application.Auth.UserRoles.AdminRoles)]
    [EndpointSummary("Etsy App Geliştirici Anahtarlarını Getir (Maskeli, Yalnızca Yönetici)")]
    public async Task<IActionResult> GetEtsyAppCredentials([FromQuery] string shopId = "53236321", CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var cfgKey = _config["Etsy:ApiKey"] ?? string.Empty;
        var cfgSecret = _config["Etsy:SharedSecret"] ?? string.Empty;
        var redirectUri = _config["Etsy:RedirectUri"] ?? "http://localhost:4200/settings/etsy-api";

        var response = await _mediator.Send(new GetEtsyCredentialsRequest(resolvedShopId, cfgKey, cfgSecret, redirectUri), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("etsy/settings/credentials")]
    [Authorize(Roles = EtsyMarketPlace.Application.Auth.UserRoles.SuperAdmin)]
    [EndpointSummary("Etsy App Geliştirici Anahtarlarını Kaydet (Sadece SuperAdmin)")]
    public async Task<IActionResult> SaveEtsyAppCredentials([FromBody] SaveEtsyAppCredentialsRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new SaveEtsyCredentialsCommandRequest(request), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("etsy/settings/telegram")]
    [EndpointSummary("Mağaza Telegram Bildirim Ayarlarını Getir (Maskeli)")]
    public async Task<IActionResult> GetTelegramSettings([FromQuery] string shopId = "53236321", CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetTelegramSettingsRequest(resolvedShopId), ct);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("etsy/settings/telegram")]
    [EndpointSummary("Mağaza Telegram Ayarlarını Kaydet (Şifreli)")]
    public async Task<IActionResult> SaveTelegramSettings([FromBody] SaveTelegramSettingsRequest request, CancellationToken ct = default)
    {
        var response = await _mediator.Send(new SaveTelegramSettingsCommandRequest(request), ct);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("etsy/settings/carrier-sessions")]
    [EndpointSummary("Kargo Taşıyıcı Oturumlarını Getir (Maskeli)")]
    public async Task<IActionResult> GetCarrierSessions([FromQuery] string shopId = "53236321", CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetPersistedCarrierSessionsRequest(resolvedShopId), ct);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("etsy/settings/carrier-sessions")]
    [EndpointSummary("Kargo Taşıyıcı Oturumunu Kaydet (Şifreli)")]
    public async Task<IActionResult> SaveCarrierSession([FromBody] SaveCarrierSessionRequest request, CancellationToken ct = default)
    {
        var response = await _mediator.Send(new SaveCarrierSessionCommandRequest(request), ct);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("etsy/shop/performance")]
    [EndpointSummary("Mağaza Performans Geçmişini Getir")]
    public async Task<IActionResult> GetShopPerformanceHistory([FromQuery] long shopId = 53236321, CancellationToken ct = default)
    {
        var response = await _mediator.Send(new GetShopPerformanceHistoryRequest(shopId), ct);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}
