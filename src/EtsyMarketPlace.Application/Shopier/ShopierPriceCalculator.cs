namespace EtsyMarketPlace.Application.Shopier;

using System;

public static class ShopierPriceCalculator
{
    public static decimal CalculateTryPrice(
        decimal sourcePrice,
        string sourceCurrency,
        decimal usdToTryRate,
        decimal marginPercent = 0m,
        decimal fixedShippingFeeTry = 0m,
        bool roundTo90 = true)
    {
        if (sourcePrice < 0m)
            throw new ArgumentOutOfRangeException(nameof(sourcePrice), "Kaynak fiyat negatif olamaz.");

        if (usdToTryRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(usdToTryRate), "Döviz kuru sıfırdan büyük olmalıdır.");

        var normalizedCurrency = (sourceCurrency ?? "USD").Trim().ToUpperInvariant();
        decimal baseTry = normalizedCurrency switch
        {
            "TRY" or "TL" => sourcePrice,
            "EUR" => sourcePrice * usdToTryRate * 1.09m,
            "GBP" => sourcePrice * usdToTryRate * 1.27m,
            _ => sourcePrice * usdToTryRate
        };

        var withMargin = baseTry * (1m + (marginPercent / 100m));
        var total = withMargin + Math.Max(0m, fixedShippingFeeTry);

        if (total <= 0m)
            return 0m;

        if (!roundTo90)
            return Math.Round(total, 2, MidpointRounding.AwayFromZero);

        var floored = Math.Floor(total);
        var rounded = floored + 0.90m;
        if (rounded < total)
            rounded += 1m;

        return Math.Round(rounded, 2, MidpointRounding.AwayFromZero);
    }

    public static string SanitizeTurkishTitle(string title, int maxLength = 140)
    {
        if (string.IsNullOrWhiteSpace(title))
            return string.Empty;

        var cleaned = string.Join(" ", title.Trim().Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length <= maxLength)
            return cleaned;

        var cut = cleaned.Substring(0, maxLength);
        var lastSpace = cut.LastIndexOf(' ');
        if (lastSpace > maxLength / 2)
            cut = cut.Substring(0, lastSpace);

        return cut.Trim();
    }
}
