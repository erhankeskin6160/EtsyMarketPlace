namespace EtsyMarketPlace.Application.ListingOptimization;

using System.Collections.Generic;

public sealed record ListingImageInput(
    string? DataUrl,
    string? Url,
    int Rank,
    string? AltText = null
);

public sealed record ListingAttributeInput(
    long PropertyId,
    IReadOnlyList<long> ValueIds,
    IReadOnlyList<string> Values,
    long? ScaleId = null
);

public sealed record EtsyTaxonomyPropertyOptionDto(
    long ValueId,
    string Name,
    long? ScaleId = null
);

public sealed record EtsyTaxonomyPropertyDto(
    long PropertyId,
    string Name,
    string DisplayName,
    bool IsRequired,
    bool SupportsAttributes,
    bool IsMultivalued,
    int? MaxValuesAllowed,
    IReadOnlyList<EtsyTaxonomyPropertyOptionDto> PossibleValues
);

public sealed record ListingVariationInput(
    string Key,
    decimal Price,
    int Quantity,
    bool Active,
    int? ImageRank = null
);

public sealed record EtsyVariationImageItem(
    [property: System.Text.Json.Serialization.JsonPropertyName("property_id")] long PropertyId,
    [property: System.Text.Json.Serialization.JsonPropertyName("value_id")] long ValueId,
    [property: System.Text.Json.Serialization.JsonPropertyName("image_id")] long ImageId
);

public sealed class EtsyUpdateVariationImagesRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("variation_images")]
    public required List<EtsyVariationImageItem> VariationImages { get; init; }
}

public sealed record ListingVariationGroupInput(
    string Name,
    IReadOnlyList<string> Values
);

public sealed record ListingPersonalizationQuestionInput(
    string QuestionText,
    string QuestionType,
    bool Required,
    string? Instructions = null,
    int? MaxAllowedCharacters = null,
    IReadOnlyList<string>? Options = null,
    decimal? AddOnPrice = null
);

public sealed record FastListingPublishCommand(
    string? ShopId,
    string Title,
    string Description,
    decimal Price,
    int Quantity,
    long TaxonomyId,
    long? ShippingProfileId,
    long? ReadinessStateId,
    bool IsDigital,
    IReadOnlyList<string>? Tags,
    IReadOnlyList<string>? Materials,
    string State,
    string WhoMade = "i_did",
    string WhenMade = "made_to_order",
    IReadOnlyList<ListingImageInput>? Images = null,
    IReadOnlyList<ListingVariationInput>? Variations = null,
    IReadOnlyList<ListingVariationGroupInput>? VariationGroups = null,
    long? ReturnPolicyId = null,
    bool IsPersonalizable = false,
    bool PersonalizationIsRequired = false,
    int? PersonalizationCharCountMax = null,
    string? PersonalizationInstructions = null,
    IReadOnlyList<ListingAttributeInput>? Attributes = null,
    IReadOnlyList<ListingPersonalizationQuestionInput>? PersonalizationQuestions = null
);

public sealed record FastListingPublishResult(
    bool Success,
    long ListingId,
    string Url,
    string State,
    int UploadedImages,
    int VariationsCount,
    string? VariationError,
    string Message,
    int VariationImagesCount = 0,
    int AttributesUpdatedCount = 0,
    string? AttributesWarning = null,
    int PersonalizationQuestionsCount = 0,
    string? PersonalizationWarning = null
);

public sealed record CreateDraftListingRawRequest(
    string Title,
    string Description,
    decimal Price,
    int Quantity,
    long TaxonomyId,
    string Type,
    string State,
    string WhoMade,
    string WhenMade,
    long? ShippingProfileId,
    long? ReadinessStateId,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Materials,
    long? ReturnPolicyId = null,
    bool IsPersonalizable = false,
    bool PersonalizationIsRequired = false,
    int? PersonalizationCharCountMax = null,
    string? PersonalizationInstructions = null,
    bool UseMultiplePersonalizationQuestions = false
);

public sealed class EtsyListingPersonalizationQuestionsRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("personalization_questions")]
    public required IReadOnlyList<ListingPersonalizationQuestionInput> PersonalizationQuestions { get; init; }
}

public sealed class EtsyInventoryPayload
{
    public required List<EtsyInventoryProduct> Products { get; init; }
    public required long[] PriceOnProperty { get; init; }
    public long[] QuantityOnProperty { get; init; } = [];
    public long[] SkuOnProperty { get; init; } = [];
}

public sealed class EtsyInventoryProduct
{
    public required string Sku { get; init; }
    public required List<EtsyInventoryPropertyValue> PropertyValues { get; init; }
    public required List<EtsyInventoryOffering> Offerings { get; init; }
}

public sealed class EtsyInventoryPropertyValue
{
    public required long PropertyId { get; init; }
    public required string PropertyName { get; init; }
    public long? ScaleId { get; init; }
    public long[] ValueIds { get; init; } = [];
    public required string[] Values { get; init; }
}

public sealed class EtsyInventoryOffering
{
    public required double Price { get; init; }
    public required int Quantity { get; init; }
    public required bool IsEnabled { get; init; }
    public long? ReadinessStateId { get; init; }
}
