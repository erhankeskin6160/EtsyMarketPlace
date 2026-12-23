import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, catchError, of, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EtsyApiService } from './etsy-api.service';

export interface PublicSystemStateDto {
  maintenanceModeEnabled: boolean;
  maintenanceMessage: string;
  showAnnouncement: boolean;
  announcementMessage: string;
  announcementSeverity: 'info' | 'warning' | 'success' | 'danger' | string;
  announcementEndsAt?: string | null;
}

export interface SystemGovernanceDto {
  maintenanceModeEnabled: boolean;
  maintenanceMessage: string;
  announcementEnabled: boolean;
  announcementMessage: string;
  announcementSeverity: 'info' | 'warning' | 'success' | 'danger' | string;
  announcementStartsAt?: string | null;
  announcementEndsAt?: string | null;
  updatedBy: string;
  updatedAt: string;
}

export interface SaveSystemGovernancePayload {
  maintenanceModeEnabled: boolean;
  maintenanceMessage: string;
  announcementEnabled: boolean;
  announcementMessage: string;
  announcementSeverity: string;
  announcementStartsAt?: string | null;
  announcementEndsAt?: string | null;
}

export interface ImpersonationContextDto {
  userId: string;
  username: string;
  email: string;
  role: string;
  assignedShopIds: string[];
  subscriptionPlanId?: string | null;
  monthlyAiTokenQuota: number;
  readOnly: boolean;
  startedAt: string;
}

export interface SupportTicketDto {
  id: string;
  userId: string;
  username: string;
  shopId: string;
  pageRoute: string;
  category: string;
  subject: string;
  message: string;
  status: 'Open' | 'InProgress' | 'Resolved' | string;
  adminNote?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface CreateSupportTicketPayload {
  shopId?: string;
  pageRoute?: string;
  category: string;
  subject: string;
  message: string;
}

@Injectable({ providedIn: 'root' })
export class EnterpriseService {
  private readonly http = inject(HttpClient);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly apiBase = `${environment.apiBaseUrl}/api`;

  readonly publicState = signal<PublicSystemStateDto | null>(null);
  readonly announcementDismissed = signal(false);
  readonly impersonatedUser = signal<ImpersonationContextDto | null>(null);
  readonly isReadOnlyImpersonating = computed(() => this.impersonatedUser() !== null);

  private previousShopId: string | null = null;

  loadPublicState(): Observable<PublicSystemStateDto | null> {
    return this.http.get<PublicSystemStateDto>(`${this.apiBase}/system/public-state`).pipe(
      tap(state => this.publicState.set(state)),
      catchError(() => of(null))
    );
  }

  dismissAnnouncement(): void {
    this.announcementDismissed.set(true);
  }

  submitSupportTicket(payload: CreateSupportTicketPayload): Observable<SupportTicketDto> {
    return this.http.post<SupportTicketDto>(`${this.apiBase}/support/tickets`, payload);
  }

  getGovernance(): Observable<SystemGovernanceDto> {
    return this.http.get<SystemGovernanceDto>(`${this.apiBase}/admin/enterprise/governance`);
  }

  saveGovernance(payload: SaveSystemGovernancePayload): Observable<SystemGovernanceDto> {
    return this.http.put<SystemGovernanceDto>(`${this.apiBase}/admin/enterprise/governance`, payload).pipe(
      tap(() => {
        this.announcementDismissed.set(false);
        this.loadPublicState().subscribe();
      })
    );
  }

  startReadOnlyImpersonation(userId: string): Observable<ImpersonationContextDto> {
    return this.http
      .post<ImpersonationContextDto>(`${this.apiBase}/admin/enterprise/impersonate/${encodeURIComponent(userId)}`, {})
      .pipe(
        tap(ctx => {
          this.previousShopId = this.etsyApi.activeShopId();
          this.impersonatedUser.set(ctx);
          if (ctx.assignedShopIds && ctx.assignedShopIds.length > 0) {
            this.etsyApi.switchShop(ctx.assignedShopIds[0]);
          }
        })
      );
  }

  stopImpersonation(): void {
    this.impersonatedUser.set(null);
    if (this.previousShopId) {
      this.etsyApi.switchShop(this.previousShopId);
      this.previousShopId = null;
    }
  }

  forceLogoutUser(userId: string): Observable<{ userId: string; username: string; revokedAt: string }> {
    return this.http.post<{ userId: string; username: string; revokedAt: string }>(
      `${this.apiBase}/admin/enterprise/users/${encodeURIComponent(userId)}/force-logout`,
      {}
    );
  }

  getSupportTickets(): Observable<SupportTicketDto[]> {
    return this.http.get<SupportTicketDto[]>(`${this.apiBase}/admin/enterprise/tickets`);
  }

  updateSupportTicket(ticketId: string, status: string, adminNote?: string): Observable<SupportTicketDto> {
    return this.http.put<SupportTicketDto>(
      `${this.apiBase}/admin/enterprise/tickets/${encodeURIComponent(ticketId)}`,
      { status, adminNote: adminNote ?? null }
    );
  }
}
