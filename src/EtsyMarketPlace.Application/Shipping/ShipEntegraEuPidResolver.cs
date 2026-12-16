namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;

/// <summary>
/// Avrupa Birliği (AB) gümrük mevzuatı kapsamında zorunlu olan PID (Product Identifier)
/// alanlarını (M-PID, NS-PID, S-PID) çözümler.
/// El yapımı / 3D baskı barkodsuz ürünlerde resmi AB istisna kodu olan "Y081" kullanılır.
/// </summary>
public static class ShipEntegraEuPidResolver
{
    /// <summary>Standart barkodu (GTIN/EAN/UPC) bulunmayan ürünler için resmi AB gümrük istisna kodu.</summary>
    public const string NoStandardBarcodeCode = "Y081";

    private static readonly HashSet<string> EuCountryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES",
        "FI", "FR", "GR", "HR", "HU", "IE", "IT", "LT", "LU",
        "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK"
    };

    public readonly record struct ResolvedEuPid(
        string? Sku,
        string? MerchantPid,
        string? ManufacturerPid,
        string? StandardizedPid);

    public static bool IsEuCountry(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode))
        {
            return false;
        }

        return EuCountryCodes.Contains(countryCode.Trim());
    }

    public static ResolvedEuPid Resolve(
        string? countryCode,
        long listingId,
        long receiptId,
        int itemIndex = 0)
    {
        if (!IsEuCountry(countryCode))
        {
            return new ResolvedEuPid(null, null, null, null);
        }

        string suffix = listingId > 0
            ? listingId.ToString()
            : $"{Math.Max(1, receiptId)}-{itemIndex + 1}";

        string merchantPid = $"ETSY-{suffix}";
        string manufacturerPid = $"MP-{suffix}";

        return new ResolvedEuPid(
            Sku: merchantPid,
            MerchantPid: merchantPid,
            ManufacturerPid: manufacturerPid,
            StandardizedPid: NoStandardBarcodeCode);
    }
}
