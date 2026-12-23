import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpEvent, HttpRequest, HttpResponse } from '@angular/common/http';
import { TRANSLOCO_LOADER, TranslocoService } from '@jsverse/transloco';
import { Observable } from 'rxjs';
import { DailyBrief, FinancialSummary, BankDeposit, EtsyConnectedShopDto } from '../models/etsy.models';
import { AiFinancialForecastRequestDto, AiFinancialForecastResponseDto } from '../models/accounting.models';
import {
  FixedAssetItemDto,
  IncomeStatementResponseDto,
  InventoryPeriodAdjustmentDto,
  OperatingExpenseEntryDto,
  ShopAccountingProfileDto
} from '../models/income-statement.models';
import { User, UpdateUserRequest, AuditLog, SystemStats } from '../models/auth.models';
import { environment } from '../../../environments/environment';

/** VDS: EtsyOrderCostAlert (camelCase JSON) */
export interface EtsyOrderCostAlertDto {
  shopId: string;
  orderId: string;
  createdAt: string;
  currency: string;
  orderTotal: number;
  productCost: number | null;
  shippingCost: number | null;
  reason: string;
}

/** VDS: FinancialPerformance */
export interface FinancialPerformanceDto {
  startDate: string;
  endDate: string;
  currency: string;
  grossSales: number;
  platformFees: number;
  internalAdsCost: number;
  externalAdsCost: number;
  productCosts: number;
  shippingCosts: number;
  refunds: number;
  netProfit: number;
  netProfitMargin: number;
  grossSalesTRY?: number;
  netProfitTRY?: number;
  exchangeRateUsed?: number;
  receiptCount?: number;
  ledgerOk?: boolean;
  ledgerWarning?: string | null;
  source?: string;
  bankPayoutsUSD?: number;
  bankPayoutsTRY?: number;
}

/** VDS: EtsyBankPayout */
export interface EtsyBankPayoutDto {
  shopId: string;
  referenceId: string;
  occurredAt: string;
  amount: number;
  currency: string;
  exchangeRateToTry: number | null;
  status: string;
  description: string;
}

/** VDS: EtsySyncResult */
/** VDS: Canlı Etsy Payment Reserve & Bakiye Snapshot (Sıfır Ban Riskli Yer İmi & VDS Köprüsü) */
export interface EtsyPaymentReserveSnapshotDto {
  shopId: string;
  currentBalanceTry: number;
  pendingBalanceTry: number;
  totalFundsTry: number;
  reservePercent: number;
  reserveHoldDays: number;
  reevaluationDate?: string;
  reserveSummaryText?: string;
  lastUpdatedUtc?: string;
}

export interface EtsySyncResultDto {
  shopId: string;
  startedAt: string;
  completedAt: string;
  payoutCount: number;
  transactionCount: number;
  orderCount: number;
  succeeded: boolean;
  errorMessage: string | null;
}

export interface AiProviderBalanceDto {
  provider: string;
  isAvailable: boolean;
  totalBalanceUsd: number;
  grantedBalanceUsd: number;
  toppedUpBalanceUsd: number;
  currency: string;
  statusMessage: string;
  dailyRequestsUsed: number;
  dailyQuotaLimit: number;
  maskedApiKey: string;
  officialMonthlyCostUsd?: number;
  balanceCny?: number;
  availableModels: string[];
  hasAdminKey: boolean;
  totalTokensUsed: number;
  promptTokensUsed: number;
  completionTokensUsed: number;
  totalApiRequests: number;
  totalCostUsd: number;
  totalCostTry: number;
  activeModel: string;
  isActiveProvider: boolean;
  topUpUrl: string;
  tokenUnitTariff: string;
}

export interface CreateListingImagePayload {
  dataUrl?: string;
  url?: string;
  rank?: number;
  altText?: string;
}

export interface FastCreatorDraftSummaryDto {
  id: string;
  name: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface FastCreatorDraftImageUploadDto {
  imageId: string;
  fileName: string;
  contentType: string;
  base64Data: string;
}

export interface FastCreatorDraftImageContentDto {
  imageId: string;
  fileName: string;
  contentType: string;
  data: string;
}

export interface FastCreatorDraftDetailDto extends FastCreatorDraftSummaryDto {
  draftJson: string;
  images: FastCreatorDraftImageContentDto[];
}

export interface SaveFastCreatorDraftRequestDto {
  name: string;
  draftJson: string;
  images: FastCreatorDraftImageUploadDto[];
}

export interface EtsyTaxonomyPropertyOptionDto {
  valueId: number;
  name: string;
  scaleId?: number | null;
}

export interface EtsyTaxonomyPropertyDto {
  propertyId: number;
  name: string;
  displayName: string;
  isRequired: boolean;
  supportsAttributes: boolean;
  isMultivalued: boolean;
  maxValuesAllowed?: number | null;
  possibleValues: EtsyTaxonomyPropertyOptionDto[];
}

export interface CreateListingAttributePayload {
  propertyId: number;
  valueIds: number[];
  values: string[];
  scaleId?: number | null;
}

export interface CreateListingVariationPayload {
  key: string;
  price: number;
  quantity: number;
  active?: boolean;
  imageRank?: number;
}

export interface CreateListingVariationGroupPayload {
  name: string;
  values: string[];
}

export interface CreateListingPersonalizationQuestionPayload {
  questionText: string;
  questionType: 'text_input' | 'dropdown';
  required: boolean;
  instructions: string | null;
  maxAllowedCharacters: number | null;
  options: string[] | null;
  addOnPrice: number | null;
}

export interface EtsyTaxonomyItemDto {
  id: number;
  name: string;
  path: string;
}

export interface EtsyReturnPolicyDto {
  returnPolicyId: number;
  acceptsReturns: boolean;
  acceptsExchanges: boolean;
  returnDeadline?: number | null;
  title: string;
}

export interface CreateReturnPolicyPayload {
  shopId?: string | null;
  acceptsReturns: boolean;
  acceptsExchanges: boolean;
  returnDeadline?: number | null;
}

export interface CreateShippingProfilePayload {
  shopId?: string | null;
  title: string;
  originCountryIso: string;
  originPostalCode?: string | null;
  primaryCost: number;
  secondaryCost: number;
  destinationCountryIso?: string | null;
  destinationRegion?: string | null;
  minDeliveryDays: number;
  maxDeliveryDays: number;
}

export interface CreateReadinessStatePayload {
  shopId?: string | null;
  readinessState: 'ready_to_ship' | 'made_to_order';
  minProcessingTime: number;
  maxProcessingTime: number;
  processingTimeUnit: 'days' | 'weeks';
}

export interface CreateListingPayload {
  shopId?: string;
  title: string;
  description: string;
  price: number;
  quantity: number;
  taxonomyId: number;
  shippingProfileId?: number | null;
  readinessStateId?: number | null;
  returnPolicyId?: number | null;
  isDigital?: boolean;
  tags?: string[];
  materials?: string[];
  whoMade?: string;
  whenMade?: string;
  state?: 'draft' | 'active';
  images?: CreateListingImagePayload[];
  variations?: CreateListingVariationPayload[];
  variationGroups?: CreateListingVariationGroupPayload[];
  isPersonalizable?: boolean;
  personalizationIsRequired?: boolean;
  personalizationCharCountMax?: number | null;
  personalizationInstructions?: string | null;
  personalizationQuestions?: CreateListingPersonalizationQuestionPayload[];
  attributes?: CreateListingAttributePayload[];
}

export interface CreatedListingResponseDto {
  success: boolean;
  listingId: number;
  url: string;
  state: string;
  uploadedImages: number;
  message: string;
  variationsCount?: number;
  variationError?: string | null;
  variationImagesCount?: number;
  attributesUpdatedCount?: number;
  attributesWarning?: string | null;
  personalizationQuestionsCount?: number;
  personalizationWarning?: string | null;
  activationWarning?: string | null;
}

export interface GetAiSettingsResponseDto {
  exists: boolean;
  settingsJson: string;
}

/** VDS: EtsyTokenStatus */
export interface EtsyTokenStatusDto {
  exists: boolean;
  shopId: string;
  expiresAt: string | null;
  isExpired: boolean;
  tokenType?: string;
  message?: string;
  saved?: boolean;
}

export interface SavedListingAuditDto {
  id: number;
  shopId: string;
  listingId: string;
  originalTitle: string;
  originalTagsJson: string;
  originalDescription: string;
  optimizedTitle: string;
  optimizedTagsJson: string;
  optimizedDescription: string;
  aiModel: string;
  seoScoreBefore: number;
  seoScoreAfter: number;
  structuralIssuesJson?: string;
  riskWarningsJson?: string;
  checklistJson?: string;
  isAppliedToEtsy: boolean;
  appliedAt?: string | null;
  createdAt: string;
}

export interface ShopListingItemDto {
  listingId: number;
  title: string;
  description: string;
  state?: string;
  status?: string;
  quantity: number;
  numFavorers?: number;
  favorites?: number;
  views: number;
  tags: string[];
  materials: string[];
  primaryImageUrl?: string;
  thumbnail?: string;
  images?: string[];
  price?: number;
  priceAmount: number;
  currency?: string;
  currencyCode: string;
  seoScore: number;
  structuralNeeds: string[];
  seoNeeds?: string;
  seoStrengths?: string;
  riskWarnings?: string[];
  aiScore?: number | null;
  hasSavedAudit: boolean;
  isAiAudited?: boolean;
  resultJson?: string | null;
  savedAudit?: SavedListingAuditDto | any | null;
}

export interface ListingImageDetailDto {
  listingImageId: number;
  rank: number;
  url570xN: string;
  urlFullxfull: string;
  url75x75: string;
  altText?: string;
}

export interface ListingInventoryValueOptionDto {
  valueId: number | null;
  value: string;
}

export interface ListingInventoryVariationGroupDto {
  propertyId: number;
  propertyName: string;
  scaleId: number | null;
  scaleName: string | null;
  values: ListingInventoryValueOptionDto[];
}

export interface ListingInventoryPropertyValueDto {
  propertyId: number;
  propertyName: string;
  scaleId: number | null;
  scaleName: string | null;
  valueIds: number[];
  values: string[];
}

export interface ListingInventoryProductDto {
  productId: number | null;
  sku: string;
  key: string;
  propertyValues: ListingInventoryPropertyValueDto[];
  price: number;
  quantity: number;
  isEnabled: boolean;
  readinessStateId: number | null;
  offeringId: number | null;
  currencyCode: string;
}

export interface ListingInventoryDto {
  listingId: number;
  shopId: string;
  isVariationListing: boolean;
  currencyCode: string;
  basePrice: number;
  totalQuantity: number;
  activeProductCount: number;
  totalProductCount: number;
  defaultReadinessStateId: number | null;
  priceOnProperty: number[];
  quantityOnProperty: number[];
  skuOnProperty: number[];
  variationGroups: ListingInventoryVariationGroupDto[];
  products: ListingInventoryProductDto[];
}

export interface UpdateListingInventoryGroupInput {
  propertyId: number | null;
  propertyName: string;
  scaleId: number | null;
  values: string[];
}

export interface UpdateListingInventoryProductInput {
  key: string;
  price: number;
  quantity: number;
  isEnabled: boolean;
  sku?: string | null;
  readinessStateId?: number | null;
  values?: string[];
}

export interface UpdateListingInventoryRequestDto {
  shopId?: string;
  enableVariations: boolean;
  groups: UpdateListingInventoryGroupInput[];
  priceVariesByVariation: boolean;
  quantityVariesByVariation: boolean;
  skuVariesByVariation: boolean;
  basePrice: number;
  baseQuantity: number;
  baseSku?: string | null;
  defaultReadinessStateId?: number | null;
  priceOnPropertyIds?: number[] | null;
  quantityOnPropertyIds?: number[] | null;
  skuOnPropertyIds?: number[] | null;
  products: UpdateListingInventoryProductInput[];
}

export interface ListingInventoryDiffSummaryDto {
  createdCount: number;
  updatedCount: number;
  disabledCount: number;
  removedCount: number;
  totalCount: number;
}

export interface UpdateListingInventoryResponseDto {
  inventory: ListingInventoryDto;
  summary: ListingInventoryDiffSummaryDto;
  verifiedWithGet: boolean;
}

export interface CoverCtrAuditDto {
  overallScore: number;
  contrastScore: number;
  mobileCropScore: number;
  backgroundScore: number;
  tip: string;
  isVisionAnalyzed: boolean;
  note: string;
}

export interface ImageAltTextSuggestionDto {
  listingImageId: number;
  rank: number;
  suggestedAltText: string;
  angleLabel: string;
}

export interface AnalyzeListingImagesResultDto {
  listingId: number;
  coverCtr: CoverCtrAuditDto;
  altTextSuggestions: ImageAltTextSuggestionDto[];
  provider: string;
  model: string;
}

export interface UpdateListingImageAltTextItemDto {
  listingImageId: number;
  rank: number;
  altText: string;
}

export interface UpdateListingImagesAltTextResultDto {
  listingId: number;
  updatedCount: number;
  images: ListingImageDetailDto[];
}

export interface SyncListingImageItemDto {
  listingImageId?: number | null;
  dataUrl?: string | null;
  fileName?: string | null;
  rank: number;
}

export interface SyncListingImagesResultDto {
  listingId: number;
  images: ListingImageDetailDto[];
  uploadedCount: number;
  deletedCount: number;
  reorderedCount: number;
}

export interface OptimizeListingResponseDto {
  success: boolean;
  listingId: string;
  optimizedTitle: string;
  titleSuggestions?: string[];
  optimizedTags: string[];
  materialSuggestions?: string[];
  optimizedDescription: string;
  aiModel: string;
  provider?: string;
  model?: string;
  seoScoreBefore: number;
  seoScoreAfter: number;
  critique?: string;
  structuralIssues: string[];
  riskWarnings: string[];
  checklist: string[];
  message?: string;
}

@Injectable({
  providedIn: 'root'
})
export class EtsyApiService {
  private http = inject(HttpClient);
  private transloco = inject(TRANSLOCO_LOADER, { optional: true }) ? inject(TranslocoService) : null;
  private readonly API_BASE = environment.apiBaseUrl;

  // Global UI Signals
  readonly activeShopId = signal<string>(environment.defaultShopId);
  readonly exchangeRate = signal<number>(49.12);
  readonly isTryCurrency = signal<boolean>(true);
  readonly isSidebarCollapsed = signal<boolean>(false);

  // Connected Shops Signal
  readonly connectedShops = signal<EtsyConnectedShopDto[]>([]);

  // Live Token & API Connection Signals
  readonly tokenStatus = signal<'connected' | 'expired' | 'missing' | 'error' | 'checking'>('checking');
  readonly tokenExpiresAt = signal<string | null>(null);
  readonly tokenDetails = signal<string>(this.translateOrFallback('shell.apiStatus.checking', 'Kontrol ediliyor...'));

  private translateOrFallback(key: string, fallback: string, params?: Record<string, unknown>): string {
    const translated = this.transloco?.translate(key, params);
    return translated && translated !== key ? translated : fallback;
  }

  constructor() {
    try {
      const savedShop = localStorage.getItem('etsy_active_shop_id');
      if (savedShop && savedShop.trim()) {
        this.activeShopId.set(savedShop.trim());
      }
    } catch {}
    this.fetchLiveExchangeRate();
    this.verifyApiConnection();
    this.loadConnectedShops();
  }

  /** Checks live Etsy OAuth v3 token validity on VDS and updates reactive signals */
  verifyApiConnection(): void {
    this.tokenStatus.set('checking');
    this.checkTokenStatus().subscribe({
      next: (res) => {
        this.tokenExpiresAt.set(res.expiresAt);
        if (res.exists && !res.isExpired) {
          this.tokenStatus.set('connected');
          this.tokenDetails.set(
            this.translateOrFallback('core.etsyApi.oauthConnected', `Etsy v3 OAuth Bağlı (${res.shopId})`, { shopId: res.shopId })
          );
        } else if (res.exists && res.isExpired) {
          // Access token dolmuşsa kullanıcıyı rahatsız etmeden önce sessizce Etsy'den yenilemeyi dene
          this.refreshToken(res.shopId).subscribe({
            next: (refreshRes) => {
              if (refreshRes && !refreshRes.isExpired) {
                this.tokenStatus.set('connected');
                this.tokenExpiresAt.set(refreshRes.expiresAt);
                this.tokenDetails.set(
                  this.translateOrFallback('core.etsyApi.oauthConnected', `Etsy v3 OAuth Bağlı (${res.shopId})`, { shopId: res.shopId })
                );
              } else {
                this.tokenStatus.set('expired');
                const dateStr = res.expiresAt ? res.expiresAt.slice(0, 10) : '';
                this.tokenDetails.set(
                  this.translateOrFallback('core.etsyApi.reauthRequired', `Yeniden Yetki Gerekli (${dateStr})`, { date: dateStr })
                );
              }
            },
            error: () => {
              this.tokenStatus.set('expired');
              const dateStr = res.expiresAt ? res.expiresAt.slice(0, 10) : '';
              this.tokenDetails.set(
                this.translateOrFallback('core.etsyApi.reauthRequired', `Yeniden Yetki Gerekli (${dateStr})`, { date: dateStr })
              );
            }
          });
        } else {
          this.tokenStatus.set('missing');
          this.tokenDetails.set(this.translateOrFallback('shell.apiStatus.missing', 'Etsy API Bağlı Değil'));
        }
      },
      error: (err) => {
        if (err.status === 404) {
          this.tokenStatus.set('missing');
          this.tokenDetails.set(this.translateOrFallback('shell.apiStatus.missing', 'Etsy API Bağlı Değil'));
        } else {
          this.tokenStatus.set('error');
          this.tokenDetails.set(this.translateOrFallback('core.etsyApi.vdsUnreachable', 'VDS API Sunucusuna Erişilemiyor'));
        }
      }
    });
  }

  loadConnectedShops(): void {
    this.http.get<any>(`${this.API_BASE}/api/etsy/token/connected-shops`).subscribe({
      next: (res) => {
        const list: EtsyConnectedShopDto[] = Array.isArray(res) ? res : (res?.data || []);
        if (list.length > 0) {
          this.connectedShops.set(list);
        } else {
          this.connectedShops.set([{
            shopId: this.activeShopId(),
            shopName: this.activeShopId(),
            isActive: true,
            isExpired: false
          }]);
        }
      },
      error: () => {
        this.connectedShops.set([{
          shopId: this.activeShopId(),
          shopName: this.activeShopId(),
          isActive: true,
          isExpired: false
        }]);
      }
    });
  }

  switchShop(shopId: string): void {
    if (!shopId || shopId === this.activeShopId()) return;
    this.activeShopId.set(shopId);
    try {
      localStorage.setItem('etsy_active_shop_id', shopId);
    } catch {}
    this.verifyApiConnection();
    this.loadConnectedShops();
  }

  checkTokenStatus(shopId?: string): Observable<EtsyTokenStatusDto> {
    const id = shopId || this.activeShopId();
    return this.http.get<EtsyTokenStatusDto>(`${this.API_BASE}/api/etsy/token/status?shopId=${id}`);
  }

  refreshToken(shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.post<any>(`${this.API_BASE}/api/etsy/token/refresh?shopId=${id}`, {});
  }

  fetchLiveExchangeRate(): void {
    // 1. Primary API: open.er-api.com
    fetch('https://open.er-api.com/v6/latest/USD')
      .then(res => res.json())
      .then(data => {
        const rate = data?.rates?.TRY;
        if (rate && typeof rate === 'number' && rate > 20) {
          this.exchangeRate.set(Number(rate.toFixed(2)));
        }
      })
      .catch(() => {
        // 2. Secondary API: api.frankfurter.app
        fetch('https://api.frankfurter.app/latest?from=USD&to=TRY')
          .then(res => res.json())
          .then(fData => {
            const fRate = fData?.rates?.TRY;
            if (fRate && typeof fRate === 'number' && fRate > 20) {
              this.exchangeRate.set(Number(fRate.toFixed(2)));
            }
          })
          .catch(() => {
            // Default stays 49.12
          });
      });
  }

  setExchangeRate(rate: number): void {
    if (rate > 0) this.exchangeRate.set(rate);
  }

  setCurrency(curr: 'TRY' | 'USD'): void {
    this.isTryCurrency.set(curr === 'TRY');
  }

  toggleCurrency(): void {
    this.isTryCurrency.update(curr => !curr);
  }

  toggleSidebar(): void {
    this.isSidebarCollapsed.update(c => !c);
  }

  /** Base URL of the VDS API, shared with feature services. */
  get apiBase(): string {
    return this.API_BASE;
  }

  // Etsy Endpoints
  createListing(payload: CreateListingPayload): Observable<CreatedListingResponseDto> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<CreatedListingResponseDto>(`${this.API_BASE}/api/etsy/listings`, {
      ...payload,
      shopId
    });
  }

  getFastCreatorDrafts(): Observable<FastCreatorDraftSummaryDto[]> {
    return this.http.get<FastCreatorDraftSummaryDto[]>(`${this.API_BASE}/api/fast-creator/drafts`);
  }

  getFastCreatorDraft(id: string): Observable<FastCreatorDraftDetailDto> {
    return this.http.get<FastCreatorDraftDetailDto>(`${this.API_BASE}/api/fast-creator/drafts/${encodeURIComponent(id)}`);
  }

  saveFastCreatorDraft(id: string, request: SaveFastCreatorDraftRequestDto): Observable<FastCreatorDraftSummaryDto> {
    return this.http.put<FastCreatorDraftSummaryDto>(`${this.API_BASE}/api/fast-creator/drafts/${encodeURIComponent(id)}`, request);
  }

  deleteFastCreatorDraft(id: string): Observable<void> {
    return this.http.delete<void>(`${this.API_BASE}/api/fast-creator/drafts/${encodeURIComponent(id)}`);
  }

  getTaxonomyProperties(taxonomyId: number, shopId?: string): Observable<EtsyTaxonomyPropertyDto[]> {
    const sId = shopId || this.activeShopId();
    return this.http.get<EtsyTaxonomyPropertyDto[]>(
      `${this.API_BASE}/api/etsy/taxonomy/${taxonomyId}/properties?shopId=${encodeURIComponent(sId)}`
    );
  }

  updateListingState(listingId: number | string, state: 'active' | 'draft' | 'inactive', shopId?: string): Observable<{ success: boolean; listingId: number; state: string; message: string }> {
    const sId = shopId || this.activeShopId();
    return this.http.patch<{ success: boolean; listingId: number; state: string; message: string }>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/state?shopId=${encodeURIComponent(sId)}`,
      { state }
    );
  }

  getShippingProfiles(shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.get<any>(`${this.API_BASE}/api/etsy/shipping-profiles?shopId=${encodeURIComponent(id)}`);
  }

  getReadinessStates(shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.get<any>(`${this.API_BASE}/api/etsy/readiness-states?shopId=${encodeURIComponent(id)}`);
  }

  getReturnPolicies(shopId?: string): Observable<{ count: number; results: EtsyReturnPolicyDto[] }> {
    const id = shopId || this.activeShopId();
    return this.http.get<{ count: number; results: EtsyReturnPolicyDto[] }>(
      `${this.API_BASE}/api/etsy/return-policies?shopId=${encodeURIComponent(id)}`
    );
  }

  createReturnPolicy(payload: CreateReturnPolicyPayload): Observable<EtsyReturnPolicyDto> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<EtsyReturnPolicyDto>(`${this.API_BASE}/api/etsy/return-policies`, {
      ...payload,
      shopId
    });
  }

  createShippingProfile(payload: CreateShippingProfilePayload): Observable<any> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping-profiles`, {
      ...payload,
      shopId
    });
  }

  createReadinessState(payload: CreateReadinessStatePayload): Observable<any> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<any>(`${this.API_BASE}/api/etsy/readiness-states`, {
      ...payload,
      shopId
    });
  }

  getSellerTaxonomy(shopId?: string): Observable<{ count: number; results: EtsyTaxonomyItemDto[] }> {
    const id = shopId || this.activeShopId();
    return this.http.get<{ count: number; results: EtsyTaxonomyItemDto[] }>(`${this.API_BASE}/api/etsy/taxonomy/nodes?shopId=${encodeURIComponent(id)}`);
  }

  searchSellerTaxonomy(query: string, shopId?: string, limit: number = 100): Observable<{ count: number; results: EtsyTaxonomyItemDto[] }> {
    const id = shopId || this.activeShopId();
    return this.http.get<{ count: number; results: EtsyTaxonomyItemDto[] }>(`${this.API_BASE}/api/etsy/taxonomy/search?shopId=${encodeURIComponent(id)}&q=${encodeURIComponent(query)}&limit=${limit}`);
  }

  getAiSettings(shopId?: string): Observable<GetAiSettingsResponseDto> {
    const id = shopId || this.activeShopId();
    return this.http.get<GetAiSettingsResponseDto>(`${this.API_BASE}/api/settings/ai?shopId=${id}`);
  }

  saveAiSettings(settingsJson: string, shopId?: string): Observable<{ success: boolean; message: string }> {
    const id = shopId || this.activeShopId();
    return this.http.post<{ success: boolean; message: string }>(`${this.API_BASE}/api/settings/ai`, {
      shopId: id,
      settingsJson
    });
  }

  getDailyBrief(shopId?: string): Observable<DailyBrief> {
    const id = shopId || this.activeShopId();
    return this.http.get<DailyBrief>(`${this.API_BASE}/api/etsy/shop/daily-brief?shopId=${id}`);
  }

  /** Canlı Etsy API: son siparişler (kontrol paneli canlı satış akışı). */
  getRecentOrders(limit: number = 15): Observable<RecentOrdersResponse> {
    const id = this.activeShopId();
    return this.http.get<RecentOrdersResponse>(`${this.API_BASE}/api/etsy/shop/recent-orders?shopId=${id}&limit=${limit}`);
  }

  /** Canlı Etsy API: günlük gelir/net kâr serisi (kontrol paneli trend grafiği). */
  getDailySeries(month?: string): Observable<DailySeriesResponse> {
    const id = this.activeShopId();
    const suffix = month ? `&month=${month}` : '';
    return this.http.get<DailySeriesResponse>(`${this.API_BASE}/api/etsy/financial/daily-series?shopId=${id}${suffix}`);
  }

  /** Pulls finance + orders directly from Etsy Open API v3 into the VDS database. */
  syncFromEtsy(startDate?: Date, endDate?: Date): Observable<EtsySyncResultDto> {
    return this.http.post<EtsySyncResultDto>(`${this.API_BASE}/api/etsy/sync`, {
      shopId: this.activeShopId(),
      startDate: startDate ? startDate.toISOString() : null,
      endDate: endDate ? endDate.toISOString() : null
    });
  }

  getUnfulfilledCostAlerts(shopId?: string): Observable<EtsyOrderCostAlertDto[]> {
    const id = shopId || this.activeShopId();
    return this.http.get<EtsyOrderCostAlertDto[]>(
      `${this.API_BASE}/api/etsy/orders/unfulfilled-cost-alerts?shopId=${id}`);
  }

  /** Canlı Etsy API: Alıcı teslimat adresleri ve ürün satırları ile birlikte sipariş kuyruğunu getirir. */
  getFulfillmentQueue(shopId?: string, lookbackDays: number = 45, wasShipped?: boolean): Observable<{ count: number; results: any[] }> {
    const id = shopId || this.activeShopId();
    let url = `${this.API_BASE}/api/etsy/orders/fulfillment-queue?shopId=${id}&lookbackDays=${lookbackDays}`;
    if (wasShipped !== undefined && wasShipped !== null) {
      url += `&wasShipped=${wasShipped}`;
    }
    return this.http.get<{ count: number; results: any[] }>(url);
  }

  /** Tekil siparişin canlı Etsy API fiş ve alıcı adı detayını getirir. */
  getReceiptDetail(receiptId: number, shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.get<any>(`${this.API_BASE}/api/etsy/orders/${receiptId}/receipt-detail?shopId=${id}`);
  }

  /** Alıcı adresini kalıcı SQLite deposuna kaydeder. */
  /** Siparişin veritabanında (SQLite/PostgreSQL) kayıtlı tam adresini getirir. */
  getOrderAddress(receiptId: number): Observable<any> {
    return this.http.get<any>(`${this.API_BASE}/api/etsy/orders/${receiptId}/address`);
  }

  saveOrderAddress(receiptId: number, address: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/orders/save-address?receiptId=${receiptId}`, address);
  }

  /** Siparişin maliyet, paket ölçüsü, GTİP ve seçili taşıyıcı verilerini kalıcı veritabanına kaydeder ve order_costs ile senkronlar. */
  saveOrderFulfillmentMeta(receiptId: number, meta: any, shopId?: string): Observable<any> {
    const resolvedShop = (shopId || this.activeShopId() || '').trim();
    const shopQuery = resolvedShop ? `&shopId=${encodeURIComponent(resolvedShop)}` : '';
    return this.http.post<any>(`${this.API_BASE}/api/etsy/orders/save-fulfillment-meta?receiptId=${receiptId}${shopQuery}`, meta);
  }

  /** Ham adres metnini yapay zeka ile ayrıştırıp form alanlarına dönüştürür. */
  aiParseAddress(rawAddress: string): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/orders/ai-parse-address`, { rawAddress });
  }

  /** Etsy sipariş CSV dosyasını sunucuya yükleyerek adresleri toplu günceller. */
  uploadOrdersCsv(formData: FormData): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/orders/upload-csv`, formData);
  }

  /** Seçilen kargo platformunda gönderi ve takip kodu oluşturur. */
  createCarrierShipment(payload: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/create-shipment`, payload);
  }

  /** Sunucuda kayıtlı kargo firması oturumlarını ve aktif Bearer Token durumlarını getirir (gerekirse RefreshToken ile yeniler). */
  getShippingCarrierSessions(): Observable<{ count: number; results: any[] }> {
    return this.http.get<{ count: number; results: any[] }>(`${this.API_BASE}/api/etsy/shipping/carrier-sessions`);
  }

  /** Kargo platformu giriş ve API kimlik bilgilerini doğrular, kaydeder veya tarayıcıdan otomatik yakalar. */
  connectCarrier(payload: {
    carrierKey: string;
    apiKey?: string;
    apiSecret?: string;
    bearerToken?: string;
    refreshToken?: string;
    email?: string;
    password?: string;
    openBrowser?: boolean;
  }): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/connect-carrier`, payload);
  }

  /** 4 taşıyıcıdan (Aras Global, ShipEntegra, Shiptomore, Navlungo) canlı ve tarife kargo tekliflerini getirir. */
  getCarrierQuotes(payload: {
    countryCode: string;
    postalCode?: string;
    city?: string;
    state?: string;
    weightKg: number;
    widthCm: number;
    lengthCm: number;
    heightCm: number;
    usdTryRate?: number;
    hsCode?: string;
    declaredValueUsd?: number;
    quantity?: number;
    iossNumber?: string;
  }): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/quotes`, payload);
  }

  /** GTİP / HS gümrük tarife kodlarını ve ABD HTS kataloğunu arar. */
  searchHsCodes(query: string = '', limit: number = 25): Observable<{ count: number; results: any[] }> {
    return this.http.get<{ count: number; results: any[] }>(
      `${this.API_BASE}/api/etsy/shipping/hs-codes?query=${encodeURIComponent(query || '')}&limit=${limit}`
    );
  }



  getFinancialPerformance(period: 'today' | 'this_month' | 'last_month' | 'this_year' | 'all_time' = 'this_month'): Observable<FinancialPerformanceDto> {
    return this.http.get<FinancialPerformanceDto>(
      `${this.API_BASE}/api/etsy/financial/performance?shopId=${this.activeShopId()}&period=${period}`);
  }

  getEtsyRateLimitStatus(): Observable<EtsyRateLimitSnapshot> {
    return this.http.get<EtsyRateLimitSnapshot>(
      `${this.API_BASE}/api/etsy/rate-limit?shopId=${this.activeShopId()}`);
  }

  getFinancialPerformanceByDateRange(startDate: Date, endDate: Date, refresh: boolean = false): Observable<FinancialPerformanceDto> {
    const params = new URLSearchParams({
      shopId: this.activeShopId(),
      startDate: startDate.toISOString(),
      endDate: endDate.toISOString()
    });
    if (refresh) params.set('refresh', 'true');
    return this.http.get<FinancialPerformanceDto>(`${this.API_BASE}/api/etsy/financial/performance?${params}`);
  }

  getOrderFinancialsByDateRange(startDate: Date, endDate: Date, refresh: boolean = false): Observable<{
    orders: any[];
    count: number;
    totalOrderProfitUsd: number;
    totalOrderProfitTry: number;
    exchangeRateUsed: number;
    ledgerOk: boolean;
    ledgerWarning?: string;
  }> {
    const params = new URLSearchParams({
      shopId: this.activeShopId(),
      startDate: startDate.toISOString(),
      endDate: endDate.toISOString()
    });
    if (refresh) params.set('refresh', 'true');
    return this.http.get<any>(`${this.API_BASE}/api/etsy/financial/orders?${params}`);
  }

  saveOrderCost(receiptId: string | number, costData: { productCost?: number; shippingCost?: number; packagingCost?: number; notes?: string }): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/financial/orders/${receiptId}/cost?shopId=${this.activeShopId()}`, costData);
  }

  getFinancialAnalysis(startDate?: Date, endDate?: Date): Observable<any> {
    let url = `${this.API_BASE}/api/etsy/financial/analysis?shopId=${this.activeShopId()}`;
    if (startDate) url += `&startDate=${encodeURIComponent(startDate.toISOString())}`;
    if (endDate) url += `&endDate=${encodeURIComponent(endDate.toISOString())}`;
    return this.http.get<any>(url);
  }

  generateAiFinancialForecast(payload: AiFinancialForecastRequestDto): Observable<AiFinancialForecastResponseDto> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<AiFinancialForecastResponseDto>(`${this.API_BASE}/api/etsy/financial/ai-forecast`, {
      ...payload,
      shopId
    });
  }

  getBankPayouts(startDate?: Date, endDate?: Date): Observable<EtsyBankPayoutDto[]> {
    let url = `${this.API_BASE}/api/etsy/banking/payouts?shopId=${this.activeShopId()}`;
    if (startDate) url += `&startDate=${encodeURIComponent(startDate.toISOString())}`;
    if (endDate) url += `&endDate=${encodeURIComponent(endDate.toISOString())}`;
    return this.http.get<EtsyBankPayoutDto[]>(url);
  }

  getBankPayoutsByDateRange(startDate: Date, endDate: Date): Observable<EtsyBankPayoutDto[]> {
    const params = new URLSearchParams({
      shopId: this.activeShopId(),
      startDate: startDate.toISOString(),
      endDate: endDate.toISOString()
    });
    return this.http.get<EtsyBankPayoutDto[]>(`${this.API_BASE}/api/etsy/banking/payouts?${params}`);
  }

  getFinancialSummary(): Observable<FinancialSummary> {
    return this.http.get<FinancialSummary>(`${this.API_BASE}/api/financial/summary`);
  }

  getBankDeposits(): Observable<any> {
    return this.http.get<any>(`${this.API_BASE}/api/banking/deposits`);
  }

  getPaymentReserveSnapshot(shopId?: string): Observable<{ success: boolean; data: EtsyPaymentReserveSnapshotDto; message?: string }> {
    const id = shopId || this.activeShopId();
    return this.http.get<{ success: boolean; data: EtsyPaymentReserveSnapshotDto; message?: string }>(`${this.API_BASE}/api/etsy/financial/payment-reserve-snapshot?shopId=${id}`);
  }

  savePaymentReserveSnapshot(snapshot: EtsyPaymentReserveSnapshotDto): Observable<{ success: boolean; data: EtsyPaymentReserveSnapshotDto; message?: string }> {
    return this.http.post<{ success: boolean; data: EtsyPaymentReserveSnapshotDto; message?: string }>(`${this.API_BASE}/api/etsy/financial/payment-reserve-snapshot`, snapshot);
  }

  // Admin Endpoints
  getAdminUsers(): Observable<User[]> {
    return this.http.get<User[]>(`${this.API_BASE}/api/admin/users`);
  }

  updateAdminUser(id: string, req: UpdateUserRequest): Observable<{ success: boolean; message: string }> {
    return this.http.put<{ success: boolean; message: string }>(`${this.API_BASE}/api/admin/users/${id}`, req);
  }

  resetAdminUserPassword(id: string, newPassword: string): Observable<{ success: boolean; userId: string; username: string }> {
    return this.http.put<{ success: boolean; userId: string; username: string }>(
      `${this.API_BASE}/api/admin/users/${encodeURIComponent(id)}/password`,
      { newPassword }
    );
  }

  toggleUserStatus(id: string): Observable<{ success: boolean; isActive: boolean }> {
    return this.http.post<{ success: boolean; isActive: boolean }>(`${this.API_BASE}/api/admin/users/${id}/toggle-status`, {});
  }

  getAuditLogs(limit: number = 100): Observable<AuditLog[]> {
    return this.http.get<AuditLog[]>(`${this.API_BASE}/api/admin/audit-logs?limit=${limit}`);
  }

  getSystemStats(): Observable<SystemStats> {
    return this.http.get<SystemStats>(`${this.API_BASE}/api/admin/system-stats`);
  }

  // ── A/B Testing Endpoints ─────────────────────────────────────────────────
  getAbTests(listingId?: string): Observable<any[]> {
    const url = listingId 
      ? `${this.API_BASE}/api/etsy/ab-tests?listingId=${encodeURIComponent(listingId)}`
      : `${this.API_BASE}/api/etsy/ab-tests`;
    return this.http.get<any[]>(url);
  }

  createAbTest(experiment: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/ab-tests`, experiment);
  }

  updateAbTestStatus(id: number, status: number): Observable<any> {
    return this.http.put<any>(`${this.API_BASE}/api/etsy/ab-tests/${id}/status`, { status });
  }

  deleteAbTest(id: number): Observable<{ success: boolean }> {
    return this.http.delete<{ success: boolean }>(`${this.API_BASE}/api/etsy/ab-tests/${id}`);
  }

  // ── AI Usage Endpoints ────────────────────────────────────────────────────
  getAiUsageStats(provider?: string): Observable<any> {
    const url = provider
      ? `${this.API_BASE}/api/etsy/ai-usage/stats?provider=${encodeURIComponent(provider)}`
      : `${this.API_BASE}/api/etsy/ai-usage/stats`;
    return this.http.get<any>(url);
  }

  getAiProviderBalances(shopId?: string, exchangeRate?: number, period: string = '30d'): Observable<AiProviderBalanceDto[]> {
    const sId = shopId || this.activeShopId();
    const rate = exchangeRate || this.exchangeRate() || 40.0;
    return this.http.get<AiProviderBalanceDto[]>(
      `${this.API_BASE}/api/etsy/ai-usage/balances?shopId=${encodeURIComponent(sId)}&exchangeRate=${rate}&period=${encodeURIComponent(period)}`
    );
  }

  getAiUsageHistory(provider?: string, limit: number = 100, period: string = '30d'): Observable<any[]> {
    let url = `${this.API_BASE}/api/etsy/ai-usage/history?limit=${limit}&period=${encodeURIComponent(period)}`;
    if (provider && provider !== 'ALL') url += `&provider=${encodeURIComponent(provider)}`;
    return this.http.get<any[]>(url);
  }

  recordAiUsage(record: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/ai-usage`, record);
  }

  // ── Batch Queue Endpoints ─────────────────────────────────────────────────
  getBatchQueue(status?: string): Observable<any[]> {
    const url = status
      ? `${this.API_BASE}/api/etsy/batch-queue?status=${encodeURIComponent(status)}`
      : `${this.API_BASE}/api/etsy/batch-queue`;
    return this.http.get<any[]>(url);
  }

  enqueueBatch(items: any[]): Observable<any[]> {
    return this.http.post<any[]>(`${this.API_BASE}/api/etsy/batch-queue/enqueue`, { items });
  }

  processBatchItem(id: number, req: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/batch-queue/${id}/process`, req);
  }

  clearCompletedBatch(): Observable<{ success: boolean; cleared: number }> {
    return this.http.delete<{ success: boolean; cleared: number }>(`${this.API_BASE}/api/etsy/batch-queue/completed`);
  }

  // ── Pazar Araştırması: Kelime Takibi (Snapshot) ─────────────────────────
  trackMarketKeyword(keyword: string): Observable<TrackedKeywordDto> {
    return this.http.post<TrackedKeywordDto>(`${this.API_BASE}/api/etsy/market/keywords/track`, { keyword });
  }

  getTrackedMarketKeywords(): Observable<TrackedKeywordDto[]> {
    return this.http.get<TrackedKeywordDto[]>(`${this.API_BASE}/api/etsy/market/keywords`);
  }

  deleteTrackedMarketKeyword(keyword: string): Observable<{ success: boolean }> {
    return this.http.delete<{ success: boolean }>(`${this.API_BASE}/api/etsy/market/keywords`, {
      params: { keyword }
    });
  }


  // ── Tracking Endpoints ────────────────────────────────────────────────────
  getTrackingItems(): Observable<any[]> {
    return this.http.get<any[]>(`${this.API_BASE}/api/etsy/tracking`);
  }

  getTrackingSnapshots(id: number): Observable<any[]> {
    return this.http.get<any[]>(`${this.API_BASE}/api/etsy/tracking/${id}/snapshots`);
  }

  saveTrackingCapture(capture: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/tracking/capture`, capture);
  }

  deleteTrackingItem(id: number): Observable<{ success: boolean }> {
    return this.http.delete<{ success: boolean }>(`${this.API_BASE}/api/etsy/tracking/${id}`);
  }

  // ── Shop Performance History Endpoints ────────────────────────────────────
  getShopPerformanceHistory(shopId?: number): Observable<any[]> {
    const id = shopId || Number(this.activeShopId()) || 0;
    return this.http.get<any[]>(`${this.API_BASE}/api/etsy/shop/performance?shopId=${id}`);
  }

  // ── Secure Settings Endpoints (SQLite Protected) ──────────────────────────
  getTelegramSettings(shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.get<any>(`${this.API_BASE}/api/etsy/settings/telegram?shopId=${encodeURIComponent(id)}`);
  }

  saveTelegramSettings(settings: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/settings/telegram`, settings);
  }

  getCarrierSessions(shopId?: string): Observable<any[]> {
    const id = shopId || this.activeShopId();
    return this.http.get<any[]>(`${this.API_BASE}/api/etsy/settings/carrier-sessions?shopId=${encodeURIComponent(id)}`);
  }

  saveCarrierSession(session: any): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/settings/carrier-sessions`, session);
  }

  // ── Etsy Developer Credentials & OAuth PKCE Endpoints ──────────────────────
  getEtsyCredentials(shopId?: string): Observable<any> {
    const id = shopId || this.activeShopId();
    return this.http.get<any>(`${this.API_BASE}/api/etsy/settings/credentials?shopId=${encodeURIComponent(id)}`);
  }

  saveEtsyCredentials(payload: { shopId: string; keystring?: string; sharedSecret?: string; redirectUri?: string }): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/settings/credentials`, payload);
  }

  getEtsyConnectUrl(shopId?: string, redirectUri?: string): Observable<{ url: string; state: string; redirectUri: string; shopId: string }> {
    const id = shopId || this.activeShopId();
    let url = `${this.API_BASE}/api/etsy/oauth/connect-url?shopId=${encodeURIComponent(id)}`;
    if (redirectUri) url += `&redirectUri=${encodeURIComponent(redirectUri)}`;
    return this.http.get<{ url: string; state: string; redirectUri: string; shopId: string }>(url);
  }

  exchangeEtsyCode(payload: { shopId: string; code: string; state?: string; codeVerifier?: string; redirectUri?: string }): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/oauth/exchange-code`, payload);
  }

  // ── Resmî Navlungo Store API (OAuth2 + PKCE + Mağaza / Gönderi / ETGB / İptal) ──
  getNavlungoStoreStatus(): Observable<NavlungoStoreStatusDto> {
    return this.http.get<NavlungoStoreStatusDto>(`${this.API_BASE}/api/etsy/shipping/navlungo/status`);
  }

  getNavlungoOAuthConnectUrl(returnUrl: string = '/orders'): Observable<{ authorizeUrl: string; state: string; callbackUrl: string; environment: string }> {
    return this.http.get<{ authorizeUrl: string; state: string; callbackUrl: string; environment: string }>(
      `${this.API_BASE}/api/etsy/shipping/navlungo/oauth/connect-url?returnUrl=${encodeURIComponent(returnUrl)}`
    );
  }

  refreshNavlungoOAuthToken(): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/refresh`, {});
  }

  disconnectNavlungoStore(): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/disconnect`, {});
  }

  getNavlungoStores(): Observable<{ selectedStoreId?: string | null; stores: NavlungoStoreItemDto[] }> {
    return this.http.get<{ selectedStoreId?: string | null; stores: NavlungoStoreItemDto[] }>(
      `${this.API_BASE}/api/etsy/shipping/navlungo/stores`
    );
  }

  createNavlungoStore(payload: CreateNavlungoStorePayloadDto): Observable<{ storeId: string; name: string }> {
    return this.http.post<{ storeId: string; name: string }>(
      `${this.API_BASE}/api/etsy/shipping/navlungo/stores`,
      payload
    );
  }

  selectNavlungoStore(storeId: string, storeName?: string): Observable<any> {
    return this.http.put<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/stores/select`, { storeId, storeName });
  }

  syncNavlungoStoreIoss(storeId: string | null, iossNumber: string): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/stores/ioss`, { storeId, iossNumber });
  }

  voidNavlungoShipment(shipmentId: string): Observable<any> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/shipments/${encodeURIComponent(shipmentId)}/void`, {});
  }

  getNavlungoEtgbUrl(shipmentId: string): Observable<{ downloadUrl: string }> {
    return this.http.get<{ downloadUrl: string }>(
      `${this.API_BASE}/api/etsy/shipping/navlungo/shipments/${encodeURIComponent(shipmentId)}/etgb`
    );
  }

  getAdminNavlungoConfig(): Observable<NavlungoAdminAppConfigDto> {
    return this.http.get<NavlungoAdminAppConfigDto>(`${this.API_BASE}/api/etsy/shipping/navlungo/admin/config`);
  }

  saveAdminNavlungoConfig(payload: SaveNavlungoAdminAppConfigDto): Observable<NavlungoAdminAppConfigDto> {
    return this.http.put<NavlungoAdminAppConfigDto>(`${this.API_BASE}/api/etsy/shipping/navlungo/admin/config`, payload);
  }

  // ── Resmî Navlungo Shipping API v1 (Client ID + Client Secret) ──────────────
  getNavlungoShippingConfig(): Observable<NavlungoShippingConfigViewDto> {
    return this.http.get<NavlungoShippingConfigViewDto>(`${this.API_BASE}/api/etsy/shipping/navlungo/shipping-api/config`);
  }

  testNavlungoShippingCredentials(payload: { environment: string; clientId?: string; clientSecret?: string }): Observable<{ success: boolean; environment: string; message: string; grantedScope?: string; expiresInSeconds?: number }> {
    return this.http.post<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/shipping-api/test`, payload);
  }

  saveNavlungoShippingConfig(payload: SaveNavlungoShippingConfigDto): Observable<{ success: boolean; message: string; data: NavlungoShippingConfigViewDto }> {
    return this.http.put<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/shipping-api/config`, payload);
  }

  deleteNavlungoShippingConfig(): Observable<any> {
    return this.http.delete<any>(`${this.API_BASE}/api/etsy/shipping/navlungo/shipping-api/config`);
  }

  // ── Shop Active Listings & AI Optimization ──────────────────────────────
  getShopActiveListings(shopId?: string, limit: number = 25): Observable<ShopListingItemDto[]> {
    const id = shopId || this.activeShopId();
    return this.http.get<ShopListingItemDto[]>(`${this.API_BASE}/api/etsy/shop/listings?shopId=${encodeURIComponent(id)}&limit=${limit}`);
  }

  optimizeListingWithAi(listingId: string | number, payload: {
    shopId?: string;
    title?: string;
    tags?: string[];
    description?: string;
    focusKeywords?: string;
    targetBuyerPersona?: string;
    tone?: string;
    model?: string;
    apiKey?: string;
    provider?: string;
  }): Observable<OptimizeListingResponseDto> {
    const shopId = payload.shopId || this.activeShopId();
    const body = { ...payload, shopId };
    return this.http.post<OptimizeListingResponseDto>(`${this.API_BASE}/api/etsy/listings/${listingId}/ai-optimize?shopId=${encodeURIComponent(shopId)}`, body);
  }

  updateEtsyListing(listingId: string | number, payload: {
    shopId?: string;
    title?: string;
    description?: string;
    tags?: string[];
    materials?: string[];
    state?: string;
  }): Observable<any> {
    const shopId = payload.shopId || this.activeShopId();
    const body = { ...payload, shopId };
    return this.http.put<any>(`${this.API_BASE}/api/etsy/listings/${listingId}?shopId=${encodeURIComponent(shopId)}`, body);
  }

  getListingAudits(shopId?: string): Observable<SavedListingAuditDto[]> {
    const id = shopId || this.activeShopId();
    return this.http.get<SavedListingAuditDto[]>(`${this.API_BASE}/api/etsy/listings/audits?shopId=${encodeURIComponent(id)}`);
  }

  getListingImages(listingId: string | number, shopId?: string): Observable<ListingImageDetailDto[]> {
    const id = shopId || this.activeShopId();
    return this.http.get<ListingImageDetailDto[]>(`${this.API_BASE}/api/etsy/listings/${listingId}/images?shopId=${encodeURIComponent(id)}`);
  }

  getListingInventory(listingId: string | number, shopId?: string): Observable<ListingInventoryDto> {
    const id = shopId || this.activeShopId();
    return this.http.get<ListingInventoryDto>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/inventory?shopId=${encodeURIComponent(id)}`
    );
  }

  updateListingInventory(
    listingId: string | number,
    payload: UpdateListingInventoryRequestDto,
    shopId?: string
  ): Observable<UpdateListingInventoryResponseDto> {
    const id = shopId || payload.shopId || this.activeShopId();
    return this.http.put<UpdateListingInventoryResponseDto>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/inventory?shopId=${encodeURIComponent(id)}`,
      { ...payload, shopId: id }
    );
  }

  syncListingImages(
    listingId: string | number,
    items: SyncListingImageItemDto[],
    shopId?: string
  ): Observable<SyncListingImagesResultDto> {
    const id = shopId || this.activeShopId();
    return this.http.put<SyncListingImagesResultDto>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/images/sync?shopId=${encodeURIComponent(id)}`,
      { shopId: id, items }
    );
  }

  analyzeListingImages(
    listingId: string | number,
    payload: { shopId?: string; title?: string; provider?: string; model?: string; apiKey?: string }
  ): Observable<AnalyzeListingImagesResultDto> {
    const shopId = payload.shopId || this.activeShopId();
    const body = { ...payload, shopId };
    return this.http.post<AnalyzeListingImagesResultDto>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/images/ai-audit?shopId=${encodeURIComponent(shopId)}`,
      body
    );
  }

  updateListingImagesAltText(
    listingId: string | number,
    items: UpdateListingImageAltTextItemDto[],
    shopId?: string
  ): Observable<UpdateListingImagesAltTextResultDto> {
    const id = shopId || this.activeShopId();
    return this.http.put<UpdateListingImagesAltTextResultDto>(
      `${this.API_BASE}/api/etsy/listings/${listingId}/images/alt-text?shopId=${encodeURIComponent(id)}`,
      { shopId: id, items }
    );
  }

  // ── Etsy Canlı Pazar Araştırması & Rakip İstihbaratı ─────────────────────
  searchMarket(keyword: string, limit: number = 50, sortBy: string = 'market_score', shopId?: string): Observable<MarketSearchResponseDto> {
    const sId = shopId || this.activeShopId();
    return this.http.get<MarketSearchResponseDto>(`${this.API_BASE}/api/etsy/market/search`, {
      params: {
        keyword: keyword.trim(),
        limit: limit.toString(),
        sortBy,
        shopId: sId
      }
    });
  }

  generateMarketAiReport(payload: MarketAiReportRequestDto): Observable<MarketAiReportResponseDto> {
    const shopId = payload.shopId || this.activeShopId();
    return this.http.post<MarketAiReportResponseDto>(`${this.API_BASE}/api/etsy/market/ai-report`, {
      ...payload,
      shopId
    });
  }

  analyzeCompetitorShop(shopNameOrUrl: string, limit: number = 50, shopId?: string): Observable<CompetitorShopAnalysisDto> {
    const sId = shopId || this.activeShopId();
    return this.http.get<CompetitorShopAnalysisDto>(`${this.API_BASE}/api/etsy/market/competitor`, {
      params: {
        shopNameOrUrl: shopNameOrUrl.trim(),
        limit: limit.toString(),
        shopId: sId
      }
    });
  }

  getSeasonalTrends(): Observable<SeasonalTrendItemDto[]> {
    return this.http.get<SeasonalTrendItemDto[]>(`${this.API_BASE}/api/etsy/market/seasonal-trends`);
  }

  getCompetitorListingInventory(listingId: number, shopId?: string): Observable<CompetitorListingInventoryDto> {
    const sId = shopId || this.activeShopId();
    return this.http.get<CompetitorListingInventoryDto>(`${this.API_BASE}/api/etsy/market/listing/${listingId}/inventory`, {
      params: { shopId: sId }
    });
  }

  improveListingLqs(command: AiLqsImprovementCommandDto): Observable<AiLqsImprovementResultDto> {
    return this.http.post<AiLqsImprovementResultDto>(`${this.API_BASE}/api/etsy/market/listing/improve-lqs`, command);
  }

  runVariationPricingAgent(request: VariationPricingAgentRequestDto): Observable<VariationPricingAgentResultDto> {
    const sId = request.shopId || this.activeShopId();
    return this.http.post<VariationPricingAgentResultDto>(
      `${this.API_BASE}/api/etsy/listings/ai-pricing-agent?shopId=${encodeURIComponent(sId)}`,
      { ...request, shopId: sId }
    );
  }

  suggestListingVariations(request: SuggestListingVariationsRequestDto): Observable<SuggestListingVariationsResultDto> {
    return this.http.post<SuggestListingVariationsResultDto>(
      `${this.API_BASE}/api/etsy/listings/ai-suggest-variations`,
      request
    );
  }

  // ── System Health & Version ───────────────────────────────────────────────
  getSystemVersion(): Observable<any> {
    return this.http.get<any>(`${this.API_BASE}/api/system/version`);
  }

  getVdsMcpTools(): Observable<any> {
    return this.http.get<any>(`${this.API_BASE}/api/etsy/mcp/tools`);
  }

  callVdsMcpTool(name: string, args: Record<string, any> = {}, shopId?: string): Observable<any> {
    const sId = shopId || this.activeShopId();
    return this.http.post<any>(`${this.API_BASE}/api/etsy/mcp/call?shopId=${encodeURIComponent(sId)}`, {
      name,
      arguments: args
    });
  }

  private _noopMcpMarker(): Observable<any> {
    return this.http.get<any>(`${this.API_BASE}/api/system/version`);
  }

  // ── Resmi Gelir Tablosu (TDHP 600–692) & Genel Muhasebe Endpoints ──────────
  getIncomeStatement(
    period: string = 'this_month',
    startDate?: Date | null,
    endDate?: Date | null,
    youngEntrepreneurMode?: boolean | null,
    shopId?: string
  ): Observable<IncomeStatementResponseDto> {
    const sId = shopId || this.activeShopId();
    const params = new URLSearchParams();
    params.set('shopId', sId);
    params.set('period', period);
    if (startDate) params.set('startDate', startDate.toISOString());
    if (endDate) params.set('endDate', endDate.toISOString());
    if (youngEntrepreneurMode !== undefined && youngEntrepreneurMode !== null) {
      params.set('youngEntrepreneurMode', String(youngEntrepreneurMode));
    }
    return this.http.get<IncomeStatementResponseDto>(`${this.API_BASE}/api/etsy/accounting/income-statement?${params.toString()}`);
  }

  exportIncomeStatement(
    format: 'excel' | 'pdf' | 'html',
    period: string = 'this_month',
    startDate?: Date | null,
    endDate?: Date | null,
    youngEntrepreneurMode?: boolean | null,
    options?: {
      includeDetails?: boolean;
      includePreviousPeriod?: boolean;
      companyTitle?: string;
      taxOffice?: string;
      taxNumber?: string;
    },
    shopId?: string
  ): Observable<HttpResponse<Blob>> {
    const sId = shopId || this.activeShopId();
    const params = new URLSearchParams();
    params.set('format', format);
    params.set('shopId', sId);
    params.set('period', period);
    if (startDate) params.set('startDate', startDate.toISOString());
    if (endDate) params.set('endDate', endDate.toISOString());
    if (youngEntrepreneurMode !== undefined && youngEntrepreneurMode !== null) {
      params.set('youngEntrepreneurMode', String(youngEntrepreneurMode));
    }
    if (options?.includeDetails !== undefined) {
      params.set('includeDetails', String(options.includeDetails));
    }
    if (options?.includePreviousPeriod !== undefined) {
      params.set('includePreviousPeriod', String(options.includePreviousPeriod));
    }
    if (options?.companyTitle) params.set('companyTitle', options.companyTitle);
    if (options?.taxOffice) params.set('taxOffice', options.taxOffice);
    if (options?.taxNumber) params.set('taxNumber', options.taxNumber);

    return this.http.get(`${this.API_BASE}/api/etsy/accounting/income-statement/export?${params.toString()}`, {
      responseType: 'blob',
      observe: 'response'
    });
  }

  saveAccountingProfile(profile: ShopAccountingProfileDto, shopId?: string): Observable<ShopAccountingProfileDto> {
    const sId = shopId || profile.shopId || this.activeShopId();
    return this.http.put<ShopAccountingProfileDto>(
      `${this.API_BASE}/api/etsy/accounting/profile?shopId=${encodeURIComponent(sId)}`,
      { ...profile, shopId: sId }
    );
  }

  createOperatingExpense(entry: Partial<OperatingExpenseEntryDto>, shopId?: string): Observable<OperatingExpenseEntryDto> {
    const sId = shopId || entry.shopId || this.activeShopId();
    return this.http.post<OperatingExpenseEntryDto>(
      `${this.API_BASE}/api/etsy/accounting/expenses?shopId=${encodeURIComponent(sId)}`,
      { ...entry, shopId: sId }
    );
  }

  updateOperatingExpense(id: number, entry: Partial<OperatingExpenseEntryDto>, shopId?: string): Observable<OperatingExpenseEntryDto> {
    const sId = shopId || entry.shopId || this.activeShopId();
    return this.http.put<OperatingExpenseEntryDto>(
      `${this.API_BASE}/api/etsy/accounting/expenses/${id}?shopId=${encodeURIComponent(sId)}`,
      { ...entry, shopId: sId }
    );
  }

  deleteOperatingExpense(id: number, shopId?: string): Observable<boolean> {
    const sId = shopId || this.activeShopId();
    return this.http.delete<boolean>(`${this.API_BASE}/api/etsy/accounting/expenses/${id}?shopId=${encodeURIComponent(sId)}`);
  }

  createFixedAsset(asset: Partial<FixedAssetItemDto>, shopId?: string): Observable<FixedAssetItemDto> {
    const sId = shopId || asset.shopId || this.activeShopId();
    return this.http.post<FixedAssetItemDto>(
      `${this.API_BASE}/api/etsy/accounting/fixed-assets?shopId=${encodeURIComponent(sId)}`,
      { ...asset, shopId: sId }
    );
  }

  updateFixedAsset(id: number, asset: Partial<FixedAssetItemDto>, shopId?: string): Observable<FixedAssetItemDto> {
    const sId = shopId || asset.shopId || this.activeShopId();
    return this.http.put<FixedAssetItemDto>(
      `${this.API_BASE}/api/etsy/accounting/fixed-assets/${id}?shopId=${encodeURIComponent(sId)}`,
      { ...asset, shopId: sId }
    );
  }

  deleteFixedAsset(id: number, shopId?: string): Observable<boolean> {
    const sId = shopId || this.activeShopId();
    return this.http.delete<boolean>(`${this.API_BASE}/api/etsy/accounting/fixed-assets/${id}?shopId=${encodeURIComponent(sId)}`);
  }

  saveInventoryAdjustment(adjustment: InventoryPeriodAdjustmentDto, shopId?: string): Observable<InventoryPeriodAdjustmentDto> {
    const sId = shopId || adjustment.shopId || this.activeShopId();
    return this.http.put<InventoryPeriodAdjustmentDto>(
      `${this.API_BASE}/api/etsy/accounting/inventory-adjustment?shopId=${encodeURIComponent(sId)}`,
      { ...adjustment, shopId: sId }
    );
  }

  // ── Etsy API v3 Dönüşüm & İade Koruma (Reviews API + Videos API) ──────────
  getReviewRefundIntelligence(lookbackDays: number = 180, limit: number = 60, shopId?: string): Observable<ReviewRefundIntelligenceSummaryDto> {
    const sId = shopId || this.activeShopId();
    return this.http.get<ReviewRefundIntelligenceSummaryDto>(
      `${this.API_BASE}/api/etsy/conversion/review-refund-intelligence?shopId=${encodeURIComponent(sId)}&lookbackDays=${lookbackDays}&limit=${limit}`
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
    }
  ): Observable<ProtectionFixSuggestionDto> {
    const sId = payload.shopId || this.activeShopId();
    return this.http.post<ProtectionFixSuggestionDto>(
      `${this.API_BASE}/api/etsy/conversion/listings/${listingId}/suggest-protection-fix?shopId=${encodeURIComponent(sId)}`,
      { ...payload, shopId: sId }
    );
  }

  applyListingProtectionFix(
    listingId: number,
    payload: {
      shopId?: string;
      newDescription?: string | null;
      shippingProfileId?: number | null;
      readinessStateId?: number | null;
    }
  ): Observable<{ listingId: number; updatedFields: string[] }> {
    const sId = payload.shopId || this.activeShopId();
    return this.http.post<{ listingId: number; updatedFields: string[] }>(
      `${this.API_BASE}/api/etsy/conversion/listings/${listingId}/apply-protection-fix?shopId=${encodeURIComponent(sId)}`,
      { ...payload, shopId: sId }
    );
  }

  getListingVideoAudit(limit: number = 40, shopId?: string): Observable<ListingVideoAuditSummaryDto> {
    const sId = shopId || this.activeShopId();
    return this.http.get<ListingVideoAuditSummaryDto>(
      `${this.API_BASE}/api/etsy/conversion/video-audit?shopId=${encodeURIComponent(sId)}&limit=${limit}`
    );
  }

  uploadListingVideo(listingId: number, file: File | Blob, fileName: string, shopId?: string): Observable<EtsyListingVideoDto> {
    const sId = shopId || this.activeShopId();
    const form = new FormData();
    form.append('video', file, fileName);
    form.append('name', fileName);
    return this.http.post<EtsyListingVideoDto>(
      `${this.API_BASE}/api/etsy/conversion/listings/${listingId}/videos?shopId=${encodeURIComponent(sId)}`,
      form
    );
  }

  uploadListingVideoWithProgress(
    listingId: number,
    file: File | Blob,
    fileName: string,
    shopId?: string
  ): Observable<HttpEvent<EtsyListingVideoDto>> {
    const sId = shopId || this.activeShopId();
    const form = new FormData();
    form.append('video', file, fileName);
    form.append('name', fileName);
    const req = new HttpRequest(
      'POST',
      `${this.API_BASE}/api/etsy/conversion/listings/${listingId}/videos?shopId=${encodeURIComponent(sId)}`,
      form,
      { reportProgress: true }
    );
    return this.http.request<EtsyListingVideoDto>(req);
  }

  deleteListingVideo(listingId: number, videoId: number, shopId?: string): Observable<boolean> {
    const sId = shopId || this.activeShopId();
    return this.http.delete<boolean>(
      `${this.API_BASE}/api/etsy/conversion/listings/${listingId}/videos/${videoId}?shopId=${encodeURIComponent(sId)}`
    );
  }

  fetchProxiedEtsyImageBlob(imageUrl: string): Observable<Blob> {
    return this.http.get(
      `${this.API_BASE}/api/etsy/conversion/image-proxy?url=${encodeURIComponent(imageUrl)}`,
      { responseType: 'blob' }
    );
  }
}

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

/** Pazar Araştırması: takip edilen kelime için tarihli KPI snapshot'ı. */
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

/** Pazar Araştırması: takip edilen kelime + snapshot geçmişi (sunucu latest/previous dahil döner). */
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



/** Canlı Etsy API: kontrol paneli son sipariş satırı. */
export interface RecentOrderRow {
  date: string;
  receiptId: number;
  title: string;
  quantity: number;
  totalUsd: number;
  netProfitUsd: number;
  hasCost: boolean;
}

export interface EtsyRateLimitSnapshot {
  shopId: string;
  dailyLimit: number | null;
  remainingToday: number | null;
  perSecondLimit: number | null;
  remainingThisSecond: number | null;
  retryAfterSeconds: number | null;
  isDailyLimitExceeded: boolean;
  lastErrorMessage: string | null;
  updatedAt: string;
}

export interface RecentOrdersResponse {
  orders: RecentOrderRow[];
  count: number;
  ledgerOk?: boolean;
  ledgerWarning?: string | null;
}

/** Canlı Etsy API: kontrol paneli günlük seri yanıtı. */
export interface DailySeriesResponse {
  month: string;
  labels: string[];
  grossSales: number[];
  netProfit: number[];
  topProductTitle: string | null;
  topProductRevenueUsd: number;
  orderCount: number;
  ledgerOk?: boolean;
  ledgerWarning?: string | null;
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

// ── Resmî Navlungo Store API DTO'ları ──────────────────────────────────────
export interface NavlungoStoreStatusDto {
  isAppConfigured: boolean;
  environment: 'Qa' | 'Production' | string;
  apiBaseUrl: string;
  callbackUrl: string;
  isConnected: boolean;
  connectionStatus: 'Connected' | 'NeedsStoreSetup' | 'ReauthRequired' | 'Disconnected' | string;
  hasRefreshToken: boolean;
  isAccessTokenValid: boolean;
  accessTokenExpiresAtUtc?: string | null;
  storeId?: string | null;
  storeName?: string | null;
  iossNumber?: string | null;
  lastError?: string | null;
  connectedAtUtc?: string | null;
  updatedAtUtc?: string | null;
  legacyPortalFallbackActive: boolean;
}

export interface NavlungoStoreAddressDto {
  type: 'Individual' | 'Corporate';
  companyName?: string | null;
  identificationNumber: string;
  taxOffice?: string | null;
  contactName: string;
  contactPhone: string;
  contactMail: string;
  countryCode: string;
  state?: string | null;
  city: string;
  town: string;
  postalCode: string;
  firstLine: string;
  secondLine?: string | null;
  thirdLine?: string | null;
}

export interface NavlungoStoreItemDto {
  storeId: string;
  name: string;
  url?: string | null;
  storeAddress?: NavlungoStoreAddressDto | null;
  invoiceAddress?: NavlungoStoreAddressDto | null;
}

export interface CreateNavlungoStorePayloadDto {
  name: string;
  url?: string | null;
  storeAddress: NavlungoStoreAddressDto;
  invoiceAddress?: NavlungoStoreAddressDto | null;
  invoiceSameAsStore: boolean;
}

export interface NavlungoAdminAppConfigDto {
  environment: 'Qa' | 'Production' | string;
  clientId: string;
  hasClientSecret: boolean;
  clientSecretMask: string;
  callbackUrl: string;
  frontendReturnUrl: string;
  isConfigured: boolean;
  source: string;
  authorizeBaseUrl: string;
  apiBaseUrl: string;
  updatedAtUtc?: string | null;
}

export interface SaveNavlungoAdminAppConfigDto {
  environment: 'Qa' | 'Production' | string;
  clientId: string;
  clientSecret?: string;
  callbackUrl: string;
  frontendReturnUrl: string;
}

// ── Resmî Navlungo Shipping API v1 DTO'ları (client_credentials) ───────────
export interface NavlungoShippingSenderAddressDto {
  contactName: string;
  companyName?: string | null;
  countryCode: string;
  stateCode?: string | null;
  city: string;
  town: string;
  postalCode: string;
  firstLine: string;
  secondLine?: string | null;
  thirdLine?: string | null;
  email: string;
  phoneCode: string;
  phoneNumber: string;
  identificationNumber: string;
  taxOffice?: string | null;
}

export interface NavlungoShippingConfigViewDto {
  environment: 'Qa' | 'Production' | string;
  clientId: string;
  hasClientSecret: boolean;
  clientSecretMask: string;
  isConfigured: boolean;
  isVerified: boolean;
  hasCompleteSenderAddress: boolean;
  senderAddress?: NavlungoShippingSenderAddressDto | null;
  lastTestedAtUtc?: string | null;
  lastError?: string | null;
  updatedAtUtc?: string | null;
  identityTokenUrl: string;
  apiBaseUrl: string;
}

export interface SaveNavlungoShippingConfigDto {
  environment: 'Qa' | 'Production' | string;
  clientId: string;
  clientSecret?: string;
  senderAddress?: NavlungoShippingSenderAddressDto | null;
  skipLiveVerification?: boolean;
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



