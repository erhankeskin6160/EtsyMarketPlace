namespace EtsyMarketPlace.Application.Tests.Features;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Listings.Images;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Domain.ShopVault.Interfaces;
using Xunit;

public sealed class SyncListingImagesCommandTests
{
    private sealed class PassThroughExifStripper : IExifStripper
    {
        public byte[] ProcessImage(byte[] rawBytes, bool stripExif = true, bool permutateHash = true) => rawBytes;
    }

    private sealed class FakeSyncListingApiClient : IEtsyListingApiClient
    {
        public List<int> UploadedRanks { get; } = [];

        public Task<(long ListingId, string Url)> CreateDraftListingAsync(string shopId, CreateDraftListingRawRequest raw, CancellationToken ct) =>
            Task.FromResult((1L, ""));

        public Task<(bool Success, long ImageId)> UploadListingImageAsync(string shopId, long listingId, byte[] imageBytes, string fileName, int rank, CancellationToken ct)
        {
            UploadedRanks.Add(rank);
            return Task.FromResult((true, 1000L + rank));
        }

        public Task<bool> DeleteListingImageAsync(string shopId, long listingId, long listingImageId, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> UpdateListingImageRankAsync(string shopId, long listingId, long listingImageId, int rank, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> UpdateListingImageMetadataAsync(string shopId, long listingId, long listingImageId, int rank, string? altText, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(string shopId, long listingId, EtsyInventoryPayload payload, CancellationToken ct) =>
            Task.FromResult((true, (string?)null, (string?)null));

        public Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(string shopId, long listingId, IReadOnlyList<EtsyVariationImageItem> variationImages, CancellationToken ct) =>
            Task.FromResult((true, (string?)null, 0));

        public Task<bool> SetListingStateAsync(string shopId, long listingId, string state, CancellationToken ct) =>
            Task.FromResult(true);

        public Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken ct) =>
            Task.FromResult<long?>(1L);

        public Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken ct) =>
            Task.FromResult<long?>(1L);

        public Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken ct) =>
            Task.FromResult("{\"results\":[]}");

        public Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken ct) =>
            Task.FromResult<string?>("{\"results\":[]}");

        public Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(string shopId, string listingId, IEnumerable<KeyValuePair<string, string>> formFields, CancellationToken ct) =>
            Task.FromResult((true, "{}", (string?)null));
    }

    [Fact]
    public async Task Handle_AllowsUpTo20ImagesAndRejects21Images()
    {
        var apiClient = new FakeSyncListingApiClient();
        var handler = new SyncListingImagesCommandHandler(apiClient, new PassThroughExifStripper());
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var twentyItems = Enumerable.Range(1, 20)
            .Select(rank => new SyncListingImageItem(null, dataUrl, $"img_{rank}.png", rank))
            .ToList();

        var okResult = await handler.Handle(new SyncListingImagesCommand
        {
            ShopId = "53236321",
            ListingId = 445566,
            Items = twentyItems
        }, CancellationToken.None);

        Assert.True(okResult.Success);
        Assert.Equal(20, apiClient.UploadedRanks.Count);
        Assert.Equal(Enumerable.Range(1, 20), apiClient.UploadedRanks);

        var twentyOneItems = Enumerable.Range(1, 21)
            .Select(rank => new SyncListingImageItem(null, dataUrl, $"img_{rank}.png", rank))
            .ToList();

        var badResult = await handler.Handle(new SyncListingImagesCommand
        {
            ShopId = "53236321",
            ListingId = 445566,
            Items = twentyOneItems
        }, CancellationToken.None);

        Assert.False(badResult.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, badResult.StatusCode);
    }
}
