import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EtsyApiService } from './etsy-api.service';
import { AiSettingsService } from './ai-settings.service';

export interface ShopierSettingsDto {
  shopId: string;
  hasToken: boolean;
  tokenMasked: string;
  defaultMarginPercent: number;
  fixedShippingFeeTry: number;
  customExchangeRate: number | null;
  defaultShippingPayer: 'sellerPays' | 'buyerPays' | string;
  defaultCustomListing: boolean;
  defaultRoundTo90: boolean;
  isConnected: boolean;
  updatedAt?: string | null;
}

export interface SaveShopierSettingsPayload {
  shopId: string;
  personalAccessToken?: string | null;
  defaultMarginPercent: number;
  fixedShippingFeeTry: number;
  customExchangeRate?: number | null;
  defaultShippingPayer: 'sellerPays' | 'buyerPays';
  defaultCustomListing: boolean;
  defaultRoundTo90: boolean;
}

export interface ShopierConnectionTestResultDto {
  success: boolean;
  message: string;
  statusCode?: number | null;
  productCount?: number | null;
}

export interface ShopierExportPreviewDto {
  listingId: string;
  originalTitle: string;
  originalDescription: string;
  originalCurrency: string;
  originalPrice: number;
  exchangeRateUsed: number;
  marginPercentUsed: number;
  fixedShippingFeeTryUsed: number;
  calculatedPriceTry: number;
  stockQuantity: number;
  turkishTitle: string;
  turkishDescription: string;
  images: string[];
  productType: string;
  shippingPayer: string;
  customListing: boolean;
  translationProvider: string;
  translationModel: string;
  warnings: string[];
}

export interface ShopierExportResultDto {
  success: boolean;
  listingId: string;
  shopierProductId?: string | null;
  shopierProductUrl?: string | null;
  turkishTitle: string;
  exportedPriceTry: number;
  stockQuantity: number;
  imageCount: number;
  message: string;
  errorMessage?: string | null;
  warnings?: string[] | null;
}

export interface ShopierBatchExportResultDto {
  totalRequested: number;
  succeededCount: number;
  failedCount: number;
  results: ShopierExportResultDto[];
}

export interface ShopierListingItemDto {
  rank: number;
  listingId: string;
  title: string;
  description: string;
  tags: string[];
  price: number;
  priceAmount: number;
  currency: string;
  currencyCode: string;
  quantity: number;
  views: number;
  favorites: number;
  images: string[];
  thumbnail: string;
  primaryImageUrl: string;
  status: string;
}

@Injectable({ providedIn: 'root' })
export class ShopierService {
  private readonly http = inject(HttpClient);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly aiSettings = inject(AiSettingsService);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/shopier`;

  private buildHeaders(): HttpHeaders {
    let headers = new HttpHeaders({ 'X-Etsy-Shop-Id': this.etsyApi.activeShopId() });
    const activeKey = this.aiSettings.getActiveApiKey() || this.aiSettings.getActiveApiKey('Gemini') || '';
    if (activeKey) {
      headers = headers.set('X-Gemini-Api-Key', activeKey);
    }
    return headers;
  }

  private getActiveShopId(): string {
    return this.etsyApi.activeShopId();
  }

  getSettings(): Observable<ShopierSettingsDto> {
    const params = new HttpParams().set('shopId', this.getActiveShopId());
    return this.http.get<ShopierSettingsDto>(`${this.baseUrl}/settings`, {
      params,
      headers: this.buildHeaders()
    });
  }

  saveSettings(payload: Omit<SaveShopierSettingsPayload, 'shopId'>): Observable<ShopierSettingsDto> {
    const body: SaveShopierSettingsPayload = { ...payload, shopId: this.getActiveShopId() };
    return this.http.post<ShopierSettingsDto>(`${this.baseUrl}/settings`, body, {
      headers: this.buildHeaders()
    });
  }

  testConnection(personalAccessToken?: string): Observable<ShopierConnectionTestResultDto> {
    const params = new HttpParams().set('shopId', this.getActiveShopId());
    return this.http.post<ShopierConnectionTestResultDto>(
      `${this.baseUrl}/test-connection`,
      { personalAccessToken: personalAccessToken || null },
      { params, headers: this.buildHeaders() }
    );
  }

  getEtsyListings(limit = 100): Observable<ShopierListingItemDto[]> {
    const params = new HttpParams()
      .set('shopId', this.getActiveShopId())
      .set('limit', String(limit));
    return this.http.get<ShopierListingItemDto[]>(`${environment.apiBaseUrl}/api/etsy/shop/listings`, {
      params,
      headers: this.buildHeaders()
    });
  }

  previewExport(listingId: string): Observable<ShopierExportPreviewDto> {
    return this.http.post<ShopierExportPreviewDto>(
      `${this.baseUrl}/preview`,
      {
        shopId: this.getActiveShopId(),
        listingId,
        aiModel: this.aiSettings.activeModelName() || undefined
      },
      { headers: this.buildHeaders() }
    );
  }

  exportSingle(
    listingId: string,
    overrides?: {
      turkishTitleOverride?: string;
      turkishDescriptionOverride?: string;
      priceTryOverride?: number;
      stockQuantityOverride?: number;
      shippingPayer?: 'sellerPays' | 'buyerPays';
      customListing?: boolean;
    }
  ): Observable<ShopierExportResultDto> {
    return this.http.post<ShopierExportResultDto>(
      `${this.baseUrl}/export/${encodeURIComponent(listingId)}`,
      {
        shopId: this.getActiveShopId(),
        listingId,
        aiModel: this.aiSettings.activeModelName() || undefined,
        ...overrides
      },
      { headers: this.buildHeaders() }
    );
  }

  exportBatch(listingIds: string[]): Observable<ShopierBatchExportResultDto> {
    return this.http.post<ShopierBatchExportResultDto>(
      `${this.baseUrl}/export-batch`,
      {
        shopId: this.getActiveShopId(),
        listingIds,
        aiModel: this.aiSettings.activeModelName() || undefined
      },
      { headers: this.buildHeaders() }
    );
  }
}
