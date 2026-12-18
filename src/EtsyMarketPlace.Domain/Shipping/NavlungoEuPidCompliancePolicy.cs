namespace EtsyMarketPlace.Domain.Shipping;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Resmî Navlungo Store API uyumluluk kuralları:
/// - 1 Kasım 2026 AB ICS2 Ürün Tanımlayıcı (PID) zorunluluğu (AB hedef ülke + &lt;= 150 EUR + doküman dışı)
/// - IOSS format doğrulaması ("IM" + 10 karakter = 12 karakter)
/// - Mağaza adresi firstLine (10-30 karakter) sınırlaması
/// </summary>
public static class NavlungoEuPidCompliancePolicy
{
    private static readonly HashSet<string> EuCountryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "HR", "CY", "CZ", "DK", "EE", "FI", "FR",
        "DE", "GR", "HU", "IE", "IT", "LV", "LT", "LU", "MT", "NL",
        "PL", "PT", "RO", "SK", "SI", "ES", "SE"
    };

    public const decimal EuIcs2ThresholdEur = 150m;
    public const decimal EuIcs2ConservativeThresholdUsd = 165m;

    public static bool IsEuDestination(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode)) return false;
        return EuCountryCodes.Contains(countryCode.Trim().ToUpperInvariant());
    }

    public static bool RequiresEuProductIdentifiers(
        string? countryCode,
        decimal totalOrderValue,
        string? currencyCode,
        string? shipmentType = "sales")
    {
        if (!IsEuDestination(countryCode))
            return false;

        string normalizedType = (shipmentType ?? string.Empty).Trim();
        if (string.Equals(normalizedType, "document", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalizedType, "documents", StringComparison.OrdinalIgnoreCase))
            return false;

        string currency = (currencyCode ?? "USD").Trim().ToUpperInvariant();
        if (currency == "EUR")
            return totalOrderValue <= EuIcs2ThresholdEur;

        if (currency == "USD")
            return totalOrderValue <= EuIcs2ConservativeThresholdUsd;

        // Diğer para birimlerinde güvenli tarafta kalarak PID gönder.
        return true;
    }

    public static void ApplyItemCompliance(
        NavlungoOrderItemDto item,
        string orderReference,
        int itemIndex,
        bool requiresEuPid)
    {
        ArgumentNullException.ThrowIfNull(item);

        string safeRef = string.IsNullOrWhiteSpace(orderReference) ? "ORD" : SanitizeIdentifier(orderReference, 40);
        string sku = SanitizeIdentifier(item.Sku, 100);
        if (string.IsNullOrWhiteSpace(sku))
        {
            sku = SanitizeIdentifier($"ETSY-{safeRef}-{itemIndex + 1}", 100);
        }
        item.Sku = sku;

        if (!requiresEuPid)
            return;

        if (string.IsNullOrWhiteSpace(item.MerchantProductIdentifier))
        {
            item.MerchantProductIdentifier = sku;
        }
        else if (item.MerchantProductIdentifier.Length > 100)
        {
            item.MerchantProductIdentifier = item.MerchantProductIdentifier[..100];
        }

        if (string.IsNullOrWhiteSpace(item.NonStandardisedManufacturerProductIdentifier) &&
            string.IsNullOrWhiteSpace(item.StandardisedManufacturerProductIdentifier))
        {
            item.NonStandardisedManufacturerProductIdentifier = SanitizeIdentifier($"MFR-{sku}", 100);
        }
    }

    public static bool IsValidIossNumber(string? iossNumber)
    {
        if (string.IsNullOrWhiteSpace(iossNumber)) return false;
        string cleaned = iossNumber.Trim().ToUpperInvariant();
        if (cleaned.Length != 12 || !cleaned.StartsWith("IM", StringComparison.Ordinal))
            return false;

        return cleaned.Skip(2).All(char.IsLetterOrDigit);
    }

    public static string TruncateLine(string? value, int maxLength = 30)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string cleaned = value.Trim();
        return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength].TrimEnd();
    }

    public static string SanitizeIdentifier(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string cleaned = new string(value.Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength];
    }
}
