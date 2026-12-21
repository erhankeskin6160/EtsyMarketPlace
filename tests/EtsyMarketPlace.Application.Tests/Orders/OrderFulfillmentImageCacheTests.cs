namespace EtsyMarketPlace.Application.Tests.Orders;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Orders;
using Xunit;

public sealed class OrderFulfillmentImageCacheTests
{
    private static EtsyFulfillmentReceipt BuildReceipt(long receiptId, long listingId, string title, string country = "US") =>
        new(
            ReceiptId: receiptId,
            BuyerName: "Patrick Leifeld",
            BuyerEmail: "buyer@example.com",
            Phone: "",
            StreetAddress: "123 Main St",
            SecondAddress: "",
            City: "Austin",
            State: "TX",
            PostalCode: "78701",
            CountryCode: country,
            CountryName: "United States",
            IossNumber: "",
            TotalPrice: 44.95m,
            Currency: "USD",
            CreatedAt: DateTimeOffset.UtcNow,
            WasShipped: false,
            TrackingCodes: [],
            Lines: [new EtsyFulfillmentLine(listingId, title, 1, 44.95m)]);

    [Fact]
    public async Task GetFulfillmentQueueAsync_CacheMiss_ShouldFetchFromEtsyAndSaveToDb()
    {
        var receipts = new List<EtsyFulfillmentReceipt>
        {
            BuildReceipt(4290487311, 4644707103, "Dart Case")
        };

        var fakeLogistics = new FakeLogisticsClient(receipts);
        var fakeListingApi = new FakeListingApiClient
        {
            ImagesByListing =
            {
                [4644707103] = """
                {
                  "results": [
                    { "rank": 2, "url_170x135": "https://img/rank2.jpg" },
                    { "rank": 1, "url_170x135": "https://img/rank1.jpg" }
                  ]
                }
                """
            }
        };
        var fakeCache = new InMemoryThumbnailCache();

        var service = new EtsyOrderFulfillmentService(
            fakeLogistics,
            listingApiClient: fakeListingApi,
            thumbnailCache: fakeCache);

        var queue = await service.GetFulfillmentQueueAsync("53236321");

        Assert.Single(queue);
        Assert.Equal("https://img/rank1.jpg", queue[0].Items[0].ImageUrl);
        Assert.Equal(1, fakeListingApi.ImageCalls);
        Assert.Equal("https://img/rank1.jpg", fakeCache.Store[4644707103]);
    }

    [Fact]
    public async Task GetFulfillmentQueueAsync_CacheHit_ShouldServeFromDbWithoutCallingEtsy()
    {
        var receipts = new List<EtsyFulfillmentReceipt>
        {
            BuildReceipt(4285896066, 4645686072, "Board Game Insert", "DE")
        };

        var fakeLogistics = new FakeLogisticsClient(receipts);
        var fakeListingApi = new FakeListingApiClient();
        var fakeCache = new InMemoryThumbnailCache
        {
            Store = { [4645686072] = "https://cached/insert.jpg" }
        };

        var service = new EtsyOrderFulfillmentService(
            fakeLogistics,
            listingApiClient: fakeListingApi,
            thumbnailCache: fakeCache);

        var queue = await service.GetFulfillmentQueueAsync("53236321");

        Assert.Single(queue);
        Assert.Equal("https://cached/insert.jpg", queue[0].Items[0].ImageUrl);
        Assert.Equal(0, fakeListingApi.ImageCalls);
    }

    private sealed class InMemoryThumbnailCache : IListingThumbnailCacheRepository
    {
        public Dictionary<long, string> Store { get; } = new();

        public Task<IReadOnlyDictionary<long, string>> GetByListingIdsAsync(IEnumerable<long> listingIds, CancellationToken cancellationToken = default)
        {
            var dict = new Dictionary<long, string>();
            foreach (var id in listingIds)
            {
                if (Store.TryGetValue(id, out var url)) dict[id] = url;
            }
            return Task.FromResult<IReadOnlyDictionary<long, string>>(dict);
        }

        public Task UpsertBatchAsync(IReadOnlyDictionary<long, string> listingImages, CancellationToken cancellationToken = default)
        {
            foreach (var kv in listingImages) Store[kv.Key] = kv.Value;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLogisticsClient(List<EtsyFulfillmentReceipt> receipts) : IEtsyLogisticsApiClient
    {
        public Task<IReadOnlyList<EtsyFulfillmentReceipt>> GetFulfillmentReceiptsAsync(string shopId, int lookbackDays = 45, bool? wasShipped = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyFulfillmentReceipt>>(receipts);

        public Task<EtsyFulfillmentReceipt?> GetFulfillmentReceiptByIdAsync(string shopId, long receiptId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EtsyFulfillmentReceipt?>(receipts.Find(r => r.ReceiptId == receiptId));

        public Task<string> GetRawShippingProfilesJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<string?> GetRawReadinessDefinitionsJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>("{}");
        public Task<string?> GetRawActiveListingsJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>("{}");
        public Task<string> GetRawSellerTaxonomyNodesJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<bool> SubmitTrackingAsync(string shopId, long receiptId, string trackingCode, string carrierName, bool sendBcc = false, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class FakeListingApiClient : IEtsyListingApiClient
    {
        public int ImageCalls { get; private set; }
        public Dictionary<long, string> ImagesByListing { get; } = new();

        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken cancellationToken = default)
        {
            ImageCalls++;
            return Task.FromResult<string?>(ImagesByListing.TryGetValue(listingId, out var json) ? json : "{}");
        }

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(string shopId, CreateDraftListingRawRequest rawRequest, CancellationToken cancellationToken = default) => Task.FromResult((1L, ""));
        public Task<(bool Success, long ImageId)> UploadListingImageAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, CancellationToken cancellationToken = default) => Task.FromResult((true, 1L));
        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string?, string?)>((true, null, "{}"));
        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string?, int)>((true, null, 0));
        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(1);
        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken cancellationToken = default) => Task.FromResult<(bool, string, string?)>((true, "{}", null));
    }
}
