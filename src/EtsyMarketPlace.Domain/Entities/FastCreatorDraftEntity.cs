namespace EtsyMarketPlace.Domain.Entities;

public sealed class FastCreatorDraftEntity
{
    public string UserId { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DraftJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public ICollection<FastCreatorDraftImageEntity> Images { get; set; } = new List<FastCreatorDraftImageEntity>();
}
