namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;

public sealed class EfPostgreSqlListingRevisionSnapshotRepository(
    EtsyMarketPlaceDbContext context
) : IListingRevisionSnapshotRepository
{
    public async Task<ListingRevisionSnapshotDto> SaveSnapshotAsync(
        SaveListingRevisionSnapshotRequest request,
        CancellationToken cancellationToken = default)
    {
        var entity = new ListingRevisionSnapshotEntity
        {
            ShopId = (request.ShopId ?? string.Empty).Trim(),
            ListingId = request.ListingId,
            OwnerUserId = request.OwnerUserId,
            Source = string.IsNullOrWhiteSpace(request.Source) ? "update-listing" : request.Source.Trim(),
            Title = request.Title ?? string.Empty,
            Description = request.Description ?? string.Empty,
            TagsJson = JsonSerializer.Serialize(request.Tags ?? Array.Empty<string>()),
            MaterialsJson = JsonSerializer.Serialize(request.Materials ?? Array.Empty<string>()),
            PriceUsd = request.PriceUsd,
            Quantity = request.Quantity,
            CreatedAtUtc = DateTime.UtcNow
        };

        context.ListingRevisionSnapshots.Add(entity);
        await context.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<IReadOnlyList<ListingRevisionSnapshotDto>> GetRecentAsync(
        string shopId,
        long listingId,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var normalizedShop = (shopId ?? string.Empty).Trim();
        var entities = await context.ListingRevisionSnapshots
            .AsNoTracking()
            .Where(x => x.ShopId == normalizedShop && x.ListingId == listingId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(Math.Clamp(limit, 1, 50))
            .ToListAsync(cancellationToken);

        return entities.Select(ToDto).ToList();
    }

    public async Task<ListingRevisionSnapshotDto?> GetByIdAsync(
        string shopId,
        long snapshotId,
        CancellationToken cancellationToken = default)
    {
        var normalizedShop = (shopId ?? string.Empty).Trim();
        var entity = await context.ListingRevisionSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == snapshotId && x.ShopId == normalizedShop, cancellationToken);

        return entity is null ? null : ToDto(entity);
    }

    private static ListingRevisionSnapshotDto ToDto(ListingRevisionSnapshotEntity e)
    {
        return new ListingRevisionSnapshotDto(
            Id: e.Id,
            ShopId: e.ShopId,
            ListingId: e.ListingId,
            Source: e.Source,
            Title: e.Title,
            Description: e.Description,
            Tags: DeserializeList(e.TagsJson),
            Materials: DeserializeList(e.MaterialsJson),
            PriceUsd: e.PriceUsd,
            Quantity: e.Quantity,
            CreatedAtUtc: new DateTimeOffset(DateTime.SpecifyKind(e.CreatedAtUtc, DateTimeKind.Utc)));
    }

    private static IReadOnlyList<string> DeserializeList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
