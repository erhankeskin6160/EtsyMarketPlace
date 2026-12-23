import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface ShopRateLimitInfoDto {
  dailyLimit?: number | null;
  remainingToday?: number | null;
  perSecondLimit?: number | null;
  remainingThisSecond?: number | null;
  retryAfterSeconds?: number | null;
  isDailyLimitExceeded: boolean;
  lastErrorMessage?: string | null;
  updatedAt?: string | null;
}

export interface ShopHealthItemDto {
  shopId: string;
  shopName: string;
  isActive: boolean;
  tokenExpiresAt?: string | null;
  minutesUntilExpiry?: number | null;
  tokenHealthStatus: 'Healthy' | 'ExpiringSoon' | 'Expired' | 'Missing' | string;
  connectedCarriers: string[];
  shopierConnected: boolean;
  rateLimit?: ShopRateLimitInfoDto | null;
}

export interface AiProviderMetricsDto {
  provider: string;
  requestCount: number;
  errorCount: number;
  errorRatePercent: number;
  totalTokens: number;
  totalCostUsd: number;
  totalCostTry: number;
}

export interface AiModuleCostDto {
  moduleName: string;
  requestCount: number;
  totalTokens: number;
  totalCostUsd: number;
  totalCostTry: number;
}

export interface AiGovernancePolicyDto {
  primaryProvider: string;
  fallbackProvider: string;
  autoFallbackOn429: boolean;
  monthlyBudgetLimitUsd: number;
  warningThresholdPercent: number;
  updatedBy: string;
  updatedAt: string;
}

export interface SaveAiGovernancePolicyPayload {
  primaryProvider: string;
  fallbackProvider: string;
  autoFallbackOn429: boolean;
  monthlyBudgetLimitUsd: number;
  warningThresholdPercent: number;
}

export interface AdminOperationsOverviewDto {
  periodDays: number;
  totalShopsCount: number;
  healthyShopsCount: number;
  expiringOrExpiredShopsCount: number;
  rateLimitedShopsCount: number;
  totalAiRequests: number;
  totalAiTokens: number;
  periodCostUsd: number;
  periodCostTry: number;
  budgetUtilizationPercent: number;
  isBudgetWarning: boolean;
  isBudgetExceeded: boolean;
  shops: ShopHealthItemDto[];
  aiProviders: AiProviderMetricsDto[];
  aiModules: AiModuleCostDto[];
  aiPolicy: AiGovernancePolicyDto;
  generatedAt: string;
}

@Injectable({ providedIn: 'root' })
export class AdminOperationsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/admin/operations`;

  getOverview(days = 30): Observable<AdminOperationsOverviewDto> {
    const params = new HttpParams().set('days', String(days));
    return this.http.get<AdminOperationsOverviewDto>(`${this.baseUrl}/overview`, { params });
  }

  refreshShopToken(shopId: string): Observable<{ shopId: string; expiresAt: string }> {
    return this.http.post<{ shopId: string; expiresAt: string }>(
      `${this.baseUrl}/shops/${encodeURIComponent(shopId)}/refresh-token`,
      {}
    );
  }

  forceSyncShop(shopId: string, daysBack = 7): Observable<any> {
    const params = new HttpParams().set('daysBack', String(daysBack));
    return this.http.post<any>(
      `${this.baseUrl}/shops/${encodeURIComponent(shopId)}/force-sync`,
      {},
      { params }
    );
  }

  saveAiGovernancePolicy(payload: SaveAiGovernancePolicyPayload): Observable<AiGovernancePolicyDto> {
    return this.http.put<AiGovernancePolicyDto>(`${this.baseUrl}/ai-governance`, payload);
  }
}
