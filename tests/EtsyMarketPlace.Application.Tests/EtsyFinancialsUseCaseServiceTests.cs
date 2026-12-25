using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Financials;
using EtsyMarketPlace.Application.Features.Queries.Financials.GetFinancialPerformance;
using EtsyMarketPlace.Domain.Banking;
using MediatR;
using Xunit;

namespace EtsyMarketPlace.Application.Tests;

public sealed class EtsyFinancialsUseCaseServiceTests
{
    private sealed class FakeFinancialResponseCache : IFinancialResponseCache
    {
        public Dictionary<string, object> Store { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> RemovedKeys { get; } = new();
        public int ClearCount { get; private set; }

        public async Task<T?> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory, bool forceRefresh = false) where T : class
        {
            if (!forceRefresh && Store.TryGetValue(key, out var existing) && existing is T typed)
                return typed;

            var value = await factory();
            if (value is not null)
                Store[key] = value;
            return value;
        }

        public void Remove(string key)
        {
            RemovedKeys.Add(key);
            Store.Remove(key);
        }

        public void Clear()
        {
            ClearCount++;
            Store.Clear();
        }
    }

    private sealed class FakeMediator : IMediator
    {
        public Func<object, Task<object?>>? OnSend { get; set; }

        public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            if (OnSend is not null)
                return (TResponse)(await OnSend(request))!;
            throw new NotImplementedException();
        }

        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest => Task.CompletedTask;
        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => OnSend?.Invoke(request) ?? Task.FromResult<object?>(null);
        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification => Task.CompletedTask;
    }

    private sealed class FakeDashboardService : IEtsyDashboardService
    {
        public (string ShopId, int Days, int Limit)? LastRecentOrdersCall { get; private set; }

        public Task<RecentOrdersDashboardResult> GetRecentOrdersAsync(string shopId, int days, int limit, CancellationToken cancellationToken = default)
        {
            LastRecentOrdersCall = (shopId, days, limit);
            return Task.FromResult(new RecentOrdersDashboardResult(Array.Empty<RecentOrderRowDto>(), 0, true, null));
        }

        public Task<LiveFinancialPerformanceResult> GetFinancialPerformanceAsync(string shopId, string period, DateTimeOffset? startDate, DateTimeOffset? endDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<DailyShopBrief> GetDailyShopBriefAsync(string shopId, DateTimeOffset? date, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OrderFinancialsDashboardResult> GetOrderFinancialsAsync(string shopId, string period, DateTimeOffset? startDate, DateTimeOffset? endDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<DailySeriesDashboardResult> GetDailySeriesAsync(string shopId, string? month, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<FinancialSummaryDashboardResult> GetRealFinancialSummaryAsync(string shopId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<MonthlyDepositSummary> GetRealBankDepositsAsync(string shopId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeReportingService : IEtsyReportingService
    {
        public Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyBankPayout>>(Array.Empty<EtsyBankPayout>());
        public Task<FinancialPerformance> GetFinancialPerformanceAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyOrderCostAlert>>(Array.Empty<EtsyOrderCostAlert>());
        public Task<DailyShopBrief> GetDailyShopBriefAsync(string shopId, DateTimeOffset date, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeAnalysisService : IEtsyFinancialAnalysisService
    {
        public int AnalyzeCallCount { get; private set; }

        public Task<FinancialAnalysisResult> AnalyzeAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default)
        {
            AnalyzeCallCount++;
            throw new NotImplementedException();
        }

        public Task<AiFinancialForecastResultDto> GenerateAiForecastAsync(AiFinancialForecastCommand command, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeIntegrationRepository : IEtsyIntegrationRepository
    {
        public Dictionary<string, EtsyChartSnapshot> Charts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public (string ShopId, string OrderId, decimal? ProductCost, decimal? ShippingCost, decimal? PackagingCost, string? Notes)? LastOrderCostUpsert { get; private set; }

        public Task UpsertOrderCostAsync(string shopId, string orderId, decimal? productCost, decimal? shippingCost, decimal? packagingCost, string? notes, CancellationToken cancellationToken = default)
        {
            LastOrderCostUpsert = (shopId, orderId, productCost, shippingCost, packagingCost, notes);
            return Task.CompletedTask;
        }

        public Task<EtsyChartSnapshot?> GetChartSnapshotAsync(string shopId, string chartType, CancellationToken cancellationToken = default)
        {
            Charts.TryGetValue($"{shopId}:{chartType}", out var snap);
            return Task.FromResult<EtsyChartSnapshot?>(snap);
        }

        public Task SaveChartSnapshotAsync(EtsyChartSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            Charts[$"{snapshot.ShopId}:{snapshot.ChartType}"] = snapshot;
            return Task.CompletedTask;
        }

        public Task<DateTimeOffset?> GetLastCursorAsync(string shopId, string dataType, CancellationToken cancellationToken = default) => Task.FromResult<DateTimeOffset?>(null);
        public Task SavePayoutsAsync(IReadOnlyCollection<EtsyBankPayout> payouts, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyBankPayout>>(Array.Empty<EtsyBankPayout>());
        public Task SaveTransactionsAsync(IReadOnlyCollection<EtsyFinancialTransaction> transactions, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveOrderAlertsAsync(IReadOnlyCollection<EtsyOrderCostAlert> alerts, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveSyncStateAsync(string shopId, string dataType, DateTimeOffset cursor, string? error = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveMonthlyOrderSummariesAsync(IReadOnlyCollection<EtsyMonthlyOrderSummary> summaries, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<EtsyMonthlyOrderSummary>> GetMonthlyOrderSummariesAsync(string shopId, int months = 12, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyMonthlyOrderSummary>>(Array.Empty<EtsyMonthlyOrderSummary>());
        public Task SaveListingTrafficDailyAsync(IReadOnlyCollection<EtsyListingTrafficRecord> records, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<EtsyListingTrafficRecord>> GetListingTrafficAnalyticsAsync(string shopId, string? snapshotDate = null, int limit = 50, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyListingTrafficRecord>>(Array.Empty<EtsyListingTrafficRecord>());
        public Task<IReadOnlyDictionary<long, EtsyDashboardOrderCost>> GetOrderCostsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<long, EtsyDashboardOrderCost>>(new Dictionary<long, EtsyDashboardOrderCost>());
    }

    private sealed class FakeSyncService : IEtsySynchronizationService
    {
        public Task<EtsySyncResult> SynchronizeAsync(string shopId, DateTimeOffset? startDate = null, DateTimeOffset? endDate = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private static (
        EtsyFinancialsUseCaseService Sut,
        FakeMediator Mediator,
        FakeDashboardService Dashboard,
        FakeAnalysisService Analysis,
        FakeIntegrationRepository Repo,
        FakeFinancialResponseCache Cache) CreateSut()
    {
        var mediator = new FakeMediator();
        var dashboard = new FakeDashboardService();
        var reporting = new FakeReportingService();
        var analysis = new FakeAnalysisService();
        var repo = new FakeIntegrationRepository();
        var sync = new FakeSyncService();
        var cache = new FakeFinancialResponseCache();

        var sut = new EtsyFinancialsUseCaseService(mediator, dashboard, reporting, analysis, repo, sync, cache);
        return (sut, mediator, dashboard, analysis, repo, cache);
    }

    [Fact]
    public async Task GetFinancialAnalysisAsync_WhenStartDateAfterEndDate_Returns400WithoutCallingService()
    {
        var (sut, _, _, analysis, _, _) = CreateSut();
        var start = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        var response = await sut.GetFinancialAnalysisAsync("53236321", start, end, refresh: false);

        Assert.False(response.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, analysis.AnalyzeCallCount);
    }

    [Fact]
    public async Task GetRecentOrdersAsync_ClampsDaysAndLimitBeforeCallingDashboard()
    {
        var (sut, _, dashboard, _, _, _) = CreateSut();

        var response = await sut.GetRecentOrdersAsync("53236321", days: 999, limit: 500, refresh: false);

        Assert.True(response.Success);
        Assert.Equal(("53236321", 90, 50), dashboard.LastRecentOrdersCall);
    }

    [Fact]
    public async Task UpdateOrderCostAsync_ValidatesReceiptId_UpsertsAndClearsCache()
    {
        var (sut, _, _, _, repo, cache) = CreateSut();

        var invalid = await sut.UpdateOrderCostAsync("53236321", "   ", 10m, 5m, 1m, null);
        Assert.False(invalid.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0, cache.ClearCount);

        var valid = await sut.UpdateOrderCostAsync("53236321", " 410001 ", 12.5m, 8.0m, 1.5m, "test");
        Assert.True(valid.Success);
        Assert.Equal(1, cache.ClearCount);
        Assert.Equal(("53236321", "410001", 12.5m, 8.0m, 1.5m, "test"), repo.LastOrderCostUpsert);
    }

    [Fact]
    public async Task GetChartSnapshotPngAsync_ResolvesLegacyShopIdAndHandlesValidNotFoundAndCorruptBase64()
    {
        var (sut, _, _, _, repo, _) = CreateSut();
        var validPng = Convert.ToBase64String(new byte[] { 137, 80, 78, 71 });

        repo.Charts["53236321:revenue"] = new EtsyChartSnapshot("53236321", "revenue", DateTimeOffset.UtcNow.AddDays(-7), DateTimeOffset.UtcNow, validPng, DateTimeOffset.UtcNow);
        repo.Charts["53236321:corrupt"] = new EtsyChartSnapshot("53236321", "corrupt", DateTimeOffset.UtcNow.AddDays(-7), DateTimeOffset.UtcNow, "%%%not-base64%%%", DateTimeOffset.UtcNow);

        var ok = await sut.GetChartSnapshotPngAsync("default", "53236321", "REVENUE");
        Assert.True(ok.Found);
        Assert.False(ok.DecodeError);
        Assert.Equal(new byte[] { 137, 80, 78, 71 }, ok.PngBytes);

        var missing = await sut.GetChartSnapshotPngAsync("523236321", "53236321", "unknown");
        Assert.False(missing.Found);

        var corrupt = await sut.GetChartSnapshotPngAsync("53236321", "53236321", "corrupt");
        Assert.True(corrupt.Found);
        Assert.True(corrupt.DecodeError);
    }

    [Fact]
    public async Task GetFinancialPerformanceAsync_EvictsCacheWhenLedgerWarningPresent()
    {
        var (sut, mediator, _, _, _, cache) = CreateSut();
        var warningPayload = new LiveFinancialPerformanceResult(
            GrossSales: 0m,
            PlatformFees: 0m,
            InternalAdsCost: 0m,
            ExternalAdsCost: 0m,
            ProductCosts: 0m,
            ShippingCosts: 0m,
            Refunds: 0m,
            NetProfit: 0m,
            NetProfitMargin: 0m,
            GrossSalesTRY: 0m,
            NetProfitTRY: 0m,
            OrderGrossSalesUSD: null,
            OrderGrossSalesTRY: null,
            OrderNetProfitTRY: null,
            ExchangeRateUsed: 48.25m,
            ReceiptCount: 0,
            LedgerOk: false,
            LedgerWarning: "Etsy token yenileniyor",
            Source: "test",
            GeneratedAt: DateTimeOffset.UtcNow);

        mediator.OnSend = req =>
        {
            Assert.IsType<GetFinancialPerformanceRequest>(req);
            return Task.FromResult<object?>(ServiceResponse.CreateSuccess(data: warningPayload));
        };

        var res = await sut.GetFinancialPerformanceAsync("53236321", "last_month", null, null, refresh: false);

        Assert.True(res.Success);
        Assert.Single(cache.RemovedKeys);
        Assert.Empty(cache.Store);
    }
}
