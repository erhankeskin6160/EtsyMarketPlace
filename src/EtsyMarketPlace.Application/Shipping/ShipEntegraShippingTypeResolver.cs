namespace EtsyMarketPlace.Application.Shipping;

using System;

/// <summary>
/// ShipEntegra sipariş gümrük/gönderim tipi (shippingType) politikası.
/// Panelin manuel sipariş akışı alanı boş bırakır ve istekte hiç yer almaz
/// (canlı yakalama, 29.09.2026). ABD için DDP (1) canlıda doğrulandı; GB/UK için
/// sunucu DDP'yi reddeder (ERR.28050.1008: "Bu gönderi için DDP seçeneği geçerli
/// değildir"). Bu yüzden yalnızca ABD'de açıkça gönderilir; diğer ülkelerde alan
/// dışarıda bırakılır.
/// </summary>
public static class ShipEntegraShippingTypeResolver
{
    /// <summary>Ülkeye göre shippingType döndürür; null ise alan istekte yer almaz.</summary>
    public static int? Resolve(string? countryCode)
        => Resolve(countryCode, null);

    /// <summary>
    /// Ülke ve IOSS/HMRC/VOEC numarasına göre ShipEntegra shippingType döndürür:
    /// 1 = DDP (ABD), 3 = IOSS (AB + IOSS), 5 = HMRC (UK + VAT), 7 = VOEC (NO + VOEC).
    /// </summary>
    public static int? Resolve(string? countryCode, string? iossNumber)
    {
        string code = (countryCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code == "US")
        {
            return 1;
        }

        if (!string.IsNullOrWhiteSpace(iossNumber))
        {
            if (ShipEntegraEuPidResolver.IsEuCountry(code))
            {
                return 3;
            }

            if (code is "GB" or "UK")
            {
                return 5;
            }

            if (code == "NO")
            {
                return 7;
            }
        }

        return null;
    }
}
