namespace EtsyMarketPlace.Domain.Entities;

using System;

/// <summary>
/// Canlı Etsy ilan güncellemesi öncesinde otomatik olarak alınan geri alma anlık görüntüsü (snapshot).
/// </summary>
public sealed class ListingRevisionSnapshotEntity
{
    public long Id { get; set; }
    public string ShopId { get; set; } = string.Empty;
    public long ListingId { get; set; }
    public string? OwnerUserId { get; set; }
    public string Source { get; set; } = "update-listing";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string TagsJson { get; set; } = "[]";
    public string MaterialsJson { get; set; } = "[]";
    public decimal? PriceUsd { get; set; }
    public int? Quantity { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
