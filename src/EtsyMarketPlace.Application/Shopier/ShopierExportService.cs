namespace EtsyMarketPlace.Application.Shopier;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;

public sealed class ShopierExportService : IShopierExportService
{
    private readonly IEtsyListingService _etsyListingService;
    private readonly IShopierListingTranslator _translator;
    private readonly IShopierSettingsStore _settingsStore;
    private readonly IShopierApiClient _shopierApiClient;
    private readonly Func<CancellationToken, Task<decimal>> _exchangeRateResolver;

    public ShopierExportService(
        IEtsyListingService etsyListingService,
        IShopierListingTranslator translator,
        IShopierSettingsStore settingsStore,
        IShopierApiClient shopierApiClient,
        Func<CancellationToken, Task<decimal>>? exchangeRateResolver = null)
    {
        _etsyListingService = etsyListingService ?? throw new ArgumentNullException(nameof(etsyListingService));
        _translator = translator ?? throw new ArgumentNullException(nameof(translator));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _shopierApiClient = shopierApiClient ?? throw new ArgumentNullException(nameof(shopierApiClient));
        _exchangeRateResolver = exchangeRateResolver ?? ResolveLiveUsdTryRateAsync;
    }

    public async Task<ShopierExportPreviewDto> PreviewAsync(
        ShopierExportPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = await _settingsStore.GetRawSettingsAsync(request.ShopId, cancellationToken);
        var listing = await FindListingAsync(request.ShopId, request.ListingId, cancellationToken);

        var exchangeRate = await ResolveExchangeRateAsync(request.ExchangeRateOverride, settings.CustomExchangeRate, cancellationToken);
        var marginPercent = request.MarginPercent ?? settings.DefaultMarginPercent;
        var fixedShippingTry = request.FixedShippingFeeTry ?? settings.FixedShippingFeeTry;
        var roundTo90 = request.RoundTo90 ?? settings.DefaultRoundTo90;
        var shippingPayer = NormalizeShippingPayer(request.ShippingPayer ?? settings.DefaultShippingPayer);
        var customListing = request.CustomListing ?? settings.DefaultCustomListing;

        var translation = await _translator.TranslateToTurkishAsync(
            request.ShopId,
            listing.Title,
            listing.Description,
            listing.Tags,
            request.AiModel,
            request.AiApiKey,
            cancellationToken);

        if (!translation.Success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(translation.ErrorMessage)
                    ? "İlan Türkçe'ye çevrilemedi. Lütfen AI ayarlarınızı ve API anahtarınızı kontrol edin."
                    : translation.ErrorMessage);
        }

        var sourcePrice = listing.PriceAmount > 0m ? listing.PriceAmount : listing.Price;
        var sourceCurrency = !string.IsNullOrWhiteSpace(listing.CurrencyCode) ? listing.CurrencyCode : listing.Currency;
        var calculatedPriceTry = ShopierPriceCalculator.CalculateTryPrice(
            sourcePrice,
            sourceCurrency,
            exchangeRate,
            marginPercent,
            fixedShippingTry,
            roundTo90);

        var images = BuildImageList(listing);

        return new ShopierExportPreviewDto(
            ListingId: listing.ListingId,
            OriginalTitle: listing.Title,
            OriginalDescription: listing.Description,
            OriginalCurrency: sourceCurrency,
            OriginalPrice: sourcePrice,
            ExchangeRateUsed: exchangeRate,
            MarginPercentUsed: marginPercent,
            FixedShippingFeeTryUsed: fixedShippingTry,
            CalculatedPriceTry: calculatedPriceTry,
            StockQuantity: Math.Max(0, listing.Quantity),
            TurkishTitle: ShopierPriceCalculator.SanitizeTurkishTitle(translation.TurkishTitle),
            TurkishDescription: translation.TurkishDescription.Trim(),
            Images: images,
            ProductType: ShopierProductTypes.Physical,
            ShippingPayer: shippingPayer,
            CustomListing: customListing,
            TranslationProvider: translation.Provider,
            TranslationModel: translation.Model,
            Warnings: translation.Warnings);
    }

    public async Task<ShopierExportResultDto> ExportListingAsync(
        ShopierExportListingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = await _settingsStore.GetRawSettingsAsync(request.ShopId, cancellationToken);
        if (string.IsNullOrWhiteSpace(settings.PersonalAccessToken))
        {
            return new ShopierExportResultDto(
                Success: false,
                ListingId: request.ListingId,
                ShopierProductId: null,
                ShopierProductUrl: null,
                TurkishTitle: string.Empty,
                ExportedPriceTry: 0m,
                StockQuantity: 0,
                ImageCount: 0,
                Message: "Shopier Personal Access Token (PAT) kayıtlı değil.",
                ErrorMessage: "Önce Shopier bağlantı ayarlarından Personal Access Token (PAT) kaydedin.");
        }

        var listing = await FindListingAsync(request.ShopId, request.ListingId, cancellationToken);
        var warnings = new List<string>();

        string turkishTitle;
        string turkishDescription;
        if (!string.IsNullOrWhiteSpace(request.TurkishTitleOverride) &&
            !string.IsNullOrWhiteSpace(request.TurkishDescriptionOverride))
        {
            turkishTitle = ShopierPriceCalculator.SanitizeTurkishTitle(request.TurkishTitleOverride);
            turkishDescription = request.TurkishDescriptionOverride.Trim();
        }
        else
        {
            var translation = await _translator.TranslateToTurkishAsync(
                request.ShopId,
                listing.Title,
                listing.Description,
                listing.Tags,
                request.AiModel,
                request.AiApiKey,
                cancellationToken);

            if (!translation.Success)
            {
                return new ShopierExportResultDto(
                    Success: false,
                    ListingId: listing.ListingId,
                    ShopierProductId: null,
                    ShopierProductUrl: null,
                    TurkishTitle: string.Empty,
                    ExportedPriceTry: 0m,
                    StockQuantity: Math.Max(0, listing.Quantity),
                    ImageCount: 0,
                    Message: "Türkçe çeviri başarısız olduğu için aktarım durduruldu.",
                    ErrorMessage: translation.ErrorMessage ?? "AI çeviri yanıtı alınamadı.");
            }

            turkishTitle = !string.IsNullOrWhiteSpace(request.TurkishTitleOverride)
                ? ShopierPriceCalculator.SanitizeTurkishTitle(request.TurkishTitleOverride)
                : ShopierPriceCalculator.SanitizeTurkishTitle(translation.TurkishTitle);
            turkishDescription = !string.IsNullOrWhiteSpace(request.TurkishDescriptionOverride)
                ? request.TurkishDescriptionOverride.Trim()
                : translation.TurkishDescription.Trim();
            warnings.AddRange(translation.Warnings);
        }

        decimal priceTry;
        if (request.PriceTryOverride.HasValue && request.PriceTryOverride.Value > 0m)
        {
            priceTry = Math.Round(request.PriceTryOverride.Value, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            var exchangeRate = await ResolveExchangeRateAsync(request.ExchangeRateOverride, settings.CustomExchangeRate, cancellationToken);
            var sourcePrice = listing.PriceAmount > 0m ? listing.PriceAmount : listing.Price;
            var sourceCurrency = !string.IsNullOrWhiteSpace(listing.CurrencyCode) ? listing.CurrencyCode : listing.Currency;
            priceTry = ShopierPriceCalculator.CalculateTryPrice(
                sourcePrice,
                sourceCurrency,
                exchangeRate,
                request.MarginPercent ?? settings.DefaultMarginPercent,
                request.FixedShippingFeeTry ?? settings.FixedShippingFeeTry,
                request.RoundTo90 ?? settings.DefaultRoundTo90);
        }

        var stockQuantity = Math.Max(0, request.StockQuantityOverride ?? listing.Quantity);
        var shippingPayer = NormalizeShippingPayer(request.ShippingPayer ?? settings.DefaultShippingPayer);
        var customListing = request.CustomListing ?? settings.DefaultCustomListing;

        var imageUrls = BuildImageList(listing);
        var mediaItems = imageUrls
            .Take(5)
            .Select((url, idx) => new ShopierMediaItem("image", idx + 1, url))
            .ToList();

        var createPayload = new ShopierCreateProductRequest(
            Title: turkishTitle,
            Description: turkishDescription,
            Type: ShopierProductTypes.Physical,
            PriceData: new ShopierPriceData(
                Currency: "TRY",
                Price: priceTry.ToString("0.00", CultureInfo.InvariantCulture)),
            StockQuantity: stockQuantity,
            ShippingPayer: shippingPayer,
            CustomListing: customListing,
            Media: mediaItems);

        var apiResult = await _shopierApiClient.CreateProductAsync(
            settings.PersonalAccessToken,
            createPayload,
            cancellationToken);

        if (!apiResult.Success)
        {
            return new ShopierExportResultDto(
                Success: false,
                ListingId: listing.ListingId,
                ShopierProductId: apiResult.ProductId,
                ShopierProductUrl: apiResult.ProductUrl,
                TurkishTitle: turkishTitle,
                ExportedPriceTry: priceTry,
                StockQuantity: stockQuantity,
                ImageCount: mediaItems.Count,
                Message: "Shopier API ürün oluşturma isteği başarısız oldu.",
                ErrorMessage: apiResult.ErrorMessage ?? $"HTTP {apiResult.StatusCode}",
                Warnings: warnings);
        }

        return new ShopierExportResultDto(
            Success: true,
            ListingId: listing.ListingId,
            ShopierProductId: apiResult.ProductId,
            ShopierProductUrl: apiResult.ProductUrl,
            TurkishTitle: turkishTitle,
            ExportedPriceTry: priceTry,
            StockQuantity: stockQuantity,
            ImageCount: mediaItems.Count,
            Message: "Ürün Türkçe'ye çevrilip Shopier'e başarıyla yüklendi.",
            Warnings: warnings);
    }

    public async Task<ShopierBatchExportResultDto> ExportBatchAsync(
        ShopierBatchExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ids = (request.ListingIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var results = new List<ShopierExportResultDto>(ids.Count);
        foreach (var listingId in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var itemResult = await ExportListingAsync(
                    new ShopierExportListingRequest(
                        ShopId: request.ShopId,
                        ListingId: listingId,
                        MarginPercent: request.MarginPercent,
                        FixedShippingFeeTry: request.FixedShippingFeeTry,
                        ExchangeRateOverride: request.ExchangeRateOverride,
                        ShippingPayer: request.ShippingPayer,
                        CustomListing: request.CustomListing,
                        RoundTo90: request.RoundTo90,
                        AiModel: request.AiModel,
                        AiApiKey: request.AiApiKey),
                    cancellationToken);
                results.Add(itemResult);
            }
            catch (Exception ex)
            {
                results.Add(new ShopierExportResultDto(
                    Success: false,
                    ListingId: listingId,
                    ShopierProductId: null,
                    ShopierProductUrl: null,
                    TurkishTitle: string.Empty,
                    ExportedPriceTry: 0m,
                    StockQuantity: 0,
                    ImageCount: 0,
                    Message: "Aktarım sırasında beklenmeyen hata oluştu.",
                    ErrorMessage: ex.Message));
            }
        }

        var succeeded = results.Count(r => r.Success);
        return new ShopierBatchExportResultDto(
            TotalRequested: ids.Count,
            SucceededCount: succeeded,
            FailedCount: results.Count - succeeded,
            Results: results);
    }

    private async Task<ShopListingItemDto> FindListingAsync(string shopId, string listingId, CancellationToken ct)
    {
        var items = await _etsyListingService.GetShopListingsAsync(shopId, limit: 100, ct);
        var match = items.FirstOrDefault(i => string.Equals(i.ListingId, listingId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            throw new InvalidOperationException($"Aktif Etsy ilanları arasında '{listingId}' kimlikli ilan bulunamadı.");
        }
        return match;
    }

    private async Task<decimal> ResolveExchangeRateAsync(
        decimal? requestOverride,
        decimal? savedCustomRate,
        CancellationToken ct)
    {
        if (requestOverride.HasValue && requestOverride.Value > 0m)
            return requestOverride.Value;

        if (savedCustomRate.HasValue && savedCustomRate.Value > 0m)
            return savedCustomRate.Value;

        return await _exchangeRateResolver(ct);
    }

    private static async Task<decimal> ResolveLiveUsdTryRateAsync(CancellationToken ct)
    {
        var today = DateTime.UtcNow.Date;
        await HistoricalExchangeRateProvider.HydrateRatesForDatesAsync([today], ct);
        return HistoricalExchangeRateProvider.GetRateForDate(today);
    }

    private static IReadOnlyList<string> BuildImageList(ShopListingItemDto listing)
    {
        var urls = new List<string>();
        if (listing.Images != null)
        {
            foreach (var img in listing.Images)
            {
                if (!string.IsNullOrWhiteSpace(img) && img.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    urls.Add(img.Trim());
            }
        }

        if (urls.Count == 0 && !string.IsNullOrWhiteSpace(listing.PrimaryImageUrl) && listing.PrimaryImageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            urls.Add(listing.PrimaryImageUrl.Trim());
        }

        if (urls.Count == 0 && !string.IsNullOrWhiteSpace(listing.Thumbnail) && listing.Thumbnail.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            urls.Add(listing.Thumbnail.Trim());
        }

        return urls.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string NormalizeShippingPayer(string? value)
    {
        return string.Equals(value?.Trim(), ShopierShippingPayers.BuyerPays, StringComparison.OrdinalIgnoreCase)
            ? ShopierShippingPayers.BuyerPays
            : ShopierShippingPayers.SellerPays;
    }
}
