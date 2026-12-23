namespace EtsyMarketPlace.Application.AdminOperations;

using System;
using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.AiUsage;

public static class AdminOperationsCalculator
{
    public const int ExpiringSoonMinutesThreshold = 15;

    public static (string Status, int? MinutesUntilExpiry) ClassifyTokenHealth(
        DateTimeOffset? expiresAt,
        bool isExpiredFlag,
        DateTimeOffset utcNow)
    {
        if (!expiresAt.HasValue)
            return (TokenHealthStatuses.Missing, null);

        var remainingMinutes = (int)Math.Floor((expiresAt.Value.ToUniversalTime() - utcNow.ToUniversalTime()).TotalMinutes);
        if (isExpiredFlag || remainingMinutes <= 0)
            return (TokenHealthStatuses.Expired, remainingMinutes);

        if (remainingMinutes <= ExpiringSoonMinutesThreshold)
            return (TokenHealthStatuses.ExpiringSoon, remainingMinutes);

        return (TokenHealthStatuses.Healthy, remainingMinutes);
    }

    public static IReadOnlyList<AiProviderMetricsDto> AggregateByProvider(IEnumerable<AiUsageRecord> records)
    {
        return (records ?? [])
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Provider) ? "Bilinmeyen" : r.Provider.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                var reqCount = list.Count;
                var errCount = list.Count(r => IsErrorStatus(r.Status));
                var errRate = reqCount == 0 ? 0m : Math.Round((decimal)errCount * 100m / reqCount, 1);
                return new AiProviderMetricsDto(
                    Provider: g.First().Provider is { Length: > 0 } p ? p.Trim() : "Bilinmeyen",
                    RequestCount: reqCount,
                    ErrorCount: errCount,
                    ErrorRatePercent: errRate,
                    TotalTokens: list.Sum(r => (long)Math.Max(0, r.TotalTokens)),
                    TotalCostUsd: Math.Round(list.Sum(r => r.EstimatedCostUsd), 4),
                    TotalCostTry: Math.Round(list.Sum(r => r.EstimatedCostTry), 2));
            })
            .OrderByDescending(x => x.TotalCostUsd)
            .ThenByDescending(x => x.TotalTokens)
            .ToList();
    }

    public static IReadOnlyList<AiModuleCostDto> AggregateByModule(IEnumerable<AiUsageRecord> records)
    {
        return (records ?? [])
            .GroupBy(r => string.IsNullOrWhiteSpace(r.ModuleName) ? "Genel" : r.ModuleName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.ToList();
                return new AiModuleCostDto(
                    ModuleName: g.First().ModuleName is { Length: > 0 } m ? m.Trim() : "Genel",
                    RequestCount: list.Count,
                    TotalTokens: list.Sum(r => (long)Math.Max(0, r.TotalTokens)),
                    TotalCostUsd: Math.Round(list.Sum(r => r.EstimatedCostUsd), 4),
                    TotalCostTry: Math.Round(list.Sum(r => r.EstimatedCostTry), 2));
            })
            .OrderByDescending(x => x.TotalCostUsd)
            .ThenByDescending(x => x.TotalTokens)
            .ToList();
    }

    public static (decimal UtilizationPercent, bool IsWarning, bool IsExceeded) EvaluateBudget(
        decimal periodCostUsd,
        decimal monthlyBudgetLimitUsd,
        int warningThresholdPercent)
    {
        if (monthlyBudgetLimitUsd <= 0m)
            return (0m, false, false);

        var pct = Math.Round((periodCostUsd / monthlyBudgetLimitUsd) * 100m, 1);
        var isExceeded = pct >= 100m;
        var isWarning = !isExceeded && pct >= Math.Clamp(warningThresholdPercent, 1, 100);
        return (pct, isWarning, isExceeded);
    }

    private static bool IsErrorStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return false;
        var s = status.Trim().ToLowerInvariant();
        return s.Contains("hata") || s.Contains("error") || s.Contains("fail") || s.Contains("429") || s.Contains("kota") || s.Contains("timeout");
    }
}
