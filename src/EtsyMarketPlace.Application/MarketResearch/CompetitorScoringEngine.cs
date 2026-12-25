using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EtsyMarketPlace.Application.MarketResearch;

/// <summary>
/// Etsy pazar ve rakip ilanları için saf SEO/LQS puanlama, satış hızı tahmini ve kelime frekans motoru.
/// </summary>
public static class CompetitorScoringEngine
{
    private static readonly HashSet<string> CompetitorStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "the", "for", "with", "from", "your", "you", "this", "that", "a", "an", "of", "to", "in", "on", "or",
        "ve", "ile", "icin", "bir", "bu", "da", "de", "veya"
    };

    public static void RecalculateListingMetrics(MarketListingItemDto listing, string keyword)
    {
        // 1. Yapısal SEO Puanı (100 üzerinden)
        int seoScore = 100;
        if (listing.Tags.Count < 13) seoScore -= (13 - listing.Tags.Count) * 4;
        if (listing.Title.Length < 60) seoScore -= 15;
        else if (listing.Title.Length < 110) seoScore -= 6;
        if (listing.Description.Length < 500) seoScore -= 10;
        if (listing.ImageUrls.Count < 5) seoScore -= 10;
        seoScore = Math.Clamp(seoScore, 10, 100);

        // 2. Pazar Fırsat Puanı (Logaritmik talep & rekabet modeli)
        var keywordMatch = listing.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ? 15m : 5m;
        var favoriteScore = Math.Min(20m, (decimal)Math.Log10(Math.Max(1, listing.Favorites) + 1) * 8m);
        var viewScore = Math.Min(15m, (decimal)Math.Log10(Math.Max(1, listing.Views) + 1) * 5m);
        var salesScore = Math.Min(25m, (decimal)Math.Log10(Math.Max(1, listing.ShopSales) + 1) * 7m);
        var reviewScore = Math.Min(10m, listing.ReviewAverage * 2m);
        var marketScore = (int)Math.Round(Math.Clamp(keywordMatch + favoriteScore + viewScore + salesScore + reviewScore + (seoScore * 0.15m), 10m, 99m));

        // 3. Tahmini Aylık Satış, Ciro ve Hız Motoru
        double favSignal = Math.Max(1.0, listing.Favorites * 0.18);
        double salesFromFav = favSignal * 0.08;
        double monthlyShopSales = Math.Max(5.0, listing.ShopSales / 20.0);
        double shopWeight = Math.Clamp(listing.Views > 0 ? (listing.Favorites / (double)Math.Max(50, listing.Views)) : 0.05, 0.03, 0.20);
        double salesFromShop = monthlyShopSales * shopWeight;
        double reviewSignal = Math.Max(1.0, listing.ReviewCount / 24.0) * 8.0;

        double estMonthlySalesRaw = (salesFromFav * 0.45) + (salesFromShop * 0.40) + (reviewSignal * 0.15);
        if (listing.PriceUsd > 100) estMonthlySalesRaw *= 0.65;
        else if (listing.PriceUsd < 15 && listing.PriceUsd > 0) estMonthlySalesRaw *= 1.35;

        int estimatedMonthlySales = (int)Math.Round(Math.Clamp(estMonthlySalesRaw, 1.0, 950.0));
        decimal estimatedMonthlyRevenue = Math.Round(estimatedMonthlySales * listing.PriceUsd, 2);

        string velocity;
        if (estimatedMonthlySales >= 45 || estimatedMonthlyRevenue >= 1500)
            velocity = "🔥 Çok Hızlı";
        else if (estimatedMonthlySales >= 15 || estimatedMonthlyRevenue >= 500)
            velocity = "⚡ Düzenli";
        else
            velocity = "🐢 Düşük Hacim";

        decimal conversionRate = listing.Views > 0
            ? Math.Round((decimal)Math.Clamp((estimatedMonthlySales / (double)Math.Max(50, listing.Views * 0.25)) * 100.0, 0.8, 6.5), 1)
            : 2.5m;

        listing.SeoScore = seoScore;
        listing.MarketScore = marketScore;
        listing.EstimatedMonthlySales = estimatedMonthlySales;
        listing.EstimatedMonthlyRevenue = estimatedMonthlyRevenue;
        listing.SalesVelocity = velocity;
        listing.ConversionRateEst = conversionRate;
        listing.IsBestseller = estimatedMonthlySales >= 35 || listing.Favorites >= 200 || estimatedMonthlyRevenue >= 1200m;
        if (!listing.HasFreeShipping && (listing.PriceUsd >= 35m || listing.Tags.Any(tg => tg.Contains("free shipping", StringComparison.OrdinalIgnoreCase))))
        {
            listing.HasFreeShipping = true;
        }

        // Fırsat Ürünü: Yüksek talep/satış olan ancak rakibin SEO'sunu zayıf bıraktığı (< 80) ürünler
        listing.IsOpportunityListing = (estimatedMonthlySales >= 10 || listing.Favorites >= 40 || listing.ShopSales >= 200) && seoScore < 80;
    }

    public static string ExtractCompetitorShopIdentifier(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string trimmed = input.Trim();
        var match = Regex.Match(trimmed, @"etsy\.com/(?:[a-z]{2}(?:-[a-z]{2})?/)?shop/([^/?#]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return match.Groups[1].Value.Trim();
        }
        return trimmed.Trim('/');
    }

    public static decimal CalculateCompetitorDailySalesVelocity(CompetitorShopProfileDto shop, List<MarketListingItemDto> listings)
    {
        if (shop.TotalSales > 0)
        {
            if (shop.CreatedDate.HasValue)
            {
                var days = Math.Max(30.0, (DateTimeOffset.UtcNow - shop.CreatedDate.Value).TotalDays);
                return Math.Round((decimal)shop.TotalSales / (decimal)days, 1);
            }
            var estimatedDays = Math.Clamp(shop.TotalSales * 2.5, 90.0, 1800.0);
            return Math.Round((decimal)shop.TotalSales / (decimal)estimatedDays, 1);
        }

        if (listings.Count > 0)
        {
            var estMonthlyFromFavs = listings.Sum(l => Math.Max(1, l.Favorites / 8));
            return Math.Round(estMonthlyFromFavs / 30m, 1);
        }

        return 0m;
    }

    public static (string Grade, int Score, string Explanation) CalculateCompetitorLqs(MarketListingItemDto listing)
    {
        int score = 0;
        int titleLen = listing.Title?.Length ?? 0;
        if (titleLen is >= 115 and <= 140) score += 35;
        else if (titleLen is >= 85 and < 115) score += 25;
        else if (titleLen is >= 50 and < 85) score += 15;
        else score += 5;

        int tagCount = listing.Tags?.Count ?? 0;
        if (tagCount >= 13) score += 35;
        else if (tagCount >= 10) score += 25;
        else if (tagCount >= 6) score += 15;
        else score += 5;

        if (listing.Tags != null && listing.Tags.Count > 0)
        {
            int multiWord = listing.Tags.Count(t => t.Trim().Contains(' '));
            decimal ratio = (decimal)multiWord / listing.Tags.Count;
            score += (int)Math.Round(ratio * 20m);
        }

        if (listing.Favorites > 10 || listing.Views > 50) score += 10;
        else if (listing.Favorites > 0 || listing.Views > 0) score += 5;

        score = Math.Clamp(score, 0, 100);
        if (score >= 90) return ("A+", score, "Mükemmel SEO ve optimizasyon. Başlık ve 13 etiket eksiksiz.");
        if (score >= 80) return ("A", score, "Güçlü listeleme. Organik sıralamada üst sıralarda yer alır.");
        if (score >= 68) return ("B", score, "İyi. Başlık uzunluğu veya 2-3 kelimelik long-tail etiket oranı artırılabilir.");
        if (score >= 50) return ("C", score, "Geliştirilmeli (Zayıf Karın). Eksik etiket veya kısa başlık var; kolay geçilebilir!");
        return ("D", score, "Kritik SEO Eksikleri. Bu üründen ilham alıp 13 altın etiketle hemen öne geçebilirsiniz.");
    }

    public static int CalculateCompetitorStrength(CompetitorShopProfileDto shop, List<CompetitorListingDto> listings, int avgSeo)
    {
        if (listings.Count == 0) return 0;
        decimal sales = Math.Min(25m, (decimal)Math.Log10(Math.Max(1, shop.TotalSales) + 1) * 6m);
        decimal reviews = Math.Min(15m, shop.ReviewAverage * 2m + (decimal)Math.Log10(Math.Max(1, shop.ReviewCount) + 1) * 2m);
        decimal favorites = Math.Min(20m, (decimal)Math.Log10(Math.Max(1.0, listings.Average(i => i.Favorites)) + 1) * 8m);
        decimal views = Math.Min(15m, (decimal)Math.Log10(Math.Max(1.0, listings.Average(i => i.Views)) + 1) * 5m);
        decimal seo = avgSeo * 0.25m;
        return (int)Math.Round(Math.Clamp(sales + reviews + favorites + views + seo, 0m, 100m));
    }

    public static List<CompetitorFrequencyItemDto> BuildCompetitorFrequency(IEnumerable<string> values, int listingCount, int limit)
    {
        return values
            .Select(v => v.Trim())
            .Where(v => v.Length > 1)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CompetitorFrequencyItemDto
            {
                Name = g.Key.ToLowerInvariant(),
                Count = g.Count(),
                Percentage = listingCount > 0 ? Math.Round(g.Count() * 100m / listingCount, 1) : 0m
            })
            .OrderByDescending(i => i.Count)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    public static IEnumerable<string> TokenizeTitleWords(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) yield break;
        foreach (Match m in Regex.Matches(title.ToLowerInvariant(), @"[\p{L}\p{N}]+"))
        {
            if (m.Value.Length > 2 && !CompetitorStopWords.Contains(m.Value))
            {
                yield return m.Value;
            }
        }
    }

    public static string BuildCompetitorGapInsight(CompetitorShopProfileDto shop, List<CompetitorListingDto> listings, decimal avgPrice)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"🎯 RAKİP AÇIĞI VE STRATEJİK DEĞERLENDİRME: {shop.ShopName.ToUpperInvariant()}");
        sb.AppendLine(new string('─', 56));

        if (avgPrice > 0)
        {
            sb.AppendLine($"• Fiyat Konumlandırması: Rakibin ortalama ürün fiyatı ${avgPrice:0.00}. Benzer ürünleri ${Math.Round(avgPrice * 0.88m, 2):0.00} giriş fiyatıyla veya ikili set (bundle) olarak sunarak dönüşüm oranını yakalayabilirsiniz.");
        }

        if (listings.Count > 0)
        {
            int lowLqsCount = listings.Count(l => l.LqsScore < 68);
            int missingTagsCount = listings.Count(l => l.MissingTagCount > 0);
            int shortTitleCount = listings.Count(l => l.TitleCharLength < 90);

            if (lowLqsCount > 0 || missingTagsCount > 0 || shortTitleCount > 0)
            {
                sb.AppendLine($"• SEO Zafiyeti (Fırsat Alanı): İncelenen {listings.Count} üründen {missingTagsCount} tanesinde 13 etiket eksik, {shortTitleCount} tanesinde başlık 90 karakterden kısa ve {lowLqsCount} tanesi C/D kalite notunda. 140 karakterlik başlık ve 13 long-tail etiket kuralıyla bu rakibin trafiğini organik aramada kesebilirsiniz.");
            }
            else
            {
                sb.AppendLine("• SEO Gücü: Rakibin başlık ve etiket disiplini güçlü. Öne geçmek için doğrudan niş hediye ve kişiselleştirme (custom/personalized) long-tail etiketlerine odaklanın.");
            }

            int uniqueTags = listings.SelectMany(l => l.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (uniqueTags < listings.Count * 6)
            {
                sb.AppendLine($"• Etiket Tekrarı: Rakip tüm mağazasında yalnızca {uniqueTags} farklı etiket döndürüyor. Farklı alıcı persona ve sezon (Q4 / Hediye) etiketleri kullanarak rakibin ulaşamadığı aramaları yakalayabilirsiniz.");
            }
        }

        if (shop.ReviewCount > 0)
        {
            sb.AppendLine($"• Sosyal Kanıt & Güven: {shop.ReviewCount:N0} yorum ve {shop.ReviewAverage:0.0} yıldız ortalamasına sahip. Hızlı kargo (Express DDP) ve hediye paketi seçeneğini kapak görselinde vurgulayarak fark yaratabilirsiniz.");
        }

        return sb.ToString().TrimEnd();
    }
}
