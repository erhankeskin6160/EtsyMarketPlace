using System;
using EtsyMarketPlace.Domain.Shipping;

namespace EtsyMarketPlace.Application.Shipping;

/// <summary>
/// Kargo taşıyıcı adı eşleştirme, DDP işlem bedeli çözümleme ve gümrük vergisi kırılım hesaplayıcısı.
/// </summary>
public static class CarrierCustomsAndNamingHelper
{
    public static string ResolveProviderName(string? carrierKey)
    {
        string k = (carrierKey ?? string.Empty).Trim().ToLowerInvariant();
        if (k.Contains("shipentegra")) return "ShipEntegra";
        if (k.Contains("aras")) return "Aras Global";
        if (k.Contains("shiptomore")) return "Shiptomore";
        if (k.Contains("navlungo")) return "Navlungo";
        return carrierKey ?? string.Empty;
    }

    public static string MapCarrierNameForEtsy(string carrierKey, string subCarrier)
    {
        string sub = (subCarrier ?? string.Empty).Trim().ToLowerInvariant();
        if (sub.Contains("fedex")) return "FedEx";
        if (sub.Contains("ups")) return "UPS";
        if (sub.Contains("dhl")) return "DHL";
        if (sub.Contains("usps")) return "USPS";
        if (sub.Contains("widect") || sub.Contains("aras")) return "Aras Cargo";
        if (carrierKey.Contains("shipentegra")) return "ShipEntegra";
        if (carrierKey.Contains("shiptomore")) return "Ship to More";
        return !string.IsNullOrWhiteSpace(subCarrier) ? subCarrier : "Other";
    }

    public static (decimal FeeUsd, decimal? ListFeeUsd, string Label) ResolveCarrierDdpProcessingFee(
        string carrierKey,
        string? subCarrier,
        string? serviceCode,
        ShiptomoreQuoteOffer? stmOffer = null,
        decimal navDdpFeeUsd = 0m,
        decimal declaredTotalUsd = 1m,
        decimal generalDutyRatePercent = 0m,
        decimal additionalDutyRatePercent = 0m)
    {
        if (carrierKey == "navlungo" && navDdpFeeUsd > 0m)
        {
            decimal expectedTax = Math.Round(declaredTotalUsd * (generalDutyRatePercent / 100m), 2, MidpointRounding.AwayFromZero)
                                + Math.Round(declaredTotalUsd * (additionalDutyRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
            decimal inferredProcessing = Math.Round(Math.Max(0m, navDdpFeeUsd - expectedTax), 2, MidpointRounding.AwayFromZero);
            string navLbl = (subCarrier ?? string.Empty).Contains("widect", StringComparison.OrdinalIgnoreCase)
                ? "Navlungo DDP Hizmeti (Widect)"
                : "Navlungo DDP Hizmeti (Express)";
            return (inferredProcessing, null, navLbl);
        }

        if (stmOffer != null && stmOffer.DdpFeeUsd > 0m)
        {
            decimal? listFee = stmOffer.DdpFeeUnDiscountedUsd.HasValue && stmOffer.DdpFeeUnDiscountedUsd.Value > stmOffer.DdpFeeUsd
                ? Math.Round(stmOffer.DdpFeeUnDiscountedUsd.Value, 2)
                : null;
            string label = !string.IsNullOrWhiteSpace(stmOffer.DdpFeeName)
                ? stmOffer.DdpFeeName!
                : "DDP Taşıyıcı İşlem Bedeli";
            return (Math.Round(stmOffer.DdpFeeUsd, 2), listFee, label);
        }

        string sub = $"{subCarrier} {serviceCode}".ToLowerInvariant();
        if (carrierKey == "aras")
        {
            // panel.arasglobalcargo.com Step 5 (Gönderici Öder / DDP) canlı kalibrasyonu:
            // Gümrük İşlem Bedeli ($1.50 Widect / $2.50 Express) + Yoğun Dönem Ücreti ($1.00) + Aras Global Hizmet Bedeli ($0.25)
            if (sub.Contains("widect") || sub.Contains("eco"))
                return (2.75m, null, "Aras DDP ($1.50) + Yoğun Dönem ($1.00) + Hizmet ($0.25)");
            return (3.75m, null, "Aras DDP ($2.50) + Yoğun Dönem ($1.00) + Hizmet ($0.25)");
        }

        if (carrierKey == "navlungo")
        {
            if (sub.Contains("widect") || sub.Contains("eco"))
                return (1.50m, null, "Navlungo DDP Hizmeti (Widect)");
            return (4.50m, null, "Navlungo DDP Hizmeti (Express)");
        }

        if (sub.Contains("fedex"))
        {
            decimal? fedexList = carrierKey == "shiptomore" ? 4.50m : null;
            return (2.50m, fedexList, "DDP Taşıyıcı İşlem Bedeli (FedEx)");
        }

        if (sub.Contains("widect") || sub.Contains("eco"))
            return (0.45m, null, "DDP Ücreti (Widect)");

        if (sub.Contains("ups") || sub.Contains("dhl") || sub.Contains("express"))
            return (1.45m, null, "DDP Taşıyıcı İşlem Bedeli (Express)");

        return (1.45m, null, "DDP Taşıyıcı İşlem Bedeli");
    }

    public static void ApplyCustomsBreakdownToQuote(
        UnifiedCarrierQuoteDto quote,
        decimal declaredTotalUsd,
        string hsCode,
        decimal generalRatePercent,
        decimal additionalRatePercent,
        string additionalHtsCode,
        decimal processingFeeUsd,
        decimal? processingFeeListUsd,
        string processingFeeLabel,
        string customsSourceBadge,
        decimal usdTry)
    {
        decimal generalDutyUsd = Math.Round(declaredTotalUsd * (generalRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
        decimal additionalDutyUsd = Math.Round(declaredTotalUsd * (additionalRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
        decimal taxSubtotal = Math.Round(generalDutyUsd + additionalDutyUsd, 2);
        decimal fastCustomsUsd = Math.Round(taxSubtotal + processingFeeUsd, 2);
        decimal grandTotalUsd = Math.Round(quote.PriceUsd + fastCustomsUsd, 2);

        quote.HasCustomsBreakdown = true;
        quote.CustomsSourceBadge = customsSourceBadge;
        quote.DeclaredValueUsd = declaredTotalUsd;
        quote.HsCode = hsCode;
        quote.GeneralDutyRatePercent = Math.Round(generalRatePercent, 2);
        quote.GeneralDutyUsd = generalDutyUsd;
        quote.AdditionalDutyRatePercent = Math.Round(additionalRatePercent, 2);
        quote.AdditionalDutyUsd = additionalDutyUsd;
        quote.AdditionalDutyHtsCode = additionalHtsCode;
        quote.TaxAndDutySubtotalUsd = taxSubtotal;
        quote.CarrierProcessingFeeUsd = Math.Round(processingFeeUsd, 2);
        quote.CarrierProcessingFeeLabel = processingFeeLabel;
        quote.CarrierProcessingFeeListUsd = processingFeeListUsd;
        quote.FastCustomsPaymentUsd = fastCustomsUsd;
        quote.FastCustomsPaymentTry = Math.Round(fastCustomsUsd * usdTry, 2);
        quote.GrandTotalUsd = grandTotalUsd;
        quote.GrandTotalTry = Math.Round(grandTotalUsd * usdTry, 2);
    }
}
