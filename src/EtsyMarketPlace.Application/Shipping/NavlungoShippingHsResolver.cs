namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Linq;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Resmî Navlungo Shipping API v1 (POST /api/shipping/v1/rates) HS/HTS kodu çözümleyici.
/// Alıcı ABD (US) ise gömülü 23.457 kodluk resmî ABD HTSUS kataloğundan
/// (<see cref="ShipEntegraHsCodeCatalog"/>) geçerli bir 10 haneli yaprak kod (örn. 3926.40.00.90)
/// çözer; böylece "Invalid gtip codes:3926400000 are exist" (400) hatasını önler.
/// ABD dışı ülkelerde 12 haneli TR GTİP üretir.
/// </summary>
public static class NavlungoShippingHsResolver
{
    public const string DefaultUsLeafCode = "3926.40.00.90";

    public static string Resolve(string? rawHsCode, string? receiverCountryCode)
    {
        string country = string.IsNullOrWhiteSpace(receiverCountryCode)
            ? "US"
            : receiverCountryCode.Trim().ToUpperInvariant();

        if (!string.Equals(country, "US", StringComparison.Ordinal))
        {
            return NavlungoShippingFormatHelper.FormatHsCode(rawHsCode, country);
        }

        string digits = new string((rawHsCode ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length < 4)
        {
            return DefaultUsLeafCode;
        }

        string tenDigits = digits.Length >= 10 ? digits[..10] : digits.PadRight(10, '0');
        string formatted10 = $"{tenDigits[..4]}.{tenDigits[4..6]}.{tenDigits[6..8]}.{tenDigits[8..10]}";

        // 1. Birebir geçerli 10 haneli ABD HTS yaprak kodu ise aynen kullan
        if (ShipEntegraHsCodeCatalog.IsUsCode(formatted10))
        {
            return formatted10;
        }

        // 2. Aynı 8 haneli alt başlık altındaki geçerli 10 haneli yaprak kod (örn. 3926.40.00.* -> 3926.40.00.90)
        string prefix8 = $"{tenDigits[..4]}.{tenDigits[4..6]}.{tenDigits[6..8]}.";
        string? leaf8 = FindBestTenDigitLeaf(prefix8);
        if (leaf8 != null)
        {
            return leaf8;
        }

        // 3. Aynı 6 haneli pozisyon altındaki geçerli 10 haneli yaprak kod (örn. 3926.40.*)
        string prefix6 = $"{tenDigits[..4]}.{tenDigits[4..6]}.";
        string? leaf6 = FindBestTenDigitLeaf(prefix6);
        if (leaf6 != null)
        {
            return leaf6;
        }

        // 4. Katalogda 10 haneli alt yaprağı olmayan doğrudan geçerli 8 haneli kod
        string? normalized = ShipEntegraHsCodeCatalog.NormalizeForUs(digits);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            return normalized;
        }

        // 5. Aynı 4 haneli fasıl altındaki geçerli 10 haneli yaprak kod
        string prefix4 = $"{tenDigits[..4]}.";
        string? leaf4 = FindBestTenDigitLeaf(prefix4);
        if (leaf4 != null)
        {
            return leaf4;
        }

        return DefaultUsLeafCode;
    }

    private static string? FindBestTenDigitLeaf(string dottedPrefix)
    {
        // US HTSUS'ta en yüksek istatistik son eki (.90 / .89) neredeyse her zaman "Other" (Diğer) genel yaprak kodudur.
        return ShipEntegraHsCodeCatalog.AllUsCodes
            .Where(c => c.Length == 13 && c.StartsWith(dottedPrefix, StringComparison.Ordinal))
            .OrderByDescending(c => c, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
