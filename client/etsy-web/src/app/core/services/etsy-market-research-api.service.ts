import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpEvent, HttpRequest } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface MarketAiReportRequestDto {
  keyword: string;
  shopId?: string;
  averagePrice: number;
  minPrice: number;
  maxPrice: number;
  medianPrice?: number;
  averageFavorites: number;
  averageViews: number;
  opportunityScore: number;
  totalEstimatedMarketRevenue: number;
  uniqueShopCount?: number;
  totalListings: number;
  topShopName: string;
  topShopSales: number;
  topCompetitorTitles: string[];
  topTags: string[];
  apiKey?: string;
  model?: string;
  provider?: string;
}

export interface MarketAiReportResponseDto {
  keyword: string;
  usedAi: boolean;
  provider: string;
  model: string;
  marketOverview: string;
  pricingStrategy: string;
  differentiationIdeas: string[];
  recommendedKeywords: string[];
  actionItems: string[];
  reportHtml: string;
}

export interface MarketTagFrequencyDto {
  tag: string;
  count: number;
  usagePercentage: number;
  wordCount: number;
  charLength: number;
  isLongTail: boolean;
  competitionLevel: string;
}

export interface MarketSummaryKpisDto {
  totalListings: number;
  averagePrice: number;
  minPrice: number;
  maxPrice: number;
  medianPrice?: number;
  currency: string;
  averageFavorites: number;
  averageViews: number;
  topShopName: string;
  topShopSales: number;
  uniqueShopCount?: number;
  topShopConcentrationPct?: number;
  freeShippingRatioPct?: number;
  bestsellerCount?: number;
  highOpportunityCount?: number;
  opportunityScore: number;
  totalEstimatedMarketRevenue: number;
  averageEstimatedMonthlySales: number;
  topSellerMonthlyRevenue: number;
  topTags: MarketTagFrequencyDto[];
}

export interface MarketListingItemDto {
  id: number;
  listingRank: number;
  title: string;
  priceUsd: number;
  currency: string;
  shopName: string;
  shopSales: number;
  shopUrl: string;
  listingUrl: string;
  favorites: number;
  views: number;
  seoScore: number;
  marketScore: number;
  estimatedMonthlySales: number;
  estimatedMonthlyRevenue: number;
  salesVelocity: string;
  conversionRateEst: number;
  isTargetListing?: boolean;
  isBestseller?: boolean;
  hasFreeShipping?: boolean;
  isOpportunityListing?: boolean;
  tags: string[];
  materials: string[];
  imageUrl: string;
  thumbnailUrl?: string;
  imageUrls: string[];
  description: string;
  reviewCount: number;
  reviewAverage: number;
  quantity: number;
  taxonomyId?: number;
  isDigital?: boolean;
  listingType?: string;
}

export interface MarketSearchResponseDto {
  targetListingId?: number | null;
  keyword: string;
  total: number;
  kpis: MarketSummaryKpisDto;
  listings: MarketListingItemDto[];
}

export interface TrackingSnapshotDto {
  id: number;
  trackingItemId: number;
  capturedAt: string;
  price?: number | null;
  currencyCode?: string;
  favorites?: number | null;
  opportunityScore?: number | null;
  resultCount?: number | null;
  sampleSize?: number | null;
}

export interface TrackedKeywordDto {
  item: {
    id: number;
    entityType: number;
    externalKey: string;
    displayName: string;
    url: string;
    createdAt: string;
  };
  snapshots: TrackingSnapshotDto[];
  latest?: TrackingSnapshotDto | null;
  previous?: TrackingSnapshotDto | null;
}

export interface CompetitorShopProfileDto {
  shopId: number;
  shopName: string;
  title: string;
  shopUrl: string;
  iconUrl: string;
  totalSalesCount: number;
  activeListingsCount: number;
  reviewAverage: number;
  reviewCount: number;
  createdTimestamp: number;
  shopAgeDays: number;
  dailySalesVelocity: number;
  estimatedMonthlySales: number;
  estimatedMonthlyRevenueUsd: number;
  averagePriceUsd: number;
  minPriceUsd: number;
  maxPriceUsd: number;
  medianPriceUsd: number;
  competitorStrengthScore: number;
  averageLqsGrade: string;
  bestsellerCount: number;
}

export interface CompetitorListingDto {
  listingId: number;
  taxonomyId?: number;
  rank: number;
  title: string;
  priceUsd: number;
  currency: string;
  favorites: number;
  views: number;
  quantity: number;
  estimatedMonthlySales: number;
  estimatedMonthlyRevenueUsd: number;
  salesVelocityBadge: string;
  lqsGrade: string;
  lqsScore: number;
  tagCount: number;
  imageCount: number;
  descriptionLength: number;
  tags: string[];
  materials: string[];
  imageUrl: string;
  imageUrls: string[];
  listingUrl: string;
  description: string;
  createdTimestamp: number;
}

export interface CompetitorFrequencyItemDto {
  term: string;
  count: number;
  usagePercentage: number;
}

export interface CompetitorShopAnalysisDto {
  found: boolean;
  errorMessage?: string | null;
  shop: CompetitorShopProfileDto;
  listings: CompetitorListingDto[];
  topTags: CompetitorFrequencyItemDto[];
  topTitleWords: CompetitorFrequencyItemDto[];
  aiCompetitiveGapInsight: string;
}

export interface SeasonalTrendItemDto {
  eventName: string;
  icon: string;
  peakMonth: string;
  prepStartDate: string;
  daysLeftToPeak: number;
  statusBadge: string;
  statusColorHex: string;
  categoryFocus: string;
  highDemandKeywords: string[];
  winningTags: string[];
  actionAdvice: string;
  estimatedTrafficMultiplier: number;
}

export interface CompetitorVariationGroupDto {
  name: string;
  values: string[];
}

export interface CompetitorVariationOfferingDto {
  key: string;
  price: number;
  quantity: number;
  active: boolean;
  sku?: string;
  imageId?: number;
}

export interface CompetitorListingInventoryDto {
  listingId: number;
  hasVariations: boolean;
  varType1?: string;
  varValues1?: string;
  enableVar2?: boolean;
  varType2?: string;
  varValues2?: string;
  groups: CompetitorVariationGroupDto[];
  offerings: CompetitorVariationOfferingDto[];
  source?: string;
  warningMessage?: string;
}

export interface AiLqsImprovementCommandDto {
  listingId: number;
  title: string;
  tags?: string[];
  description?: string;
  materials?: string[];
  priceUsd: number;
  category?: string;
  currentLqsScore: number;
  provider?: string;
  apiKey?: string;
  model?: string;
}

export interface AiLqsImprovementResultDto {
  listingId: number;
  optimizedTitle: string;
  optimizedTags: string[];
  optimizedDescription: string;
  suggestedMaterials: string[];
  suggestedVariations: CompetitorVariationGroupDto[];
  suggestedOfferings: CompetitorVariationOfferingDto[];
  targetLqsScore: number;
  targetLqsGrade: string;
  lqsDoctorAuditSummary: string;
  improvementHighlights: string[];
  usedAi: boolean;
  provider: string;
}

export interface VariationAgentInputRowDto {
  key: string;
  currentPrice: number;
  quantity: number;
  active: boolean;
}

export interface VariationPricingAgentRequestDto {
  shopId?: string;
  title: string;
  description?: string;
  category?: string;
  materials?: string[];
  tags?: string[];
  variationType1?: string;
  variationValues1?: string;
  enableVariation2?: boolean;
  variationType2?: string;
  variationValues2?: string;
  existingVariations?: VariationAgentInputRowDto[];
  targetCountryCode: string;
  baseWeightGrams: number;
  lengthCm: number;
  widthCm: number;
  heightCm: number;
  productionCostUsd: number;
  targetNetMarginPercent: number;
  includeOffsiteAds: boolean;
  usdTryRate: number;
  provider?: string;
  model?: string;
  apiKey?: string;
  enableVariations?: boolean;
  customSearchKeyword?: string;
}

export interface CompetitorPriceSampleDto {
  listingId: number;
  title: string;
  priceUsd: number;
  shopName: string;
  shopSales: number;
  hasFreeShipping: boolean;
  estimatedMonthlySales: number;
  imageUrl?: string;
  listingUrl?: string;
  shopUrl?: string;
  favorites?: number;
  views?: number;
  marketScore?: number;
  isBestseller?: boolean;
  isOutlierFiltered?: boolean;
}

export interface VariationMarketBenchmarkDto {
  sourceModule?: string;
  competitorCount: number;
  minPriceUsd: number;
  medianPriceUsd: number;
  averagePriceUsd: number;
  p75PriceUsd: number;
  maxPriceUsd: number;
  freeShippingMedianUsd?: number;
  paidShippingMedianUsd?: number;
  filteredOutlierCount?: number;
  freeShippingRatioPct: number;
  usedLiveMarketData: boolean;
  topCompetitors: CompetitorPriceSampleDto[];
  scannedCompetitors?: CompetitorPriceSampleDto[];
}

export interface AgentCarrierQuoteSummaryDto {
  carrierKey: string;
  carrierName: string;
  serviceType: string;
  priceUsd: number;
  priceTry: number;
  estimatedDays: string;
  isLive: boolean;
}

export interface VariationShippingBenchmarkDto {
  targetCountryCode: string;
  selectedCarrierKey: string;
  selectedCarrierName: string;
  selectedServiceName: string;
  baseShippingCostUsd: number;
  baseShippingCostTry: number;
  calculatedDesi: number;
  billableWeightKg: number;
  estimatedDays: string;
  hsCodeUsed: string;
  carrierQuotes: AgentCarrierQuoteSummaryDto[];
}

export interface VariationAgentStepDto {
  stepNumber: number;
  toolName: string;
  title: string;
  summary: string;
  status: string;
}

export interface PricedVariationRowDto {
  key: string;
  recommendedPriceUsd: number;
  estimatedWeightGrams: number;
  estimatedShippingCostUsd: number;
  etsyFeesUsd: number;
  productionCostUsd: number;
  netProfitUsd: number;
  netMarginPercent: number;
  breakEvenPriceUsd: number;
  pricingTierLabel: string;
  reasoning: string;
}

export interface VariationPricingAgentResultDto {
  isSingleProductPricing?: boolean;
  usedAi: boolean;
  providerUsed: string;
  searchKeywordUsed: string;
  marketBenchmark: VariationMarketBenchmarkDto;
  shippingBenchmark: VariationShippingBenchmarkDto;
  recommendedBasePriceUsd: number;
  recommendedBaseShippingCostUsd: number;
  averageNetMarginPercent: number;
  recommendedBreakEvenPriceUsd?: number;
  recommendedEtsyFeesUsd?: number;
  recommendedNetProfitUsd?: number;
  recommendedPricingTierLabel?: string;
  recommendedPricingReasoning?: string;
  strategySummary: string;
  suggestedVarType1: string;
  suggestedVarValues1: string;
  suggestedEnableVar2: boolean;
  suggestedVarType2: string;
  suggestedVarValues2: string;
  agentSteps: VariationAgentStepDto[];
  pricedVariations: PricedVariationRowDto[];
}

export interface SuggestListingVariationsRequestDto {
  title?: string;
  description?: string;
  category?: string;
  tags?: string[];
  materials?: string[];
  listingType?: 'physical' | 'digital';
  priceUsd?: number;
  currentVarType1?: string;
  currentVarValues1?: string;
  currentVarType2?: string;
  currentVarValues2?: string;
  provider?: string;
  model?: string;
  apiKey?: string;
  strictNeverOffline?: boolean;
}

export interface SuggestedVariationGroupDto {
  name: string;
  values: string[];
  reason?: string;
}

export interface SuggestListingVariationsResultDto {
  usedAi: boolean;
  provider: string;
  model: string;
  analysisSummary: string;
  warningMessage?: string | null;
  suggestedVariations: SuggestedVariationGroupDto[];
  suggestedOfferings: CompetitorVariationOfferingDto[];
}

export interface EtsyShopReviewDto {
  shopId: number;
  listingId: number;
  transactionId: number;
  buyerUserId: number;
  rating: number;
  review: string;
  language: string;
  createdAt: string;
}

export interface EtsyListingVideoDto {
  videoId: number;
  listingId: number;
  height: number;
  width: number;
  thumbnailUrl: string;
  videoUrl: string;
  videoState: string;
}

export interface EtsyShippingProfileSummaryDto {
  shippingProfileId: number;
  title: string;
  minProcessingDays: number;
  maxProcessingDays: number;
  processingDaysDisplayLabel: string;
}

export interface EtsyReadinessStateSummaryDto {
  readinessStateId: number;
  readinessState: string;
  minProcessingTime: number;
  maxProcessingTime: number;
  processingTimeUnit: string;
}

export interface ListingRefundRiskItemDto {
  listingId: number;
  title: string;
  url: string;
  thumbnailUrl?: string | null;
  priceUsd: number;
  views: number;
  numFavorers: number;
  tagCount: number;
  description: string;
  shippingProfileId?: number | null;
  readinessStateId?: number | null;
  healthScore: number;
  riskLevel: 'high' | 'medium' | 'low' | string;
  totalOrders: number;
  refundedOrders: number;
  refundRatePct: number;
  refundLossUsd: number;
  refundLossTry: number;
  reviewCount: number;
  averageRating: number;
  lowRatingCount: number;
  detectedRootCauses: string[];
  recommendedActionSummary: string;
  recentReviews: EtsyShopReviewDto[];
}

export interface ReviewRefundIntelligenceSummaryDto {
  shopId: string;
  lookbackDays: number;
  analyzedListingCount: number;
  totalReviewCount: number;
  storeAverageRating: number;
  lowRatingReviewCount: number;
  highRiskListingCount: number;
  totalRefundedOrders: number;
  totalRefundLossUsd: number;
  totalRefundLossTry: number;
  listings: ListingRefundRiskItemDto[];
  shippingProfiles: EtsyShippingProfileSummaryDto[];
  readinessStates: EtsyReadinessStateSummaryDto[];
  warning?: string | null;
}

export interface ProtectionFixSuggestionDto {
  listingId: number;
  originalDescription: string;
  suggestedProtectionBlock: string;
  proposedFullDescription: string;
  addressedRootCauses: string[];
  rationale: string;
  suggestedShippingProfileId?: number | null;
  suggestedShippingProfileReason?: string | null;
  suggestedReadinessStateId?: number | null;
  suggestedReadinessStateReason?: string | null;
  usedAi: boolean;
  modelUsed?: string | null;
}

export interface ListingVideoAuditItemDto {
  listingId: number;
  title: string;
  url: string;
  thumbnailUrl?: string | null;
  priceUsd: number;
  views: number;
  numFavorers: number;
  priorityScore: number;
  hasVideo: boolean;
  videos: EtsyListingVideoDto[];
  imageUrls: string[];
}

export interface ListingVideoAuditSummaryDto {
  shopId: string;
  totalScannedListings: number;
  withVideoCount: number;
  missingVideoCount: number;
  videoCoveragePct: number;
  listings: ListingVideoAuditItemDto[];
  warning?: string | null;
}

@Injectable({
  providedIn: 'root'
})
export class EtsyMarketResearchApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = environment.apiBaseUrl;

  searchMarket(keyword: string, limit: number, sortBy: string, shopId: string): Observable<MarketSearchResponseDto> {
    return this.http.get<MarketSearchResponseDto>(`${this.apiBase}/api/etsy/market/search`, {
      params: {
        keyword: keyword.trim(),
        limit: limit.toString(),
        sortBy,
        shopId
      }
    });
  }

  generateMarketAiReport(payload: MarketAiReportRequestDto, shopId: string): Observable<MarketAiReportResponseDto> {
    return this.http.post<MarketAiReportResponseDto>(`${this.apiBase}/api/etsy/market/ai-report`, {
      ...payload,
      shopId
    });
  }

  analyzeCompetitorShop(shopNameOrUrl: string, limit: number, shopId: string): Observable<CompetitorShopAnalysisDto> {
    return this.http.get<CompetitorShopAnalysisDto>(`${this.apiBase}/api/etsy/market/competitor`, {
      params: {
        shopNameOrUrl: shopNameOrUrl.trim(),
        limit: limit.toString(),
        shopId
      }
    });
  }

  getSeasonalTrends(): Observable<SeasonalTrendItemDto[]> {
    return this.http.get<SeasonalTrendItemDto[]>(`${this.apiBase}/api/etsy/market/seasonal-trends`);
  }

  getCompetitorListingInventory(listingId: number, shopId: string): Observable<CompetitorListingInventoryDto> {
    return this.http.get<CompetitorListingInventoryDto>(`${this.apiBase}/api/etsy/market/listing/${listingId}/inventory`, {
      params: { shopId }
    });
  }

  improveListingLqs(command: AiLqsImprovementCommandDto): Observable<AiLqsImprovementResultDto> {
    return this.http.post<AiLqsImprovementResultDto>(`${this.apiBase}/api/etsy/market/listing/improve-lqs`, command);
  }

  runVariationPricingAgent(request: VariationPricingAgentRequestDto, shopId: string): Observable<VariationPricingAgentResultDto> {
    return this.http.post<VariationPricingAgentResultDto>(
      `${this.apiBase}/api/etsy/listings/ai-pricing-agent?shopId=${encodeURIComponent(shopId)}`,
      { ...request, shopId }
    );
  }

  suggestListingVariations(request: SuggestListingVariationsRequestDto): Observable<SuggestListingVariationsResultDto> {
    return this.http.post<SuggestListingVariationsResultDto>(
      `${this.apiBase}/api/etsy/listings/ai-suggest-variations`,
      request
    );
  }

  getReviewRefundIntelligence(lookbackDays: number, limit: number, shopId: string): Observable<ReviewRefundIntelligenceSummaryDto> {
    return this.http.get<ReviewRefundIntelligenceSummaryDto>(
      `${this.apiBase}/api/etsy/conversion/review-refund-intelligence?shopId=${encodeURIComponent(shopId)}&lookbackDays=${lookbackDays}&limit=${limit}`
    );
  }

  suggestListingProtectionFix(
    listingId: number,
    payload: {
      shopId?: string;
      title: string;
      currentDescription: string;
      detectedRootCauses: string[];
      lowRatingReviewSamples: string[];
      currentShippingProfileId?: number | null;
      currentReadinessStateId?: number | null;
      apiKey?: string;
      model?: string;
    },
    shopId: string
  ): Observable<ProtectionFixSuggestionDto> {
    return this.http.post<ProtectionFixSuggestionDto>(
      `${this.apiBase}/api/etsy/conversion/listings/${listingId}/suggest-protection-fix?shopId=${encodeURIComponent(shopId)}`,
      { ...payload, shopId }
    );
  }

  applyListingProtectionFix(
    listingId: number,
    payload: {
      shopId?: string;
      newDescription?: string | null;
      shippingProfileId?: number | null;
      readinessStateId?: number | null;
    },
    shopId: string
  ): Observable<{ listingId: number; updatedFields: string[] }> {
    return this.http.post<{ listingId: number; updatedFields: string[] }>(
      `${this.apiBase}/api/etsy/conversion/listings/${listingId}/apply-protection-fix?shopId=${encodeURIComponent(shopId)}`,
      { ...payload, shopId }
    );
  }

  getListingVideoAudit(limit: number, shopId: string): Observable<ListingVideoAuditSummaryDto> {
    return this.http.get<ListingVideoAuditSummaryDto>(
      `${this.apiBase}/api/etsy/conversion/video-audit?shopId=${encodeURIComponent(shopId)}&limit=${limit}`
    );
  }

  uploadListingVideo(listingId: number, file: File | Blob, fileName: string, shopId: string): Observable<EtsyListingVideoDto> {
    const form = new FormData();
    form.append('video', file, fileName);
    form.append('name', fileName);
    return this.http.post<EtsyListingVideoDto>(
      `${this.apiBase}/api/etsy/conversion/listings/${listingId}/videos?shopId=${encodeURIComponent(shopId)}`,
      form
    );
  }

  uploadListingVideoWithProgress(
    listingId: number,
    file: File | Blob,
    fileName: string,
    shopId: string
  ): Observable<HttpEvent<EtsyListingVideoDto>> {
    const form = new FormData();
    form.append('video', file, fileName);
    form.append('name', fileName);
    const req = new HttpRequest(
      'POST',
      `${this.apiBase}/api/etsy/conversion/listings/${listingId}/videos?shopId=${encodeURIComponent(shopId)}`,
      form,
      { reportProgress: true }
    );
    return this.http.request<EtsyListingVideoDto>(req);
  }

  deleteListingVideo(listingId: number, videoId: number, shopId: string): Observable<boolean> {
    return this.http.delete<boolean>(
      `${this.apiBase}/api/etsy/conversion/listings/${listingId}/videos/${videoId}?shopId=${encodeURIComponent(shopId)}`
    );
  }

  fetchProxiedEtsyImageBlob(imageUrl: string): Observable<Blob> {
    return this.http.get(
      `${this.apiBase}/api/etsy/conversion/image-proxy?url=${encodeURIComponent(imageUrl)}`,
      { responseType: 'blob' }
    );
  }
}
