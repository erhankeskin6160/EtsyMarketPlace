using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Domain.Banking;

namespace EtsyMarketPlace.Application.Features.Financials;

public sealed record ChartImageFetchResult(
    bool Found,
    bool DecodeError,
    byte[]? PngBytes,
    string? ErrorMessage);

/// <summary>
/// Finansal kontrol paneli, sipariş maliyet/grafik aktarımı ve önbellek orkestrasyonunu
/// controller katmanından ayıran Application use-case servisi.
/// </summary>
public interface IEtsyFinancialsUseCaseService
{
    Task<ServiceResponse> GetFinancialPerformanceAsync(
        string shopId,
        string period,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> GetFinancialAnalysisAsync(
        string shopId,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(
        string shopId,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<DailyShopBrief?> GetDailyShopBriefAsync(
        string shopId,
        DateTimeOffset? date,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> GetRecentOrdersAsync(
        string shopId,
        int days,
        int limit,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> GetOrderFinancialsAsync(
        string shopId,
        string period,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> UpdateOrderCostAsync(
        string shopId,
        string receiptId,
        decimal? productCost,
        decimal? shippingCost,
        decimal? packagingCost,
        string? notes,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> GetDailySeriesAsync(
        string shopId,
        string? month,
        bool refresh,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> SynchronizeFinanceAsync(
        string shopId,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> ImportListingTrafficAsync(
        string? shopId,
        IReadOnlyCollection<EtsyListingTrafficRecord>? records,
        CancellationToken cancellationToken = default);

    Task<ServiceResponse> UploadChartSnapshotAsync(
        string? shopId,
        string? chartType,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        string? imagePngBase64,
        CancellationToken cancellationToken = default);

    Task<ChartImageFetchResult> GetChartSnapshotPngAsync(
        string shopId,
        string defaultShopId,
        string chartType,
        CancellationToken cancellationToken = default);

    Task<MonthlyDepositSummary> GetBankDepositsAsync(string shopId, CancellationToken cancellationToken = default);

    Task<FinancialSummaryDashboardResult> GetFinancialSummaryAsync(string shopId, CancellationToken cancellationToken = default);

    void InvalidateCache();
}
