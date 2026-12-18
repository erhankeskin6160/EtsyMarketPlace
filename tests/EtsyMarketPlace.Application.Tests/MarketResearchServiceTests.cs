namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.MarketResearch;
using Xunit;

public sealed class MarketResearchServiceTests
{
    private sealed class FakeEtsyMarketApiClient : IEtsyMarketApiClient
    {
        public string RawJson { get; set; } = """{ "count": 0, "results": [] }""";
        public string? BatchRawJson { get; set; }
        public bool ThrowOnBatch { get; set; }
        public int SearchCallCount { get; private set; }
        public int BatchCallCount { get; private set; }
        public List<long> LastBatchIds { get; } = new();

        public string? ShopByNameRawJson { get; set; }
        public string? ShopByIdRawJson { get; set; }
        public string? ShopActiveListingsRawJson { get; set; }

        public Task<string> SearchActiveListingsRawJsonAsync(string shopId, string keyword, int limit, CancellationToken ct)
        {
            SearchCallCount++;
            return Task.FromResult(RawJson);
        }

        public Task<string> GetListingsBatchRawJsonAsync(string shopId, IReadOnlyList<long> listingIds, CancellationToken ct)
        {
            BatchCallCount++;
            LastBatchIds.Clear();
            LastBatchIds.AddRange(listingIds);

            if (ThrowOnBatch)
            {
                throw new InvalidOperationException("batch hatası (test)");
            }

            return Task.FromResult(BatchRawJson ?? """{ "results": [] }""");
        }

        public Task<string> GetShopByNameRawJsonAsync(string authShopId, string targetShopName, CancellationToken ct)
        {
            return Task.FromResult(ShopByNameRawJson ?? """{ "count": 0, "results": [] }""");
        }

        public Task<string> GetShopByIdRawJsonAsync(string authShopId, long targetShopId, CancellationToken ct)
        {
            return Task.FromResult(ShopByIdRawJson ?? """{}""");
        }

        public Task<string> GetShopActiveListingsRawJsonAsync(string authShopId, long targetShopId, int limit, CancellationToken ct)
        {
            return Task.FromResult(ShopActiveListingsRawJson ?? """{ "count": 0, "results": [] }""");
        }

        public string? InventoryRawJson { get; set; }
        public int InventoryCallCount { get; private set; }
        public string? PublicListingHtml { get; set; }

        public Task<string> GetListingInventoryRawJsonAsync(string authShopId, long listingId, CancellationToken ct)
        {
            InventoryCallCount++;
            return Task.FromResult(InventoryRawJson ?? """{ "products": [] }""");
        }

        public Task<string> GetPublicListingPageHtmlAsync(long listingId, CancellationToken ct = default)
        {
            return Task.FromResult(PublicListingHtml ?? string.Empty);
        }
    }

    private const string TwoItemSearchJson = """
    {
        "count": 2,
        "results": [
            {
                "listing_id": 111,
                "shop_id": 10,
                "title": "Dragon Lamp 3D Printed Night Light Artisan Decor Fantasy",
                "description": "Very long description that describes this amazing dragon lamp with lots of details about how it was made and materials.",
                "views": 500,
                "num_favorers": 120,
                "quantity": 15,
                "price": { "amount": 4990, "divisor": 100, "currency_code": "USD" },
                "tags": ["dragon lamp", "fire lamp", "fantasy decor"],
                "materials": ["PLA", "LED"],
                "images": [{ "url_570xN": "https://img.etsy.com/1.jpg" }],
                "shop": { "shop_name": "DragonCrafts", "transaction_sold_count": 1500, "review_count": 200, "review_average": 4.9 }
            },
            {
                "listing_id": 222,
                "shop_id": 20,
                "title": "Dragon Lamp Fire Breathing",
                "description": "Short description.",
                "views": 100,
                "num_favorers": 25,
                "quantity": 5,
                "price": { "amount": 2990, "divisor": 100, "currency_code": "USD" },
                "tags": ["dragon lamp"],
                "materials": ["Resin"],
                "images": [{ "url_570xN": "https://img.etsy.com/2.jpg" }],
                "shop": { "shop_name": "FantasyShop", "transaction_sold_count": 300, "review_count": 40, "review_average": 4.5 }
            }
        ]
    }
    """;

    private const string MixedCurrencySearchJson = """
    {
        "count": 3,
        "results": [
            {
                "listing_id": 111,
                "shop_id": 10,
                "title": "Dragon Lamp 3D Printed Night Light Artisan Decor Fantasy",
                "description": "Açıklama metni.",
                "views": 500,
                "num_favorers": 120,
                "quantity": 15,
                "price": { "amount": 4990, "divisor": 100, "currency_code": "USD" },
                "tags": ["dragon lamp", "fire lamp", "fantasy decor"],
                "url": "https://www.etsy.com/listing/111"
            },
            {
                "listing_id": 222,
                "shop_id": 20,
                "title": "Dragon Lamp Fire Breathing",
                "description": "Açıklama metni.",
                "views": 100,
                "num_favorers": 25,
                "quantity": 5,
                "price": { "amount": 10000, "divisor": 100, "currency_code": "CAD" },
                "tags": ["dragon lamp"],
                "url": "https://www.etsy.com/listing/222"
            },
            {
                "listing_id": 333,
                "shop_id": 30,
                "title": "Dragon Lamp Rupiah Edition",
                "description": "Açıklama metni.",
                "views": 50,
                "num_favorers": 5,
                "quantity": 3,
                "price": { "amount": 388303, "divisor": 1, "currency_code": "IDR" },
                "tags": ["dragon lamp"]
            }
        ]
    }
    """;

    private const string EnrichBatchJson = """
    {
        "results": [
            {
                "listing_id": 111,
                "url": "https://www.etsy.com/listing/111/dragon-lamp",
                "images": [
                    { "url_570xN": "https://i.etsystatic.com/img1.jpg" },
                    { "url_570xN": "https://i.etsystatic.com/img2.jpg" }
                ],
                "shop": {
                    "shop_name": "DragonCrafts",
                    "url": "https://www.etsy.com/shop/DragonCrafts",
                    "transaction_sold_count": 1500,
                    "review_count": 200,
                    "review_average": 4.9
                }
            }
        ]
    }
    """;

    [Fact]
    public async Task SearchMarketAsync_CalculatesEverBeeAndToolsyMetricsCorrectly()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = TwoItemSearchJson };
        var service = new MarketResearchService(fakeClient);

        var query = new MarketSearchQuery(
            Keyword: "dragon lamp",
            Limit: 50,
            SortBy: "market_score",
            ShopId: "53236321"
        );

        var result = await service.SearchMarketAsync(query);

        Assert.Equal("dragon lamp", result.Keyword);
        Assert.Equal(2, result.Listings.Count);

        var first = result.Listings[0];
        Assert.Equal(111, first.Id);
        Assert.Equal(49.90m, first.PriceUsd);
        Assert.Equal("DragonCrafts", first.ShopName);
        Assert.True(first.EstimatedMonthlySales > 0);
        Assert.True(first.EstimatedMonthlyRevenue > 0);
        Assert.NotNull(first.SalesVelocity);

        Assert.Equal(2, result.Kpis.TotalListings);
        Assert.True(result.Kpis.AveragePrice > 0);
        Assert.True(result.Kpis.OpportunityScore > 0);
        Assert.NotEmpty(result.Kpis.TopTags);
    }

    [Fact]
    public async Task SearchMarketAsync_WhenKeywordEmpty_ReturnsEmptyResponse()
    {
        var fakeClient = new FakeEtsyMarketApiClient();
        var service = new MarketResearchService(fakeClient);

        var query = new MarketSearchQuery(Keyword: "");

        var result = await service.SearchMarketAsync(query);

        Assert.Empty(result.Listings);
        Assert.Equal(0, result.Total);
        Assert.Equal(0, fakeClient.SearchCallCount);
    }

    [Fact]
    public async Task SearchMarketAsync_ConvertsMixedCurrenciesToUsd()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = MixedCurrencySearchJson };
        var service = new MarketResearchService(fakeClient);

        var result = await service.SearchMarketAsync(new MarketSearchQuery(
            Keyword: "mixed currency probe",
            Limit: 25,
            SortBy: "market_score",
            ShopId: "53236321"
        ));

        Assert.Equal(3, result.Listings.Count);
        Assert.Equal(49.90m, result.Listings.Single(l => l.Id == 111).PriceUsd);
        Assert.Equal(72.00m, result.Listings.Single(l => l.Id == 222).PriceUsd);   // CAD × 0.72
        Assert.Equal(23.88m, result.Listings.Single(l => l.Id == 333).PriceUsd);   // IDR × 0.0000615

        Assert.Equal("USD", result.Kpis.Currency);
        Assert.Equal(48.59m, result.Kpis.AveragePrice);  // (49.90 + 72.00 + 23.88) / 3
        Assert.Equal(23.88m, result.Kpis.MinPrice);
        Assert.Equal(72.00m, result.Kpis.MaxPrice);
    }

    [Fact]
    public async Task SearchMarketAsync_EnrichesWithImagesAndShopDetails()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            RawJson = MixedCurrencySearchJson,
            BatchRawJson = EnrichBatchJson
        };
        var service = new MarketResearchService(fakeClient);

        var result = await service.SearchMarketAsync(new MarketSearchQuery(
            Keyword: "enrich probe",
            Limit: 25,
            SortBy: "market_score",
            ShopId: "53236321"
        ));

        var enriched = result.Listings.Single(l => l.Id == 111);
        Assert.Equal("DragonCrafts", enriched.ShopName);
        Assert.Equal("https://www.etsy.com/shop/DragonCrafts", enriched.ShopUrl);
        Assert.Equal(1500, enriched.ShopSales);
        Assert.Equal(200, enriched.ReviewCount);
        Assert.Equal(4.9m, enriched.ReviewAverage);
        Assert.Equal("https://i.etsystatic.com/img1.jpg", enriched.ImageUrl);
        Assert.Equal(2, enriched.ImageUrls.Count);
        Assert.Equal("https://www.etsy.com/listing/111/dragon-lamp", enriched.ListingUrl);

        Assert.Equal("DragonCrafts", result.Kpis.TopShopName);
        Assert.Equal(1500, result.Kpis.TopShopSales);

        Assert.Equal(1, fakeClient.BatchCallCount);
        Assert.Equal(3, fakeClient.LastBatchIds.Count);
        Assert.Contains(111L, fakeClient.LastBatchIds);
    }

    [Fact]
    public async Task SearchMarketAsync_EnrichmentFailure_StillReturnsSearchResults()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            RawJson = MixedCurrencySearchJson,
            ThrowOnBatch = true
        };
        var service = new MarketResearchService(fakeClient);

        var result = await service.SearchMarketAsync(new MarketSearchQuery(
            Keyword: "enrich fail probe",
            Limit: 25,
            SortBy: "market_score",
            ShopId: "53236321"
        ));

        Assert.Equal(3, result.Listings.Count);
        Assert.Equal("Shop 10", result.Listings.Single(l => l.Id == 111).ShopName);
        Assert.Equal(1, fakeClient.BatchCallCount);
    }

    [Fact]
    public async Task SearchMarketAsync_IdenticalSearch_ServedFromCache()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = MixedCurrencySearchJson };
        var service = new MarketResearchService(fakeClient);
        var query = new MarketSearchQuery(
            Keyword: "cache probe identical",
            Limit: 25,
            SortBy: "market_score",
            ShopId: "53236321"
        );

        var first = await service.SearchMarketAsync(query);
        var second = await service.SearchMarketAsync(query);

        Assert.Same(first, second);
        Assert.Equal(1, fakeClient.SearchCallCount);
        Assert.Equal(1, fakeClient.BatchCallCount);
    }

    [Fact]
    public async Task SearchMarketAsync_DifferentKeywords_NotCachedTogether()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = """{ "count": 0, "results": [] }""" };
        var service = new MarketResearchService(fakeClient);

        await service.SearchMarketAsync(new MarketSearchQuery(Keyword: "cache probe alpha", Limit: 25, ShopId: "53236321"));
        await service.SearchMarketAsync(new MarketSearchQuery(Keyword: "cache probe beta", Limit: 25, ShopId: "53236321"));

        Assert.Equal(2, fakeClient.SearchCallCount);
    }

    [Fact]
    public async Task SearchMarketAsync_RecalculatesSalesAndScoresAfterBatchEnrichment()
    {
        var unenrichedClient = new FakeEtsyMarketApiClient
        {
            RawJson = MixedCurrencySearchJson,
            BatchRawJson = """{ "results": [] }"""
        };
        var enrichedClient = new FakeEtsyMarketApiClient
        {
            RawJson = MixedCurrencySearchJson,
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 111,
                        "url": "https://www.etsy.com/listing/111/dragon-lamp",
                        "tags": ["t1","t2","t3","t4","t5","t6","t7","t8","t9","t10","t11","t12","t13"],
                        "images": [
                            { "url_570xN": "https://i.etsystatic.com/img1.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/img2.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/img3.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/img4.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/img5.jpg" }
                        ],
                        "shop": {
                            "shop_name": "DragonCrafts",
                            "url": "https://www.etsy.com/shop/DragonCrafts",
                            "transaction_sold_count": 8500,
                            "review_count": 1200,
                            "review_average": 4.95
                        }
                    }
                ]
            }
            """
        };

        var unenrichedRes = await new MarketResearchService(unenrichedClient).SearchMarketAsync(
            new MarketSearchQuery(Keyword: "recalc probe unenriched", Limit: 25, ShopId: "53236321"));
        var enrichedRes = await new MarketResearchService(enrichedClient).SearchMarketAsync(
            new MarketSearchQuery(Keyword: "recalc probe enriched", Limit: 25, ShopId: "53236321"));

        var itemUnenriched = unenrichedRes.Listings.Single(l => l.Id == 111);
        var itemEnriched = enrichedRes.Listings.Single(l => l.Id == 111);

        Assert.True(itemEnriched.SeoScore > itemUnenriched.SeoScore);
        Assert.True(itemEnriched.MarketScore > itemUnenriched.MarketScore);
        Assert.True(itemEnriched.EstimatedMonthlySales > itemUnenriched.EstimatedMonthlySales);
        Assert.True(itemEnriched.EstimatedMonthlyRevenue > itemUnenriched.EstimatedMonthlyRevenue);
        Assert.Equal(49.90m, enrichedRes.Kpis.MedianPrice);
        Assert.Equal(3, enrichedRes.Kpis.UniqueShopCount);
    }

    private sealed class FakeGeminiClient : EtsyMarketPlace.Application.ListingOptimization.IGeminiListingApiClient
    {
        public string? ResponseJson { get; set; }

        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateVisionJsonAsync(
            string systemInstruction,
            string userPrompt,
            IReadOnlyList<EtsyMarketPlace.Application.ListingOptimization.VisionImageInput> images,
            string model,
            string apiKey,
            CancellationToken cancellationToken = default)
            => GenerateOptimizationJsonAsync(systemInstruction, userPrompt, model, apiKey, cancellationToken);

        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateOptimizationJsonAsync(
            string systemInstruction,
            string userPrompt,
            string model,
            string apiKey,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(ResponseJson))
            {
                return Task.FromResult<(bool, string?, string?)>((false, null, "Simulated failure"));
            }
            return Task.FromResult<(bool, string?, string?)>((true, ResponseJson, null));
        }
    }

    [Fact]
    public async Task GenerateAiMarketReportAsync_WithGeminiResponse_ReturnsAiStrategyReport()
    {
        var fakeMarketClient = new FakeEtsyMarketApiClient();
        var fakeGemini = new FakeGeminiClient
        {
            ResponseJson = """
            {
                "market_overview": "Dragon lamp nişinde yüksek talep ve orta rekabet var.",
                "pricing_strategy": "$39.90 ile giriş yapın.",
                "differentiation_ideas": ["RGB kumandalı taban ekleyin", "Hediye kutusu sunun"],
                "recommended_keywords": ["dragon night light", "resin dragon lamp"],
                "action_items": ["13 etiketi tamamlayın", "Video ekleyin"]
            }
            """
        };
        var service = new MarketResearchService(fakeMarketClient, fakeGemini);

        var report = await service.GenerateAiMarketReportAsync(new MarketAiReportCommand(
            Keyword: "dragon lamp",
            AveragePrice: 44.50m,
            MinPrice: 19.90m,
            MaxPrice: 89.00m,
            MedianPrice: 42.00m,
            OpportunityScore: 84,
            TotalEstimatedMarketRevenue: 18500m,
            UniqueShopCount: 18,
            TotalListings: 25,
            ApiKey: "test-gemini-key",
            Model: "gemini-2.5-flash"
        ));

        Assert.True(report.UsedAi);
        Assert.Equal("Gemini", report.Provider);
        Assert.Contains("yüksek talep", report.MarketOverview);
        Assert.Equal(2, report.DifferentiationIdeas.Count);
        Assert.Equal(2, report.RecommendedKeywords.Count);
        Assert.Contains("dragon night light", report.ReportHtml);
    }

    [Fact]
    public async Task GenerateAiMarketReportAsync_WithoutApiKey_ReturnsDeterministicRealDataReport()
    {
        var fakeMarketClient = new FakeEtsyMarketApiClient();
        var service = new MarketResearchService(fakeMarketClient);

        var report = await service.GenerateAiMarketReportAsync(new MarketAiReportCommand(
            Keyword: "wooden wall art",
            AveragePrice: 55.00m,
            MinPrice: 25.00m,
            MaxPrice: 120.00m,
            MedianPrice: 50.00m,
            OpportunityScore: 78,
            TotalEstimatedMarketRevenue: 24000m,
            UniqueShopCount: 20,
            TotalListings: 25,
            TopShopName: "WoodCraftStudio",
            TopShopSales: 3400,
            TopTags: ["wall decor", "wood art", "housewarming gift"]
        ));

        Assert.False(report.UsedAi);
        Assert.Equal("SmartMarketEngine", report.Provider);
        Assert.Contains("wooden wall art", report.MarketOverview);
        Assert.NotEmpty(report.DifferentiationIdeas);
        Assert.NotEmpty(report.RecommendedKeywords);
        Assert.NotEmpty(report.ActionItems);
        Assert.Contains("WoodCraftStudio", report.ReportHtml);
    }

    [Fact]
    public async Task AnalyzeCompetitorShopAsync_ParsesUrlAndCalculatesEverBeeAndLqsMetrics()
    {
        var fakeMarketClient = new FakeEtsyMarketApiClient
        {
            ShopByNameRawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "shop_id": 998877,
                        "shop_name": "ArtisanWoodDecor",
                        "title": "Handcrafted Wooden Wall Art & Lamps",
                        "url": "https://www.etsy.com/shop/ArtisanWoodDecor",
                        "icon_url_fullxfull": "https://i.etsystatic.com/shop_icon.jpg",
                        "transaction_sold_count": 3600,
                        "listing_active_count": 42,
                        "review_average": 4.92,
                        "review_count": 680,
                        "create_date": 1680000000
                    }
                ]
            }
            """,
            ShopActiveListingsRawJson = """
            {
                "count": 2,
                "results": [
                    {
                        "listing_id": 5001,
                        "title": "Personalized Wooden Wall Art Geometric Mountain Decor Large Living Room Gift",
                        "description": "Handcrafted wooden mountain wall art made from sustainable walnut and oak wood. Ready to hang with hardware included. Perfect housewarming gift for nature lovers and modern rustic homes.",
                        "views": 1800,
                        "num_favorers": 340,
                        "quantity": 10,
                        "price": { "amount": 8500, "divisor": 100, "currency_code": "USD" },
                        "tags": ["wood wall art", "mountain decor", "housewarming gift", "rustic wall art", "walnut wood", "living room art", "geometric wood", "nature wall decor", "custom wood sign", "modern cabin", "anniversary gift", "large wall art", "handmade decor"],
                        "images": [
                            { "url_570xN": "https://i.etsystatic.com/l1.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l2.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l3.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l4.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l5.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l6.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l7.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/l8.jpg" }
                        ],
                        "url": "https://www.etsy.com/listing/5001"
                    },
                    {
                        "listing_id": 5002,
                        "title": "Small Wood Coaster",
                        "description": "Simple coaster.",
                        "views": 90,
                        "num_favorers": 12,
                        "quantity": 4,
                        "price": { "amount": 1900, "divisor": 100, "currency_code": "USD" },
                        "tags": ["wood coaster", "housewarming gift"],
                        "images": [
                            { "url_570xN": "https://i.etsystatic.com/l9.jpg" }
                        ],
                        "url": "https://www.etsy.com/listing/5002"
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeMarketClient);
        var result = await service.AnalyzeCompetitorShopAsync(
            shopNameOrUrl: "https://www.etsy.com/shop/ArtisanWoodDecor?ref=shop-header-name",
            limit: 50,
            authShopId: "53236321"
        );

        Assert.True(result.Found);
        Assert.Equal(998877, result.Shop.ShopId);
        Assert.Equal("ArtisanWoodDecor", result.Shop.ShopName);
        Assert.Equal(3600, result.Shop.TotalSalesCount);
        Assert.True(result.Shop.EstimatedMonthlyRevenueUsd > 0);
        Assert.True(result.Shop.CompetitorStrengthScore > 0);
        Assert.Equal(2, result.Listings.Count);

        var topItem = result.Listings[0];
        Assert.Equal(5001, topItem.ListingId);
        Assert.Equal(85.00m, topItem.PriceUsd);
        Assert.True(topItem.EstimatedMonthlyRevenueUsd > result.Listings[1].EstimatedMonthlyRevenueUsd);
        Assert.StartsWith("A", topItem.LqsGrade);

        Assert.NotEmpty(result.TopTags);
        Assert.Contains(result.TopTags, t => t.Term == "housewarming gift" && t.Count == 2);
        Assert.NotEmpty(result.TopTitleWords);
        Assert.Contains("ArtisanWoodDecor", result.AiCompetitiveGapInsight, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetSeasonalTrends_ReturnsSortedYearlyEvents()
    {
        var fakeMarketClient = new FakeEtsyMarketApiClient();
        var service = new MarketResearchService(fakeMarketClient);

        var trends = service.GetSeasonalTrends();

        Assert.NotNull(trends);
        Assert.True(trends.Count >= 6);
        Assert.All(trends, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.EventName));
            Assert.NotEmpty(t.HighDemandKeywords);
            Assert.NotEmpty(t.WinningTags);
        });
    }

    [Fact]
    public async Task AnalyzeCompetitorShopAsync_EnrichesListingsWithBatchImagesAndMaterials()
    {
        var fakeMarketClient = new FakeEtsyMarketApiClient
        {
            ShopByNameRawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "shop_id": 445566,
                        "shop_name": "LampCraftStudio",
                        "title": "Modern Wood & Resin Lamps",
                        "url": "https://www.etsy.com/shop/LampCraftStudio",
                        "transaction_sold_count": 1200,
                        "listing_active_count": 15,
                        "review_average": 4.9,
                        "review_count": 210,
                        "create_date": 1680000000
                    }
                ]
            }
            """,
            ShopActiveListingsRawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "listing_id": 7001,
                        "title": "Custom Resin Night Light Wooden Base Lamp",
                        "views": 640,
                        "num_favorers": 95,
                        "quantity": 5,
                        "price": { "amount": 4990, "divisor": 100, "currency_code": "USD" },
                        "tags": ["resin lamp", "night light", "wood lamp"]
                    }
                ]
            }
            """,
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 7001,
                        "url": "https://www.etsy.com/listing/7001/custom-resin-night-light",
                        "description": "Full detailed description from batch endpoint.",
                        "materials": ["Walnut Wood", "Epoxy Resin", "LED Strip"],
                        "Images": [
                            { "url_fullxfull": "https://i.etsystatic.com/batch_full_1.jpg", "url_570xN": "https://i.etsystatic.com/batch_570_1.jpg" },
                            { "url_fullxfull": "https://i.etsystatic.com/batch_full_2.jpg" },
                            { "url_570xN": "https://i.etsystatic.com/batch_570_3.jpg" }
                        ]
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeMarketClient);
        var result = await service.AnalyzeCompetitorShopAsync(
            shopNameOrUrl: "LampCraftStudio",
            limit: 25,
            authShopId: "53236321"
        );

        Assert.True(result.Found);
        Assert.Equal(1, fakeMarketClient.BatchCallCount);
        var item = Assert.Single(result.Listings);
        Assert.Equal(7001, item.ListingId);
        Assert.Equal("https://i.etsystatic.com/batch_full_1.jpg", item.ImageUrl);
        Assert.Equal(3, item.ImageUrls.Count);
        Assert.Equal("https://www.etsy.com/listing/7001/custom-resin-night-light", item.ListingUrl);
        Assert.Equal("Full detailed description from batch endpoint.", item.Description);
        Assert.Equal(3, item.Materials.Count);
        Assert.Contains("Epoxy Resin", item.Materials);
    }

    [Fact]
    public async Task GetListingInventoryAsync_WithVariations_ParsesGroupsAndOfferingsCorrectly()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            InventoryRawJson = """
            {
                "products": [
                    {
                        "product_id": 901,
                        "is_deleted": false,
                        "property_values": [
                            { "property_name": "Boyut / Size", "values": ["Small (15cm)"] },
                            { "property_name": "Renk / Color", "values": ["Mat Siyah"] }
                        ],
                        "offerings": [
                            {
                                "price": { "amount": 1738, "divisor": 100, "currency_code": "USD" },
                                "quantity": 8,
                                "is_enabled": true
                            }
                        ]
                    },
                    {
                        "product_id": 902,
                        "is_deleted": false,
                        "property_values": [
                            { "property_name": "Boyut / Size", "values": ["Large (30cm)"] },
                            { "property_name": "Renk / Color", "values": ["Rainbow Silk"] }
                        ],
                        "offerings": [
                            {
                                "price": { "amount": 2990, "divisor": 100, "currency_code": "USD" },
                                "quantity": 5,
                                "is_enabled": true
                            }
                        ]
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var result = await service.GetListingInventoryAsync(5555, "53236321");

        Assert.True(result.HasVariations);
        Assert.Equal(2, result.Groups.Count);
        Assert.Equal("Boyut / Size", result.VarType1);
        Assert.Contains("Small (15cm)", result.VarValues1);
        Assert.Contains("Large (30cm)", result.VarValues1);
        Assert.True(result.EnableVar2);
        Assert.Equal("Renk / Color", result.VarType2);
        Assert.Contains("Mat Siyah", result.VarValues2);
        Assert.Contains("Rainbow Silk", result.VarValues2);
        Assert.Equal(2, result.Offerings.Count);
        Assert.Equal(17.38m, result.Offerings[0].Price);
        Assert.Equal(29.90m, result.Offerings[1].Price);
        Assert.Equal("etsy_api_v3", result.Source);
    }

    [Fact]
    public async Task GetListingInventoryAsync_FiltersDeletedOfferingsDecodesHtmlAndKeepsGroupOrder()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            InventoryRawJson = """
            {
                "products": [
                    {
                        "product_id": 1001,
                        "sku": "DMP-RNB-01",
                        "image_ids": [778899],
                        "is_deleted": false,
                        "property_values": [
                            { "property_name": "Size", "scale_name": "Inches", "values": ["10"] },
                            { "property_name": "Style", "values": ["Dumpling &amp; Korb"] }
                        ],
                        "offerings": [
                            {
                                "is_deleted": true,
                                "price": { "amount": 9900, "divisor": 100, "currency_code": "USD" },
                                "quantity": 1,
                                "is_enabled": true
                            },
                            {
                                "is_deleted": false,
                                "price": { "amount": 1125, "divisor": 100, "currency_code": "USD" },
                                "quantity": 12,
                                "is_enabled": true
                            }
                        ]
                    },
                    {
                        "product_id": 1002,
                        "sku": "DMP-GLD-02",
                        "is_deleted": false,
                        "property_values": [
                            { "property_name": "Style", "values": ["Dumpling only"] },
                            { "property_name": "Size", "scale_name": "Inches", "values": ["8"] }
                        ],
                        "offerings": [
                            {
                                "is_deleted": false,
                                "price": { "amount": 750, "divisor": 100, "currency_code": "USD" },
                                "quantity": 5,
                                "is_enabled": true
                            }
                        ]
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var result = await service.GetListingInventoryAsync(4521943505, "53236321");

        Assert.True(result.HasVariations);
        Assert.Equal("Size", result.VarType1);
        Assert.Equal("Style", result.VarType2);
        Assert.Equal(2, result.Offerings.Count);
        Assert.Equal("10 Inches / Dumpling & Korb", result.Offerings[0].Key);
        Assert.Equal(11.25m, result.Offerings[0].Price);
        Assert.Equal("DMP-RNB-01", result.Offerings[0].Sku);
        Assert.Equal(778899L, result.Offerings[0].ImageId);
        // İkinci product'ta property sırası ters gelse bile key grup sırasına göre (Size / Style) üretilmeli
        Assert.Equal("8 Inches / Dumpling only", result.Offerings[1].Key);
        Assert.Equal(7.50m, result.Offerings[1].Price);
    }

    [Fact]
    public async Task GetListingInventoryAsync_WhenApiReturnsEmpty_FallsBackToPublicListingHtmlVariations()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            InventoryRawJson = """{ "products": [] }""",
            PublicListingHtml = """
            <html>
              <head>
                <script type="application/ld+json">{"offers":{"lowPrice":"7.50","priceCurrency":"USD"}}</script>
              </head>
              <body>
                <label for="variation-selector-0">Choose your color</label>
                <select id="variation-selector-0">
                  <option value="">Select an option</option>
                  <option value="1">Rainbow</option>
                  <option value="2">Beige</option>
                  <option value="3">Matte Rainbow</option>
                  <option value="4">Gold</option>
                </select>
                <label for="variation-selector-1">Choose your style</label>
                <select id="variation-selector-1">
                  <option value="">Select an option</option>
                  <option value="10">Dumpling only (US$7.50)</option>
                  <option value="11">Dumpling and Korb (US$11.25)</option>
                </select>
              </body>
            </html>
            """
        };

        var service = new MarketResearchService(fakeClient);
        var result = await service.GetListingInventoryAsync(4521943505, "53236321");

        Assert.True(result.HasVariations);
        Assert.Equal("etsy_public_page", result.Source);
        Assert.Equal("color", result.VarType1);
        Assert.Equal("Rainbow, Beige, Matte Rainbow, Gold", result.VarValues1);
        Assert.True(result.EnableVar2);
        Assert.Equal("style", result.VarType2);
        Assert.Equal("Dumpling only, Dumpling and Korb", result.VarValues2);
        Assert.Equal(8, result.Offerings.Count);
        Assert.Contains(result.Offerings, o => o.Key == "Rainbow / Dumpling only" && o.Price == 7.50m);
        Assert.Contains(result.Offerings, o => o.Key == "Gold / Dumpling and Korb" && o.Price == 11.25m);
    }

    [Fact]
    public async Task ImproveListingLqsWithAiAsync_WithoutApiKey_ReturnsDeterministic100Lqs()
    {
        var fakeClient = new FakeEtsyMarketApiClient();
        var service = new MarketResearchService(fakeClient);

        var cmd = new AiLqsImprovementCommand(
            ListingId: 12345,
            Title: "Small Articulated Dragon",
            Tags: ["dragon", "fidget"],
            Description: "Short text",
            Materials: ["PLA"],
            PriceUsd: 18.50m,
            Category: "Toys",
            CurrentLqsScore: 65,
            Provider: "Offline",
            ApiKey: null,
            Model: null
        );

        var result = await service.ImproveListingLqsWithAiAsync(cmd);

        Assert.False(result.UsedAi);
        Assert.Equal("SmartMarketEngine", result.Provider);
        Assert.Equal(100, result.TargetLqsScore);
        Assert.Equal("A+", result.TargetLqsGrade);
        Assert.True(result.OptimizedTitle.Length >= 60 && result.OptimizedTitle.Length <= 140);
        Assert.Equal(13, result.OptimizedTags.Count);
        Assert.All(result.OptimizedTags, t => Assert.True(t.Length <= 20));
        Assert.NotEmpty(result.SuggestedVariations);
        Assert.NotEmpty(result.ImprovementHighlights);
    }

    [Fact]
    public void TryExtractEtsyListingInfo_WithFullUrlAndSearchQuery_ExtractsIdAndSearchKeyword()
    {
        var url = "https://www.etsy.com/listing/1869519659/flexi-starfish-fidget-toy-3d-printed?ls=a&ga_order=most_relevant&ga_search_query=Flexi+Playful+Star&ref=sc_gallery-1-2";
        bool result = MarketResearchService.TryExtractEtsyListingInfo(url, out long listingId, out string fallbackKeyword);

        Assert.True(result);
        Assert.Equal(1869519659L, listingId);
        Assert.Equal("Flexi Playful Star", fallbackKeyword);
    }

    [Fact]
    public void TryExtractEtsyListingInfo_WithSlugOnly_ExtractsIdAndSlugKeywords()
    {
        var url = "https://www.etsy.com/listing/1869519659/flexi-starfish-fidget-toy-3d-printed";
        bool result = MarketResearchService.TryExtractEtsyListingInfo(url, out long listingId, out string fallbackKeyword);

        Assert.True(result);
        Assert.Equal(1869519659L, listingId);
        Assert.Equal("flexi starfish fidget toy 3d printed", fallbackKeyword);
    }

    [Fact]
    public void TryExtractEtsyListingInfo_WithDirectId_ExtractsId()
    {
        bool r1 = MarketResearchService.TryExtractEtsyListingInfo("1869519659", out long id1, out _);
        Assert.True(r1);
        Assert.Equal(1869519659L, id1);

        bool r2 = MarketResearchService.TryExtractEtsyListingInfo("#1869519659", out long id2, out _);
        Assert.True(r2);
        Assert.Equal(1869519659L, id2);

        bool r3 = MarketResearchService.TryExtractEtsyListingInfo("leather wallet", out _, out _);
        Assert.False(r3);
    }

    [Fact]
    public async Task SearchMarketAsync_WhenListingUrlPassed_FetchesTargetAndPinsAtRank1()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 1869519659,
                        "shop_id": 777,
                        "title": "Flexi Starfish Fidget Toy 3D Printed",
                        "description": "Amazing flexible starfish desk toy.",
                        "views": 1500,
                        "num_favorers": 350,
                        "quantity": 25,
                        "price": { "amount": 1499, "divisor": 100, "currency_code": "USD" },
                        "tags": ["flexi starfish", "fidget toy", "3d print"],
                        "materials": ["PLA"],
                        "images": [{ "url_570xN": "https://img.etsy.com/starfish.jpg" }],
                        "shop": { "shop_name": "FlexiPrints", "transaction_sold_count": 800, "review_count": 120, "review_average": 4.95 }
                    }
                ]
            }
            """,
            RawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "listing_id": 999111,
                        "shop_id": 888,
                        "title": "Competitor Starfish Fidget",
                        "description": "Competitor item",
                        "views": 200,
                        "num_favorers": 45,
                        "quantity": 10,
                        "price": { "amount": 1299, "divisor": 100, "currency_code": "USD" },
                        "tags": ["flexi starfish"],
                        "materials": ["PLA"],
                        "images": [{ "url_570xN": "https://img.etsy.com/comp.jpg" }],
                        "shop": { "shop_name": "OtherShop", "transaction_sold_count": 100, "review_count": 10, "review_average": 4.8 }
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var url = "https://www.etsy.com/listing/1869519659/flexi-starfish-fidget-toy-3d-printed?ga_search_query=Flexi+Starfish";

        var response = await service.SearchMarketAsync(new MarketSearchQuery(url, 10, "market_score", "53236321"));

        Assert.NotNull(response);
        Assert.Equal(1869519659L, response.TargetListingId);
        Assert.Equal(2, response.Listings.Count);

        var first = response.Listings[0];
        Assert.Equal(1869519659L, first.Id);
        Assert.True(first.IsTargetListing);
        Assert.Equal(1, first.ListingRank);
        Assert.Equal("Flexi Starfish Fidget Toy 3D Printed", first.Title);
        Assert.Equal(14.99m, first.PriceUsd);

        var second = response.Listings[1];
        Assert.Equal(999111L, second.Id);
        Assert.False(second.IsTargetListing);
        Assert.Equal(2, second.ListingRank);
    }

    [Fact]
    public async Task AnalyzeCompetitorShopAsync_WhenListingUrlPassed_ResolvesShopFromListing()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 1869519659,
                        "shop_id": 777,
                        "title": "Flexi Starfish",
                        "shop": { "shop_name": "FlexiMasterShop" }
                    }
                ]
            }
            """,
            ShopByNameRawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "shop_id": 777,
                        "shop_name": "FlexiMasterShop",
                        "title": "Flexi Master Official",
                        "transaction_sold_count": 5400,
                        "review_count": 920,
                        "review_average": 4.96,
                        "listing_active_count": 42
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var url = "https://www.etsy.com/listing/1869519659/flexi-starfish-fidget-toy-3d-printed";

        var result = await service.AnalyzeCompetitorShopAsync(url, 10, "53236321");

        Assert.NotNull(result);
        Assert.NotNull(result.Shop);
        Assert.Equal("FlexiMasterShop", result.Shop.ShopName);
        Assert.Equal(777L, result.Shop.ShopId);
        Assert.Equal(5400, result.Shop.TotalSales);
    }

    [Fact]
    public void ParseSingleListingJson_ThumbnailUrl_FollowsPriorityOrderWhilePreservingImageUrl()
    {
        using var doc = JsonDocument.Parse("""
        [
            {
                "listing_id": 1,
                "title": "All sizes",
                "images": [{
                    "url_fullxfull": "https://img/1_full.jpg",
                    "url_570xN": "https://img/1_570.jpg",
                    "url_340x270": "https://img/1_340.jpg",
                    "url_170x135": "https://img/1_170.jpg",
                    "url_75x75": "https://img/1_75.jpg"
                }]
            },
            {
                "listing_id": 2,
                "title": "340 fallback",
                "images": [{
                    "url_fullxfull": "https://img/2_full.jpg",
                    "url_570xN": "https://img/2_570.jpg",
                    "url_340x270": "https://img/2_340.jpg"
                }]
            },
            {
                "listing_id": 3,
                "title": "570 fallback",
                "images": [{
                    "url_fullxfull": "https://img/3_full.jpg",
                    "url_570xN": "https://img/3_570.jpg",
                    "url_75x75": "https://img/3_75.jpg"
                }]
            },
            {
                "listing_id": 4,
                "title": "75 fallback",
                "images": [{
                    "url_fullxfull": "https://img/4_full.jpg",
                    "url_75x75": "https://img/4_75.jpg"
                }]
            },
            {
                "listing_id": 5,
                "title": "ImageUrl fallback",
                "images": [{
                    "url_fullxfull": "https://img/5_full.jpg"
                }]
            }
        ]
        """);

        var items = doc.RootElement.EnumerateArray().Select(MarketResearchService.ParseSingleListingJson).ToList();

        Assert.Equal("https://img/1_570.jpg", items[0].ImageUrl);
        Assert.Equal("https://img/1_170.jpg", items[0].ThumbnailUrl);

        Assert.Equal("https://img/2_570.jpg", items[1].ImageUrl);
        Assert.Equal("https://img/2_340.jpg", items[1].ThumbnailUrl);

        Assert.Equal("https://img/3_570.jpg", items[2].ImageUrl);
        Assert.Equal("https://img/3_570.jpg", items[2].ThumbnailUrl);

        Assert.Equal("https://img/4_full.jpg", items[3].ImageUrl);
        Assert.Equal("https://img/4_75.jpg", items[3].ThumbnailUrl);

        Assert.Equal("https://img/5_full.jpg", items[4].ImageUrl);
        Assert.Equal("https://img/5_full.jpg", items[4].ThumbnailUrl);
    }

    [Fact]
    public async Task SearchMarketAsync_ApplyBatchDetails_PopulatesThumbnailUrlWhilePreservingImageUrl()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            RawJson = """
            {
                "count": 1,
                "results": [
                    {
                        "listing_id": 8801,
                        "shop_id": 10,
                        "title": "Dragon Night Lamp",
                        "price": { "amount": 4500, "divisor": 100, "currency_code": "USD" },
                        "images": [{ "url_570xN": "https://img/search_570.jpg" }]
                    }
                ]
            }
            """,
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 8801,
                        "images": [
                            {
                                "url_fullxfull": "https://img/batch_full_1.jpg",
                                "url_570xN": "https://img/batch_570_1.jpg",
                                "url_340x270": "https://img/batch_340_1.jpg",
                                "url_170x135": "https://img/batch_170_1.jpg"
                            },
                            {
                                "url_fullxfull": "https://img/batch_full_2.jpg",
                                "url_170x135": "https://img/batch_170_2.jpg"
                            }
                        ]
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var result = await service.SearchMarketAsync(new MarketSearchQuery("thumb batch probe", 10, "market_score", "53236321"));

        var item = Assert.Single(result.Listings);
        Assert.Equal("https://img/batch_full_1.jpg", item.ImageUrl);
        Assert.Equal("https://img/batch_170_1.jpg", item.ThumbnailUrl);
        Assert.Equal(2, item.ImageUrls.Count);
    }

    [Fact]
    public void ParseSingleListingJson_DetectsIsDigitalAndListingTypeFromFieldsAndFallbacks()
    {
        using var doc = JsonDocument.Parse("""
        [
            {
                "listing_id": 1,
                "title": "Articulated Dragon",
                "listing_type": "download"
            },
            {
                "listing_id": 2,
                "title": "Fantasy Castle",
                "type": "download"
            },
            {
                "listing_id": 3,
                "title": "Desk Organizer",
                "is_digital": true
            },
            {
                "listing_id": 4,
                "title": "Printed Model (Not STL File)",
                "listing_type": "physical"
            },
            {
                "listing_id": 5,
                "title": "Articulated Crystal Dragon STL File for 3D Printing",
                "tags": ["dragon", "flexi toy"]
            },
            {
                "listing_id": 6,
                "title": "Modular Desk Drawer",
                "tags": ["desk organizer", "3d print file"]
            },
            {
                "listing_id": 7,
                "title": "Printable Wall Art Poster",
                "tags": ["digital download", "boho art"]
            },
            {
                "listing_id": 8,
                "title": "Instant Download Dragon Plan",
                "tags": ["wall decor"]
            },
            {
                "listing_id": 9,
                "title": "3D Printed Dragon Lamp Physical Decor",
                "tags": ["3d printed", "dragon lamp"]
            }
        ]
        """);

        var items = doc.RootElement.EnumerateArray().Select(MarketResearchService.ParseSingleListingJson).ToList();

        Assert.True(items[0].IsDigital);
        Assert.Equal("download", items[0].ListingType);

        Assert.True(items[1].IsDigital);
        Assert.Equal("download", items[1].ListingType);

        Assert.True(items[2].IsDigital);
        Assert.Equal("download", items[2].ListingType);

        // Explicit listing_type="physical" must not be overridden by title keywords
        Assert.False(items[3].IsDigital);
        Assert.Equal("physical", items[3].ListingType);

        Assert.True(items[4].IsDigital);
        Assert.Equal("download", items[4].ListingType);

        Assert.True(items[5].IsDigital);
        Assert.Equal("download", items[5].ListingType);

        Assert.True(items[6].IsDigital);
        Assert.Equal("download", items[6].ListingType);

        Assert.True(items[7].IsDigital);
        Assert.Equal("download", items[7].ListingType);

        Assert.False(items[8].IsDigital);
        Assert.Equal("physical", items[8].ListingType);
    }

    [Fact]
    public async Task SearchMarketAsync_BatchEnrichment_UpdatesIsDigitalAndListingType()
    {
        var fakeClient = new FakeEtsyMarketApiClient
        {
            RawJson = """
            {
                "count": 3,
                "results": [
                    {
                        "listing_id": 9101,
                        "shop_id": 10,
                        "title": "Mystery Model A",
                        "price": { "amount": 500, "divisor": 100, "currency_code": "USD" }
                    },
                    {
                        "listing_id": 9102,
                        "shop_id": 11,
                        "title": "Mystery Model B",
                        "price": { "amount": 600, "divisor": 100, "currency_code": "USD" }
                    },
                    {
                        "listing_id": 9103,
                        "shop_id": 12,
                        "title": "Printed Model C",
                        "price": { "amount": 2500, "divisor": 100, "currency_code": "USD" }
                    }
                ]
            }
            """,
            BatchRawJson = """
            {
                "results": [
                    {
                        "listing_id": 9101,
                        "listing_type": "download"
                    },
                    {
                        "listing_id": 9102,
                        "tags": ["stl file", "3d model"]
                    },
                    {
                        "listing_id": 9103,
                        "listing_type": "physical",
                        "tags": ["stl file"]
                    }
                ]
            }
            """
        };

        var service = new MarketResearchService(fakeClient);
        var result = await service.SearchMarketAsync(new MarketSearchQuery("digital batch probe", 10, "market_score", "53236321"));

        var item1 = result.Listings.Single(l => l.Id == 9101);
        Assert.True(item1.IsDigital);
        Assert.Equal("download", item1.ListingType);

        var item2 = result.Listings.Single(l => l.Id == 9102);
        Assert.True(item2.IsDigital);
        Assert.Equal("download", item2.ListingType);

        var item3 = result.Listings.Single(l => l.Id == 9103);
        Assert.False(item3.IsDigital);
        Assert.Equal("physical", item3.ListingType);
    }

    [Fact]
    public async Task SearchMarketAsync_WhenCacheReachesCapacity_EvictsOldest20PercentAndRetainsFreshEntries()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = TwoItemSearchJson };
        var service = new MarketResearchService(fakeClient);

        for (int i = 0; i < 505; i++)
        {
            await service.SearchMarketAsync(new MarketSearchQuery($"cache-evict-hot-{i:D3}", 25, "market_score", "53236321"));
        }

        int callsAfterPopulate = fakeClient.SearchCallCount;
        Assert.Equal(505, callsAfterPopulate);

        // Newest 300 entries must still be retained in cache (0 additional API calls)
        for (int i = 205; i < 505; i++)
        {
            await service.SearchMarketAsync(new MarketSearchQuery($"cache-evict-hot-{i:D3}", 25, "market_score", "53236321"));
        }

        Assert.Equal(callsAfterPopulate, fakeClient.SearchCallCount);

        // Oldest entry was part of the evicted 20% and requires a fresh API call
        await service.SearchMarketAsync(new MarketSearchQuery("cache-evict-hot-000", 25, "market_score", "53236321"));
        Assert.Equal(callsAfterPopulate + 1, fakeClient.SearchCallCount);
    }

    [Fact]
    public async Task SearchMarketAsync_WhenCacheReachesCapacity_SweepsExpiredEntriesBeforeEvictingFreshEntries()
    {
        var fakeClient = new FakeEtsyMarketApiClient { RawJson = TwoItemSearchJson };
        var service = new MarketResearchService(fakeClient);

        for (int i = 0; i < 5; i++)
        {
            await service.SearchMarketAsync(new MarketSearchQuery($"cache-sweep-fresh-{i}", 25, "market_score", "53236321"));
        }

        var cacheField = typeof(MarketResearchService).GetField("SearchCache", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(cacheField);
        var searchCache = Assert.IsType<ConcurrentDictionary<string, (DateTime ExpiresAtUtc, MarketSearchResponse Response)>>(cacheField.GetValue(null));

        int expiredToSeed = Math.Max(10, 505 - searchCache.Count);
        var expiredKeys = new List<string>(expiredToSeed);
        var expiredAt = DateTime.UtcNow.AddMinutes(-5);
        for (int i = 0; i < expiredToSeed; i++)
        {
            var key = $"53236321|cache-sweep-expired-{Guid.NewGuid():N}|25|market_score";
            expiredKeys.Add(key);
            searchCache[key] = (expiredAt, new MarketSearchResponse { Keyword = "expired" });
        }

        Assert.True(searchCache.Count >= 500);

        int callsBeforeTrigger = fakeClient.SearchCallCount;
        await service.SearchMarketAsync(new MarketSearchQuery("cache-sweep-trigger", 25, "market_score", "53236321"));
        Assert.Equal(callsBeforeTrigger + 1, fakeClient.SearchCallCount);

        // All expired entries were swept out before eviction check
        Assert.All(expiredKeys, k => Assert.False(searchCache.ContainsKey(k)));

        // All 5 fresh entries and the trigger query remain cached without being wiped or 20%-evicted
        int callsBeforeRecheck = fakeClient.SearchCallCount;
        for (int i = 0; i < 5; i++)
        {
            await service.SearchMarketAsync(new MarketSearchQuery($"cache-sweep-fresh-{i}", 25, "market_score", "53236321"));
        }
        await service.SearchMarketAsync(new MarketSearchQuery("cache-sweep-trigger", 25, "market_score", "53236321"));

        Assert.Equal(callsBeforeRecheck, fakeClient.SearchCallCount);
    }
}


