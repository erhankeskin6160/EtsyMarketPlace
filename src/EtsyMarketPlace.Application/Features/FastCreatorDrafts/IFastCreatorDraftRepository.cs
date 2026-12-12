namespace EtsyMarketPlace.Application.Features.FastCreatorDrafts;

public interface IFastCreatorDraftRepository
{
    Task<IReadOnlyList<FastCreatorDraftSummary>> GetSummariesAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<FastCreatorDraftDetail?> GetAsync(
        string userId,
        string draftId,
        CancellationToken cancellationToken = default);

    Task<FastCreatorDraftSummary?> SaveAsync(
        string userId,
        string draftId,
        string name,
        string draftJson,
        IReadOnlyList<string> referencedImageIds,
        IReadOnlyList<FastCreatorDraftImageWrite> uploadedImages,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        string userId,
        string draftId,
        CancellationToken cancellationToken = default);
}
