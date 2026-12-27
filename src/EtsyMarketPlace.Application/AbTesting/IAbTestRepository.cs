namespace EtsyMarketPlace.Application.AbTesting;

public interface IAbTestRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<ListingAbTestExperiment> SaveAsync(
        SaveAbTestExperiment experiment,
        CancellationToken cancellationToken = default);

    Task<ListingAbTestExperiment?> GetByIdAsync(
        long id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ListingAbTestExperiment>> GetRecentAsync(
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ListingAbTestExperiment>> GetByListingIdAsync(
        string listingId,
        CancellationToken cancellationToken = default);

    Task<ListingAbTestExperiment?> UpdateMetricsAsync(
        UpdateAbTestMetrics update,
        CancellationToken cancellationToken = default);

    Task<ListingAbTestExperiment?> UpdateStatusAsync(
        long id,
        AbTestStatus status,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        long id,
        CancellationToken cancellationToken = default);

    Task<ListingAbTestExperiment> SaveForShopAsync(
        string shopId,
        SaveAbTestExperiment experiment,
        string? ownerUserId = null,
        CancellationToken cancellationToken = default) =>
        SaveAsync(experiment, cancellationToken);

    Task<IReadOnlyList<ListingAbTestExperiment>> GetRecentForShopAsync(
        string shopId,
        int limit = 50,
        CancellationToken cancellationToken = default) =>
        GetRecentAsync(limit, cancellationToken);

    Task<IReadOnlyList<ListingAbTestExperiment>> GetByListingIdForShopAsync(
        string shopId,
        string listingId,
        CancellationToken cancellationToken = default) =>
        GetByListingIdAsync(listingId, cancellationToken);

    Task<ListingAbTestExperiment?> UpdateStatusForShopAsync(
        string shopId,
        long id,
        AbTestStatus status,
        CancellationToken cancellationToken = default) =>
        UpdateStatusAsync(id, status, cancellationToken);

    Task<bool> DeleteForShopAsync(
        string shopId,
        long id,
        CancellationToken cancellationToken = default) =>
        DeleteAsync(id, cancellationToken);
}
