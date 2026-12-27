namespace EtsyMarketPlace.Application.BatchQueue;

public interface IBatchQueueRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchQueueItem>> EnqueueBatchAsync(
        IReadOnlyList<SaveBatchQueueItem> items,
        CancellationToken cancellationToken = default);

    Task<BatchQueueItem?> GetByIdAsync(
        long id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchQueueItem>> GetPendingAsync(
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchQueueItem>> GetAllAsync(
        int limit = 500,
        CancellationToken cancellationToken = default);

    Task<BatchQueueItem?> UpdateItemAsync(
        BatchQueueItem item,
        CancellationToken cancellationToken = default);

    Task UpdateAbTestStatusAsync(
        long itemId,
        long experimentId,
        string abTestStatus,
        CancellationToken cancellationToken = default);

    Task<int> ClearCompletedAsync(CancellationToken cancellationToken = default);

    Task<int> ClearAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BatchQueueItem>> EnqueueBatchForShopAsync(
        string shopId,
        IReadOnlyList<SaveBatchQueueItem> items,
        string? ownerUserId = null,
        CancellationToken cancellationToken = default) =>
        EnqueueBatchAsync(items, cancellationToken);

    Task<BatchQueueItem?> GetByIdForShopAsync(
        string shopId,
        long id,
        CancellationToken cancellationToken = default) =>
        GetByIdAsync(id, cancellationToken);

    Task<IReadOnlyList<BatchQueueItem>> GetPendingForShopAsync(
        string shopId,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        GetPendingAsync(limit, cancellationToken);

    Task<IReadOnlyList<BatchQueueItem>> GetAllForShopAsync(
        string shopId,
        int limit = 500,
        CancellationToken cancellationToken = default) =>
        GetAllAsync(limit, cancellationToken);

    Task<BatchQueueItem?> UpdateItemForShopAsync(
        string shopId,
        BatchQueueItem item,
        CancellationToken cancellationToken = default) =>
        UpdateItemAsync(item, cancellationToken);

    Task<int> ClearCompletedForShopAsync(
        string shopId,
        CancellationToken cancellationToken = default) =>
        ClearCompletedAsync(cancellationToken);
}
