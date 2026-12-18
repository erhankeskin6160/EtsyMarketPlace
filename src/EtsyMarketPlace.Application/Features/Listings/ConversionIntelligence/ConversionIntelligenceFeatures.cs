using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Domain.ListingOptimization;
using MediatR;

namespace EtsyMarketPlace.Application.Features.Listings.ConversionIntelligence;

// ============================================================================
// 1. Yorum & İade Zekâsı (Reviews API + Receipts + Risk Skoru)
// ============================================================================

public sealed record GetReviewRefundIntelligenceQuery(
    string ShopId,
    int LookbackDays = 180,
    int ListingLimit = 60) : IRequest<ServiceResponse>;

public sealed class GetReviewRefundIntelligenceHandler(
    IEtsyListingApiClient listingApiClient,
    IEtsyDataClient etsyDataClient) : IRequestHandler<GetReviewRefundIntelligenceQuery, ServiceResponse>
{
    private const decimal FallbackFxRate = 48.25m;

    public async Task<ServiceResponse> Handle(GetReviewRefundIntelligenceQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("ShopId zorunludur.", HttpStatusCode.BadRequest);

        int lookbackDays = Math.Clamp(request.LookbackDays, 7, 730);
        int listingLimit = Math.Clamp(request.ListingLimit, 1, 100);
        var now = DateTimeOffset.UtcNow;
        var start = now.AddDays(-lookbackDays);

        var warnings = new List<string>();

        // 1. Aktif ilanlar
        List<ParsedListing> parsedListings;
        try
        {
            var rawJson = await listingApiClient.GetShopListingsRawJsonAsync(request.ShopId, listingLimit, cancellationToken);
            parsedListings = ConversionListingJsonParser.ParseListings(rawJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ServiceResponse.CreateError($"Aktif ilanlar Etsy'den okunamadı: {ex.Message}", HttpStatusCode.BadGateway);
        }

        // 2. Canlı yorumlar (Reviews API — en güncel 200 yorum)
        var reviews = new List<EtsyShopReviewDto>();
        try
        {
            var page1 = await listingApiClient.GetShopReviewsAsync(request.ShopId, 100, 0, cancellationToken);
            reviews.AddRange(page1);
            if (page1.Count == 100)
            {
                var page2 = await listingApiClient.GetShopReviewsAsync(request.ShopId, 100, 100, cancellationToken);
                reviews.AddRange(page2);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warnings.Add($"Etsy Reviews API geçici olarak okunamadı: {ex.Message}");
        }

        // 3. Sipariş / iade kayıtları (son N gün)
        IReadOnlyList<EtsyDashboardReceipt> receipts = Array.Empty<EtsyDashboardReceipt>();
        try
        {
            receipts = await etsyDataClient.GetShopReceiptsAsync(request.ShopId, start, now, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warnings.Add($"Sipariş geçmişi geçici olarak okunamadı: {ex.Message}");
        }

        // 4. Kargo ve hazırlık profilleri (öneri eşleştirmesi için)
        IReadOnlyList<EtsyShippingProfileSummaryDto> shippingProfiles = Array.Empty<EtsyShippingProfileSummaryDto>();
        IReadOnlyList<EtsyReadinessStateSummaryDto> readinessStates = Array.Empty<EtsyReadinessStateSummaryDto>();
        try
        {
            shippingProfiles = await listingApiClient.GetShopShippingProfilesAsync(request.ShopId, cancellationToken);
            readinessStates = await listingApiClient.GetShopReadinessStatesAsync(request.ShopId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        // 5. Siparişleri listing_id bazında topla
        var fxRate = HistoricalExchangeRateProvider.GetRateForDate(now.UtcDateTime.Date, FallbackFxRate);
        var orderStats = new Dictionary<long, OrderStat>();

        foreach (var receipt in receipts)
        {
            if (receipt.Items is null || receipt.Items.Count == 0) continue;
            bool isRefundedOrCanceled = receipt.IsCanceled || receipt.RefundedAmount > 0m;
            decimal perItemSalesUsd = receipt.GrandTotal / receipt.Items.Count;
            decimal perItemRefundUsd = isRefundedOrCanceled
                ? (receipt.RefundedAmount > 0m ? receipt.RefundedAmount : receipt.GrandTotal) / receipt.Items.Count
                : 0m;

            foreach (var item in receipt.Items)
            {
                if (item.ListingId <= 0) continue;
                var curr = orderStats.TryGetValue(item.ListingId, out var s) ? s : new OrderStat(0, 0, 0m, 0m);
                orderStats[item.ListingId] = new OrderStat(
                    curr.Total + 1,
                    curr.Refunded + (isRefundedOrCanceled ? 1 : 0),
                    curr.SalesUsd + perItemSalesUsd,
                    curr.RefundUsd + perItemRefundUsd
                );
            }
        }

        // 6. Yorumları listing_id bazında grupla
        var reviewsByListing = reviews
            .Where(r => r.ListingId > 0)
            .GroupBy(r => r.ListingId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).ToList());

        // 7. Her ilan için Domain risk skorunu hesapla
        var riskItems = new List<ListingRefundRiskItemDto>(parsedListings.Count);
        foreach (var l in parsedListings)
        {
            var stats = orderStats.TryGetValue(l.ListingId, out var st) ? st : new OrderStat(0, 0, 0m, 0m);
            var listingReviews = reviewsByListing.TryGetValue(l.ListingId, out var lr) ? lr : new List<EtsyShopReviewDto>();

            var eval = ListingHealthRiskCalculator.Evaluate(new ListingHealthRiskInput(
                ListingId: l.ListingId,
                TotalOrderCount: stats.Total,
                RefundedOrCanceledCount: stats.Refunded,
                TotalSalesUsd: stats.SalesUsd,
                RefundLossUsd: stats.RefundUsd,
                Reviews: listingReviews.Select(r => new ListingReviewSignal(r.Rating, r.Review, r.CreatedAt)).ToList(),
                HasVideo: l.HasVideoHint,
                TagCount: l.TagCount));

            decimal refundUsd = Math.Round(stats.RefundUsd, 2);
            decimal refundTry = Math.Round(refundUsd * fxRate, 2);

            riskItems.Add(new ListingRefundRiskItemDto(
                ListingId: l.ListingId,
                Title: l.Title,
                Url: l.Url,
                ThumbnailUrl: l.ThumbnailUrl,
                PriceUsd: l.PriceUsd,
                Views: l.Views,
                NumFavorers: l.NumFavorers,
                TagCount: l.TagCount,
                Description: l.Description,
                ShippingProfileId: l.ShippingProfileId,
                ReadinessStateId: l.ReadinessStateId,
                HealthScore: eval.HealthScore,
                RiskLevel: eval.RiskLevel,
                TotalOrders: stats.Total,
                RefundedOrders: stats.Refunded,
                RefundRatePct: eval.RefundRatePct,
                RefundLossUsd: refundUsd,
                RefundLossTry: refundTry,
                ReviewCount: listingReviews.Count,
                AverageRating: eval.AverageRating,
                LowRatingCount: eval.LowRatingCount,
                DetectedRootCauses: eval.DetectedRootCauses,
                RecommendedActionSummary: eval.RecommendedActionSummary,
                RecentReviews: listingReviews.Take(8).ToList()));
        }

        // En riskli & en çok iade zararı yazan ilanlar en üstte
        var sorted = riskItems
            .OrderByDescending(x => x.RefundLossUsd)
            .ThenBy(x => x.HealthScore)
            .ThenByDescending(x => x.LowRatingCount)
            .ToList();

        var totalRefundUsd = Math.Round(sorted.Sum(x => x.RefundLossUsd), 2);
        var summary = new ReviewRefundIntelligenceSummaryDto(
            ShopId: request.ShopId,
            LookbackDays: lookbackDays,
            AnalyzedListingCount: sorted.Count,
            TotalReviewCount: reviews.Count,
            StoreAverageRating: reviews.Count > 0 ? Math.Round((decimal)reviews.Average(r => r.Rating), 2) : 0m,
            LowRatingReviewCount: reviews.Count(r => r.Rating <= 3),
            HighRiskListingCount: sorted.Count(x => x.RiskLevel == "high"),
            TotalRefundedOrders: sorted.Sum(x => x.RefundedOrders),
            TotalRefundLossUsd: totalRefundUsd,
            TotalRefundLossTry: Math.Round(totalRefundUsd * fxRate, 2),
            Listings: sorted,
            ShippingProfiles: shippingProfiles,
            ReadinessStates: readinessStates,
            Warning: warnings.Count > 0 ? string.Join(" | ", warnings) : null);

        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, summary);
    }

    private sealed record OrderStat(int Total, int Refunded, decimal SalesUsd, decimal RefundUsd);
}

// ============================================================================
// 2. AI Alıcı Koruma Bloğu & Profil Önerisi (Önizleme / Diff)
// ============================================================================

public sealed record SuggestListingProtectionFixCommand(
    string ShopId,
    long ListingId,
    string Title,
    string CurrentDescription,
    IReadOnlyList<string> DetectedRootCauses,
    IReadOnlyList<string> LowRatingReviewSamples,
    long? CurrentShippingProfileId,
    long? CurrentReadinessStateId,
    string? ApiKey = null,
    string? Model = null) : IRequest<ServiceResponse>;

public sealed class SuggestListingProtectionFixHandler(
    IGeminiListingApiClient geminiClient,
    IEtsyListingApiClient listingApiClient) : IRequestHandler<SuggestListingProtectionFixCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SuggestListingProtectionFixCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0)
            return ServiceResponse.CreateError("ShopId ve geçerli ListingId zorunludur.", HttpStatusCode.BadRequest);

        var causes = request.DetectedRootCauses ?? Array.Empty<string>();
        var currentDesc = request.CurrentDescription ?? string.Empty;

        // Kargo/hazırlık profili iyileştirme önerisi (özellikle shipping_delay / breakage varsa)
        long? suggestedShipId = null;
        string? suggestedShipReason = null;
        long? suggestedReadyId = null;
        string? suggestedReadyReason = null;

        if (causes.Contains(ListingHealthRiskCalculator.CauseShippingDelay))
        {
            var profiles = await listingApiClient.GetShopShippingProfilesAsync(request.ShopId, cancellationToken);
            var currentProf = profiles.FirstOrDefault(p => p.ShippingProfileId == request.CurrentShippingProfileId);
            var saferProf = profiles
                .Where(p => p.ShippingProfileId != request.CurrentShippingProfileId && p.MaxProcessingDays > (currentProf?.MaxProcessingDays ?? 0))
                .OrderBy(p => p.MaxProcessingDays)
                .FirstOrDefault();

            if (saferProf is not null)
            {
                suggestedShipId = saferProf.ShippingProfileId;
                suggestedShipReason = $"Gecikme kaynaklı iadeleri önlemek için daha güvenli hazırlık süresine sahip '{saferProf.Title}' ({saferProf.MinProcessingDays}-{saferProf.MaxProcessingDays} gün) kargo profiline geçiş önerilir.";
            }

            var states = await listingApiClient.GetShopReadinessStatesAsync(request.ShopId, cancellationToken);
            var currentState = states.FirstOrDefault(s => s.ReadinessStateId == request.CurrentReadinessStateId);
            var saferState = states
                .Where(s => s.ReadinessStateId != request.CurrentReadinessStateId && s.MaxProcessingTime > (currentState?.MaxProcessingTime ?? 0))
                .OrderBy(s => s.MaxProcessingTime)
                .FirstOrDefault();

            if (saferState is not null)
            {
                suggestedReadyId = saferState.ReadinessStateId;
                suggestedReadyReason = $"Hazırlık durumunu '{saferState.ReadinessState}' ({saferState.MinProcessingTime}-{saferState.MaxProcessingTime} {saferState.ProcessingTimeUnit}) olarak güncellemek teslimat beklentisini korur.";
            }
        }

        // AI ile kişiselleştirilmiş İngilizce Alıcı Koruma bloğu üret (API anahtarı yoksa deterministik yedek)
        string block = ListingHealthRiskCalculator.BuildFallbackBuyerProtectionBlock(causes, request.Title);
        string rationale = "Tespit edilen iade ve yorum kök nedenlerine göre standart alıcı koruma ve netleştirme bloğu oluşturuldu.";
        bool usedAi = false;
        string? modelUsed = null;

        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            try
            {
                var sysPrompt = """
                    You are a senior Etsy Conversion & Trust specialist for 3D-printed / handmade collectibles.
                    Return STRICT JSON with keys: "protectionBlock" (string, concise English section starting with "\n\n---\nBUYER PROTECTION & PRODUCT DETAILS\n" with 3-5 clear bullet points addressing the root causes without sounding defensive) and "rationale" (string, short Turkish explanation of why this reduces refunds).
                    Never invent fake dimensions or false warranties.
                    """;

                var userPrompt =
                    $"Listing Title: {request.Title}\n" +
                    $"Detected Root Causes: {string.Join(", ", causes)}\n" +
                    $"Sample Low-Rating Reviews:\n{string.Join("\n- ", (request.LowRatingReviewSamples ?? Array.Empty<string>()).Take(5))}\n" +
                    $"Existing Description (tail): {(currentDesc.Length > 600 ? currentDesc[^600..] : currentDesc)}";

                var model = string.IsNullOrWhiteSpace(request.Model) ? "gemini-2.5-flash" : request.Model.Trim();
                var aiRes = await geminiClient.GenerateOptimizationJsonWithUsageAsync(
                    sysPrompt, userPrompt, model, request.ApiKey.Trim(), 700, cancellationToken);

                if (aiRes.Success && !string.IsNullOrWhiteSpace(aiRes.Content))
                {
                    var parsed = TryParseProtectionJson(aiRes.Content);
                    if (!string.IsNullOrWhiteSpace(parsed.Block))
                    {
                        block = parsed.Block!;
                        if (!string.IsNullOrWhiteSpace(parsed.Rationale))
                            rationale = parsed.Rationale!;
                        usedAi = true;
                        modelUsed = string.IsNullOrWhiteSpace(aiRes.ResolvedModel) ? model : aiRes.ResolvedModel;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex; // Yedek deterministik blok ile devam et
            }
        }

        var proposedFull = string.IsNullOrWhiteSpace(currentDesc)
            ? block.TrimStart()
            : currentDesc.TrimEnd() + "\n" + block.TrimStart();

        var suggestion = new ProtectionFixSuggestionDto(
            ListingId: request.ListingId,
            OriginalDescription: currentDesc,
            SuggestedProtectionBlock: block.Trim(),
            ProposedFullDescription: proposedFull,
            AddressedRootCauses: causes,
            Rationale: rationale,
            SuggestedShippingProfileId: suggestedShipId,
            SuggestedShippingProfileReason: suggestedShipReason,
            SuggestedReadinessStateId: suggestedReadyId,
            SuggestedReadinessStateReason: suggestedReadyReason,
            UsedAi: usedAi,
            ModelUsed: modelUsed);

        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, suggestion);
    }

    private static (string? Block, string? Rationale) TryParseProtectionJson(string raw)
    {
        try
        {
            var cleaned = raw.Trim();
            if (cleaned.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNl = cleaned.IndexOf('\n');
                var lastFence = cleaned.LastIndexOf("```", StringComparison.Ordinal);
                if (firstNl > 0 && lastFence > firstNl)
                    cleaned = cleaned[(firstNl + 1)..lastFence].Trim();
            }

            using var doc = JsonDocument.Parse(cleaned);
            var root = doc.RootElement;
            var block = root.TryGetProperty("protectionBlock", out var b) ? b.GetString() : null;
            var rationale = root.TryGetProperty("rationale", out var r) ? r.GetString() : null;
            return (block, rationale);
        }
        catch
        {
            return (null, null);
        }
    }
}

// ============================================================================
// 3. Onaylı Alıcı Koruma & Profil Güncellemesini Canlı Etsy'ye Uygulama
// ============================================================================

public sealed record ApplyListingProtectionFixCommand(
    string ShopId,
    long ListingId,
    string? NewDescription,
    long? ShippingProfileId,
    long? ReadinessStateId) : IRequest<ServiceResponse>;

public sealed class ApplyListingProtectionFixHandler(
    IEtsyListingApiClient listingApiClient) : IRequestHandler<ApplyListingProtectionFixCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ApplyListingProtectionFixCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0)
            return ServiceResponse.CreateError("ShopId ve geçerli ListingId zorunludur.", HttpStatusCode.BadRequest);

        var fields = new List<KeyValuePair<string, string>>();
        if (!string.IsNullOrWhiteSpace(request.NewDescription))
            fields.Add(new("description", request.NewDescription.Trim()));
        if (request.ShippingProfileId is > 0)
            fields.Add(new("shipping_profile_id", request.ShippingProfileId.Value.ToString(CultureInfo.InvariantCulture)));
        if (request.ReadinessStateId is > 0)
            fields.Add(new("readiness_state_id", request.ReadinessStateId.Value.ToString(CultureInfo.InvariantCulture)));

        if (fields.Count == 0)
            return ServiceResponse.CreateError("Güncellenecek en az bir alan (açıklama, kargo profili veya hazırlık durumu) gereklidir.", HttpStatusCode.BadRequest);

        var (ok, _, err) = await listingApiClient.UpdateListingRawAsync(
            request.ShopId,
            request.ListingId.ToString(CultureInfo.InvariantCulture),
            fields,
            cancellationToken);

        if (!ok)
            return ServiceResponse.CreateError(err ?? "Etsy ilanı güncellenemedi.", HttpStatusCode.BadGateway);

        return ServiceResponse.CreateSuccess("İlan koruma ve profil güncellemeleri canlı Etsy'ye uygulandı.", new
        {
            listingId = request.ListingId,
            updatedFields = fields.Select(f => f.Key).ToList()
        });
    }
}

// ============================================================================
// 4. Video & Dönüşüm Stüdyosu (Listing Videos API)
// ============================================================================

public sealed record GetListingVideoAuditQuery(
    string ShopId,
    int Limit = 40) : IRequest<ServiceResponse>;

public sealed class GetListingVideoAuditHandler(
    IEtsyListingApiClient listingApiClient) : IRequestHandler<GetListingVideoAuditQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetListingVideoAuditQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("ShopId zorunludur.", HttpStatusCode.BadRequest);

        int limit = Math.Clamp(request.Limit, 1, 60);

        List<ParsedListing> parsedListings;
        try
        {
            var rawJson = await listingApiClient.GetShopListingsRawJsonAsync(request.ShopId, limit, cancellationToken);
            parsedListings = ConversionListingJsonParser.ParseListings(rawJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ServiceResponse.CreateError($"Aktif ilanlar Etsy'den okunamadı: {ex.Message}", HttpStatusCode.BadGateway);
        }

        using var throttle = new SemaphoreSlim(4, 4);
        var tasks = parsedListings.Select(async l =>
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                IReadOnlyList<EtsyListingVideoDto> videos;
                try
                {
                    videos = await listingApiClient.GetListingVideosAsync(l.ListingId, request.ShopId, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ = ex;
                    videos = Array.Empty<EtsyListingVideoDto>();
                }

                bool hasVideo = videos.Count > 0;
                int priority = (hasVideo ? 0 : 50)
                    + Math.Min(30, l.NumFavorers * 2)
                    + Math.Min(20, l.Views / 25);

                return new ListingVideoAuditItemDto(
                    ListingId: l.ListingId,
                    Title: l.Title,
                    Url: l.Url,
                    ThumbnailUrl: l.ThumbnailUrl,
                    PriceUsd: l.PriceUsd,
                    Views: l.Views,
                    NumFavorers: l.NumFavorers,
                    PriorityScore: Math.Clamp(priority, 0, 100),
                    HasVideo: hasVideo,
                    Videos: videos,
                    ImageUrls: l.ImageUrls);
            }
            finally
            {
                throttle.Release();
            }
        });

        var items = (await Task.WhenAll(tasks))
            .OrderBy(x => x.HasVideo) // Önce videosuz ilanlar
            .ThenByDescending(x => x.PriorityScore)
            .ThenByDescending(x => x.NumFavorers)
            .ToList();

        int withVideo = items.Count(x => x.HasVideo);
        int missingVideo = items.Count - withVideo;
        decimal coverage = items.Count > 0 ? Math.Round((decimal)withVideo / items.Count * 100m, 1) : 0m;

        var summary = new ListingVideoAuditSummaryDto(
            ShopId: request.ShopId,
            TotalScannedListings: items.Count,
            WithVideoCount: withVideo,
            MissingVideoCount: missingVideo,
            VideoCoveragePct: coverage,
            Listings: items);

        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, summary);
    }

    private sealed record OrderStat(int Total, int Refunded, decimal SalesUsd, decimal RefundUsd);
}

public sealed record UploadListingVideoCommand(
    string ShopId,
    long ListingId,
    byte[] VideoBytes,
    string FileName,
    string ContentType) : IRequest<ServiceResponse>;

public sealed class UploadListingVideoHandler(
    IEtsyListingApiClient listingApiClient) : IRequestHandler<UploadListingVideoCommand, ServiceResponse>
{
    public const long MaxVideoSizeBytes = 100L * 1024L * 1024L; // Etsy v3 sınırı: 100 MB
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".webm", ".m4v"
    };

    public async Task<ServiceResponse> Handle(UploadListingVideoCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0)
            return ServiceResponse.CreateError("ShopId ve geçerli ListingId zorunludur.", HttpStatusCode.BadRequest);

        if (request.VideoBytes is null || request.VideoBytes.Length == 0)
            return ServiceResponse.CreateError("Yüklenecek video dosyası boş olamaz.", HttpStatusCode.BadRequest);

        if (request.VideoBytes.Length > MaxVideoSizeBytes)
            return ServiceResponse.CreateError("Video dosyası Etsy 100 MB sınırını aşıyor.", HttpStatusCode.BadRequest);

        var safeName = string.IsNullOrWhiteSpace(request.FileName) ? $"listing-{request.ListingId}.mp4" : Path.GetFileName(request.FileName);
        var ext = Path.GetExtension(safeName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
            return ServiceResponse.CreateError("Desteklenmeyen video formatı. Yalnızca .mp4, .mov, .webm veya .m4v desteklenir.", HttpStatusCode.BadRequest);

        var contentType = string.IsNullOrWhiteSpace(request.ContentType)
            ? ext.ToLowerInvariant() switch
            {
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                _ => "video/mp4"
            }
            : request.ContentType;

        var (ok, video, err) = await listingApiClient.UploadListingVideoAsync(
            request.ShopId, request.ListingId, request.VideoBytes, safeName, contentType, cancellationToken);

        if (!ok || video is null)
            return ServiceResponse.CreateError(err ?? "Video Etsy'ye yüklenemedi.", HttpStatusCode.BadGateway);

        return ServiceResponse.CreateSuccess("Video canlı Etsy ilanına başarıyla yüklendi.", video);
    }
}

public sealed record DeleteListingVideoCommand(
    string ShopId,
    long ListingId,
    long VideoId) : IRequest<ServiceResponse>;

public sealed class DeleteListingVideoHandler(
    IEtsyListingApiClient listingApiClient) : IRequestHandler<DeleteListingVideoCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(DeleteListingVideoCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0 || request.VideoId <= 0)
            return ServiceResponse.CreateError("ShopId, ListingId ve VideoId zorunludur.", HttpStatusCode.BadRequest);

        var (ok, err) = await listingApiClient.DeleteListingVideoAsync(request.ShopId, request.ListingId, request.VideoId, cancellationToken);
        if (!ok)
            return ServiceResponse.CreateError(err ?? "Video Etsy'den silinemedi.", HttpStatusCode.BadGateway);

        return ServiceResponse.CreateSuccess("Video ilandan silindi.", true);
    }
}

// ============================================================================
// İç Yardımcı: Etsy Listing JSON Ayrıştırıcısı
// ============================================================================

internal sealed record ParsedListing(
    long ListingId,
    string Title,
    string Description,
    string Url,
    string? ThumbnailUrl,
    IReadOnlyList<string> ImageUrls,
    decimal PriceUsd,
    int Views,
    int NumFavorers,
    int TagCount,
    long? ShippingProfileId,
    long? ReadinessStateId,
    bool HasVideoHint);

internal static class ConversionListingJsonParser
{
    public static List<ParsedListing> ParseListings(string? rawJson)
    {
        var list = new List<ParsedListing>();
        if (string.IsNullOrWhiteSpace(rawJson)) return list;

        using var doc = JsonDocument.Parse(rawJson);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in results.EnumerateArray())
        {
            long id = el.TryGetProperty("listing_id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt64() : 0;
            if (id <= 0) continue;

            string title = el.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "" : "";
            string desc = el.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? "" : "";
            string url = el.TryGetProperty("url", out var uEl) ? uEl.GetString() ?? $"https://www.etsy.com/listing/{id}" : $"https://www.etsy.com/listing/{id}";
            int views = el.TryGetProperty("views", out var vEl) && vEl.ValueKind == JsonValueKind.Number ? vEl.GetInt32() : 0;
            int favs = el.TryGetProperty("num_favorers", out var fEl) && fEl.ValueKind == JsonValueKind.Number ? fEl.GetInt32() : 0;
            int tagCount = el.TryGetProperty("tags", out var tagsEl) && tagsEl.ValueKind == JsonValueKind.Array ? tagsEl.GetArrayLength() : 0;

            long? shipId = el.TryGetProperty("shipping_profile_id", out var spEl) && spEl.ValueKind == JsonValueKind.Number ? spEl.GetInt64() : null;
            long? readyId = el.TryGetProperty("readiness_state_id", out var rsEl) && rsEl.ValueKind == JsonValueKind.Number ? rsEl.GetInt64() : null;

            decimal priceUsd = 0m;
            if (el.TryGetProperty("price", out var pEl) && pEl.ValueKind == JsonValueKind.Object)
            {
                decimal amt = pEl.TryGetProperty("amount", out var aEl) && aEl.ValueKind == JsonValueKind.Number ? aEl.GetDecimal() : 0m;
                decimal div = pEl.TryGetProperty("divisor", out var divEl) && divEl.ValueKind == JsonValueKind.Number ? divEl.GetDecimal() : 100m;
                if (div > 0m) priceUsd = Math.Round(amt / div, 2);
            }

            var imgUrls = new List<string>();
            if (el.TryGetProperty("images", out var imgsEl) && imgsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var img in imgsEl.EnumerateArray())
                {
                    string? u = (img.TryGetProperty("url_fullxfull", out var u1) ? u1.GetString() : null)
                        ?? (img.TryGetProperty("url_570xN", out var u2) ? u2.GetString() : null);
                    if (!string.IsNullOrWhiteSpace(u)) imgUrls.Add(u);
                }
            }

            bool hasVideoHint = el.TryGetProperty("videos", out var vidsEl) && vidsEl.ValueKind == JsonValueKind.Array && vidsEl.GetArrayLength() > 0;

            list.Add(new ParsedListing(
                id, title, desc, url,
                imgUrls.FirstOrDefault(),
                imgUrls,
                priceUsd, views, favs, tagCount, shipId, readyId, hasVideoHint));
        }

        return list;
    }
}
