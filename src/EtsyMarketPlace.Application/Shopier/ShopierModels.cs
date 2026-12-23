namespace EtsyMarketPlace.Application.Shopier;

using System;
using System.Collections.Generic;

public static class ShopierProductTypes
{
    public const string Physical = "physical";
    public const string Digital = "digital";
}

public static class ShopierShippingPayers
{
    public const string SellerPays = "sellerPays";
    public const string BuyerPays = "buyerPays";
}

public sealed record ShopierSettingsDto(
    string ShopId,
    bool HasToken,
    string TokenMasked,
    decimal DefaultMarginPercent,
    decimal FixedShippingFeeTry,
    decimal? CustomExchangeRate,
    string DefaultShippingPayer,
    bool DefaultCustomListing,
    bool DefaultRoundTo90,
    bool IsConnected,
    DateTimeOffset? UpdatedAt);

public sealed record SaveShopierSettingsCommand(
    string ShopId,
    string? PersonalAccessToken,
    decimal DefaultMarginPercent = 0m,
    decimal FixedShippingFeeTry = 0m,
    decimal? CustomExchangeRate = null,
    string DefaultShippingPayer = ShopierShippingPayers.SellerPays,
    bool DefaultCustomListing = false,
    bool DefaultRoundTo90 = true);

public sealed record ShopierRawSettings(
    string ShopId,
    string PersonalAccessToken,
    decimal DefaultMarginPercent,
    decimal FixedShippingFeeTry,
    decimal? CustomExchangeRate,
    string DefaultShippingPayer,
    bool DefaultCustomListing,
    bool DefaultRoundTo90,
    bool IsConnected,
    DateTimeOffset? UpdatedAt);

public sealed record ShopierConnectionTestResultDto(
    bool Success,
    string Message,
    int? StatusCode = null,
    int? ProductCount = null);

public sealed record ShopierMediaItem(
    string Type,
    int Placement,
    string Url);

public sealed record ShopierPriceData(
    string Currency,
    string Price);

public sealed record ShopierCreateProductRequest(
    string Title,
    string Description,
    string Type,
    ShopierPriceData PriceData,
    int StockQuantity,
    string ShippingPayer,
    bool CustomListing,
    IReadOnlyList<ShopierMediaItem> Media);

public sealed record ShopierCreateProductResult(
    bool Success,
    string? ProductId,
    string? ProductUrl,
    int StatusCode,
    string? ErrorMessage,
    string? RawResponse = null);

public sealed record ShopierTranslationResult(
    bool Success,
    string TurkishTitle,
    string TurkishDescription,
    IReadOnlyList<string> Warnings,
    string Provider,
    string Model,
    string? ErrorMessage = null);

public sealed record ShopierExportPreviewRequest(
    string ShopId,
    string ListingId,
    decimal? MarginPercent = null,
    decimal? FixedShippingFeeTry = null,
    decimal? ExchangeRateOverride = null,
    string? ShippingPayer = null,
    bool? CustomListing = null,
    bool? RoundTo90 = null,
    string? AiModel = null,
    string? AiApiKey = null);

public sealed record ShopierExportPreviewDto(
    string ListingId,
    string OriginalTitle,
    string OriginalDescription,
    string OriginalCurrency,
    decimal OriginalPrice,
    decimal ExchangeRateUsed,
    decimal MarginPercentUsed,
    decimal FixedShippingFeeTryUsed,
    decimal CalculatedPriceTry,
    int StockQuantity,
    string TurkishTitle,
    string TurkishDescription,
    IReadOnlyList<string> Images,
    string ProductType,
    string ShippingPayer,
    bool CustomListing,
    string TranslationProvider,
    string TranslationModel,
    IReadOnlyList<string> Warnings);

public sealed record ShopierExportListingRequest(
    string ShopId,
    string ListingId,
    string? TurkishTitleOverride = null,
    string? TurkishDescriptionOverride = null,
    decimal? PriceTryOverride = null,
    int? StockQuantityOverride = null,
    decimal? MarginPercent = null,
    decimal? FixedShippingFeeTry = null,
    decimal? ExchangeRateOverride = null,
    string? ShippingPayer = null,
    bool? CustomListing = null,
    bool? RoundTo90 = null,
    string? AiModel = null,
    string? AiApiKey = null);

public sealed record ShopierExportResultDto(
    bool Success,
    string ListingId,
    string? ShopierProductId,
    string? ShopierProductUrl,
    string TurkishTitle,
    decimal ExportedPriceTry,
    int StockQuantity,
    int ImageCount,
    string Message,
    string? ErrorMessage = null,
    IReadOnlyList<string>? Warnings = null);

public sealed record ShopierBatchExportRequest(
    string ShopId,
    IReadOnlyList<string> ListingIds,
    decimal? MarginPercent = null,
    decimal? FixedShippingFeeTry = null,
    decimal? ExchangeRateOverride = null,
    string? ShippingPayer = null,
    bool? CustomListing = null,
    bool? RoundTo90 = null,
    string? AiModel = null,
    string? AiApiKey = null);

public sealed record ShopierBatchExportResultDto(
    int TotalRequested,
    int SucceededCount,
    int FailedCount,
    IReadOnlyList<ShopierExportResultDto> Results);
