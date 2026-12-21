namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// PostgreSQL / relational DB üzerinde listing_id -> image_url küçük ürün görseli önbelleği.
/// </summary>
public sealed class EfPostgreSqlListingThumbnailCacheRepository : IListingThumbnailCacheRepository
{
    private static readonly SemaphoreSlim SchemaGate = new(1, 1);
    private static volatile bool _schemaEnsured;

    private readonly EtsyMarketPlaceDbContext _context;
    private readonly ILogger<EfPostgreSqlListingThumbnailCacheRepository> _logger;

    public EfPostgreSqlListingThumbnailCacheRepository(
        EtsyMarketPlaceDbContext context,
        ILogger<EfPostgreSqlListingThumbnailCacheRepository> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyDictionary<long, string>> GetByListingIdsAsync(
        IEnumerable<long> listingIds,
        CancellationToken cancellationToken = default)
    {
        var ids = (listingIds ?? Array.Empty<long>()).Where(id => id > 0).Distinct().ToList();
        var result = new Dictionary<long, string>();
        if (ids.Count == 0) return result;

        try
        {
            var conn = _context.Database.GetDbConnection();
            await EnsureOpenAndSchemaAsync(conn, cancellationToken);

            using var cmd = conn.CreateCommand();
            var paramNames = new List<string>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                var pName = $"@id{i}";
                paramNames.Add(pName);
                var p = cmd.CreateParameter();
                p.ParameterName = pName;
                p.Value = ids[i];
                cmd.Parameters.Add(p);
            }

            cmd.CommandText = $"SELECT listing_id, image_url FROM listing_thumbnail_cache WHERE listing_id IN ({string.Join(",", paramNames)})";
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                long lid = reader.GetInt64(0);
                string url = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                if (lid > 0 && !string.IsNullOrWhiteSpace(url))
                {
                    result[lid] = url;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "listing_thumbnail_cache okuma sırasında hata oluştu.");
        }

        return result;
    }

    public async Task UpsertBatchAsync(
        IReadOnlyDictionary<long, string> listingImages,
        CancellationToken cancellationToken = default)
    {
        if (listingImages == null || listingImages.Count == 0) return;

        var valid = listingImages
            .Where(kv => kv.Key > 0 && !string.IsNullOrWhiteSpace(kv.Value))
            .ToList();
        if (valid.Count == 0) return;

        try
        {
            var conn = _context.Database.GetDbConnection();
            await EnsureOpenAndSchemaAsync(conn, cancellationToken);

            var nowUtc = DateTime.UtcNow;
            foreach (var kv in valid)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO listing_thumbnail_cache (listing_id, image_url, updated_at_utc)
                    VALUES (@listingId, @imageUrl, @updatedAt)
                    ON CONFLICT (listing_id) DO UPDATE
                    SET image_url = EXCLUDED.image_url,
                        updated_at_utc = EXCLUDED.updated_at_utc;
                    """;

                var pId = cmd.CreateParameter();
                pId.ParameterName = "@listingId";
                pId.Value = kv.Key;
                cmd.Parameters.Add(pId);

                var pUrl = cmd.CreateParameter();
                pUrl.ParameterName = "@imageUrl";
                pUrl.Value = kv.Value.Trim();
                cmd.Parameters.Add(pUrl);

                var pTime = cmd.CreateParameter();
                pTime.ParameterName = "@updatedAt";
                pTime.Value = nowUtc;
                cmd.Parameters.Add(pTime);

                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "listing_thumbnail_cache yazma sırasında hata oluştu.");
        }
    }

    private static async Task EnsureOpenAndSchemaAsync(DbConnection conn, CancellationToken ct)
    {
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        if (_schemaEnsured) return;

        await SchemaGate.WaitAsync(ct);
        try
        {
            if (_schemaEnsured) return;
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS listing_thumbnail_cache (
                    listing_id BIGINT PRIMARY KEY,
                    image_url TEXT NOT NULL,
                    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _schemaEnsured = true;
        }
        finally
        {
            SchemaGate.Release();
        }
    }
}
