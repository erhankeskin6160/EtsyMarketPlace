namespace EtsyMarketPlace.Domain.Orders;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Siparişlerdeki Etsy ilanlarının küçük ürün görsel URL'lerini kalıcı olarak veritabanında önbellekler.
/// </summary>
public interface IListingThumbnailCacheRepository
{
    Task<IReadOnlyDictionary<long, string>> GetByListingIdsAsync(
        IEnumerable<long> listingIds,
        CancellationToken cancellationToken = default);

    Task UpsertBatchAsync(
        IReadOnlyDictionary<long, string> listingImages,
        CancellationToken cancellationToken = default);
}
