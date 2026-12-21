namespace EtsyMarketPlace.Application.ListingOptimization;

using System.Threading;
using System.Threading.Tasks;

public interface IEtsyListingApiClient
{
    Task<(long ListingId, string Url)> CreateDraftListingAsync(
        string shopId,
        CreateDraftListingRawRequest rawRequest,
        CancellationToken cancellationToken = default);

    Task<(bool Success, long ImageId)> UploadListingImageAsync(
        string shopId,
        long listingId,
        byte[] imageBytes,
        string fileName,
        int rank,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteListingImageAsync(
        string shopId,
        long listingId,
        long listingImageId,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateListingImageRankAsync(
        string shopId,
        long listingId,
        long listingImageId,
        int rank,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateListingImageMetadataAsync(
        string shopId,
        long listingId,
        long listingImageId,
        int rank,
        string? altText,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(
        string shopId,
        long listingId,
        EtsyInventoryPayload payload,
        CancellationToken cancellationToken = default);

    Task<(bool Success, System.Net.HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> GetListingInventoryAsync(
        string shopId,
        long listingId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<(bool, System.Net.HttpStatusCode, string?, string?)>((false, System.Net.HttpStatusCode.NotImplemented, null, "Not implemented."));

    Task<(bool Success, System.Net.HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> UpdateListingInventoryWithStatusAsync(
        string shopId,
        long listingId,
        EtsyInventoryPayload payload,
        CancellationToken cancellationToken = default) =>
        UpdateListingInventoryAsync(shopId, listingId, payload, cancellationToken)
            .ContinueWith(t =>
            {
                var r = t.Result;
                return (r.Success, r.Success ? System.Net.HttpStatusCode.OK : System.Net.HttpStatusCode.BadRequest, r.ResponseJson, r.ErrorMessage);
            }, cancellationToken);

    Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(
        string shopId,
        long listingId,
        IReadOnlyList<EtsyVariationImageItem> variationImages,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string? ErrorMessage, int Count)> UpdateListingPersonalizationQuestionsAsync(
        string shopId,
        long listingId,
        IReadOnlyList<ListingPersonalizationQuestionInput> questions,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<(bool, string?, int)>((false, "Etsy personalization endpoint is not implemented by this client.", 0));

    Task<bool> SetListingStateAsync(
        string shopId,
        long listingId,
        string state,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Same as <see cref="SetListingStateAsync"/> but also returns Etsy's rejection reason so callers can
    /// tell the user why a listing stayed in draft. Defaults to the bool overload for existing implementers.
    /// </summary>
    async Task<(bool Success, string? ErrorMessage)> SetListingStateWithDetailsAsync(
        string shopId,
        long listingId,
        string state,
        CancellationToken cancellationToken = default)
    {
        var ok = await SetListingStateAsync(shopId, listingId, state, cancellationToken);
        return ok ? (true, null) : (false, "Etsy listing state update was rejected.");
    }

    Task<long?> GetDefaultShippingProfileIdAsync(
        string shopId,
        CancellationToken cancellationToken = default);

    Task<long?> GetDefaultReadinessStateIdAsync(
        string shopId,
        CancellationToken cancellationToken = default);

    Task<long?> GetDefaultReturnPolicyIdAsync(
        string shopId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<long?>(null);

    Task<string> GetShopListingsRawJsonAsync(
        string shopId,
        int limit,
        CancellationToken cancellationToken = default);

    Task<string?> GetListingImagesRawJsonAsync(
        long listingId,
        string shopId,
        CancellationToken cancellationToken = default);

    Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(
        string shopId,
        string listingId,
        IEnumerable<KeyValuePair<string, string>> formFields,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EtsyShopReviewDto>> GetShopReviewsAsync(
        string shopId,
        int limit = 100,
        int offset = 0,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyShopReviewDto>>(Array.Empty<EtsyShopReviewDto>());

    Task<IReadOnlyList<EtsyListingVideoDto>> GetListingVideosAsync(
        long listingId,
        string shopId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyListingVideoDto>>(Array.Empty<EtsyListingVideoDto>());

    Task<(bool Success, EtsyListingVideoDto? Video, string? ErrorMessage)> UploadListingVideoAsync(
        string shopId,
        long listingId,
        byte[] videoBytes,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<(bool, EtsyListingVideoDto?, string?)>((false, null, "Not implemented."));

    Task<(bool Success, string? ErrorMessage)> DeleteListingVideoAsync(
        string shopId,
        long listingId,
        long videoId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<(bool, string?)>((false, "Not implemented."));

    Task<IReadOnlyList<EtsyShippingProfileSummaryDto>> GetShopShippingProfilesAsync(
        string shopId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyShippingProfileSummaryDto>>(Array.Empty<EtsyShippingProfileSummaryDto>());

    Task<IReadOnlyList<EtsyReadinessStateSummaryDto>> GetShopReadinessStatesAsync(
        string shopId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyReadinessStateSummaryDto>>(Array.Empty<EtsyReadinessStateSummaryDto>());

    Task<(bool Success, long ImageId)> UploadListingImageWithAltTextAsync(
        string shopId,
        long listingId,
        byte[] imageBytes,
        string fileName,
        int rank,
        string? altText,
        CancellationToken cancellationToken = default) =>
        UploadListingImageAsync(shopId, listingId, imageBytes, fileName, rank, cancellationToken);

    Task<IReadOnlyList<EtsyTaxonomyPropertyDto>> GetTaxonomyPropertiesAsync(
        long taxonomyId,
        string? shopId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyTaxonomyPropertyDto>>(Array.Empty<EtsyTaxonomyPropertyDto>());

    Task<(bool Success, string? ErrorMessage)> UpdateListingPropertyAsync(
        string shopId,
        long listingId,
        ListingAttributeInput attribute,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<(bool, string?)>((true, null));
}
