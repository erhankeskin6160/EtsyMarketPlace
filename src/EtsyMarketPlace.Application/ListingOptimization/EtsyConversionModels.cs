using System;
using System.Collections.Generic;

namespace EtsyMarketPlace.Application.ListingOptimization;

public sealed record EtsyShopReviewDto(
    long ShopId,
    long ListingId,
    long TransactionId,
    long BuyerUserId,
    int Rating,
    string Review,
    string Language,
    DateTimeOffset CreatedAt);

public sealed record EtsyListingVideoDto(
    long VideoId,
    long ListingId,
    int Height,
    int Width,
    string ThumbnailUrl,
    string VideoUrl,
    string VideoState);

public sealed record EtsyShippingProfileSummaryDto(
    long ShippingProfileId,
    string Title,
    int MinProcessingDays,
    int MaxProcessingDays,
    string ProcessingDaysDisplayLabel);

public sealed record EtsyReadinessStateSummaryDto(
    long ReadinessStateId,
    string ReadinessState,
    int MinProcessingTime,
    int MaxProcessingTime,
    string ProcessingTimeUnit);

public sealed record ListingRefundRiskItemDto(
    long ListingId,
    string Title,
    string Url,
    string? ThumbnailUrl,
    decimal PriceUsd,
    int Views,
    int NumFavorers,
    int TagCount,
    string Description,
    long? ShippingProfileId,
    long? ReadinessStateId,
    int HealthScore,
    string RiskLevel,
    int TotalOrders,
    int RefundedOrders,
    decimal RefundRatePct,
    decimal RefundLossUsd,
    decimal RefundLossTry,
    int ReviewCount,
    decimal AverageRating,
    int LowRatingCount,
    IReadOnlyList<string> DetectedRootCauses,
    string RecommendedActionSummary,
    IReadOnlyList<EtsyShopReviewDto> RecentReviews);

public sealed record ReviewRefundIntelligenceSummaryDto(
    string ShopId,
    int LookbackDays,
    int AnalyzedListingCount,
    int TotalReviewCount,
    decimal StoreAverageRating,
    int LowRatingReviewCount,
    int HighRiskListingCount,
    int TotalRefundedOrders,
    decimal TotalRefundLossUsd,
    decimal TotalRefundLossTry,
    IReadOnlyList<ListingRefundRiskItemDto> Listings,
    IReadOnlyList<EtsyShippingProfileSummaryDto> ShippingProfiles,
    IReadOnlyList<EtsyReadinessStateSummaryDto> ReadinessStates,
    string? Warning = null);

public sealed record ProtectionFixSuggestionDto(
    long ListingId,
    string OriginalDescription,
    string SuggestedProtectionBlock,
    string ProposedFullDescription,
    IReadOnlyList<string> AddressedRootCauses,
    string Rationale,
    long? SuggestedShippingProfileId,
    string? SuggestedShippingProfileReason,
    long? SuggestedReadinessStateId,
    string? SuggestedReadinessStateReason,
    bool UsedAi,
    string? ModelUsed);

public sealed record ListingVideoAuditItemDto(
    long ListingId,
    string Title,
    string Url,
    string? ThumbnailUrl,
    decimal PriceUsd,
    int Views,
    int NumFavorers,
    int PriorityScore,
    bool HasVideo,
    IReadOnlyList<EtsyListingVideoDto> Videos,
    IReadOnlyList<string> ImageUrls);

public sealed record ListingVideoAuditSummaryDto(
    string ShopId,
    int TotalScannedListings,
    int WithVideoCount,
    int MissingVideoCount,
    decimal VideoCoveragePct,
    IReadOnlyList<ListingVideoAuditItemDto> Listings,
    string? Warning = null);
