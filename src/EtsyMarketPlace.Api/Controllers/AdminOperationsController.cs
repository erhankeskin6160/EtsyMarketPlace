namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.AdminOperations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[Authorize(Roles = UserRoles.AdminRoles)]
[ApiController]
[Route("api/v{version:apiVersion}/admin/operations")]
[Route("api/admin/operations")]
public sealed class AdminOperationsController : BaseApiController
{
    private readonly IMediator _mediator;

    public AdminOperationsController(IMediator mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [HttpGet("overview")]
    [EndpointSummary("Bağlı Mağaza OAuth Sağlığı, 429 Telemetri ve AI Maliyet Özeti")]
    public async Task<IActionResult> GetOverview([FromQuery] int days = 30, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetAdminOperationsOverviewQuery(days), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shops/{shopId}/refresh-token")]
    [EndpointSummary("Seçili Mağazanın Etsy OAuth Tokenını Zorla Yenile")]
    public async Task<IActionResult> RefreshShopToken(string shopId, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new AdminRefreshShopTokenCommand(
                shopId,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shops/{shopId}/force-sync")]
    [EndpointSummary("Seçili Mağaza İçin Zorunlu Sipariş & Finans Senkronizasyonu Başlat")]
    public async Task<IActionResult> ForceSyncShop(
        string shopId,
        [FromQuery] int daysBack = 7,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new AdminForceSyncShopCommand(
                shopId,
                daysBack,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("ai-governance")]
    [EndpointSummary("Global AI Fallback ve Aylık Bütçe Politikasını Kaydet")]
    public async Task<IActionResult> SaveAiGovernancePolicy(
        [FromBody] SaveAiGovernancePolicyDto payload,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new SaveAiGovernancePolicyCommand(
                payload,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}
