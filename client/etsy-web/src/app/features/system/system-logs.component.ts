import { markForCheckOnEmit } from '../../core/utils/onpush-rx.util';
import { appLogger } from '../../core/utils/app-logger.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { AuditLog } from '../../core/models/auth.models';
import { environment } from '../../../environments/environment';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

export interface LogEntry {
  timestamp: string;
  level: 'INFO' | 'WARN' | 'ERROR' | 'SUCCESS';
  module: string;
  message: string;
  messageKey?: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-system-logs',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t">
    <div class="logs-view">
      <!-- HEADER -->
      <div class="logs-header">
        <div class="header-left">
          <div class="icon-box">
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"></path>
              <polyline points="14 2 14 8 20 8"></polyline>
              <line x1="16" y1="13" x2="8" y2="13"></line>
              <line x1="16" y1="17" x2="8" y2="17"></line>
              <polyline points="10 9 9 9 8 9"></polyline>
            </svg>
          </div>
          <div>
            <h1 class="page-title">{{ t('settings.systemLogs.title') }}</h1>
            <p class="page-subtitle">{{ t('settings.systemLogs.subtitle') }}</p>
          </div>
        </div>

        <div class="header-right">
          <button class="btn-refresh-logs" (click)="loadLogs()" [disabled]="isLoading">
            {{ isLoading ? t('settings.systemLogs.loadingBtn') : t('settings.systemLogs.refreshBtn') }}
          </button>
          <button class="btn-export" (click)="exportLogs()">
            {{ t('settings.systemLogs.exportBtn') }}
          </button>
          <button class="btn-clear" (click)="clearLogs()">
            {{ t('settings.systemLogs.clearBtn') }}
          </button>
        </div>
      </div>

      <!-- SERVER STATS STRIP -->
      <div class="stats-strip">
        <div class="glass-card stat-card">
          <span class="stat-label">{{ t('settings.systemLogs.stats.vdsServerIp') }}</span>
          <span class="stat-val font-mono text-cyan">{{ apiHostLabel }}</span>
          <span class="stat-sub">{{ t('settings.systemLogs.stats.systemRunning') }}</span>
        </div>

        <div class="glass-card stat-card">
          <span class="stat-label">{{ t('settings.systemLogs.stats.sqliteDb') }}</span>
          <span class="stat-val text-emerald">{{ t('settings.systemLogs.stats.recordCount', { count: auditLogCount }) }}</span>
          <span class="stat-sub">{{ t('settings.systemLogs.stats.auditTableSub') }}</span>
        </div>

        <div class="glass-card stat-card">
          <span class="stat-label">{{ t('settings.systemLogs.stats.aiTokenUsage') }}</span>
          <span class="stat-val text-purple">{{ totalUsedAiTokens | number }} / 2.000.000</span>
          <span class="stat-sub">{{ t('settings.systemLogs.stats.aiQuotaSub') }}</span>
        </div>

        <div class="glass-card stat-card">
          <span class="stat-label">{{ t('settings.systemLogs.stats.oauthHealth') }}</span>
          <span class="stat-val text-orange">{{ t('settings.systemLogs.stats.shopValue', { shopId: activeShopId }) }}</span>
          <span class="stat-sub">{{ t('settings.systemLogs.stats.oauthSub') }}</span>
        </div>
      </div>

      <!-- LOG VIEWER TERMINAL -->
      <div class="glass-card terminal-card">
        <div class="terminal-bar">
          <div class="terminal-title">
            <span class="dot red"></span>
            <span class="dot yellow"></span>
            <span class="dot green"></span>
            <span class="terminal-name">{{ t('settings.systemLogs.terminal.name') }}</span>
          </div>

          <div class="terminal-filters">
            <label class="filter-chk">
              <input type="checkbox" [(ngModel)]="showInfo" />
              <span>INFO</span>
            </label>
            <label class="filter-chk">
              <input type="checkbox" [(ngModel)]="showWarn" />
              <span>WARN</span>
            </label>
            <label class="filter-chk">
              <input type="checkbox" [(ngModel)]="showError" />
              <span>ERROR</span>
            </label>
          </div>
        </div>

        <div class="terminal-body font-mono">
          <div *ngIf="filteredLogs.length === 0" class="log-line">
            <span class="log-msg text-muted">{{ t('settings.systemLogs.terminal.empty') }}</span>
          </div>
          <div *ngFor="let log of filteredLogs" class="log-line">
            <span class="log-time">{{ log.timestamp }}</span>
            <span class="log-badge" [ngClass]="log.level">{{ log.level }}</span>
            <span class="log-mod">[{{ log.module }}]</span>
            <span class="log-msg">{{ log.messageKey ? t(log.messageKey) : log.message }}</span>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .logs-view {
      padding: 24px;
      background: var(--bg-canvas);
      color: var(--text-secondary);
      min-height: calc(100dvh - 70px);
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 20px;
    }
    .logs-header {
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
      width: 44px;
      height: 44px;
      border-radius: 12px;
      background: linear-gradient(135deg, rgba(59, 130, 246, 0.2), rgba(37, 99, 235, 0.2));
      border: 1px solid rgba(59, 130, 246, 0.4);
      display: flex;
      align-items: center;
      justify-content: center;
      color: #3b82f6;
    }
    .page-title {
      font-size: 1.45rem;
      font-weight: 800;
      color: var(--text-primary);
      margin: 0;
    }
    .page-subtitle {
      font-size: 0.8rem;
      color: var(--text-muted);
      margin: 2px 0 0 0;
    }
    .header-right {
      display: flex;
      gap: 10px;
    }
    .btn-refresh-logs {
      background: linear-gradient(135deg, #059669, #10b981);
      border: none;
      color: #fff;
      padding: 10px 18px;
      border-radius: 8px;
      font-weight: 700;
      font-size: 0.82rem;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-refresh-logs:hover:not(:disabled) {
      filter: brightness(1.1);
      transform: translateY(-1px);
    }
    .btn-refresh-logs:disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }
    .btn-export {
      background: #2563eb;
      border: none;
      color: #fff;
      padding: 10px 18px;
      border-radius: 8px;
      font-weight: 600;
      font-size: 0.82rem;
      cursor: pointer;
    }
    .btn-clear {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-primary);
      padding: 10px 16px;
      border-radius: 8px;
      font-weight: 600;
      font-size: 0.82rem;
      cursor: pointer;
    }

    .stats-strip {
      display: grid;
      grid-template-columns: repeat(4, 1fr);
      gap: 16px;
    }
    .stat-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 18px;
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .stat-label {
      font-size: 0.72rem;
      font-weight: 700;
      color: var(--text-muted);
    }
    .stat-val {
      font-size: 1.25rem;
      font-weight: 800;
    }
    .stat-sub {
      font-size: 0.72rem;
      color: var(--text-muted);
    }
    .text-cyan { color: #06b6d4; }
    .text-emerald { color: var(--status-success); }
    .text-purple { color: #a855f7; }
    .text-orange { color: var(--accent-brand); }

    .terminal-card {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      overflow: hidden;
      display: flex;
      flex-direction: column;
      height: 480px;
    }
    .terminal-bar {
      background: #090d18;
      border-bottom: 1px solid var(--border-subtle);
      padding: 12px 18px;
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .terminal-title {
      display: flex;
      align-items: center;
      gap: 8px;
    }
    .dot {
      width: 10px;
      height: 10px;
      border-radius: 50%;
    }
    .red { background: #ef4444; }
    .yellow { background: #f59e0b; }
    .green { background: #10b981; }
    .terminal-name {
      font-size: 0.8rem;
      color: var(--text-muted);
      margin-left: 6px;
      font-family: monospace;
    }
    .terminal-filters {
      display: flex;
      gap: 14px;
    }
    .filter-chk {
      display: flex;
      align-items: center;
      gap: 6px;
      font-size: 0.75rem;
      color: var(--text-secondary);
      cursor: pointer;
    }

    .terminal-body {
      padding: 16px;
      overflow-y: auto;
      flex: 1;
      display: flex;
      flex-direction: column;
      gap: 8px;
      font-size: 0.8rem;
      line-height: 1.5;
    }
    .log-line {
      display: flex;
      gap: 12px;
      align-items: baseline;
    }
    .log-time {
      color: var(--text-muted);
      min-width: 80px;
    }
    .log-badge {
      font-size: 0.65rem;
      font-weight: 800;
      padding: 2px 6px;
      border-radius: 4px;
      min-width: 55px;
      text-align: center;
    }
    .INFO { background: rgba(59, 130, 246, 0.2); color: #60a5fa; }
    .WARN { background: rgba(245, 158, 11, 0.2); color: var(--status-warning); }
    .ERROR { background: rgba(239, 68, 68, 0.2); color: var(--status-danger); }
    .SUCCESS { background: rgba(16, 185, 129, 0.2); color: var(--status-success); }
    .log-mod {
      color: #a855f7;
      min-width: 140px;
    }
    .log-msg {
      color: var(--text-primary);
      word-break: break-all;
    }

    @media (max-width: 767.98px) {
      .stats-strip {
        grid-template-columns: repeat(2, 1fr);
      }
      .logs-header,
      .logs-toolbar {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .log-row {
        flex-direction: column;
        align-items: flex-start;
        gap: 4px;
      }
      .log-mod {
        min-width: 0;
      }
    }
  `]
})
export class SystemLogsComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  etsyApi = inject(EtsyApiService);

  showInfo = true;
  showWarn = true;
  showError = true;
  isLoading = false;

  auditLogCount = 42;
  totalUsedAiTokens = 124500;

  get activeShopId(): string {
    return this.etsyApi.activeShopId();
  }

  get apiHostLabel(): string {
    const base = (environment.apiBaseUrl || '').trim();
    if (base) {
      try {
        return new URL(base).host;
      } catch {
        return base;
      }
    }
    return typeof window !== 'undefined' && window.location?.host
      ? window.location.host
      : '/api';
  }

  logs: LogEntry[] = [
    { timestamp: '00:15:02', level: 'SUCCESS', module: 'ExchangeRateService', message: '', messageKey: 'settings.systemLogs.defaultLogs.exchangeRate' },
    { timestamp: '00:14:48', level: 'INFO', module: 'EtsyAccessTokenHandler', message: '', messageKey: 'settings.systemLogs.defaultLogs.oauthVerified' },
    { timestamp: '00:13:20', level: 'INFO', module: 'OrderFulfillmentService', message: '', messageKey: 'settings.systemLogs.defaultLogs.ordersFetched' },
    { timestamp: '00:11:05', level: 'SUCCESS', module: 'ShopVaultService', message: '', messageKey: 'settings.systemLogs.defaultLogs.vaultEncrypted' },
    { timestamp: '00:08:42', level: 'INFO', module: 'GeminiSparkCopilot', message: '', messageKey: 'settings.systemLogs.defaultLogs.copilotStarted' },
    { timestamp: '00:05:11', level: 'WARN', module: 'ShippingRateCalculator', message: '', messageKey: 'settings.systemLogs.defaultLogs.shippingWarn' },
    { timestamp: '23:58:30', level: 'INFO', module: 'SqliteDatabaseInitializer', message: '', messageKey: 'settings.systemLogs.defaultLogs.dbIntegrity' }
  ];

  ngOnInit(): void {
    this.loadLogs();
    this.loadStats();
  }

  loadStats(): void {
    this.etsyApi.getSystemStats().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (s) => {
        if (s) {
          this.auditLogCount = s.auditLogCount || this.auditLogCount;
          this.totalUsedAiTokens = s.totalUsedAiTokens || this.totalUsedAiTokens;
        }
      },
      error: () => {}
    });
  }

  loadLogs(): void {
    this.isLoading = true;
    this.etsyApi.getAuditLogs(150).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (auditLogs) => {
        this.isLoading = false;
        if (auditLogs && auditLogs.length > 0) {
          const locale = this.transloco.getActiveLang() === 'tr' ? 'tr-TR' : 'en-US';
          const mapped: LogEntry[] = auditLogs.map(a => {
            let lvl: LogEntry['level'] = 'INFO';
            const act = (a.action || '').toUpperCase();
            if (act.includes('FAIL') || act.includes('ERR')) lvl = 'ERROR';
            else if (act.includes('WARN')) lvl = 'WARN';
            else if (act.includes('SUCCESS') || act.includes('LOGIN') || act.includes('REGISTER')) lvl = 'SUCCESS';

            const d = a.timestamp ? new Date(a.timestamp) : new Date();
            const timeStr = !isNaN(d.getTime()) ? d.toLocaleTimeString(locale) : this.transloco.translate('settings.systemLogs.terminal.liveTime');
            const ipSuffix = a.ipAddress ? ` [IP: ${a.ipAddress}]` : '';

            return {
              timestamp: timeStr,
              level: lvl,
              module: a.username ? `${a.username} (${a.action})` : (a.action || 'Audit'),
              message: `${a.details || a.action}${ipSuffix}`
            };
          });

          this.logs = mapped;
          this.auditLogCount = Math.max(this.auditLogCount, auditLogs.length);
        }
      },
      error: (err) => {
        this.isLoading = false;
        appLogger.warn('Audit logs fetch fallback:', err);
      }
    });
  }

  get filteredLogs(): LogEntry[] {
    return this.logs.filter(l => {
      if (l.level === 'INFO' && !this.showInfo) return false;
      if (l.level === 'WARN' && !this.showWarn) return false;
      if (l.level === 'ERROR' && !this.showError) return false;
      return true;
    });
  }

  exportLogs(): void {
    const text = this.logs
      .map(l => `[${l.timestamp}] [${l.level}] [${l.module}] ${l.messageKey ? this.transloco.translate(l.messageKey) : l.message}`)
      .join('\n');
    const blob = new Blob([text], { type: 'text/plain' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `VdsSystemLogs_${Date.now()}.log`;
    a.click();
    URL.revokeObjectURL(url);
  }

  clearLogs(): void {
    this.logs = [];
  }
}
