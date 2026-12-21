namespace EtsyMarketPlace.Application.Shipping;

using System.Collections.Generic;

public sealed record EtsyShippingProfileDto(
    long ShippingProfileId,
    string Title,
    int? MinProcessingDays,
    int? MaxProcessingDays,
    string? ProcessingDaysDisplay,
    int? MinDeliveryDays = null,
    int? MaxDeliveryDays = null,
    string? DeliveryDaysDisplay = null,
    bool HasFreeShipping = false,
    string? OriginCountryIso = null,
    string? MailClass = null,
    string? DestinationsSummary = null,
    string? PrimaryCostDisplay = null
);

public sealed record EtsyReadinessStateDto(
    long ReadinessStateId,
    string Title,
    string? ReadinessState,
    int MinProcessingTime,
    int MaxProcessingTime,
    string ProcessingTimeUnit
);

public sealed record EtsyTaxonomyNodeItemDto(
    long Id,
    string Name,
    string Path
);

public sealed record EtsyReturnPolicyDto(
    long ReturnPolicyId,
    bool AcceptsReturns,
    bool AcceptsExchanges,
    int? ReturnDeadline,
    string Title
);

public sealed record CreateEtsyReturnPolicyCommand(
    string? ShopId,
    bool AcceptsReturns,
    bool AcceptsExchanges,
    int? ReturnDeadline
);

public sealed record CreateEtsyShippingProfileCommand(
    string? ShopId,
    string Title,
    string OriginCountryIso,
    string? OriginPostalCode,
    decimal PrimaryCost,
    decimal SecondaryCost,
    string? DestinationCountryIso,
    string? DestinationRegion,
    int MinDeliveryDays,
    int MaxDeliveryDays
);

public sealed record CreateEtsyReadinessStateCommand(
    string? ShopId,
    string ReadinessState,
    int MinProcessingTime,
    int MaxProcessingTime,
    string ProcessingTimeUnit = "days"
);
