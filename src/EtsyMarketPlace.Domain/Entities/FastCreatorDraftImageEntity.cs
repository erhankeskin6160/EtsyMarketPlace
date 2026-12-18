namespace EtsyMarketPlace.Domain.Entities;

public sealed class FastCreatorDraftImageEntity
{
    public string UserId { get; set; } = string.Empty;
    public string DraftId { get; set; } = string.Empty;
    public string ImageId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public byte[] Data { get; set; } = [];
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public FastCreatorDraftEntity Draft { get; set; } = null!;
}
