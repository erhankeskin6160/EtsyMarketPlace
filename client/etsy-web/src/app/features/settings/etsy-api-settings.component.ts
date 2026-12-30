import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, DestroyRef, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-etsy-api-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t">
    <div class="settings-view">
      <!-- HEADER -->
      <div class="settings-header">
        <div class="header-left">
          <div class="icon-box">
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <circle cx="12" cy="12" r="3"></circle>
              <path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z"></path>
            </svg>
          </div>
          <div>
            <h1 class="page-title">{{ t('settings.etsyApi.title') }}</h1>
            <p class="page-subtitle">{{ t('settings.etsyApi.subtitle') }}</p>
          </div>
        </div>

        <div class="header-badge">
          <span>{{ t('settings.etsyApi.vdsBadge') }}</span>
        </div>
      </div>

      <!-- MAIN CARDS -->
      <div class="settings-grid">
        
        <!-- CARD 1: STORE CONNECTION & TOKEN HEALTH -->
        <div class="glass-card">
          <div class="card-head">
            <span class="card-label">{{ t('settings.etsyApi.connectionCard.title') }}</span>
            <span class="status-pill" [ngClass]="etsyApi.tokenStatus()">
              {{ etsyApi.tokenStatus() === 'connected' ? t('settings.etsyApi.connectionCard.statusConnected') : (etsyApi.tokenStatus() === 'expired' ? t('settings.etsyApi.connectionCard.statusExpired') : t('settings.etsyApi.connectionCard.statusDisconnected')) }}
            </span>
          </div>

          <div class="form-group">
            <label>{{ t('settings.etsyApi.connectionCard.shopIdLabel') }}</label>
            <div class="input-with-btn">
              <input type="text" [(ngModel)]="currentShopId" class="form-input font-bold" />
              <button class="btn-primary" (click)="saveShopId()">{{ t('settings.etsyApi.connectionCard.saveBtn') }}</button>
            </div>
          </div>

          <div class="token-health-box">
            <div class="health-row">
              <span class="h-label">{{ t('settings.etsyApi.connectionCard.tokenStatusLabel') }}</span>
              <span class="h-val" [ngClass]="etsyApi.tokenStatus() === 'connected' ? 'green' : 'amber'">
                {{ etsyApi.tokenDetails() }}
              </span>
            </div>
            <div class="health-row">
              <span class="h-label">{{ t('settings.etsyApi.connectionCard.expiresAtLabel') }}</span>
              <span class="h-val text-muted">
                {{ etsyApi.tokenExpiresAt() ? (etsyApi.tokenExpiresAt() | date:'medium') : t('settings.etsyApi.connectionCard.notSpecified') }}
              </span>
            </div>
            <div class="health-row">
              <span class="h-label">{{ t('settings.etsyApi.connectionCard.autoRefreshLabel') }}</span>
              <span class="h-val green">{{ t('settings.etsyApi.connectionCard.autoRefreshValue') }}</span>
            </div>
            <div class="health-row">
              <span class="h-label">{{ t('settings.etsyApi.connectionCard.scopesLabel') }}</span>
              <span class="h-val text-muted">listings_r, listings_w, transactions_r, shops_r, billing_r</span>
            </div>
          </div>

          <!-- DIRECT OAUTH CONNECT BUTTON -->
          <div class="direct-connect-banner">
            <div class="connect-info">
              <div class="connect-title">{{ t('settings.etsyApi.connectionCard.directConnectTitle') }}</div>
              <div class="connect-sub">{{ t('settings.etsyApi.connectionCard.directConnectSub') }}</div>
            </div>
            <button class="btn-direct-connect" [disabled]="isConnecting" (click)="connectWithEtsy()">
              {{ isConnecting ? t('settings.etsyApi.connectionCard.connectingBtn') : t('settings.etsyApi.connectionCard.connectBtn') }}
            </button>
          </div>

          <div class="btn-actions-row">
            <button class="btn-sync-token" [disabled]="isTestingToken" (click)="testEtsyToken()">
              {{ t('settings.etsyApi.connectionCard.checkStatusBtn') }}
            </button>
            <button class="btn-refresh-token" [disabled]="isRefreshingToken" (click)="tryRefreshToken()">
              {{ t('settings.etsyApi.connectionCard.refreshTokenBtn') }}
            </button>
            <button class="btn-toggle-manual" (click)="showManualCodeModal = !showManualCodeModal">
              {{ t('settings.etsyApi.connectionCard.pasteCodeBtn') }}
            </button>
            <a class="btn-connect-etsy" href="https://developers.etsy.com/documentation/essentials/authentication" target="_blank">
              {{ t('settings.etsyApi.connectionCard.etsyGuideBtn') }}
            </a>
          </div>

          <!-- MANUAL CODE EXCHANGE BOX -->
          <div *ngIf="showManualCodeModal" class="manual-code-box">
            <div class="manual-code-head">
              <span>{{ t('settings.etsyApi.connectionCard.manualCodeHead') }}</span>
              <button class="btn-close-sm" (click)="showManualCodeModal = false">✕</button>
            </div>
            <div class="input-with-btn">
              <input type="text" [(ngModel)]="manualAuthCode" [placeholder]="t('settings.etsyApi.connectionCard.manualCodePlaceholder')" class="form-input font-mono" />
              <button class="btn-primary" [disabled]="!manualAuthCode.trim() || isExchangingCode" (click)="submitManualCode()">
                {{ isExchangingCode ? t('settings.etsyApi.connectionCard.verifyingBtn') : t('settings.etsyApi.connectionCard.exchangeBtn') }}
              </button>
            </div>
          </div>
        </div>

        <!-- CARD 2: LIVE USD/TRY EXCHANGE RATE API -->
        <div class="glass-card">
          <div class="card-head">
            <span class="card-label">{{ t('settings.etsyApi.rateCard.title') }}</span>
            <span class="status-pill live">{{ t('settings.etsyApi.rateCard.liveBadge') }}</span>
          </div>

          <p class="card-desc">
            {{ t('settings.etsyApi.rateCard.desc') }}
          </p>

          <div class="rate-display-box">
            <span class="rate-large">1 USD = {{ etsyApi.exchangeRate() }} ₺ TRY</span>
            <span class="rate-source">{{ t('settings.etsyApi.rateCard.source') }}</span>
          </div>

          <div class="form-group">
            <label>{{ t('settings.etsyApi.rateCard.manualLabel') }}</label>
            <div class="input-with-btn">
              <input type="number" step="0.01" [(ngModel)]="manualRate" class="form-input" />
              <button class="btn-primary" (click)="applyManualRate()">{{ t('settings.etsyApi.rateCard.applyBtn') }}</button>
            </div>
          </div>

          <button class="btn-fetch-live" (click)="fetchFreshRate()">
            {{ t('settings.etsyApi.rateCard.fetchLiveBtn') }}
          </button>
        </div>

        <!-- CARD 3: ETSY DEVELOPER API CREDENTIALS (SUNUCU TARAFINDAN GIZLI YONETILIR - KULLANICI ARAYUZUNDE GOSTERILMEZ) -->

      </div>

      <!-- TOAST -->
      <div *ngIf="toastMessage" class="toast-card" [ngClass]="toastType">
        {{ toastMessage }}
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .settings-view {
      padding: 24px;
      background: var(--bg-canvas);
      color: var(--text-secondary);
      min-height: calc(100dvh - 70px);
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 20px;
    }
    .settings-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .header-left {
      display: flex;
      align-items: center;
      gap: 14px;
    }
    .icon-box {
      width: 44px;
      height: 44px;
      border-radius: 12px;
      background: linear-gradient(135deg, rgba(99, 102, 241, 0.2), rgba(168, 85, 247, 0.2));
      border: 1px solid rgba(99, 102, 241, 0.4);
      display: flex;
      align-items: center;
      justify-content: center;
      color: #818cf8;
    }
    .page-title {
      font-size: 1.35rem;
      font-weight: 700;
      margin: 0;
      color: var(--text-primary);
    }
    .page-subtitle {
      font-size: 0.82rem;
      color: var(--text-muted);
      margin: 2px 0 0;
    }
    .header-badge span {
      background: rgba(16, 185, 129, 0.1);
      border: 1px solid rgba(16, 185, 129, 0.3);
      color: var(--status-success);
      padding: 6px 14px;
      border-radius: 20px;
      font-size: 0.8rem;
      font-weight: 600;
    }
    .settings-grid {
      display: grid;
      grid-template-columns: 1.15fr 0.85fr;
      gap: 20px;
    }
    .full-width {
      grid-column: 1 / -1;
    }
    .glass-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 16px;
      padding: 24px;
      display: flex;
      flex-direction: column;
      gap: 18px;
    }
    .card-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .card-label {
      font-size: 0.95rem;
      font-weight: 700;
      color: var(--text-primary);
      letter-spacing: 0.01em;
    }
    .status-pill {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 4px 10px;
      border-radius: 20px;
      text-transform: uppercase;
      letter-spacing: 0.05em;
    }
    .status-pill.connected {
      background: rgba(16, 185, 129, 0.15);
      color: var(--status-success);
      border: 1px solid rgba(16, 185, 129, 0.4);
    }
    .status-pill.expired {
      background: rgba(245, 158, 11, 0.15);
      color: var(--status-warning);
      border: 1px solid rgba(245, 158, 11, 0.4);
    }
    .status-pill.missing, .status-pill.error {
      background: rgba(239, 68, 68, 0.15);
      color: var(--status-danger);
      border: 1px solid rgba(239, 68, 68, 0.4);
    }
    .status-pill.live {
      background: rgba(59, 130, 246, 0.15);
      color: #60a5fa;
      border: 1px solid rgba(59, 130, 246, 0.3);
    }
    .status-pill.active-pill {
      background: rgba(139, 92, 246, 0.15);
      color: #a78bfa;
      border: 1px solid rgba(139, 92, 246, 0.3);
    }
    .card-desc {
      font-size: 0.84rem;
      color: var(--text-muted);
      line-height: 1.5;
      margin: 0;
    }
    .form-group {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .form-group label {
      font-size: 0.8rem;
      font-weight: 600;
      color: var(--text-secondary);
    }
    .font-mono {
      font-family: monospace;
      letter-spacing: 0.02em;
    }
    .input-with-btn {
      display: flex;
      gap: 8px;
    }
    .form-input {
      flex: 1;
      background: var(--bg-input);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 9px 14px;
      color: var(--text-primary);
      font-size: 0.88rem;
      outline: none;
      transition: all 0.2s;
    }
    .form-input:focus {
      border-color: var(--accent-brand);
      box-shadow: 0 0 0 2px rgba(99, 102, 241, 0.25);
    }
    .secret-wrapper {
      display: flex;
      position: relative;
    }
    .secret-wrapper .form-input {
      padding-right: 44px;
    }
    .btn-eye {
      position: absolute;
      right: 8px;
      top: 50%;
      transform: translateY(-50%);
      background: none;
      border: none;
      color: var(--text-muted);
      cursor: pointer;
      font-size: 1rem;
      padding: 4px;
    }
    .hint-text {
      font-size: 0.74rem;
      color: var(--text-muted);
      margin-top: 2px;
    }
    .btn-primary {
      background: var(--accent-brand);
      color: white;
      border: none;
      padding: 9px 18px;
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
      white-space: nowrap;
    }
    .btn-primary:hover:not(:disabled) {
      filter: brightness(1.1);
      transform: translateY(-1px);
    }
    .btn-primary:disabled {
      opacity: 0.5;
      cursor: not-allowed;
    }
    .token-health-box {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 14px 16px;
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .health-row {
      display: flex;
      justify-content: space-between;
      font-size: 0.82rem;
    }
    .h-label {
      color: var(--text-muted);
    }
    .h-val.green {
      color: var(--status-success);
      font-weight: 600;
    }
    .h-val.amber {
      color: var(--status-warning);
      font-weight: 600;
    }
    .text-muted {
      color: var(--text-secondary);
    }

    /* DIRECT CONNECT BANNER */
    .direct-connect-banner {
      background: linear-gradient(135deg, rgba(234, 88, 12, 0.12), rgba(99, 102, 241, 0.12));
      border: 1px solid rgba(234, 88, 12, 0.35);
      border-radius: 12px;
      padding: 14px 16px;
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 16px;
    }
    .connect-title {
      font-size: 0.92rem;
      font-weight: 700;
      color: var(--accent-brand);
    }
    .connect-sub {
      font-size: 0.77rem;
      color: var(--text-secondary);
      margin-top: 3px;
    }
    .btn-direct-connect {
      background: var(--accent-brand);
      color: white;
      border: none;
      padding: 10px 20px;
      border-radius: 8px;
      font-size: 0.86rem;
      font-weight: 700;
      cursor: pointer;
      white-space: nowrap;
      box-shadow: 0 4px 14px rgba(234, 88, 12, 0.35);
      transition: all 0.2s;
    }
    .btn-direct-connect:hover:not(:disabled) {
      filter: brightness(1.1);
      transform: translateY(-2px);
      box-shadow: 0 6px 20px rgba(234, 88, 12, 0.5);
    }

    .btn-actions-row {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }
    .btn-sync-token {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 8px 14px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-sync-token:hover:not(:disabled) {
      background: var(--bg-surface-hover);
    }
    .btn-refresh-token {
      background: var(--accent-brand);
      border: none;
      color: white;
      padding: 8px 14px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-refresh-token:hover:not(:disabled) {
      filter: brightness(1.1);
    }
    .btn-toggle-manual {
      background: rgba(147, 51, 234, 0.2);
      border: 1px solid rgba(147, 51, 234, 0.4);
      color: #c084fc;
      padding: 8px 14px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
    }
    .btn-connect-etsy {
      background: rgba(245, 158, 11, 0.1);
      border: 1px solid rgba(245, 158, 11, 0.3);
      color: var(--status-warning);
      padding: 8px 14px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      text-decoration: none;
      display: inline-flex;
      align-items: center;
      transition: all 0.2s;
    }
    .manual-code-box {
      background: var(--bg-surface);
      border: 1px solid rgba(147, 51, 234, 0.4);
      border-radius: 10px;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 10px;
      animation: fadeIn 0.25s ease;
    }
    .manual-code-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      font-size: 0.8rem;
      color: #c084fc;
      font-weight: 600;
    }
    .btn-close-sm {
      background: none;
      border: none;
      color: var(--text-muted);
      cursor: pointer;
      font-size: 0.9rem;
    }

    /* CARD 2: EXCHANGE RATE */
    .rate-display-box {
      background: linear-gradient(135deg, rgba(16, 185, 129, 0.08), rgba(59, 130, 246, 0.08));
      border: 1px solid rgba(16, 185, 129, 0.25);
      border-radius: 12px;
      padding: 18px;
      text-align: center;
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .rate-large {
      font-size: 1.5rem;
      font-weight: 800;
      color: var(--status-success);
      letter-spacing: -0.01em;
    }
    .rate-source {
      font-size: 0.72rem;
      color: var(--text-muted);
    }
    .btn-fetch-live {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 10px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }

    /* CARD 3: CREDENTIALS */
    .credentials-grid {
      display: grid;
      grid-template-columns: 1fr 1fr 1fr;
      gap: 16px;
    }
    .credentials-actions {
      display: flex;
      align-items: center;
      gap: 16px;
      margin-top: 6px;
    }
    .btn-primary-lg {
      background: var(--accent-brand);
      color: white;
      border: none;
      padding: 11px 24px;
      border-radius: 8px;
      font-size: 0.88rem;
      font-weight: 700;
      cursor: pointer;
      transition: all 0.2s;
      box-shadow: 0 4px 14px rgba(99, 102, 241, 0.35);
    }
    .btn-primary-lg:hover:not(:disabled) {
      filter: brightness(1.1);
      transform: translateY(-1px);
    }
    .btn-secondary-link {
      font-size: 0.82rem;
      color: #818cf8;
      text-decoration: none;
      font-weight: 600;
    }
    .btn-secondary-link:hover {
      text-decoration: underline;
    }

    /* TOAST */
    .toast-card {
      position: fixed;
      bottom: 24px;
      right: 24px;
      padding: 12px 20px;
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
      box-shadow: var(--shadow-sm);
      animation: fadeIn 0.3s ease;
      z-index: 9999;
      max-width: 480px;
    }
    .toast-card.success {
      background: rgba(6, 78, 59, 0.95);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
    }
    .toast-card.warning {
      background: rgba(120, 53, 15, 0.95);
      border: 1px solid rgba(245, 158, 11, 0.4);
      color: #fde68a;
    }
    .toast-card.error {
      background: rgba(127, 29, 29, 0.95);
      border: 1px solid rgba(239, 68, 68, 0.4);
      color: #fca5a5;
    }
    @keyframes fadeIn {
      from { opacity: 0; transform: translateY(-4px); }
      to { opacity: 1; transform: translateY(0); }
    }
    @media (max-width: 1024px) {
      .settings-grid { grid-template-columns: 1fr; }
      .credentials-grid { grid-template-columns: 1fr; }
      .direct-connect-banner { flex-direction: column; align-items: flex-start; }
    }
    @media (max-width: 767.98px) {
      .shops-grid,
      .actions-row {
        grid-template-columns: 1fr !important;
        flex-direction: column;
        align-items: stretch;
      }
    }
  `]
})
export class EtsyApiSettingsComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  currentShopId = '';
  manualRate = 49.12;

  // Etsy Developer Credentials
  keystring = '';
  sharedSecret = '';
  redirectUri = 'http://localhost:4200/settings/etsy-api';
  showSecret = false;
  isSavingCredentials = false;

  // Direct OAuth & PKCE
  isConnecting = false;
  isTestingToken = false;
  isRefreshingToken = false;
  isExchangingCode = false;

  // Manual code paste
  showManualCodeModal = false;
  manualAuthCode = '';

  // Toast
  toastMessage = '';
  toastType: 'success' | 'warning' | 'error' = 'success';

  constructor(
    public etsyApi: EtsyApiService,
    private http: HttpClient,
    private route: ActivatedRoute,
    private router: Router
  ) {}

  ngOnInit(): void {
    this.currentShopId = this.etsyApi.activeShopId();
    this.manualRate = this.etsyApi.exchangeRate();

    // Default redirectUri based on current window origin
    if (typeof window !== 'undefined' && window.location?.origin) {
      this.redirectUri = `${window.location.origin}/settings/etsy-api`;
    }

    // Load saved credentials from VDS SQLite only if a shop is selected
    if (this.currentShopId.trim()) {
      this.loadSavedCredentials();
    }

    // Check if redirected from Etsy with ?code=...
    this.route.queryParams.pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe(params => {
      const code = params['code'];
      const state = params['state'];
      if (code) {
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.codeDetected'), 'warning');
        // Clean URL to prevent re-triggering
        this.router.navigate([], { queryParams: {}, replaceUrl: true });
        this.performExchange(code, state);
      }
    });
  }

  loadSavedCredentials(): void {
    this.etsyApi.getEtsyCredentials(this.currentShopId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        if (res) {
          if (res.keystringMasked && !res.keystringMasked.includes('****')) {
            this.keystring = res.keystringMasked;
          }
          if (res.secretMasked && !res.secretMasked.includes('****')) {
            this.sharedSecret = res.secretMasked;
          }
          if (res.redirectUri) {
            const saved = res.redirectUri.trim();
            const isSavedLocal = /^https?:\/\/(localhost|127\.0\.0\.1)(:|\/|$)/i.test(saved);
            if (!isSavedLocal || this.isLocalOrigin()) {
              this.redirectUri = saved;
            }
          }
        }
      },
      error: () => {
        // Fallback to defaults already set
      }
    });
  }

  saveCredentials(): void {
    if (!this.keystring.trim()) {
      this.showToast(this.transloco.translate('settings.etsyApi.toasts.invalidKeystring'), 'error');
      return;
    }

    this.isSavingCredentials = true;
    this.etsyApi.saveEtsyCredentials({
      shopId: this.currentShopId,
      keystring: this.keystring.trim(),
      sharedSecret: this.sharedSecret.trim(),
      redirectUri: this.redirectUri.trim()
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.isSavingCredentials = false;
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.credentialsSaved'), 'success');
      },
      error: (err) => {
        this.isSavingCredentials = false;
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.credentialsSaveFailed', { error: err.error?.error || err.message }), 'error');
      }
    });
  }

  connectWithEtsy(): void {
    this.isConnecting = true;
    const callbackRedirectUri = this.resolveCallbackRedirectUri();
    this.redirectUri = callbackRedirectUri;
    this.etsyApi.getEtsyConnectUrl(this.currentShopId, callbackRedirectUri).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isConnecting = false;
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.redirectingToEtsy'), 'success');
        // Open authorization in new tab/window so user stays logged in
        window.open(res.url, '_blank');
        this.showManualCodeModal = true;
      },
      error: (err) => {
        this.isConnecting = false;
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.connectUrlFailed', { error: err.error?.error || err.message }), 'error');
      }
    });
  }

  submitManualCode(): void {
    if (!this.manualAuthCode.trim()) return;

    let code = this.manualAuthCode.trim();
    let state = '';

    // If user pasted full callback URL
    if (code.includes('code=')) {
      try {
        const urlObj = new URL(code.startsWith('http') ? code : `http://dummy.com/${code}`);
        code = urlObj.searchParams.get('code') || code;
        state = urlObj.searchParams.get('state') || '';
      } catch {
        const m = code.match(/code=([^&]+)/);
        if (m) code = m[1];
      }
    }

    this.performExchange(code, state);
  }

  private performExchange(code: string, state?: string): void {
    this.isExchangingCode = true;
    this.etsyApi.exchangeEtsyCode({
      shopId: this.currentShopId,
      code,
      state: state || undefined,
      redirectUri: this.resolveCallbackRedirectUri()
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isExchangingCode = false;
        this.showManualCodeModal = false;
        this.manualAuthCode = '';
        this.etsyApi.verifyApiConnection();
        this.showToast('🎉 ' + (res.message || this.transloco.translate('settings.etsyApi.toasts.oauthCompleted')), 'success');
      },
      error: (err) => {
        this.isExchangingCode = false;
        const msg = err.error?.message || this.transloco.translate('settings.etsyApi.toasts.codeExchangeFailed');
        this.showToast('⚠️ ' + msg, 'error');
      }
    });
  }

  private isLocalOrigin(): boolean {
    if (typeof window === 'undefined' || !window.location?.hostname) return true;
    const host = window.location.hostname.toLowerCase();
    return host === 'localhost' || host === '127.0.0.1';
  }

  private resolveCallbackRedirectUri(): string {
    if (typeof window !== 'undefined' && window.location?.origin) {
      const originCallback = `${window.location.origin}/settings/etsy-api`;
      if (!this.isLocalOrigin()) {
        return originCallback;
      }
      const trimmed = this.redirectUri.trim();
      return trimmed || originCallback;
    }
    return this.redirectUri.trim();
  }

  saveShopId(): void {
    if (this.currentShopId.trim()) {
      this.etsyApi.activeShopId.set(this.currentShopId.trim());
      this.etsyApi.verifyApiConnection();
      this.loadSavedCredentials();
      this.showToast(this.transloco.translate('settings.etsyApi.toasts.shopIdSaved', { shopId: this.currentShopId }), 'success');
    }
  }

  applyManualRate(): void {
    if (this.manualRate > 0) {
      this.etsyApi.setExchangeRate(this.manualRate);
      this.showToast(this.transloco.translate('settings.etsyApi.toasts.rateUpdated', { rate: this.manualRate }), 'success');
    }
  }

  fetchFreshRate(): void {
    this.etsyApi.fetchLiveExchangeRate();
    this.showToast(this.transloco.translate('settings.etsyApi.toasts.liveRateRefreshed'), 'success');
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.manualRate = this.etsyApi.exchangeRate();
    }, 2500);
  }

  testEtsyToken(): void {
    this.isTestingToken = true;
    this.etsyApi.checkTokenStatus(this.currentShopId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isTestingToken = false;
        this.etsyApi.verifyApiConnection();
        if (res.exists && !res.isExpired) {
          this.showToast(this.transloco.translate('settings.etsyApi.toasts.tokenValid', { shopId: res.shopId }), 'success');
        } else if (res.exists && res.isExpired) {
          this.showToast(this.transloco.translate('settings.etsyApi.toasts.tokenExpired'), 'warning');
        } else {
          this.showToast(this.transloco.translate('settings.etsyApi.toasts.tokenMissing', { shopId: this.currentShopId }), 'error');
        }
      },
      error: () => {
        this.isTestingToken = false;
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.vdsUnreachable'), 'error');
      }
    });
  }

  tryRefreshToken(): void {
    this.isRefreshingToken = true;
    this.etsyApi.refreshToken(this.currentShopId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isRefreshingToken = false;
        this.etsyApi.verifyApiConnection();
        this.showToast(`✅ ${res.message || this.transloco.translate('settings.etsyApi.toasts.tokenRefreshed')}`, 'success');
      },
      error: (err) => {
        this.isRefreshingToken = false;
        this.etsyApi.verifyApiConnection();
        const msg = err.error?.message || this.transloco.translate('settings.etsyApi.toasts.tokenRefreshFailed');
        this.showToast(this.transloco.translate('settings.etsyApi.toasts.tokenRefreshHint', { message: msg }), 'warning');
      }
    });
  }

  private showToast(msg: string, type: 'success' | 'warning' | 'error'): void {
    this.toastMessage = msg;
    this.toastType = type;
    scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.toastMessage === msg) this.toastMessage = '';
    }, 6000);
  }
}
