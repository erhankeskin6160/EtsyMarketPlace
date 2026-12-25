using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Queries.Financials.GetFinancialPerformance;
using EtsyMarketPlace.Domain.Banking;
using MediatR;

namespace EtsyMarketPlace.Application.Features.Financials;

public sealed class EtsyFinancialsUseCaseService(
    IMediator mediator,
    IEtsyDashboardService dashboard,
    IEtsyReportingService reporting,
    IEtsyFinancialAnalysisService analysis,
    IEtsyIntegrationRepository repository,
    IEtsySynchronizationService synchronization,
    IFinancialResponseCache responseCache) : IEtsyFinancialsUseCaseService
{
    public async Task<ServiceResponse> GetFinancialPerformanceAsync(
        string shopId,
        string period,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"fin-ledger:{shopId}:{period}:{startDate:yyyyMMdd}:{endDate:yyyyMMdd}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        var cachedResponse = await responseCache.GetOrAddAsync(
            cacheKey,
            TimeSpan.FromMinutes(4),
            async () =>
            {
                var query = new GetFinancialPerformanceRequest
                {
                    ShopId = shopId,
                    Period = period,
                    StartDate = startDate,
                    EndDate = endDate
                };
                var res = await mediator.Send(query, cancellationToken);
                return res.Success && res.Data is not null ? res : null!;
            },
            forceRefresh: refresh);

        if (cachedResponse is { Success: true })
        {
            if (cachedResponse.Data is LiveFinancialPerformanceResult livePerf &&
                !string.IsNullOrWhiteSpace(livePerf.LedgerWarning))
            {
                responseCache.Remove(cacheKey);
            }

            return cachedResponse;
        }

        return await mediator.Send(
            new GetFinancialPerformanceRequest
            {
                ShopId = shopId,
                Period = period,
                StartDate = startDate,
                EndDate = endDate
            },
            cancellationToken);
    }

    public async Task<ServiceResponse> GetFinancialAnalysisAsync(
        string shopId,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var end = endDate ?? DateTimeOffset.UtcNow;
        var start = startDate ?? end.AddDays(-30);
        if (start > end)
        {
            return ServiceResponse.CreateError("startDate endDate değerinden sonra olamaz.", HttpStatusCode.BadRequest);
        }

        var cacheKey = $"fin-analysis:{shopId}:{start:yyyyMMdd}:{end:yyyyMMdd}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        var result = await responseCache.GetOrAddAsync(
            cacheKey,
            TimeSpan.FromMinutes(3),
            () => analysis.AnalyzeAsync(shopId, start, end, cancellationToken),
            forceRefresh: refresh);

        return ServiceResponse.CreateSuccess(data: result);
    }

    public async Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(
        string shopId,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"uncosted-alerts:{shopId}";
        var result = await responseCache.GetOrAddAsync(
            cacheKey,
            TimeSpan.FromMinutes(2),
            async () => (await reporting.GetUnfulfilledCostAlertsAsync(shopId, cancellationToken)) as IReadOnlyList<EtsyOrderCostAlert>
                        ?? Array.Empty<EtsyOrderCostAlert>(),
            forceRefresh: refresh);

        return result ?? Array.Empty<EtsyOrderCostAlert>();
    }

    public async Task<DailyShopBrief?> GetDailyShopBriefAsync(
        string shopId,
        DateTimeOffset? date,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"daily-brief:{shopId}:{date:yyyyMMdd}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        return await responseCache.GetOrAddAsync(
            cacheKey,
            TimeSpan.FromMinutes(2),
            () => dashboard.GetDailyShopBriefAsync(shopId, date, cancellationToken),
            forceRefresh: refresh);
    }

    public async Task<ServiceResponse> GetRecentOrdersAsync(
        string shopId,
        int days,
        int limit,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var clampedDays = Math.Clamp(days, 1, 90);
        var clampedLimit = Math.Clamp(limit, 1, 50);
        var cacheKey = $"recent-orders:{shopId}:{clampedDays}:{clampedLimit}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        try
        {
            var result = await responseCache.GetOrAddAsync(
                cacheKey,
                TimeSpan.FromSeconds(90),
                () => dashboard.GetRecentOrdersAsync(shopId, clampedDays, clampedLimit, cancellationToken),
                forceRefresh: refresh);

            return ServiceResponse.CreateSuccess(data: result);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(
                "Siparişler canlı Etsy API'den alınamadı: " + ex.Message,
                HttpStatusCode.BadRequest);
        }
    }

    public async Task<ServiceResponse> GetOrderFinancialsAsync(
        string shopId,
        string period,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"fin-orders:{shopId}:{period}:{startDate:yyyyMMdd}:{endDate:yyyyMMdd}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        try
        {
            var result = await responseCache.GetOrAddAsync(
                cacheKey,
                TimeSpan.FromMinutes(2),
                () => dashboard.GetOrderFinancialsAsync(shopId, period, startDate, endDate, cancellationToken),
                forceRefresh: refresh);

            return ServiceResponse.CreateSuccess(data: result);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(
                "Sipariş finans dökümü alınamadı: " + ex.Message,
                HttpStatusCode.BadRequest);
        }
    }

    public async Task<ServiceResponse> UpdateOrderCostAsync(
        string shopId,
        string receiptId,
        decimal? productCost,
        decimal? shippingCost,
        decimal? packagingCost,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(receiptId))
        {
            return ServiceResponse.CreateError("receiptId zorunludur.", HttpStatusCode.BadRequest);
        }

        await repository.UpsertOrderCostAsync(
            shopId,
            receiptId.Trim(),
            productCost,
            shippingCost,
            packagingCost,
            notes,
            cancellationToken);

        responseCache.Clear();

        return ServiceResponse.CreateSuccess(data: new { success = true, receiptId, updated = true });
    }

    public async Task<ServiceResponse> GetDailySeriesAsync(
        string shopId,
        string? month,
        bool refresh,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"daily-series:{shopId}:{month ?? "current"}";
        using var syncScope = refresh ? EtsySyncContext.BeginForceRefresh() : null;

        try
        {
            var result = await responseCache.GetOrAddAsync(
                cacheKey,
                TimeSpan.FromSeconds(90),
                () => dashboard.GetDailySeriesAsync(shopId, month, cancellationToken),
                forceRefresh: refresh);

            return ServiceResponse.CreateSuccess(data: result);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(
                "Günlük gelir/kâr serisi canlı Etsy API'den alınamadı: " + ex.Message,
                HttpStatusCode.BadRequest);
        }
    }

    public async Task<ServiceResponse> SynchronizeFinanceAsync(
        string shopId,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        CancellationToken cancellationToken = default)
    {
        var end = endDate ?? DateTimeOffset.UtcNow;
        var start = startDate ?? end.AddDays(-30);
        if (start > end)
        {
            return ServiceResponse.CreateError("StartDate EndDate değerinden sonra olamaz.", HttpStatusCode.BadRequest);
        }

        var result = await synchronization.SynchronizeAsync(shopId, start, end, cancellationToken);
        return result.Succeeded
            ? ServiceResponse.CreateSuccess(data: result)
            : ServiceResponse.CreateError(result.ErrorMessage ?? "Eşitleme başarısız oldu.", HttpStatusCode.BadGateway);
    }

    public async Task<ServiceResponse> ImportListingTrafficAsync(
        string? shopId,
        IReadOnlyCollection<EtsyListingTrafficRecord>? records,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId))
        {
            return ServiceResponse.CreateError("ShopId zorunludur.", HttpStatusCode.BadRequest);
        }

        if (records?.Count > 0)
        {
            await repository.SaveListingTrafficDailyAsync(records, cancellationToken);
        }

        return ServiceResponse.CreateSuccess(data: new { saved = true, shopId, count = records?.Count ?? 0 });
    }

    public async Task<ServiceResponse> UploadChartSnapshotAsync(
        string? shopId,
        string? chartType,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        string? imagePngBase64,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) ||
            string.IsNullOrWhiteSpace(chartType) ||
            string.IsNullOrWhiteSpace(imagePngBase64))
        {
            return ServiceResponse.CreateError(
                "ShopId, ChartType ve ImagePngBase64 zorunludur.",
                HttpStatusCode.BadRequest);
        }

        var snapshot = new EtsyChartSnapshot(
            shopId.Trim(),
            chartType.Trim().ToLowerInvariant(),
            periodStart,
            periodEnd,
            imagePngBase64,
            DateTimeOffset.UtcNow);

        await repository.SaveChartSnapshotAsync(snapshot, cancellationToken);
        return ServiceResponse.CreateSuccess(data: new { saved = true, shopId, chartType });
    }

    public async Task<ChartImageFetchResult> GetChartSnapshotPngAsync(
        string shopId,
        string defaultShopId,
        string chartType,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = (shopId == "default" || shopId == "523236321") ? defaultShopId : shopId;
        var snapshot = await repository.GetChartSnapshotAsync(
            resolvedShopId,
            chartType.ToLowerInvariant(),
            cancellationToken);

        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.ImagePngBase64))
        {
            return new ChartImageFetchResult(false, false, null, "Grafik resmi bulunamadı.");
        }

        try
        {
            var bytes = Convert.FromBase64String(snapshot.ImagePngBase64);
            return new ChartImageFetchResult(true, false, bytes, null);
        }
        catch
        {
            return new ChartImageFetchResult(true, true, null, "Grafik resmi çözümlenemedi.");
        }
    }

    public Task<MonthlyDepositSummary> GetBankDepositsAsync(string shopId, CancellationToken cancellationToken = default)
        => dashboard.GetRealBankDepositsAsync(shopId, cancellationToken);

    public Task<FinancialSummaryDashboardResult> GetFinancialSummaryAsync(string shopId, CancellationToken cancellationToken = default)
        => dashboard.GetRealFinancialSummaryAsync(shopId, cancellationToken);

    public void InvalidateCache() => responseCache.Clear();
}
