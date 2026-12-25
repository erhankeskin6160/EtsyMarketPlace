import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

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

@Injectable({
  providedIn: 'root'
})
export class NavlungoApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = environment.apiBaseUrl;

  getStoreStatus(): Observable<NavlungoStoreStatusDto> {
    return this.http.get<NavlungoStoreStatusDto>(`${this.apiBase}/api/etsy/shipping/navlungo/status`);
  }

  getOAuthConnectUrl(returnUrl: string = '/orders'): Observable<{ authorizeUrl: string; state: string; callbackUrl: string; environment: string }> {
    return this.http.get<{ authorizeUrl: string; state: string; callbackUrl: string; environment: string }>(
      `${this.apiBase}/api/etsy/shipping/navlungo/oauth/connect-url?returnUrl=${encodeURIComponent(returnUrl)}`
    );
  }

  refreshOAuthToken(): Observable<Record<string, unknown>> {
    return this.http.post<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/refresh`, {});
  }

  disconnectStore(): Observable<Record<string, unknown>> {
    return this.http.post<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/disconnect`, {});
  }

  getStores(): Observable<{ selectedStoreId?: string | null; stores: NavlungoStoreItemDto[] }> {
    return this.http.get<{ selectedStoreId?: string | null; stores: NavlungoStoreItemDto[] }>(
      `${this.apiBase}/api/etsy/shipping/navlungo/stores`
    );
  }

  createStore(payload: CreateNavlungoStorePayloadDto): Observable<{ storeId: string; name: string }> {
    return this.http.post<{ storeId: string; name: string }>(
      `${this.apiBase}/api/etsy/shipping/navlungo/stores`,
      payload
    );
  }

  selectStore(storeId: string, storeName?: string): Observable<Record<string, unknown>> {
    return this.http.put<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/stores/select`, { storeId, storeName });
  }

  syncStoreIoss(storeId: string | null, iossNumber: string): Observable<Record<string, unknown>> {
    return this.http.post<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/stores/ioss`, { storeId, iossNumber });
  }

  voidShipment(shipmentId: string): Observable<Record<string, unknown>> {
    return this.http.post<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/shipments/${encodeURIComponent(shipmentId)}/void`, {});
  }

  getEtgbUrl(shipmentId: string): Observable<{ downloadUrl: string }> {
    return this.http.get<{ downloadUrl: string }>(
      `${this.apiBase}/api/etsy/shipping/navlungo/shipments/${encodeURIComponent(shipmentId)}/etgb`
    );
  }

  getAdminConfig(): Observable<NavlungoAdminAppConfigDto> {
    return this.http.get<NavlungoAdminAppConfigDto>(`${this.apiBase}/api/etsy/shipping/navlungo/admin/config`);
  }

  saveAdminConfig(payload: SaveNavlungoAdminAppConfigDto): Observable<NavlungoAdminAppConfigDto> {
    return this.http.put<NavlungoAdminAppConfigDto>(`${this.apiBase}/api/etsy/shipping/navlungo/admin/config`, payload);
  }

  getShippingConfig(): Observable<NavlungoShippingConfigViewDto> {
    return this.http.get<NavlungoShippingConfigViewDto>(`${this.apiBase}/api/etsy/shipping/navlungo/shipping-api/config`);
  }

  testShippingCredentials(payload: { environment: string; clientId?: string; clientSecret?: string }): Observable<{ success: boolean; environment: string; message: string; grantedScope?: string; expiresInSeconds?: number }> {
    return this.http.post<{ success: boolean; environment: string; message: string; grantedScope?: string; expiresInSeconds?: number }>(`${this.apiBase}/api/etsy/shipping/navlungo/shipping-api/test`, payload);
  }

  saveShippingConfig(payload: SaveNavlungoShippingConfigDto): Observable<{ success: boolean; message: string; data: NavlungoShippingConfigViewDto }> {
    return this.http.put<{ success: boolean; message: string; data: NavlungoShippingConfigViewDto }>(`${this.apiBase}/api/etsy/shipping/navlungo/shipping-api/config`, payload);
  }

  deleteShippingConfig(): Observable<Record<string, unknown>> {
    return this.http.delete<Record<string, unknown>>(`${this.apiBase}/api/etsy/shipping/navlungo/shipping-api/config`);
  }
}
