namespace EtsyMarketPlace.Application.ListingOptimization.PreFlight;

using System;
using System.Collections.Generic;

public enum PreFlightDecision
{
    Allow = 0,
    Review = 1,
    Block = 2
}

public sealed record PreFlightListingInput(
    string Title,
    string? Description,
    IReadOnlyList<string>? Tags,
    IReadOnlyList<string>? Materials = null,
    string? Category = null,
    string? TargetKeyword = null,
    decimal? PriceUsd = null,
    decimal? ProductCostUsd = null,
    decimal? ShippingCostUsd = null,
    decimal DiscountPercent = 0m,
    string SellerCountry = "TR",
    IReadOnlyList<string>? ShopForbiddenKeywords = null,
    bool AcknowledgeRiskOverride = false);

public sealed record PreFlightMarginAnalysis(
    decimal SalePriceUsd,
    decimal DiscountPercent,
    decimal EffectivePriceUsd,
    decimal TotalCostUsd,
    bool HasCostData,
    decimal StandardFeesUsd,
    decimal StandardNetProfitUsd,
    decimal WorstCaseOffsiteAdsFeeUsd,
    decimal WorstCaseNetProfitUsd,
    decimal MinimumBreakEvenPriceUsd,
    bool IsWorstCaseProfitable);

public sealed record PreFlightEvaluationResult(
    PreFlightDecision Decision,
    bool CanProceed,
    bool RequiresOverride,
    int IpRiskScore,
    int SeoScore,
    PreFlightMarginAnalysis? Margin,
    IReadOnlyList<string> BlockReasons,
    IReadOnlyList<string> ReviewWarnings,
    IReadOnlyList<string> Issues);

public sealed record ListingRevisionSnapshotDto(
    long Id,
    string ShopId,
    long ListingId,
    string Source,
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Materials,
    decimal? PriceUsd,
    int? Quantity,
    DateTimeOffset CreatedAtUtc);

public sealed record SaveListingRevisionSnapshotRequest(
    string ShopId,
    long ListingId,
    string? OwnerUserId,
    string Source,
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Materials,
    decimal? PriceUsd = null,
    int? Quantity = null);
