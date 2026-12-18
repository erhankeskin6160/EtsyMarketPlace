namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetTaxonomyProperties;
using EtsyMarketPlace.Application.ListingOptimization;
using Xunit;

public sealed class FastListingPublishServiceAttributesTests
{
    private sealed class FakeEtsyListingApiClient : IEtsyListingApiClient
    {
        public CreateDraftListingRawRequest? LastDraftRequest { get; private set; }
        public List<(int Rank, string? AltText)> UploadedImages { get; } = [];
        public List<ListingAttributeInput> UpdatedAttributes { get; } = [];
        public long? FailAttributePropertyId { get; set; }
        public IReadOnlyList<EtsyTaxonomyPropertyDto> TaxonomyProperties { get; set; } = [];

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(
            string shopId,
            CreateDraftListingRawRequest rawRequest,
            CancellationToken cancellationToken = default)
        {
            LastDraftRequest = rawRequest;
            return Task.FromResult((998877L, "https://www.etsy.com/listing/998877"));
        }

        public Task<(bool Success, long ImageId)> UploadListingImageAsync(
            string shopId,
            long listingId,
            byte[] imageBytes,
            string fileName,
            int rank,
            CancellationToken cancellationToken = default) =>
            UploadListingImageWithAltTextAsync(shopId, listingId, imageBytes, fileName, rank, null, cancellationToken);

        public Task<(bool Success, long ImageId)> UploadListingImageWithAltTextAsync(
            string shopId,
            long listingId,
            byte[] imageBytes,
            string fileName,
            int rank,
            string? altText,
            CancellationToken cancellationToken = default)
        {
            UploadedImages.Add((rank, altText));
            return Task.FromResult((true, 1000L + rank));
        }

        public Task<IReadOnlyList<EtsyTaxonomyPropertyDto>> GetTaxonomyPropertiesAsync(
            long taxonomyId,
            string? shopId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaxonomyProperties);

        public Task<(bool Success, string? ErrorMessage)> UpdateListingPropertyAsync(
            string shopId,
            long listingId,
            ListingAttributeInput attribute,
            CancellationToken cancellationToken = default)
        {
            UpdatedAttributes.Add(attribute);
            if (FailAttributePropertyId.HasValue && attribute.PropertyId == FailAttributePropertyId.Value)
            {
                return Task.FromResult<(bool, string?)>((false, "HTTP 400: Invalid value_id"));
            }
            return Task.FromResult<(bool, string?)>((true, null));
        }

        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken ct = default) => Task.FromResult(true);
        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken ct = default) => Task.FromResult<(bool, string?, string?)>((true, null, "{}"));
        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken ct = default) => Task.FromResult<(bool, string?, int)>((true, null, 0));
        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken ct = default) => Task.FromResult(true);
        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken ct = default) => Task.FromResult<long?>(111L);
        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken ct = default) => Task.FromResult<long?>(222L);
        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken ct = default) => Task.FromResult("{}");
        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken ct = default) => Task.FromResult<string?>("{}");
        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken ct = default) => Task.FromResult<(bool, string, string?)>((true, "{}", null));
    }

    [Fact]
    public async Task PublishListingAsync_SendsPersonalizationAltTextAndAttributes()
    {
        var fakeApi = new FakeEtsyListingApiClient();
        using var http = new HttpClient();
        var service = new FastListingPublishService(fakeApi, http);

        var tinyPngBase64 = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        var longAltText = new string('A', 540);
        var longInstructions = new string('B', 300);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Astronaut LED Night Light 20cm Handcrafted Space Lamp",
            Description: "Warm ambient cosmic desk lamp.",
            Price: 49.90m,
            Quantity: 5,
            TaxonomyId: 1054,
            ShippingProfileId: 111,
            ReadinessStateId: 222,
            IsDigital: false,
            Tags: ["astronaut lamp"],
            Materials: ["PLA Plus"],
            State: "draft",
            Images: [
                new ListingImageInput(tinyPngBase64, null, 1, "Handcrafted 20cm astronaut LED night light glowing warmly on a modern desk"),
                new ListingImageInput(tinyPngBase64, null, 2, longAltText)
            ],
            IsPersonalizable: true,
            PersonalizationIsRequired: true,
            PersonalizationCharCountMax: 2000,
            PersonalizationInstructions: longInstructions,
            Attributes: [
                new ListingAttributeInput(200, [1], ["Black"]),
                new ListingAttributeInput(46803063641, [1234], ["Birthday"])
            ]
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.Equal(2, result.UploadedImages);
        Assert.Equal(2, result.AttributesUpdatedCount);
        Assert.Null(result.AttributesWarning);

        Assert.NotNull(fakeApi.LastDraftRequest);
        Assert.True(fakeApi.LastDraftRequest!.IsPersonalizable);
        Assert.True(fakeApi.LastDraftRequest.PersonalizationIsRequired);
        Assert.Equal(1024, fakeApi.LastDraftRequest.PersonalizationCharCountMax);
        Assert.Equal(256, fakeApi.LastDraftRequest.PersonalizationInstructions!.Length);

        Assert.Equal(2, fakeApi.UploadedImages.Count);
        Assert.Equal("Handcrafted 20cm astronaut LED night light glowing warmly on a modern desk", fakeApi.UploadedImages[0].AltText);
        Assert.Equal(500, fakeApi.UploadedImages[1].AltText!.Length);
        Assert.Equal(2, fakeApi.UpdatedAttributes.Count);
    }

    [Fact]
    public async Task PublishListingAsync_WhenOneAttributeFails_StillSucceedsWithWarning()
    {
        var fakeApi = new FakeEtsyListingApiClient { FailAttributePropertyId = 500 };
        using var http = new HttpClient();
        var service = new FastListingPublishService(fakeApi, http);

        var command = new FastListingPublishCommand(
            ShopId: "53236321",
            Title: "Minimalist Ceramic Mug",
            Description: "Handmade stoneware mug.",
            Price: 24.00m,
            Quantity: 3,
            TaxonomyId: 1054,
            ShippingProfileId: 111,
            ReadinessStateId: 222,
            IsDigital: false,
            Tags: ["ceramic mug"],
            Materials: ["Ceramic"],
            State: "draft",
            Attributes: [
                new ListingAttributeInput(200, [1], ["White"]),
                new ListingAttributeInput(500, [999], ["Invalid"])
            ]
        );

        var result = await service.PublishListingAsync(command);

        Assert.True(result.Success);
        Assert.Equal(1, result.AttributesUpdatedCount);
        Assert.NotNull(result.AttributesWarning);
        Assert.Contains("Property #500", result.AttributesWarning);
    }

    [Fact]
    public async Task GetTaxonomyPropertiesQueryHandler_FiltersSupportedAttributesWithPossibleValues()
    {
        var fakeApi = new FakeEtsyListingApiClient
        {
            TaxonomyProperties = [
                new EtsyTaxonomyPropertyDto(200, "primary_color", "Primary color", false, true, false, 1, [new EtsyTaxonomyPropertyOptionDto(1, "Black")]),
                new EtsyTaxonomyPropertyDto(300, "unsupported", "Unsupported", false, false, false, 1, [new EtsyTaxonomyPropertyOptionDto(2, "X")]),
                new EtsyTaxonomyPropertyDto(400, "empty_vals", "Empty Values", false, true, false, 1, [])
            ]
        };

        var handler = new GetTaxonomyPropertiesQueryHandler(fakeApi);
        var response = await handler.Handle(new GetTaxonomyPropertiesQuery(999123, "53236321"), CancellationToken.None);

        Assert.True(response.Success);
        var items = Assert.IsAssignableFrom<IReadOnlyList<EtsyTaxonomyPropertyDto>>(response.Data);
        Assert.Single(items);
        Assert.Equal(200, items[0].PropertyId);
    }
}
