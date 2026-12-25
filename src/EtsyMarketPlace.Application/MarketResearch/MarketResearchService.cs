namespace EtsyMarketPlace.Application.MarketResearch;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.SeasonalTrends;

public sealed class MarketResearchService : IMarketResearchService
{
    private readonly IEtsyMarketApiClient _apiClient;
    private readonly IGeminiListingApiClient? _geminiClient;

    public MarketResearchService(
        IEtsyMarketApiClient apiClient,
        IGeminiListingApiClient? geminiClient = null)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _geminiClient = geminiClient;
    }

    // Aynı aramanın kısa sürede yinelenmesi Etsy API kotasını yakmasın diye küçük bir
    // işlem-içi önbellek: 10 dakika TTL ve basit üst sınır koruması.
    private static readonly ConcurrentDictionary<string, (DateTime ExpiresAtUtc, MarketSearchResponse Response)> SearchCache = new();
    private static readonly ConcurrentDictionary<string, long> SearchCacheSequence = new();
    private static readonly object SearchCacheEvictionLock = new();
    private static long _searchCacheSequenceCounter;
    private static readonly TimeSpan SearchCacheTtl = TimeSpan.FromMinutes(10);
    private const int SearchCacheMaxEntries = 500;

    public async Task<MarketSearchResponse> SearchMarketAsync(
        MarketSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query == null || string.IsNullOrWhiteSpace(query.Keyword))
        {
            return new MarketSearchResponse();
        }

        var keyword = query.Keyword.Trim();
        var clampedLimit = Math.Clamp(query.Limit, 1, 100);

        var cacheKey = string.Concat(query.ShopId, "|", keyword.ToLowerInvariant(), "|", clampedLimit, "|", query.SortBy);
        if (SearchCache.TryGetValue(cacheKey, out var cachedEntry) && cachedEntry.ExpiresAtUtc > DateTime.UtcNow)
        {
            return cachedEntry.Response;
        }

        bool isListingUrl = TryExtractEtsyListingInfo(keyword, out long targetListingId, out string fallbackKeyword);
        MarketListingItemDto? targetListing = null;

        if (isListingUrl && targetListingId > 0)
        {
            try
            {
                var batchBody = await _apiClient.GetListingsBatchRawJsonAsync(query.ShopId, new[] { targetListingId }, cancellationToken);
                using var batchDoc = JsonDocument.Parse(batchBody);
                if (batchDoc.RootElement.TryGetProperty("results", out var bResults) && bResults.ValueKind == JsonValueKind.Array)
                {
                    foreach (var bItem in bResults.EnumerateArray())
                    {
                        targetListing = ParseSingleListingJson(bItem);
                        targetListing.IsTargetListing = true;
                        break;
                    }
                }
            }
            catch
            {
                // En iyi çaba: hedef ilan doğrudan batch ucundan çekilemezse arama türetilen kelimeyle devam eder.
            }

            // Eğer URL'den açık bir arama terimi (ga_search_query veya q) gelmediyse ve sadece uzun bir slug varsa,
            // veya fallbackKeyword 4 kelimeden uzunsa, hedef ilanın etiketlerinden daha niş ve kaliteli bir pazar arama terimi seç.
            bool hasExplicitSearchQuery = !string.IsNullOrWhiteSpace(fallbackKeyword) && Regex.IsMatch(query.Keyword, @"[?&](?:ga_search_query|q)=", RegexOptions.IgnoreCase);
            if (!hasExplicitSearchQuery && targetListing != null)
            {
                if (targetListing.Tags.Count > 0)
                {
                    fallbackKeyword = targetListing.Tags[0];
                }
                else if (!string.IsNullOrWhiteSpace(fallbackKeyword) && fallbackKeyword.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 4)
                {
                    var slugWords = fallbackKeyword.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4);
                    fallbackKeyword = string.Join(" ", slugWords);
                }
                else if (string.IsNullOrWhiteSpace(fallbackKeyword) && !string.IsNullOrWhiteSpace(targetListing.Title))
                {
                    var titleWords = targetListing.Title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(4);
                    fallbackKeyword = string.Join(" ", titleWords);
                }
            }

            if (string.IsNullOrWhiteSpace(fallbackKeyword))
            {
                fallbackKeyword = targetListingId.ToString();
            }

            keyword = fallbackKeyword;
        }

        string body;
        try
        {
            body = await _apiClient.SearchActiveListingsRawJsonAsync(query.ShopId, keyword, clampedLimit, cancellationToken);
        }
        catch (Exception ex)
        {
            if (targetListing != null)
            {
                var singleResponse = CreateSingleListingResponse(targetListing, keyword);
                StoreInCache(cacheKey, singleResponse);
                return singleResponse;
            }
            throw new InvalidOperationException($"Pazar arama API hatası: {ex.Message}", ex);
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        int totalCount = 0;
        if (root.TryGetProperty("count", out var countProp) && countProp.TryGetInt32(out var c))
        {
            totalCount = c;
        }

        var listings = new List<MarketListingItemDto>();
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in results.EnumerateArray())
            {
                var parsed = ParseSingleListingJson(item);
                if (parsed.Id > 0)
                {
                    listings.Add(parsed);
                }
            }
        }

        if (targetListing != null)
        {
            listings.RemoveAll(l => l.Id == targetListing.Id);
            listings.Insert(0, targetListing);
        }

        if (listings.Count == 0)
        {
            return new MarketSearchResponse
            {
                Keyword = keyword,
                TargetListingId = isListingUrl && targetListingId > 0 ? targetListingId : null,
                Total = 0,
                Kpis = new MarketSummaryKpisDto(),
                Listings = []
            };
        }

        // Görsel, etiket ve mağaza bilgisi aktif arama yanıtında eksik gelebilir; Etsy'nin toplu ilan ucuyla
        // (includes=Images,Shop) en iyi çaba prensibiyle zenginleştirilir.
        await EnrichWithBatchDetailsAsync(query.ShopId, listings, cancellationToken);

        // Zenginleştirilmiş ImageUrls, Tags, ShopSales ve ReviewCount üzerinden
        // SEO Skoru, Pazar Skoru, Tahmini Aylık Satış/Ciro ve Fırsat Bayraklarını hesapla.
        foreach (var listing in listings)
        {
            RecalculateListingMetrics(listing, keyword);
        }

        var kpis = new MarketSummaryKpisDto
        {
            TotalListings = listings.Count,
            // Fiyatlar USD'ye normalize edildiği için özet para birimi her zaman USD'dir.
            Currency = "USD"
        };

        if (listings.Count > 0)
        {
            var validPrices = listings.Where(l => l.PriceUsd > 0).Select(l => l.PriceUsd).OrderBy(p => p).ToList();
            if (validPrices.Count > 0)
            {
                kpis.AveragePrice = Math.Round(validPrices.Average(), 2);
                kpis.MinPrice = validPrices[0];
                kpis.MaxPrice = validPrices[^1];
                int mid = validPrices.Count / 2;
                kpis.MedianPrice = validPrices.Count % 2 == 1
                    ? validPrices[mid]
                    : Math.Round((validPrices[mid - 1] + validPrices[mid]) / 2m, 2);
            }

            kpis.AverageFavorites = Math.Round(listings.Average(l => (double)l.Favorites), 1);
            kpis.AverageViews = Math.Round(listings.Average(l => (double)l.Views), 1);
            kpis.TotalEstimatedMarketRevenue = Math.Round(listings.Sum(l => l.EstimatedMonthlyRevenue), 2);
            kpis.AverageEstimatedMonthlySales = Math.Round(listings.Average(l => (double)l.EstimatedMonthlySales), 1);
            kpis.TopSellerMonthlyRevenue = listings.Max(l => l.EstimatedMonthlyRevenue);
            kpis.FreeShippingRatioPct = Math.Round((listings.Count(l => l.HasFreeShipping) / (double)listings.Count) * 100.0, 1);
            kpis.BestsellerCount = listings.Count(l => l.IsBestseller);
            kpis.HighOpportunityCount = listings.Count(l => l.IsOpportunityListing);

            var shopGroups = listings
                .Where(l => !string.IsNullOrWhiteSpace(l.ShopName))
                .GroupBy(l => l.ShopName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            kpis.UniqueShopCount = shopGroups.Count;
            if (shopGroups.Count > 0)
            {
                var maxShopListingCount = shopGroups.Max(g => g.Count());
                kpis.TopShopConcentrationPct = Math.Round((maxShopListingCount / (double)listings.Count) * 100.0, 1);
            }

            var topShop = listings
                .Where(l => !string.IsNullOrWhiteSpace(l.ShopName))
                .OrderByDescending(l => l.ShopSales)
                .ThenByDescending(l => l.EstimatedMonthlyRevenue)
                .FirstOrDefault();

            if (topShop != null)
            {
                kpis.TopShopName = topShop.ShopName;
                kpis.TopShopSales = topShop.ShopSales;
            }

            double demandFactor = Math.Min(100.0, kpis.AverageFavorites * 1.5);
            double priceFactor = kpis.AveragePrice >= 15 && kpis.AveragePrice <= 75 ? 90 : 65;
            double competitionFactor = listings.Count >= 30 ? 70 : 85;
            kpis.OpportunityScore = (int)Math.Clamp((demandFactor * 0.45) + (priceFactor * 0.35) + (competitionFactor * 0.20), 20, 98);

            // 13 Altın Etiket Frekans Matrisi (eRank / Marmalead Tag Matrix)
            var tagFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in listings)
            {
                foreach (var tg in l.Tags)
                {
                    var cleaned = tg?.Trim() ?? "";
                    if (cleaned.Length >= 2)
                    {
                        tagFreq[cleaned] = tagFreq.TryGetValue(cleaned, out int cnt) ? cnt + 1 : 1;
                    }
                }
            }

            kpis.TopTags = tagFreq
                .OrderByDescending(x => x.Value)
                .Take(50)
                .Select(x =>
                {
                    var tag = x.Key;
                    var words = tag.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                    var pct = listings.Count > 0 ? Math.Round((x.Value / (double)listings.Count) * 100.0, 1) : 0;
                    string comp = pct >= 50 ? "Yüksek" : (pct >= 20 ? "Orta" : "Düşük");
                    return new MarketTagFrequencyDto
                    {
                        Tag = tag,
                        Count = x.Value,
                        UsagePercentage = pct,
                        WordCount = words,
                        CharLength = tag.Length,
                        CompetitionLevel = comp
                    };
                })
                .ToList();
        }

        IEnumerable<MarketListingItemDto> sorted = query.SortBy switch
        {
            "estimated_revenue" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.EstimatedMonthlyRevenue),
            "estimated_sales" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.EstimatedMonthlySales),
            "seo_score" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.SeoScore),
            "favorites" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.Favorites),
            "views" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.Views),
            "shop_sales" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.ShopSales),
            "price_asc" => listings.OrderByDescending(x => x.IsTargetListing).ThenBy(x => x.PriceUsd),
            "price_desc" => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.PriceUsd),
            _ => listings.OrderByDescending(x => x.IsTargetListing).ThenByDescending(x => x.MarketScore)
        };

        var finalList = sorted.ToList();
        for (int i = 0; i < finalList.Count; i++)
        {
            finalList[i].ListingRank = i + 1;
        }

        var response = new MarketSearchResponse
        {
            Keyword = keyword,
            TargetListingId = isListingUrl && targetListingId > 0 ? targetListingId : null,
            Total = Math.Max(totalCount, finalList.Count),
            Kpis = kpis,
            Listings = finalList
        };

        StoreInCache(cacheKey, response);
        return response;
    }

    private static void StoreInCache(string cacheKey, MarketSearchResponse response)
    {
        var now = DateTime.UtcNow;

        foreach (var kvp in SearchCache)
        {
            if (kvp.Value.ExpiresAtUtc <= now && SearchCache.TryRemove(kvp))
            {
                SearchCacheSequence.TryRemove(kvp.Key, out _);
            }
        }

        if (SearchCache.Count >= SearchCacheMaxEntries)
        {
            lock (SearchCacheEvictionLock)
            {
                now = DateTime.UtcNow;
                foreach (var kvp in SearchCache)
                {
                    if (kvp.Value.ExpiresAtUtc <= now && SearchCache.TryRemove(kvp))
                    {
                        SearchCacheSequence.TryRemove(kvp.Key, out _);
                    }
                }

                if (SearchCache.Count >= SearchCacheMaxEntries)
                {
                    int evictCount = Math.Max(1, (int)Math.Ceiling(SearchCache.Count * 0.20));
                    var oldestEntries = SearchCache
                        .OrderBy(kvp => kvp.Value.ExpiresAtUtc)
                        .ThenBy(kvp => SearchCacheSequence.TryGetValue(kvp.Key, out var seq) ? seq : 0L)
                        .Take(evictCount)
                        .ToList();

                    foreach (var oldEntry in oldestEntries)
                    {
                        if (SearchCache.TryRemove(oldEntry))
                        {
                            SearchCacheSequence.TryRemove(oldEntry.Key, out _);
                        }
                    }
                }
            }
        }

        var seq = Interlocked.Increment(ref _searchCacheSequenceCounter);
        SearchCacheSequence[cacheKey] = seq;
        SearchCache[cacheKey] = (now.Add(SearchCacheTtl), response);
    }

    /// <summary>
    /// Arama sonuçlarını Etsy toplu ilan ucuyla zenginleştirir (görseller + mağaza adı/satış bilgisi).
    /// En iyi çaba: zenginleştirme başarısız olursa arama sonucu zenginleştirilmeden döner.
    /// </summary>
    private async Task EnrichWithBatchDetailsAsync(string shopId, List<MarketListingItemDto> listings, CancellationToken cancellationToken)
    {
        var targetIds = listings.Where(l => l.Id > 0).Select(l => l.Id).Distinct().ToList();
        if (targetIds.Count == 0)
        {
            return;
        }

        try
        {
            foreach (var chunk in targetIds.Chunk(100))
            {
                var body = await _apiClient.GetListingsBatchRawJsonAsync(shopId, chunk, cancellationToken);
                ApplyBatchDetails(body, listings);
            }
        }
        catch
        {
            // En iyi çaba: zenginleştirme verisi alınamazsa arama sonucu zenginleştirilmeden döner.
        }
    }

    /// <summary>Toplu ilan ucu yanıtını arama sonuçlarına işler (görsel, etiket, mağaza, ilan linki).</summary>
    private static void ApplyBatchDetails(string body, List<MarketListingItemDto> listings)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var byId = listings.ToDictionary(l => l.Id);
        foreach (var item in results.EnumerateArray())
        {
            long listingId = item.TryGetProperty("listing_id", out var lid) ? lid.GetInt64() : 0;
            if (listingId == 0 || !byId.TryGetValue(listingId, out var target))
            {
                continue;
            }

            var imgs = (item.TryGetProperty("images", out var im1) && im1.ValueKind == JsonValueKind.Array) ? im1
                : ((item.TryGetProperty("Images", out var im2) && im2.ValueKind == JsonValueKind.Array) ? im2 : default);

            if (imgs.ValueKind == JsonValueKind.Array)
            {
                var urls = new List<string>();
                string? thumbnailUrl = null;
                bool checkedPrimaryImage = false;
                foreach (var img in imgs.EnumerateArray())
                {
                    string? url = null;
                    if (img.TryGetProperty("url_fullxfull", out var uFull) && !string.IsNullOrWhiteSpace(uFull.GetString()))
                        url = uFull.GetString();
                    else if (img.TryGetProperty("url_570xN", out var u570) && !string.IsNullOrWhiteSpace(u570.GetString()))
                        url = u570.GetString();
                    else if (img.TryGetProperty("url_170x135", out var u170) && !string.IsNullOrWhiteSpace(u170.GetString()))
                        url = u170.GetString();

                    if (!string.IsNullOrWhiteSpace(url)) urls.Add(url.Trim());

                    if (!checkedPrimaryImage)
                    {
                        thumbnailUrl = TryPickThumbnailFromImage(img);
                        if (thumbnailUrl != null || !string.IsNullOrWhiteSpace(url))
                        {
                            checkedPrimaryImage = true;
                        }
                    }
                }

                if (urls.Count > 0)
                {
                    target.ImageUrls = urls;
                    target.ImageUrl = urls[0];
                    target.ThumbnailUrl = !string.IsNullOrWhiteSpace(thumbnailUrl) ? thumbnailUrl : target.ImageUrl;
                }
                else if (!string.IsNullOrWhiteSpace(thumbnailUrl))
                {
                    target.ThumbnailUrl = thumbnailUrl;
                }
            }

            if (string.IsNullOrWhiteSpace(target.ThumbnailUrl) && !string.IsNullOrWhiteSpace(target.ImageUrl))
            {
                target.ThumbnailUrl = target.ImageUrl;
            }
            if (target.TaxonomyId <= 0 && item.TryGetProperty("taxonomy_id", out var bTx) && bTx.TryGetInt64(out var bTxVal))
            {
                target.TaxonomyId = bTxVal;
            }

            if (string.IsNullOrWhiteSpace(target.Description) &&
                item.TryGetProperty("description", out var descProp) &&
                !string.IsNullOrWhiteSpace(descProp.GetString()))
            {
                target.Description = descProp.GetString()!;
            }

            if ((target.Materials == null || target.Materials.Count == 0) &&
                item.TryGetProperty("materials", out var matArr) &&
                matArr.ValueKind == JsonValueKind.Array)
            {
                var mats = new List<string>();
                foreach (var mt in matArr.EnumerateArray())
                {
                    var s = mt.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) mats.Add(s.Trim());
                }
                if (mats.Count > 0) target.Materials = mats;
            }

            bool tagsUpdated = false;
            if (item.TryGetProperty("tags", out var tagsArr) && tagsArr.ValueKind == JsonValueKind.Array)
            {
                var tags = new List<string>();
                foreach (var tg in tagsArr.EnumerateArray())
                {
                    var str = tg.GetString();
                    if (!string.IsNullOrWhiteSpace(str)) tags.Add(str.Trim());
                }

                if (tags.Count > 0)
                {
                    target.Tags = tags;
                    tagsUpdated = true;
                }
            }

            ApplyListingTypeMetadata(item, target, allowFallbackWhenTypeAbsent: tagsUpdated && !target.IsDigital);

            var shopObj = (item.TryGetProperty("shop", out var sh1) && sh1.ValueKind == JsonValueKind.Object) ? sh1
                : ((item.TryGetProperty("Shop", out var sh2) && sh2.ValueKind == JsonValueKind.Object) ? sh2 : default);

            if (shopObj.ValueKind == JsonValueKind.Object)
            {
                if (shopObj.TryGetProperty("shop_name", out var sn) && !string.IsNullOrWhiteSpace(sn.GetString()))
                {
                    target.ShopName = sn.GetString()!;
                    target.ShopUrl = $"https://www.etsy.com/shop/{target.ShopName}";
                }
                if (shopObj.TryGetProperty("url", out var su) && !string.IsNullOrWhiteSpace(su.GetString()))
                {
                    target.ShopUrl = su.GetString()!;
                }
                if (shopObj.TryGetProperty("transaction_sold_count", out var sc) && sc.ValueKind == JsonValueKind.Number)
                {
                    target.ShopSales = sc.GetInt32();
                }
                if (shopObj.TryGetProperty("review_count", out var rc) && rc.ValueKind == JsonValueKind.Number)
                {
                    target.ReviewCount = rc.GetInt32();
                }
                if (shopObj.TryGetProperty("review_average", out var ra))
                {
                    target.ReviewAverage = ra.ValueKind == JsonValueKind.Number
                        ? ra.GetDecimal()
                        : (decimal.TryParse(ra.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var rav) ? rav : target.ReviewAverage);
                }
            }

            if (item.TryGetProperty("url", out var u) && !string.IsNullOrWhiteSpace(u.GetString()))
            {
                target.ListingUrl = u.GetString()!;
            }
        }
    }

    private static void RecalculateListingMetrics(MarketListingItemDto listing, string keyword)
        => CompetitorScoringEngine.RecalculateListingMetrics(listing, keyword);

    public async Task<MarketAiReportResultDto> GenerateAiMarketReportAsync(
        MarketAiReportCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command == null || string.IsNullOrWhiteSpace(command.Keyword))
        {
            throw new ArgumentException("Pazar analizi için anahtar kelime gereklidir.", nameof(command));
        }

        var keyword = command.Keyword.Trim();
        var topTitles = command.TopCompetitorTitles?.Where(t => !string.IsNullOrWhiteSpace(t)).Take(6).ToList() ?? [];
        var topTags = command.TopTags?.Where(t => !string.IsNullOrWhiteSpace(t)).Take(15).ToList() ?? [];
        var apiKey = command.ApiKey?.Trim() ?? string.Empty;
        var isOffline = string.Equals(command.Provider, "Offline", StringComparison.OrdinalIgnoreCase);

        if (!isOffline && !string.IsNullOrWhiteSpace(apiKey) && _geminiClient != null)
        {
            try
            {
                var rawModel = !string.IsNullOrWhiteSpace(command.Model) ? command.Model! : "gemini-2.5-flash";
                var geminiModel = EtsyAiModelNormalizer.NormalizeGeminiTextModel(rawModel);

                var systemInstruction =
                    "Sen kıdemli bir Etsy Pazar Araştırma, SEO ve Ürün Stratejisi uzmanısın. " +
                    "Sana verilen gerçek Etsy pazar verilerini analiz ederek Türkçe, uygulanabilir, somut bir niş strateji raporu üret. " +
                    "Yanıtını SADECE geçerli bir JSON nesnesi olarak döndür: " +
                    "{\"market_overview\": \"...\", \"pricing_strategy\": \"...\", \"differentiation_ideas\": [\"...\"], \"recommended_keywords\": [\"...\"], \"action_items\": [\"...\"]}";

                var promptBuilder = new StringBuilder();
                promptBuilder.AppendLine($"Hedef Anahtar Kelime: '{keyword}'");
                promptBuilder.AppendLine($"İncelenen İlan Sayısı: {command.TotalListings} (Farklı Mağaza Sayısı: {command.UniqueShopCount})");
                promptBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Fiyat Koridoru: Min ${command.MinPrice:0.00} | Medyan ${command.MedianPrice:0.00} | Ortalama ${command.AveragePrice:0.00} | Maks ${command.MaxPrice:0.00}"));
                promptBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Ortalama Favori: {command.AverageFavorites:0.0} | Ortalama Görüntülenme: {command.AverageViews:0.0} | Fırsat Skoru: {command.OpportunityScore}/100"));
                promptBuilder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Tahmini Toplam Aylık Pazar Cirosu: ${command.TotalEstimatedMarketRevenue:0.00} | Lider Mağaza: {command.TopShopName} ({command.TopShopSales} satış)"));

                if (topTitles.Count > 0)
                {
                    promptBuilder.AppendLine("En Başarılı Rakip Başlıkları:");
                    foreach (var title in topTitles)
                    {
                        promptBuilder.AppendLine($"- {title}");
                    }
                }

                if (topTags.Count > 0)
                {
                    promptBuilder.AppendLine($"Pazardaki En Popüler Etiketler: {string.Join(", ", topTags)}");
                }

                var (success, content, _) = await _geminiClient.GenerateOptimizationJsonAsync(
                    systemInstruction,
                    promptBuilder.ToString(),
                    geminiModel,
                    apiKey,
                    cancellationToken);

                if (success && !string.IsNullOrWhiteSpace(content))
                {
                    using var parsed = JsonDocument.Parse(content);
                    var root = parsed.RootElement;

                    var overview = root.TryGetProperty("market_overview", out var ov) ? (ov.GetString() ?? "") : "";
                    var pricing = root.TryGetProperty("pricing_strategy", out var pr) ? (pr.GetString() ?? "") : "";
                    var diffs = ReadStringArray(root, "differentiation_ideas");
                    var recKws = ReadStringArray(root, "recommended_keywords");
                    var actions = ReadStringArray(root, "action_items");

                    if (!string.IsNullOrWhiteSpace(overview) || diffs.Count > 0)
                    {
                        var dto = new MarketAiReportResultDto
                        {
                            Keyword = keyword,
                            UsedAi = true,
                            Provider = "Gemini",
                            Model = geminiModel,
                            MarketOverview = overview,
                            PricingStrategy = pricing,
                            DifferentiationIdeas = diffs,
                            RecommendedKeywords = recKws,
                            ActionItems = actions
                        };
                        dto.ReportHtml = BuildReportHtml(dto);
                        return dto;
                    }
                }
            }
            catch
            {
                // AI çağrısı başarısız olursa deterministik gerçek veri analizine düşer.
            }
        }

        return BuildDeterministicReport(command, keyword, topTitles, topTags);
    }

    private static List<string> ReadStringArray(JsonElement root, string propName)
        => DeterministicMarketReportBuilder.ReadStringArray(root, propName);

    private static MarketAiReportResultDto BuildDeterministicReport(
        MarketAiReportCommand cmd,
        string keyword,
        List<string> topTitles,
        List<string> topTags)
        => DeterministicMarketReportBuilder.BuildDeterministicReport(cmd, keyword, topTitles, topTags);

    private static string BuildReportHtml(MarketAiReportResultDto r)
        => DeterministicMarketReportBuilder.BuildReportHtml(r);

    public IReadOnlyList<SeasonalTrendItem> GetSeasonalTrends(DateTime? referenceDate = null)
    {
        var trendService = new SeasonalTrendService();
        return trendService.GetActiveSeasonalTrends(referenceDate);
    }

    public async Task<CompetitorShopAnalysisDto> AnalyzeCompetitorShopAsync(
        string shopNameOrUrl,
        int limit = 50,
        string authShopId = "53236321",
        CancellationToken cancellationToken = default)
    {
        if (TryExtractEtsyListingInfo(shopNameOrUrl, out long parsedListingId, out _))
        {
            try
            {
                var rawBatch = await _apiClient.GetListingsBatchRawJsonAsync(authShopId, new[] { parsedListingId }, cancellationToken);
                using var batchDoc = JsonDocument.Parse(rawBatch);
                if (batchDoc.RootElement.TryGetProperty("results", out var bResults) && bResults.ValueKind == JsonValueKind.Array && bResults.GetArrayLength() > 0)
                {
                    var firstListing = bResults[0];
                    var shopObj = (firstListing.TryGetProperty("Shop", out var s1) && s1.ValueKind == JsonValueKind.Object) ? s1
                        : ((firstListing.TryGetProperty("shop", out var s2) && s2.ValueKind == JsonValueKind.Object) ? s2 : default);

                    if (shopObj.ValueKind == JsonValueKind.Object && shopObj.TryGetProperty("shop_name", out var sn) && !string.IsNullOrWhiteSpace(sn.GetString()))
                    {
                        shopNameOrUrl = sn.GetString()!;
                    }
                    else if (shopObj.ValueKind == JsonValueKind.Object && shopObj.TryGetProperty("shop_id", out var sid))
                    {
                        shopNameOrUrl = sid.ToString();
                    }
                    else if (firstListing.TryGetProperty("shop_id", out var fsid))
                    {
                        shopNameOrUrl = fsid.ToString();
                    }
                }
            }
            catch
            {
                // En iyi çaba: ürün üzerinden mağaza çözümlenemezse girdi olduğu gibi işlenir.
            }
        }

        var clean = ExtractCompetitorShopIdentifier(shopNameOrUrl);
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new ArgumentException("Lütfen geçerli bir rakip mağaza adı veya Etsy mağaza linki girin.");
        }

        int clampedLimit = Math.Clamp(limit, 1, 100);
        CompetitorShopProfileDto? profile = null;

        // 1. Mağaza profili sorgulama (ID veya İsim üzerinden)
        if (long.TryParse(clean, out var parsedShopId) && parsedShopId > 0)
        {
            try
            {
                var rawShop = await _apiClient.GetShopByIdRawJsonAsync(authShopId, parsedShopId, cancellationToken);
                profile = ParseShopProfileFromJson(rawShop, parsedShopId, clean);
            }
            catch { }
        }
        else
        {
            try
            {
                var rawSearch = await _apiClient.GetShopByNameRawJsonAsync(authShopId, clean, cancellationToken);
                profile = ParseShopProfileFromJson(rawSearch, 0, clean);
            }
            catch { }
        }

        var rawListings = new List<MarketListingItemDto>();

        // 2. Mağaza bulunduysa doğrudan mağazanın aktif ürünlerini çek
        if (profile != null && profile.ShopId > 0)
        {
            try
            {
                var rawListingsJson = await _apiClient.GetShopActiveListingsRawJsonAsync(authShopId, profile.ShopId, clampedLimit, cancellationToken);
                rawListings = ParseShopListingsJson(rawListingsJson, profile);
                if (rawListings.Count > 0)
                {
                    await EnrichWithBatchDetailsAsync(authShopId, rawListings, cancellationToken);
                }
            }
            catch { }
        }

        // 3. Eğer mağaza adı bulunamadıysa veya aktif ürün listesi boş döndüyse, Pazar Arama üzerinden eşleşen mağazayı yakala
        if (rawListings.Count == 0)
        {
            var fallbackSearch = await SearchMarketAsync(new MarketSearchQuery(clean, clampedLimit, "market_score", authShopId), cancellationToken);
            if (fallbackSearch.Listings.Count > 0)
            {
                var matchedGroup = fallbackSearch.Listings
                    .GroupBy(l => l.ShopName, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Key.Equals(clean, StringComparison.OrdinalIgnoreCase) ? 1000 : g.Count())
                    .First();

                var firstItem = matchedGroup.First();
                profile ??= new CompetitorShopProfileDto
                {
                    ShopId = 0,
                    ShopName = !string.IsNullOrWhiteSpace(firstItem.ShopName) ? firstItem.ShopName : clean,
                    ShopUrl = !string.IsNullOrWhiteSpace(firstItem.ShopUrl) ? firstItem.ShopUrl : $"https://www.etsy.com/shop/{clean}",
                    Title = $"{firstItem.ShopName} Etsy Store",
                    TotalSales = firstItem.ShopSales,
                    ReviewCount = firstItem.ReviewCount,
                    ReviewAverage = firstItem.ReviewAverage > 0 ? firstItem.ReviewAverage : 4.9m,
                    ActiveListingCount = matchedGroup.Count()
                };

                rawListings = matchedGroup.Key.Equals(clean, StringComparison.OrdinalIgnoreCase)
                    ? matchedGroup.ToList()
                    : fallbackSearch.Listings;
            }
        }

        profile ??= new CompetitorShopProfileDto
        {
            ShopName = clean,
            ShopUrl = $"https://www.etsy.com/shop/{clean}",
            Title = clean
        };

        if (profile.ActiveListingCount <= 0)
        {
            profile.ActiveListingCount = rawListings.Count;
        }

        // 4. Fiyat, Günlük Satış Hızı ve Aylık Ciro Hesaplamaları
        var priced = rawListings.Where(l => l.PriceUsd > 0).Select(l => l.PriceUsd).OrderBy(p => p).ToList();
        decimal minPrice = priced.Count > 0 ? priced[0] : 0m;
        decimal maxPrice = priced.Count > 0 ? priced[^1] : 0m;
        decimal avgPrice = priced.Count > 0 ? Math.Round(priced.Average(), 2) : 0m;
        decimal medianPrice = priced.Count > 0
            ? (priced.Count % 2 == 0 ? Math.Round((priced[priced.Count / 2 - 1] + priced[priced.Count / 2]) / 2m, 2) : priced[priced.Count / 2])
            : 0m;

        decimal dailyVelocity = CalculateCompetitorDailySalesVelocity(profile, rawListings);
        decimal monthlyTurnover = Math.Round(dailyVelocity * 30m * (avgPrice > 0 ? avgPrice : 25m), 2);
        profile.DailySalesEstimate = dailyVelocity;
        profile.MonthlyRevenueEstimate = monthlyTurnover;

        // 5. Ürün Bazlı EverBee Satış/Ciro & eRank LQS Hesaplaması
        decimal totalWeight = rawListings.Sum(l => (l.Favorites * 2.5m) + (l.Views * 0.08m) + 3m);
        decimal shopMonthlySales = Math.Max(5m, dailyVelocity * 30m);

        var competitorListings = new List<CompetitorListingDto>(rawListings.Count);
        for (int i = 0; i < rawListings.Count; i++)
        {
            var item = rawListings[i];
            decimal itemWeight = (item.Favorites * 2.5m) + (item.Views * 0.08m) + 3m;
            decimal share = totalWeight > 0 ? itemWeight / totalWeight : (rawListings.Count > 0 ? 1m / rawListings.Count : 0m);
            int estMonthlySales = item.PriceUsd > 0
                ? Math.Clamp((int)Math.Round(shopMonthlySales * share), 0, (int)Math.Ceiling(shopMonthlySales))
                : 0;
            decimal estMonthlyRev = Math.Round(estMonthlySales * item.PriceUsd, 2);

            string badge = estMonthlySales >= 15 || item.Favorites >= 150
                ? "🔥 Best Seller"
                : (estMonthlySales >= 5 || item.Favorites >= 30 ? "⭐ Hot Item" : "");

            var (grade, lqsScore, explanation) = CalculateCompetitorLqs(item);
            int multiWordTags = item.Tags.Count(t => t.Trim().Contains(' '));

            competitorListings.Add(new CompetitorListingDto
            {
                Id = item.Id,
                Rank = i + 1,
                Title = item.Title,
                PriceUsd = item.PriceUsd,
                Currency = "USD",
                ListingUrl = item.ListingUrl,
                ImageUrl = item.ImageUrl,
                ImageUrls = item.ImageUrls,
                Favorites = item.Favorites,
                Views = item.Views,
                Quantity = item.Quantity,
                TaxonomyId = item.TaxonomyId,
                SeoScore = item.SeoScore,
                LqsGrade = grade,
                LqsScore = lqsScore,
                LqsExplanation = explanation,
                EstimatedMonthlySales = estMonthlySales,
                EstimatedMonthlyRevenue = estMonthlyRev,
                SalesBadge = badge,
                TitleCharLength = item.Title?.Length ?? 0,
                MissingTagCount = Math.Max(0, 13 - item.Tags.Count),
                MultiWordTagCount = multiWordTags,
                Tags = item.Tags,
                Materials = item.Materials,
                Description = item.Description
            });
        }

        // En yüksek tahmini aylık ciroya göre sırala
        competitorListings = competitorListings
            .OrderByDescending(l => l.EstimatedMonthlyRevenue)
            .ThenByDescending(l => l.Favorites)
            .Select((l, idx) => { l.Rank = idx + 1; return l; })
            .ToList();

        var topTags = BuildCompetitorFrequency(competitorListings.SelectMany(l => l.Tags), competitorListings.Count, 25);
        var topTerms = BuildCompetitorFrequency(
            competitorListings.SelectMany(l => TokenizeTitleWords(l.Title).Distinct(StringComparer.OrdinalIgnoreCase)),
            competitorListings.Count,
            25);

        decimal avgFav = competitorListings.Count > 0 ? Math.Round((decimal)competitorListings.Average(l => l.Favorites), 1) : 0m;
        decimal avgViews = competitorListings.Count > 0 ? Math.Round((decimal)competitorListings.Average(l => l.Views), 1) : 0m;
        int avgSeo = competitorListings.Count > 0 ? (int)Math.Round(competitorListings.Average(l => l.LqsScore)) : 0;
        int strengthScore = CalculateCompetitorStrength(profile, competitorListings, avgSeo);

        profile.AveragePriceUsd = avgPrice;
        profile.MinPriceUsd = minPrice;
        profile.MaxPriceUsd = maxPrice;
        profile.MedianPriceUsd = medianPrice;
        profile.CompetitorStrengthScore = strengthScore;
        profile.AverageLqsGrade = avgSeo >= 90 ? "A+" : (avgSeo >= 80 ? "A" : (avgSeo >= 68 ? "B" : (avgSeo >= 50 ? "C" : "D")));
        profile.BestsellerCount = competitorListings.Count(l => l.SalesBadge.Contains("Best Seller", StringComparison.OrdinalIgnoreCase));

        return new CompetitorShopAnalysisDto
        {
            Shop = profile,
            Listings = competitorListings,
            TopTags = topTags,
            TopTitleTerms = topTerms,
            MinimumPrice = minPrice,
            MaximumPrice = maxPrice,
            AveragePrice = avgPrice,
            MedianPrice = medianPrice,
            PriceCurrency = "USD",
            AverageFavorites = avgFav,
            AverageViews = avgViews,
            AverageSeoScore = avgSeo,
            CompetitorStrengthScore = strengthScore,
            EstimatedDailySalesVelocity = dailyVelocity,
            EstimatedMonthlyTurnover = monthlyTurnover,
            AiCompetitiveGapInsight = BuildCompetitorGapInsight(profile, competitorListings, avgPrice),
            RetrievedAtUtc = DateTimeOffset.UtcNow
        };
    }

    private static string ExtractCompetitorShopIdentifier(string? input)
        => CompetitorScoringEngine.ExtractCompetitorShopIdentifier(input);

    private static CompetitorShopProfileDto? ParseShopProfileFromJson(string rawJson, long fallbackId, string fallbackName)
        => EtsyMarketJsonParser.ParseShopProfileFromJson(rawJson, fallbackId, fallbackName);

    private static List<MarketListingItemDto> ParseShopListingsJson(string rawJson, CompetitorShopProfileDto profile)
        => EtsyMarketJsonParser.ParseShopListingsJson(rawJson, profile);

    private static decimal CalculateCompetitorDailySalesVelocity(CompetitorShopProfileDto shop, List<MarketListingItemDto> listings)
        => CompetitorScoringEngine.CalculateCompetitorDailySalesVelocity(shop, listings);

    private static (string Grade, int Score, string Explanation) CalculateCompetitorLqs(MarketListingItemDto listing)
        => CompetitorScoringEngine.CalculateCompetitorLqs(listing);

    private static int CalculateCompetitorStrength(CompetitorShopProfileDto shop, List<CompetitorListingDto> listings, int avgSeo)
        => CompetitorScoringEngine.CalculateCompetitorStrength(shop, listings, avgSeo);

    private static List<CompetitorFrequencyItemDto> BuildCompetitorFrequency(IEnumerable<string> values, int listingCount, int limit)
        => CompetitorScoringEngine.BuildCompetitorFrequency(values, listingCount, limit);

    private static IEnumerable<string> TokenizeTitleWords(string? title)
        => CompetitorScoringEngine.TokenizeTitleWords(title);

    private static string BuildCompetitorGapInsight(CompetitorShopProfileDto shop, List<CompetitorListingDto> listings, decimal avgPrice)
        => CompetitorScoringEngine.BuildCompetitorGapInsight(shop, listings, avgPrice);

    public async Task<CompetitorListingInventoryDto> GetListingInventoryAsync(
        long listingId,
        string authShopId = "53236321",
        CancellationToken cancellationToken = default)
    {
        var result = new CompetitorListingInventoryDto { ListingId = listingId };
        if (listingId <= 0) return result;

        string rawJson = string.Empty;
        string? apiError = null;
        try
        {
            rawJson = await _apiClient.GetListingInventoryRawJsonAsync(authShopId, listingId, cancellationToken);
        }
        catch (Exception ex)
        {
            rawJson = string.Empty;
            apiError = ex.Message;
        }

        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            TryParseInventoryApiJson(rawJson, result);
        }

        if (result.HasVariations)
        {
            result.Source = "etsy_api_v3";
            return result;
        }

        // Etsy API v3 rakip ilanın envanterine izin vermediyse (403/401) veya boş döndüyse public listing sayfasından çekmeyi dene
        try
        {
            var publicHtml = await _apiClient.GetPublicListingPageHtmlAsync(listingId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(publicHtml))
            {
                var parsedFromHtml = EtsyPublicListingVariationParser.Parse(listingId, publicHtml);
                if (parsedFromHtml.HasVariations)
                {
                    return parsedFromHtml;
                }
            }
        }
        catch
        {
            // Public sayfa erişilemezse (ör. DataDome/ağ hatası) sessizce mevcut sonucu dön
        }

        result.Source = "unavailable";
        result.WarningMessage = !string.IsNullOrWhiteSpace(apiError)
            ? $"Varyasyonlar çekilemedi ({apiError})."
            : "Varyasyon verisi Etsy API veya public sayfadan alınamadı (bot koruması/yetki kısıtı olabilir).";

        return result;
    }

    private static void TryParseInventoryApiJson(string rawJson, CompetitorListingInventoryDto result)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var groupOrder = new List<string>();
            var groupMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var rawProducts = new List<(Dictionary<string, string> PropValues, string? Sku, long? ImageId, JsonElement Offerings)>();

            foreach (var prod in products.EnumerateArray())
            {
                if (prod.TryGetProperty("is_deleted", out var del) && del.ValueKind == JsonValueKind.True) continue;

                var prodPropMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (prod.TryGetProperty("property_values", out var pvs) && pvs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var pv in pvs.EnumerateArray())
                    {
                        var rawPropName = pv.TryGetProperty("property_name", out var pn) ? (pn.GetString() ?? "") : "";
                        var propName = WebUtility.HtmlDecode(rawPropName).Trim();
                        if (string.IsNullOrWhiteSpace(propName)) continue;

                        if (!groupMap.TryGetValue(propName, out var valSet))
                        {
                            valSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            groupMap[propName] = valSet;
                            groupOrder.Add(propName);
                        }

                        var scaleName = pv.TryGetProperty("scale_name", out var sn) && sn.ValueKind == JsonValueKind.String
                            ? WebUtility.HtmlDecode(sn.GetString() ?? "").Trim()
                            : string.Empty;

                        if (pv.TryGetProperty("values", out var vals) && vals.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var valItem in vals.EnumerateArray())
                            {
                                var decodedVal = WebUtility.HtmlDecode(valItem.GetString() ?? "").Trim();
                                if (string.IsNullOrWhiteSpace(decodedVal)) continue;

                                var fullVal = !string.IsNullOrWhiteSpace(scaleName) &&
                                              !decodedVal.Contains(scaleName, StringComparison.OrdinalIgnoreCase)
                                    ? $"{decodedVal} {scaleName}"
                                    : decodedVal;

                                valSet.Add(fullVal);
                                if (!prodPropMap.ContainsKey(propName))
                                {
                                    prodPropMap[propName] = fullVal;
                                }
                            }
                        }
                    }
                }

                string? sku = prod.TryGetProperty("sku", out var skuProp) && skuProp.ValueKind == JsonValueKind.String
                    ? skuProp.GetString()?.Trim()
                    : null;

                long? imageId = null;
                if (prod.TryGetProperty("image_ids", out var imgIds) && imgIds.ValueKind == JsonValueKind.Array)
                {
                    foreach (var idEl in imgIds.EnumerateArray())
                    {
                        if (idEl.TryGetInt64(out var parsedImgId) && parsedImgId > 0)
                        {
                            imageId = parsedImgId;
                            break;
                        }
                    }
                }

                if (prod.TryGetProperty("offerings", out var offs) && offs.ValueKind == JsonValueKind.Array)
                {
                    rawProducts.Add((prodPropMap, sku, imageId, offs.Clone()));
                }
            }

            if (groupOrder.Count == 0) return;

            var offeringsList = new List<CompetitorVariationOfferingDto>();
            foreach (var (prodPropMap, sku, imageId, offs) in rawProducts)
            {
                var orderedParts = new List<string>();
                foreach (var gName in groupOrder.Take(2))
                {
                    if (prodPropMap.TryGetValue(gName, out var val) && !string.IsNullOrWhiteSpace(val))
                    {
                        orderedParts.Add(val);
                    }
                }

                var key = orderedParts.Count > 0 ? string.Join(" / ", orderedParts) : "Standart";

                foreach (var off in offs.EnumerateArray())
                {
                    if (off.TryGetProperty("is_deleted", out var offDel) && offDel.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

                    decimal priceUsd = 0m;
                    if (off.TryGetProperty("price", out var pObj) && pObj.ValueKind == JsonValueKind.Object)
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

                    int qty = off.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qVal) ? qVal : 1;
                    bool enabled = !off.TryGetProperty("is_enabled", out var en) || en.GetBoolean();

                    offeringsList.Add(new CompetitorVariationOfferingDto
                    {
                        Key = key,
                        Price = Math.Round(priceUsd, 2),
                        Quantity = qty,
                        Active = enabled,
                        Sku = string.IsNullOrWhiteSpace(sku) ? null : sku,
                        ImageId = imageId
                    });
                }
            }

            var groups = groupOrder.Select(gName => new CompetitorVariationGroupDto
            {
                Name = gName,
                Values = groupMap[gName].ToList()
            }).ToList();

            if (groups.Count > 0)
            {
                result.HasVariations = true;
                result.Groups = groups;
                result.VarType1 = groups[0].Name;
                result.VarValues1 = string.Join(", ", groups[0].Values);
                if (groups.Count > 1)
                {
                    result.EnableVar2 = true;
                    result.VarType2 = groups[1].Name;
                    result.VarValues2 = string.Join(", ", groups[1].Values);
                }
                result.Offerings = offeringsList;
            }
        }
        catch
        {
            // fallback gracefully
        }
    }

    public async Task<AiLqsImprovementResultDto> ImproveListingLqsWithAiAsync(
        AiLqsImprovementCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command == null) throw new ArgumentNullException(nameof(command));

        if (_geminiClient != null && !string.IsNullOrWhiteSpace(command.ApiKey))
        {
            try
            {
                var systemPrompt = """
                You are Etsy LQS Doctor & SEO Master.
                Optimize this Etsy listing to achieve a flawless 100/100 Listing Quality Score (LQS).
                Rules:
                1. Title: 125-140 characters. Put high-search intent keywords first. Use readable separators (e.g. ' | ' or ' - '). No keyword stuffing.
                2. Tags: Exactly 13 tags. Each tag MUST be 20 characters or fewer. Use 2-3 word long-tail phrases. No duplicate tags.
                3. Description: Structured, high-converting product description. First 160 characters optimized for Google SEO meta description, followed by key features, dimensions, care guide, and why choose handmade.
                4. Variations: Analyze the listing title, description, materials, and category, then recommend 1-2 product-specific English variation groups (do NOT invent generic unrelated presets; preserve measurements/colors already in the listing if present).
                5. Output strictly JSON with no markdown wrapping:
                {
                  "optimized_title": "...",
                  "optimized_tags": ["tag 1", "tag 2", ..., "tag 13"],
                  "optimized_description": "...",
                  "suggested_materials": ["mat 1", "mat 2"],
                  "variations": [
                    { "name": "<Product-specific Etsy variation group name>", "values": ["<Option 1>", "<Option 2>", "<Option 3>"] }
                  ],
                  "audit_summary": "...",
                  "improvement_highlights": ["Etiket sayısı 13'e tamamlandı", "Başlık 138 karaktere optimize edildi", "Ürüne özel varyasyon yapısı önerildi"]
                }
                """;

                var userPrompt = $"""
                Listing ID: {command.ListingId}
                Current Title: {command.Title}
                Current Tags ({command.Tags?.Count ?? 0}/13): {string.Join(", ", command.Tags ?? [])}
                Current Price: ${command.PriceUsd:F2}
                Current Category: {command.Category}
                Current Materials: {string.Join(", ", command.Materials ?? [])}
                Current Description: {command.Description}
                Current LQS Score: {command.CurrentLqsScore}/100
                """;

                var model = !string.IsNullOrWhiteSpace(command.Model) ? command.Model : "gemini-2.5-flash";
                var (success, content, error) = await _geminiClient.GenerateOptimizationJsonAsync(
                    systemPrompt, userPrompt, model, command.ApiKey, cancellationToken);

                if (success && !string.IsNullOrWhiteSpace(content))
                {
                    var cleanJson = content.Trim();
                    if (cleanJson.StartsWith("```json")) cleanJson = cleanJson[7..];
                    if (cleanJson.StartsWith("```")) cleanJson = cleanJson[3..];
                    if (cleanJson.EndsWith("```")) cleanJson = cleanJson[..^3];
                    cleanJson = cleanJson.Trim();

                    using var doc = JsonDocument.Parse(cleanJson);
                    var root = doc.RootElement;

                    string optTitle = root.TryGetProperty("optimized_title", out var ot) ? (ot.GetString() ?? "") : command.Title;
                    var optTags = new List<string>();
                    if (root.TryGetProperty("optimized_tags", out var ota) && ota.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in ota.EnumerateArray())
                        {
                            var s = el.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                if (s.Length > 20) s = s[..20].Trim();
                                optTags.Add(s);
                            }
                        }
                    }

                    string optDesc = root.TryGetProperty("optimized_description", out var od) ? (od.GetString() ?? "") : (command.Description ?? "");
                    var mats = new List<string>();
                    if (root.TryGetProperty("suggested_materials", out var sm) && sm.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in sm.EnumerateArray())
                        {
                            var s = el.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(s)) mats.Add(s);
                        }
                    }

                    var vars = new List<CompetitorVariationGroupDto>();
                    if (root.TryGetProperty("variations", out var vArr) && vArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var vObj in vArr.EnumerateArray())
                        {
                            var vName = vObj.TryGetProperty("name", out var vn) ? (vn.GetString() ?? "") : "";
                            var vVals = new List<string>();
                            if (vObj.TryGetProperty("values", out var vv) && vv.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var vel in vv.EnumerateArray())
                                {
                                    var str = vel.GetString()?.Trim();
                                    if (!string.IsNullOrWhiteSpace(str)) vVals.Add(str);
                                }
                            }
                            if (!string.IsNullOrWhiteSpace(vName) && vVals.Count > 0)
                            {
                                vars.Add(new CompetitorVariationGroupDto { Name = vName, Values = vVals });
                            }
                        }
                    }

                    string auditSummary = root.TryGetProperty("audit_summary", out var asProp)
                        ? (asProp.GetString() ?? "")
                        : $"Yapay zeka denetimi: {command.CurrentLqsScore} puanlık listeleme 100/100 LQS seviyesine optimize edildi.";

                    var highlights = new List<string>();
                    if (root.TryGetProperty("improvement_highlights", out var ih) && ih.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in ih.EnumerateArray())
                        {
                            var s = el.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(s)) highlights.Add(s);
                        }
                    }

                    if (optTags.Count > 0 && !string.IsNullOrWhiteSpace(optTitle))
                    {
                        return new AiLqsImprovementResultDto
                        {
                            ListingId = command.ListingId,
                            OptimizedTitle = optTitle,
                            OptimizedTags = optTags.Take(13).ToList(),
                            OptimizedDescription = optDesc,
                            SuggestedMaterials = mats.Count > 0 ? mats : (command.Materials ?? []),
                            SuggestedVariations = vars,
                            TargetLqsScore = 100,
                            TargetLqsGrade = "A+",
                            LqsDoctorAuditSummary = auditSummary,
                            ImprovementHighlights = highlights,
                            UsedAi = true,
                            Provider = command.Provider ?? "AI"
                        };
                    }
                }
            }
            catch
            {
                // Fall back to deterministic optimizer
            }
        }

        return GenerateDeterministicLqsImprovement(command);
    }

    private static AiLqsImprovementResultDto GenerateDeterministicLqsImprovement(AiLqsImprovementCommand command)
        => DeterministicMarketReportBuilder.GenerateDeterministicLqsImprovement(command);

    /// <summary>
    /// Girdi metninin bir Etsy ürün URL'si (veya listing_id) olup olmadığını tespit eder.
    /// URL içindeki listing_id ve anahtar kelime ipuçlarını (ga_search_query, q veya URL slug) çıkarır.
    /// </summary>
    public static bool TryExtractEtsyListingInfo(string? input, out long listingId, out string fallbackKeyword)
        => EtsyMarketJsonParser.TryExtractEtsyListingInfo(input, out listingId, out fallbackKeyword);

    /// <summary>
    /// Ham Etsy API JSON nesnesinden (active listing veya batch listing) MarketListingItemDto üretir.
    /// </summary>
    public static MarketListingItemDto ParseSingleListingJson(JsonElement item)
        => EtsyMarketJsonParser.ParseSingleListingJson(item);

    private static string? TryPickThumbnailFromImage(JsonElement img)
        => EtsyMarketJsonParser.TryPickThumbnailFromImage(img);

    private static void ApplyListingTypeMetadata(
        JsonElement item,
        MarketListingItemDto target,
        bool allowFallbackWhenTypeAbsent)
        => EtsyMarketJsonParser.ApplyListingTypeMetadata(item, target, allowFallbackWhenTypeAbsent);

    private static MarketSearchResponse CreateSingleListingResponse(MarketListingItemDto targetListing, string keyword)
    {
        targetListing.ListingRank = 1;
        targetListing.IsTargetListing = true;
        RecalculateListingMetrics(targetListing, keyword);

        var kpis = new MarketSummaryKpisDto
        {
            TotalListings = 1,
            Currency = "USD",
            AveragePrice = targetListing.PriceUsd,
            MinPrice = targetListing.PriceUsd,
            MaxPrice = targetListing.PriceUsd,
            MedianPrice = targetListing.PriceUsd,
            AverageFavorites = targetListing.Favorites,
            AverageViews = targetListing.Views,
            TotalEstimatedMarketRevenue = targetListing.EstimatedMonthlyRevenue,
            AverageEstimatedMonthlySales = targetListing.EstimatedMonthlySales,
            TopSellerMonthlyRevenue = targetListing.EstimatedMonthlyRevenue,
            FreeShippingRatioPct = targetListing.HasFreeShipping ? 100 : 0,
            BestsellerCount = targetListing.IsBestseller ? 1 : 0,
            HighOpportunityCount = targetListing.IsOpportunityListing ? 1 : 0,
            UniqueShopCount = 1,
            TopShopName = targetListing.ShopName,
            TopShopSales = targetListing.ShopSales,
            TopShopConcentrationPct = 100,
            OpportunityScore = 75
        };

        return new MarketSearchResponse
        {
            Keyword = keyword,
            TargetListingId = targetListing.Id,
            Total = 1,
            Kpis = kpis,
            Listings = [targetListing]
        };
    }

}
