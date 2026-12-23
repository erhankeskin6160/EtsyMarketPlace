namespace EtsyMarketPlace.Application.Tests.Shopier;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Shopier;
using Xunit;

public sealed class ShopierExportServiceTests
{
    [Fact]
    public void PriceCalculator_UsdWithMarginAndShipping_RoundsTo90()
    {
        var price = ShopierPriceCalculator.CalculateTryPrice(
            sourcePrice: 10m,
            sourceCurrency: "USD",
            usdToTryRate: 40m,
            marginPercent: 10m,
            fixedShippingFeeTry: 50m,
            roundTo90: true);

        // 10 * 40 = 400; +10% = 440; +50 = 490 -> 490.90
        Assert.Equal(490.90m, price);
    }

    [Fact]
    public void PriceCalculator_TryCurrency_DoesNotMultiplyByExchangeRate()
    {
        var price = ShopierPriceCalculator.CalculateTryPrice(
            sourcePrice: 250m,
            sourceCurrency: "TRY",
            usdToTryRate: 48m,
            marginPercent: 0m,
            fixedShippingFeeTry: 0m,
            roundTo90: false);

        Assert.Equal(250.00m, price);
    }

    [Fact]
    public void SanitizeTurkishTitle_TruncatesAtWordBoundaryUnderMaxLength()
    {
        var longTitle = new string('a', 60) + " " + new string('b', 60) + " " + new string('c', 40);
        var sanitized = ShopierPriceCalculator.SanitizeTurkishTitle(longTitle, 140);

        Assert.True(sanitized.Length <= 140);
        Assert.DoesNotContain("ccc", sanitized);
    }

    [Fact]
    public async Task ExportListingAsync_WithoutPat_ReturnsFailureWithoutCallingApi()
    {
        var apiClient = new FakeShopierApiClient();
        var service = new ShopierExportService(
            new FakeEtsyListingService([CreateSampleListing("101")]),
            new FakeTranslator(true, "Türkçe Başlık", "Türkçe açıklama."),
            new FakeSettingsStore(pat: ""),
            apiClient,
            _ => Task.FromResult(48m));

        var result = await service.ExportListingAsync(new ShopierExportListingRequest("53236321", "101"));

        Assert.False(result.Success);
        Assert.Equal(0, apiClient.CreateCallCount);
        Assert.Contains("Personal Access Token", result.ErrorMessage);
    }

    [Fact]
    public async Task ExportListingAsync_TranslatesAndSendsExpectedPayload()
    {
        var apiClient = new FakeShopierApiClient();
        var translator = new FakeTranslator(true, "3D Baskı Ejderha Figür", "Özel tasarım dekoratif ejderha.");
        var service = new ShopierExportService(
            new FakeEtsyListingService([CreateSampleListing("101", price: 20m, qty: 7)]),
            translator,
            new FakeSettingsStore(pat: "pat_test_token_12345", margin: 10m, fixedShipping: 40m),
            apiClient,
            _ => Task.FromResult(40m));

        var result = await service.ExportListingAsync(new ShopierExportListingRequest("53236321", "101"));

        Assert.True(result.Success);
        Assert.Equal("shp_999", result.ShopierProductId);
        Assert.Equal(1, translator.CallCount);
        Assert.Equal(1, apiClient.CreateCallCount);
        Assert.NotNull(apiClient.LastRequest);
        Assert.Equal("3D Baskı Ejderha Figür", apiClient.LastRequest!.Title);
        Assert.Equal("Özel tasarım dekoratif ejderha.", apiClient.LastRequest.Description);
        Assert.Equal("TRY", apiClient.LastRequest.PriceData.Currency);
        // 20 * 40 = 800; +10% = 880; +40 = 920 -> 920.90
        Assert.Equal("920.90", apiClient.LastRequest.PriceData.Price);
        Assert.Equal(7, apiClient.LastRequest.StockQuantity);
        Assert.Single(apiClient.LastRequest.Media);
    }

    [Fact]
    public async Task ExportListingAsync_WithOverrides_SkipsTranslatorAndUsesEditedText()
    {
        var apiClient = new FakeShopierApiClient();
        var translator = new FakeTranslator(true, "Çevrilmemeli", "Çevrilmemeli");
        var service = new ShopierExportService(
            new FakeEtsyListingService([CreateSampleListing("101")]),
            translator,
            new FakeSettingsStore(pat: "pat_test_token_12345"),
            apiClient,
            _ => Task.FromResult(40m));

        var result = await service.ExportListingAsync(new ShopierExportListingRequest(
            ShopId: "53236321",
            ListingId: "101",
            TurkishTitleOverride: "Elle Düzenlenmiş Başlık",
            TurkishDescriptionOverride: "Elle düzenlenmiş açıklama.",
            PriceTryOverride: 799.90m,
            StockQuantityOverride: 15));

        Assert.True(result.Success);
        Assert.Equal(0, translator.CallCount);
        Assert.Equal("Elle Düzenlenmiş Başlık", apiClient.LastRequest!.Title);
        Assert.Equal("799.90", apiClient.LastRequest.PriceData.Price);
        Assert.Equal(15, apiClient.LastRequest.StockQuantity);
    }

    [Fact]
    public async Task ExportBatchAsync_HandlesPartialFailureGracefully()
    {
        var apiClient = new FakeShopierApiClient();
        var service = new ShopierExportService(
            new FakeEtsyListingService([CreateSampleListing("101")]),
            new FakeTranslator(true, "Türkçe Başlık", "Türkçe açıklama."),
            new FakeSettingsStore(pat: "pat_test_token_12345"),
            apiClient,
            _ => Task.FromResult(40m));

        var batch = await service.ExportBatchAsync(new ShopierBatchExportRequest("53236321", ["101", "999"]));

        Assert.Equal(2, batch.TotalRequested);
        Assert.Equal(1, batch.SucceededCount);
        Assert.Equal(1, batch.FailedCount);
    }

    private static ShopListingItemDto CreateSampleListing(string id, decimal price = 25m, int qty = 5) => new(
        Rank: 1,
        ListingId: id,
        Title: "3D Printed Dragon Figurine Desk Decor",
        Description: "High quality articulated dragon.",
        Tags: ["dragon", "3d printed"],
        Materials: ["PLA"],
        Price: price,
        PriceAmount: price,
        Currency: "USD",
        CurrencyCode: "USD",
        Quantity: qty,
        Views: 100,
        Favorites: 10,
        NumFavorers: 10,
        Images: ["https://i.etsystatic.com/sample/dragon.jpg"],
        Thumbnail: "https://i.etsystatic.com/sample/dragon.jpg",
        PrimaryImageUrl: "https://i.etsystatic.com/sample/dragon.jpg",
        SeoScore: 85,
        AiScore: null,
        Status: "active",
        IsAiAudited: false,
        ResultJson: null,
        SeoNeeds: string.Empty,
        SeoStrengths: string.Empty,
        StructuralNeeds: [],
        RiskWarnings: [],
        HasSavedAudit: false,
        SavedAudit: null);

    private sealed class FakeEtsyListingService(IReadOnlyList<ShopListingItemDto> items) : IEtsyListingService
    {
        public Task<IReadOnlyList<ShopListingItemDto>> GetShopListingsAsync(string shopId, int limit, CancellationToken cancellationToken = default)
            => Task.FromResult(items);

        public Task<ListingUpdateResultDto> UpdateListingAsync(string shopId, string listingId, UpdateListingRequestDto request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ListingUpdateResultDto> UpdateListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<EtsyMarketPlace.Application.EtsyIntegration.SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeTranslator(bool success, string title, string desc) : IShopierListingTranslator
    {
        public int CallCount { get; private set; }

        public Task<ShopierTranslationResult> TranslateToTurkishAsync(
            string shopId, string englishTitle, string englishDescription, IReadOnlyList<string> tags,
            string? modelOverride = null, string? apiKeyOverride = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ShopierTranslationResult(
                success, title, desc, [], "Gemini", "gemini-2.5-flash", success ? null : "Hata"));
        }
    }

    private sealed class FakeSettingsStore(string pat, decimal margin = 0m, decimal fixedShipping = 0m) : IShopierSettingsStore
    {
        public Task<ShopierSettingsDto> GetSettingsAsync(string shopId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ShopierRawSettings> GetRawSettingsAsync(string shopId, CancellationToken cancellationToken = default)
            => Task.FromResult(new ShopierRawSettings(
                shopId, pat, margin, fixedShipping, null, ShopierShippingPayers.SellerPays, false, true, !string.IsNullOrWhiteSpace(pat), DateTimeOffset.UtcNow));

        public Task<ShopierSettingsDto> SaveSettingsAsync(SaveShopierSettingsCommand command, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task MarkConnectionStatusAsync(string shopId, bool isConnected, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeShopierApiClient : IShopierApiClient
    {
        public int CreateCallCount { get; private set; }
        public ShopierCreateProductRequest? LastRequest { get; private set; }

        public Task<ShopierConnectionTestResultDto> TestConnectionAsync(string personalAccessToken, CancellationToken cancellationToken = default)
            => Task.FromResult(new ShopierConnectionTestResultDto(true, "OK", 200, 1));

        public Task<ShopierCreateProductResult> CreateProductAsync(
            string personalAccessToken, ShopierCreateProductRequest request, CancellationToken cancellationToken = default)
        {
            CreateCallCount++;
            LastRequest = request;
            return Task.FromResult(new ShopierCreateProductResult(true, "shp_999", "https://shopier.com/999", 201, null));
        }
    }
}
