using System;
using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.Features.Listings.Images;
using EtsyMarketPlace.Application.ListingOptimization;

namespace EtsyMarketPlace.Api.Models;

public sealed record AnalyzeListingImagesApiRequest(
    string? ShopId,
    string? Title,
    string? Provider,
    string? Model,
    string? ApiKey);

public sealed record UpdateImageAltTextApiItem(
    long ListingImageId,
    int Rank,
    string? AltText);

public sealed record UpdateListingImagesAltTextApiRequest(
    string? ShopId,
    IReadOnlyList<UpdateImageAltTextApiItem>? Items);

public sealed record SyncListingImageItemApiRequest(
    long? ListingImageId,
    string? DataUrl,
    string? FileName,
    int Rank);

public sealed record SyncListingImagesApiRequest(
    string? ShopId,
    IReadOnlyList<SyncListingImageItemApiRequest>? Items);

public static class ListingApiRequestMappings
{
    public static FastListingPublishCommand ToPublishCommand(this CreateListingApiRequest request, string resolvedShopId)
        => new(
            ShopId: resolvedShopId,
            Title: request.Title,
            Description: request.Description,
            Price: request.Price,
            Quantity: request.Quantity,
            TaxonomyId: request.TaxonomyId,
            ShippingProfileId: request.ShippingProfileId,
            ReadinessStateId: request.ReadinessStateId,
            IsDigital: request.IsDigital,
            Tags: request.Tags,
            Materials: request.Materials,
            State: request.State,
            WhoMade: request.WhoMade,
            WhenMade: request.WhenMade,
            Images: request.Images?.Select(i => new ListingImageInput(i.DataUrl, i.Url, i.Rank, i.AltText)).ToList(),
            Variations: request.Variations?.Select(v => new ListingVariationInput(v.Key, v.Price, v.Quantity, v.Active, v.ImageRank)).ToList(),
            VariationGroups: request.VariationGroups?.Select(g => new ListingVariationGroupInput(g.Name, g.Values)).ToList(),
            ReturnPolicyId: request.ReturnPolicyId,
            IsPersonalizable: request.IsPersonalizable,
            PersonalizationIsRequired: request.PersonalizationIsRequired,
            PersonalizationCharCountMax: request.PersonalizationCharCountMax,
            PersonalizationInstructions: request.PersonalizationInstructions,
            Attributes: request.Attributes?.Select(a => new ListingAttributeInput(
                a.PropertyId,
                a.ValueIds ?? Array.Empty<long>(),
                a.Values ?? Array.Empty<string>(),
                a.ScaleId)).ToList(),
            PersonalizationQuestions: request.PersonalizationQuestions?.Select(q => new ListingPersonalizationQuestionInput(
                q.QuestionText,
                q.QuestionType,
                q.Required,
                q.Instructions,
                q.MaxAllowedCharacters,
                q.Options,
                q.AddOnPrice)).ToList());

    public static OptimizeListingCommandDto ToOptimizeCommand(
        this OptimizeListingApiRequest? request,
        string resolvedShopId,
        string resolvedApiKey)
        => new(
            resolvedShopId,
            request?.Title,
            request?.Description,
            request?.Tags,
            request?.TargetKeyword,
            request?.DescriptionStyle,
            request?.FocusKeywords,
            request?.TargetBuyerPersona,
            request?.Tone,
            request?.Model,
            resolvedApiKey,
            request?.Provider);

    public static IReadOnlyList<SyncListingImageItem> ToSyncItems(this SyncListingImagesApiRequest? request)
        => (request?.Items ?? Array.Empty<SyncListingImageItemApiRequest>())
            .Select(i => new SyncListingImageItem(i.ListingImageId, i.DataUrl, i.FileName, i.Rank))
            .ToList();

    public static IReadOnlyList<UpdateImageAltTextItem> ToAltTextItems(this UpdateListingImagesAltTextApiRequest? request)
        => (request?.Items ?? Array.Empty<UpdateImageAltTextApiItem>())
            .Select(i => new UpdateImageAltTextItem(i.ListingImageId, i.Rank, i.AltText ?? string.Empty))
            .ToList();
}
