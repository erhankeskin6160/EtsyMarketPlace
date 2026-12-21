namespace EtsyMarketPlace.Application.Features.Listings.Inventory;

using System.Collections.Generic;

public sealed record ListingInventoryValueOptionDto(
    long? ValueId,
    string Value
);

public sealed record ListingInventoryVariationGroupDto(
    long PropertyId,
    string PropertyName,
    long? ScaleId,
    string? ScaleName,
    IReadOnlyList<ListingInventoryValueOptionDto> Values
);

public sealed record ListingInventoryPropertyValueDto(
    long PropertyId,
    string PropertyName,
    long? ScaleId,
    string? ScaleName,
    IReadOnlyList<long> ValueIds,
    IReadOnlyList<string> Values
);

public sealed record ListingInventoryProductDto(
    long? ProductId,
    string Sku,
    string Key,
    IReadOnlyList<ListingInventoryPropertyValueDto> PropertyValues,
    decimal Price,
    int Quantity,
    bool IsEnabled,
    long? ReadinessStateId,
    long? OfferingId,
    string CurrencyCode
);

public sealed record ListingInventoryResponseDto(
    long ListingId,
    string ShopId,
    bool IsVariationListing,
    string CurrencyCode,
    decimal BasePrice,
    int TotalQuantity,
    int ActiveProductCount,
    int TotalProductCount,
    long? DefaultReadinessStateId,
    IReadOnlyList<long> PriceOnProperty,
    IReadOnlyList<long> QuantityOnProperty,
    IReadOnlyList<long> SkuOnProperty,
    IReadOnlyList<ListingInventoryVariationGroupDto> VariationGroups,
    IReadOnlyList<ListingInventoryProductDto> Products
);

public sealed record UpdateListingInventoryGroupInput(
    long? PropertyId,
    string PropertyName,
    long? ScaleId,
    IReadOnlyList<string> Values
);

public sealed record UpdateListingInventoryProductInput(
    string Key,
    decimal Price,
    int Quantity,
    bool IsEnabled,
    string? Sku = null,
    long? ReadinessStateId = null,
    IReadOnlyList<string>? Values = null
);

public sealed record UpdateListingInventoryRequestDto(
    string? ShopId,
    bool EnableVariations,
    IReadOnlyList<UpdateListingInventoryGroupInput>? Groups,
    bool PriceVariesByVariation,
    bool QuantityVariesByVariation,
    bool SkuVariesByVariation,
    decimal BasePrice,
    int BaseQuantity,
    string? BaseSku,
    long? DefaultReadinessStateId,
    IReadOnlyList<long>? PriceOnPropertyIds,
    IReadOnlyList<long>? QuantityOnPropertyIds,
    IReadOnlyList<long>? SkuOnPropertyIds,
    IReadOnlyList<UpdateListingInventoryProductInput>? Products
);

public sealed record ListingInventoryDiffSummaryDto(
    int CreatedCount,
    int UpdatedCount,
    int DisabledCount,
    int RemovedCount,
    int TotalCount
);

public sealed record UpdateListingInventoryResponseDto(
    ListingInventoryResponseDto Inventory,
    ListingInventoryDiffSummaryDto Summary,
    bool VerifiedWithGet
);
