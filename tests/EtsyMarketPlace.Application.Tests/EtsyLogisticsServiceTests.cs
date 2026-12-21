namespace EtsyMarketPlace.Application.Tests;

using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using Xunit;

public sealed class EtsyLogisticsServiceTests
{
    private sealed class FakeEtsyLogisticsApiClient : IEtsyLogisticsApiClient
    {
        public string ShippingProfilesJson { get; set; } = """
        {
            "count": 2,
            "results": [
                {
                    "shipping_profile_id": 111,
                    "title": "Standart Kargo (3-5 Gun)",
                    "min_processing_days": 3,
                    "max_processing_days": 5
                },
                {
                    "shipping_profile_id": 222,
                    "title": "Hizli Kargo",
                    "min_processing_days": 1,
                    "max_processing_days": 2
                }
            ]
        }
        """;

        public string? ReadinessJson { get; set; } = """
        {
            "count": 1,
            "results": [
                {
                    "readiness_state_id": 999,
                    "readiness_state": "made_to_order",
                    "min_processing_time": 2,
                    "max_processing_time": 4,
                    "processing_time_unit": "business_days"
                }
            ]
        }
        """;

        public string? ActiveListingsJson { get; set; } = "{\"count\": 0, \"results\": []}";

        public string TaxonomyJson { get; set; } = """
        {
            "count": 1,
            "results": [
                {
                    "id": 1042,
                    "name": "Art & Collectibles",
                    "children": [
                        {
                            "id": 1043,
                            "name": "Sculptures",
                            "children": []
                        }
                    ]
                }
            ]
        }
        """;

        public string? ReturnPoliciesJson { get; set; } = """
        {
            "count": 2,
            "results": [
                {
                    "return_policy_id": 771122,
                    "shop_id": 53236321,
                    "accepts_returns": true,
                    "accepts_exchanges": true,
                    "return_deadline": 30
                },
                {
                    "return_policy_id": 771133,
                    "shop_id": 53236321,
                    "accepts_returns": false,
                    "accepts_exchanges": false,
                    "return_deadline": null
                }
            ]
        }
        """;

        public (bool Success, string? ResponseJson, string? ErrorMessage) CreateReturnPolicyResult { get; set; } = (
            true,
            """
            {
                "return_policy_id": 889900,
                "shop_id": 53236321,
                "accepts_returns": true,
                "accepts_exchanges": false,
                "return_deadline": 14
            }
            """,
            null
        );

        public (bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage) CreateShippingProfileResult { get; set; } = (
            true,
            201,
            """
            {
                "shipping_profile_id": 99887766,
                "title": "TR-US 3-7d Free",
                "origin_country_iso": "TR",
                "shipping_profile_destinations": [
                    {
                        "destination_country_iso": "US",
                        "primary_cost": { "amount": 0, "divisor": 100, "currency_code": "USD" },
                        "min_delivery_days": 3,
                        "max_delivery_days": 7
                    }
                ]
            }
            """,
            null
        );

        public (bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage) CreateReadinessStateResult { get; set; } = (
            true,
            201,
            """
            {
                "readiness_state_id": 776655,
                "readiness_state": "made_to_order",
                "min_processing_time": 3,
                "max_processing_time": 5,
                "processing_time_unit": "days"
            }
            """,
            null
        );

        public System.Collections.Generic.IReadOnlyList<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt> FulfillmentReceipts { get; set; } = new System.Collections.Generic.List<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt>();
        public bool SubmitTrackingResult { get; set; } = true;

        public Task<System.Collections.Generic.IReadOnlyList<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt>> GetFulfillmentReceiptsAsync(string shopId, int lookbackDays = 45, bool? wasShipped = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(FulfillmentReceipts);

        public Task<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt?> GetFulfillmentReceiptByIdAsync(string shopId, long receiptId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt?>(null);

        public Task<bool> SubmitTrackingAsync(string shopId, long receiptId, string trackingCode, string carrierName, bool sendBcc = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(SubmitTrackingResult);

        public Task<string> GetRawShippingProfilesJsonAsync(string shopId, CancellationToken ct) =>
            Task.FromResult(ShippingProfilesJson);

        public Task<string?> GetRawReadinessDefinitionsJsonAsync(string shopId, CancellationToken ct) =>
            Task.FromResult(ReadinessJson);

        public Task<string?> GetRawActiveListingsJsonAsync(string shopId, CancellationToken ct) =>
            Task.FromResult(ActiveListingsJson);

        public Task<string> GetRawSellerTaxonomyNodesJsonAsync(string shopId, CancellationToken ct) =>
            Task.FromResult(TaxonomyJson);

        public Task<string?> GetRawReturnPoliciesJsonAsync(string shopId, CancellationToken ct = default) =>
            Task.FromResult(ReturnPoliciesJson);

        public Task<(bool Success, string? ResponseJson, string? ErrorMessage)> CreateReturnPolicyRawAsync(
            string shopId,
            bool acceptsReturns,
            bool acceptsExchanges,
            int? returnDeadline,
            CancellationToken ct = default) =>
            Task.FromResult(CreateReturnPolicyResult);

        public Task<(bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage)> CreateShippingProfileRawAsync(
            string shopId,
            CreateEtsyShippingProfileCommand command,
            CancellationToken ct = default) =>
            Task.FromResult(CreateShippingProfileResult);

        public Task<(bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage)> CreateReadinessStateRawAsync(
            string shopId,
            CreateEtsyReadinessStateCommand command,
            CancellationToken ct = default) =>
            Task.FromResult(CreateReadinessStateResult);
    }

    [Fact]
    public async Task GetShippingProfilesAsync_ParsesProfilesCorrectly()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetShippingProfilesAsync("53236321");

        Assert.Equal(2, result.Count);
        Assert.Equal(111, result[0].ShippingProfileId);
        Assert.Equal("Standart Kargo (3-5 Gun)", result[0].Title);
        Assert.Equal(3, result[0].MinProcessingDays);
        Assert.Equal(5, result[0].MaxProcessingDays);
    }

    [Fact]
    public async Task GetReadinessStatesAsync_ParsesDefinitionsCorrectly()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetReadinessStatesAsync("53236321");

        Assert.Single(result);
        Assert.Equal(999, result[0].ReadinessStateId);
        Assert.Contains("Siparişe Özel", result[0].Title);
    }

    [Fact]
    public async Task GetSellerTaxonomyNodesAsync_FlattensTreeCorrectly()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetSellerTaxonomyNodesAsync("53236321");

        Assert.Equal(2, result.Count);
        Assert.Equal("Art & Collectibles", result[0].Path);
        Assert.Equal("Art & Collectibles > Sculptures", result[1].Path);
    }

    [Fact]
    public async Task GetReturnPoliciesAsync_ParsesReturnsAndNoReturnPoliciesCorrectly()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetReturnPoliciesAsync("53236321-rp-parse");

        Assert.Equal(2, result.Count);
        Assert.Equal(771122, result[0].ReturnPolicyId);
        Assert.True(result[0].AcceptsReturns);
        Assert.True(result[0].AcceptsExchanges);
        Assert.Equal(30, result[0].ReturnDeadline);
        Assert.Equal("İade ve Değişim Kabul Edilir (30 Gün)", result[0].Title);

        Assert.Equal(771133, result[1].ReturnPolicyId);
        Assert.False(result[1].AcceptsReturns);
        Assert.False(result[1].AcceptsExchanges);
        Assert.Null(result[1].ReturnDeadline);
        Assert.Equal("İade ve Değişim Kabul Edilmez", result[1].Title);
    }

    [Fact]
    public async Task GetReturnPoliciesAsync_WhenOfficialEndpointEmpty_FallsBackToActiveListings()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient
        {
            ReturnPoliciesJson = null,
            ActiveListingsJson = """
            {
                "count": 2,
                "results": [
                    { "listing_id": 1, "return_policy_id": 554433 },
                    { "listing_id": 2, "return_policy_id": 554433 }
                ]
            }
            """
        };
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetReturnPoliciesAsync("53236321-rp-fallback");

        Assert.Single(result);
        Assert.Equal(554433, result[0].ReturnPolicyId);
        Assert.Contains("#554433", result[0].Title);
    }

    [Fact]
    public async Task CreateReturnPolicyAsync_CreatesAndParsesPolicyAndValidatesDeadline()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var invalidResult = await service.CreateReturnPolicyAsync(
            new CreateEtsyReturnPolicyCommand("53236321-rp-create", true, false, null));
        Assert.False(invalidResult.Success);
        Assert.NotNull(invalidResult.ErrorMessage);

        var validResult = await service.CreateReturnPolicyAsync(
            new CreateEtsyReturnPolicyCommand("53236321-rp-create", true, false, 14));
        Assert.True(validResult.Success);
        Assert.NotNull(validResult.Policy);
        Assert.Equal(889900, validResult.Policy!.ReturnPolicyId);
        Assert.Equal("Yalnızca İade Kabul Edilir (14 Gün)", validResult.Policy.Title);
    }

    [Fact]
    public async Task GetShippingProfilesAsync_ParsesDestinationsDeliveryDaysAndFreeShipping()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient
        {
            ShippingProfilesJson = """
            {
                "count": 1,
                "results": [
                    {
                        "shipping_profile_id": 1419822959155,
                        "title": "Among Us",
                        "origin_country_iso": "TR",
                        "min_processing_days": null,
                        "max_processing_days": null,
                        "processing_days_display_label": "3-5 business days",
                        "shipping_profile_destinations": [
                            {
                                "destination_country_iso": "US",
                                "destination_region": "none",
                                "primary_cost": { "amount": 0, "divisor": 100, "currency_code": "USD" },
                                "mail_class": "express",
                                "min_delivery_days": 3,
                                "max_delivery_days": 6
                            },
                            {
                                "destination_country_iso": null,
                                "destination_region": "eu",
                                "primary_cost": { "amount": 499, "divisor": 100, "currency_code": "USD" },
                                "mail_class": "standard",
                                "min_delivery_days": 4,
                                "max_delivery_days": 8
                            }
                        ]
                    }
                ]
            }
            """
        };
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetShippingProfilesAsync("53236321-destinations-test");

        Assert.Single(result);
        var profile = result[0];
        Assert.Equal(1419822959155, profile.ShippingProfileId);
        Assert.Equal("Among Us", profile.Title);
        Assert.Null(profile.MinProcessingDays);
        Assert.Null(profile.MaxProcessingDays);
        Assert.Equal("3-5 business days", profile.ProcessingDaysDisplay);
        Assert.Equal(3, profile.MinDeliveryDays);
        Assert.Equal(8, profile.MaxDeliveryDays);
        Assert.Equal("3-8 iş günü teslimat", profile.DeliveryDaysDisplay);
        Assert.True(profile.HasFreeShipping);
        Assert.Equal("TR", profile.OriginCountryIso);
        Assert.Equal("express, standard", profile.MailClass);
        Assert.Contains("US: 3-6 business days (Free Shipping)", profile.DestinationsSummary);
        Assert.Contains("EU: 4-8 business days", profile.DestinationsSummary);
        Assert.Equal("Ücretsiz", profile.PrimaryCostDisplay);
    }

    [Fact]
    public async Task GetReadinessStatesAsync_FormatsDurationFirstTitle()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var result = await service.GetReadinessStatesAsync("53236321-rs-format");

        Assert.Single(result);
        Assert.Equal("2-4 iş günü · Siparişe Özel", result[0].Title);
    }

    [Fact]
    public async Task CreateShippingProfileAsync_ValidatesAndCreatesProfile()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var invalidDays = await service.CreateShippingProfileAsync(new CreateEtsyShippingProfileCommand(
            "53236321-sp-create", "Test", "TR", null, 0m, 0m, null, "none", 10, 5));
        Assert.False(invalidDays.Success);

        var missingUsPostal = await service.CreateShippingProfileAsync(new CreateEtsyShippingProfileCommand(
            "53236321-sp-create", "US Profile", "US", null, 5m, 2m, "US", null, 2, 5));
        Assert.False(missingUsPostal.Success);

        var bothCountryAndRegion = await service.CreateShippingProfileAsync(new CreateEtsyShippingProfileCommand(
            "53236321-sp-create", "Conflict", "TR", null, 0m, 0m, "US", "eu", 3, 7));
        Assert.False(bothCountryAndRegion.Success);

        var created = await service.CreateShippingProfileAsync(new CreateEtsyShippingProfileCommand(
            "53236321-sp-create", "TR-US 3-7d Free", "TR", null, 0m, 0m, "US", null, 3, 7));
        Assert.True(created.Success);
        Assert.NotNull(created.Profile);
        Assert.Equal(99887766, created.Profile!.ShippingProfileId);
        Assert.Equal("3-7 iş günü teslimat", created.Profile.DeliveryDaysDisplay);
        Assert.True(created.Profile.HasFreeShipping);
        Assert.Equal("Ücretsiz", created.Profile.PrimaryCostDisplay);
    }

    [Fact]
    public async Task CreateReadinessStateAsync_ValidatesCreatesAndResolves409Conflict()
    {
        var fakeClient = new FakeEtsyLogisticsApiClient();
        var service = new EtsyLogisticsService(fakeClient);

        var invalidRange = await service.CreateReadinessStateAsync(new CreateEtsyReadinessStateCommand(
            "53236321-rs-create", "made_to_order", 6, 3, "days"));
        Assert.False(invalidRange.Success);

        var created = await service.CreateReadinessStateAsync(new CreateEtsyReadinessStateCommand(
            "53236321-rs-create", "made_to_order", 3, 5, "days"));
        Assert.True(created.Success);
        Assert.False(created.AlreadyExisted);
        Assert.NotNull(created.ReadinessState);
        Assert.Equal(776655, created.ReadinessState!.ReadinessStateId);
        Assert.Equal("3-5 iş günü · Siparişe Özel", created.ReadinessState.Title);

        // 409 Conflict -> mevcut mağaza tanımını (999: made_to_order 2-4 business_days) döndürmeli
        fakeClient.CreateReadinessStateResult = (false, 409, null, "Already exists");
        var conflictResolved = await service.CreateReadinessStateAsync(new CreateEtsyReadinessStateCommand(
            "53236321-rs-create", "made_to_order", 2, 4, "days"));
        Assert.True(conflictResolved.Success);
        Assert.True(conflictResolved.AlreadyExisted);
        Assert.NotNull(conflictResolved.ReadinessState);
        Assert.Equal(999, conflictResolved.ReadinessState!.ReadinessStateId);
    }
}
