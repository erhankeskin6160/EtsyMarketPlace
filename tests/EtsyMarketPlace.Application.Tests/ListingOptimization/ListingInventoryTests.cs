namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Listings.Inventory;
using EtsyMarketPlace.Application.ListingOptimization;
using Xunit;

public sealed class ListingInventoryTests
{
    [Fact]
    public void ParseInventoryJson_SingleSkuListing_ShouldMarkAsNonVariationAndPreserveReadinessState()
    {
        const string json = """
        {
          "products": [
            {
              "product_id": 9901,
              "sku": "SINGLE-SKU-1",
              "is_deleted": false,
              "property_values": [],
              "offerings": [
                {
                  "offering_id": 8801,
                  "quantity": 12,
                  "is_enabled": true,
                  "is_deleted": false,
                  "readiness_state_id": 1445566,
                  "price": { "amount": 2499, "divisor": 100, "currency_code": "USD" }
                }
              ]
            }
          ],
          "price_on_property": [],
          "quantity_on_property": [],
          "sku_on_property": []
        }
        """;

        var parsed = EtsyListingInventoryMapper.ParseInventoryJson(4645686072, "53236321", json);

        Assert.False(parsed.IsVariationListing);
        Assert.Equal("USD", parsed.CurrencyCode);
        Assert.Equal(24.99m, parsed.BasePrice);
        Assert.Equal(12, parsed.TotalQuantity);
        Assert.Equal(1445566L, parsed.DefaultReadinessStateId);
        Assert.Empty(parsed.VariationGroups);
        Assert.Single(parsed.Products);
        Assert.Equal("SINGLE-SKU-1", parsed.Products[0].Sku);
        Assert.Equal(1445566L, parsed.Products[0].ReadinessStateId);
    }

    [Fact]
    public void BuildInventoryPayload_SingleVariation_PriceVaries_ShouldSetPriceOnPropertyAndUniformQuantity()
    {
        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups:
            [
                new UpdateListingInventoryGroupInput(null, "Color", null, ["Matte Black", "Olive Green / Orange"])
            ],
            PriceVariesByVariation: true,
            QuantityVariesByVariation: false,
            SkuVariesByVariation: false,
            BasePrice: 29.99m,
            BaseQuantity: 10,
            BaseSku: "BASE-SKU",
            DefaultReadinessStateId: 777001,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products:
            [
                new UpdateListingInventoryProductInput("Matte Black", 29.99m, 3, true, "SKU-1"),
                new UpdateListingInventoryProductInput("Olive Green / Orange", 34.50m, 8, true, "SKU-2")
            ]);

        var (ok, err, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.True(ok, err);
        Assert.NotNull(payload);
        Assert.Equal(2, payload!.Products.Count);
        Assert.Equal(new long[] { 513 }, payload.PriceOnProperty);
        Assert.Empty(payload.QuantityOnProperty);
        Assert.Empty(payload.SkuOnProperty);

        Assert.Equal(29.99, payload.Products[0].Offerings[0].Price);
        Assert.Equal(34.50, payload.Products[1].Offerings[0].Price);
        // QuantityVaries = false => uniform BaseQuantity across all products
        Assert.All(payload.Products, p => Assert.Equal(10, p.Offerings[0].Quantity));
        // SkuVaries = false => uniform BaseSku across all products
        Assert.All(payload.Products, p => Assert.Equal("BASE-SKU", p.Sku));
        Assert.All(payload.Products, p => Assert.Equal(777001L, p.Offerings[0].ReadinessStateId));
    }

    [Fact]
    public void BuildInventoryPayload_TwoVariationsColorXEdition_ShouldProduceCompleteCartesianMatrixAndPreserveStandardPropertyId()
    {
        var existing = new ListingInventoryResponseDto(
            ListingId: 4645686072,
            ShopId: "53236321",
            IsVariationListing: true,
            CurrencyCode: "USD",
            BasePrice: 35m,
            TotalQuantity: 20,
            ActiveProductCount: 2,
            TotalProductCount: 2,
            DefaultReadinessStateId: 900123,
            PriceOnProperty: [200],
            QuantityOnProperty: [],
            SkuOnProperty: [],
            VariationGroups:
            [
                new ListingInventoryVariationGroupDto(200, "Primary color", null, null, [
                    new ListingInventoryValueOptionDto(1, "Matte Black")
                ])
            ],
            Products: []);

        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups:
            [
                new UpdateListingInventoryGroupInput(200, "Color", null, ["Matte Black", "Olive Green / Orange"]),
                new UpdateListingInventoryGroupInput(null, "Edition", null, ["Standard (Base + Exp)", "With Solo Tray"])
            ],
            PriceVariesByVariation: true,
            QuantityVariesByVariation: true,
            SkuVariesByVariation: true,
            BasePrice: 35.00m,
            BaseQuantity: 5,
            BaseSku: null,
            DefaultReadinessStateId: null,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products:
            [
                new UpdateListingInventoryProductInput("Matte Black / Standard (Base + Exp)", 35.00m, 5, true, "MB-STD"),
                new UpdateListingInventoryProductInput("Matte Black / With Solo Tray", 42.00m, 4, true, "MB-SOLO"),
                new UpdateListingInventoryProductInput("Olive Green / Orange / Standard (Base + Exp)", 36.00m, 3, true, "OG-STD"),
                new UpdateListingInventoryProductInput("Olive Green / Orange / With Solo Tray", 43.00m, 0, false, "OG-SOLO")
            ]);

        var (ok, err, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(req, existing);

        Assert.True(ok, err);
        Assert.NotNull(payload);
        Assert.Equal(4, payload!.Products.Count);
        Assert.Equal(new long[] { 200, 514 }, payload.PriceOnProperty);
        Assert.Equal(new long[] { 200, 514 }, payload.QuantityOnProperty);
        Assert.Equal(new long[] { 200, 514 }, payload.SkuOnProperty);

        // Standard property 200 preserves value_id 1 for "Matte Black"
        var firstProp = payload.Products[0].PropertyValues[0];
        Assert.Equal(200L, firstProp.PropertyId);
        Assert.Equal(new long[] { 1L }, firstProp.ValueIds);

        // Custom property 514 uses property_name "Edition" and empty value_ids
        var secondProp = payload.Products[0].PropertyValues[1];
        Assert.Equal(514L, secondProp.PropertyId);
        Assert.Equal("Edition", secondProp.PropertyName);
        Assert.Empty(secondProp.ValueIds);

        // Disabled row keeps is_enabled = false and quantity = 0
        var lastOffering = payload.Products[3].Offerings[0];
        Assert.False(lastOffering.IsEnabled);
        Assert.Equal(0, lastOffering.Quantity);
        Assert.Equal(900123L, lastOffering.ReadinessStateId);
    }

    [Fact]
    public void BuildInventoryPayload_PriceDoesNotVary_ShouldClearPriceOnPropertyAndNormalizeUniformPrice()
    {
        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups: [new UpdateListingInventoryGroupInput(null, "Color", null, ["Black", "White"])],
            PriceVariesByVariation: false,
            QuantityVariesByVariation: false,
            SkuVariesByVariation: false,
            BasePrice: 19.95m,
            BaseQuantity: 7,
            BaseSku: "",
            DefaultReadinessStateId: 555,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products:
            [
                new UpdateListingInventoryProductInput("Black", 19.95m, 2, true),
                new UpdateListingInventoryProductInput("White", 25.00m, 9, true)
            ]);

        var (ok, err, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.True(ok, err);
        Assert.Empty(payload!.PriceOnProperty);
        Assert.All(payload.Products, p => Assert.Equal(19.95, p.Offerings[0].Price));
    }

    [Fact]
    public void BuildInventoryPayload_LargeTwoVariationMatrix19x19_ShouldSucceedWith361Combinations()
    {
        var colors1 = Enumerable.Range(1, 19).Select(i => $"Primary {i}").ToList();
        var colors2 = Enumerable.Range(1, 19).Select(i => $"Accent {i}").ToList();

        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups:
            [
                new UpdateListingInventoryGroupInput(513, "Primary Color", null, colors1),
                new UpdateListingInventoryGroupInput(514, "Accent Color", null, colors2)
            ],
            PriceVariesByVariation: false,
            QuantityVariesByVariation: false,
            SkuVariesByVariation: false,
            BasePrice: 44.95m,
            BaseQuantity: 15,
            BaseSku: null,
            DefaultReadinessStateId: 1445566,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products: []);

        var (ok, err, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.True(ok, err);
        Assert.NotNull(payload);
        Assert.Equal(361, payload!.Products.Count);
        Assert.All(payload.Products, p => Assert.Equal(44.95, p.Offerings[0].Price));
    }

    [Fact]
    public void BuildInventoryPayload_GroupExceeding70Values_ShouldFailValidation()
    {
        var tooMany = Enumerable.Range(1, 71).Select(i => $"Opt {i}").ToList();
        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups: [new UpdateListingInventoryGroupInput(513, "Color", null, tooMany)],
            PriceVariesByVariation: false,
            QuantityVariesByVariation: false,
            SkuVariesByVariation: false,
            BasePrice: 20m,
            BaseQuantity: 5,
            BaseSku: null,
            DefaultReadinessStateId: 100,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products: []);

        var (ok, err, _) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.False(ok);
        Assert.Contains("70", err!);
    }

    [Fact]
    public void BuildInventoryPayload_MoreThanTwoGroups_ShouldFailValidation()
    {
        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups:
            [
                new UpdateListingInventoryGroupInput(null, "Color", null, ["Red"]),
                new UpdateListingInventoryGroupInput(null, "Size", null, ["M"]),
                new UpdateListingInventoryGroupInput(null, "Edition", null, ["Pro"])
            ],
            PriceVariesByVariation: false,
            QuantityVariesByVariation: false,
            SkuVariesByVariation: false,
            BasePrice: 20m,
            BaseQuantity: 5,
            BaseSku: null,
            DefaultReadinessStateId: null,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products: []);

        var (ok, err, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.False(ok);
        Assert.Null(payload);
        Assert.Contains("2", err);
    }

    [Fact]
    public void BuildInventoryPayload_AllRowsDisabled_ShouldFailValidation()
    {
        var req = new UpdateListingInventoryRequestDto(
            ShopId: "53236321",
            EnableVariations: true,
            Groups: [new UpdateListingInventoryGroupInput(null, "Color", null, ["Black", "White"])],
            PriceVariesByVariation: true,
            QuantityVariesByVariation: true,
            SkuVariesByVariation: false,
            BasePrice: 20m,
            BaseQuantity: 5,
            BaseSku: null,
            DefaultReadinessStateId: 100,
            PriceOnPropertyIds: null,
            QuantityOnPropertyIds: null,
            SkuOnPropertyIds: null,
            Products:
            [
                new UpdateListingInventoryProductInput("Black", 20m, 0, false),
                new UpdateListingInventoryProductInput("White", 20m, 0, false)
            ]);

        var (ok, err, _) = EtsyListingInventoryMapper.BuildInventoryPayload(req, null);

        Assert.False(ok);
        Assert.Contains("aktif", err!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateListingInventoryCommandHandler_Success_ShouldPutAndVerifyWithFollowUpGet()
    {
        const string initialJson = """
        {
          "products": [
            {
              "product_id": 1,
              "sku": "",
              "property_values": [],
              "offerings": [{ "offering_id": 10, "quantity": 5, "is_enabled": true, "readiness_state_id": 444, "price": { "amount": 2500, "divisor": 100, "currency_code": "USD" } }]
            }
          ],
          "price_on_property": [],
          "quantity_on_property": [],
          "sku_on_property": []
        }
        """;

        const string updatedJson = """
        {
          "products": [
            {
              "product_id": 2,
              "sku": "BLK",
              "property_values": [{ "property_id": 513, "property_name": "Color", "value_ids": [101], "values": ["Matte Black"] }],
              "offerings": [{ "offering_id": 20, "quantity": 8, "is_enabled": true, "readiness_state_id": 444, "price": { "amount": 2999, "divisor": 100, "currency_code": "USD" } }]
            }
          ],
          "price_on_property": [513],
          "quantity_on_property": [513],
          "sku_on_property": [513]
        }
        """;

        var fakeClient = new FakeInventoryApiClient(initialJson, updatedJson);
        var handler = new UpdateListingInventoryCommandHandler(fakeClient);

        var cmd = new UpdateListingInventoryCommand
        {
            ShopId = "53236321",
            ListingId = 4645686072,
            Request = new UpdateListingInventoryRequestDto(
                ShopId: "53236321",
                EnableVariations: true,
                Groups: [new UpdateListingInventoryGroupInput(null, "Color", null, ["Matte Black"])],
                PriceVariesByVariation: true,
                QuantityVariesByVariation: true,
                SkuVariesByVariation: true,
                BasePrice: 29.99m,
                BaseQuantity: 8,
                BaseSku: "BLK",
                DefaultReadinessStateId: null,
                PriceOnPropertyIds: null,
                QuantityOnPropertyIds: null,
                SkuOnPropertyIds: null,
                Products: [new UpdateListingInventoryProductInput("Matte Black", 29.99m, 8, true, "BLK")])
        };

        var response = await handler.Handle(cmd, CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal(2, fakeClient.GetCallCount); // 1 pre-PUT GET + 1 verification GET
        Assert.Equal(1, fakeClient.PutCallCount);
        Assert.Equal(444L, fakeClient.LastPutPayload!.Products[0].Offerings[0].ReadinessStateId);

        var data = Assert.IsType<UpdateListingInventoryResponseDto>(response.Data);
        Assert.True(data.VerifiedWithGet);
        Assert.True(data.Inventory.IsVariationListing);
        Assert.Single(data.Inventory.Products);
        Assert.Equal(29.99m, data.Inventory.Products[0].Price);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task UpdateListingInventoryCommandHandler_EtsyError_ShouldPropagateStatusAndReadableMessage(HttpStatusCode errorStatus)
    {
        var fakeClient = new FakeInventoryApiClient("{\"products\":[]}", "{\"products\":[]}")
        {
            PutResultOverride = (false, errorStatus, null, "{\"error\":\"price_on_property mismatch for product 1\"}")
        };

        var handler = new UpdateListingInventoryCommandHandler(fakeClient);
        var cmd = new UpdateListingInventoryCommand
        {
            ShopId = "53236321",
            ListingId = 4645686072,
            Request = new UpdateListingInventoryRequestDto(
                ShopId: "53236321",
                EnableVariations: true,
                Groups: [new UpdateListingInventoryGroupInput(null, "Color", null, ["Black"])],
                PriceVariesByVariation: true,
                QuantityVariesByVariation: false,
                SkuVariesByVariation: false,
                BasePrice: 25m,
                BaseQuantity: 5,
                BaseSku: null,
                DefaultReadinessStateId: 123,
                PriceOnPropertyIds: null,
                QuantityOnPropertyIds: null,
                SkuOnPropertyIds: null,
                Products: [new UpdateListingInventoryProductInput("Black", 25m, 5, true)])
        };

        var response = await handler.Handle(cmd, CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal((int)errorStatus, response.StatusCode);
        Assert.Contains("price_on_property mismatch for product 1", response.Message);
    }

    private sealed class FakeInventoryApiClient : IEtsyListingApiClient
    {
        private readonly string _initialGetJson;
        private readonly string _postPutGetJson;
        public int GetCallCount { get; private set; }
        public int PutCallCount { get; private set; }
        public EtsyInventoryPayload? LastPutPayload { get; private set; }
        public (bool Success, HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)? PutResultOverride { get; set; }

        public FakeInventoryApiClient(string initialGetJson, string postPutGetJson)
        {
            _initialGetJson = initialGetJson;
            _postPutGetJson = postPutGetJson;
        }

        public Task<(bool Success, HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> GetListingInventoryAsync(
            string shopId, long listingId, CancellationToken cancellationToken = default)
        {
            GetCallCount++;
            var json = PutCallCount > 0 ? _postPutGetJson : _initialGetJson;
            return Task.FromResult<(bool, HttpStatusCode, string?, string?)>((true, HttpStatusCode.OK, json, null));
        }

        public Task<(bool Success, HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> UpdateListingInventoryWithStatusAsync(
            string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken cancellationToken = default)
        {
            PutCallCount++;
            LastPutPayload = payload;
            if (PutResultOverride.HasValue)
            {
                return Task.FromResult(PutResultOverride.Value);
            }
            return Task.FromResult<(bool, HttpStatusCode, string?, string?)>((true, HttpStatusCode.OK, _postPutGetJson, null));
        }

        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(
            string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, string?, string?)>((true, null, _postPutGetJson));

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(string shopId, CreateDraftListingRawRequest rawRequest, CancellationToken cancellationToken = default) => Task.FromResult((1L, ""));
        public Task<(bool Success, long ImageId)> UploadListingImageAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, CancellationToken cancellationToken = default) => Task.FromResult((true, 1L));
        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string?, int)>((true, null, 0));
        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>("{}");
        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string, string?)>((true, "{}", null));
    }
}
