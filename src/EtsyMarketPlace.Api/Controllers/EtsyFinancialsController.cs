using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Commands.Financials.GenerateAiFinancialForecast;
using EtsyMarketPlace.Application.Features.Commands.Financials.ImportFullFinancials;
using EtsyMarketPlace.Application.Features.Financials;
using EtsyMarketPlace.Application.Features.Queries.Financials.GetBankPayouts;
using EtsyMarketPlace.Application.Features.Queries.Financials.GetMonthlyOrderSummaries;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;

namespace EtsyMarketPlace.Api.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}")]
[Route("api")]
public class EtsyFinancialsController(
    IConfiguration config,
    IMediator mediator,
    IEtsyFinancialsUseCaseService financialsUseCase) : BaseApiController
{
    [HttpGet("etsy/banking/payouts")]
    [EndpointSummary("Etsy Banka Transferleri (Payouts)")]
    public async Task<IActionResult> GetEtsyBankPayouts(
        [FromQuery] string shopId = "53236321",
        [FromQuery] DateTimeOffset? startDate = null,
        [FromQuery] DateTimeOffset? endDate = null,
        CancellationToken cancellationToken = default)
    {
        var end = endDate ?? DateTimeOffset.UtcNow;
        var start = startDate ?? new DateTimeOffset(end.Year, end.Month, 1, 0, 0, 0, TimeSpan.Zero);
        if (start > end) return BadRequest(new { error = "startDate endDate değerinden sonra olamaz." });

        var query = new GetBankPayoutsRequest
        {
            ShopId = ResolveShopId(shopId, config),
            StartDate = start,
            EndDate = end
        };
        return FromServiceResponse(await mediator.Send(query, cancellationToken));
    }

    [HttpGet("etsy/financial/performance")]
    [EndpointSummary("Finansal Performans ve Kâr-Zarar Karnesi")]
    public async Task<IActionResult> GetFinancialPerformance(
        [FromQuery] string shopId = "53236321",
        [FromQuery] string period = "last_month",
        [FromQuery] DateTimeOffset? startDate = null,
        [FromQuery] DateTimeOffset? endDate = null,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await financialsUseCase.GetFinancialPerformanceAsync(
            ResolveShopId(shopId, config), period, startDate, endDate, refresh, cancellationToken));

    [HttpGet("etsy/orders/monthly-summaries")]
    [EndpointSummary("Aylık Sipariş ve Ciro Özetleri (PostgreSQL)")]
    public async Task<IActionResult> GetMonthlyOrderSummaries(
        [FromQuery] string shopId = "53236321",
        [FromQuery] int months = 12,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetMonthlyOrderSummariesRequest { ShopId = ResolveShopId(shopId, config), Months = months },
            cancellationToken));

    [HttpGet("etsy/financial/analysis")]
    [EndpointSummary("Akıllı Finansal Analiz ve Öneri Motoru")]
    public async Task<IActionResult> GetFinancialAnalysis(
        [FromQuery] string shopId = "53236321",
        [FromQuery] DateTimeOffset? startDate = null,
        [FromQuery] DateTimeOffset? endDate = null,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => FromErrorOrOk(await financialsUseCase.GetFinancialAnalysisAsync(
            ResolveShopId(shopId, config), startDate, endDate, refresh, cancellationToken));

    [HttpPost("etsy/financial/ai-forecast")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Canlı AI CFO & Gelecek Ay Kâr/Ciro Tahmin Motoru")]
    public async Task<IActionResult> GenerateAiFinancialForecast(
        [FromBody] AiFinancialForecastCommand request,
        CancellationToken cancellationToken = default)
    {
        if (request is null) return BadRequest(new { error = "Geçersiz tahmin isteği." });

        var normalized = request with { ShopId = ResolveShopId(request.ShopId, config) };
        return FromServiceResponse(await mediator.Send(new GenerateAiFinancialForecastRequest(normalized), cancellationToken));
    }

    [HttpGet("etsy/orders/unfulfilled-cost-alerts")]
    [EndpointSummary("Maliyeti Eksik Sipariş Alarmları")]
    public async Task<IActionResult> GetUnfulfilledCostAlerts(
        [FromQuery] string shopId = "53236321",
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => Ok(await financialsUseCase.GetUnfulfilledCostAlertsAsync(ResolveShopId(shopId, config), refresh, cancellationToken));

    [HttpGet("etsy/shop/daily-brief")]
    [EndpointSummary("Günlük Mağaza Bülteni ve Sağlık Skoru")]
    public async Task<IActionResult> GetDailyShopBrief(
        [FromQuery] string shopId = "53236321",
        [FromQuery] DateTimeOffset? date = null,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => Ok(await financialsUseCase.GetDailyShopBriefAsync(ResolveShopId(shopId, config), date, refresh, cancellationToken));

    [HttpGet("etsy/shop/recent-orders")]
    [EndpointSummary("Son Siparişler — Canlı Satış Akışı")]
    public async Task<IActionResult> GetRecentOrders(
        [FromQuery] string shopId = "53236321",
        [FromQuery] int days = 31,
        [FromQuery] int limit = 15,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => FromErrorOrOk(await financialsUseCase.GetRecentOrdersAsync(
            ResolveShopId(shopId, config), days, limit, refresh, cancellationToken));

    [HttpGet("etsy/financial/orders")]
    [EndpointSummary("Siparişler & Net Kâr Detaylı Dökümü")]
    public async Task<IActionResult> GetOrderFinancials(
        [FromQuery] string shopId = "53236321",
        [FromQuery] string period = "this_month",
        [FromQuery] DateTimeOffset? startDate = null,
        [FromQuery] DateTimeOffset? endDate = null,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => FromErrorOrOk(await financialsUseCase.GetOrderFinancialsAsync(
            ResolveShopId(shopId, config), period, startDate, endDate, refresh, cancellationToken));

    [HttpPost("etsy/financial/orders/{receiptId}/cost")]
    [EndpointSummary("Sipariş Maliyetini Güncelle")]
    public async Task<IActionResult> UpdateOrderCost(
        string receiptId,
        [FromBody] EtsyUpdateOrderCostRequest request,
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
        => FromErrorOrOk(await financialsUseCase.UpdateOrderCostAsync(
            ResolveShopId(shopId, config),
            receiptId,
            request.ProductCost,
            request.ShippingCost,
            request.PackagingCost,
            request.Notes,
            cancellationToken));

    [HttpGet("etsy/financial/daily-series")]
    [EndpointSummary("Günlük Gelir ve Net Kâr Serisi")]
    public async Task<IActionResult> GetDailySeries(
        [FromQuery] string shopId = "53236321",
        [FromQuery] string? month = null,
        [FromQuery] bool refresh = false,
        CancellationToken cancellationToken = default)
        => FromErrorOrOk(await financialsUseCase.GetDailySeriesAsync(
            ResolveShopId(shopId, config), month, refresh, cancellationToken));

    [HttpPost("etsy/sync")]
    [EndpointSummary("Etsy API Doğrudan Eşitleme")]
    public async Task<IActionResult> SynchronizeEtsyFinance([FromBody] EtsySyncRequest request, CancellationToken cancellationToken)
    {
        var shopId = string.IsNullOrWhiteSpace(request.ShopId)
            ? (config["Etsy:DefaultShopId"] ?? config["Etsy:ShopId"] ?? "53236321")
            : request.ShopId;

        var response = await financialsUseCase.SynchronizeFinanceAsync(shopId, request.StartDate, request.EndDate, cancellationToken);
        if (response.Success) return Ok(response.Data);
        return response.StatusCode == StatusCodes.Status502BadGateway
            ? Problem(response.Message, statusCode: StatusCodes.Status502BadGateway)
            : BadRequest(new { error = response.Message });
    }

    [HttpPost("etsy/financial/import")]
    [EndpointSummary("Masaüstü Finansal Rapor Aktarımı")]
    public async Task<IActionResult> ImportEtsyFinancialData([FromBody] EtsyFinancialImportRequest request, CancellationToken cancellationToken)
    {
        var command = new ImportFullFinancialsRequest
        {
            ShopId = request.ShopId,
            Transactions = request.Transactions,
            Payouts = request.Payouts,
            OrderAlerts = request.OrderAlerts,
            PeriodStart = request.PeriodStart,
            PeriodEnd = request.PeriodEnd
        };
        var response = await mediator.Send(command, cancellationToken);
        return StatusCode(response.StatusCode, response.Success ? response.Data : response);
    }

    [HttpPost("etsy/orders/monthly-import")]
    [EndpointSummary("Aylık Sipariş Geçmişi Aktarımı")]
    public async Task<IActionResult> ImportMonthlyOrders([FromBody] EtsyMonthlyOrderImportRequest request, CancellationToken cancellationToken)
    {
        var response = await mediator.Send(
            new ImportFullFinancialsRequest { ShopId = request.ShopId, MonthlyOrders = request.Summaries },
            cancellationToken);
        return StatusCode(response.StatusCode, response.Success ? response.Data : response);
    }

    [HttpPost("etsy/analytics/traffic-import")]
    [EndpointSummary("Ürün Ziyaret ve Trafik Metrikleri Aktarımı")]
    public async Task<IActionResult> ImportListingTraffic([FromBody] EtsyListingTrafficImportRequest request, CancellationToken cancellationToken)
        => FromErrorOrOk(await financialsUseCase.ImportListingTrafficAsync(request.ShopId, request.Records, cancellationToken));

    [HttpPost("etsy/charts/upload")]
    [EndpointSummary("Grafik Görselleri Yükleme (PNG Base64)")]
    public async Task<IActionResult> UploadChartSnapshot([FromBody] EtsyChartUploadRequest request, CancellationToken cancellationToken)
        => FromErrorOrOk(await financialsUseCase.UploadChartSnapshotAsync(
            request.ShopId, request.ChartType, request.PeriodStart, request.PeriodEnd, request.ImagePngBase64, cancellationToken));

    [HttpGet("etsy/charts/{shopId}/{chartType}.png")]
    [EndpointSummary("Grafik PNG Resmini Önizleme")]
    public async Task<IActionResult> GetChartSnapshotImage(string shopId, string chartType, CancellationToken cancellationToken)
    {
        var defaultShopId = config["Etsy:DefaultShopId"] ?? "53236321";
        var result = await financialsUseCase.GetChartSnapshotPngAsync(shopId, defaultShopId, chartType, cancellationToken);
        if (!result.Found) return NotFound(new { error = result.ErrorMessage });
        if (result.DecodeError) return Problem(result.ErrorMessage, statusCode: StatusCodes.Status500InternalServerError);
        return File(result.PngBytes!, "image/png");
    }

    [HttpPost("etsy/sync-all")]
    [EndpointSummary("Masaüstü Tam Senkronizasyon (Tek Hamlede Aktarım)")]
    public async Task<IActionResult> SyncAllDesktopData([FromBody] EtsyAllDataImportRequest request, CancellationToken cancellationToken)
    {
        var command = new ImportFullFinancialsRequest
        {
            ShopId = request.ShopId,
            Transactions = request.Transactions,
            Payouts = request.Payouts,
            OrderAlerts = request.OrderAlerts,
            MonthlyOrders = request.MonthlyOrders,
            TrafficRecords = request.TrafficRecords,
            PeriodStart = request.PeriodStart,
            PeriodEnd = request.PeriodEnd,
            ChartPayloads = request.Charts?.Count > 0
                ? request.Charts.Select(c => new EtsyChartSnapshot(
                    request.ShopId.Trim(),
                    c.ChartType.Trim().ToLowerInvariant(),
                    c.PeriodStart,
                    c.PeriodEnd,
                    c.ImagePngBase64,
                    DateTimeOffset.UtcNow)).ToList()
                : null
        };

        var response = await mediator.Send(command, cancellationToken);
        financialsUseCase.InvalidateCache();
        return StatusCode(response.StatusCode, response.Success ? response.Data : response);
    }

    [HttpGet("banking/deposits")]
    [EndpointSummary("Banka Yatırım ve Para Transferleri Özeti")]
    public async Task<IActionResult> GetBankDeposits([FromQuery] string shopId = "53236321", CancellationToken cancellationToken = default)
        => Ok(await financialsUseCase.GetBankDepositsAsync(ResolveShopId(shopId, config), cancellationToken));

    [HttpGet("financial/summary")]
    [EndpointSummary("Hızlı Finansal Özet Tablosu")]
    public async Task<IActionResult> GetFinancialSummary([FromQuery] string shopId = "53236321", CancellationToken cancellationToken = default)
        => Ok(await financialsUseCase.GetFinancialSummaryAsync(ResolveShopId(shopId, config), cancellationToken));

    [HttpGet("etsy/financial/payment-reserve-snapshot")]
    [EndpointSummary("Etsy Canlı Ödeme Rezervi ve Bakiye Durumunu Getir")]
    public async Task<IActionResult> GetPaymentReserveSnapshot(
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetPaymentReserveSnapshotQuery(ResolveShopId(shopId, config)),
            cancellationToken));

    [HttpPost("etsy/financial/payment-reserve-snapshot")]
    [EndpointSummary("Etsy Canlı Ödeme Rezervi ve Bakiye Durumunu Kaydet / Senkronize Et")]
    public async Task<IActionResult> SavePaymentReserveSnapshot(
        [FromBody] EtsyPaymentReserveSnapshotDto snapshot,
        CancellationToken cancellationToken = default)
    {
        if (snapshot is null) return BadRequest(new { error = "Snapshot boş olamaz." });

        var normalized = snapshot with
        {
            ShopId = ResolveShopId(snapshot.ShopId, config),
            UpdatedAt = DateTimeOffset.UtcNow
        };
        return FromServiceResponse(await mediator.Send(new SavePaymentReserveSnapshotCommand(normalized), cancellationToken));
    }
}
