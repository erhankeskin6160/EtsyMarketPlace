import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Observable, catchError, map, of, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EtsyApiService } from './etsy-api.service';

export type FeatureRolloutMode = 'Disabled' | 'AdminOnly' | 'Beta' | 'Public';

export interface FeatureFlagDto {
  key: string;
  displayName: string;
  category: string;
  description: string;
  rolloutMode: FeatureRolloutMode;
  betaUserIds: string[];
  betaShopIds: string[];
  updatedBy: string;
  updatedAt: string;
}

export interface UpdateFeatureFlagPayload {
  rolloutMode: FeatureRolloutMode;
  betaUserIds: string[];
  betaShopIds: string[];
}

@Injectable({ providedIn: 'root' })
export class FeatureFlagService {
  private readonly http = inject(HttpClient);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly apiBase = `${environment.apiBaseUrl}/api`;

  readonly flags = signal<Record<string, boolean>>({});
  readonly loaded = signal(false);

  private buildHeaders(): HttpHeaders {
    return new HttpHeaders({ 'X-Etsy-Shop-Id': this.etsyApi.activeShopId() });
  }

  loadMyFlags(): Observable<Record<string, boolean>> {
    return this.http
      .get<{ flags: Record<string, boolean> }>(`${this.apiBase}/features/me`, {
        headers: this.buildHeaders()
      })
      .pipe(
        map(res => res?.flags || {}),
        tap(mapObj => {
          this.flags.set(mapObj);
          this.loaded.set(true);
        }),
        catchError(() => {
          this.loaded.set(true);
          return of(this.flags());
        })
      );
  }

  ensureLoaded(): Observable<Record<string, boolean>> {
    if (this.loaded()) {
      return of(this.flags());
    }
    return this.loadMyFlags();
  }

  isEnabled(key: string, defaultWhenUnknown = true): boolean {
    const current = this.flags();
    if (Object.prototype.hasOwnProperty.call(current, key)) {
      return !!current[key];
    }
    return defaultWhenUnknown;
  }

  getAdminFlags(): Observable<FeatureFlagDto[]> {
    return this.http.get<FeatureFlagDto[]>(`${this.apiBase}/admin/feature-flags`);
  }

  updateAdminFlag(key: string, payload: UpdateFeatureFlagPayload): Observable<FeatureFlagDto> {
    return this.http
      .put<FeatureFlagDto>(`${this.apiBase}/admin/feature-flags/${encodeURIComponent(key)}`, payload)
      .pipe(
        tap(() => {
          this.loadMyFlags().subscribe();
        })
      );
  }
}
