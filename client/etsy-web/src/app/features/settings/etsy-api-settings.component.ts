import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  signal
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { AuthService } from '../../core/services/auth.service';
import { SubscriptionService } from '../../core/services/subscription.service';
import { EtsyConnectedShopDto } from '../../core/models/etsy.models';
import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-etsy-api-settings',
  standalone: true,
  imports: [CommonModule, RouterModule, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t; prefix: 'settings.etsyApi'">
      <div class="shops-page">
        <!-- PAGE HEADER -->
        <header class="page-header">
          <div class="header-copy">
            <div class="header-icon" aria-hidden="true">
              <i class="fa-solid fa-store"></i>
            </div>
            <div>
              <h1 class="page-title">{{ t('title') }}</h1>
              <p class="page-subtitle">{{ t('subtitle') }}</p>
            </div>
          </div>

          <div class="header-meta">
            <span class="secure-pill">
              <i class="fa-solid fa-shield-halved" aria-hidden="true"></i>
              <span>{{ t('secureBadge') }}</span>
            </span>

            @if (authService.isAdmin()) {
              <span class="quota-pill">
                <i class="fa-solid fa-infinity" aria-hidden="true"></i>
                <span>{{ t('quotaUnlimited') }}</span>
              </span>
            } @else if (maxShops() > 0) {
              <span class="quota-pill tabular-nums" [class.quota-full]="isQuotaReached()">
                <i class="fa-solid fa-layer-group" aria-hidden="true"></i>
                <span>{{ t('quotaLabel', { used: connectedCount(), max: maxShops() }) }}</span>
              </span>
            }
          </div>
        </header>

        <!-- OAUTH CALLBACK PROCESSING STATE -->
        @if (isExchangingCode()) {
          <section class="state-banner connecting" role="status" aria-live="polite">
            <div class="spinner-ring" aria-hidden="true"></div>
            <div>
              <h2>{{ t('exchangingTitle') }}</h2>
              <p>{{ t('exchangingSubtitle') }}</p>
            </div>
          </section>
        }

        <!-- JUST CONNECTED SUCCESS BANNER -->
        @if (justConnectedShopName()) {
          <section class="state-banner success" role="status" aria-live="polite">
            <div class="banner-icon success" aria-hidden="true">
              <i class="fa-solid fa-circle-check"></i>
            </div>
            <div class="banner-copy">
              <h2>{{ t('connectedSuccessTitle') }}</h2>
              <p>{{ t('connectedSuccessDesc', { shopName: justConnectedShopName() }) }}</p>
            </div>
            <a routerLink="/dashboard" class="btn-primary">
              <span>{{ t('goToDashboardBtn') }}</span>
              <i class="fa-solid fa-arrow-right" aria-hidden="true"></i>
            </a>
          </section>
        }

        <!-- INLINE ERROR BANNER -->
        @if (errorBanner()) {
          <section class="state-banner error" role="alert">
            <div class="banner-icon error" aria-hidden="true">
              <i class="fa-solid fa-circle-exclamation"></i>
            </div>
            <div class="banner-copy">
              <p>{{ errorBanner() }}</p>
            </div>
            <button type="button" class="btn-ghost-sm" (click)="errorBanner.set(null)" aria-label="Kapat">
              <i class="fa-solid fa-xmark" aria-hidden="true"></i>
            </button>
          </section>
        }

        <!-- MAIN CONTENT: EMPTY ONBOARDING OR CONNECTED SHOPS -->
        @if (connectedShops().length === 0 && !isExchangingCode()) {
          <section class="onboarding-card">
            <div class="onboarding-head">
              <div class="onboarding-badge" aria-hidden="true">
                <i class="fa-solid fa-plug-circle-bolt"></i>
              </div>
              <h2>{{ t('empty.title') }}</h2>
              <p>{{ t('empty.subtitle') }}</p>
            </div>

            <div class="steps-grid">
              <article class="step-item">
                <span class="step-num">01</span>
                <h3>{{ t('empty.step1Title') }}</h3>
                <p>{{ t('empty.step1Desc') }}</p>
              </article>
              <article class="step-item">
                <span class="step-num">02</span>
                <h3>{{ t('empty.step2Title') }}</h3>
                <p>{{ t('empty.step2Desc') }}</p>
              </article>
              <article class="step-item">
                <span class="step-num">03</span>
                <h3>{{ t('empty.step3Title') }}</h3>
                <p>{{ t('empty.step3Desc') }}</p>
              </article>
            </div>

            <div class="onboarding-cta">
              <button
                type="button"
                class="btn-etsy-connect"
                [disabled]="isConnecting()"
                (click)="connectWithEtsy()">
                <i class="fa-solid fa-store" aria-hidden="true"></i>
                <span>{{ isConnecting() ? t('connectingBtn') : t('connectNewBtn') }}</span>
                <i class="fa-solid fa-arrow-right" aria-hidden="true"></i>
              </button>
              <p class="security-note">
                <i class="fa-solid fa-lock" aria-hidden="true"></i>
                <span>{{ t('securityNote') }}</span>
              </p>
            </div>
          </section>
        } @else if (connectedShops().length > 0) {
          <section class="connected-section">
            <div class="section-bar">
              <h2>{{ t('shopsList.title') }}</h2>

              <div class="section-actions">
                @if (isQuotaReached() && !authService.isAdmin()) {
                  <a routerLink="/settings/subscription" class="btn-secondary">
                    <i class="fa-solid fa-arrow-up-right-from-square" aria-hidden="true"></i>
                    <span>{{ t('upgradeQuotaBtn') }}</span>
                  </a>
                } @else {
                  <button
                    type="button"
                    class="btn-primary"
                    [disabled]="isConnecting()"
                    (click)="connectWithEtsy()">
                    <i class="fa-solid fa-plus" aria-hidden="true"></i>
                    <span>{{ isConnecting() ? t('connectingBtn') : t('connectAnotherBtn') }}</span>
                  </button>
                }
              </div>
            </div>

            @if (isQuotaReached() && !authService.isAdmin()) {
              <div class="quota-notice">
                <i class="fa-solid fa-circle-info" aria-hidden="true"></i>
                <span>{{ t('quotaReachedHint') }}</span>
              </div>
            }

            <div class="shops-grid">
              @for (shop of connectedShops(); track shop.shopId) {
                <article class="shop-card" [class.is-active]="shop.shopId === etsyApi.activeShopId()">
                  <div class="shop-card-head">
                    <div class="shop-identity">
                      <div class="shop-avatar" aria-hidden="true">
                        <i class="fa-solid fa-store"></i>
                      </div>
                      <div class="shop-titles">
                        <h3>{{ shop.shopName || shop.shopId }}</h3>
                        <span class="shop-meta-line">
                          <i class="fa-solid fa-rotate" aria-hidden="true"></i>
                          {{ t('shopsList.renewsAuto') }}
                        </span>
                      </div>
                    </div>

                    <div class="shop-badges">
                      @if (shop.shopId === etsyApi.activeShopId()) {
                        <span class="badge-active">{{ t('shopsList.activeBadge') }}</span>
                      }
                      <span class="badge-status" [class.ok]="!shop.isExpired" [class.warn]="shop.isExpired">
                        {{ shop.isExpired ? t('shopsList.statusExpired') : t('shopsList.statusConnected') }}
                      </span>
                    </div>
                  </div>

                  <div class="shop-card-actions">
                    @if (shop.shopId !== etsyApi.activeShopId()) {
                      <button type="button" class="btn-secondary" (click)="selectShop(shop)">
                        <i class="fa-solid fa-check" aria-hidden="true"></i>
                        <span>{{ t('shopsList.setActiveBtn') }}</span>
                      </button>
                    }

                    @if (shop.isExpired) {
                      <button
                        type="button"
                        class="btn-primary"
                        [disabled]="isConnecting()"
                        (click)="connectWithEtsy(shop.shopId)">
                        <i class="fa-solid fa-plug" aria-hidden="true"></i>
                        <span>{{ t('shopsList.reconnectBtn') }}</span>
                      </button>
                    } @else {
                      <button
                        type="button"
                        class="btn-ghost"
                        [disabled]="refreshingShopId() === shop.shopId"
                        (click)="refreshShopToken(shop)">
                        <i class="fa-solid fa-arrows-rotate" [class.fa-spin]="refreshingShopId() === shop.shopId" aria-hidden="true"></i>
                        <span>{{ refreshingShopId() === shop.shopId ? t('shopsList.refreshingBtn') : t('shopsList.refreshBtn') }}</span>
                      </button>
                    }

                    @if (confirmingDisconnectId() === shop.shopId) {
                      <div class="disconnect-confirm-group">
                        <button
                          type="button"
                          class="btn-danger"
                          [disabled]="disconnectingShopId() === shop.shopId"
                          (click)="disconnectShop(shop)">
                          {{ t('shopsList.confirmDisconnectBtn') }}
                        </button>
                        <button
                          type="button"
                          class="btn-ghost"
                          (click)="confirmingDisconnectId.set(null)">
                          {{ t('shopsList.cancelBtn') }}
                        </button>
                      </div>
                    } @else {
                      <button
                        type="button"
                        class="btn-danger-outline"
                        (click)="confirmingDisconnectId.set(shop.shopId)">
                        <i class="fa-solid fa-link-slash" aria-hidden="true"></i>
                        <span>{{ t('shopsList.disconnectBtn') }}</span>
                      </button>
                    }
                  </div>
                </article>
              }
            </div>

            <p class="security-note footer-note">
              <i class="fa-solid fa-lock" aria-hidden="true"></i>
              <span>{{ t('securityNote') }}</span>
            </p>
          </section>
        }

        @if (toastMessage()) {
          <div class="toast-banner" [class.error]="toastType() === 'error'" role="status">
            {{ toastMessage() }}
          </div>
        }
      </div>
    </ng-container>
  `,
  styles: [`
    :host {
      display: block;
    }
    .shops-page {
      padding: clamp(16px, 3vw, 28px);
      max-width: 1080px;
      margin-inline: auto;
      display: flex;
      flex-direction: column;
      gap: 20px;
      min-height: calc(100dvh - 70px);
    }
    h1, h2, h3 {
      text-wrap: balance;
    }
    p {
      text-wrap: pretty;
    }
    .tabular-nums {
      font-variant-numeric: tabular-nums;
    }
    .page-header {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
    }
    .header-copy {
      display: flex;
      align-items: center;
      gap: 14px;
    }
    .header-icon {
      width: 44px;
      height: 44px;
      border-radius: 12px;
      background: rgba(249, 115, 22, 0.14);
      border: 1px solid rgba(249, 115, 22, 0.35);
      color: var(--etsy-orange);
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 1.15rem;
      flex-shrink: 0;
    }
    .page-title {
      font-size: 1.35rem;
      font-weight: 800;
      color: var(--text-main);
      margin: 0;
    }
    .page-subtitle {
      font-size: 0.86rem;
      color: var(--text-muted);
      margin: 3px 0 0;
    }
    .header-meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .secure-pill,
    .quota-pill {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      padding: 6px 12px;
      border-radius: 999px;
      font-size: 0.78rem;
      font-weight: 600;
      border: 1px solid var(--border-color);
      background: var(--bg-card);
      color: var(--text-secondary);
    }
    .secure-pill i {
      color: var(--success-color);
    }
    .quota-pill i {
      color: var(--etsy-orange);
    }
    .quota-pill.quota-full {
      border-color: rgba(245, 158, 11, 0.45);
      color: #fbbf24;
    }
    .state-banner {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 14px;
      padding: 16px 20px;
      border-radius: 12px;
      border: 1px solid var(--border-color);
      background: var(--bg-card);
    }
    .state-banner.connecting {
      border-color: rgba(249, 115, 22, 0.45);
    }
    .state-banner.success {
      border-color: rgba(16, 185, 129, 0.45);
      background: rgba(16, 185, 129, 0.08);
    }
    .state-banner.error {
      border-color: rgba(239, 68, 68, 0.45);
      background: rgba(239, 68, 68, 0.08);
    }
    .state-banner h2 {
      font-size: 0.98rem;
      font-weight: 700;
      color: var(--text-main);
      margin: 0 0 3px;
    }
    .state-banner p {
      font-size: 0.86rem;
      color: var(--text-secondary);
      margin: 0;
    }
    .banner-copy {
      flex: 1;
      min-width: 220px;
    }
    .banner-icon {
      font-size: 1.35rem;
      flex-shrink: 0;
    }
    .banner-icon.success { color: var(--success-color); }
    .banner-icon.error { color: var(--danger-color); }
    .spinner-ring {
      width: 26px;
      height: 26px;
      border-radius: 999px;
      border: 3px solid var(--border-color);
      border-top-color: var(--etsy-orange);
      animation: spin 0.8s linear infinite;
      flex-shrink: 0;
    }
    @keyframes spin {
      to { transform: rotate(360deg); }
    }
    .onboarding-card {
      background: var(--bg-card);
      border: 1px solid var(--border-color);
      border-radius: 16px;
      padding: clamp(24px, 4vw, 40px);
      display: flex;
      flex-direction: column;
      gap: 28px;
      box-shadow: var(--shadow-md);
    }
    .onboarding-head {
      text-align: center;
      max-width: 580px;
      margin-inline: auto;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 10px;
    }
    .onboarding-badge {
      width: 56px;
      height: 56px;
      border-radius: 14px;
      background: rgba(249, 115, 22, 0.14);
      border: 1px solid rgba(249, 115, 22, 0.35);
      color: var(--etsy-orange);
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 1.45rem;
    }
    .onboarding-head h2 {
      font-size: 1.35rem;
      font-weight: 800;
      color: var(--text-main);
      margin: 0;
    }
    .onboarding-head p {
      font-size: 0.92rem;
      color: var(--text-secondary);
      margin: 0;
    }
    .steps-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(100%, 240px), 1fr));
      gap: 16px;
    }
    .step-item {
      background: var(--bg-main);
      border: 1px solid var(--border-color);
      border-radius: 12px;
      padding: 18px;
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .step-num {
      align-self: flex-start;
      font-family: 'JetBrains Mono', monospace;
      font-variant-numeric: tabular-nums;
      font-size: 0.78rem;
      font-weight: 700;
      color: var(--etsy-orange);
      background: rgba(249, 115, 22, 0.12);
      padding: 3px 9px;
      border-radius: 6px;
    }
    .step-item h3 {
      font-size: 0.95rem;
      font-weight: 700;
      color: var(--text-main);
      margin: 0;
    }
    .step-item p {
      font-size: 0.84rem;
      color: var(--text-muted);
      margin: 0;
    }
    .onboarding-cta {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 14px;
    }
    .btn-etsy-connect {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      gap: 10px;
      padding: 13px 28px;
      border-radius: 10px;
      border: none;
      background: var(--etsy-orange);
      color: #ffffff;
      font-size: 0.98rem;
      font-weight: 700;
      cursor: pointer;
      box-shadow: var(--shadow-md);
      transition: background-color 0.15s ease, transform 0.15s ease;
    }
    .btn-etsy-connect:hover:not(:disabled) {
      background: var(--etsy-orange-hover);
      transform: translateY(-1px);
    }
    .btn-etsy-connect:disabled {
      opacity: 0.65;
      cursor: not-allowed;
    }
    .security-note {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      font-size: 0.8rem;
      color: var(--text-muted);
      margin: 0;
    }
    .security-note i {
      color: var(--success-color);
    }
    .connected-section {
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .section-bar {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
    }
    .section-bar h2 {
      font-size: 1.05rem;
      font-weight: 700;
      color: var(--text-main);
      margin: 0;
    }
    .quota-notice {
      display: flex;
      align-items: center;
      gap: 10px;
      padding: 12px 16px;
      border-radius: 10px;
      background: rgba(245, 158, 11, 0.08);
      border: 1px solid rgba(245, 158, 11, 0.35);
      color: #fcd34d;
      font-size: 0.84rem;
    }
    .shops-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(min(100%, 340px), 1fr));
      gap: 16px;
    }
    .shop-card {
      background: var(--bg-card);
      border: 1px solid var(--border-color);
      border-radius: 14px;
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 18px;
      box-shadow: var(--shadow-sm);
    }
    .shop-card.is-active {
      border-color: rgba(249, 115, 22, 0.55);
    }
    .shop-card-head {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-start;
      justify-content: space-between;
      gap: 12px;
    }
    .shop-identity {
      display: flex;
      align-items: center;
      gap: 12px;
      min-width: 0;
    }
    .shop-avatar {
      width: 42px;
      height: 42px;
      border-radius: 10px;
      background: rgba(249, 115, 22, 0.12);
      color: var(--etsy-orange);
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 1.05rem;
      flex-shrink: 0;
    }
    .shop-titles {
      min-width: 0;
    }
    .shop-titles h3 {
      font-size: 1.04rem;
      font-weight: 700;
      color: var(--text-main);
      margin: 0 0 3px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .shop-meta-line {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      font-size: 0.78rem;
      color: var(--text-muted);
    }
    .shop-badges {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .badge-active,
    .badge-status {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 4px 10px;
      border-radius: 999px;
      white-space: nowrap;
    }
    .badge-active {
      background: rgba(249, 115, 22, 0.16);
      color: #fdba74;
    }
    .badge-status.ok {
      background: rgba(16, 185, 129, 0.14);
      color: #34d399;
    }
    .badge-status.warn {
      background: rgba(245, 158, 11, 0.14);
      color: #fbbf24;
    }
    .shop-card-actions {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
      padding-top: 12px;
      border-top: 1px solid var(--border-color);
    }
    .disconnect-confirm-group {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .btn-primary,
    .btn-secondary,
    .btn-ghost,
    .btn-ghost-sm,
    .btn-danger,
    .btn-danger-outline {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      gap: 7px;
      padding: 8px 14px;
      border-radius: 8px;
      font-size: 0.84rem;
      font-weight: 600;
      cursor: pointer;
      text-decoration: none;
      border: 1px solid transparent;
      transition: background-color 0.15s ease, border-color 0.15s ease;
    }
    .btn-primary {
      background: var(--etsy-orange);
      color: #ffffff;
    }
    .btn-primary:hover:not(:disabled) {
      background: var(--etsy-orange-hover);
    }
    .btn-secondary {
      background: var(--bg-card-hover);
      border-color: var(--border-color);
      color: var(--text-main);
    }
    .btn-secondary:hover:not(:disabled) {
      border-color: #475569;
    }
    .btn-ghost,
    .btn-ghost-sm {
      background: transparent;
      border-color: var(--border-color);
      color: var(--text-secondary);
    }
    .btn-ghost-sm {
      padding: 6px 9px;
    }
    .btn-ghost:hover:not(:disabled),
    .btn-ghost-sm:hover {
      background: var(--bg-card-hover);
      color: #ffffff;
    }
    .btn-danger {
      background: var(--danger-color);
      color: #ffffff;
    }
    .btn-danger-outline {
      background: transparent;
      border-color: rgba(239, 68, 68, 0.35);
      color: #fca5a5;
      margin-left: auto;
    }
    .btn-danger-outline:hover {
      background: rgba(239, 68, 68, 0.12);
      border-color: rgba(239, 68, 68, 0.6);
    }
    button:disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }
    .footer-note {
      padding-top: 4px;
    }
    .toast-banner {
      position: fixed;
      right: 24px;
      bottom: 24px;
      z-index: 30;
      padding: 12px 18px;
      border-radius: 10px;
      background: var(--bg-card);
      border: 1px solid rgba(16, 185, 129, 0.5);
      color: var(--text-main);
      font-size: 0.86rem;
      font-weight: 600;
      box-shadow: var(--shadow-lg);
      max-width: min(420px, calc(100vw - 32px));
    }
    .toast-banner.error {
      border-color: rgba(239, 68, 68, 0.55);
      color: #fca5a5;
    }
    @media (prefers-reduced-motion: reduce) {
      .spinner-ring {
        animation: none;
      }
      .btn-etsy-connect:hover {
        transform: none;
      }
    }
  `]
})
export class EtsyApiSettingsComponent implements OnInit {
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly transloco = inject(TranslocoService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  readonly etsyApi = inject(EtsyApiService);
  readonly authService = inject(AuthService);
  readonly subscriptionService = inject(SubscriptionService);

  readonly isConnecting = signal(false);
  readonly isExchangingCode = signal(false);
  readonly refreshingShopId = signal<string | null>(null);
  readonly confirmingDisconnectId = signal<string | null>(null);
  readonly disconnectingShopId = signal<string | null>(null);
  readonly justConnectedShopName = signal<string | null>(null);
  readonly errorBanner = signal<string | null>(null);
  readonly toastMessage = signal<string | null>(null);
  readonly toastType = signal<'success' | 'error'>('success');

  readonly connectedShops = computed<EtsyConnectedShopDto[]>(() => this.etsyApi.connectedShops());
  readonly connectedCount = computed(() => this.connectedShops().length);
  readonly maxShops = computed(() => this.subscriptionService.mySubscription()?.maxShops ?? 1);
  readonly isQuotaReached = computed(() => {
    if (this.authService.isAdmin()) return false;
    return this.connectedCount() >= this.maxShops();
  });

  ngOnInit(): void {
    if (!this.route.snapshot.queryParamMap.has('code')) {
      this.etsyApi.loadConnectedShops();
    }

    this.route.queryParams
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe(params => {
        const code = params['code'];
        const state = params['state'];
        const oauthError = params['error_description'] || params['error'];

        if (oauthError) {
          this.router.navigate([], { queryParams: {}, replaceUrl: true });
          this.errorBanner.set(String(oauthError));
          return;
        }

        if (code) {
          this.router.navigate([], { queryParams: {}, replaceUrl: true });
          this.completeOAuthConnection(String(code), state ? String(state) : undefined);
        }
      });
  }

  connectWithEtsy(reconnectShopId?: string): void {
    if (this.isConnecting()) return;
    this.errorBanner.set(null);
    this.isConnecting.set(true);

    const callbackRedirectUri = this.resolveCallbackRedirectUri();
    this.etsyApi
      .getEtsyConnectUrl(reconnectShopId, callbackRedirectUri)
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe({
        next: res => {
          if (res?.url) {
            this.showToast(this.transloco.translate('settings.etsyApi.toasts.redirectingToEtsy'), 'success');
            window.location.href = res.url;
          } else {
            this.isConnecting.set(false);
            this.errorBanner.set(this.transloco.translate('settings.etsyApi.toasts.connectUrlFailed', { error: '' }));
          }
        },
        error: err => {
          this.isConnecting.set(false);
          const detail = err?.error?.message || err?.error?.error || err?.message || '';
          this.errorBanner.set(this.transloco.translate('settings.etsyApi.toasts.connectUrlFailed', { error: detail }));
        }
      });
  }

  selectShop(shop: EtsyConnectedShopDto): void {
    this.etsyApi.switchShop(shop.shopId);
    const displayName = shop.shopName || shop.shopId;
    this.showToast(this.transloco.translate('settings.etsyApi.toasts.shopSwitched', { shopName: displayName }), 'success');
  }

  refreshShopToken(shop: EtsyConnectedShopDto): void {
    if (this.refreshingShopId()) return;
    this.refreshingShopId.set(shop.shopId);
    this.errorBanner.set(null);

    this.etsyApi
      .refreshToken(shop.shopId)
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe({
        next: () => {
          this.refreshingShopId.set(null);
          this.etsyApi.loadConnectedShops();
          this.etsyApi.verifyApiConnection();
          this.showToast(this.transloco.translate('settings.etsyApi.toasts.tokenRefreshed'), 'success');
        },
        error: () => {
          this.refreshingShopId.set(null);
          this.errorBanner.set(this.transloco.translate('settings.etsyApi.toasts.tokenRefreshFailed'));
        }
      });
  }

  disconnectShop(shop: EtsyConnectedShopDto): void {
    if (this.disconnectingShopId()) return;
    this.disconnectingShopId.set(shop.shopId);
    this.errorBanner.set(null);

    this.etsyApi
      .disconnectEtsyShop(shop.shopId)
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe({
        next: res => {
          this.disconnectingShopId.set(null);
          this.confirmingDisconnectId.set(null);

          const remaining = this.connectedShops().filter(s => s.shopId !== shop.shopId);
          const nextActive = remaining.length > 0 ? remaining[0].shopId : null;
          this.etsyApi.applyConnectedShopSession(nextActive, res?.token ?? null, res?.user ?? null);
          this.subscriptionService.fetchMySubscription().pipe(takeUntilDestroyed(this.destroyRef)).subscribe();

          const displayName = shop.shopName || shop.shopId;
          this.showToast(this.transloco.translate('settings.etsyApi.toasts.shopDisconnected', { shopName: displayName }), 'success');
        },
        error: err => {
          this.disconnectingShopId.set(null);
          const detail = err?.error?.message || err?.error?.error || err?.message || '';
          this.errorBanner.set(this.transloco.translate('settings.etsyApi.toasts.disconnectFailed', { error: detail }));
        }
      });
  }

  private completeOAuthConnection(code: string, state?: string): void {
    this.isExchangingCode.set(true);
    this.errorBanner.set(null);

    this.etsyApi
      .exchangeEtsyCode({
        code,
        state,
        redirectUri: this.resolveCallbackRedirectUri()
      })
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe({
        next: res => {
          this.isExchangingCode.set(false);
          const connectedShopId = res?.shopId ? String(res.shopId) : null;
          const connectedName = res?.shopName ? String(res.shopName) : (connectedShopId ?? '');
          const optimisticShop: EtsyConnectedShopDto | null = connectedShopId
            ? {
                shopId: connectedShopId,
                shopName: connectedName || connectedShopId,
                isActive: true,
                tokenExpiresAt: res?.expiresAt ? String(res.expiresAt) : null,
                isExpired: Boolean(res?.isExpired)
              }
            : null;

          this.etsyApi.applyConnectedShopSession(
            connectedShopId,
            res?.token ?? null,
            res?.user ?? null,
            optimisticShop
          );
          this.subscriptionService.fetchMySubscription().pipe(takeUntilDestroyed(this.destroyRef)).subscribe();

          this.justConnectedShopName.set(connectedName);
          this.showToast(res?.message || this.transloco.translate('settings.etsyApi.toasts.oauthCompleted'), 'success');
        },
        error: err => {
          this.isExchangingCode.set(false);
          const msg = err?.error?.message || err?.error?.error || this.transloco.translate('settings.etsyApi.toasts.codeExchangeFailed');
          this.errorBanner.set(msg);
        }
      });
  }

  private resolveCallbackRedirectUri(): string {
    if (typeof window !== 'undefined' && window.location?.origin) {
      return `${window.location.origin}/settings/etsy-api`;
    }
    return 'https://taglero.com/settings/etsy-api';
  }

  private showToast(msg: string, type: 'success' | 'error'): void {
    this.toastMessage.set(msg);
    this.toastType.set(type);
    scheduleOnPushTimeout(this.cdr, () => {
      this.toastMessage.set(null);
    }, 4500);
  }
}
