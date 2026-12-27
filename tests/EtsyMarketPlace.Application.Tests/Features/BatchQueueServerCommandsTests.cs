namespace EtsyMarketPlace.Application.Tests.Features;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Application.Features.BatchQueue.Commands.RunBatchQueue;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using Xunit;

public sealed class BatchQueueServerCommandsTests
{
    private sealed class TenantInMemoryBatchRepo : IBatchQueueRepository
    {
        private long _nextId = 1;
        private readonly List<(string ShopId, BatchQueueItem Item)> _store = [];

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<BatchQueueItem>> EnqueueBatchAsync(IReadOnlyList<SaveBatchQueueItem> items, CancellationToken cancellationToken = default) =>
            EnqueueBatchForShopAsync("default", items, null, cancellationToken);

        public Task<IReadOnlyList<BatchQueueItem>> EnqueueBatchForShopAsync(string shopId, IReadOnlyList<SaveBatchQueueItem> items, string? ownerUserId = null, CancellationToken cancellationToken = default)
        {
            var added = new List<BatchQueueItem>();
            foreach (var i in items)
            {
                var item = new BatchQueueItem(
                    _nextId++,
                    DateTimeOffset.UtcNow,
                    i.ListingId,
                    i.OriginalTitle,
                    i.OriginalDescription,
                    i.OriginalTags,
                    i.TargetKeyword,
                    i.Category,
                    BatchQueueItemStatus.Pending,
                    0,
                    string.Empty,
                    string.Empty,
                    [],
                    [],
                    [],
                    [],
                    null,
                    null);
                _store.Add((shopId, item));
                added.Add(item);
            }
            return Task.FromResult<IReadOnlyList<BatchQueueItem>>(added);
        }

        public Task<BatchQueueItem?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.FirstOrDefault(x => x.Item.Id == id).Item);

        public Task<BatchQueueItem?> GetByIdForShopAsync(string shopId, long id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.FirstOrDefault(x => x.ShopId == shopId && x.Item.Id == id).Item);

        public Task<IReadOnlyList<BatchQueueItem>> GetPendingAsync(int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchQueueItem>>(_store.Where(x => x.Item.Status == BatchQueueItemStatus.Pending).Select(x => x.Item).Take(limit).ToList());

        public Task<IReadOnlyList<BatchQueueItem>> GetPendingForShopAsync(string shopId, int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchQueueItem>>(_store.Where(x => x.ShopId == shopId && x.Item.Status == BatchQueueItemStatus.Pending).Select(x => x.Item).Take(limit).ToList());

        public Task<IReadOnlyList<BatchQueueItem>> GetAllAsync(int limit = 500, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchQueueItem>>(_store.Select(x => x.Item).Take(limit).ToList());

        public Task<IReadOnlyList<BatchQueueItem>> GetAllForShopAsync(string shopId, int limit = 500, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchQueueItem>>(_store.Where(x => x.ShopId == shopId).Select(x => x.Item).Take(limit).ToList());

        public Task<BatchQueueItem?> UpdateItemAsync(BatchQueueItem item, CancellationToken cancellationToken = default)
        {
            var idx = _store.FindIndex(x => x.Item.Id == item.Id);
            if (idx < 0) return Task.FromResult<BatchQueueItem?>(null);
            _store[idx] = (_store[idx].ShopId, item);
            return Task.FromResult<BatchQueueItem?>(item);
        }

        public Task<BatchQueueItem?> UpdateItemForShopAsync(string shopId, BatchQueueItem item, CancellationToken cancellationToken = default)
        {
            var idx = _store.FindIndex(x => x.ShopId == shopId && x.Item.Id == item.Id);
            if (idx < 0) return Task.FromResult<BatchQueueItem?>(null);
            _store[idx] = (shopId, item);
            return Task.FromResult<BatchQueueItem?>(item);
        }

        public Task UpdateAbTestStatusAsync(long itemId, long experimentId, string abTestStatus, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> ClearCompletedAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ClearAllAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class FakeEtsyListingService : IEtsyListingService
    {
        public List<(string ShopId, string ListingId, UpdateListingRequestDto Dto)> Calls { get; } = [];

        public Task<IReadOnlyList<ShopListingItemDto>> GetShopListingsAsync(string shopId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ShopListingItemDto>>([]);

        public Task<ListingUpdateResultDto> UpdateListingAsync(string shopId, string listingId, UpdateListingRequestDto request, CancellationToken cancellationToken = default)
        {
            Calls.Add((shopId, listingId, request));
            return Task.FromResult(new ListingUpdateResultDto(true, listingId, "Updated"));
        }

        public Task<ListingUpdateResultDto> UpdateListingStateAsync(string shopId, long listingId, string state, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ListingUpdateResultDto(true, listingId.ToString(), "OK"));

        public Task<IReadOnlyList<EtsyMarketPlace.Application.EtsyIntegration.SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyMarketPlace.Application.EtsyIntegration.SavedListingAuditRecord>>([]);
    }

    [Fact]
    public async Task RunBatchQueueAndSync_ProcessesOnlyTenantItemsAndSyncsSafeItemToEtsy()
    {
        var repo = new TenantInMemoryBatchRepo();
        await repo.EnqueueBatchForShopAsync("shop-A",
        [
            new SaveBatchQueueItem("1001", "Minimalist Modular Desk Organizer", "Solid handcrafted organizer.", ["desk organizer"], "desk organizer", "Home")
        ]);
        await repo.EnqueueBatchForShopAsync("shop-B",
        [
            new SaveBatchQueueItem("2002", "Other Shop Secret Product", "Belongs to shop B.", ["secret"], "secret", "Home")
        ]);

        var optService = new ListingOptimizationService();
        var gate = new PreFlightListingGateService();
        var runHandler = new RunBatchQueueCommandHandler(repo, optService, gate);

        var runRes = await runHandler.Handle(new RunBatchQueueCommand { ShopId = "shop-A", MaxItems = 10 }, CancellationToken.None);
        Assert.True(runRes.Success);

        var shopAItem = await repo.GetByIdForShopAsync("shop-A", 1);
        var shopBItem = await repo.GetByIdForShopAsync("shop-B", 2);
        Assert.NotNull(shopAItem);
        Assert.NotEqual(BatchQueueItemStatus.Pending, shopAItem!.Status);
        Assert.NotEmpty(shopAItem.OptimizedTitle);
        Assert.Equal(BatchQueueItemStatus.Pending, shopBItem!.Status);

        var listingService = new FakeEtsyListingService();
        var syncHandler = new SyncBatchItemToEtsyCommandHandler(repo, listingService, gate);

        // Cross-tenant sync attempt must fail with NotFound
        var crossTenant = await syncHandler.Handle(new SyncBatchItemToEtsyCommand { ShopId = "shop-A", Id = 2 }, CancellationToken.None);
        Assert.False(crossTenant.Success);
        Assert.Equal((int)HttpStatusCode.NotFound, crossTenant.StatusCode);

        // Authorized sync pushes to Etsy
        var syncRes = await syncHandler.Handle(new SyncBatchItemToEtsyCommand { ShopId = "shop-A", Id = 1 }, CancellationToken.None);
        Assert.True(syncRes.Success);
        Assert.Single(listingService.Calls);
        Assert.Equal("1001", listingService.Calls[0].ListingId);
    }
}
