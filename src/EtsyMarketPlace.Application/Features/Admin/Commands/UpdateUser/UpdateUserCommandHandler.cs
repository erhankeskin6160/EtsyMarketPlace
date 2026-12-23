namespace EtsyMarketPlace.Application.Features.Admin.Commands.UpdateUser;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Domain.Subscriptions;
using MediatR;

public class UpdateUserCommandHandler(
    IUserRepository userRepo
) : IRequestHandler<UpdateUserCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UpdateUserCommandRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        var existingUser = await userRepo.GetByIdAsync(request.Id, cancellationToken);
        if (existingUser == null)
        {
            return ServiceResponse.CreateNotFound("Kullanıcı bulunamadı.");
        }

        var nextPlanId = !string.IsNullOrWhiteSpace(request.Request.SubscriptionPlanId) &&
                         SubscriptionPlanCode.IsValid(request.Request.SubscriptionPlanId)
            ? SubscriptionPlanCode.Normalize(request.Request.SubscriptionPlanId)
            : existingUser.SubscriptionPlanId;

        var normalizedShops = NormalizeShopIds(request.Request.AssignedShopIds, existingUser.AssignedShopIds);
        var sanitizedQuota = Math.Max(0, request.Request.MonthlyAiTokenQuota);

        var updated = existingUser with
        {
            Email = request.Request.Email.Trim().ToLowerInvariant(),
            Role = request.Request.Role.Trim(),
            AssignedShopIds = normalizedShops,
            MonthlyAiTokenQuota = sanitizedQuota,
            IsActive = request.Request.IsActive,
            SubscriptionPlanId = nextPlanId
        };

        var diff = AuditDiffFormatter.BuildDiff(
            ("Rol", existingUser.Role, updated.Role),
            ("Paket", existingUser.SubscriptionPlanId, updated.SubscriptionPlanId),
            ("Mağaza", existingUser.AssignedShopIds, updated.AssignedShopIds),
            ("Kota", existingUser.MonthlyAiTokenQuota, updated.MonthlyAiTokenQuota),
            ("Aktif", existingUser.IsActive, updated.IsActive));

        await userRepo.UpdateUserAsync(updated, cancellationToken);
        await userRepo.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                request.AdminName ?? "Admin",
                "UpdateUser",
                $"Kullanıcı güncellendi: {existingUser.Username} (Mağaza: {normalizedShops.Count}, Kota: {sanitizedQuota}) | {diff}",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Kullanıcı başarıyla güncellendi.", new
        {
            success = true,
            assignedShopIds = normalizedShops,
            monthlyAiTokenQuota = sanitizedQuota
        });
    }

    private static List<string> NormalizeShopIds(
        IReadOnlyList<string>? requested,
        List<string> fallback)
    {
        if (requested is null)
            return fallback;

        return requested
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
