using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Listings.ConversionIntelligence;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Domain.ListingOptimization;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

public sealed class ConversionIntelligenceTests
{
    [Fact]
    public void ListingHealthRiskCalculator_HighRefundAndBreakageReview_ScoresHighRiskWithRootCause()
    {
        var input = new ListingHealthRiskInput(
            ListingId: 1001,
            TotalOrderCount: 10,
            RefundedOrCanceledCount: 3,
            TotalSalesUsd: 1_000m,
            RefundLossUsd: 300m,
            Reviews: new[]
            {
                new ListingReviewSignal(2, "Arrived broken in the box and much smaller than expected!", DateTimeOffset.UtcNow.AddDays(-5)),
                new ListingReviewSignal(5, "Nice sculpture", DateTimeOffset.UtcNow.AddDays(-10))
            },
            HasVideo: false,
            TagCount: 10);

        var result = ListingHealthRiskCalculator.Evaluate(input);

        Assert.Equal("high", result.RiskLevel);
        Assert.True(result.HealthScore < 50);
        Assert.Equal(30.0m, result.RefundRatePct);
        Assert.Equal(1, result.LowRatingCount);
        Assert.Contains(ListingHealthRiskCalculator.CausePackagingBreakage, result.DetectedRootCauses);
        Assert.Contains(ListingHealthRiskCalculator.CauseSizingExpectation, result.DetectedRootCauses);
    }

    [Fact]
    public void ListingHealthRiskCalculator_CleanListingWithVideoAnd13Tags_ScoresLowRisk()
    {
        var input = new ListingHealthRiskInput(
            ListingId: 1002,
            TotalOrderCount: 12,
            RefundedOrCanceledCount: 0,
            TotalSalesUsd: 960m,
            RefundLossUsd: 0m,
            Reviews: new[]
            {
                new ListingReviewSignal(5, "Amazing quality and fast delivery!", DateTimeOffset.UtcNow.AddDays(-3))
            },
            HasVideo: true,
            TagCount: 13);

        var result = ListingHealthRiskCalculator.Evaluate(input);

        Assert.Equal("low", result.RiskLevel);
        Assert.Equal(100, result.HealthScore);
        Assert.Empty(result.DetectedRootCauses);
    }

    [Fact]
    public async Task GetReviewRefundIntelligenceHandler_AggregatesReviewsAndRefundsByListing()
    {
        var listingClient = new FakeListingApiClient();
        var dataClient = new FakeDataClient();

        var handler = new GetReviewRefundIntelligenceHandler(listingClient, dataClient);
        var resp = await handler.Handle(new GetReviewRefundIntelligenceQuery("53236321", 180, 20), CancellationToken.None);

        Assert.True(resp.Success);
        var summary = Assert.IsType<ReviewRefundIntelligenceSummaryDto>(resp.Data);
        Assert.Equal(2, summary.AnalyzedListingCount);
        Assert.Equal(1, summary.LowRatingReviewCount);
        Assert.Equal(1, summary.TotalRefundedOrders);
        Assert.Equal(150m, summary.TotalRefundLossUsd);
        // En çok iade zararı olan 1001 ilk sırada olmalı
        Assert.Equal(1001, summary.Listings[0].ListingId);
        Assert.Contains(ListingHealthRiskCalculator.CauseShippingDelay, summary.Listings[0].DetectedRootCauses);
    }

    [Fact]
    public async Task SuggestAndApplyProtectionFix_SuggestsSaferProfileAndAppliesLive()
    {
        var listingClient = new FakeListingApiClient();
        var geminiClient = new FakeGeminiClient();

        var suggestHandler = new SuggestListingProtectionFixHandler(geminiClient, listingClient);
        var sugResp = await suggestHandler.Handle(new SuggestListingProtectionFixCommand(
            ShopId: "53236321",
            ListingId: 1001,
            Title: "3D Resin Statue",
            CurrentDescription: "Handcrafted resin statue.",
            DetectedRootCauses: new[] { ListingHealthRiskCalculator.CauseShippingDelay, ListingHealthRiskCalculator.CausePackagingBreakage },
            LowRatingReviewSamples: new[] { "Shipping took too long and box was dented." },
            CurrentShippingProfileId: 501,
            CurrentReadinessStateId: 701,
            ApiKey: null), CancellationToken.None);

        Assert.True(sugResp.Success);
        var sug = Assert.IsType<ProtectionFixSuggestionDto>(sugResp.Data);
        Assert.Contains("BUYER PROTECTION", sug.ProposedFullDescription);
        Assert.Equal(502, sug.SuggestedShippingProfileId);
        Assert.Equal(702, sug.SuggestedReadinessStateId);

        var applyHandler = new ApplyListingProtectionFixHandler(listingClient);
        var applyResp = await applyHandler.Handle(new ApplyListingProtectionFixCommand(
            ShopId: "53236321",
            ListingId: 1001,
            NewDescription: sug.ProposedFullDescription,
            ShippingProfileId: sug.SuggestedShippingProfileId,
            ReadinessStateId: sug.SuggestedReadinessStateId), CancellationToken.None);

        Assert.True(applyResp.Success);
        Assert.Contains(listingClient.LastUpdatedFields, kv => kv.Key == "description");
        Assert.Contains(listingClient.LastUpdatedFields, kv => kv.Key == "shipping_profile_id" && kv.Value == "502");
        Assert.Contains(listingClient.LastUpdatedFields, kv => kv.Key == "readiness_state_id" && kv.Value == "702");
    }

    [Fact]
    public async Task UploadListingVideoHandler_ValidatesExtensionAndSizeAndUploads()
    {
        var listingClient = new FakeListingApiClient();
        var handler = new UploadListingVideoHandler(listingClient);

        // Geçersiz uzantı reddedilmeli
        var badExt = await handler.Handle(new UploadListingVideoCommand("53236321", 1001, new byte[] { 1, 2, 3 }, "clip.avi", "video/avi"), CancellationToken.None);
        Assert.False(badExt.Success);
        Assert.Equal(400, badExt.StatusCode);

        // Geçerli MP4 yüklenmeli
        var okResp = await handler.Handle(new UploadListingVideoCommand("53236321", 1001, new byte[] { 0, 0, 0, 24, 102, 116, 121, 112 }, "showcase.mp4", "video/mp4"), CancellationToken.None);
        Assert.True(okResp.Success);
        var video = Assert.IsType<EtsyListingVideoDto>(okResp.Data);
        Assert.Equal(9001, video.VideoId);
    }

    private sealed class FakeGeminiClient : IGeminiListingApiClient
    {
        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateOptimizationJsonAsync(
            string systemInstruction, string userPrompt, string model, string apiKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, string?, string?)>((false, null, "No key"));

        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateVisionJsonAsync(
            string systemInstruction, string userPrompt, IReadOnlyList<VisionImageInput> images, string model, string apiKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, string?, string?)>((false, null, "No key"));
    }

    private sealed class FakeListingApiClient : IEtsyListingApiClient
    {
        public List<KeyValuePair<string, string>> LastUpdatedFields { get; } = new();

        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult("""
            {
              "results": [
                {
                  "listing_id": 1001,
                  "title": "3D Resin Statue",
                  "description": "Handcrafted resin statue.",
                  "url": "https://www.etsy.com/listing/1001",
                  "views": 420,
                  "num_favorers": 18,
                  "tags": ["statue", "resin"],
                  "price": { "amount": 15000, "divisor": 100 },
                  "shipping_profile_id": 501,
                  "readiness_state_id": 701,
                  "images": [{ "url_fullxfull": "https://i.etsystatic.com/sample1.jpg" }]
                },
                {
                  "listing_id": 1002,
                  "title": "Mini Desk Organizer",
                  "description": "Clean desk organizer.",
                  "url": "https://www.etsy.com/listing/1002",
                  "views": 120,
                  "num_favorers": 7,
                  "tags": ["1","2","3","4","5","6","7","8","9","10","11","12","13"],
                  "price": { "amount": 3500, "divisor": 100 },
                  "images": [{ "url_fullxfull": "https://i.etsystatic.com/sample2.jpg" }]
                }
              ]
            }
            """);

        public Task<IReadOnlyList<EtsyShopReviewDto>> GetShopReviewsAsync(string shopId, int limit = 100, int offset = 0, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyShopReviewDto>>(offset > 0 ? Array.Empty<EtsyShopReviewDto>() : new[]
            {
                new EtsyShopReviewDto(53236321, 1001, 11, 99, 2, "Shipping was delayed by two weeks!", "en", DateTimeOffset.UtcNow.AddDays(-4))
            });

        public Task<IReadOnlyList<EtsyShippingProfileSummaryDto>> GetShopShippingProfilesAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyShippingProfileSummaryDto>>(new[]
            {
                new EtsyShippingProfileSummaryDto(501, "Fast 1-3d", 1, 3, "1-3 days"),
                new EtsyShippingProfileSummaryDto(502, "Safe 5-7d", 5, 7, "5-7 days")
            });

        public Task<IReadOnlyList<EtsyReadinessStateSummaryDto>> GetShopReadinessStatesAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyReadinessStateSummaryDto>>(new[]
            {
                new EtsyReadinessStateSummaryDto(701, "made_to_order", 1, 3, "days"),
                new EtsyReadinessStateSummaryDto(702, "made_to_order", 5, 7, "days")
            });

        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken cancellationToken = default)
        {
            LastUpdatedFields.Clear();
            LastUpdatedFields.AddRange(formFields);
            return Task.FromResult<(bool, string, string?)>((true, "{}", null));
        }

        public Task<(bool Success, EtsyListingVideoDto? Video, string? ErrorMessage)> UploadListingVideoAsync(string shopId, long listingId, byte[] videoBytes, string fileName, string contentType, CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, EtsyListingVideoDto?, string?)>((true, new EtsyListingVideoDto(9001, listingId, 720, 720, "", "https://v.etsystatic.com/test.mp4", "active"), null));

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(string shopId, CreateDraftListingRawRequest rawRequest, CancellationToken cancellationToken = default) => Task.FromResult((0L, ""));
        public Task<(bool Success, long ImageId)> UploadListingImageAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, CancellationToken cancellationToken = default) => Task.FromResult((true, 1L));
        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string?, string?)>((true, null, null));
        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string?, int)>((true, null, 0));
        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(501);
        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(701);
        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class FakeDataClient : IEtsyDataClient
    {
        public Task<IReadOnlyList<EtsyDashboardReceipt>> GetShopReceiptsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyDashboardReceipt>>(new[]
            {
                new EtsyDashboardReceipt(
                    ReceiptId: 777,
                    CreatedAt: DateTimeOffset.UtcNow.AddDays(-6),
                    IsPaid: true,
                    IsCanceled: true,
                    IsFromOffsiteAds: false,
                    CurrencyCode: "USD",
                    GrandTotal: 150m,
                    Subtotal: 150m,
                    ShippingCost: 0m,
                    DiscountAmt: 0m,
                    TaxCost: 0m,
                    RefundedAmount: 150m,
                    Items: new[] { new EtsyDashboardReceiptItem("3D Resin Statue", 1001, 1, 11) },
                    BuyerName: "Test Buyer",
                    BuyerUserId: 99,
                    BuyerEmail: "buyer@test.com",
                    Status: "canceled",
                    CountryCode: "US")
            });

        public Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyBankPayout>>(Array.Empty<EtsyBankPayout>());
        public Task<IReadOnlyList<EtsyFinancialTransaction>> GetFinancialTransactionsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyFinancialTransaction>>(Array.Empty<EtsyFinancialTransaction>());
        public Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyOrderCostAlert>>(Array.Empty<EtsyOrderCostAlert>());
        public Task<IReadOnlyList<EtsyDashboardLedgerFee>> GetPaymentAccountLedgerEntriesAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyDashboardLedgerFee>>(Array.Empty<EtsyDashboardLedgerFee>());
        public Task<IReadOnlyList<EtsyLedgerEntryDetail>> GetLedgerEntriesDetailedAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyLedgerEntryDetail>>(Array.Empty<EtsyLedgerEntryDetail>());
    }
}
