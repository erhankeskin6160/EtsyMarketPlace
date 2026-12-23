namespace EtsyMarketPlace.Application.Features.FeatureFlags;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Domain.Entities;
using FluentValidation;
using MediatR;

// --- Queries & Commands ---

public sealed record GetMyFeatureFlagsQuery(
    string? UserId,
    string? Role,
    string? ActiveShopId) : IRequest<ServiceResponse>;

public sealed record GetAllFeatureFlagsQuery : IRequest<ServiceResponse>;

public sealed record UpdateFeatureFlagCommand(
    string Key,
    UpdateFeatureFlagDto Payload,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

// --- Validator ---

public sealed class UpdateFeatureFlagCommandValidator : AbstractValidator<UpdateFeatureFlagCommand>
{
    public UpdateFeatureFlagCommandValidator()
    {
        RuleFor(x => x.Key)
            .NotEmpty()
            .MaximumLength(100)
            .WithMessage("Özellik bayrağı anahtarı zorunludur.");

        RuleFor(x => x.Payload)
            .NotNull()
            .WithMessage("Güncelleme verisi boş olamaz.");

        When(x => x.Payload is not null, () =>
        {
            RuleFor(x => x.Payload.RolloutMode)
                .Must(FeatureFlagRolloutModes.IsValid)
                .WithMessage("Geçersiz yayın modu. (Disabled, AdminOnly, Beta, Public)");
        });
    }
}

// --- Handlers ---

public sealed class GetMyFeatureFlagsHandler(
    IFeatureFlagEvaluator evaluator,
    IUserRepository userRepository) : IRequestHandler<GetMyFeatureFlagsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetMyFeatureFlagsQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> assignedShops = [];
        if (!string.IsNullOrWhiteSpace(request.UserId))
        {
            var user = await userRepository.GetByIdAsync(request.UserId, cancellationToken);
            if (user?.AssignedShopIds is { Count: > 0 })
                assignedShops = user.AssignedShopIds;
        }

        var ctx = new FeatureFlagEvaluationContext(
            request.UserId,
            request.Role,
            assignedShops,
            request.ActiveShopId);

        var evaluated = await evaluator.EvaluateAllAsync(ctx, cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, new { flags = evaluated });
    }
}

public sealed class GetAllFeatureFlagsHandler(IFeatureFlagRepository repository)
    : IRequestHandler<GetAllFeatureFlagsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetAllFeatureFlagsQuery request, CancellationToken cancellationToken)
    {
        var items = await repository.GetAllAsync(cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, items);
    }
}

public sealed class UpdateFeatureFlagHandler(
    IFeatureFlagRepository repository,
    IUserRepository userRepository) : IRequestHandler<UpdateFeatureFlagCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UpdateFeatureFlagCommand request, CancellationToken cancellationToken)
    {
        var key = request.Key.Trim().ToLowerInvariant();
        var mode = FeatureFlagRolloutModes.Normalize(request.Payload.RolloutMode);
        var betaUsers = NormalizeList(request.Payload.BetaUserIds);
        var betaShops = NormalizeList(request.Payload.BetaShopIds);
        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");

        var updated = await repository.UpsertAsync(key, mode, betaUsers, betaShops, actor, cancellationToken);

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "UpdateFeatureFlag",
                $"Özellik bayrağı güncellendi: {updated.Key} -> {updated.RolloutMode} (Beta Kullanıcı: {betaUsers.Count}, Beta Mağaza: {betaShops.Count})",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess($"'{updated.DisplayName}' yayın modu '{updated.RolloutMode}' olarak güncellendi.", updated);
    }

    private static IReadOnlyList<string> NormalizeList(IReadOnlyList<string>? items)
    {
        if (items is null || items.Count == 0)
            return [];

        return items
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
