using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EtsyMarketPlace.Application.MarketResearch;

/// <summary>
/// Etsy API v3 ilan, mağaza profili ve URL çözümleme (JSON/Regex) saf ayrıştırıcısı.
/// </summary>
public static class EtsyMarketJsonParser
{
    private static readonly string[] DigitalFallbackPhrases =
    [
        "stl file",
        "3d print file",
        "digital download",
        "instant download"
    ];

    public static CompetitorShopProfileDto? ParseShopProfileFromJson(string rawJson, long fallbackId, string fallbackName)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        var shopElem = root;

        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            if (results.GetArrayLength() == 0) return null;
            shopElem = results[0];
        }

        long shopId = shopElem.TryGetProperty("shop_id", out var sid) && sid.TryGetInt64(out var idVal) ? idVal : fallbackId;
        if (shopId <= 0) return null;

        string shopName = shopElem.TryGetProperty("shop_name", out var sn) && !string.IsNullOrWhiteSpace(sn.GetString())
            ? sn.GetString()!
            : fallbackName;
        string title = shopElem.TryGetProperty("title", out var tl) && !string.IsNullOrWhiteSpace(tl.GetString())
            ? tl.GetString()!
            : shopName;
        int totalSales = shopElem.TryGetProperty("transaction_sold_count", out var sc) && sc.TryGetInt32(out var scVal) ? scVal : 0;
        int reviewCount = shopElem.TryGetProperty("review_count", out var rc) && rc.TryGetInt32(out var rcVal) ? rcVal : 0;
        decimal reviewAvg = 5.0m;
        if (shopElem.TryGetProperty("review_average", out var ra))
        {
            reviewAvg = ra.ValueKind == JsonValueKind.Number
                ? ra.GetDecimal()
                : (decimal.TryParse(ra.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedRa) ? parsedRa : 5.0m);
        }
        int activeCount = shopElem.TryGetProperty("listing_active_count", out var ac) && ac.TryGetInt32(out var acVal) ? acVal : 0;

        DateTimeOffset? createdDate = null;
        if (shopElem.TryGetProperty("create_date", out var cd) && cd.TryGetInt64(out var epoch) && epoch > 0)
        {
            createdDate = DateTimeOffset.FromUnixTimeSeconds(epoch);
        }

        return new CompetitorShopProfileDto
        {
            ShopId = shopId,
            ShopName = shopName,
            ShopUrl = $"https://www.etsy.com/shop/{shopName}",
            Title = title,
            TotalSales = totalSales,
            ReviewCount = reviewCount,
            ReviewAverage = Math.Round(reviewAvg, 2),
            ActiveListingCount = activeCount,
            CreatedDate = createdDate
        };
    }

    public static List<MarketListingItemDto> ParseShopListingsJson(string rawJson, CompetitorShopProfileDto profile)
    {
        var list = new List<MarketListingItemDto>();
        if (string.IsNullOrWhiteSpace(rawJson)) return list;

        using var doc = JsonDocument.Parse(rawJson);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        int rank = 1;
        foreach (var item in results.EnumerateArray())
        {
            long listingId = item.TryGetProperty("listing_id", out var lid) && lid.TryGetInt64(out var idVal) ? idVal : 0;
            string title = item.TryGetProperty("title", out var t) ? (t.GetString() ?? "") : "";
            string description = item.TryGetProperty("description", out var d) ? (d.GetString() ?? "") : "";
            int views = item.TryGetProperty("views", out var v) && v.TryGetInt32(out var vVal) ? vVal : 0;
            int favorites = 0;
            if (item.TryGetProperty("num_favorers", out var f))
            {
                favorites = f.ValueKind == JsonValueKind.Number ? f.GetInt32() : (int.TryParse(f.GetString(), out var nf) ? nf : 0);
            }
            int quantity = item.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qVal) ? qVal : 0;

            decimal priceUsd = 0m;
            if (item.TryGetProperty("price", out var pObj) && pObj.ValueKind == JsonValueKind.Object)
            {
                decimal rawAmount = 0m;
                if (pObj.TryGetProperty("amount", out var aProp) && pObj.TryGetProperty("divisor", out var divProp))
                {
                    int divisor = divProp.GetInt32();
                    if (divisor > 0) rawAmount = aProp.GetInt64() / (decimal)divisor;
                }
                string curr = pObj.TryGetProperty("currency_code", out var cProp) ? (cProp.GetString() ?? "USD") : "USD";
                priceUsd = MarketCurrencyConverter.TryConvertToUsd(rawAmount, curr) ?? rawAmount;
            }

            var tags = new List<string>();
            if (item.TryGetProperty("tags", out var tagsArr) && tagsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var tg in tagsArr.EnumerateArray())
                {
                    var s = tg.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) tags.Add(s.Trim());
                }
            }

            var materials = new List<string>();
            if (item.TryGetProperty("materials", out var matArr) && matArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var mt in matArr.EnumerateArray())
                {
                    var s = mt.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) materials.Add(s.Trim());
                }
            }

            var imageUrls = new List<string>();
            var imgProp = (item.TryGetProperty("Images", out var p1) && p1.ValueKind == JsonValueKind.Array) ? p1
                : ((item.TryGetProperty("images", out var p2) && p2.ValueKind == JsonValueKind.Array) ? p2 : default);
            if (imgProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var img in imgProp.EnumerateArray())
                {
                    string? imgUrl = null;
                    if (img.TryGetProperty("url_570xN", out var u570)) imgUrl = u570.GetString();
                    else if (img.TryGetProperty("url_fullxfull", out var uFull)) imgUrl = uFull.GetString();
                    else if (img.TryGetProperty("url_170x135", out var u170)) imgUrl = u170.GetString();
                    if (!string.IsNullOrWhiteSpace(imgUrl)) imageUrls.Add(imgUrl.Trim());
                }
            }

            list.Add(new MarketListingItemDto
            {
                Id = listingId,
                ListingRank = rank++,
                Title = title,
                Description = description,
                PriceUsd = Math.Round(priceUsd, 2),
                Currency = "USD",
                ShopName = profile.ShopName,
                ShopSales = profile.TotalSales,
                ShopUrl = profile.ShopUrl,
                ListingUrl = listingId > 0 ? $"https://www.etsy.com/listing/{listingId}" : profile.ShopUrl,
                Favorites = favorites,
                Views = views,
                Quantity = quantity,
                Tags = tags,
                Materials = materials,
                ImageUrl = imageUrls.FirstOrDefault() ?? "",
                ImageUrls = imageUrls,
                ReviewCount = profile.ReviewCount,
                ReviewAverage = profile.ReviewAverage
            });
        }

        return list;
    }

    public static bool TryExtractEtsyListingInfo(string? input, out long listingId, out string fallbackKeyword)
    {
        listingId = 0;
        fallbackKeyword = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var trimmed = input.Trim();

        var match = Regex.Match(
            trimmed,
            @"etsy\.com/(?:[a-z]{2}(?:-[a-z]{2})?/)?listing/(\d+)(?:/([^/?#]+))?",
            RegexOptions.IgnoreCase);

        if (match.Success)
        {
            if (long.TryParse(match.Groups[1].Value, out listingId) && listingId > 0)
            {
                var qMatch = Regex.Match(trimmed, @"[?&](?:ga_search_query|q)=([^&#]+)", RegexOptions.IgnoreCase);
                if (qMatch.Success)
                {
                    var decoded = Uri.UnescapeDataString(qMatch.Groups[1].Value.Replace('+', ' ')).Trim();
                    if (!string.IsNullOrWhiteSpace(decoded))
                    {
                        fallbackKeyword = decoded;
                        return true;
                    }
                }

                if (match.Groups[2].Success)
                {
                    var slug = match.Groups[2].Value.Trim();
                    if (!string.IsNullOrWhiteSpace(slug))
                    {
                        var words = slug.Replace('-', ' ').Replace('_', ' ').Trim();
                        if (!string.IsNullOrWhiteSpace(words))
                        {
                            fallbackKeyword = words;
                            return true;
                        }
                    }
                }

                return true;
            }
        }

        var idCandidate = trimmed.TrimStart('#');
        if (idCandidate.Length >= 7 && idCandidate.Length <= 14 && long.TryParse(idCandidate, out var directId) && directId > 0)
        {
            listingId = directId;
            return true;
        }

        return false;
    }

    public static MarketListingItemDto ParseSingleListingJson(JsonElement item)
    {
        long listingId = item.TryGetProperty("listing_id", out var lid) ? lid.GetInt64() : 0;
        long itemShopId = item.TryGetProperty("shop_id", out var sid) ? sid.GetInt64() : 0;
        long taxonomyId = item.TryGetProperty("taxonomy_id", out var tx) && tx.TryGetInt64(out var txVal) ? txVal : 0;
        string title = item.TryGetProperty("title", out var t) ? (t.GetString() ?? "") : "";
        string description = item.TryGetProperty("description", out var d) ? (d.GetString() ?? "") : "";
        int views = item.TryGetProperty("views", out var v) ? v.GetInt32() : 0;

        int favorites = 0;
        if (item.TryGetProperty("num_favorers", out var f))
        {
            favorites = f.ValueKind == JsonValueKind.Number ? f.GetInt32() : (int.TryParse(f.GetString(), out var nf) ? nf : 0);
        }
        else if (item.TryGetProperty("favorites", out var favProp))
        {
            favorites = favProp.ValueKind == JsonValueKind.Number ? favProp.GetInt32() : (int.TryParse(favProp.GetString(), out var nf) ? nf : 0);
        }

        int quantity = item.TryGetProperty("quantity", out var q) ? q.GetInt32() : 0;

        decimal price = 0;
        string currency = "USD";
        if (item.TryGetProperty("price", out var pObj) && pObj.ValueKind == JsonValueKind.Object)
        {
            decimal rawAmount = 0;
            if (pObj.TryGetProperty("amount", out var aProp) && pObj.TryGetProperty("divisor", out var divProp))
            {
                var divisor = divProp.GetInt32();
                if (divisor > 0) rawAmount = aProp.GetInt64() / (decimal)divisor;
            }
            if (pObj.TryGetProperty("currency_code", out var cProp)) currency = cProp.GetString() ?? "USD";

            price = MarketCurrencyConverter.TryConvertToUsd(rawAmount, currency) ?? 0;
        }

        var tags = new List<string>();
        if (item.TryGetProperty("tags", out var tagsArr) && tagsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var tg in tagsArr.EnumerateArray())
            {
                var str = tg.GetString();
                if (!string.IsNullOrWhiteSpace(str)) tags.Add(str.Trim());
            }
        }

        var materials = new List<string>();
        if (item.TryGetProperty("materials", out var matArr) && matArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var mt in matArr.EnumerateArray())
            {
                var str = mt.GetString();
                if (!string.IsNullOrWhiteSpace(str)) materials.Add(str.Trim());
            }
        }

        var imageUrls = new List<string>();
        string? thumbnailUrl = null;
        bool checkedPrimaryImage = false;
        var imgProp = (item.TryGetProperty("Images", out var p1) && p1.ValueKind == JsonValueKind.Array) ? p1
            : ((item.TryGetProperty("images", out var p2) && p2.ValueKind == JsonValueKind.Array) ? p2 : default);

        if (imgProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imgProp.EnumerateArray())
            {
                string? imgUrl = null;
                if (TryGetNonEmptyString(img, "url_570xN", out var u570)) imgUrl = u570;
                else if (TryGetNonEmptyString(img, "url_fullxfull", out var uFull)) imgUrl = uFull;
                else if (TryGetNonEmptyString(img, "url_170x135", out var u170)) imgUrl = u170;
                else if (TryGetNonEmptyString(img, "url_75x75", out var u75)) imgUrl = u75;

                if (!string.IsNullOrWhiteSpace(imgUrl)) imageUrls.Add(imgUrl.Trim());

                if (!checkedPrimaryImage)
                {
                    thumbnailUrl = TryPickThumbnailFromImage(img);
                    if (thumbnailUrl != null || !string.IsNullOrWhiteSpace(imgUrl))
                    {
                        checkedPrimaryImage = true;
                    }
                }
            }
        }
        var primaryImg = imageUrls.FirstOrDefault() ?? "";
        var resolvedThumbnailUrl = !string.IsNullOrWhiteSpace(thumbnailUrl) ? thumbnailUrl : primaryImg;

        string shopName = $"Shop {itemShopId}";
        int shopSales = 0;
        int reviewCount = 0;
        decimal reviewAverage = 5.0m;
        string shopUrl = itemShopId > 0 ? $"https://www.etsy.com/shop/{shopName}" : "";

        var shopObj = (item.TryGetProperty("Shop", out var s1) && s1.ValueKind == JsonValueKind.Object) ? s1
            : ((item.TryGetProperty("shop", out var s2) && s2.ValueKind == JsonValueKind.Object) ? s2 : default);

        if (shopObj.ValueKind == JsonValueKind.Object)
        {
            if (shopObj.TryGetProperty("shop_name", out var sn) && !string.IsNullOrWhiteSpace(sn.GetString()))
            {
                shopName = sn.GetString()!;
                shopUrl = $"https://www.etsy.com/shop/{shopName}";
            }
            if (shopObj.TryGetProperty("transaction_sold_count", out var sc))
            {
                shopSales = sc.GetInt32();
            }
            if (shopObj.TryGetProperty("review_count", out var rc))
            {
                reviewCount = rc.GetInt32();
            }
            if (shopObj.TryGetProperty("review_average", out var ra))
            {
                reviewAverage = ra.ValueKind == JsonValueKind.Number ? ra.GetDecimal() : (decimal.TryParse(ra.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var rav) ? rav : 5.0m);
            }
            if (shopObj.TryGetProperty("url", out var su) && !string.IsNullOrWhiteSpace(su.GetString()))
            {
                shopUrl = su.GetString()!;
            }
        }
        else if (item.TryGetProperty("shop_name", out var itemSn) && !string.IsNullOrWhiteSpace(itemSn.GetString()))
        {
            shopName = itemSn.GetString()!;
            shopUrl = $"https://www.etsy.com/shop/{shopName}";
        }

        bool hasFreeShipping = false;
        if (item.TryGetProperty("has_free_shipping", out var hfs) && (hfs.ValueKind == JsonValueKind.True || hfs.ValueKind == JsonValueKind.False))
        {
            hasFreeShipping = hfs.GetBoolean();
        }
        else if (price >= 35m || tags.Any(tg => tg.Contains("free shipping", StringComparison.OrdinalIgnoreCase)))
        {
            hasFreeShipping = true;
        }

        string listingUrl = item.TryGetProperty("url", out var u) && !string.IsNullOrWhiteSpace(u.GetString())
            ? u.GetString()!
            : $"https://www.etsy.com/listing/{listingId}";

        var dto = new MarketListingItemDto
        {
            Id = listingId,
            ListingRank = 0,
            Title = title,
            PriceUsd = price,
            Currency = currency,
            ShopName = shopName,
            ShopSales = shopSales,
            ShopUrl = shopUrl,
            ListingUrl = listingUrl,
            Favorites = favorites,
            Views = views,
            Tags = tags,
            Materials = materials,
            ImageUrl = primaryImg,
            ThumbnailUrl = resolvedThumbnailUrl,
            ImageUrls = imageUrls,
            Description = description,
            ReviewCount = reviewCount,
            ReviewAverage = reviewAverage,
            Quantity = quantity,
            HasFreeShipping = hasFreeShipping,
            TaxonomyId = taxonomyId
        };

        ApplyListingTypeMetadata(item, dto, allowFallbackWhenTypeAbsent: true);
        return dto;
    }

    public static bool TryGetNonEmptyString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var str = prop.GetString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                value = str.Trim();
                return true;
            }
        }
        return false;
    }

    public static string? TryPickThumbnailFromImage(JsonElement img)
    {
        if (TryGetNonEmptyString(img, "url_170x135", out var u170)) return u170;
        if (TryGetNonEmptyString(img, "url_340x270", out var u340)) return u340;
        if (TryGetNonEmptyString(img, "url_570xN", out var u570)) return u570;
        if (TryGetNonEmptyString(img, "url_75x75", out var u75)) return u75;
        return null;
    }

    public static bool MatchesDigitalFallback(string? title, IReadOnlyList<string>? tags)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            foreach (var phrase in DigitalFallbackPhrases)
            {
                if (title.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (tags != null)
        {
            foreach (var tag in tags)
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                foreach (var phrase in DigitalFallbackPhrases)
                {
                    if (tag.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static void ApplyListingTypeMetadata(
        JsonElement item,
        MarketListingItemDto target,
        bool allowFallbackWhenTypeAbsent)
    {
        string? explicitListingType = null;
        if (TryGetNonEmptyString(item, "listing_type", out var lt))
        {
            explicitListingType = lt.ToLowerInvariant();
        }
        else if (TryGetNonEmptyString(item, "type", out var t))
        {
            explicitListingType = t.ToLowerInvariant();
        }

        bool isDigitalProp = false;
        if (item.TryGetProperty("is_digital", out var digProp))
        {
            if (digProp.ValueKind == JsonValueKind.True)
            {
                isDigitalProp = true;
            }
            else if (digProp.ValueKind == JsonValueKind.String && bool.TryParse(digProp.GetString(), out var parsedDig) && parsedDig)
            {
                isDigitalProp = true;
            }
        }

        bool isExplicitDownload = isDigitalProp
            || string.Equals(explicitListingType, "download", StringComparison.OrdinalIgnoreCase)
            || string.Equals(explicitListingType, "digital", StringComparison.OrdinalIgnoreCase);

        if (isExplicitDownload)
        {
            target.IsDigital = true;
            target.ListingType = "download";
            return;
        }

        if (explicitListingType != null)
        {
            target.IsDigital = false;
            target.ListingType = "physical";
            return;
        }

        if (allowFallbackWhenTypeAbsent && MatchesDigitalFallback(target.Title, target.Tags))
        {
            target.IsDigital = true;
            target.ListingType = "download";
        }
    }
}
