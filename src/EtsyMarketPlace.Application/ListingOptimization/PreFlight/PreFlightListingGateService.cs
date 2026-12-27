namespace EtsyMarketPlace.Application.ListingOptimization.PreFlight;

using System;
using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.Profitability;
using EtsyMarketPlace.Application.ShopResearchAgent.Services;
using EtsyMarketPlace.Domain.ShopResearchAgent;

/// <summary>
/// F1: Birleşik Pre-Flight Kalite, IP/Marka (tek kaynak) ve En Kötü Senaryo Marj Kalkanı (C_max Gate).
/// </summary>
public sealed class PreFlightListingGateService : IPreFlightListingGate
{
    private readonly IpRiskPolicyService _ipRiskPolicy = new();
    private readonly ListingDraftValidator _draftValidator = new();

    public PreFlightEvaluationResult Evaluate(PreFlightListingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var title = (input.Title ?? string.Empty).Trim();
        var description = (input.Description ?? string.Empty).Trim();
        var tags = (input.Tags ?? Array.Empty<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToList();
        var materials = (input.Materials ?? Array.Empty<string>())
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .ToList();

        var blockReasons = new List<string>();
        var reviewWarnings = new List<string>();

        // 1. Tek kaynak 3 katmanlı IP / Telif / Marka politikası
        var ipResult = _ipRiskPolicy.Evaluate(title, description, tags, input.ShopForbiddenKeywords);
        if (ipResult.Decision == IpRiskDecision.Block)
        {
            blockReasons.AddRange(ipResult.Reasons);
        }
        else if (ipResult.Decision == IpRiskDecision.Review)
        {
            reviewWarnings.AddRange(ipResult.Reasons);
        }

        // 2. Etsy SEO & Algoritma doğrulaması (140 kar başlık, 13 etiket <=20 kar)
        var draftReport = _draftValidator.Validate(new ListingDraftValidationInput(
            title,
            description,
            tags,
            materials,
            input.Category ?? string.Empty,
            input.TargetKeyword ?? string.Empty));

        if (title.Length > 140)
        {
            blockReasons.Add($"Etsy başlık sınırı (140 karakter) aşıldı: {title.Length} karakter.");
        }
        if (tags.Count > 13)
        {
            blockReasons.Add($"Etsy en fazla 13 etikete izin verir (girilen: {tags.Count}).");
        }
        var longTags = tags.Where(t => t.Length > 20).ToList();
        if (longTags.Count > 0)
        {
            blockReasons.Add($"20 karakteri aşan etiketler Etsy API tarafından reddedilir: {string.Join(", ", longTags.Take(3))}.");
        }

        // 3. En Kötü Senaryo Marj Kalkanı (C_max: Offsite Ads %15 + Satıcı İndirimi + Etsy Kesintileri + Maliyet)
        PreFlightMarginAnalysis? margin = null;
        if (input.PriceUsd.HasValue && input.PriceUsd.Value > 0m)
        {
            margin = CalculateWorstCaseMargin(
                input.PriceUsd.Value,
                input.DiscountPercent,
                input.ProductCostUsd,
                input.ShippingCostUsd,
                input.SellerCountry);

            if (!margin.HasCostData)
            {
                reviewWarnings.Add("Ürün/kargo maliyeti girilmediği için net kâr tabanı doğrulanamadı (maliyet eklemeniz önerilir).");
            }
            else if (!margin.IsWorstCaseProfitable)
            {
                reviewWarnings.Add(
                    $"En Kötü Senaryo Marj Uyarısı (Offsite Ads %15 dahil): Net kâr ${margin.WorstCaseNetProfitUsd:0.00}. " +
                    $"Zarar etmemek için önerilen taban fiyat en az ${margin.MinimumBreakEvenPriceUsd:0.00}.");
            }
        }

        var decision = blockReasons.Count > 0
            ? PreFlightDecision.Block
            : (reviewWarnings.Count > 0 ? PreFlightDecision.Review : PreFlightDecision.Allow);

        var requiresOverride = decision == PreFlightDecision.Block && !input.AcknowledgeRiskOverride;
        var canProceed = decision != PreFlightDecision.Block || input.AcknowledgeRiskOverride;

        return new PreFlightEvaluationResult(
            Decision: decision,
            CanProceed: canProceed,
            RequiresOverride: requiresOverride,
            IpRiskScore: ipResult.RiskScore,
            SeoScore: draftReport.OverallScore,
            Margin: margin,
            BlockReasons: blockReasons,
            ReviewWarnings: reviewWarnings,
            Issues: draftReport.Issues);
    }

    public static PreFlightMarginAnalysis CalculateWorstCaseMargin(
        decimal salePriceUsd,
        decimal discountPercent,
        decimal? productCostUsd,
        decimal? shippingCostUsd,
        string sellerCountry)
    {
        var clampedDiscount = Math.Clamp(discountPercent, 0m, 90m);
        var effectivePrice = Math.Round(salePriceUsd * (1m - (clampedDiscount / 100m)), 2, MidpointRounding.AwayFromZero);

        var hasCostData = (productCostUsd.HasValue && productCostUsd.Value > 0m) ||
                          (shippingCostUsd.HasValue && shippingCostUsd.Value > 0m);
        var totalCost = Math.Max(0m, productCostUsd ?? 0m) + Math.Max(0m, shippingCostUsd ?? 0m);

        var (paymentPct, paymentFixed) = EtsyFeeRules.GetPaymentProcessingRate(sellerCountry);
        var regulatoryPct = EtsyFeeRules.GetRegulatoryFeePercent(sellerCountry);

        var variableFeeRate = (decimal)(EtsyFeeRules.TransactionFeePercent + paymentPct + regulatoryPct) / 100m;
        var fixedFees = (decimal)(EtsyFeeRules.ListingFeeUsd + paymentFixed);

        var standardFees = Math.Round((effectivePrice * variableFeeRate) + fixedFees, 2, MidpointRounding.AwayFromZero);
        var standardNet = Math.Round(effectivePrice - standardFees - totalCost, 2, MidpointRounding.AwayFromZero);

        var offsiteRate = (decimal)EtsyFeeRules.OffsiteAdsOptionalPercent / 100m;
        var offsiteFee = Math.Min(
            (decimal)EtsyFeeRules.OffsiteAdsCapUsd,
            Math.Round(effectivePrice * offsiteRate, 2, MidpointRounding.AwayFromZero));

        var worstCaseNet = Math.Round(effectivePrice - standardFees - offsiteFee - totalCost, 2, MidpointRounding.AwayFromZero);

        var worstCaseTotalRate = variableFeeRate + offsiteRate;
        var discountFactor = Math.Max(0.10m, 1m - (clampedDiscount / 100m));
        var denominator = Math.Max(0.05m, (1m - worstCaseTotalRate) * discountFactor);
        var breakEvenPrice = hasCostData
            ? Math.Ceiling(((totalCost + fixedFees) / denominator) * 100m) / 100m
            : 0m;

        return new PreFlightMarginAnalysis(
            SalePriceUsd: salePriceUsd,
            DiscountPercent: clampedDiscount,
            EffectivePriceUsd: effectivePrice,
            TotalCostUsd: totalCost,
            HasCostData: hasCostData,
            StandardFeesUsd: standardFees,
            StandardNetProfitUsd: standardNet,
            WorstCaseOffsiteAdsFeeUsd: offsiteFee,
            WorstCaseNetProfitUsd: worstCaseNet,
            MinimumBreakEvenPriceUsd: breakEvenPrice,
            IsWorstCaseProfitable: !hasCostData || worstCaseNet >= 0m);
    }
}
