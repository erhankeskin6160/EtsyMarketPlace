using EtsyMarketPlace.Application.Features.FastCreatorDrafts;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;

namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

public sealed class EfPostgreSqlFastCreatorDraftRepository(EtsyMarketPlaceDbContext context) : IFastCreatorDraftRepository
{
    public async Task<IReadOnlyList<FastCreatorDraftSummary>> GetSummariesAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        return await context.FastCreatorDrafts
            .AsNoTracking()
            .Where(draft => draft.UserId == userId)
            .OrderByDescending(draft => draft.UpdatedAtUtc)
            .Select(draft => new FastCreatorDraftSummary(
                draft.Id,
                draft.Name,
                draft.CreatedAtUtc,
                draft.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<FastCreatorDraftDetail?> GetAsync(
        string userId,
        string draftId,
        CancellationToken cancellationToken = default)
    {
        var draft = await context.FastCreatorDrafts
            .AsNoTracking()
            .Include(item => item.Images)
            .SingleOrDefaultAsync(item => item.UserId == userId && item.Id == draftId, cancellationToken);

        return draft is null
            ? null
            : new FastCreatorDraftDetail(
                draft.Id,
                draft.Name,
                draft.DraftJson,
                draft.CreatedAtUtc,
                draft.UpdatedAtUtc,
                draft.Images
                    .OrderBy(image => image.ImageId)
                    .Select(image => new FastCreatorDraftImageContent(
                        image.ImageId,
                        image.FileName,
                        image.ContentType,
                        image.Data))
                    .ToArray());
    }

    public async Task<FastCreatorDraftSummary?> SaveAsync(
        string userId,
        string draftId,
        string name,
        string draftJson,
        IReadOnlyList<string> referencedImageIds,
        IReadOnlyList<FastCreatorDraftImageWrite> uploadedImages,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var draft = await context.FastCreatorDrafts
            .Include(item => item.Images)
            .SingleOrDefaultAsync(item => item.UserId == userId && item.Id == draftId, cancellationToken);
        var uploadedIds = uploadedImages.Select(image => image.ImageId).ToHashSet(StringComparer.Ordinal);
        var existingIds = draft?.Images.Select(image => image.ImageId).ToHashSet(StringComparer.Ordinal) ?? [];

        if (referencedImageIds.Any(imageId => !uploadedIds.Contains(imageId) && !existingIds.Contains(imageId)))
            return null;

        var now = DateTime.UtcNow;
        if (draft is null)
        {
            draft = new FastCreatorDraftEntity
            {
                UserId = userId,
                Id = draftId,
                CreatedAtUtc = now
            };
            context.FastCreatorDrafts.Add(draft);
        }

        draft.Name = name;
        draft.DraftJson = draftJson;
        draft.UpdatedAtUtc = now;

        var referencedIds = referencedImageIds.ToHashSet(StringComparer.Ordinal);
        var imagesToRemove = draft.Images.Where(image => !referencedIds.Contains(image.ImageId)).ToArray();
        context.FastCreatorDraftImages.RemoveRange(imagesToRemove);

        foreach (var image in uploadedImages)
        {
            var existing = draft.Images.SingleOrDefault(item => item.ImageId == image.ImageId);
            if (existing is null)
            {
                draft.Images.Add(new FastCreatorDraftImageEntity
                {
                    UserId = userId,
                    DraftId = draftId,
                    ImageId = image.ImageId,
                    FileName = image.FileName,
                    ContentType = image.ContentType,
                    Data = image.Data,
                    UpdatedAtUtc = now
                });
            }
            else
            {
                existing.FileName = image.FileName;
                existing.ContentType = image.ContentType;
                existing.Data = image.Data;
                existing.UpdatedAtUtc = now;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new FastCreatorDraftSummary(draft.Id, draft.Name, draft.CreatedAtUtc, draft.UpdatedAtUtc);
    }

    public async Task<bool> DeleteAsync(
        string userId,
        string draftId,
        CancellationToken cancellationToken = default)
    {
        var draft = await context.FastCreatorDrafts
            .SingleOrDefaultAsync(item => item.UserId == userId && item.Id == draftId, cancellationToken);
        if (draft is null)
            return false;

        context.FastCreatorDrafts.Remove(draft);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
