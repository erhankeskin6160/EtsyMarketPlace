namespace EtsyMarketPlace.Application.Tracking;

using EtsyMarketPlace.Domain.Tracking;

public interface ITrackingRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<TrackingItem> SaveCaptureAsync(TrackingCapture capture, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TrackingItem>> GetItemsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TrackingSnapshot>> GetSnapshotsAsync(long trackingItemId, CancellationToken cancellationToken = default);
    Task DeleteItemAsync(long trackingItemId, CancellationToken cancellationToken = default);

    Task<TrackingItem> SaveCaptureForShopAsync(
        string shopId,
        TrackingCapture capture,
        string? ownerUserId = null,
        CancellationToken cancellationToken = default) =>
        SaveCaptureAsync(capture, cancellationToken);

    Task<IReadOnlyList<TrackingItem>> GetItemsForShopAsync(
        string shopId,
        CancellationToken cancellationToken = default) =>
        GetItemsAsync(cancellationToken);

    Task<IReadOnlyList<TrackingSnapshot>> GetSnapshotsForShopAsync(
        string shopId,
        long trackingItemId,
        CancellationToken cancellationToken = default) =>
        GetSnapshotsAsync(trackingItemId, cancellationToken);

    Task<bool> DeleteItemForShopAsync(
        string shopId,
        long trackingItemId,
        CancellationToken cancellationToken = default) =>
        DeleteItemAsync(trackingItemId, cancellationToken).ContinueWith(_ => true, cancellationToken);
}
