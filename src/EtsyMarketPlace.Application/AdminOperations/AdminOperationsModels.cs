namespace EtsyMarketPlace.Application.AdminOperations;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public static class TokenHealthStatuses
{
    public const string Healthy = "Healthy";
    public const string ExpiringSoon = "ExpiringSoon";
    public const string Expired = "Expired";
    public const string Missing = "Missing";
}

public sealed record ShopRateLimitInfoDto(
    int? DailyLimit,
    int? RemainingToday,
    int? PerSecondLimit,
    int? RemainingThisSecond,
    long? RetryAfterSeconds,
    bool IsDailyLimitExceeded,
    string? LastErrorMessage,
    DateTimeOffset? UpdatedAt);

public sealed record ShopHealthItemDto(
    string ShopId,
    string ShopName,
    bool IsActive,
    DateTimeOffset? TokenExpiresAt,
    int? MinutesUntilExpiry,
    string TokenHealthStatus,
    IReadOnlyList<string> ConnectedCarriers,
    bool ShopierConnected,
    ShopRateLimitInfoDto? RateLimit);

public sealed record AiProviderMetricsDto(
    string Provider,
    int RequestCount,
    int ErrorCount,
    decimal ErrorRatePercent,
    long TotalTokens,
    decimal TotalCostUsd,
    decimal TotalCostTry);

public sealed record AiModuleCostDto(
    string ModuleName,
    int RequestCount,
    long TotalTokens,
    decimal TotalCostUsd,
    decimal TotalCostTry);

public sealed record AiGovernancePolicyDto(
    string PrimaryProvider,
    string FallbackProvider,
    bool AutoFallbackOn429,
    decimal MonthlyBudgetLimitUsd,
    int WarningThresholdPercent,
    string UpdatedBy,
    DateTimeOffset UpdatedAt);

public sealed record SaveAiGovernancePolicyDto(
    string PrimaryProvider,
    string FallbackProvider,
    bool AutoFallbackOn429,
    decimal MonthlyBudgetLimitUsd,
    int WarningThresholdPercent);

public sealed record AdminOperationsOverviewDto(
    int PeriodDays,
    int TotalShopsCount,
    int HealthyShopsCount,
    int ExpiringOrExpiredShopsCount,
    int RateLimitedShopsCount,
    int TotalAiRequests,
    long TotalAiTokens,
    decimal PeriodCostUsd,
    decimal PeriodCostTry,
    decimal BudgetUtilizationPercent,
    bool IsBudgetWarning,
    bool IsBudgetExceeded,
    IReadOnlyList<ShopHealthItemDto> Shops,
    IReadOnlyList<AiProviderMetricsDto> AiProviders,
    IReadOnlyList<AiModuleCostDto> AiModules,
    AiGovernancePolicyDto AiPolicy,
    DateTimeOffset GeneratedAt);

public interface IAiGovernancePolicyStore
{
    Task<AiGovernancePolicyDto> GetAsync(CancellationToken cancellationToken = default);
    Task<AiGovernancePolicyDto> SaveAsync(
        SaveAiGovernancePolicyDto payload,
        string updatedBy,
        CancellationToken cancellationToken = default);
}
