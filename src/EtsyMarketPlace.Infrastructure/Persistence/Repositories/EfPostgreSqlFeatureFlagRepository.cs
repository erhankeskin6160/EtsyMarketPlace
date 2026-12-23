namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

public sealed class EfPostgreSqlFeatureFlagRepository : IFeatureFlagRepository
{
    private const string CacheKey = "feature_flags:all:v1";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private readonly DbContextLeaseProvider _dbLease;
    private readonly IMemoryCache _cache;
    private readonly ILogger<EfPostgreSqlFeatureFlagRepository> _logger;

    public EfPostgreSqlFeatureFlagRepository(
        EtsyMarketPlaceDbContext context,
        IMemoryCache cache,
        ILogger<EfPostgreSqlFeatureFlagRepository> logger,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<FeatureFlagDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(CacheKey, out IReadOnlyList<FeatureFlagDto>? cached) && cached is not null)
            return cached;

        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var dbItems = await lease.Context.FeatureFlags
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var byKey = dbItems.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
            var missing = new List<FeatureFlagEntity>();

            foreach (var def in DefaultFeatureFlagCatalog.All)
            {
                if (!byKey.ContainsKey(def.Key))
                {
                    var entity = new FeatureFlagEntity
                    {
                        Key = def.Key,
                        DisplayName = def.DisplayName,
                        Category = def.Category,
                        Description = def.Description,
                        RolloutMode = def.DefaultRolloutMode,
                        BetaUserIdsJson = "[]",
                        BetaShopIdsJson = "[]",
                        UpdatedBy = "system",
                        UpdatedAt = DateTime.UtcNow
                    };
                    missing.Add(entity);
                    byKey[def.Key] = entity;
                }
            }

            if (missing.Count > 0)
            {
                try
                {
                    lease.Context.FeatureFlags.AddRange(missing);
                    await lease.Context.SaveChangesAsync(cancellationToken);
                }
                catch (Exception seedEx)
                {
                    _logger.LogWarning(seedEx, "FeatureFlags varsayılan tohumlama atlandı (eşzamanlı ekleme veya tablo hazır değil).");
                }
            }

            var ordered = DefaultFeatureFlagCatalog.All
                .Select(d => byKey[d.Key])
                .Concat(byKey.Values.Where(v => DefaultFeatureFlagCatalog.Find(v.Key) is null).OrderBy(v => v.Key))
                .Select(ToDto)
                .ToList();

            _cache.Set(CacheKey, (IReadOnlyList<FeatureFlagDto>)ordered, CacheDuration);
            return ordered;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FeatureFlags PostgreSQL okuma başarısız, varsayılan katalog döndürülüyor.");
            return BuildDefaultDtos();
        }
    }

    public async Task<FeatureFlagDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var all = await GetAllAsync(cancellationToken);
        return all.FirstOrDefault(f => string.Equals(f.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public async Task<FeatureFlagDto> UpsertAsync(
        string key,
        string rolloutMode,
        IReadOnlyList<string> betaUserIds,
        IReadOnlyList<string> betaShopIds,
        string updatedBy,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = key.Trim().ToLowerInvariant();
        var normalizedMode = FeatureFlagRolloutModes.Normalize(rolloutMode);
        var def = DefaultFeatureFlagCatalog.Find(normalizedKey);

        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var ctx = lease.Context;

        var existing = await ctx.FeatureFlags.FirstOrDefaultAsync(f => f.Key == normalizedKey, cancellationToken);
        var usersJson = JsonSerializer.Serialize(betaUserIds);
        var shopsJson = JsonSerializer.Serialize(betaShopIds);

        if (existing is null)
        {
            existing = new FeatureFlagEntity
            {
                Key = normalizedKey,
                DisplayName = def?.DisplayName ?? normalizedKey,
                Category = def?.Category ?? "General",
                Description = def?.Description ?? string.Empty,
                RolloutMode = normalizedMode,
                BetaUserIdsJson = usersJson,
                BetaShopIdsJson = shopsJson,
                UpdatedBy = updatedBy,
                UpdatedAt = DateTime.UtcNow
            };
            ctx.FeatureFlags.Add(existing);
        }
        else
        {
            existing.RolloutMode = normalizedMode;
            existing.BetaUserIdsJson = usersJson;
            existing.BetaShopIdsJson = shopsJson;
            existing.UpdatedBy = updatedBy;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await ctx.SaveChangesAsync(cancellationToken);
        _cache.Remove(CacheKey);
        return ToDto(existing);
    }

    private static FeatureFlagDto ToDto(FeatureFlagEntity entity) => new(
        entity.Key,
        entity.DisplayName,
        entity.Category,
        entity.Description,
        FeatureFlagRolloutModes.Normalize(entity.RolloutMode),
        DeserializeList(entity.BetaUserIdsJson),
        DeserializeList(entity.BetaShopIdsJson),
        entity.UpdatedBy,
        entity.UpdatedAt.ToUtcOffset());

    private static IReadOnlyList<string> DeserializeList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static IReadOnlyList<FeatureFlagDto> BuildDefaultDtos() =>
        DefaultFeatureFlagCatalog.All
            .Select(d => new FeatureFlagDto(
                d.Key,
                d.DisplayName,
                d.Category,
                d.Description,
                d.DefaultRolloutMode,
                [],
                [],
                "system",
                DateTimeOffset.UtcNow))
            .ToList();
}
