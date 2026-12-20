namespace EtsyMarketPlace.Application.ListingOptimization;

using System;
using System.Collections.Generic;
using System.Linq;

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
    string? PersonalizationWarning = null,
    string? ActivationWarning = null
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
    public required IReadOnlyList<EtsyPersonalizationQuestionPayload> PersonalizationQuestions { get; init; }
}

public sealed class EtsyPersonalizationOptionPayload
{
    [System.Text.Json.Serialization.JsonPropertyName("label")]
    public required string Label { get; init; }
}

/// <summary>
/// Etsy updateListingPersonalization wire format. Etsy expects dropdown options as
/// <c>[{ "label": "..." }]</c> objects (not plain strings), forbids instructions on dropdowns,
/// and limits question_text to 45, instructions to 120 and dropdown labels to 20 characters.
/// </summary>
public sealed class EtsyPersonalizationQuestionPayload
{
    public const int MaxQuestionTextLength = 45;
    public const int MaxInstructionsLength = 120;
    public const int MaxDropdownLabelLength = 20;

    [System.Text.Json.Serialization.JsonPropertyName("question_text")]
    public required string QuestionText { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("question_type")]
    public required string QuestionType { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("required")]
    public bool Required { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("instructions")]
    public string? Instructions { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("max_allowed_characters")]
    public int? MaxAllowedCharacters { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("options")]
    public IReadOnlyList<EtsyPersonalizationOptionPayload>? Options { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("add_on_price")]
    public decimal? AddOnPrice { get; init; }

    public static EtsyPersonalizationQuestionPayload FromInput(ListingPersonalizationQuestionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var isDropdown = string.Equals(input.QuestionType, "dropdown", StringComparison.OrdinalIgnoreCase);
        var text = Truncate(input.QuestionText?.Trim() ?? string.Empty, MaxQuestionTextLength);

        if (isDropdown)
        {
            var labels = (input.Options ?? Array.Empty<string>())
                .Select(o => Truncate(o?.Trim() ?? string.Empty, MaxDropdownLabelLength))
                .Where(o => o.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(o => new EtsyPersonalizationOptionPayload { Label = o })
                .ToList();

            return new EtsyPersonalizationQuestionPayload
            {
                QuestionText = text,
                QuestionType = "dropdown",
                Required = input.Required,
                Instructions = null,
                MaxAllowedCharacters = null,
                Options = labels,
                AddOnPrice = null
            };
        }

        var instructions = string.IsNullOrWhiteSpace(input.Instructions)
            ? null
            : Truncate(input.Instructions.Trim(), MaxInstructionsLength);

        return new EtsyPersonalizationQuestionPayload
        {
            QuestionText = text,
            QuestionType = "text_input",
            Required = input.Required,
            Instructions = instructions,
            MaxAllowedCharacters = Math.Clamp(input.MaxAllowedCharacters ?? 256, 1, 1024),
            Options = null,
            // Etsy only accepts add_on_price on optional text_input questions.
            AddOnPrice = input.Required ? null : input.AddOnPrice
        };
    }

    private static string Truncate(string value, int max) =>
        value.Length > max ? value[..max].TrimEnd() : value;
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
