namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.AdminEnterprise;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/v{version:apiVersion}")]
[Route("api")]
public sealed class AdminEnterpriseController : BaseApiController
{
    private readonly IMediator _mediator;

    public AdminEnterpriseController(IMediator mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [AllowAnonymous]
    [HttpGet("system/public-state")]
    [EndpointSummary("Aktif Global Duyuru Bannerı ve Bakım Modu Durumunu Getir")]
    public async Task<IActionResult> GetPublicSystemState(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetPublicSystemStateQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize]
    [HttpPost("support/tickets")]
    [EndpointSummary("Kullanıcı Destek / Hata Bildirimi Gönder")]
    public async Task<IActionResult> CreateSupportTicket(
        [FromBody] CreateSupportTicketDto payload,
        CancellationToken cancellationToken = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        var username = User.Identity?.Name ?? "User";
        var response = await _mediator.Send(new CreateSupportTicketCommand(userId, username, payload), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpGet("admin/enterprise/governance")]
    [EndpointSummary("Duyuru ve Bakım Modu Ayarlarını Getir (Sadece Admin)")]
    public async Task<IActionResult> GetSystemGovernance(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetSystemGovernanceQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpPut("admin/enterprise/governance")]
    [EndpointSummary("Duyuru ve Bakım Modu Ayarlarını Kaydet (Sadece Admin)")]
    public async Task<IActionResult> SaveSystemGovernance(
        [FromBody] SaveSystemGovernanceDto payload,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new SaveSystemGovernanceCommand(
                payload,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpPost("admin/enterprise/impersonate/{userId}")]
    [EndpointSummary("Salt-Okunur Destek Görünümü Başlat (AuditLog Kayıtlı)")]
    public async Task<IActionResult> StartReadOnlyImpersonation(string userId, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new StartReadOnlyImpersonationCommand(
                userId,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpPost("admin/enterprise/users/{userId}/force-logout")]
    [EndpointSummary("Kullanıcının Aktif Oturumlarını Zorla Sonlandır")]
    public async Task<IActionResult> ForceLogoutUser(string userId, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new ForceLogoutUserCommand(
                userId,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpGet("admin/enterprise/tickets")]
    [EndpointSummary("Gelen Destek & Hata Taleplerini Listele (Sadece Admin)")]
    public async Task<IActionResult> GetSupportTickets(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetSupportTicketsQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = UserRoles.AdminRoles)]
    [HttpPut("admin/enterprise/tickets/{ticketId}")]
    [EndpointSummary("Destek Talebi Durumunu ve Admin Notunu Güncelle")]
    public async Task<IActionResult> UpdateSupportTicket(
        string ticketId,
        [FromBody] UpdateSupportTicketStatusDto payload,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new UpdateSupportTicketStatusCommand(
                ticketId,
                payload,
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                User.Identity?.Name,
                HttpContext.Connection.RemoteIpAddress?.ToString()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}
