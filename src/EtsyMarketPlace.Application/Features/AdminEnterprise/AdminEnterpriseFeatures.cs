namespace EtsyMarketPlace.Application.Features.AdminEnterprise;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using FluentValidation;
using MediatR;

// --- Queries & Commands ---

public sealed record GetPublicSystemStateQuery : IRequest<ServiceResponse>;

public sealed record GetSystemGovernanceQuery : IRequest<ServiceResponse>;

public sealed record SaveSystemGovernanceCommand(
    SaveSystemGovernanceDto Payload,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

public sealed record StartReadOnlyImpersonationCommand(
    string TargetUserId,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

public sealed record ForceLogoutUserCommand(
    string TargetUserId,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

public sealed record CreateSupportTicketCommand(
    string UserId,
    string Username,
    CreateSupportTicketDto Payload) : IRequest<ServiceResponse>;

public sealed record GetSupportTicketsQuery : IRequest<ServiceResponse>;

public sealed record UpdateSupportTicketStatusCommand(
    string TicketId,
    UpdateSupportTicketStatusDto Payload,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

// --- Validators ---

public sealed class CreateSupportTicketCommandValidator : AbstractValidator<CreateSupportTicketCommand>
{
    public CreateSupportTicketCommandValidator()
    {
        RuleFor(x => x.Payload).NotNull();
        When(x => x.Payload is not null, () =>
        {
            RuleFor(x => x.Payload.Subject).NotEmpty().MaximumLength(160).WithMessage("Konu zorunludur (maks. 160 karakter).");
            RuleFor(x => x.Payload.Message).NotEmpty().MaximumLength(2000).WithMessage("Mesaj zorunludur (maks. 2000 karakter).");
        });
    }
}

public sealed class UpdateSupportTicketStatusCommandValidator : AbstractValidator<UpdateSupportTicketStatusCommand>
{
    public UpdateSupportTicketStatusCommandValidator()
    {
        RuleFor(x => x.TicketId).NotEmpty();
        RuleFor(x => x.Payload).NotNull();
        When(x => x.Payload is not null, () =>
        {
            RuleFor(x => x.Payload.Status)
                .Must(SupportTicketStatuses.IsValid)
                .WithMessage("Geçersiz destek durumu (Open, InProgress, Resolved).");
        });
    }
}

// --- Handlers ---

public sealed class GetPublicSystemStateHandler(ISystemGovernanceStore store)
    : IRequestHandler<GetPublicSystemStateQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetPublicSystemStateQuery request, CancellationToken cancellationToken)
    {
        var gov = await store.GetAsync(cancellationToken);
        var state = AuditDiffFormatter.EvaluatePublicState(gov, DateTimeOffset.UtcNow);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, state);
    }
}

public sealed class GetSystemGovernanceHandler(ISystemGovernanceStore store)
    : IRequestHandler<GetSystemGovernanceQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetSystemGovernanceQuery request, CancellationToken cancellationToken)
    {
        var gov = await store.GetAsync(cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, gov);
    }
}

public sealed class SaveSystemGovernanceHandler(
    ISystemGovernanceStore store,
    IUserRepository userRepository) : IRequestHandler<SaveSystemGovernanceCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveSystemGovernanceCommand request, CancellationToken cancellationToken)
    {
        var before = await store.GetAsync(cancellationToken);
        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");
        var after = await store.SaveAsync(request.Payload, actor, cancellationToken);

        var diff = AuditDiffFormatter.BuildDiff(
            ("BakımModu", before.MaintenanceModeEnabled, after.MaintenanceModeEnabled),
            ("DuyuruAktif", before.AnnouncementEnabled, after.AnnouncementEnabled),
            ("DuyuruSeviye", before.AnnouncementSeverity, after.AnnouncementSeverity),
            ("DuyuruMesaj", before.AnnouncementMessage, after.AnnouncementMessage));

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "UpdateSystemGovernance",
                $"Sistem ayarları güncellendi: {diff}",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Duyuru ve bakım modu ayarları kaydedildi.", after);
    }
}

public sealed class StartReadOnlyImpersonationHandler(
    IUserRepository userRepository) : IRequestHandler<StartReadOnlyImpersonationCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(StartReadOnlyImpersonationCommand request, CancellationToken cancellationToken)
    {
        var target = await userRepository.GetByIdAsync(request.TargetUserId, cancellationToken);
        if (target is null)
            return ServiceResponse.CreateNotFound("İncelenecek kullanıcı bulunamadı.");

        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");
        var startedAt = DateTimeOffset.UtcNow;

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "ReadOnlyImpersonateStart",
                $"Salt-okunur destek görünümü başlatıldı: {target.Username} ({target.Id})",
                request.RemoteIpAddress,
                startedAt),
            cancellationToken);

        var ctx = new ImpersonationContextDto(
            target.Id,
            target.Username,
            target.Email,
            target.Role,
            target.AssignedShopIds,
            target.SubscriptionPlanId,
            target.MonthlyAiTokenQuota,
            ReadOnly: true,
            StartedAt: startedAt);

        return ServiceResponse.CreateSuccess("Salt-okunur destek görünümü başlatıldı.", ctx);
    }
}

public sealed class ForceLogoutUserHandler(
    IUserRepository userRepository,
    ISessionRevocationService revocationService) : IRequestHandler<ForceLogoutUserCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ForceLogoutUserCommand request, CancellationToken cancellationToken)
    {
        var target = await userRepository.GetByIdAsync(request.TargetUserId, cancellationToken);
        if (target is null)
            return ServiceResponse.CreateNotFound("Kullanıcı bulunamadı.");

        var revokedAt = revocationService.RevokeUserSessions(target.Id);
        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "ForceLogoutUser",
                $"Kullanıcı oturumları yönetici tarafından sonlandırıldı: {target.Username} ({target.Id})",
                request.RemoteIpAddress,
                revokedAt),
            cancellationToken);

        return ServiceResponse.CreateSuccess($"'{target.Username}' kullanıcısının aktif oturumları sonlandırıldı.", new
        {
            userId = target.Id,
            username = target.Username,
            revokedAt
        });
    }
}

public sealed class CreateSupportTicketHandler(ISupportTicketStore store)
    : IRequestHandler<CreateSupportTicketCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(CreateSupportTicketCommand request, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var ticket = new SupportTicketDto(
            Id: $"TKT-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            UserId: request.UserId,
            Username: request.Username,
            ShopId: string.IsNullOrWhiteSpace(request.Payload.ShopId) ? "-" : request.Payload.ShopId.Trim(),
            PageRoute: string.IsNullOrWhiteSpace(request.Payload.PageRoute) ? "/" : request.Payload.PageRoute.Trim(),
            Category: string.IsNullOrWhiteSpace(request.Payload.Category) ? "Genel" : request.Payload.Category.Trim(),
            Subject: request.Payload.Subject.Trim(),
            Message: request.Payload.Message.Trim(),
            Status: SupportTicketStatuses.Open,
            AdminNote: null,
            CreatedAt: now,
            UpdatedAt: now);

        var saved = await store.CreateAsync(ticket, cancellationToken);
        return ServiceResponse.CreateSuccess("Destek talebiniz alındı.", saved);
    }
}

public sealed class GetSupportTicketsHandler(ISupportTicketStore store)
    : IRequestHandler<GetSupportTicketsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetSupportTicketsQuery request, CancellationToken cancellationToken)
    {
        var tickets = await store.GetAllAsync(cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, tickets);
    }
}

public sealed class UpdateSupportTicketStatusHandler(
    ISupportTicketStore store,
    IUserRepository userRepository) : IRequestHandler<UpdateSupportTicketStatusCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UpdateSupportTicketStatusCommand request, CancellationToken cancellationToken)
    {
        var normalizedStatus = SupportTicketStatuses.Normalize(request.Payload.Status);
        var updated = await store.UpdateStatusAsync(request.TicketId, normalizedStatus, request.Payload.AdminNote?.Trim(), cancellationToken);
        if (updated is null)
            return ServiceResponse.CreateNotFound("Destek talebi bulunamadı.");

        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");
        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "UpdateSupportTicket",
                $"Destek talebi güncellendi: {updated.Id} -> {updated.Status}",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Destek talebi güncellendi.", updated);
    }
}
