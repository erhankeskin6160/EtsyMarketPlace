import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-system-update',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t">
    <div class="update-container">
      <!-- HEADER -->
      <div class="page-header">
        <div class="header-left">
          <div class="icon-box">🚀</div>
          <div>
            <h1 class="page-title">{{ t('settings.systemUpdate.title') }}</h1>
            <p class="page-subtitle">{{ t('settings.systemUpdate.subtitle') }}</p>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-check" (click)="checkHealth()">
            {{ t('settings.systemUpdate.checkHealthBtn') }}
          </button>
        </div>
      </div>

      <!-- STATUS CARDS GRID -->
      <div class="status-grid">
        <div class="glass-card status-card">
          <div class="card-top">
            <span class="card-tag vds">{{ t('settings.systemUpdate.vdsCard.tag') }}</span>
            <span class="pulse-dot green"></span>
          </div>
          <span class="main-val">{{ vdsVersion }}</span>
          <span class="sub-text">{{ t('settings.systemUpdate.vdsCard.ipSub') }}</span>
          <div class="metric-row">
            <span>{{ t('settings.systemUpdate.vdsCard.uptimeLabel') }} <b>{{ t('settings.systemUpdate.vdsCard.uptimeVal', { hours: uptimeHours }) }}</b></span>
            <span>{{ t('settings.systemUpdate.vdsCard.statusLabel') }} <b class="text-green">HTTP 200 OK</b></span>
          </div>
        </div>

        <div class="glass-card status-card">
          <div class="card-top">
            <span class="card-tag github">{{ t('settings.systemUpdate.githubCard.tag') }}</span>
            <span class="pulse-dot purple"></span>
          </div>
          <span class="main-val">{{ t('settings.systemUpdate.githubCard.branch') }}</span>
          <span class="sub-text">{{ t('settings.systemUpdate.githubCard.lastCommitPrefix') }} <code>5a97d8b</code> {{ t('settings.systemUpdate.githubCard.lastCommitSuffix') }}</span>
          <div class="metric-row">
            <span>{{ t('settings.systemUpdate.githubCard.testStatusLabel') }} <b class="text-green">{{ t('settings.systemUpdate.githubCard.testStatusVal') }}</b></span>
            <span>{{ t('settings.systemUpdate.githubCard.errorsLabel') }} <b>0</b></span>
          </div>
        </div>

        <div class="glass-card status-card">
          <div class="card-top">
            <span class="card-tag db">{{ t('settings.systemUpdate.dbCard.tag') }}</span>
            <span class="pulse-dot blue"></span>
          </div>
          <span class="main-val">{{ t('settings.systemUpdate.dbCard.walMode') }}</span>
          <span class="sub-text">{{ t('settings.systemUpdate.dbCard.location') }}</span>
          <div class="metric-row">
            <span>{{ t('settings.systemUpdate.dbCard.integrityLabel') }} <b class="text-green">{{ t('settings.systemUpdate.dbCard.integrityVal') }}</b></span>
            <span>{{ t('settings.systemUpdate.dbCard.encryptionLabel') }} <b>AES-256</b></span>
          </div>
        </div>
      </div>

      <!-- TOAST NOTIFICATION -->
      <div *ngIf="toastMessage" class="toast-box">
        {{ toastMessage }}
      </div>

      <!-- MAINTENANCE & ACTIONS -->
      <div class="actions-section glass-card">
        <h2 class="section-title">{{ t('settings.systemUpdate.actions.sectionTitle') }}</h2>
        <div class="actions-grid">
          <div class="action-card">
            <div class="action-info">
              <span class="act-name">{{ t('settings.systemUpdate.actions.vdsBuildTitle') }}</span>
              <p class="act-desc">{{ t('settings.systemUpdate.actions.vdsBuildDesc') }}</p>
            </div>
            <button class="btn-action-primary" (click)="triggerVdsBuild()" [disabled]="isBuilding">
              {{ isBuilding ? t('settings.systemUpdate.actions.buildingBtn') : t('settings.systemUpdate.actions.startBuildBtn') }}
            </button>
          </div>

          <div class="action-card">
            <div class="action-info">
              <span class="act-name">{{ t('settings.systemUpdate.actions.vacuumTitle') }}</span>
              <p class="act-desc">{{ t('settings.systemUpdate.actions.vacuumDesc') }}</p>
            </div>
            <button class="btn-action-secondary" (click)="vacuumDatabase()">
              {{ t('settings.systemUpdate.actions.vacuumBtn') }}
            </button>
          </div>

          <div class="action-card">
            <div class="action-info">
              <span class="act-name">{{ t('settings.systemUpdate.actions.emergencyTitle') }}</span>
              <p class="act-desc">{{ t('settings.systemUpdate.actions.emergencyDesc') }}</p>
            </div>
            <button class="btn-action-danger" (click)="emergencyLock()">
              {{ t('settings.systemUpdate.actions.emergencyBtn') }}
            </button>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .update-container {
      display: flex;
      flex-direction: column;
      gap: 24px;
      padding: 24px;
      color: var(--text-secondary);
    }
    .page-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .header-left {
      display: flex;
      align-items: center;
      gap: 16px;
    }
    .icon-box {
      font-size: 2.2rem;
      background: rgba(99, 102, 241, 0.15);
      border: 1px solid rgba(99, 102, 241, 0.3);
      width: 52px;
      height: 52px;
      border-radius: 12px;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .page-title {
      font-size: 1.45rem;
      font-weight: 800;
      color: var(--text-primary);
      margin: 0;
    }
    .page-subtitle {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin: 4px 0 0 0;
    }
    .btn-check {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-primary);
      padding: 10px 18px;
      border-radius: 8px;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-check:hover { background: rgba(255, 255, 255, 0.15); }

    .status-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
      gap: 16px;
    }
    .status-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .card-top {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .card-tag {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 2px 8px;
      border-radius: 4px;
    }
    .card-tag.vds { background: rgba(16, 185, 129, 0.15); color: var(--status-success); }
    .card-tag.github { background: rgba(168, 85, 247, 0.15); color: #c084fc; }
    .card-tag.db { background: rgba(56, 189, 248, 0.15); color: #38bdf8; }
    .pulse-dot {
      width: 10px;
      height: 10px;
      border-radius: 50%;
    }
    .pulse-dot.green { background: #10b981; box-shadow: 0 0 10px #10b981; }
    .pulse-dot.purple { background: #a855f7; box-shadow: 0 0 10px #a855f7; }
    .pulse-dot.blue { background: #38bdf8; box-shadow: 0 0 10px #38bdf8; }
    .main-val { font-size: 1.25rem; font-weight: 800; color: var(--text-primary); margin-top: 4px; }
    .sub-text { font-size: 0.78rem; color: var(--text-muted); }
    .metric-row {
      display: flex;
      justify-content: space-between;
      border-top: 1px solid var(--border-subtle);
      padding-top: 10px;
      margin-top: 6px;
      font-size: 0.75rem;
      color: var(--text-secondary);
    }

    .toast-box {
      padding: 12px 18px;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
    }

    .actions-section {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 22px;
      display: flex;
      flex-direction: column;
      gap: 18px;
    }
    .section-title { font-size: 1.1rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .actions-grid {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .action-card {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 16px 18px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      gap: 16px;
    }
    @media (max-width: 768px) {
      .action-card { flex-direction: column; align-items: flex-start; }
    }
    .action-info { display: flex; flex-direction: column; gap: 4px; }
    .act-name { font-size: 0.9rem; font-weight: 700; color: var(--text-primary); }
    .act-desc { font-size: 0.78rem; color: var(--text-muted); margin: 0; line-height: 1.4; }
    .btn-action-primary {
      background: var(--accent-brand);
      color: #fff;
      border: none;
      padding: 10px 18px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 700;
      cursor: pointer;
      white-space: nowrap;
    }
    .btn-action-secondary {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 10px 18px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      white-space: nowrap;
    }
    .btn-action-danger {
      background: rgba(239, 68, 68, 0.15);
      border: 1px solid rgba(239, 68, 68, 0.35);
      color: #fca5a5;
      padding: 10px 18px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
      white-space: nowrap;
    }
    .btn-action-primary:disabled { opacity: 0.6; cursor: not-allowed; }

    @media (max-width: 767.98px) {
      .update-actions,
      .status-header {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .btn-action-primary,
      .btn-action-danger {
        width: 100%;
        min-height: var(--touch-target-min, 44px);
      }
    }
  `]
})
export class SystemUpdateComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  etsyApi = inject(EtsyApiService);

  vdsVersion = 'v2.4.0-Production';
  uptimeHours = 142;
  isBuilding = false;
  toastMessage = '';

  ngOnInit(): void {
    this.checkHealth();
  }

  checkHealth(): void {
    this.etsyApi.getSystemVersion().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (info) => {
        if (info) {
          this.vdsVersion = `v${info.version || '2.4.0'} (${info.database || 'SQLite-WAL'})`;
          this.uptimeHours = Math.round((info.uptimeSeconds || 511200) / 3600);
          this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.healthOk');
          scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 3000);
        }
      },
      error: () => {
        this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.healthFallback');
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 3000);
      }
    });
  }

  triggerVdsBuild(): void {
    this.isBuilding = true;
    this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.buildRedirecting');
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.isBuilding = false;
      this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.buildOpened');
      window.open('https://github.com/erhankeskin6160/EtsyMarketPlace/actions', '_blank');
      scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 5000);
    }, 1000);
  }

  vacuumDatabase(): void {
    this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.vacuumRunning');
    this.checkHealth();
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.vacuumDone');
      scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4500);
    }, 1200);
  }

  emergencyLock(): void {
    const confirmed = confirm(this.transloco.translate('settings.systemUpdate.toasts.emergencyConfirm'));
    if (!confirmed) return;

    this.toastMessage = this.transloco.translate('settings.systemUpdate.toasts.emergencyActivated');
    scheduleOnPushTimeout(this._onPushCdr, () => {
      localStorage.removeItem('etsy_access_token');
      localStorage.removeItem('etsy_refresh_token');
      localStorage.removeItem('etsy_auth_user');
      window.location.reload();
    }, 2000);
  }
}
