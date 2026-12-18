using System;
using System.Collections.Generic;
using System.Linq;

namespace EtsyMarketPlace.Domain.ListingOptimization;

public sealed record ListingReviewSignal(
    int Rating,
    string ReviewText,
    DateTimeOffset CreatedAt);

public sealed record ListingHealthRiskInput(
    long ListingId,
    int TotalOrderCount,
    int RefundedOrCanceledCount,
    decimal TotalSalesUsd,
    decimal RefundLossUsd,
    IReadOnlyList<ListingReviewSignal> Reviews,
    bool HasVideo,
    int TagCount);

public sealed record ListingHealthRiskResult(
    int HealthScore,
    string RiskLevel,
    decimal RefundRatePct,
    decimal AverageRating,
    int LowRatingCount,
    IReadOnlyList<string> DetectedRootCauses,
    string RecommendedActionSummary);

/// <summary>
/// Etsy ilanlarının yorum (1-5★) ve iade/iptal verilerinden 0–100 İlan Sağlık &amp; İade Riski Skoru
/// ile kök neden kategorilerini hesaplayan saf Domain kural motoru.
/// </summary>
public static class ListingHealthRiskCalculator
{
    public const string CausePackagingBreakage = "breakage_packaging";
    public const string CauseSizingExpectation = "sizing_expectation";
    public const string CauseShippingDelay = "shipping_delay";
    public const string CauseFinishQuality = "finish_quality";
    public const string CauseCancellation = "order_cancellation";

    private static readonly (string Cause, string[] Keywords)[] RootCauseRules =
    [
        (CausePackagingBreakage, ["broken", "broke", "damaged", "cracked", "shattered", "snapped", "bent", "packaging", "box", "kırık", "kırıldı", "hasarlı", "ezilmiş", "paketleme"]),
        (CauseSizingExpectation, ["small", "smaller", "tiny", "size", "bigger", "expected", "dimension", "inch", "cm", "küçük", "boyut", "ölçü", "beklediğimden"]),
        (CauseShippingDelay, ["late", "delay", "delayed", "slow", "never arrived", "lost", "tracking", "shipping", "weeks", "gecikti", "gelmedi", "kargo", "geç"]),
        (CauseFinishQuality, ["paint", "layer", "lines", "rough", "glue", "print", "quality", "cheap", "plastic", "boya", "katman", "kalite", "pürüzlü", "baskı"]),
        (CauseCancellation, ["cancel", "canceled", "cancelled", "refund", "wrong", "mistake", "iptal", "iade", "yanlış"])
    ];

    public static ListingHealthRiskResult Evaluate(ListingHealthRiskInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        int reviewCount = input.Reviews.Count;
        decimal avgRating = reviewCount > 0
            ? Math.Round((decimal)input.Reviews.Average(r => Math.Clamp(r.Rating, 1, 5)), 2)
            : 0m;
        int lowRatingCount = input.Reviews.Count(r => r.Rating <= 3);

        decimal refundRatePct = input.TotalOrderCount > 0
            ? Math.Round(((decimal)input.RefundedOrCanceledCount / input.TotalOrderCount) * 100m, 1)
            : (input.RefundedOrCanceledCount > 0 ? 100m : 0m);

        // 100 üzerinden ceza bazlı sağlık puanı
        decimal score = 100m;

        // 1. İade oranı cezası (en ağır faktör — max 45 puan)
        score -= Math.Min(45m, refundRatePct * 1.4m);

        // 2. Düşük yıldızlı yorum (1-3★) cezası (max 30 puan)
        if (lowRatingCount > 0)
        {
            score -= Math.Min(30m, lowRatingCount * 10m);
        }
        if (reviewCount > 0 && avgRating < 4.5m)
        {
            score -= Math.Min(15m, (4.5m - avgRating) * 8m);
        }

        // 3. Dönüşüm eksikleri (video yok / etiket eksik)
        if (!input.HasVideo)
            score -= 6m;
        if (input.TagCount < 13)
            score -= 4m;

        int finalScore = (int)Math.Clamp(Math.Round(score, MidpointRounding.AwayFromZero), 0, 100);
        string riskLevel = finalScore switch
        {
            < 50 => "high",
            < 75 => "medium",
            _ => "low"
        };

        // Kök neden analizi (1–4★ yorumlar öncelikli, yoksa tüm metinler)
        var causes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var suspectTexts = input.Reviews
            .Where(r => r.Rating <= 4 && !string.IsNullOrWhiteSpace(r.ReviewText))
            .Select(r => r.ReviewText.ToLowerInvariant())
            .ToList();

        foreach (var text in suspectTexts)
        {
            foreach (var (cause, keywords) in RootCauseRules)
            {
                if (keywords.Any(kw => text.Contains(kw, StringComparison.Ordinal)))
                    causes.Add(cause);
            }
        }

        if (input.RefundedOrCanceledCount > 0 && causes.Count == 0)
        {
            causes.Add(CauseCancellation);
        }

        var causeList = causes.ToList();
        var summary = BuildActionSummary(riskLevel, refundRatePct, lowRatingCount, causeList, input.HasVideo);

        return new ListingHealthRiskResult(
            finalScore,
            riskLevel,
            refundRatePct,
            avgRating,
            lowRatingCount,
            causeList,
            summary);
    }

    public static string BuildFallbackBuyerProtectionBlock(
        IReadOnlyList<string> rootCauses,
        string listingTitle)
    {
        var bullets = new List<string>();

        if (rootCauses.Contains(CauseSizingExpectation) || rootCauses.Count == 0)
        {
            bullets.Add("• Exact Dimensions & Scale: Please review the exact height/width measurements in the listing photos and specs before ordering. Each piece is custom 3D printed to the selected size option.");
        }
        if (rootCauses.Contains(CausePackagingBreakage) || rootCauses.Count == 0)
        {
            bullets.Add("• Reinforced Double-Box Packaging: Every item is wrapped in protective foam and shipped in a crush-resistant box. If any transit damage occurs, send us a photo within 48 hours for a free replacement.");
        }
        if (rootCauses.Contains(CauseShippingDelay))
        {
            bullets.Add("• Made-to-Order Processing & Tracked Delivery: Each item is freshly printed and hand-inspected prior to dispatch. International orders ship with full door-to-door tracking.");
        }
        if (rootCauses.Contains(CauseFinishQuality))
        {
            bullets.Add("• Handcrafted 3D-Printed Finish: Produced with high-resolution precision printing and hand-finished quality checks. Minor subtle layer textures are a natural hallmark of authentic 3D-printed art.");
        }
        if (rootCauses.Contains(CauseCancellation))
        {
            bullets.Add("• Order Accuracy & Support: Have a question about color, size, or custom requests? Message us before ordering — we reply quickly and help you pick the exact option you need.");
        }

        return "\n\n---\nBUYER PROTECTION, SIZING & PACKAGING GUARANTEE\n" + string.Join("\n", bullets);
    }

    private static string BuildActionSummary(
        string riskLevel,
        decimal refundRatePct,
        int lowRatingCount,
        IReadOnlyList<string> causes,
        bool hasVideo)
    {
        if (riskLevel == "high")
        {
            if (causes.Contains(CausePackagingBreakage))
                return "Yüksek iade/kırılma riski: Çift kutu paketleme + açıklamada kırılma garantisi bloğu ekleyin.";
            if (causes.Contains(CauseShippingDelay))
                return "Yüksek gecikme/iade riski: Hazırlık süresini (processing time) uzatın ve kargo profilini güncelleyin.";
            if (causes.Contains(CauseSizingExpectation))
                return "Boyut beklenti uyuşmazlığı: Açıklamaya net ölçü bloğu ve ölçek fotoğrafı/videosu ekleyin.";
            return $"Yüksek risk (İade %{refundRatePct:N1}, {lowRatingCount} düşük puan): Alıcı koruma bloğu ekleyin.";
        }

        if (riskLevel == "medium")
            return hasVideo
                ? "Orta risk: Açıklama netleştirme bloğu ve kargo süresi kontrolü önerilir."
                : "Orta risk: Ürün videosu + açıklama koruma bloğu ekleyerek dönüşümü ve güveni artırın.";

        return hasVideo
            ? "Sağlıklı ilan — düzenli takip yeterli."
            : "Sağlıklı ilan — 10 sn tanıtım videosu ekleyerek dönüşüm oranını yükseltebilirsiniz.";
    }
}
