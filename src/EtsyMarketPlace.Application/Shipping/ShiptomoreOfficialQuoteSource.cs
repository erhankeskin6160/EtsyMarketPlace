namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Ship to More tekliflerini RESMÎ API'den alan kaynak.
///
/// Eski yol (çerezle web panelini kazıma) yerine <c>POST /v1/prices/calculate</c> kullanır:
/// böylece fiyatlar gerçek <c>provider_slug</c> / <c>service_slug</c> çiftleriyle gelir ve
/// gönderi oluşturma adımı bu slug'larla çalışabilir.
///
/// Anahtar girilmemişse <strong>boş liste</strong> döner — uydurma fiyat üretilmez.
/// </summary>
public sealed class ShiptomoreOfficialQuoteSource
{
    private readonly IShiptomoreOfficialApi _api;

    public ShiptomoreOfficialQuoteSource(IShiptomoreOfficialApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    /// <summary>Kimlik bilgisi tanımlı mı? Değilse arayüz "teklif alınamadı" demeli.</summary>
    public bool IsAvailable => _api.HasCredentials;

    public async Task<List<ShiptomoreQuoteOffer>> GetQuotesAsync(
        ShiptomoreQuoteRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_api.HasCredentials)
        {
            return new List<ShiptomoreQuoteOffer>();
        }

        string packageType = string.IsNullOrWhiteSpace(request.PackageType)
            ? "custom"
            : request.PackageType.Trim().ToLowerInvariant();

        string? resolvedHsCode = null;
        if (!string.Equals(packageType, "document", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.HsCode))
        {
            try
            {
                var resolution = await ShiptomoreHsCodeResolver
                    .ResolveAsync(request.HsCode, _api, cancellationToken)
                    .ConfigureAwait(false);
                resolvedHsCode = resolution.IsResolved ? resolution.Code : string.Empty;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                resolvedHsCode = string.Empty;
            }
        }

        var priceRequest = BuildPriceRequest(request, resolvedHsCode);

        var options = await _api.CalculatePricesAsync(priceRequest, cancellationToken).ConfigureAwait(false);

        return options
            .Where(o => !string.IsNullOrWhiteSpace(o.ProviderSlug) && !string.IsNullOrWhiteSpace(o.ServiceSlug))
            .Select(MapToOffer)
            .ToList();
    }

    /// <summary>Paket bağlamını resmî fiyat isteğine çevirir (saf, test edilebilir).</summary>
    public static ShiptomorePriceRequest BuildPriceRequest(ShiptomoreQuoteRequest request, string? resolvedHsCode = null)
    {
        string packageType = string.IsNullOrWhiteSpace(request.PackageType)
            ? "custom"
            : request.PackageType.Trim().ToLowerInvariant();
        bool isDocument = string.Equals(packageType, "document", StringComparison.OrdinalIgnoreCase);

        List<ShiptomoreProductLine>? productLines = null;
        if (!isDocument)
        {
            int itemQty = request.ProductQuantity > 0 ? request.ProductQuantity : 1;
            decimal unitPrice = request.UnitDeclaredValueUsd > 0m
                ? Math.Round(request.UnitDeclaredValueUsd, 2)
                : (request.DeclaredValueUsd > 0m
                    ? Math.Round(request.DeclaredValueUsd / itemQty, 2)
                    : 1.00m);

            if (unitPrice <= 0m)
            {
                unitPrice = 1.00m;
            }

            string? hsCode = resolvedHsCode != null
                ? (string.IsNullOrWhiteSpace(resolvedHsCode) ? null : resolvedHsCode.Trim())
                : (string.IsNullOrWhiteSpace(request.HsCode) ? null : request.HsCode.Trim());

            string countryNormalized = (request.ToCountry ?? string.Empty).Trim().ToUpperInvariant();
            string euCheckCountry = countryNormalized == "EL" ? "GR" : countryNormalized;
            var euPid = ShipEntegraEuPidResolver.Resolve(euCheckCountry, 0, 1, 0);

            productLines = new List<ShiptomoreProductLine>
            {
                new()
                {
                    Description = string.IsNullOrWhiteSpace(request.ProductDescription)
                        ? "E-Commerce Product"
                        : request.ProductDescription.Trim(),
                    Qty = itemQty,
                    UnitPrice = unitPrice,
                    OriginCountryCode = string.IsNullOrWhiteSpace(request.FromCountry)
                        ? "TR"
                        : request.FromCountry.Trim().ToUpperInvariant(),
                    HsCode = hsCode,
                    Sku = euPid.Sku,
                    ManufacturerCode = euPid.ManufacturerPid
                }
            };
        }

        return new()
        {
            CountryCode = (request.ToCountry ?? string.Empty).Trim().ToUpperInvariant(),
            PackageType = packageType,
            ShipmentType = "sale",
            IncotermCode = isDocument ? null : (request.IsDdp ? "DDP" : "DAP"),
            ProductCurrency = isDocument ? null : "USD",
            CollectIdNumber = string.IsNullOrWhiteSpace(request.IossNumber) ? null : request.IossNumber.Trim(),
            Parcels = new List<ShiptomoreParcelDimensions>
            {
                new()
                {
                    Weight = request.WeightKg > 0 ? request.WeightKg : 0.4,
                    Height = request.HeightCm > 0 ? request.HeightCm : 10,
                    Width = request.WidthCm > 0 ? request.WidthCm : 15,
                    Length = request.LengthCm > 0 ? request.LengthCm : 20,
                    Qty = request.Quantity > 0 ? request.Quantity : 1
                }
            },
            ProductLines = productLines
        };
    }

    /// <summary>Fiyat seçeneğini kokpitin beklediği teklif biçimine çevirir.</summary>
    public static ShiptomoreQuoteOffer MapToOffer(ShiptomorePriceOption option)
    {
        if (option.Pricing != null)
        {
            decimal freight = option.Pricing.FreightPrice > 0m ? option.Pricing.FreightPrice : option.Price;
            decimal total = option.Pricing.TotalPrice > 0m ? option.Pricing.TotalPrice : option.Price;
            decimal chargesTotal = option.Pricing.Charges is { Count: > 0 }
                ? option.Pricing.Charges.Sum(c => c.Price)
                : Math.Max(0m, total - freight);
            string? chargeSummary = option.Pricing.Charges is { Count: > 0 }
                ? string.Join(" + ", option.Pricing.Charges
                    .Select(c => string.IsNullOrWhiteSpace(c.Name) ? c.Type : c.Name.Trim())
                    .Where(n => !string.IsNullOrWhiteSpace(n)))
                : null;

            return new ShiptomoreQuoteOffer
            {
                Carrier = option.ProviderSlug,
                ServiceName = option.ServiceSlug,
                DeliveryEstimate = string.Empty,
                Price = freight,
                TotalPrice = total,
                DdpFeeUsd = Math.Max(0m, chargesTotal),
                DdpFeeName = string.IsNullOrWhiteSpace(chargeSummary) ? null : chargeSummary,
                ApiDiscountUsd = option.Pricing.Discount,
                HasOfficialPricingBreakdown = true,
                Currency = string.IsNullOrWhiteSpace(option.Pricing.Currency)
                    ? (string.IsNullOrWhiteSpace(option.Currency) ? "USD" : option.Currency)
                    : option.Pricing.Currency,
                CurrencySymbol = "$",
                BillableWeight = option.BillingWeight,
                Note = "Ship to More API (canlı)",
                IsMemberRate = true
            };
        }

        return new ShiptomoreQuoteOffer
        {
            Carrier = option.ProviderSlug,
            ServiceName = option.ServiceSlug,
            DeliveryEstimate = string.Empty, // resmî fiyat yanıtı teslim süresi döndürmüyor
            Price = option.Price,
            Currency = string.IsNullOrWhiteSpace(option.Currency) ? "USD" : option.Currency,
            CurrencySymbol = "$",
            BillableWeight = option.BillingWeight,
            Note = "Ship to More API (canlı)",
            IsMemberRate = true
        };
    }
}
