using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Features.FastCreatorDrafts;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.Features;

public sealed class FastCreatorDraftServiceTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public async Task SaveAsync_PersistsImageBytesAndScopesDraftToAuthenticatedUser()
    {
        var repository = new InMemoryFastCreatorDraftRepository();
        var service = new FastCreatorDraftService(repository, new TestCurrentUserAccessor("seller-1"));
        var request = new SaveFastCreatorDraftRequest(
            "Handmade lamp",
            "{\"title\":\"Handmade lamp\",\"galleryImages\":[{\"id\":\"cover\",\"serverImageId\":\"cover\",\"url\":\"\"}]}",
            [new FastCreatorDraftImageUpload("cover", "cover.png", "image/png", Convert.ToBase64String(PngSignature))]);

        var summary = await service.SaveAsync("draft-123", request);
        var details = await service.GetAsync(summary.Id);

        Assert.Equal("seller-1", repository.LastUserId);
        Assert.Equal("Handmade lamp", summary.Name);
        Assert.NotNull(details);
        Assert.Collection(details.Images, image =>
        {
            Assert.Equal("cover", image.ImageId);
            Assert.Equal("image/png", image.ContentType);
            Assert.Equal(PngSignature, image.Data);
        });

        var otherSellerService = new FastCreatorDraftService(repository, new TestCurrentUserAccessor("seller-2"));
        Assert.Null(await otherSellerService.GetAsync("draft-123"));
        Assert.Empty(await otherSellerService.GetSummariesAsync());
    }

    [Fact]
    public async Task SaveAsync_RejectsImageWithoutMatchingDraftReference()
    {
        var service = new FastCreatorDraftService(
            new InMemoryFastCreatorDraftRepository(),
            new TestCurrentUserAccessor("seller-1"));
        var request = new SaveFastCreatorDraftRequest(
            "Lamp",
            "{\"galleryImages\":[]}",
            [new FastCreatorDraftImageUpload("unreferenced", "cover.png", "image/png", Convert.ToBase64String(PngSignature))]);

        await Assert.ThrowsAsync<FastCreatorDraftValidationException>(() => service.SaveAsync("draft-123", request));
    }

    [Fact]
    public async Task SaveAsync_RejectsNullImageUpload()
    {
        var service = new FastCreatorDraftService(
            new InMemoryFastCreatorDraftRepository(),
            new TestCurrentUserAccessor("seller-1"));
        var request = new SaveFastCreatorDraftRequest("Lamp", "{\"galleryImages\":[]}", [null!]);

        await Assert.ThrowsAsync<FastCreatorDraftValidationException>(() => service.SaveAsync("draft-123", request));
    }

    [Fact]
    public async Task SaveAsync_RejectsMismatchedImageSignature()
    {
        var service = new FastCreatorDraftService(
            new InMemoryFastCreatorDraftRepository(),
            new TestCurrentUserAccessor("seller-1"));
        var request = new SaveFastCreatorDraftRequest(
            "Lamp",
            "{\"galleryImages\":[{\"serverImageId\":\"cover\",\"url\":\"\"}]}",
            [new FastCreatorDraftImageUpload("cover", "cover.png", "image/png", Convert.ToBase64String([0xFF, 0xD8, 0xFF]))]);

        await Assert.ThrowsAsync<FastCreatorDraftValidationException>(() => service.SaveAsync("draft-123", request));
    }

    [Fact]
    public async Task GetSummariesAsync_RejectsUnauthenticatedCall()
    {
        var service = new FastCreatorDraftService(
            new InMemoryFastCreatorDraftRepository(),
            new TestCurrentUserAccessor(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetSummariesAsync());
    }

    [Fact]
    public async Task SaveAsync_Allows20ImagesAndRejects21Images()
    {
        var repository = new InMemoryFastCreatorDraftRepository();
        var service = new FastCreatorDraftService(repository, new TestCurrentUserAccessor("seller-1"));

        static SaveFastCreatorDraftRequest BuildRequest(int imageCount)
        {
            var galleryJson = string.Join(",", Enumerable.Range(1, imageCount)
                .Select(i => $"{{\"id\":\"img-{i}\",\"serverImageId\":\"img-{i}\",\"url\":\"\"}}"));
            var uploads = Enumerable.Range(1, imageCount)
                .Select(i => new FastCreatorDraftImageUpload($"img-{i}", $"photo-{i}.png", "image/png", Convert.ToBase64String(PngSignature)))
                .ToArray();
            return new SaveFastCreatorDraftRequest("20 Photo Lamp", $"{{\"galleryImages\":[{galleryJson}]}}", uploads);
        }

        var saved = await service.SaveAsync("draft-20", BuildRequest(20));
        var detail = await service.GetAsync(saved.Id);
        Assert.NotNull(detail);
        Assert.Equal(20, detail.Images.Count);

        await Assert.ThrowsAsync<FastCreatorDraftValidationException>(() =>
            service.SaveAsync("draft-21", BuildRequest(21)));
    }

    private sealed class TestCurrentUserAccessor(string? userId) : ICurrentUserAccessor
    {
        public string? UserId { get; } = userId;
        public string? Username => UserId;
        public bool IsAuthenticated => !string.IsNullOrWhiteSpace(UserId);
        public bool IsApiClient => false;
    }

    private sealed class InMemoryFastCreatorDraftRepository : IFastCreatorDraftRepository
    {
        private readonly Dictionary<(string UserId, string DraftId), FastCreatorDraftDetail> _drafts = [];

        public string? LastUserId { get; private set; }

        public Task<IReadOnlyList<FastCreatorDraftSummary>> GetSummariesAsync(string userId, CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            IReadOnlyList<FastCreatorDraftSummary> summaries = _drafts
                .Where(entry => entry.Key.UserId == userId)
                .Select(entry => new FastCreatorDraftSummary(entry.Value.Id, entry.Value.Name, entry.Value.CreatedAtUtc, entry.Value.UpdatedAtUtc))
                .ToArray();
            return Task.FromResult(summaries);
        }

        public Task<FastCreatorDraftDetail?> GetAsync(string userId, string draftId, CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            _drafts.TryGetValue((userId, draftId), out var detail);
            return Task.FromResult(detail);
        }

        public Task<FastCreatorDraftSummary?> SaveAsync(
            string userId,
            string draftId,
            string name,
            string draftJson,
            IReadOnlyList<string> referencedImageIds,
            IReadOnlyList<FastCreatorDraftImageWrite> uploadedImages,
            CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            _drafts.TryGetValue((userId, draftId), out var existing);
            var existingImages = existing?.Images.ToDictionary(image => image.ImageId) ?? [];
            var uploadedIds = uploadedImages.Select(image => image.ImageId).ToHashSet(StringComparer.Ordinal);
            if (referencedImageIds.Any(id => !uploadedIds.Contains(id) && !existingImages.ContainsKey(id)))
                return Task.FromResult<FastCreatorDraftSummary?>(null);

            var now = DateTime.UtcNow;
            foreach (var image in uploadedImages)
                existingImages[image.ImageId] = new FastCreatorDraftImageContent(image.ImageId, image.FileName, image.ContentType, image.Data);

            var referencedIds = referencedImageIds.ToHashSet(StringComparer.Ordinal);
            var images = existingImages.Values.Where(image => referencedIds.Contains(image.ImageId)).ToArray();
            var detail = new FastCreatorDraftDetail(
                draftId,
                name,
                draftJson,
                existing?.CreatedAtUtc ?? now,
                now,
                images);
            _drafts[(userId, draftId)] = detail;
            return Task.FromResult<FastCreatorDraftSummary?>(new FastCreatorDraftSummary(draftId, name, detail.CreatedAtUtc, now));
        }

        public Task<bool> DeleteAsync(string userId, string draftId, CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            return Task.FromResult(_drafts.Remove((userId, draftId)));
        }
    }
}
