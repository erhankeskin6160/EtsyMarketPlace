namespace EtsyMarketPlace.Application.ListingOptimization.PreFlight;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public interface IListingRevisionSnapshotRepository
{
    Task<ListingRevisionSnapshotDto> SaveSnapshotAsync(
        SaveListingRevisionSnapshotRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ListingRevisionSnapshotDto>> GetRecentAsync(
        string shopId,
        long listingId,
        int limit = 20,
        CancellationToken cancellationToken = default);

    Task<ListingRevisionSnapshotDto?> GetByIdAsync(
        string shopId,
        long snapshotId,
        CancellationToken cancellationToken = default);
}
