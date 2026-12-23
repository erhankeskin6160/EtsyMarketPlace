namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Application.Features.FeatureFlags;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/v{version:apiVersion}")]
[Route("api")]
public sealed class FeatureFlagsController : BaseApiController
{
    private readonly IMediator _mediator;

    public FeatureFlagsController(IMediator mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [Authorize]
    [HttpGet("features/me")]
    [EndpointSummary("Aktif Kullanıcının Erişebileceği Özellik Bayraklarını Getir")]
    public async Task<IActionResult> GetMyFeatureFlags(CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = User.FindFirstValue(ClaimTypes.Role)
            ?? (User.IsInRole(UserRoles.SuperAdmin) ? UserRoles.SuperAdmin
                : User.IsInRole(UserRoles.Admin) ? UserRoles.Admin
                : UserRoles.StoreOwner);

        var activeShopId = Request.Headers.TryGetValue("X-Etsy-Shop-Id", out var hVal)
            ? hVal.ToString().Trim()
            : null;

        var response = await _mediator.Send(new GetMyFeatureFlagsQuery(userId, role, activeShopId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpGet("admin/feature-flags")]
    [EndpointSummary("Tüm Platform Özellik Bayraklarını Listele (Sadece Admin)")]
    public async Task<IActionResult> GetAllFeatureFlags(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetAllFeatureFlagsQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpPut("admin/feature-flags/{key}")]
    [EndpointSummary("Özellik Bayrağı Yayın Modunu ve Beta Listesini Güncelle (Sadece Admin)")]
    public async Task<IActionResult> UpdateFeatureFlag(
        string key,
        [FromBody] UpdateFeatureFlagDto payload,
        CancellationToken cancellationToken = default)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var adminName = User.Identity?.Name;
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        var response = await _mediator.Send(
            new UpdateFeatureFlagCommand(key, payload, adminId, adminName, ip),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}
