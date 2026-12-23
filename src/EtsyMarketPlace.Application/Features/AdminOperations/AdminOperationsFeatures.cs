namespace EtsyMarketPlace.Application.Features.AdminOperations;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using FluentValidation;
using MediatR;

// --- Queries & Commands ---

public sealed record GetAdminOperationsOverviewQuery(int Days = 30) : IRequest<ServiceResponse>;

public sealed record AdminRefreshShopTokenCommand(
    string ShopId,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

public sealed record AdminForceSyncShopCommand(
    string ShopId,
    int DaysBack,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

public sealed record SaveAiGovernancePolicyCommand(
    SaveAiGovernancePolicyDto Payload,
    string? AdminId,
    string? AdminName,
    string? RemoteIpAddress) : IRequest<ServiceResponse>;

// --- Validators ---

public sealed class SaveAiGovernancePolicyCommandValidator : AbstractValidator<SaveAiGovernancePolicyCommand>
{
    private static readonly string[] AllowedProviders = ["Gemini", "OpenAI", "DeepSeek", "Claude", "Evren", "Grok", "Offline"];

    public SaveAiGovernancePolicyCommandValidator()
    {
        RuleFor(x => x.Payload).NotNull().WithMessage("Politika verisi boş olamaz.");
        When(x => x.Payload is not null, () =>
        {
            RuleFor(x => x.Payload.PrimaryProvider)
                .Must(p => !string.IsNullOrWhiteSpace(p) && AllowedProviders.Contains(p.Trim(), StringComparer.OrdinalIgnoreCase))
                .WithMessage("Geçersiz birincil AI sağlayıcısı.");

            RuleFor(x => x.Payload.FallbackProvider)
                .Must(p => !string.IsNullOrWhiteSpace(p) && AllowedProviders.Contains(p.Trim(), StringComparer.OrdinalIgnoreCase))
                .WithMessage("Geçersiz yedek AI sağlayıcısı.");

            RuleFor(x => x.Payload.MonthlyBudgetLimitUsd)
                .GreaterThanOrEqualTo(0m)
                .WithMessage("Aylık bütçe limiti negatif olamaz.");

            RuleFor(x => x.Payload.WarningThresholdPercent)
                .InclusiveBetween(10, 100)
                .WithMessage("Uyarı eşiği %10 ile %100 arasında olmalıdır.");
        });
    }
}

// --- Handlers ---

public sealed class GetAdminOperationsOverviewHandler(
    IEtsyTokenStore tokenStore,
    IEtsyRateLimitStatusProvider rateLimitProvider,
    IShopSettingsRepository settingsRepository,
    IAiUsageRepository aiUsageRepository,
    IAiGovernancePolicyStore policyStore) : IRequestHandler<GetAdminOperationsOverviewQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetAdminOperationsOverviewQuery request, CancellationToken cancellationToken)
    {
        var days = Math.Clamp(request.Days <= 0 ? 30 : request.Days, 1, 365);
        var utcNow = DateTimeOffset.UtcNow;
        var since = utcNow.AddDays(-days);

        var connectedShops = await tokenStore.GetConnectedShopsAsync(cancellationToken);
        var shopItems = new List<ShopHealthItemDto>(connectedShops.Count);

        foreach (var shop in connectedShops)
        {
            var (status, minutesLeft) = AdminOperationsCalculator.ClassifyTokenHealth(shop.TokenExpiresAt, shop.IsExpired, utcNow);
            var sessions = await settingsRepository.GetCarrierSessionsAsync(shop.ShopId, cancellationToken);
            var connectedCarriers = sessions
                .Where(s => s.IsConnected && !string.Equals(s.CarrierId, "shopier", StringComparison.OrdinalIgnoreCase) && !string.Equals(s.CarrierId, "ai_governance", StringComparison.OrdinalIgnoreCase))
                .Select(s => s.CarrierId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var shopierConnected = sessions.Any(s => string.Equals(s.CarrierId, "shopier", StringComparison.OrdinalIgnoreCase) && s.IsConnected);

            var snap = rateLimitProvider.GetSnapshot(shop.ShopId);
            ShopRateLimitInfoDto? rateInfo = snap is null
                ? null
                : new ShopRateLimitInfoDto(
                    snap.DailyLimit,
                    snap.RemainingToday,
                    snap.PerSecondLimit,
                    snap.RemainingThisSecond,
                    snap.RetryAfterSeconds,
                    snap.IsDailyLimitExceeded,
                    snap.LastErrorMessage,
                    snap.UpdatedAt);

            shopItems.Add(new ShopHealthItemDto(
                shop.ShopId,
                string.IsNullOrWhiteSpace(shop.ShopName) ? shop.ShopId : shop.ShopName,
                shop.IsActive,
                shop.TokenExpiresAt,
                minutesLeft,
                status,
                connectedCarriers,
                shopierConnected,
                rateInfo));
        }

        var aiHistory = await aiUsageRepository.GetHistoryAsync(providerFilter: null, since: since, limit: 2000, until: utcNow, cancellationToken);
        var providers = AdminOperationsCalculator.AggregateByProvider(aiHistory);
        var modules = AdminOperationsCalculator.AggregateByModule(aiHistory);
        var policy = await policyStore.GetAsync(cancellationToken);

        var periodCostUsd = Math.Round(providers.Sum(p => p.TotalCostUsd), 4);
        var periodCostTry = Math.Round(providers.Sum(p => p.TotalCostTry), 2);
        var totalTokens = providers.Sum(p => p.TotalTokens);
        var totalRequests = providers.Sum(p => p.RequestCount);
        var (utilPct, isWarn, isExceeded) = AdminOperationsCalculator.EvaluateBudget(
            periodCostUsd,
            policy.MonthlyBudgetLimitUsd,
            policy.WarningThresholdPercent);

        var overview = new AdminOperationsOverviewDto(
            PeriodDays: days,
            TotalShopsCount: shopItems.Count,
            HealthyShopsCount: shopItems.Count(s => s.TokenHealthStatus == TokenHealthStatuses.Healthy),
            ExpiringOrExpiredShopsCount: shopItems.Count(s => s.TokenHealthStatus is TokenHealthStatuses.ExpiringSoon or TokenHealthStatuses.Expired or TokenHealthStatuses.Missing),
            RateLimitedShopsCount: shopItems.Count(s => s.RateLimit?.IsDailyLimitExceeded == true || (s.RateLimit?.RetryAfterSeconds ?? 0) > 0),
            TotalAiRequests: totalRequests,
            TotalAiTokens: totalTokens,
            PeriodCostUsd: periodCostUsd,
            PeriodCostTry: periodCostTry,
            BudgetUtilizationPercent: utilPct,
            IsBudgetWarning: isWarn,
            IsBudgetExceeded: isExceeded,
            Shops: shopItems,
            AiProviders: providers,
            AiModules: modules,
            AiPolicy: policy,
            GeneratedAt: utcNow);

        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, overview);
    }
}

public sealed class AdminRefreshShopTokenHandler(
    IEtsyTokenStore tokenStore,
    IEtsyOAuthService oauthService,
    IUserRepository userRepository) : IRequestHandler<AdminRefreshShopTokenCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(AdminRefreshShopTokenCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("Mağaza ID zorunludur.", HttpStatusCode.BadRequest);

        var shopId = request.ShopId.Trim();
        var current = await tokenStore.GetAsync(shopId, cancellationToken);
        if (current is null || string.IsNullOrWhiteSpace(current.RefreshToken))
        {
            return ServiceResponse.CreateError(
                $"'{shopId}' mağazası için yenilenebilir bir refresh_token bulunamadı. Yeniden OAuth bağlantısı gerekir.",
                HttpStatusCode.BadRequest);
        }

        try
        {
            var refreshed = await oauthService.RefreshTokenAsync(shopId, current.RefreshToken, cancellationToken);
            await tokenStore.SaveAsync(shopId, refreshed, cancellationToken);

            await userRepository.AddAuditLogAsync(
                new AuditLogEntry(
                    0,
                    request.AdminId ?? "admin",
                    request.AdminName ?? "Admin",
                    "AdminRefreshShopToken",
                    $"Mağaza OAuth token yenilendi: {shopId} (Yeni Bitiş: {refreshed.AccessTokenExpiresAt:O})",
                    request.RemoteIpAddress,
                    DateTimeOffset.UtcNow),
                cancellationToken);

            return ServiceResponse.CreateSuccess("OAuth token başarıyla yenilendi.", new
            {
                shopId,
                expiresAt = refreshed.AccessTokenExpiresAt
            });
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError($"Token yenileme başarısız: {ex.Message}", HttpStatusCode.BadGateway);
        }
    }
}

public sealed class AdminForceSyncShopHandler(
    IEtsySynchronizationService syncService,
    IUserRepository userRepository) : IRequestHandler<AdminForceSyncShopCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(AdminForceSyncShopCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("Mağaza ID zorunludur.", HttpStatusCode.BadRequest);

        var shopId = request.ShopId.Trim();
        var daysBack = Math.Clamp(request.DaysBack <= 0 ? 7 : request.DaysBack, 1, 90);
        var end = DateTimeOffset.UtcNow;
        var start = end.AddDays(-daysBack);

        var syncResult = await syncService.SynchronizeAsync(shopId, start, end, cancellationToken);

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                request.AdminName ?? "Admin",
                "AdminForceSyncShop",
                $"Mağaza zorunlu senkronize edildi: {shopId} (Son {daysBack} gün, Başarı: {syncResult.Succeeded}, Sipariş: {syncResult.OrderCount})",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return syncResult.Succeeded
            ? ServiceResponse.CreateSuccess("Mağaza senkronizasyonu tamamlandı.", syncResult)
            : ServiceResponse.CreateError(syncResult.ErrorMessage ?? "Senkronizasyon başarısız oldu.", HttpStatusCode.BadGateway);
    }
}

public sealed class SaveAiGovernancePolicyHandler(
    IAiGovernancePolicyStore policyStore,
    IUserRepository userRepository) : IRequestHandler<SaveAiGovernancePolicyCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveAiGovernancePolicyCommand request, CancellationToken cancellationToken)
    {
        var actor = !string.IsNullOrWhiteSpace(request.AdminName) ? request.AdminName.Trim() : (request.AdminId ?? "Admin");
        var saved = await policyStore.SaveAsync(request.Payload, actor, cancellationToken);

        await userRepository.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                actor,
                "SaveAiGovernancePolicy",
                $"AI Politikası güncellendi: {saved.PrimaryProvider} -> Yedek: {saved.FallbackProvider} (Oto-Fallback: {saved.AutoFallbackOn429}, Bütçe: ${saved.MonthlyBudgetLimitUsd})",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Global AI fallback & bütçe politikası kaydedildi.", saved);
    }
}
