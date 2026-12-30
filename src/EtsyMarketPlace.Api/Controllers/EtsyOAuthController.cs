namespace EtsyMarketPlace.Api.Controllers;

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MediatR;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.OAuth;

[ApiController]
[Route("api/v{version:apiVersion}/etsy")]
[Route("api/etsy")]
public class EtsyOAuthController : BaseApiController
{
    private readonly IConfiguration _config;
    private readonly IMediator _mediator;
    private readonly IEtsyRateLimitStatusProvider? _rateLimitProvider;

    public EtsyOAuthController(
        IConfiguration config,
        IMediator mediator,
        IEtsyRateLimitStatusProvider? rateLimitProvider = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _rateLimitProvider = rateLimitProvider;
    }

    [HttpPost("token")]
    [Authorize(Roles = UserRoles.AdminRoles)]
    [EndpointSummary("Etsy OAuth Token Aktarımı (Yalnızca Yönetici / Masaüstü Köprüsü)")]
    public async Task<IActionResult> ImportEtsyToken([FromBody] EtsyTokenImportRequest request, CancellationToken cancellationToken)
    {
        var cmd = new ImportEtsyTokenCommand(
            request.ShopId,
            request.AccessToken,
            request.RefreshToken,
            request.AccessTokenExpiresAt,
            request.TokenType ?? "Bearer");

        var response = await _mediator.Send(cmd, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("token/status")]
    [EndpointSummary("Etsy Token Durum ve Geçerlilik Kontrolü")]
    public async Task<IActionResult> GetEtsyTokenStatus([FromQuery] string? shopId = null, CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetEtsyTokenStatusQuery(resolvedShopId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("rate-limit")]
    [EndpointSummary("Etsy API Günlük & Saniyelik Kota Durumu")]
    public IActionResult GetEtsyRateLimitStatus([FromQuery] string? shopId = null)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var snapshot = _rateLimitProvider?.GetSnapshot(resolvedShopId)
            ?? new EtsyRateLimitSnapshot(resolvedShopId, null, null, null, null, null, false, null, DateTimeOffset.UtcNow);
        return Ok(snapshot);
    }

    [HttpPost("token/refresh")]
    [EndpointSummary("Etsy Token Yenileme (Refresh Token)")]
    public async Task<IActionResult> RefreshEtsyToken([FromQuery] string? shopId = null, CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new RefreshEtsyTokenCommand(resolvedShopId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [SkipShopAccessCheck]
    [HttpGet("oauth/connect-url")]
    [EndpointSummary("Etsy OAuth v3 PKCE Yetkilendirme Bağlantısı Üret (Shop ID Gerektirmez)")]
    public async Task<IActionResult> GetEtsyOAuthConnectUrl(
        [FromQuery] string? shopId = null,
        [FromQuery] string? redirectUri = null,
        CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var response = await _mediator.Send(new GetEtsyOAuthConnectUrlQuery(shopId, redirectUri, userId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [SkipShopAccessCheck]
    [HttpPost("oauth/exchange-code")]
    [EndpointSummary("Etsy OAuth Yetki Kodunu Token'a Dönüştür ve Mağazayı Otomatik Keşfedip Bağla")]
    public async Task<IActionResult> ExchangeEtsyOAuthCode([FromBody] ExchangeCodeApiRequest request, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = User.IsInRole(UserRoles.Admin) || User.IsInRole(UserRoles.SuperAdmin);
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();

        var cmd = new ExchangeEtsyOAuthCodeCommand(
            request.ShopId,
            request.Code,
            request.State,
            request.CodeVerifier,
            request.RedirectUri,
            userId,
            isAdmin,
            remoteIp);

        var response = await _mediator.Send(cmd, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpDelete("oauth/disconnect/{shopId}")]
    [EndpointSummary("Bağlı Etsy Mağazasının Bağlantısını Kaldır")]
    public async Task<IActionResult> DisconnectEtsyShop([FromRoute] string shopId, CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = User.IsInRole(UserRoles.Admin) || User.IsInRole(UserRoles.SuperAdmin);
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();

        var cmd = new DisconnectEtsyShopCommand(shopId, userId, isAdmin, remoteIp);
        var response = await _mediator.Send(cmd, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [SkipShopAccessCheck]
    [HttpGet("token/connected-shops")]
    [HttpGet("shops/connected")]
    [EndpointSummary("Bağlı Etsy Mağazalarını Listele")]
    public async Task<IActionResult> GetConnectedShops(CancellationToken cancellationToken = default)
    {
        var isAdmin = User.IsInRole(UserRoles.Admin) || User.IsInRole(UserRoles.SuperAdmin);
        var assignedShops = ShopAccessPolicy.GetAssignedShops(User);
        var response = await _mediator.Send(new GetConnectedShopsQuery(assignedShops, isAdmin), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}
