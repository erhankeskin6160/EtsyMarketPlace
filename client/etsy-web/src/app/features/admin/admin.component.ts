import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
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
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-admin',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule, TranslocoDirective],
  providers: [provideTranslocoScope('admin')],
  templateUrl: './admin.component.html',
  styleUrls: ['./admin.component.css']
})
export class AdminComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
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
    this.apiService.updateAdminUser(target.id, req).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.testingShopierConnection = false;
          this.showToast(res.message || 'Shopier bağlantısı doğrulandı.', 'success');
          this.shopierService.getSettings().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.toastMessage === message) {
        this.toastMessage = null;
      }
    }, 4500);
  }

  ngOnInit(): void {
    this.route.data.pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe(d => {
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
    this.apiService.getAdminUsers().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: res => {
        this.users = res || [];
        this.loadingUsers = false;
      },
      error: err => {
        this.loadingUsers = false;
        this.usersLoadError = err?.error?.message || err?.message || 'Kullanıcı listesi alınamadı.';
      }
    });

    this.apiService.getAuditLogs().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: res => this.logs = res,
      error: () => {}
    });

    this.apiService.getSystemStats().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: res => this.stats = res,
      error: () => {}
    });

    this.subscriptionService.loadPlans().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: res => this.plans = res.map(p => ({ ...p })),
      error: () => {}
    });

    this.subscriptionService.getAdminPaymentSettings().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: cfg => this.hydratePaymentForm(cfg),
      error: () => {}
    });

    this.apiService.getAdminNavlungoConfig().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: cfg => this.hydrateNavlungoConfig(cfg),
      error: () => {}
    });

    this.shopierService.getSettings().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: cfg => this.hydrateShopierSettings(cfg),
      error: () => {}
    });

    this.featureFlagService.getAdminFlags().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.enterpriseService.getGovernance().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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

    this.enterpriseService.getSupportTickets().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.enterpriseService.startReadOnlyImpersonation(user.id).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.showToast(this.transloco.translate('admin.enterprise.impersonateToast', { username: user.username }), 'info');
      },
      error: err => {
        this.showToast(err?.error?.message || err?.message || 'Destek görünümü başlatılamadı.', 'error');
      }
    });
  }

  forceLogout(user: User): void {
    this.enterpriseService.forceLogoutUser(user.id).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: () => {
          this.showToast(this.transloco.translate('admin.enterprise.ticketUpdatedToast', { id: tkt.id }), 'success');
        },
        error: err => {
          this.showToast(err?.error?.message || err?.message || 'Güncellenemedi.', 'error');
        }
      });
  }

  loadOperationsOverview(): void {
    this.operationsService.getOverview(this.opsPeriodDays).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.operationsService.refreshShopToken(shopId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.operationsService.forceSyncShop(shopId, 7).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.subscriptionService.adminAssignUserSubscription(user.id, { planId }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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

    this.apiService.updateAdminUser(user.id, req).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
    this.apiService.toggleUserStatus(user.id).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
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
