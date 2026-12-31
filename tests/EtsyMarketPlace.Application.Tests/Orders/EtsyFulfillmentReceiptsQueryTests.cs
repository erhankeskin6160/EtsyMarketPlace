namespace EtsyMarketPlace.Application.Tests.Orders;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Infrastructure.Shipping;
using Xunit;

public sealed class EtsyFulfillmentReceiptsQueryTests
{
    [Fact]
    public void BuildFulfillmentReceiptsUrl_WhenWasShippedFalse_RequestsPaidUnshippedUncanceledReceipts()
    {
        var url = EtsyLogisticsApiClient.BuildFulfillmentReceiptsUrl(
            shopId: "53236321",
            pageSize: 100,
            offset: 0,
            minCreated: 1700000000,
            wasShipped: false);

        Assert.Contains("https://api.etsy.com/v3/application/shops/53236321/receipts?", url);
        Assert.Contains("was_paid=true", url);
        Assert.Contains("was_shipped=false", url);
        Assert.Contains("was_canceled=false", url);
    }

    [Fact]
    public void BuildFulfillmentReceiptsUrl_WhenWasShippedTrue_RequestsShippedUncanceledReceipts()
    {
        var url = EtsyLogisticsApiClient.BuildFulfillmentReceiptsUrl(
            shopId: "53236321",
            pageSize: 100,
            offset: 0,
            minCreated: 1700000000,
            wasShipped: true);

        Assert.Contains("was_shipped=true", url);
        Assert.Contains("was_canceled=false", url);
        Assert.DoesNotContain("was_shipped=false", url);
    }

    [Fact]
    public void BuildFulfillmentReceiptsUrl_WhenWasShippedNull_ExcludesCanceledReceipts()
    {
        var url = EtsyLogisticsApiClient.BuildFulfillmentReceiptsUrl(
            shopId: "53236321",
            pageSize: 100,
            offset: 0,
            minCreated: 1700000000,
            wasShipped: null);

        Assert.Contains("was_canceled=false", url);
        Assert.DoesNotContain("was_shipped=", url);
    }

    public class StubLogisticsClientProxy : DispatchProxy
    {
        public IReadOnlyList<EtsyFulfillmentReceipt> Receipts { get; set; } = Array.Empty<EtsyFulfillmentReceipt>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IEtsyLogisticsApiClient.GetFulfillmentReceiptsAsync))
            {
                return Task.FromResult(Receipts);
            }

            throw new NotImplementedException(targetMethod?.Name);
        }
    }

    public class StubListingApiClientProxy : DispatchProxy
    {
        public Dictionary<long, string> ImagesByListingId { get; set; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IEtsyListingApiClient.GetListingImagesRawJsonAsync) && args is { Length: >= 1 } && args[0] is long lid)
            {
                ImagesByListingId.TryGetValue(lid, out var json);
                return Task.FromResult<string?>(json);
            }

            throw new NotImplementedException(targetMethod?.Name);
        }
    }

    private sealed class InMemoryThumbCache : IListingThumbnailCacheRepository
    {
        private readonly Dictionary<long, string> _store = new();
        public int UpsertCalls { get; private set; }

        public void Seed(long listingId, string url) => _store[listingId] = url;

        public Task<IReadOnlyDictionary<long, string>> GetByListingIdsAsync(IEnumerable<long> listingIds, CancellationToken cancellationToken = default)
        {
            var result = new Dictionary<long, string>();
            foreach (var id in listingIds)
            {
                if (_store.TryGetValue(id, out var url)) result[id] = url;
            }
            return Task.FromResult<IReadOnlyDictionary<long, string>>(result);
        }

        public Task UpsertBatchAsync(IReadOnlyDictionary<long, string> listingImages, CancellationToken cancellationToken = default)
        {
            UpsertCalls++;
            foreach (var kv in listingImages) _store[kv.Key] = kv.Value;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task GetFulfillmentQueueAsync_PopulatesThumbnailsFromCacheAndLiveEtsyImages()
    {
        var logistics = DispatchProxy.Create<IEtsyLogisticsApiClient, StubLogisticsClientProxy>();
        ((StubLogisticsClientProxy)(object)logistics).Receipts =
        [
            new EtsyFulfillmentReceipt(
                ReceiptId: 4290487311,
                BuyerName: "Jane Doe",
                BuyerEmail: "jane@example.com",
                Phone: "",
                StreetAddress: "123 Main St",
                SecondAddress: "",
                City: "Austin",
                State: "TX",
                PostalCode: "78701",
                CountryCode: "US",
                CountryName: "United States",
                IossNumber: "",
                TotalPrice: 45m,
                Currency: "USD",
                CreatedAt: DateTimeOffset.UtcNow.AddHours(-3),
                WasShipped: false,
                TrackingCodes: [],
                Lines:
                [
                    new EtsyFulfillmentLine(1001, "Cached 3D Lamp", 1, 25m, 1),
                    new EtsyFulfillmentLine(1002, "Live Fetched Planter", 1, 20m, 2)
                ])
        ];

        var listingApi = DispatchProxy.Create<IEtsyListingApiClient, StubListingApiClientProxy>();
        ((StubListingApiClientProxy)(object)listingApi).ImagesByListingId[1002] =
            """{"results":[{"rank":2,"url_170x135":"https://i.etsystatic.com/rank2.jpg"},{"rank":1,"url_170x135":"https://i.etsystatic.com/rank1.jpg"}]}""";

        var cache = new InMemoryThumbCache();
        cache.Seed(1001, "https://i.etsystatic.com/cached-1001.jpg");

        var service = new EtsyOrderFulfillmentService(
            logistics,
            listingApiClient: listingApi,
            thumbnailCache: cache);

        var queue = await service.GetFulfillmentQueueAsync("53236321", 180, wasShipped: false);

        var order = Assert.Single(queue);
        Assert.Equal("unfulfilled", order.Status);
        Assert.Equal("https://i.etsystatic.com/cached-1001.jpg", order.Items[0].ImageUrl);
        Assert.Equal("https://i.etsystatic.com/rank1.jpg", order.Items[1].ImageUrl);
        Assert.Equal(1, cache.UpsertCalls);
    }
}
