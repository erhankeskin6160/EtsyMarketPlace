namespace EtsyMarketPlace.Application.Features.FastCreatorDrafts;

public sealed record FastCreatorDraftSummary(
    string Id,
    string Name,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record FastCreatorDraftImageUpload(
    string ImageId,
    string FileName,
    string ContentType,
    string Base64Data);

public sealed record FastCreatorDraftImageWrite(
    string ImageId,
    string FileName,
    string ContentType,
    byte[] Data);

public sealed record FastCreatorDraftImageContent(
    string ImageId,
    string FileName,
    string ContentType,
    byte[] Data);

public sealed record FastCreatorDraftDetail(
    string Id,
    string Name,
    string DraftJson,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<FastCreatorDraftImageContent> Images);

public sealed record SaveFastCreatorDraftRequest(
    string Name,
    string DraftJson,
    IReadOnlyList<FastCreatorDraftImageUpload> Images);
