import { Component, OnInit, inject, DestroyRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule, ActivatedRoute } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import {
  AdminOperationsOverviewDto,
  AdminOperationsService
} from '../../core/services/admin-operations.service';
import { FeatureFlagDto, FeatureFlagService, FeatureRolloutMode } from '../../core/services/feature-flag.service';
import { EnterpriseService, SupportTicketDto } from '../../core/services/enterprise.service';
import { ShopierService, ShopierSettingsDto } from '../../core/services/shopier.service';
import { SubscriptionService } from '../../core/services/subscription.service';
import { PaymentGatewaySettings, SubscriptionPlan } from '../../core/models/subscription.models';
import { User, AuditLog, SystemStats, UpdateUserRequest } from '../../core/models/auth.models';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  selector: 'app-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, TranslocoDirective],
  providers: [provideTranslocoScope('admin')],
  template: `
    <ng-container *transloco="let t">
    <div class="admin-root">
      <div class="page-header-flex">
        <div>
          <div class="badge-admin-title">{{ t('admin.header.badge') }}</div>
          <h2 class="title">{{ t('admin.header.title') }}</h2>
          <p class="subtitle">{{ t('admin.header.subtitle') }}</p>
        </div>
        <button class="btn btn-secondary" (click)="loadData()">{{ t('admin.header.refreshBtn') }}</button>
      </div>

      <!-- TOAST NOTIFICATION -->
      <div *ngIf="toastMessage" class="admin-toast" [ngClass]="toastType">
        <span>{{ toastMessage }}</span>
        <button class="btn-close-toast" (click)="toastMessage = null">✕</button>
      </div>

      <!-- SYSTEM STATS STRIP -->
      <section class="stats-strip">
        <div class="glass-card stat-box">
          <span class="stat-label">{{ t('admin.stats.totalUsersLabel') }}</span>
          <span class="stat-number text-cyan">{{ stats.totalUsers }}</span>
          <span class="stat-sub">{{ t('admin.stats.totalUsersSub') }}</span>
        </div>
        <div class="glass-card stat-box">
          <span class="stat-label">{{ t('admin.stats.activeUsersLabel') }}</span>
          <span class="stat-number text-emerald">{{ stats.activeUsers }}</span>
          <span class="stat-sub">{{ t('admin.stats.activeUsersSub') }}</span>
        </div>
        <div class="glass-card stat-box">
          <span class="stat-label">{{ t('admin.stats.totalShopsLabel') }}</span>
          <span class="stat-number text-orange">{{ stats.totalShops }}</span>
          <span class="stat-sub">{{ t('admin.stats.totalShopsSub') }}</span>
        </div>
        <div class="glass-card stat-box">
          <span class="stat-label">{{ t('admin.stats.totalTokensLabel') }}</span>
          <span class="stat-number text-purple">{{ stats.totalUsedAiTokens | number }}</span>
          <span class="stat-sub">{{ t('admin.stats.totalTokensSub') }}</span>
        </div>
      </section>

      <!-- ADMIN TABS BAR -->
      <nav class="admin-tabs-bar" role="tablist" aria-label="Admin Panel Sections">
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'users'" (click)="activeTab = 'users'">
          <i class="fa-solid fa-users" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.users') }}</span>
          <span class="tab-count">{{ users.length }}</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'billing'" (click)="activeTab = 'billing'">
          <i class="fa-solid fa-gem" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.billing') }}</span>
          <span class="tab-count">{{ plans.length }}</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'integrations'" (click)="activeTab = 'integrations'">
          <i class="fa-solid fa-plug" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.integrations') }}</span>
          <span class="tab-count">2</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'flags'" (click)="activeTab = 'flags'">
          <i class="fa-solid fa-flag" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.flags') }}</span>
          <span class="tab-count">{{ featureFlags.length }}</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'operations'" (click)="activeTab = 'operations'">
          <i class="fa-solid fa-heart-pulse" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.operations') }}</span>
          <span class="tab-count">{{ operationsOverview?.totalShopsCount || 0 }}</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'enterprise'" (click)="activeTab = 'enterprise'">
          <i class="fa-solid fa-bullhorn" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.enterprise') }}</span>
          <span class="tab-count">{{ supportTickets.length }}</span>
        </button>
        <button type="button" role="tab" class="admin-tab-btn" [class.active]="activeTab === 'audit'" (click)="activeTab = 'audit'">
          <i class="fa-solid fa-shield-halved" aria-hidden="true"></i>
          <span>{{ t('admin.tabs.audit') }}</span>
          <span class="tab-count">{{ logs.length }}</span>
        </button>
      </nav>

      <!-- LOAD ERROR BANNER (ZERO-MOCK) -->
      <div *ngIf="usersLoadError" class="admin-error-banner" role="alert">
        <div>
          <strong>{{ t('admin.header.loadErrorTitle') }}:</strong> {{ usersLoadError }}
        </div>
        <button type="button" class="btn btn-secondary btn-sm" (click)="loadData()">
          <i class="fa-solid fa-rotate-right" aria-hidden="true"></i> {{ t('admin.header.retryBtn') }}
        </button>
      </div>

      <!-- USERS MANAGEMENT TABLE -->
      <section class="glass-card users-section" *ngIf="activeTab === 'users'">
        <div class="table-header">
          <div>
            <h3 class="section-title">{{ t('admin.users.title') }}</h3>
            <span class="section-sub">{{ t('admin.users.subtitle') }}</span>
          </div>
          <span class="badge badge-admin">{{ t('admin.users.countBadge', { count: filteredUsers.length }) }}</span>
        </div>

        <div class="filter-bar">
          <div class="filter-search">
            <i class="fa-solid fa-magnifying-glass" aria-hidden="true"></i>
            <input type="text"
                   [(ngModel)]="userSearchTerm"
                   [placeholder]="t('admin.filters.userSearchPlaceholder')"
                   [attr.aria-label]="t('admin.filters.userSearchPlaceholder')" />
          </div>
          <select [(ngModel)]="userRoleFilter" class="form-select role-select" aria-label="Role filter">
            <option value="all">{{ t('admin.filters.allRoles') }}</option>
            <option value="Admin">{{ t('admin.users.roleAdmin') }}</option>
            <option value="StoreOwner">{{ t('admin.users.roleStoreOwner') }}</option>
            <option value="Demo">{{ t('admin.users.roleDemo') }}</option>
          </select>
          <select [(ngModel)]="userStatusFilter" class="form-select role-select" aria-label="Status filter">
            <option value="all">{{ t('admin.filters.allStatuses') }}</option>
            <option value="active">{{ t('admin.filters.statusActiveOnly') }}</option>
            <option value="suspended">{{ t('admin.filters.statusSuspendedOnly') }}</option>
          </select>
          <button *ngIf="userSearchTerm || userRoleFilter !== 'all' || userStatusFilter !== 'all'"
                  type="button"
                  class="btn btn-secondary btn-sm"
                  (click)="clearUserFilters()">
            {{ t('admin.filters.clearBtn') }}
          </button>
        </div>

        <div class="table-responsive">
          <table class="admin-table">
            <thead>
              <tr>
                <th>{{ t('admin.users.colUser') }}</th>
                <th>{{ t('admin.users.colEmail') }}</th>
                <th>{{ t('admin.users.colRole') }}</th>
                <th>{{ t('admin.users.colPlan') }}</th>
                <th>{{ t('admin.users.colShops') }}</th>
                <th>{{ t('admin.users.colQuota') }}</th>
                <th>{{ t('admin.users.colStatus') }}</th>
                <th>{{ t('admin.users.colActions') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let u of filteredUsers">
                <td>
                  <div class="user-cell">
                    <span class="user-avatar-sm">{{ u.username.charAt(0).toUpperCase() }}</span>
                    <div>
                      <div class="user-cell-name">{{ u.username }}</div>
                      <span class="user-cell-date">{{ t('admin.users.registeredAt', { date: (u.createdAt | date:'shortDate') }) }}</span>
                    </div>
                  </div>
                </td>
                <td>{{ u.email }}</td>
                <td>
                  <select [(ngModel)]="u.role" (change)="saveUser(u)" class="form-select role-select">
                    <option value="Admin">{{ t('admin.users.roleAdmin') }}</option>
                    <option value="StoreOwner">{{ t('admin.users.roleStoreOwner') }}</option>
                    <option value="Demo">{{ t('admin.users.roleDemo') }}</option>
                  </select>
                </td>
                <td>
                  <select [ngModel]="u.subscriptionPlanId || 'pro'"
                          (ngModelChange)="assignUserPlan(u, $event)"
                          class="form-select role-select">
                    <option value="starter">{{ t('admin.users.planStarter') }}</option>
                    <option value="growth">{{ t('admin.users.planGrowth') }}</option>
                    <option value="pro">{{ t('admin.users.planPro') }}</option>
                    <option value="enterprise">{{ t('admin.users.planEnterprise') }}</option>
                  </select>
                </td>
                <td>
                  <div class="shop-tags">
                    <span class="shop-tag" *ngFor="let shop of u.assignedShopIds">🏬 {{ shop }}</span>
                  </div>
                </td>
                <td>
                  <span class="quota-text">{{ t('admin.users.tokensUnit', { count: (u.monthlyAiTokenQuota | number) }) }}</span>
                </td>
                <td>
                  <span class="badge" [class.badge-success]="u.isActive" [class.badge-danger]="!u.isActive">
                    {{ u.isActive ? t('admin.users.statusActive') : t('admin.users.statusSuspended') }}
                  </span>
                </td>
                <td>
                  <div class="user-action-group">
                    <button type="button" class="btn btn-secondary btn-sm" (click)="openShopQuotaModal(u)">
                      <i class="fa-solid fa-store" aria-hidden="true"></i> {{ t('admin.users.editShopBtn') }}
                    </button>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="openPasswordModal(u)">
                      <i class="fa-solid fa-key" aria-hidden="true"></i> {{ t('admin.users.resetPasswordBtn') }}
                    </button>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="startImpersonate(u)">
                      <i class="fa-solid fa-eye" aria-hidden="true"></i> {{ t('admin.enterprise.impersonateBtn') }}
                    </button>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="forceLogout(u)">
                      <i class="fa-solid fa-power-off" aria-hidden="true"></i> {{ t('admin.enterprise.forceLogoutBtn') }}
                    </button>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="toggleStatus(u)">
                      {{ u.isActive ? t('admin.users.suspendBtn') : t('admin.users.activateBtn') }}
                    </button>
                  </div>
                </td>
              </tr>
              <tr *ngIf="!loadingUsers && filteredUsers.length === 0">
                <td colspan="8" class="empty-table-cell">
                  {{ t('admin.filters.emptyUsers') }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <!-- SUBSCRIPTION PLANS MANAGEMENT SECTION -->
      <section class="glass-card users-section" *ngIf="activeTab === 'billing'">
        <div class="table-header">
          <div>
            <h3 class="section-title">{{ t('admin.plans.title') }}</h3>
            <span class="section-sub">{{ t('admin.plans.subtitle') }}</span>
          </div>
          <span class="badge badge-pro">{{ t('admin.plans.countBadge', { count: plans.length }) }}</span>
        </div>

        <div class="table-responsive">
          <table class="admin-table">
            <thead>
              <tr>
                <th>{{ t('admin.plans.colPlan') }}</th>
                <th>{{ t('admin.plans.colMonthlyUsd') }}</th>
                <th>{{ t('admin.plans.colMonthlyTry') }}</th>
                <th>{{ t('admin.plans.colMaxShops') }}</th>
                <th>{{ t('admin.plans.colAiQuota') }}</th>
                <th>{{ t('admin.plans.colAction') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let p of plans">
                <td><b>{{ subscriptionService.getPlanEmoji(p.id) }} {{ p.name }}</b> <code class="text-muted">({{ p.id }})</code></td>
                <td><input type="number" [(ngModel)]="p.monthlyPriceUsd" class="role-select" style="width:90px" /></td>
                <td><input type="number" [(ngModel)]="p.monthlyPriceTry" class="role-select" style="width:105px" /></td>
                <td><input type="number" [(ngModel)]="p.maxShops" class="role-select" style="width:80px" /></td>
                <td><input type="number" [(ngModel)]="p.monthlyAiTokenQuota" class="role-select" style="width:130px" /></td>
                <td>
                  <button class="btn btn-secondary btn-sm" (click)="savePlanConfig(p)">{{ t('admin.plans.saveBtn') }}</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <!-- PAYMENT GATEWAY CONFIGURATION SECTION (IYZICO / PAYTR / STRIPE) -->
      <section class="glass-card users-section payment-settings-card" id="payment-gateway-settings" *ngIf="activeTab === 'billing'">
        <div class="table-header">
          <div>
            <h3 class="section-title" id="payment-gateway-heading">
              <i class="fa-solid fa-credit-card pg-heading-icon" aria-hidden="true"></i>
              {{ t('admin.payment.title') }}
            </h3>
            <span class="section-sub">
              {{ t('admin.payment.subtitle') }}
            </span>
          </div>
          <span class="pg-source-pill">
            {{ t('admin.payment.sourceLabel', { source: paymentSettings?.configSource || t('admin.payment.unconfiguredShort') }) }}
          </span>
        </div>

        <form class="pg-form"
              aria-labelledby="payment-gateway-heading"
              method="POST"
              (ngSubmit)="savePaymentGatewaySettings()">
          <div class="pg-top-grid">
            <div class="pg-field">
              <label for="pg-provider">{{ t('admin.payment.activeProviderLabel') }}</label>
              <select id="pg-provider"
                      name="activeProvider"
                      [(ngModel)]="paymentForm.activeProvider"
                      class="pg-input">
                <option value="Unconfigured">{{ t('admin.payment.providerUnconfigured') }}</option>
                <option value="PayTR">{{ t('admin.payment.providerPaytr') }}</option>
                <option value="Iyzico">{{ t('admin.payment.providerIyzico') }}</option>
                <option value="Stripe">{{ t('admin.payment.providerStripe') }}</option>
              </select>
            </div>

            <div class="pg-field">
              <label for="pg-env">{{ t('admin.payment.envLabel') }}</label>
              <select id="pg-env"
                      name="isSandbox"
                      [ngModel]="paymentForm.isSandbox"
                      (ngModelChange)="onSandboxChanged($event)"
                      class="pg-input">
                <option [ngValue]="true">{{ t('admin.payment.envSandbox') }}</option>
                <option [ngValue]="false">{{ t('admin.payment.envLive') }}</option>
              </select>
            </div>
          </div>

          <!-- PAYTR SETTINGS -->
          <fieldset *ngIf="paymentForm.activeProvider === 'PayTR'" class="pg-fieldset">
            <legend>{{ t('admin.payment.paytrLegend') }}</legend>
            <div class="pg-fields-grid">
              <div class="pg-field">
                <label for="paytr-id">{{ t('admin.payment.paytrMerchantIdLabel') }}</label>
                <input id="paytr-id"
                       name="paytrMerchantId"
                       type="text"
                       class="pg-input pg-mono"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.paytrMerchantId"
                       [placeholder]="t('admin.payment.paytrMerchantIdPlaceholder')" />
              </div>

              <div class="pg-field">
                <div class="pg-label-row">
                  <label for="paytr-key">{{ t('admin.payment.paytrMerchantKeyLabel') }}</label>
                  <span *ngIf="paymentSettings?.hasPaytrMerchantKey" class="pg-saved-badge">
                    {{ t('admin.payment.savedBadge', { mask: paymentSettings?.paytrMerchantKeyMask }) }}
                  </span>
                </div>
                <input id="paytr-key"
                       name="paytrMerchantKey"
                       type="password"
                       class="pg-input pg-mono"
                       autocomplete="off"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.paytrMerchantKey"
                       [placeholder]="t('admin.payment.paytrMerchantKeyPlaceholder')" />
              </div>

              <div class="pg-field">
                <div class="pg-label-row">
                  <label for="paytr-salt">{{ t('admin.payment.paytrMerchantSaltLabel') }}</label>
                  <span *ngIf="paymentSettings?.hasPaytrMerchantSalt" class="pg-saved-badge">
                    {{ t('admin.payment.savedBadge', { mask: paymentSettings?.paytrMerchantSaltMask }) }}
                  </span>
                </div>
                <input id="paytr-salt"
                       name="paytrMerchantSalt"
                       type="password"
                       class="pg-input pg-mono"
                       autocomplete="off"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.paytrMerchantSalt"
                       [placeholder]="t('admin.payment.paytrMerchantSaltPlaceholder')" />
              </div>
            </div>

            <div class="pg-callback-notice">
              <i class="fa-solid fa-link" aria-hidden="true"></i>
              <div>
                <strong>{{ t('admin.payment.paytrCallbackLabel') }}</strong>
                <code>{{ paytrCallbackUrl }}</code>
              </div>
            </div>
          </fieldset>

          <!-- IYZICO SETTINGS -->
          <fieldset *ngIf="paymentForm.activeProvider === 'Iyzico'" class="pg-fieldset">
            <legend>{{ t('admin.payment.iyzicoLegend') }}</legend>
            <div class="pg-fields-grid">
              <div class="pg-field">
                <label for="iyzi-key">{{ t('admin.payment.iyzicoApiKeyLabel') }}</label>
                <input id="iyzi-key"
                       name="iyzicoApiKey"
                       type="text"
                       class="pg-input pg-mono"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.iyzicoApiKey"
                       [placeholder]="t('admin.payment.iyzicoApiKeyPlaceholder')" />
              </div>

              <div class="pg-field">
                <div class="pg-label-row">
                  <label for="iyzi-secret">{{ t('admin.payment.iyzicoSecretKeyLabel') }}</label>
                  <span *ngIf="paymentSettings?.hasIyzicoSecretKey" class="pg-saved-badge">
                    {{ t('admin.payment.savedBadge', { mask: paymentSettings?.iyzicoSecretKeyMask }) }}
                  </span>
                </div>
                <input id="iyzi-secret"
                       name="iyzicoSecretKey"
                       type="password"
                       class="pg-input pg-mono"
                       autocomplete="off"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.iyzicoSecretKey"
                       [placeholder]="t('admin.payment.iyzicoSecretKeyPlaceholder')" />
              </div>

              <div class="pg-field">
                <label for="iyzi-url">{{ t('admin.payment.iyzicoBaseUrlLabel') }}</label>
                <input id="iyzi-url"
                       name="iyzicoBaseUrl"
                       type="url"
                       class="pg-input pg-mono"
                       autocorrect="off"
                       autocapitalize="none"
                       spellcheck="false"
                       [(ngModel)]="paymentForm.iyzicoBaseUrl"
                       placeholder="https://sandbox-api.iyzipay.com" />
              </div>
            </div>
          </fieldset>

          <!-- STRIPE SETTINGS -->
          <fieldset *ngIf="paymentForm.activeProvider === 'Stripe'" class="pg-fieldset">
            <legend>{{ t('admin.payment.stripeLegend') }}</legend>
            <div class="pg-field">
              <div class="pg-label-row">
                <label for="stripe-secret">{{ t('admin.payment.stripeSecretKeyLabel') }}</label>
                <span *ngIf="paymentSettings?.hasStripeSecretKey" class="pg-saved-badge">
                  {{ t('admin.payment.savedBadge', { mask: paymentSettings?.stripeSecretKeyMask }) }}
                </span>
              </div>
              <input id="stripe-secret"
                     name="stripeSecretKey"
                     type="password"
                     class="pg-input pg-mono"
                     autocomplete="off"
                     autocorrect="off"
                     autocapitalize="none"
                     spellcheck="false"
                     [(ngModel)]="paymentForm.stripeSecretKey"
                     [placeholder]="t('admin.payment.stripeSecretKeyPlaceholder')" />
            </div>
          </fieldset>

          <div class="pg-footer-actions">
            <span class="pg-hint-note">
              {{ t('admin.payment.secretHint') }}
            </span>
            <button type="submit"
                    class="btn pg-btn-save"
                    [disabled]="savingPaymentSettings">
              <ng-container *ngIf="!savingPaymentSettings">
                <i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> {{ t('admin.payment.saveBtn') }}
              </ng-container>
              <ng-container *ngIf="savingPaymentSettings">
                <i class="fa-solid fa-spinner fa-spin" aria-hidden="true"></i> {{ t('admin.payment.savingBtn') }}
              </ng-container>
            </button>
          </div>
        </form>
      </section>

      <!-- RESMÎ NAVLUNGO STORE API (OAUTH2 PLATFORM AYARLARI) -->
      <section class="glass-card users-section" *ngIf="activeTab === 'integrations'">
        <div class="table-header">
          <div>
            <h3 class="section-title">🚚 Resmî Navlungo Store API (OAuth2 Uygulama Ayarları)</h3>
            <span class="section-sub">
              Tek seferlik platform kimlik bilgilerinizi girin; tüm satıcılar kendi Navlungo hesaplarını tek tıkla OAuth2 ile bağlayabilir.
            </span>
          </div>
          <span class="badge" [class.badge-success]="navlungoAdminConfig?.isConfigured" [class.badge-danger]="!navlungoAdminConfig?.isConfigured">
            {{ navlungoAdminConfig?.isConfigured ? ('Aktif · ' + (navlungoAdminConfig?.environment || 'Qa')) : 'Yapılandırılmadı' }}
          </span>
        </div>

        <form (ngSubmit)="saveNavlungoAdminConfig()" class="pg-form">
          <div class="pg-fields-grid">
            <div class="pg-field">
              <label for="nav-env">Navlungo API Ortamı</label>
              <select id="nav-env" name="navEnvironment" [(ngModel)]="navlungoConfigForm.environment" class="pg-input">
                <option value="Qa">QA Test (qa.navlungo.com / api-qa.navlungo.com)</option>
                <option value="Production">Canlı Production (navlungo.com / api.navlungo.com)</option>
              </select>
            </div>

            <div class="pg-field">
              <label for="nav-client-id">Navlungo Client ID</label>
              <input id="nav-client-id"
                     name="navClientId"
                     type="text"
                     class="pg-input pg-mono"
                     autocorrect="off"
                     autocapitalize="none"
                     spellcheck="false"
                     [(ngModel)]="navlungoConfigForm.clientId"
                     placeholder="Navlungo'dan alınan uygulama client_id" />
            </div>

            <div class="pg-field">
              <div class="pg-label-row">
                <label for="nav-client-secret">Navlungo Client Secret</label>
                <span *ngIf="navlungoAdminConfig?.hasClientSecret" class="pg-saved-badge">
                  Kayıtlı ({{ navlungoAdminConfig?.clientSecretMask }})
                </span>
              </div>
              <input id="nav-client-secret"
                     name="navClientSecret"
                     type="password"
                     class="pg-input pg-mono"
                     autocomplete="off"
                     autocorrect="off"
                     autocapitalize="none"
                     spellcheck="false"
                     [(ngModel)]="navlungoConfigForm.clientSecret"
                     placeholder="Değiştirmek için yeni client_secret girin (boş bırakılırsa mevcut korunur)" />
            </div>

            <div class="pg-field">
              <label for="nav-callback-url">Kayıtlı Callback URL (İsteğe Bağlı Override)</label>
              <input id="nav-callback-url"
                     name="navCallbackUrl"
                     type="url"
                     class="pg-input pg-mono"
                     autocorrect="off"
                     autocapitalize="none"
                     spellcheck="false"
                     [(ngModel)]="navlungoConfigForm.callbackUrl"
                     [placeholder]="navlungoDefaultCallbackUrl" />
            </div>
          </div>

          <div class="pg-callback-notice">
            <i class="fa-solid fa-link" aria-hidden="true"></i>
            <div>
              <strong>Navlungo Geliştirici Başvurusu (api-destek&#64;navlungo.com) Callback URL'iniz:</strong>
              <code>{{ navlungoConfigForm.callbackUrl || navlungoDefaultCallbackUrl }}</code>
            </div>
          </div>

          <div class="pg-footer-actions">
            <span class="pg-hint-note">
              Client Secret ASP.NET Core DataProtection ile şifrelenerek saklanır; yanıt veya loglarda asla açık metin görünmez.
            </span>
            <button type="submit" class="btn pg-btn-save" [disabled]="savingNavlungoConfig">
              <ng-container *ngIf="!savingNavlungoConfig">
                <i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Navlungo Ayarlarını Kaydet
              </ng-container>
              <ng-container *ngIf="savingNavlungoConfig">
                <i class="fa-solid fa-spinner fa-spin" aria-hidden="true"></i> Kaydediliyor...
              </ng-container>
            </button>
          </div>
        </form>
      </section>

      <!-- SHOPIER TEK TIK AKTARIM (SADECE ADMIN) -->
      <section class="glass-card users-section" aria-labelledby="shopier-admin-heading" *ngIf="activeTab === 'integrations'">
        <div class="table-header">
          <div>
            <h3 class="section-title" id="shopier-admin-heading">
              <i class="fa-solid fa-bag-shopping" aria-hidden="true"></i> Shopier Tek Tıkla Aktarım (Sadece Admin)
            </h3>
            <span class="section-sub">
              Bu modül şu an yalnızca Admin/SuperAdmin rollerine açıktır; son kullanıcıların navbar ve API erişimi kapalıdır.
            </span>
          </div>
          <span class="badge" [class.badge-success]="shopierAdminSettings?.isConnected" [class.badge-danger]="!shopierAdminSettings?.isConnected">
            {{ shopierAdminSettings?.isConnected ? ('Bağlı · ' + (shopierAdminSettings?.tokenMasked || '')) : shopierAdminSettings?.hasToken ? 'Kayıtlı — Test Edilmedi' : 'Bağlı Değil' }}
          </span>
        </div>

        <form (ngSubmit)="saveShopierAdminConfig()" class="pg-form">
          <div class="pg-fields-grid">
            <div class="pg-field">
              <div class="pg-label-row">
                <label for="shopier-pat">Shopier Personal Access Token (PAT)</label>
                <span *ngIf="shopierAdminSettings?.hasToken" class="pg-saved-badge">
                  Kayıtlı ({{ shopierAdminSettings?.tokenMasked }})
                </span>
              </div>
              <input id="shopier-pat"
                     name="shopierPat"
                     type="password"
                     class="form-control pg-input"
                     [(ngModel)]="shopierConfigForm.personalAccessToken"
                     autocomplete="off"
                     placeholder="Shopier → Hesap → Personal Access Token" />
            </div>

            <div class="pg-field">
              <label for="shopier-payer">Kargo Ödeyen</label>
              <select id="shopier-payer" name="shopierPayer" [(ngModel)]="shopierConfigForm.defaultShippingPayer" class="form-select role-select pg-input">
                <option value="sellerPays">Satıcı Öder (sellerPays)</option>
                <option value="buyerPays">Alıcı Öder (buyerPays)</option>
              </select>
            </div>

            <div class="pg-field">
              <label for="shopier-margin">Varsayılan Kâr Marjı (%)</label>
              <input id="shopier-margin"
                     name="shopierMargin"
                     type="number"
                     step="1"
                     min="-50"
                     max="500"
                     class="form-control pg-input"
                     [(ngModel)]="shopierConfigForm.defaultMarginPercent" />
            </div>

            <div class="pg-field">
              <label for="shopier-shipping">Sabit Kargo Payı (TL)</label>
              <input id="shopier-shipping"
                     name="shopierShipping"
                     type="number"
                     step="5"
                     min="0"
                     class="form-control pg-input"
                     [(ngModel)]="shopierConfigForm.fixedShippingFeeTry" />
            </div>

            <div class="pg-field">
              <label for="shopier-rate">Özel USD/TL Kuru (Opsiyonel)</label>
              <input id="shopier-rate"
                     name="shopierRate"
                     type="number"
                     step="0.1"
                     min="0"
                     class="form-control pg-input"
                     [(ngModel)]="shopierConfigForm.customExchangeRate"
                     placeholder="Boş bırakılırsa canlı kur kullanılır" />
            </div>

            <div class="pg-field" style="justify-content:center;gap:8px;">
              <label style="display:flex;align-items:center;gap:8px;cursor:pointer;font-size:12.5px;">
                <input type="checkbox" name="shopierRound" [(ngModel)]="shopierConfigForm.defaultRoundTo90" />
                <span>TL fiyatlarını <strong>.90</strong>'a yuvarla</span>
              </label>
              <label style="display:flex;align-items:center;gap:8px;cursor:pointer;font-size:12.5px;">
                <input type="checkbox" name="shopierCustomListing" [(ngModel)]="shopierConfigForm.defaultCustomListing" />
                <span>Özel link olarak yükle (vitrinde gizli)</span>
              </label>
            </div>
          </div>

          <div class="pg-footer-actions" style="flex-wrap:wrap;gap:10px;">
            <span class="pg-hint-note">
              Hazır olduğunda <code>adminGuard</code> + <code>[Authorize(Roles = UserRoles.AdminRoles)]</code> kaldırılarak son kullanıcı navbar'ına taşınabilir.
            </span>
            <div style="display:flex;gap:8px;flex-wrap:wrap;">
              <button type="button" class="btn btn-secondary" (click)="testShopierAdminConnection()" [disabled]="testingShopierConnection">
                <i class="fa-solid" [ngClass]="testingShopierConnection ? 'fa-spinner fa-spin' : 'fa-plug-circle-check'" aria-hidden="true"></i>
                Bağlantıyı Test Et
              </button>
              <button type="submit" class="btn pg-btn-save" [disabled]="savingShopierConfig">
                <i class="fa-solid" [ngClass]="savingShopierConfig ? 'fa-spinner fa-spin' : 'fa-floppy-disk'" aria-hidden="true"></i>
                {{ savingShopierConfig ? 'Kaydediliyor...' : 'Shopier Ayarlarını Kaydet' }}
              </button>
              <a routerLink="/admin/shopier" class="btn btn-secondary" style="text-decoration:none;display:inline-flex;align-items:center;gap:6px;">
                <i class="fa-solid fa-arrow-up-right-from-square" aria-hidden="true"></i>
                Aktarım Ekranını Aç
              </a>
            </div>
          </div>
        </form>
      </section>

      <!-- FEATURE FLAGS SECTION -->
      <section class="glass-card users-section" *ngIf="activeTab === 'flags'">
        <div class="table-header">
          <div>
            <h3 class="section-title">{{ t('admin.flags.title') }}</h3>
            <span class="section-sub">{{ t('admin.flags.subtitle') }}</span>
          </div>
          <span class="badge badge-admin">{{ t('admin.flags.countBadge', { count: featureFlags.length }) }}</span>
        </div>

        <div class="flags-list">
          <div class="flag-row" *ngFor="let f of featureFlags">
            <div class="flag-info">
              <div class="flag-title-line">
                <strong>{{ f.displayName }}</strong>
                <code class="flag-key">{{ f.key }}</code>
                <span class="badge"
                      [class.badge-success]="f.rolloutMode === 'Public'"
                      [class.badge-danger]="f.rolloutMode === 'Disabled'"
                      [class.badge-admin]="f.rolloutMode === 'AdminOnly'"
                      [class.badge-cyan]="f.rolloutMode === 'Beta'">
                  {{ f.rolloutMode }}
                </span>
              </div>
              <p class="section-sub">{{ f.description }}</p>
              <div class="flag-beta-grid" *ngIf="f.rolloutMode === 'Beta'">
                <div class="pg-field">
                  <label>{{ t('admin.flags.betaUsersLabel') }}</label>
                  <input type="text" [(ngModel)]="f.betaUserIdsText" class="form-control pg-input" placeholder="user-id-1, user-id-2" />
                </div>
                <div class="pg-field">
                  <label>{{ t('admin.flags.betaShopsLabel') }}</label>
                  <input type="text" [(ngModel)]="f.betaShopIdsText" class="form-control pg-input" placeholder="53236321, 54891234" />
                </div>
              </div>
              <small class="text-muted">{{ t('admin.flags.updatedBy', { user: f.updatedBy }) }} · {{ f.updatedAt | date:'dd.MM.yyyy HH:mm' }}</small>
            </div>

            <div class="flag-controls">
              <select [(ngModel)]="f.rolloutMode" class="form-select role-select" [attr.aria-label]="f.displayName">
                <option value="Disabled">{{ t('admin.flags.modeDisabled') }}</option>
                <option value="AdminOnly">{{ t('admin.flags.modeAdminOnly') }}</option>
                <option value="Beta">{{ t('admin.flags.modeBeta') }}</option>
                <option value="Public">{{ t('admin.flags.modePublic') }}</option>
              </select>
              <button type="button"
                      class="btn pg-btn-save"
                      (click)="saveFeatureFlag(f)"
                      [disabled]="savingFlagKey === f.key">
                <i class="fa-solid" [ngClass]="savingFlagKey === f.key ? 'fa-spinner fa-spin' : 'fa-floppy-disk'" aria-hidden="true"></i>
                {{ savingFlagKey === f.key ? t('admin.flags.savingBtn') : t('admin.flags.saveBtn') }}
              </button>
            </div>
          </div>
        </div>
      </section>

      <!-- OPERATIONS, OAUTH HEALTH & AI COST SECTION -->
      <ng-container *ngIf="activeTab === 'operations'">
        <section class="stats-strip" *ngIf="operationsOverview as ops">
          <div class="glass-card stat-box">
            <span class="stat-label">{{ t('admin.operations.kpiHealthy') }}</span>
            <span class="stat-number text-emerald">{{ ops.healthyShopsCount }} / {{ ops.totalShopsCount }}</span>
          </div>
          <div class="glass-card stat-box">
            <span class="stat-label">{{ t('admin.operations.kpiAttention') }}</span>
            <span class="stat-number" [class.text-orange]="ops.expiringOrExpiredShopsCount > 0">{{ ops.expiringOrExpiredShopsCount }}</span>
          </div>
          <div class="glass-card stat-box">
            <span class="stat-label">{{ t('admin.operations.kpiRateLimited') }}</span>
            <span class="stat-number text-cyan">{{ ops.rateLimitedShopsCount }}</span>
          </div>
          <div class="glass-card stat-box">
            <span class="stat-label">{{ t('admin.operations.kpiAiSpend') }} ({{ ops.periodDays }}d)</span>
            <span class="stat-number text-purple">\${{ ops.periodCostUsd | number:'1.2-4' }}</span>
            <span class="stat-sub">{{ ops.periodCostTry | number:'1.2-2' }} ₺ · {{ ops.budgetUtilizationPercent }}%</span>
          </div>
        </section>

        <section class="glass-card users-section">
          <div class="table-header">
            <div>
              <h3 class="section-title">{{ t('admin.operations.title') }}</h3>
              <span class="section-sub">{{ t('admin.operations.subtitle') }}</span>
            </div>
            <div style="display:flex;gap:6px;flex-wrap:wrap;">
              <button type="button" class="btn btn-sm" [ngClass]="opsPeriodDays === 7 ? 'pg-btn-save' : 'btn-secondary'" (click)="changeOpsPeriod(7)">{{ t('admin.operations.days7') }}</button>
              <button type="button" class="btn btn-sm" [ngClass]="opsPeriodDays === 30 ? 'pg-btn-save' : 'btn-secondary'" (click)="changeOpsPeriod(30)">{{ t('admin.operations.days30') }}</button>
              <button type="button" class="btn btn-sm" [ngClass]="opsPeriodDays === 90 ? 'pg-btn-save' : 'btn-secondary'" (click)="changeOpsPeriod(90)">{{ t('admin.operations.days90') }}</button>
            </div>
          </div>

          <div class="table-responsive">
            <table class="admin-table">
              <thead>
                <tr>
                  <th>{{ t('admin.operations.colShop') }}</th>
                  <th>{{ t('admin.operations.colToken') }}</th>
                  <th>{{ t('admin.operations.colRate') }}</th>
                  <th>{{ t('admin.operations.colLinks') }}</th>
                  <th>{{ t('admin.operations.colActions') }}</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let s of operationsOverview?.shops || []">
                  <td>
                    <b>{{ s.shopName }}</b>
                    <div class="text-muted">ID: {{ s.shopId }}</div>
                  </td>
                  <td>
                    <span class="badge"
                          [class.badge-success]="s.tokenHealthStatus === 'Healthy'"
                          [class.badge-admin]="s.tokenHealthStatus === 'ExpiringSoon'"
                          [class.badge-danger]="s.tokenHealthStatus === 'Expired' || s.tokenHealthStatus === 'Missing'">
                      {{ s.tokenHealthStatus }}
                    </span>
                    <div class="text-muted" *ngIf="s.minutesUntilExpiry !== null && s.minutesUntilExpiry !== undefined">
                      {{ s.minutesUntilExpiry }} dk
                    </div>
                  </td>
                  <td>
                    <ng-container *ngIf="s.rateLimit as rl; else noRateSnap">
                      <code>{{ rl.remainingToday ?? '-' }} / {{ rl.dailyLimit ?? '-' }}</code>
                      <div class="text-muted" *ngIf="rl.retryAfterSeconds">Retry: {{ rl.retryAfterSeconds }}s</div>
                    </ng-container>
                    <ng-template #noRateSnap><span class="text-muted">—</span></ng-template>
                  </td>
                  <td>
                    <div class="shop-tags">
                      <span class="shop-tag" *ngFor="let c of s.connectedCarriers">🚚 {{ c }}</span>
                      <span class="shop-tag" *ngIf="s.shopierConnected">🛍️ Shopier</span>
                      <span class="text-muted" *ngIf="!s.shopierConnected && s.connectedCarriers.length === 0">—</span>
                    </div>
                  </td>
                  <td>
                    <div class="user-action-group">
                      <button type="button" class="btn btn-secondary btn-sm" (click)="refreshShopToken(s.shopId)" [disabled]="opsBusyShopId === s.shopId">
                        <i class="fa-solid fa-rotate" [class.fa-spin]="opsBusyShopId === s.shopId" aria-hidden="true"></i>
                        {{ t('admin.operations.refreshTokenBtn') }}
                      </button>
                      <button type="button" class="btn btn-secondary btn-sm" (click)="forceSyncShop(s.shopId)" [disabled]="opsBusyShopId === s.shopId">
                        <i class="fa-solid fa-bolt" aria-hidden="true"></i>
                        {{ t('admin.operations.forceSyncBtn') }}
                      </button>
                    </div>
                  </td>
                </tr>
                <tr *ngIf="(operationsOverview?.shops?.length || 0) === 0">
                  <td colspan="5" class="empty-table-cell">{{ t('admin.operations.noShops') }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <section class="glass-card users-section">
          <div class="table-header">
            <div>
              <h3 class="section-title">{{ t('admin.operations.aiCostTitle') }}</h3>
              <span class="section-sub">{{ t('admin.operations.aiCostSubtitle') }}</span>
            </div>
          </div>

          <div class="table-responsive">
            <table class="admin-table">
              <thead>
                <tr>
                  <th>{{ t('admin.operations.colProvider') }}</th>
                  <th>{{ t('admin.operations.colRequests') }}</th>
                  <th>{{ t('admin.operations.colErrorRate') }}</th>
                  <th>{{ t('admin.operations.colTokens') }}</th>
                  <th>{{ t('admin.operations.colCost') }}</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let p of operationsOverview?.aiProviders || []">
                  <td><b>{{ p.provider }}</b></td>
                  <td>{{ p.requestCount | number }}</td>
                  <td>
                    <span class="badge" [class.badge-success]="p.errorRatePercent === 0" [class.badge-danger]="p.errorRatePercent > 5">
                      {{ p.errorRatePercent }}% ({{ p.errorCount }})
                    </span>
                  </td>
                  <td>{{ p.totalTokens | number }}</td>
                  <td><code>\${{ p.totalCostUsd | number:'1.2-4' }}</code> / {{ p.totalCostTry | number:'1.2-2' }} ₺</td>
                </tr>
                <tr *ngIf="(operationsOverview?.aiProviders?.length || 0) === 0">
                  <td colspan="5" class="empty-table-cell">{{ t('admin.operations.noAiUsage') }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <section class="glass-card users-section">
          <div class="table-header">
            <div>
              <h3 class="section-title">{{ t('admin.operations.policyTitle') }}</h3>
              <span class="section-sub">{{ t('admin.operations.policySubtitle') }}</span>
            </div>
          </div>

          <form (ngSubmit)="saveAiPolicy()" class="pg-form">
            <div class="pg-fields-grid">
              <div class="pg-field">
                <label>{{ t('admin.operations.primaryProviderLabel') }}</label>
                <select name="aiPrimary" [(ngModel)]="aiPolicyForm.primaryProvider" class="form-select role-select pg-input">
                  <option value="Gemini">Gemini</option>
                  <option value="OpenAI">OpenAI</option>
                  <option value="DeepSeek">DeepSeek</option>
                  <option value="Claude">Claude</option>
                  <option value="Evren">Evren</option>
                  <option value="Grok">Grok</option>
                </select>
              </div>
              <div class="pg-field">
                <label>{{ t('admin.operations.fallbackProviderLabel') }}</label>
                <select name="aiFallback" [(ngModel)]="aiPolicyForm.fallbackProvider" class="form-select role-select pg-input">
                  <option value="DeepSeek">DeepSeek</option>
                  <option value="Gemini">Gemini</option>
                  <option value="OpenAI">OpenAI</option>
                  <option value="Claude">Claude</option>
                  <option value="Evren">Evren</option>
                  <option value="Offline">Offline</option>
                </select>
              </div>
              <div class="pg-field">
                <label>{{ t('admin.operations.budgetLimitLabel') }}</label>
                <input type="number" name="aiBudget" [(ngModel)]="aiPolicyForm.monthlyBudgetLimitUsd" min="0" step="5" class="form-control pg-input" />
              </div>
              <div class="pg-field">
                <label>{{ t('admin.operations.warningThresholdLabel') }}</label>
                <input type="number" name="aiWarn" [(ngModel)]="aiPolicyForm.warningThresholdPercent" min="10" max="100" class="form-control pg-input" />
              </div>
            </div>

            <div class="pg-footer-actions">
              <label style="display:flex;align-items:center;gap:8px;cursor:pointer;font-size:0.84rem;">
                <input type="checkbox" name="aiAutoFallback" [(ngModel)]="aiPolicyForm.autoFallbackOn429" />
                <span>{{ t('admin.operations.autoFallbackLabel') }}</span>
              </label>
              <button type="submit" class="btn pg-btn-save" [disabled]="savingAiPolicy">
                <i class="fa-solid" [ngClass]="savingAiPolicy ? 'fa-spinner fa-spin' : 'fa-floppy-disk'" aria-hidden="true"></i>
                {{ savingAiPolicy ? t('admin.operations.savingPolicyBtn') : t('admin.operations.savePolicyBtn') }}
              </button>
            </div>
          </form>
        </section>
      </ng-container>

      <!-- ENTERPRISE: ANNOUNCEMENT, MAINTENANCE & SUPPORT TICKETS -->
      <ng-container *ngIf="activeTab === 'enterprise'">
        <section class="glass-card users-section">
          <div class="table-header">
            <div>
              <h3 class="section-title">{{ t('admin.enterprise.govTitle') }}</h3>
              <span class="section-sub">{{ t('admin.enterprise.govSubtitle') }}</span>
            </div>
          </div>

          <form (ngSubmit)="saveGovernance()" class="pg-form">
            <div class="pg-fields-grid">
              <div class="pg-field">
                <label style="display:flex;align-items:center;gap:8px;cursor:pointer;">
                  <input type="checkbox" name="govMaint" [(ngModel)]="governanceForm.maintenanceModeEnabled" />
                  <span>{{ t('admin.enterprise.maintenanceToggle') }}</span>
                </label>
                <input type="text" name="govMaintMsg" [(ngModel)]="governanceForm.maintenanceMessage" class="form-control pg-input" [placeholder]="t('admin.enterprise.maintenanceMsgLabel')" />
              </div>

              <div class="pg-field">
                <label style="display:flex;align-items:center;gap:8px;cursor:pointer;">
                  <input type="checkbox" name="govAnn" [(ngModel)]="governanceForm.announcementEnabled" />
                  <span>{{ t('admin.enterprise.announcementToggle') }}</span>
                </label>
                <select name="govSeverity" [(ngModel)]="governanceForm.announcementSeverity" class="form-select role-select pg-input">
                  <option value="info">Info</option>
                  <option value="success">Success</option>
                  <option value="warning">Warning</option>
                  <option value="danger">Danger</option>
                </select>
              </div>
            </div>

            <div class="pg-field">
              <label>{{ t('admin.enterprise.announcementMsgLabel') }}</label>
              <input type="text" name="govAnnMsg" [(ngModel)]="governanceForm.announcementMessage" class="form-control pg-input" placeholder="Örn: Yeni Shopier Tek Tıkla Aktarım modülü yayında!" />
            </div>

            <div class="pg-footer-actions">
              <span class="pg-hint-note">Değişiklikler Audit Diff olarak kaydedilir ve kullanıcılara anında yansır.</span>
              <button type="submit" class="btn pg-btn-save" [disabled]="savingGovernance">
                <i class="fa-solid" [ngClass]="savingGovernance ? 'fa-spinner fa-spin' : 'fa-floppy-disk'" aria-hidden="true"></i>
                {{ savingGovernance ? t('admin.enterprise.savingGovBtn') : t('admin.enterprise.saveGovBtn') }}
              </button>
            </div>
          </form>
        </section>

        <section class="glass-card users-section">
          <div class="table-header">
            <div>
              <h3 class="section-title">{{ t('admin.enterprise.ticketsTitle') }}</h3>
              <span class="section-sub">{{ t('admin.enterprise.ticketsSubtitle') }}</span>
            </div>
            <span class="badge badge-cyan">{{ supportTickets.length }}</span>
          </div>

          <div class="table-responsive">
            <table class="admin-table">
              <thead>
                <tr>
                  <th>ID / Tarih</th>
                  <th>Kullanıcı / Mağaza</th>
                  <th>Konu &amp; Mesaj</th>
                  <th>Durum</th>
                  <th>İşlem</th>
                </tr>
              </thead>
              <tbody>
                <tr *ngFor="let tkt of supportTickets">
                  <td>
                    <code>{{ tkt.id }}</code>
                    <div class="text-muted">{{ tkt.createdAt | date:'dd.MM.yyyy HH:mm' }}</div>
                  </td>
                  <td>
                    <b>{{ tkt.username }}</b>
                    <div class="text-muted">🏬 {{ tkt.shopId }} · {{ tkt.pageRoute }}</div>
                  </td>
                  <td>
                    <div><b>[{{ tkt.category }}] {{ tkt.subject }}</b></div>
                    <div class="text-muted">{{ tkt.message }}</div>
                  </td>
                  <td>
                    <select [(ngModel)]="tkt.status" class="form-select role-select">
                      <option value="Open">Open</option>
                      <option value="InProgress">InProgress</option>
                      <option value="Resolved">Resolved</option>
                    </select>
                  </td>
                  <td>
                    <button type="button" class="btn btn-secondary btn-sm" (click)="updateTicket(tkt)">
                      <i class="fa-solid fa-check" aria-hidden="true"></i> Kaydet
                    </button>
                  </td>
                </tr>
                <tr *ngIf="supportTickets.length === 0">
                  <td colspan="5" class="empty-table-cell">{{ t('admin.enterprise.noTickets') }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      </ng-container>

      <!-- AUDIT LOGS SECTION -->
      <section class="glass-card audit-section" *ngIf="activeTab === 'audit'">
        <div class="table-header">
          <div>
            <h3 class="section-title">{{ t('admin.audit.title') }}</h3>
            <span class="section-sub">{{ t('admin.audit.subtitle') }}</span>
          </div>
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;">
            <span class="badge badge-cyan">{{ t('admin.audit.countBadge', { count: filteredLogs.length }) }}</span>
            <button type="button" class="btn btn-secondary btn-sm" (click)="exportAuditLogsCsv()" [disabled]="filteredLogs.length === 0">
              <i class="fa-solid fa-file-csv" aria-hidden="true"></i> {{ t('admin.filters.exportCsvBtn') }}
            </button>
          </div>
        </div>

        <div class="filter-bar">
          <div class="filter-search">
            <i class="fa-solid fa-magnifying-glass" aria-hidden="true"></i>
            <input type="text"
                   [(ngModel)]="auditSearchTerm"
                   [placeholder]="t('admin.filters.auditSearchPlaceholder')"
                   [attr.aria-label]="t('admin.filters.auditSearchPlaceholder')" />
          </div>
          <select [(ngModel)]="auditActionFilter" class="form-select role-select" aria-label="Audit action filter">
            <option value="all">{{ t('admin.filters.allActions') }}</option>
            <option *ngFor="let act of uniqueAuditActions" [value]="act">{{ act }}</option>
          </select>
          <button *ngIf="auditSearchTerm || auditActionFilter !== 'all'"
                  type="button"
                  class="btn btn-secondary btn-sm"
                  (click)="auditSearchTerm = ''; auditActionFilter = 'all'">
            {{ t('admin.filters.clearBtn') }}
          </button>
        </div>

        <div class="table-responsive">
          <table class="admin-table">
            <thead>
              <tr>
                <th>{{ t('admin.audit.colTime') }}</th>
                <th>{{ t('admin.audit.colUser') }}</th>
                <th>{{ t('admin.audit.colAction') }}</th>
                <th>{{ t('admin.audit.colDetails') }}</th>
                <th>{{ t('admin.audit.colIp') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let log of filteredLogs">
                <td class="text-muted">{{ log.timestamp | date:'dd.MM.yyyy HH:mm:ss' }}</td>
                <td><b>{{ log.username }}</b></td>
                <td>
                  <span class="action-tag" [class.action-login]="log.action === 'Login'" [class.action-register]="log.action === 'Register'">
                    {{ log.action }}
                  </span>
                </td>
                <td>{{ log.details }}</td>
                <td class="text-muted"><code>{{ log.ipAddress || '127.0.0.1' }}</code></td>
              </tr>
              <tr *ngIf="filteredLogs.length === 0">
                <td colspan="5" class="empty-table-cell">
                  {{ t('admin.filters.emptyLogs') }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <!-- SHOP ASSIGNMENT & AI QUOTA MODAL -->
      <div class="admin-modal-backdrop" *ngIf="shopModalUser" (click)="closeShopQuotaModal()">
        <div class="admin-modal" (click)="$event.stopPropagation()" role="dialog" aria-modal="true">
          <div class="admin-modal-header">
            <div>
              <h3>{{ t('admin.shopModal.title') }}</h3>
              <p class="section-sub">{{ t('admin.shopModal.subtitle', { username: shopModalUser.username }) }}</p>
            </div>
            <button type="button" class="btn-close-toast" (click)="closeShopQuotaModal()" aria-label="Close">✕</button>
          </div>

          <div class="admin-modal-body">
            <div class="modal-field-block">
              <label class="modal-label">{{ t('admin.shopModal.assignedLabel') }}</label>
              <div class="shop-chip-list">
                <span class="shop-chip" *ngFor="let sid of shopModalShops">
                  🏬 {{ sid }}
                  <button type="button" class="chip-remove" (click)="removeShopFromModal(sid)" aria-label="Remove shop">✕</button>
                </span>
                <span class="text-muted" *ngIf="shopModalShops.length === 0">{{ t('admin.shopModal.noShops') }}</span>
              </div>
              <div class="shop-add-row">
                <input type="text"
                       [(ngModel)]="newShopIdInput"
                       (keydown.enter)="addShopToModal()"
                       class="form-control pg-input"
                       [placeholder]="t('admin.shopModal.addShopPlaceholder')" />
                <button type="button" class="btn btn-secondary" (click)="addShopToModal()">
                  {{ t('admin.shopModal.addShopBtn') }}
                </button>
              </div>
            </div>

            <div class="modal-field-block">
              <label class="modal-label" for="modal-ai-quota">{{ t('admin.shopModal.quotaLabel') }}</label>
              <input id="modal-ai-quota"
                     type="number"
                     min="0"
                     step="10000"
                     [(ngModel)]="shopModalQuota"
                     class="form-control pg-input" />
              <div class="quota-presets">
                <button type="button" class="btn btn-secondary btn-sm" (click)="shopModalQuota = 100000">100K</button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="shopModalQuota = 500000">500K</button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="shopModalQuota = 2000000">2M</button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="shopModalQuota = 5000000">5M</button>
              </div>
            </div>
          </div>

          <div class="admin-modal-footer">
            <button type="button" class="btn btn-secondary" (click)="closeShopQuotaModal()">{{ t('admin.shopModal.cancelBtn') }}</button>
            <button type="button" class="btn pg-btn-save" (click)="saveShopQuotaModal()" [disabled]="savingShopModal">
              {{ savingShopModal ? t('admin.shopModal.savingBtn') : t('admin.shopModal.saveBtn') }}
            </button>
          </div>
        </div>
      </div>

      <!-- PASSWORD RESET MODAL -->
      <div class="admin-modal-backdrop" *ngIf="passwordModalUser" (click)="closePasswordModal()">
        <div class="admin-modal" (click)="$event.stopPropagation()" role="dialog" aria-modal="true">
          <div class="admin-modal-header">
            <div>
              <h3>{{ t('admin.passwordModal.title') }}</h3>
              <p class="section-sub">{{ t('admin.passwordModal.subtitle', { username: passwordModalUser.username }) }}</p>
            </div>
            <button type="button" class="btn-close-toast" (click)="closePasswordModal()" aria-label="Close">✕</button>
          </div>

          <div class="admin-modal-body">
            <div class="modal-field-block">
              <div class="pg-label-row">
                <label class="modal-label" for="modal-new-pwd">{{ t('admin.passwordModal.newPasswordLabel') }}</label>
                <button type="button" class="btn btn-secondary btn-sm" (click)="generateStrongPassword()">
                  <i class="fa-solid fa-wand-magic-sparkles" aria-hidden="true"></i> {{ t('admin.passwordModal.generateBtn') }}
                </button>
              </div>
              <div class="shop-add-row">
                <input id="modal-new-pwd"
                       [type]="showResetPassword ? 'text' : 'password'"
                       [(ngModel)]="newPasswordInput"
                       class="form-control pg-input"
                       autocomplete="new-password" />
                <button type="button" class="btn btn-secondary" (click)="showResetPassword = !showResetPassword" aria-label="Toggle password visibility">
                  <i class="fa-solid" [ngClass]="showResetPassword ? 'fa-eye-slash' : 'fa-eye'" aria-hidden="true"></i>
                </button>
              </div>
            </div>

            <div class="modal-field-block">
              <label class="modal-label" for="modal-confirm-pwd">{{ t('admin.passwordModal.confirmPasswordLabel') }}</label>
              <input id="modal-confirm-pwd"
                     [type]="showResetPassword ? 'text' : 'password'"
                     [(ngModel)]="confirmPasswordInput"
                     class="form-control pg-input"
                     autocomplete="new-password" />
            </div>

            <div *ngIf="passwordModalError" class="modal-inline-error">{{ passwordModalError }}</div>
          </div>

          <div class="admin-modal-footer">
            <button type="button" class="btn btn-secondary" (click)="closePasswordModal()">{{ t('admin.passwordModal.cancelBtn') }}</button>
            <button type="button" class="btn pg-btn-save" (click)="submitPasswordReset()" [disabled]="resettingPassword">
              {{ resettingPassword ? t('admin.passwordModal.savingBtn') : t('admin.passwordModal.saveBtn') }}
            </button>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .admin-root {
      display: flex;
      flex-direction: column;
      gap: 24px;
    }
    .page-header-flex {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
    }
    .badge-admin-title {
      font-size: 0.72rem;
      font-weight: 700;
      color: #f87171;
      background: rgba(239, 68, 68, 0.12);
      border: 1px solid rgba(239, 68, 68, 0.3);
      padding: 3px 10px;
      border-radius: 9999px;
      display: inline-block;
      margin-bottom: 8px;
    }
    .title {
      font-size: 1.4rem;
      font-weight: 800;
      color: #fff;
    }
    .subtitle {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin-top: 4px;
    }

    /* STATS STRIP */
    .stats-strip {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
      gap: 16px;
    }
    .stat-box {
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .stat-label {
      font-size: 0.72rem;
      font-weight: 600;
      color: var(--text-muted);
    }
    .stat-number {
      font-size: 1.6rem;
      font-weight: 800;
    }
    .stat-sub {
      font-size: 0.72rem;
      color: var(--text-muted);
    }

    /* TABLES */
    .table-header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      margin-bottom: 16px;
    }
    .section-title {
      font-size: 1rem;
      font-weight: 700;
      color: #fff;
    }
    .section-sub {
      font-size: 0.78rem;
      color: var(--text-muted);
    }
    .table-responsive {
      overflow-x: auto;
    }
    .admin-table {
      width: 100%;
      border-collapse: collapse;
      text-align: left;
      font-size: 0.85rem;
    }
    .admin-table th {
      padding: 12px 14px;
      font-size: 0.72rem;
      font-weight: 700;
      color: var(--text-muted);
      border-bottom: 1px solid var(--border-color);
      letter-spacing: 0.05em;
    }
    .admin-table td {
      padding: 14px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.05);
      color: #e2e8f0;
    }
    .admin-table tr:hover td {
      background: rgba(255, 255, 255, 0.02);
    }

    .user-cell {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .user-avatar-sm {
      width: 32px;
      height: 32px;
      border-radius: 50%;
      background: #334155;
      color: #fff;
      display: flex;
      align-items: center;
      justify-content: center;
      font-weight: 700;
      font-size: 0.8rem;
    }
    .user-cell-name {
      font-weight: 600;
      color: #fff;
    }
    .user-cell-date {
      font-size: 0.7rem;
      color: var(--text-muted);
    }
    .role-select {
      background: #0f172a;
      border: 1px solid var(--border-color);
      color: #fff;
      padding: 6px 10px;
      border-radius: 6px;
      font-size: 0.8rem;
    }
    .shop-tags {
      display: flex;
      gap: 6px;
      flex-wrap: wrap;
    }
    .shop-tag {
      background: #1e293b;
      border: 1px solid #334155;
      padding: 2px 8px;
      border-radius: 6px;
      font-size: 0.75rem;
      color: #38bdf8;
    }
    .quota-text {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.82rem;
      color: #a78bfa;
    }
    .btn-sm {
      padding: 5px 10px;
      font-size: 0.75rem;
    }

    .action-tag {
      padding: 2px 8px;
      border-radius: 6px;
      font-size: 0.75rem;
      font-weight: 600;
      background: #1e293b;
    }
    .action-login { background: rgba(16, 185, 129, 0.15); color: #34d399; }
    .action-register { background: rgba(59, 130, 246, 0.15); color: #60a5fa; }

    .admin-toast {
      padding: 12px 18px;
      margin-bottom: 16px;
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
      display: flex;
      justify-content: space-between;
      align-items: center;
      animation: fadeIn 0.25s ease;
    }
    .admin-toast.success { background: rgba(16, 185, 129, 0.15); border: 1px solid rgba(16, 185, 129, 0.4); color: #34d399; }
    .admin-toast.error { background: rgba(239, 68, 68, 0.15); border: 1px solid rgba(239, 68, 68, 0.4); color: #f87171; }
    .admin-toast.info { background: rgba(59, 130, 246, 0.15); border: 1px solid rgba(59, 130, 246, 0.4); color: #60a5fa; }
    .btn-close-toast { background: none; border: none; color: inherit; cursor: pointer; font-size: 1rem; }

    /* PAYMENT GATEWAY SETTINGS */
    .payment-settings-card {
      background: #111622;
      border: 1px solid #222b3d;
    }
    .pg-heading-icon { color: #f97316; margin-right: 6px; }
    .pg-source-pill {
      font-size: 0.73rem;
      font-weight: 600;
      padding: 4px 10px;
      border-radius: 6px;
      background: #141923;
      border: 1px solid #263042;
      color: #cbd5e1;
      white-space: nowrap;
    }
    .pg-form { display: flex; flex-direction: column; gap: 16px; }
    .pg-top-grid, .pg-fields-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
      gap: 14px;
    }
    .pg-field { display: flex; flex-direction: column; gap: 6px; }
    .pg-field label { font-size: 0.78rem; font-weight: 600; color: #cbd5e1; }
    .pg-label-row { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .pg-saved-badge {
      font-size: 0.68rem;
      font-weight: 600;
      color: #34d399;
      background: #0d1f18;
      border: 1px solid #166534;
      padding: 1px 7px;
      border-radius: 4px;
    }
    .pg-input {
      background: #0a0e17;
      border: 1px solid #263042;
      color: #f8fafc;
      padding: 9px 12px;
      border-radius: 6px;
      font-size: 0.85rem;
      min-height: 40px;
    }
    .pg-input:focus-visible { outline: 2px solid #f97316; outline-offset: 2px; }
    .pg-mono { font-family: 'JetBrains Mono', monospace; }
    .pg-fieldset {
      border: 1px solid #222b3d;
      border-radius: 8px;
      padding: 16px;
      background: #0b0f18;
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .pg-fieldset legend {
      font-size: 0.82rem;
      font-weight: 700;
      color: #f97316;
      padding: 0 8px;
    }
    .pg-callback-notice {
      display: flex;
      align-items: flex-start;
      gap: 10px;
      padding: 10px 12px;
      background: #141923;
      border: 1px solid #263042;
      border-radius: 6px;
      font-size: 0.78rem;
      color: #cbd5e1;
    }
    .pg-callback-notice i { color: #f97316; margin-top: 3px; }
    .pg-callback-notice code {
      display: block;
      margin-top: 4px;
      color: #f8fafc;
      font-family: 'JetBrains Mono', monospace;
      word-break: break-all;
    }
    .pg-footer-actions {
      display: flex;
      align-items: center;
      justify-content: space-between;
      flex-wrap: wrap;
      gap: 12px;
      padding-top: 4px;
    }
    .pg-hint-note { font-size: 0.75rem; color: #64748b; }
    .pg-btn-save {
      background: #f97316;
      color: #0b0f18;
      border: 1px solid #ea580c;
      border-radius: 6px;
      padding: 9px 18px;
      font-size: 0.85rem;
      font-weight: 700;
      cursor: pointer;
      display: inline-flex;
      align-items: center;
      gap: 8px;
    }
    .pg-btn-save:hover:not(:disabled) { background: #fb923c; }
    .pg-btn-save:disabled { opacity: 0.6; cursor: not-allowed; }

    /* ADMIN TABS BAR */
    .admin-tabs-bar {
      display: flex;
      gap: 8px;
      overflow-x: auto;
      padding-bottom: 6px;
      border-bottom: 1px solid rgba(148, 163, 184, 0.16);
      -webkit-overflow-scrolling: touch;
    }
    .admin-tab-btn {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      padding: 9px 14px;
      border-radius: 8px;
      border: 1px solid rgba(148, 163, 184, 0.22);
      background: rgba(15, 23, 42, 0.7);
      color: #94a3b8;
      font-size: 0.84rem;
      font-weight: 600;
      cursor: pointer;
      white-space: nowrap;
      transition: all 0.15s ease;
    }
    .admin-tab-btn:hover { color: #f8fafc; border-color: rgba(249, 115, 22, 0.45); }
    .admin-tab-btn.active {
      background: linear-gradient(135deg, #f97316, #ea580c);
      color: #fff;
      border-color: #f97316;
    }
    .tab-count {
      font-size: 0.72rem;
      padding: 1px 7px;
      border-radius: 999px;
      background: rgba(2, 6, 23, 0.35);
    }

    /* ERROR BANNER (ZERO-MOCK) */
    .admin-error-banner {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      flex-wrap: wrap;
      padding: 12px 16px;
      border-radius: 10px;
      background: rgba(239, 68, 68, 0.14);
      border: 1px solid rgba(239, 68, 68, 0.4);
      color: #fca5a5;
      font-size: 0.85rem;
    }

    /* FILTER BAR */
    .filter-bar {
      display: flex;
      flex-wrap: wrap;
      gap: 10px;
      align-items: center;
      margin-bottom: 14px;
    }
    .filter-search {
      position: relative;
      flex: 1;
      min-width: 220px;
    }
    .filter-search i {
      position: absolute;
      left: 11px;
      top: 50%;
      transform: translateY(-50%);
      color: #94a3b8;
      font-size: 0.8rem;
    }
    .filter-search input {
      width: 100%;
      background: #0a0e17;
      border: 1px solid #263042;
      color: #f8fafc;
      padding: 8px 12px 8px 32px;
      border-radius: 6px;
      font-size: 0.84rem;
    }
    .user-action-group {
      display: flex;
      gap: 6px;
      flex-wrap: wrap;
    }
    .empty-table-cell {
      text-align: center;
      color: #94a3b8;
      padding: 28px 12px !important;
      font-size: 0.86rem;
    }

    /* ADMIN MODALS */
    .admin-modal-backdrop {
      position: fixed;
      inset: 0;
      background: rgba(2, 6, 23, 0.78);
      display: flex;
      align-items: center;
      justify-content: center;
      z-index: 1200;
      padding: 16px;
    }
    .admin-modal {
      width: 100%;
      max-width: 520px;
      background: #0f172a;
      border: 1px solid #263042;
      border-radius: 12px;
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .admin-modal-header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 12px;
    }
    .admin-modal-header h3 { margin: 0; font-size: 1.05rem; color: #f8fafc; }
    .admin-modal-body { display: flex; flex-direction: column; gap: 14px; }
    .admin-modal-footer {
      display: flex;
      justify-content: flex-end;
      gap: 8px;
      padding-top: 8px;
      border-top: 1px solid rgba(148, 163, 184, 0.16);
    }
    .modal-field-block { display: flex; flex-direction: column; gap: 6px; }
    .modal-label { font-size: 0.8rem; font-weight: 600; color: #cbd5e1; }
    .shop-chip-list { display: flex; flex-wrap: wrap; gap: 6px; min-height: 28px; align-items: center; }
    .shop-chip {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 4px 9px;
      border-radius: 6px;
      background: #141923;
      border: 1px solid #263042;
      color: #f8fafc;
      font-size: 0.78rem;
    }
    .chip-remove {
      background: transparent;
      border: none;
      color: #f87171;
      cursor: pointer;
      padding: 0 2px;
      font-size: 0.78rem;
    }
    .shop-add-row { display: flex; gap: 8px; }
    .shop-add-row input { flex: 1; }
    .quota-presets { display: flex; gap: 6px; flex-wrap: wrap; margin-top: 4px; }
    .modal-inline-error {
      color: #fca5a5;
      background: rgba(239, 68, 68, 0.14);
      border: 1px solid rgba(239, 68, 68, 0.35);
      border-radius: 6px;
      padding: 8px 10px;
      font-size: 0.8rem;
    }

    /* FEATURE FLAGS */
    .flags-list { display: flex; flex-direction: column; gap: 12px; }
    .flag-row {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 16px;
      flex-wrap: wrap;
      padding: 14px 16px;
      border-radius: 10px;
      background: #0b0f18;
      border: 1px solid #222b3d;
    }
    .flag-info { flex: 1; min-width: 260px; display: flex; flex-direction: column; gap: 6px; }
    .flag-title-line { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; color: #f8fafc; font-size: 0.92rem; }
    .flag-key { font-size: 0.75rem; padding: 2px 6px; border-radius: 4px; background: #141923; color: #94a3b8; }
    .flag-beta-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 10px; margin-top: 6px; }
    .flag-controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }

    @media (max-width: 767.98px) {
      .admin-header,
      .admin-tabs,
      .toolbar-row {
        flex-wrap: wrap;
        gap: 8px;
      }
      .admin-tabs {
        flex-wrap: nowrap;
        overflow-x: auto;
        -webkit-overflow-scrolling: touch;
        scrollbar-width: none;
      }
      .admin-tabs::-webkit-scrollbar { display: none; }
      .table-wrap,
      .admin-table-wrap {
        overflow-x: auto;
        -webkit-overflow-scrolling: touch;
        max-width: 100%;
      }
      .kpi-grid,
      .stats-grid {
        grid-template-columns: 1fr !important;
      }
    }
  `]
})
export class AdminComponent implements OnInit {
  private destroyRef = inject(DestroyRef);
  private route = inject(ActivatedRoute);
  private transloco = inject(TranslocoService);
  apiService = inject(EtsyApiService);
  operationsService = inject(AdminOperationsService);
  enterpriseService = inject(EnterpriseService);
  featureFlagService = inject(FeatureFlagService);
  shopierService = inject(ShopierService);
  subscriptionService = inject(SubscriptionService);

  activeTab: 'users' | 'billing' | 'integrations' | 'flags' | 'operations' | 'enterprise' | 'audit' = 'users';
  supportTickets: SupportTicketDto[] = [];
  savingGovernance = false;
  governanceForm = {
    maintenanceModeEnabled: false,
    maintenanceMessage: 'Sistem planlı bakım çalışması nedeniyle kısa süreliğine güncellenmektedir.',
    announcementEnabled: false,
    announcementMessage: '',
    announcementSeverity: 'info'
  };
  featureFlags: Array<FeatureFlagDto & { betaUserIdsText: string; betaShopIdsText: string }> = [];
  savingFlagKey: string | null = null;
  operationsOverview: AdminOperationsOverviewDto | null = null;
  opsPeriodDays = 30;
  opsBusyShopId: string | null = null;
  savingAiPolicy = false;
  aiPolicyForm = {
    primaryProvider: 'Gemini',
    fallbackProvider: 'DeepSeek',
    autoFallbackOn429: true,
    monthlyBudgetLimitUsd: 50,
    warningThresholdPercent: 80
  };
  loadingUsers = false;
  usersLoadError: string | null = null;

  // Filters
  userSearchTerm = '';
  userRoleFilter = 'all';
  userStatusFilter: 'all' | 'active' | 'suspended' = 'all';
  auditSearchTerm = '';
  auditActionFilter = 'all';

  // Shop Assignment & AI Quota Modal
  shopModalUser: User | null = null;
  shopModalShops: string[] = [];
  newShopIdInput = '';
  shopModalQuota = 0;
  savingShopModal = false;

  // Password Reset Modal
  passwordModalUser: User | null = null;
  newPasswordInput = '';
  confirmPasswordInput = '';
  showResetPassword = false;
  resettingPassword = false;
  passwordModalError: string | null = null;

  users: User[] = [];
  plans: SubscriptionPlan[] = [];
  logs: AuditLog[] = [];
  stats: SystemStats = {
    totalUsers: 0,
    activeUsers: 0,
    totalShops: 0,
    totalUsedAiTokens: 0,
    auditLogCount: 0
  };

  get filteredUsers(): User[] {
    const q = this.userSearchTerm.trim().toLowerCase();
    return this.users.filter(u => {
      if (this.userRoleFilter !== 'all') {
        const isRoleMatch = this.userRoleFilter === 'Admin'
          ? (u.role === 'Admin' || u.role === 'SuperAdmin')
          : u.role === this.userRoleFilter;
        if (!isRoleMatch) return false;
      }
      if (this.userStatusFilter === 'active' && !u.isActive) return false;
      if (this.userStatusFilter === 'suspended' && u.isActive) return false;
      if (!q) return true;
      return (
        (u.username || '').toLowerCase().includes(q) ||
        (u.email || '').toLowerCase().includes(q) ||
        (u.assignedShopIds || []).some(sid => sid.toLowerCase().includes(q))
      );
    });
  }

  get uniqueAuditActions(): string[] {
    return Array.from(new Set(this.logs.map(l => l.action).filter(Boolean))).sort();
  }

  get filteredLogs(): AuditLog[] {
    const q = this.auditSearchTerm.trim().toLowerCase();
    return this.logs.filter(l => {
      if (this.auditActionFilter !== 'all' && l.action !== this.auditActionFilter) return false;
      if (!q) return true;
      return (
        (l.username || '').toLowerCase().includes(q) ||
        (l.action || '').toLowerCase().includes(q) ||
        (l.details || '').toLowerCase().includes(q) ||
        (l.ipAddress || '').toLowerCase().includes(q)
      );
    });
  }

  clearUserFilters(): void {
    this.userSearchTerm = '';
    this.userRoleFilter = 'all';
    this.userStatusFilter = 'all';
  }

  openShopQuotaModal(user: User): void {
    this.shopModalUser = user;
    this.shopModalShops = [...(user.assignedShopIds || [])];
    this.newShopIdInput = '';
    this.shopModalQuota = Number(user.monthlyAiTokenQuota) || 0;
  }

  closeShopQuotaModal(): void {
    this.shopModalUser = null;
    this.newShopIdInput = '';
  }

  addShopToModal(): void {
    const trimmed = this.newShopIdInput.trim();
    if (!trimmed) return;
    if (!this.shopModalShops.some(s => s.toLowerCase() === trimmed.toLowerCase())) {
      this.shopModalShops = [...this.shopModalShops, trimmed];
    }
    this.newShopIdInput = '';
  }

  removeShopFromModal(shopId: string): void {
    this.shopModalShops = this.shopModalShops.filter(s => s !== shopId);
  }

  saveShopQuotaModal(): void {
    if (!this.shopModalUser || this.savingShopModal) return;
    const target = this.shopModalUser;
    this.savingShopModal = true;
    const req: UpdateUserRequest = {
      email: target.email,
      role: target.role,
      assignedShopIds: this.shopModalShops,
      monthlyAiTokenQuota: Math.max(0, Number(this.shopModalQuota) || 0),
      isActive: target.isActive,
      subscriptionPlanId: target.subscriptionPlanId
    };
    this.apiService.updateAdminUser(target.id, req).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.savingShopModal = false;
        target.assignedShopIds = [...this.shopModalShops];
        target.monthlyAiTokenQuota = req.monthlyAiTokenQuota;
        this.closeShopQuotaModal();
        this.showToast(this.transloco.translate('admin.toast.userSaved', {
          username: target.username,
          role: target.role
        }), 'success');
        this.loadData();
      },
      error: err => {
        this.savingShopModal = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('admin.toast.userSaveDefaultError');
        this.showToast(this.transloco.translate('admin.toast.userSaveError', { message: msg }), 'error');
      }
    });
  }

  openPasswordModal(user: User): void {
    this.passwordModalUser = user;
    this.newPasswordInput = '';
    this.confirmPasswordInput = '';
    this.showResetPassword = false;
    this.passwordModalError = null;
  }

  closePasswordModal(): void {
    this.passwordModalUser = null;
    this.newPasswordInput = '';
    this.confirmPasswordInput = '';
    this.passwordModalError = null;
  }

  generateStrongPassword(): void {
    const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%';
    let pwd = '';
    for (let i = 0; i < 14; i++) {
      pwd += chars.charAt(Math.floor(Math.random() * chars.length));
    }
    this.newPasswordInput = pwd;
    this.confirmPasswordInput = pwd;
    this.showResetPassword = true;
    this.passwordModalError = null;
  }

  submitPasswordReset(): void {
    if (!this.passwordModalUser || this.resettingPassword) return;
    if (this.newPasswordInput.length < 6) {
      this.passwordModalError = this.transloco.translate('admin.passwordModal.minLengthError');
      return;
    }
    if (this.newPasswordInput !== this.confirmPasswordInput) {
      this.passwordModalError = this.transloco.translate('admin.passwordModal.mismatchError');
      return;
    }

    const target = this.passwordModalUser;
    this.passwordModalError = null;
    this.resettingPassword = true;
    this.apiService.resetAdminUserPassword(target.id, this.newPasswordInput)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.resettingPassword = false;
          this.closePasswordModal();
          this.showToast(this.transloco.translate('admin.toast.passwordResetSuccess', { username: target.username }), 'success');
          this.loadData();
        },
        error: err => {
          this.resettingPassword = false;
          const msg = err?.error?.message || err?.message || 'Error';
          this.passwordModalError = msg;
          this.showToast(this.transloco.translate('admin.toast.passwordResetError', { message: msg }), 'error');
        }
      });
  }

  exportAuditLogsCsv(): void {
    const rows = this.filteredLogs;
    if (rows.length === 0) return;
    const esc = (v: unknown) => `"${String(v ?? '').replace(/"/g, '""')}"`;
    const header = ['Timestamp', 'Username', 'Action', 'Details', 'IpAddress'];
    const lines = [
      header.join(','),
      ...rows.map(r => [r.timestamp, r.username, r.action, r.details || '', r.ipAddress || ''].map(esc).join(','))
    ];
    const blob = new Blob(['\uFEFF' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `audit-logs-${new Date().toISOString().slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  toastMessage: string | null = null;
  toastType: 'success' | 'error' | 'info' = 'info';

  paymentSettings: PaymentGatewaySettings | null = null;
  savingPaymentSettings = false;
  paymentForm = {
    activeProvider: 'Unconfigured',
    isSandbox: true,
    iyzicoApiKey: '',
    iyzicoSecretKey: '',
    iyzicoBaseUrl: 'https://sandbox-api.iyzipay.com',
    paytrMerchantId: '',
    paytrMerchantKey: '',
    paytrMerchantSalt: '',
    stripeSecretKey: ''
  };

  get paytrCallbackUrl(): string {
    return `${window.location.origin}/api/subscriptions/callback/paytr`;
  }

  navlungoAdminConfig: import('../../core/services/etsy-api.service').NavlungoAdminAppConfigDto | null = null;
  savingNavlungoConfig = false;
  navlungoConfigForm = {
    environment: 'Qa' as 'Qa' | 'Production',
    clientId: '',
    clientSecret: '',
    callbackUrl: '',
    frontendReturnUrl: '/orders'
  };

  get navlungoDefaultCallbackUrl(): string {
    return `${window.location.origin}/api/navlungo/oauth/callback`;
  }

  saveNavlungoAdminConfig(): void {
    if (this.savingNavlungoConfig) return;
    if (!this.navlungoConfigForm.clientId.trim()) {
      this.showToast('Navlungo Client ID zorunludur.', 'error');
      return;
    }

    this.savingNavlungoConfig = true;
    this.apiService.saveAdminNavlungoConfig({
      environment: this.navlungoConfigForm.environment,
      clientId: this.navlungoConfigForm.clientId.trim(),
      clientSecret: this.navlungoConfigForm.clientSecret.trim() || undefined,
      callbackUrl: this.navlungoConfigForm.callbackUrl.trim(),
      frontendReturnUrl: this.navlungoConfigForm.frontendReturnUrl.trim() || '/orders'
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: saved => {
        this.savingNavlungoConfig = false;
        this.hydrateNavlungoConfig(saved);
        this.showToast(`Resmî Navlungo Store API (${saved.environment}) ayarları kaydedildi.`, 'success');
      },
      error: err => {
        this.savingNavlungoConfig = false;
        const msg = err?.error?.message || err?.message || 'Navlungo ayarları kaydedilemedi.';
        this.showToast(msg, 'error');
      }
    });
  }

  private hydrateNavlungoConfig(cfg: import('../../core/services/etsy-api.service').NavlungoAdminAppConfigDto): void {
    this.navlungoAdminConfig = cfg;
    this.navlungoConfigForm = {
      environment: cfg.environment === 'Production' ? 'Production' : 'Qa',
      clientId: cfg.clientId || '',
      clientSecret: '',
      callbackUrl: cfg.callbackUrl || '',
      frontendReturnUrl: cfg.frontendReturnUrl || '/orders'
    };
  }

  shopierAdminSettings: ShopierSettingsDto | null = null;
  savingShopierConfig = false;
  testingShopierConnection = false;
  shopierConfigForm = {
    personalAccessToken: '',
    defaultMarginPercent: 0,
    fixedShippingFeeTry: 0,
    customExchangeRate: null as number | null,
    defaultShippingPayer: 'sellerPays' as 'sellerPays' | 'buyerPays',
    defaultCustomListing: false,
    defaultRoundTo90: true
  };

  saveShopierAdminConfig(): void {
    if (this.savingShopierConfig) return;
    this.savingShopierConfig = true;
    this.shopierService.saveSettings({
      personalAccessToken: this.shopierConfigForm.personalAccessToken.trim() || null,
      defaultMarginPercent: Number(this.shopierConfigForm.defaultMarginPercent) || 0,
      fixedShippingFeeTry: Number(this.shopierConfigForm.fixedShippingFeeTry) || 0,
      customExchangeRate: this.shopierConfigForm.customExchangeRate && this.shopierConfigForm.customExchangeRate > 0
        ? Number(this.shopierConfigForm.customExchangeRate)
        : null,
      defaultShippingPayer: this.shopierConfigForm.defaultShippingPayer,
      defaultCustomListing: this.shopierConfigForm.defaultCustomListing,
      defaultRoundTo90: this.shopierConfigForm.defaultRoundTo90
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: saved => {
        this.savingShopierConfig = false;
        this.hydrateShopierSettings(saved);
        this.showToast('Shopier ayarları şifreli olarak kaydedildi.', 'success');
      },
      error: err => {
        this.savingShopierConfig = false;
        this.showToast(err?.error?.message || err?.message || 'Shopier ayarları kaydedilemedi.', 'error');
      }
    });
  }

  testShopierAdminConnection(): void {
    if (this.testingShopierConnection) return;
    this.testingShopierConnection = true;
    this.shopierService.testConnection(this.shopierConfigForm.personalAccessToken.trim() || undefined)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: res => {
          this.testingShopierConnection = false;
          this.showToast(res.message || 'Shopier bağlantısı doğrulandı.', 'success');
          this.shopierService.getSettings().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
            next: cfg => this.hydrateShopierSettings(cfg),
            error: () => {}
          });
        },
        error: err => {
          this.testingShopierConnection = false;
          this.showToast(err?.error?.message || err?.message || 'Shopier bağlantısı başarısız.', 'error');
        }
      });
  }

  private hydrateShopierSettings(cfg: ShopierSettingsDto): void {
    this.shopierAdminSettings = cfg;
    this.shopierConfigForm = {
      personalAccessToken: '',
      defaultMarginPercent: cfg.defaultMarginPercent ?? 0,
      fixedShippingFeeTry: cfg.fixedShippingFeeTry ?? 0,
      customExchangeRate: cfg.customExchangeRate ?? null,
      defaultShippingPayer: cfg.defaultShippingPayer === 'buyerPays' ? 'buyerPays' : 'sellerPays',
      defaultCustomListing: !!cfg.defaultCustomListing,
      defaultRoundTo90: cfg.defaultRoundTo90 !== false
    };
  }

  showToast(message: string, type: 'success' | 'error' | 'info' = 'info'): void {
    this.toastMessage = message;
    this.toastType = type;
    setTimeout(() => {
      if (this.toastMessage === message) {
        this.toastMessage = null;
      }
    }, 4500);
  }

  ngOnInit(): void {
    this.route.data.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(d => {
      const tab = d['tab'];
      if (tab === 'users' || tab === 'billing' || tab === 'integrations' || tab === 'flags' || tab === 'operations' || tab === 'enterprise' || tab === 'audit') {
        this.activeTab = tab;
      }
    });
    this.loadData();
  }

  loadData(): void {
    this.loadingUsers = true;
    this.usersLoadError = null;
    this.apiService.getAdminUsers().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.users = res || [];
        this.loadingUsers = false;
      },
      error: err => {
        this.loadingUsers = false;
        this.usersLoadError = err?.error?.message || err?.message || 'Kullanıcı listesi alınamadı.';
      }
    });

    this.apiService.getAuditLogs().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => this.logs = res,
      error: () => {}
    });

    this.apiService.getSystemStats().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => this.stats = res,
      error: () => {}
    });

    this.subscriptionService.loadPlans().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => this.plans = res.map(p => ({ ...p })),
      error: () => {}
    });

    this.subscriptionService.getAdminPaymentSettings().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: cfg => this.hydratePaymentForm(cfg),
      error: () => {}
    });

    this.apiService.getAdminNavlungoConfig().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: cfg => this.hydrateNavlungoConfig(cfg),
      error: () => {}
    });

    this.shopierService.getSettings().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: cfg => this.hydrateShopierSettings(cfg),
      error: () => {}
    });

    this.featureFlagService.getAdminFlags().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: flags => {
        this.featureFlags = (flags || []).map(f => ({
          ...f,
          betaUserIdsText: (f.betaUserIds || []).join(', '),
          betaShopIdsText: (f.betaShopIds || []).join(', ')
        }));
      },
      error: () => {}
    });

    this.loadOperationsOverview();
    this.loadEnterpriseData();
  }

  loadEnterpriseData(): void {
    this.enterpriseService.getGovernance().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: g => {
        this.governanceForm = {
          maintenanceModeEnabled: g.maintenanceModeEnabled,
          maintenanceMessage: g.maintenanceMessage || '',
          announcementEnabled: g.announcementEnabled,
          announcementMessage: g.announcementMessage || '',
          announcementSeverity: g.announcementSeverity || 'info'
        };
      },
      error: () => {}
    });

    this.enterpriseService.getSupportTickets().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: list => this.supportTickets = list || [],
      error: () => {}
    });
  }

  saveGovernance(): void {
    if (this.savingGovernance) return;
    this.savingGovernance = true;
    this.enterpriseService.saveGovernance({
      maintenanceModeEnabled: this.governanceForm.maintenanceModeEnabled,
      maintenanceMessage: this.governanceForm.maintenanceMessage,
      announcementEnabled: this.governanceForm.announcementEnabled,
      announcementMessage: this.governanceForm.announcementMessage,
      announcementSeverity: this.governanceForm.announcementSeverity
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.savingGovernance = false;
        this.showToast(this.transloco.translate('admin.enterprise.govSavedToast'), 'success');
      },
      error: err => {
        this.savingGovernance = false;
        this.showToast(err?.error?.message || err?.message || 'Kaydedilemedi.', 'error');
      }
    });
  }

  startImpersonate(user: User): void {
    this.enterpriseService.startReadOnlyImpersonation(user.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.showToast(this.transloco.translate('admin.enterprise.impersonateToast', { username: user.username }), 'info');
      },
      error: err => {
        this.showToast(err?.error?.message || err?.message || 'Destek görünümü başlatılamadı.', 'error');
      }
    });
  }

  forceLogout(user: User): void {
    this.enterpriseService.forceLogoutUser(user.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.showToast(this.transloco.translate('admin.enterprise.forceLogoutToast', { username: user.username }), 'success');
        this.loadData();
      },
      error: err => {
        this.showToast(err?.error?.message || err?.message || 'Oturum sonlandırılamadı.', 'error');
      }
    });
  }

  updateTicket(tkt: SupportTicketDto): void {
    this.enterpriseService.updateSupportTicket(tkt.id, tkt.status, tkt.adminNote || undefined)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.showToast(this.transloco.translate('admin.enterprise.ticketUpdatedToast', { id: tkt.id }), 'success');
        },
        error: err => {
          this.showToast(err?.error?.message || err?.message || 'Güncellenemedi.', 'error');
        }
      });
  }

  loadOperationsOverview(): void {
    this.operationsService.getOverview(this.opsPeriodDays).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ops => {
        this.operationsOverview = ops;
        if (ops?.aiPolicy) {
          this.aiPolicyForm = {
            primaryProvider: ops.aiPolicy.primaryProvider || 'Gemini',
            fallbackProvider: ops.aiPolicy.fallbackProvider || 'DeepSeek',
            autoFallbackOn429: ops.aiPolicy.autoFallbackOn429,
            monthlyBudgetLimitUsd: ops.aiPolicy.monthlyBudgetLimitUsd,
            warningThresholdPercent: ops.aiPolicy.warningThresholdPercent
          };
        }
      },
      error: () => {}
    });
  }

  changeOpsPeriod(days: number): void {
    this.opsPeriodDays = days;
    this.loadOperationsOverview();
  }

  refreshShopToken(shopId: string): void {
    if (this.opsBusyShopId) return;
    this.opsBusyShopId = shopId;
    this.operationsService.refreshShopToken(shopId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.opsBusyShopId = null;
        this.showToast(this.transloco.translate('admin.operations.tokenRefreshedToast', { shopId }), 'success');
        this.loadOperationsOverview();
      },
      error: err => {
        this.opsBusyShopId = null;
        this.showToast(err?.error?.message || err?.message || 'Token yenilenemedi.', 'error');
      }
    });
  }

  forceSyncShop(shopId: string): void {
    if (this.opsBusyShopId) return;
    this.opsBusyShopId = shopId;
    this.operationsService.forceSyncShop(shopId, 7).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.opsBusyShopId = null;
        this.showToast(this.transloco.translate('admin.operations.syncCompletedToast', { shopId }), 'success');
        this.loadOperationsOverview();
      },
      error: err => {
        this.opsBusyShopId = null;
        this.showToast(err?.error?.message || err?.message || 'Senkronizasyon başarısız.', 'error');
      }
    });
  }

  saveAiPolicy(): void {
    if (this.savingAiPolicy) return;
    this.savingAiPolicy = true;
    this.operationsService.saveAiGovernancePolicy({
      primaryProvider: this.aiPolicyForm.primaryProvider,
      fallbackProvider: this.aiPolicyForm.fallbackProvider,
      autoFallbackOn429: this.aiPolicyForm.autoFallbackOn429,
      monthlyBudgetLimitUsd: Number(this.aiPolicyForm.monthlyBudgetLimitUsd) || 0,
      warningThresholdPercent: Number(this.aiPolicyForm.warningThresholdPercent) || 80
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.savingAiPolicy = false;
        this.showToast(this.transloco.translate('admin.operations.policySavedToast'), 'success');
        this.loadOperationsOverview();
      },
      error: err => {
        this.savingAiPolicy = false;
        this.showToast(err?.error?.message || err?.message || 'AI politikası kaydedilemedi.', 'error');
      }
    });
  }

  saveFeatureFlag(flag: FeatureFlagDto & { betaUserIdsText: string; betaShopIdsText: string }): void {
    if (this.savingFlagKey) return;
    this.savingFlagKey = flag.key;
    const parseCsv = (txt: string) =>
      (txt || '')
        .split(',')
        .map(s => s.trim())
        .filter(Boolean);

    this.featureFlagService
      .updateAdminFlag(flag.key, {
        rolloutMode: flag.rolloutMode as FeatureRolloutMode,
        betaUserIds: parseCsv(flag.betaUserIdsText),
        betaShopIds: parseCsv(flag.betaShopIdsText)
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: updated => {
          this.savingFlagKey = null;
          flag.rolloutMode = updated.rolloutMode;
          flag.betaUserIds = updated.betaUserIds;
          flag.betaShopIds = updated.betaShopIds;
          flag.betaUserIdsText = (updated.betaUserIds || []).join(', ');
          flag.betaShopIdsText = (updated.betaShopIds || []).join(', ');
          flag.updatedBy = updated.updatedBy;
          flag.updatedAt = updated.updatedAt;
          this.showToast(
            this.transloco.translate('admin.flags.savedToast', { name: updated.displayName, mode: updated.rolloutMode }),
            'success'
          );
        },
        error: err => {
          this.savingFlagKey = null;
          const msg = err?.error?.message || err?.message || 'Error';
          this.showToast(this.transloco.translate('admin.flags.saveErrorToast', { message: msg }), 'error');
        }
      });
  }

  onSandboxChanged(isSandbox: boolean): void {
    this.paymentForm.isSandbox = isSandbox;
    const url = (this.paymentForm.iyzicoBaseUrl || '').trim();
    if (!url || url === 'https://sandbox-api.iyzipay.com' || url === 'https://api.iyzipay.com') {
      this.paymentForm.iyzicoBaseUrl = isSandbox ? 'https://sandbox-api.iyzipay.com' : 'https://api.iyzipay.com';
    }
  }

  savePaymentGatewaySettings(): void {
    if (this.savingPaymentSettings) return;
    this.savingPaymentSettings = true;

    this.subscriptionService.updateAdminPaymentSettings({
      activeProvider: this.paymentForm.activeProvider,
      isSandbox: this.paymentForm.isSandbox,
      iyzicoApiKey: this.paymentForm.iyzicoApiKey,
      iyzicoSecretKey: this.paymentForm.iyzicoSecretKey || undefined,
      iyzicoBaseUrl: this.paymentForm.iyzicoBaseUrl,
      paytrMerchantId: this.paymentForm.paytrMerchantId,
      paytrMerchantKey: this.paymentForm.paytrMerchantKey || undefined,
      paytrMerchantSalt: this.paymentForm.paytrMerchantSalt || undefined,
      stripeSecretKey: this.paymentForm.stripeSecretKey || undefined
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: saved => {
        this.savingPaymentSettings = false;
        this.hydratePaymentForm(saved);
        this.showToast(this.transloco.translate('admin.toast.paymentSaved', { provider: saved.activeProvider }), 'success');
      },
      error: err => {
        this.savingPaymentSettings = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('admin.toast.paymentSaveDefaultError');
        this.showToast(this.transloco.translate('admin.toast.paymentSaveError', { message: msg }), 'error');
      }
    });
  }

  private hydratePaymentForm(cfg: PaymentGatewaySettings): void {
    this.paymentSettings = cfg;
    this.paymentForm = {
      activeProvider: cfg.activeProvider || 'Unconfigured',
      isSandbox: cfg.isSandbox,
      iyzicoApiKey: cfg.iyzicoApiKey || '',
      iyzicoSecretKey: '',
      iyzicoBaseUrl: cfg.iyzicoBaseUrl || (cfg.isSandbox ? 'https://sandbox-api.iyzipay.com' : 'https://api.iyzipay.com'),
      paytrMerchantId: cfg.paytrMerchantId || '',
      paytrMerchantKey: '',
      paytrMerchantSalt: '',
      stripeSecretKey: ''
    };
  }

  assignUserPlan(user: User, planId: string): void {
    this.subscriptionService.adminAssignUserSubscription(user.id, { planId }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: summary => {
        user.subscriptionPlanId = summary.planId;
        user.monthlyAiTokenQuota = summary.monthlyAiTokenQuota;
        const locale = this.transloco.getActiveLang() === 'tr' ? 'tr-TR' : 'en-US';
        this.showToast(this.transloco.translate('admin.toast.planAssigned', {
          username: user.username,
          planName: summary.planName,
          tokens: summary.monthlyAiTokenQuota.toLocaleString(locale)
        }), 'success');
      },
      error: (err) => {
        const msg = err?.error?.message || err?.message || this.transloco.translate('admin.toast.planAssignDefaultError');
        this.showToast(this.transloco.translate('admin.toast.planAssignError', { message: msg }), 'error');
      }
    });
  }

  savePlanConfig(plan: SubscriptionPlan): void {
    this.subscriptionService.adminUpdatePlan(plan.id, {
      name: plan.name,
      tagline: plan.tagline,
      badgeText: plan.badgeText,
      monthlyPriceUsd: Number(plan.monthlyPriceUsd),
      yearlyPriceUsd: Number(plan.yearlyPriceUsd),
      monthlyPriceTry: Number(plan.monthlyPriceTry),
      yearlyPriceTry: Number(plan.yearlyPriceTry),
      maxShops: Number(plan.maxShops),
      monthlyAiTokenQuota: Number(plan.monthlyAiTokenQuota),
      maxMonthlyAiListings: Number(plan.maxMonthlyAiListings),
      maxBatchQueueSize: Number(plan.maxBatchQueueSize),
      allowedFeatures: plan.allowedFeatures,
      isPopular: plan.isPopular,
      isActive: plan.isActive
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: updated => {
        this.showToast(this.transloco.translate('admin.toast.planUpdated', {
          name: updated.name,
          priceUsd: updated.monthlyPriceUsd,
          maxShops: updated.maxShops
        }), 'success');
        this.loadData();
      },
      error: (err) => {
        const msg = err?.error?.message || err?.message || this.transloco.translate('admin.toast.planUpdateDefaultError');
        this.showToast(this.transloco.translate('admin.toast.planUpdateError', { message: msg }), 'error');
      }
    });
  }

  saveUser(user: User): void {
    const req: UpdateUserRequest = {
      email: user.email,
      role: user.role,
      assignedShopIds: user.assignedShopIds,
      monthlyAiTokenQuota: user.monthlyAiTokenQuota,
      isActive: user.isActive
    };

    this.apiService.updateAdminUser(user.id, req).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.showToast(this.transloco.translate('admin.toast.userSaved', {
          username: user.username,
          role: user.role
        }), 'success');
        this.loadData();
      },
      error: (err) => {
        const msg = err?.error?.error || err?.message || this.transloco.translate('admin.toast.userSaveDefaultError');
        this.showToast(this.transloco.translate('admin.toast.userSaveError', { message: msg }), 'error');
      }
    });
  }

  toggleStatus(user: User): void {
    this.apiService.toggleUserStatus(user.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        user.isActive = res.isActive;
        const statusWord = this.transloco.translate(res.isActive ? 'admin.toast.statusActiveWord' : 'admin.toast.statusSuspendedWord');
        this.showToast(this.transloco.translate('admin.toast.userStatusToggled', {
          username: user.username,
          status: statusWord
        }), 'success');
        this.loadData();
      },
      error: (err) => {
        const msg = err?.error?.error || err?.message || this.transloco.translate('admin.toast.userStatusDefaultError');
        this.showToast(this.transloco.translate('admin.toast.userStatusError', { message: msg }), 'error');
      }
    });
  }
}
