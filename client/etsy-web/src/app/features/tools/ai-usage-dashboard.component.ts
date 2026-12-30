import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, AfterViewInit, OnDestroy, ViewChild, ElementRef, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef, effect } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { LocaleFormatService } from '../../core/i18n/locale-format.service';
import { EtsyApiService, AiProviderBalanceDto } from '../../core/services/etsy-api.service';
import { ThemeService } from '../../core/services/theme.service';
import { AiLogoComponent } from '../../core/components/ai-logo.component';
import { Chart, registerables } from 'chart.js';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

Chart.register(...registerables);

interface UsageRecord {
  id: number;
  createdAt: string;
  moduleName: string;
  provider: string;
  modelName: string;
  promptTokens: number;
  completionTokens: number;
  totalTokens: number;
  costUsd: number;
  costTry: number;
  status: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-ai-usage-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, AiLogoComponent, TranslocoDirective],
  providers: [provideTranslocoScope('tools')],
  template: `
    <ng-container *transloco="let t">
    <div class="usage-container">
      <!-- HEADER -->
      <div class="page-header">
        <div class="header-left">
          <div class="icon-box">📊</div>
          <div>
            <h1 class="page-title">{{ t('tools.aiUsage.title') }}</h1>
            <p class="page-subtitle">{{ t('tools.aiUsage.subtitle') }}</p>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-refresh" [disabled]="isLoadingBalances" (click)="loadData()">
            <span>{{ isLoadingBalances ? t('tools.aiUsage.refreshingBalances') : t('tools.aiUsage.refreshBalances') }}</span>
          </button>
        </div>
      </div>

      <!-- FILTER CONTROLS BAR: BRAND + PERIOD -->
      <div class="brand-selector-bar glass-card">
        <div class="selector-left">
          <!-- BRAND SELECTOR -->
          <div class="filter-item">
            <label class="selector-label">{{ t('tools.aiUsage.selectedBrandLabel') }}</label>
            <div class="dropdown-wrapper">
              <div class="brand-logo-preview" *ngIf="selectedBrand !== 'ALL' && selectedBrand !== 'ACTIVE_ONLY'">
                <app-ai-logo [provider]="selectedBrand" [size]="20"></app-ai-logo>
              </div>
              <select [(ngModel)]="selectedBrand" (change)="onBrandChange()" class="brand-dropdown">
                <option value="ALL">{{ t('tools.aiUsage.allProviders') }}</option>
                <option value="ACTIVE_ONLY">{{ t('tools.aiUsage.activeOnlyProviders') }}</option>
                <option *ngFor="let p of providerBalances" [value]="p.provider">
                  {{ p.provider }} {{ p.isActiveProvider ? t('tools.aiUsage.activePrimarySuffix') : (!p.isAvailable ? t('tools.aiUsage.unconfiguredSuffix') : '') }}
                </option>
              </select>
            </div>
          </div>

          <!-- PERIOD SELECTOR -->
          <div class="filter-item">
            <label class="selector-label">{{ t('tools.aiUsage.periodLabel') }}</label>
            <div class="dropdown-wrapper">
              <select [(ngModel)]="selectedPeriod" (change)="onPeriodChange()" class="period-dropdown">
                <option value="30d">{{ t('tools.aiUsage.periods.30dOption') }}</option>
                <option value="this_month">{{ t('tools.aiUsage.periods.thisMonthOption') }}</option>
                <option value="last_month">{{ t('tools.aiUsage.periods.lastMonthOption') }}</option>
                <option value="90d">{{ t('tools.aiUsage.periods.90dOption') }}</option>
                <option value="all">{{ t('tools.aiUsage.periods.allOption') }}</option>
              </select>
            </div>
          </div>
        </div>

        <div class="selector-right" *ngIf="activeProviderInfo">
          <div class="active-badge-pill">
            <app-ai-logo [provider]="activeProviderInfo.provider" [size]="16"></app-ai-logo>
            <span class="active-text">{{ t('tools.aiUsage.activePrimaryEngine') }} <strong>{{ activeProviderInfo.provider }} ({{ activeProviderInfo.activeModel }})</strong></span>
          </div>
        </div>
      </div>

      <!-- KPI METRICS STRIP (STRICT ZERO-MOCK: ONLY LIVE/SQLITE VALUES) -->
      <div class="kpi-grid">
        <div class="kpi-card">
          <span class="kpi-label">{{ t('tools.aiUsage.kpi.tokensUsed', { period: getPeriodLabel() }) }}</span>
          <span class="kpi-val text-blue">{{ displayTokens | number }}</span>
          <span class="kpi-sub">{{ t('tools.aiUsage.kpi.inputOutput', { prompt: (displayPromptTokens | number), completion: (displayCompletionTokens | number) }) }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('tools.aiUsage.kpi.costSpent', { period: getPeriodLabel() }) }}</span>
          <span class="kpi-val text-green">\${{ displayCostUsd | number:'1.2-4' }}</span>
          <span class="kpi-sub">₺{{ displayCostTry | number:'1.2-2' }} TRY</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('tools.aiUsage.kpi.remainingBalance') }}</span>
          <span class="kpi-val text-emerald">\${{ displayRemainingBalanceUsd | number:'1.2-2' }}</span>
          <span class="kpi-sub highlight-try">₺{{ displayRemainingBalanceTry | number:'1.2-2' }} TRY</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('tools.aiUsage.kpi.totalCalls') }}</span>
          <span class="kpi-val text-purple">{{ t('tools.aiUsage.kpi.callsCount', { count: displayCalls }) }}</span>
          <span class="kpi-sub">{{ selectedBrand === 'ALL' || selectedBrand === 'ACTIVE_ONLY' ? t('tools.aiUsage.kpi.selectedProvidersTotal') : t('tools.aiUsage.kpi.brandTotalCalls', { brand: selectedBrand }) }}</span>
        </div>
      </div>

      <!-- PROFESSIONAL ANALYTICS & CHARTS SECTION -->
      <div class="charts-row">
        <!-- DONUT CHART: Brand Token Distribution -->
        <div class="chart-card glass-card">
          <div class="chart-header">
            <div>
              <h3 class="chart-title">{{ t('tools.aiUsage.charts.donutTitle') }}</h3>
              <p class="chart-subtitle">{{ t('tools.aiUsage.charts.donutSubtitle', { period: getPeriodLabel() }) }}</p>
            </div>
            <div class="chart-tag">{{ getPeriodLabel() }}</div>
          </div>
          <div class="chart-body">
            <canvas #tokenDonutCanvas></canvas>
            <div *ngIf="isDonutEmpty" class="chart-empty-overlay">
              <span class="empty-icon">📊</span>
              <span>{{ t('tools.aiUsage.charts.donutEmpty') }}</span>
            </div>
          </div>
        </div>

        <!-- BAR CHART: Module Token Breakdown -->
        <div class="chart-card glass-card">
          <div class="chart-header">
            <div>
              <h3 class="chart-title">{{ t('tools.aiUsage.charts.barTitle') }}</h3>
              <p class="chart-subtitle">{{ selectedBrand === 'ALL' || selectedBrand === 'ACTIVE_ONLY' ? t('tools.aiUsage.charts.barSubtitleAll') : t('tools.aiUsage.charts.barSubtitleBrand', { brand: selectedBrand }) }}</p>
            </div>
            <div class="chart-tag">{{ t('tools.aiUsage.charts.barTag') }}</div>
          </div>
          <div class="chart-body">
            <canvas #moduleBarCanvas></canvas>
            <div *ngIf="isBarEmpty" class="chart-empty-overlay">
              <span class="empty-icon">📉</span>
              <span>{{ t('tools.aiUsage.charts.barEmpty') }}</span>
            </div>
          </div>
        </div>
      </div>

      <!-- SELECTED BRAND DEEP-DIVE CARD (WHEN A SPECIFIC BRAND IS SELECTED) -->
      <div class="brand-focus-card glass-card" *ngIf="selectedBrand !== 'ALL' && selectedBrand !== 'ACTIVE_ONLY' && selectedBrandInfo">
        <div class="focus-header">
          <div class="focus-title-group">
            <span class="brand-avatar-box" [ngClass]="getBrandClass(selectedBrandInfo.provider)">
              <app-ai-logo [provider]="selectedBrandInfo.provider" [size]="36"></app-ai-logo>
            </span>
            <div>
              <div class="brand-title-row">
                <h2 class="focus-brand-name">{{ selectedBrandInfo.provider }}</h2>
                <span class="active-tag" *ngIf="selectedBrandInfo.isActiveProvider">{{ t('tools.aiUsage.focus.activePrimaryTag') }}</span>
                <span class="status-pill" [class.success]="selectedBrandInfo.isAvailable">
                  {{ selectedBrandInfo.isAvailable ? t('tools.aiUsage.focus.onlineReady') : t('tools.aiUsage.focus.notConfigured') }}
                </span>
              </div>
              <p class="focus-model-text">
                {{ t('tools.aiUsage.focus.activeModel') }} <strong>{{ selectedBrandInfo.activeModel }}</strong> &nbsp;|&nbsp; 
                {{ t('tools.aiUsage.focus.unitTariff') }} <span class="text-slate">{{ selectedBrandInfo.tokenUnitTariff }}</span>
              </p>
            </div>
          </div>

          <div class="focus-topup-actions">
            <a [href]="selectedBrandInfo.topUpUrl" target="_blank" rel="noopener noreferrer" class="btn-topup" *ngIf="selectedBrandInfo.isAvailable">
              {{ t('tools.aiUsage.focus.topUpBtn', { provider: selectedBrandInfo.provider }) }}
            </a>
            <a routerLink="/settings/ai-models" class="btn-topup btn-setup" *ngIf="!selectedBrandInfo.isAvailable">
              {{ t('tools.aiUsage.focus.setupKeyBtn', { provider: selectedBrandInfo.provider }) }}
            </a>
          </div>
        </div>

        <div class="focus-metrics-row">
          <div class="focus-metric-box remaining-box">
            <span class="f-label">{{ t('tools.aiUsage.focus.remainingUsd') }}</span>
            <span class="f-val-usd" [class.zero-val]="!selectedBrandInfo.isAvailable">\${{ selectedBrandInfo.totalBalanceUsd | number:'1.2-2' }}</span>
            <span class="f-val-try" [class.zero-val]="!selectedBrandInfo.isAvailable">₺{{ (selectedBrandInfo.totalBalanceUsd * exchangeRate) | number:'1.2-2' }} TRY</span>
            <span class="f-status-msg">{{ selectedBrandInfo.statusMessage }}</span>
          </div>

          <div class="focus-metric-box">
            <span class="f-label">{{ t('tools.aiUsage.focus.spentAmount', { period: getPeriodLabel() }) }}</span>
            <span class="f-val-cost">\${{ selectedBrandInfo.totalCostUsd | number:'1.2-4' }}</span>
            <span class="f-sub-try">₺{{ (selectedBrandInfo.totalCostUsd * exchangeRate) | number:'1.2-2' }} TRY</span>
            <span class="f-sub-desc">{{ t('tools.aiUsage.focus.periodicSqliteSpend') }}</span>
          </div>

          <div class="focus-metric-box">
            <span class="f-label">{{ t('tools.aiUsage.focus.tokensUsed', { period: getPeriodLabel() }) }}</span>
            <span class="f-val-num text-blue">{{ selectedBrandInfo.totalTokensUsed | number }}</span>
            <span class="f-token-detail">
              {{ t('tools.aiUsage.focus.inputLabel') }} {{ selectedBrandInfo.promptTokensUsed | number }} &nbsp;|&nbsp; {{ t('tools.aiUsage.focus.outputLabel') }} {{ selectedBrandInfo.completionTokensUsed | number }}
            </span>
            <span class="f-sub-desc">{{ t('tools.aiUsage.focus.actualSqliteUsage') }}</span>
          </div>

          <div class="focus-metric-box">
            <span class="f-label">{{ t('tools.aiUsage.focus.totalApiCalls') }}</span>
            <span class="f-val-num text-purple">{{ t('tools.aiUsage.focus.requestsCount', { count: selectedBrandInfo.totalApiRequests }) }}</span>
            <span class="f-key-masked">{{ t('tools.aiUsage.focus.apiKeyLabel') }} <code>{{ selectedBrandInfo.maskedApiKey }}</code></span>
            <span class="f-sub-desc">{{ t('tools.aiUsage.focus.storedInSqlite') }}</span>
          </div>
        </div>
      </div>

      <!-- ALL BRANDS CARDS GRID (WHEN 'ALL' OR 'ACTIVE_ONLY' IS SELECTED) -->
      <div class="provider-grid" *ngIf="selectedBrand === 'ALL' || selectedBrand === 'ACTIVE_ONLY'">
        <div class="glass-card provider-card" 
             *ngFor="let p of displayedProviderBalances" 
             [class.is-primary]="p.isActiveProvider"
             [class.unconfigured-card]="!p.isAvailable">
          <div class="provider-header">
            <div class="provider-badge-wrap">
              <app-ai-logo [provider]="p.provider" [size]="24"></app-ai-logo>
              <span class="provider-badge" [ngClass]="getBrandClass(p.provider)">{{ p.provider }}</span>
            </div>
            <span class="primary-indicator" *ngIf="p.isActiveProvider">{{ t('tools.aiUsage.card.activeEngine') }}</span>
            <span class="unconfigured-indicator" *ngIf="!p.isAvailable">{{ t('tools.aiUsage.card.notConfigured') }}</span>
          </div>

          <div class="card-balance-banner" [class.unconfigured-banner]="!p.isAvailable">
            <div class="banner-left">
              <span class="banner-label">{{ t('tools.aiUsage.card.remainingBalance') }}</span>
              <span class="banner-usd" [class.zero-val]="!p.isAvailable">\${{ p.totalBalanceUsd | number:'1.2-2' }}</span>
            </div>
            <div class="banner-right">
              <span class="banner-try" [class.zero-val]="!p.isAvailable">₺{{ (p.totalBalanceUsd * exchangeRate) | number:'1.2-2' }} TRY</span>
            </div>
          </div>

          <p class="provider-desc">
            {{ t('tools.aiUsage.card.modelLabel') }} <strong>{{ p.activeModel }}</strong><br>
            <small class="tariff-hint">{{ p.tokenUnitTariff }}</small>
            <span class="unconfigured-hint" *ngIf="!p.isAvailable">{{ t('tools.aiUsage.card.unconfiguredHint') }}</span>
          </p>

          <div class="provider-meta">
            <div class="meta-item">
              <span class="m-label">{{ t('tools.aiUsage.card.tokensUsed') }}</span>
              <span class="m-val"><b>{{ p.totalTokensUsed | number }}</b></span>
            </div>
            <div class="meta-item">
              <span class="m-label">{{ t('tools.aiUsage.card.totalRequests') }}</span>
              <span class="m-val"><b>{{ t('tools.aiUsage.card.callsCount', { count: p.totalApiRequests }) }}</b></span>
            </div>
            <div class="meta-item">
              <span class="m-label">{{ t('tools.aiUsage.card.cost') }}</span>
              <span class="m-val text-green"><b>\${{ p.totalCostUsd | number:'1.2-4' }}</b></span>
            </div>
          </div>

          <div class="card-footer-action">
            <a [href]="p.topUpUrl" target="_blank" rel="noopener noreferrer" class="card-btn-topup" *ngIf="p.isAvailable">
              {{ t('tools.aiUsage.card.topUp') }}
            </a>
            <a routerLink="/settings/ai-models" class="card-btn-setup" *ngIf="!p.isAvailable">
              {{ t('tools.aiUsage.card.addKey') }}
            </a>
            <button type="button" class="btn-inspect-brand" (click)="selectBrand(p.provider)">
              {{ t('tools.aiUsage.card.inspectDetails') }}
            </button>
          </div>
        </div>
      </div>

      <!-- USAGE HISTORY TABLE (ZERO-MOCK: ONLY FROM SQLITE) -->
      <div class="history-section glass-card">
        <div class="table-header">
          <div>
            <h2 class="table-title">
              {{ selectedBrand === 'ALL' || selectedBrand === 'ACTIVE_ONLY' ? t('tools.aiUsage.history.titleAll', { period: getPeriodLabel() }) : t('tools.aiUsage.history.titleBrand', { brand: selectedBrand, period: getPeriodLabel() }) }}
            </h2>
            <p class="table-subtitle">{{ t('tools.aiUsage.history.subtitle') }}</p>
          </div>
          <div class="filter-row">
            <select [(ngModel)]="selectedBrand" class="filter-select" (change)="onBrandChange()">
              <option value="ALL">{{ t('tools.aiUsage.history.filterAll') }}</option>
              <option value="ACTIVE_ONLY">{{ t('tools.aiUsage.history.filterActiveOnly') }}</option>
              <option *ngFor="let p of providerBalances" [value]="p.provider">{{ p.provider }}</option>
            </select>
          </div>
        </div>

        <div class="table-responsive">
          <table class="data-table">
            <thead>
              <tr>
                <th>{{ t('tools.aiUsage.history.colTime') }}</th>
                <th>{{ t('tools.aiUsage.history.colModule') }}</th>
                <th>{{ t('tools.aiUsage.history.colProvider') }}</th>
                <th>{{ t('tools.aiUsage.history.colModel') }}</th>
                <th>{{ t('tools.aiUsage.history.colPromptCompletion') }}</th>
                <th>{{ t('tools.aiUsage.history.colTotalTokens') }}</th>
                <th>{{ t('tools.aiUsage.history.colCostUsd') }}</th>
                <th>{{ t('tools.aiUsage.history.colCostTry') }}</th>
                <th>{{ t('tools.aiUsage.history.colStatus') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let item of filteredHistory">
                <td class="cell-time">{{ item.createdAt | slice:11:19 }}</td>
                <td class="cell-module"><b>{{ item.moduleName }}</b></td>
                <td>
                  <div class="table-brand-cell">
                    <app-ai-logo [provider]="item.provider" [size]="18"></app-ai-logo>
                    <span class="badge" [ngClass]="getBrandClass(item.provider)">{{ item.provider }}</span>
                  </div>
                </td>
                <td class="cell-model"><code>{{ item.modelName }}</code></td>
                <td>{{ item.promptTokens | number }} / {{ item.completionTokens | number }}</td>
                <td><b>{{ item.totalTokens | number }}</b></td>
                <td class="text-green">\${{ item.costUsd | number:'1.4-4' }}</td>
                <td class="text-emerald">₺{{ item.costTry | number:'1.2-2' }}</td>
                <td>
                  <span class="status-dot green"></span>
                  <span class="status-text">{{ item.status }}</span>
                </td>
              </tr>
              <tr *ngIf="filteredHistory.length === 0">
                <td colspan="9" class="empty-table-cell">
                  {{ selectedBrand === 'ALL' || selectedBrand === 'ACTIVE_ONLY' ? t('tools.aiUsage.history.emptyAll', { period: getPeriodLabel() }) : t('tools.aiUsage.history.emptyBrand', { brand: selectedBrand }) }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .usage-container {
      display: flex;
      flex-direction: column;
      gap: 20px;
      padding: 24px 32px;
      color: var(--text-secondary);
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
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
      background: rgba(14, 165, 233, 0.15);
      border: 1px solid rgba(14, 165, 233, 0.3);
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
      letter-spacing: -0.3px;
    }
    .page-subtitle {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin: 4px 0 0 0;
    }
    .btn-refresh {
      background: linear-gradient(135deg, rgba(56, 189, 248, 0.2), rgba(16, 185, 129, 0.2));
      border: 1px solid rgba(56, 189, 248, 0.35);
      color: #38bdf8;
      padding: 10px 20px;
      border-radius: 8px;
      font-weight: 700;
      font-size: 0.88rem;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-refresh:hover {
      background: rgba(56, 189, 248, 0.3);
      color: #fff;
      transform: translateY(-1px);
    }
    .btn-refresh:disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }

    /* BRAND & PERIOD SELECTOR BAR */
    .brand-selector-bar {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 14px 20px;
      border-radius: 12px;
      background: var(--bg-canvas);
      border: 1px solid rgba(59, 130, 246, 0.25);
      flex-wrap: wrap;
      gap: 14px;
    }
    .selector-left {
      display: flex;
      align-items: center;
      gap: 20px;
      flex-wrap: wrap;
    }
    .filter-item {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .dropdown-wrapper {
      display: flex;
      align-items: center;
      gap: 8px;
    }
    .brand-logo-preview {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 4px;
      background: var(--bg-surface-subtle);
      border-radius: 6px;
      border: 1px solid var(--border-subtle);
    }
    .selector-label {
      font-size: 0.78rem;
      font-weight: 800;
      color: var(--text-muted);
      letter-spacing: 0.5px;
    }
    .brand-dropdown {
      background: var(--bg-surface);
      color: var(--text-primary);
      border: 1px solid var(--border-strong);
      border-radius: 8px;
      padding: 8px 14px;
      font-size: 0.88rem;
      font-weight: 700;
      cursor: pointer;
      outline: none;
      min-width: 250px;
    }
    .brand-dropdown:focus {
      border-color: #38bdf8;
      box-shadow: 0 0 0 2px rgba(56, 189, 248, 0.25);
    }
    .period-dropdown {
      background: var(--bg-surface);
      color: #38bdf8;
      border: 1px solid rgba(56, 189, 248, 0.35);
      border-radius: 8px;
      padding: 8px 14px;
      font-size: 0.88rem;
      font-weight: 700;
      cursor: pointer;
      outline: none;
    }
    .period-dropdown:focus {
      border-color: #38bdf8;
      box-shadow: 0 0 0 2px rgba(56, 189, 248, 0.25);
    }
    .active-badge-pill {
      display: flex;
      align-items: center;
      gap: 8px;
      background: rgba(16, 185, 129, 0.12);
      border: 1px solid rgba(16, 185, 129, 0.3);
      padding: 6px 14px;
      border-radius: 20px;
      font-size: 0.78rem;
      color: var(--status-success);
    }

    /* KPI GRID */
    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
      gap: 16px;
    }
    .kpi-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 18px 20px;
      display: flex;
      flex-direction: column;
    }
    .kpi-label { font-size: 0.72rem; color: var(--text-muted); font-weight: 700; letter-spacing: 0.4px; }
    .kpi-val { font-size: 1.7rem; font-weight: 800; margin: 4px 0; }
    .kpi-sub { font-size: 0.76rem; color: var(--text-muted); }
    .highlight-try {
      color: var(--status-success);
      font-weight: 700;
    }
    .text-blue { color: #38bdf8; }
    .text-green { color: var(--status-success); }
    .text-emerald { color: var(--status-success); }
    .text-purple { color: #c084fc; }

    /* CHARTS SECTION */
    .charts-row {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 280px), 1fr));
      gap: 18px;
    }
    .chart-card {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 20px 24px;
      display: flex;
      flex-direction: column;
      position: relative;
    }
    .chart-header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      margin-bottom: 14px;
    }
    .chart-title {
      font-size: 1.02rem;
      font-weight: 700;
      color: var(--text-primary);
      margin: 0;
    }
    .chart-subtitle {
      font-size: 0.76rem;
      color: var(--text-muted);
      margin: 3px 0 0 0;
    }
    .chart-tag {
      font-size: 0.68rem;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 6px;
      background: rgba(56, 189, 248, 0.15);
      color: #38bdf8;
      border: 1px solid rgba(56, 189, 248, 0.3);
    }
    .chart-body {
      position: relative;
      height: 250px;
      width: 100%;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .chart-body canvas {
      max-height: 250px;
      width: 100% !important;
    }
    .chart-empty-overlay {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 8px;
      background: rgba(13, 21, 39, 0.88);
      border-radius: 10px;
      color: var(--text-muted);
      font-size: 0.82rem;
      font-weight: 600;
      text-align: center;
      pointer-events: none;
    }
    .chart-empty-overlay .empty-icon {
      font-size: 1.8rem;
      opacity: 0.7;
    }

    /* BRAND FOCUS CARD */
    .brand-focus-card {
      background: linear-gradient(145deg, #0f192f, #090e1a);
      border: 1px solid rgba(56, 189, 248, 0.3);
      border-radius: 16px;
      padding: 24px 28px;
      display: flex;
      flex-direction: column;
      gap: 20px;
      box-shadow: var(--shadow-sm);
    }
    .focus-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      border-bottom: 1px solid var(--border-subtle);
      padding-bottom: 16px;
    }
    .focus-title-group {
      display: flex;
      align-items: center;
      gap: 18px;
    }
    .brand-avatar-box {
      width: 58px;
      height: 58px;
      border-radius: 14px;
      display: flex;
      align-items: center;
      justify-content: center;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
    }
    .brand-avatar-box.deepseek { background: rgba(2, 132, 199, 0.15); border-color: rgba(2, 132, 199, 0.35); }
    .brand-avatar-box.gemini { background: rgba(155, 114, 203, 0.15); border-color: rgba(155, 114, 203, 0.35); }
    .brand-avatar-box.openai { background: rgba(16, 185, 129, 0.15); border-color: rgba(16, 185, 129, 0.35); }
    .brand-avatar-box.claude { background: rgba(217, 119, 6, 0.15); border-color: rgba(217, 119, 6, 0.35); }
    .brand-avatar-box.grok { background: rgba(248, 250, 252, 0.1); border-color: rgba(248, 250, 252, 0.25); }

    .brand-title-row {
      display: flex;
      align-items: center;
      gap: 12px;
    }
    .focus-brand-name {
      font-size: 1.45rem;
      font-weight: 800;
      color: var(--text-primary);
      margin: 0;
    }
    .active-tag {
      background: rgba(245, 158, 11, 0.2);
      border: 1px solid rgba(245, 158, 11, 0.4);
      color: var(--status-warning);
      font-size: 0.72rem;
      font-weight: 800;
      padding: 3px 8px;
      border-radius: 6px;
    }
    .status-pill {
      font-size: 0.72rem;
      padding: 3px 8px;
      border-radius: 6px;
      background: var(--bg-surface-subtle);
      color: var(--text-muted);
      border: 1px solid var(--border-subtle);
    }
    .status-pill.success {
      background: rgba(16, 185, 129, 0.2);
      color: var(--status-success);
      border-color: rgba(16, 185, 129, 0.3);
    }
    .focus-model-text {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin: 4px 0 0 0;
    }
    .text-slate { color: var(--text-muted); font-size: 0.8rem; }
    .btn-topup {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      background: var(--accent-brand);
      color: #fff;
      text-decoration: none;
      padding: 10px 18px;
      border-radius: 8px;
      font-weight: 700;
      font-size: 0.88rem;
      transition: all 0.2s;
      border: 1px solid var(--border-subtle);
    }
    .btn-topup:hover {
      background: linear-gradient(135deg, #1d4ed8, #1e40af);
      transform: translateY(-1px);
      box-shadow: 0 4px 12px rgba(37, 99, 235, 0.4);
    }
    .btn-setup {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-strong);
      color: var(--text-secondary);
    }
    .btn-setup:hover {
      background: rgba(255, 255, 255, 0.15);
    }

    .focus-metrics-row {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 16px;
    }
    .focus-metric-box {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 16px 18px;
      display: flex;
      flex-direction: column;
    }
    .focus-metric-box.remaining-box {
      border-color: var(--status-success-border);
      background: var(--status-success-soft);
    }
    .f-label { font-size: 0.72rem; color: var(--text-muted); font-weight: 700; }
    .f-val-usd { font-size: 1.85rem; font-weight: 800; color: var(--status-success); margin-top: 4px; }
    .f-val-try { font-size: 1.05rem; font-weight: 700; color: var(--status-success); }
    .f-status-msg { font-size: 0.74rem; color: var(--text-muted); margin-top: 6px; }
    .f-val-cost { font-size: 1.5rem; font-weight: 800; color: var(--status-success); margin-top: 4px; }
    .f-sub-try { font-size: 0.85rem; color: var(--text-muted); font-weight: 600; }
    .f-val-num { font-size: 1.6rem; font-weight: 800; margin-top: 4px; }
    .f-token-detail { font-size: 0.78rem; color: var(--text-secondary); margin-top: 4px; }
    .f-sub-desc { font-size: 0.72rem; color: var(--text-muted); margin-top: 4px; }
    .f-key-masked { margin-top: 4px; font-size: 0.8rem; color: var(--text-muted); }
    .f-key-masked code { background: rgba(0, 0, 0, 0.3); padding: 2px 6px; border-radius: 4px; color: #38bdf8; }

    /* PROVIDER CARDS GRID */
    .provider-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
      gap: 16px;
    }
    .provider-card {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 18px 20px;
      display: flex;
      flex-direction: column;
      gap: 14px;
      transition: all 0.2s;
    }
    .provider-card:hover {
      border-color: rgba(56, 189, 248, 0.35);
      transform: translateY(-2px);
    }
    .provider-card.is-primary {
      border-color: var(--status-success-border);
      background: var(--bg-surface);
    }
    .provider-card.unconfigured-card {
      opacity: 0.72;
      border-style: dashed;
      border-color: var(--border-subtle);
      background: var(--bg-surface-subtle);
    }
    .provider-card.unconfigured-card:hover {
      opacity: 0.95;
      border-style: solid;
      border-color: var(--border-strong);
    }

    .provider-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .provider-badge-wrap {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .provider-badge {
      font-size: 0.85rem;
      font-weight: 800;
      padding: 4px 10px;
      border-radius: 6px;
    }
    .provider-badge.deepseek { background: rgba(2, 132, 199, 0.2); color: #38bdf8; }
    .provider-badge.gemini { background: rgba(155, 114, 203, 0.2); color: #c084fc; }
    .provider-badge.openai { background: rgba(16, 185, 129, 0.2); color: var(--status-success); }
    .provider-badge.claude { background: rgba(217, 119, 6, 0.2); color: var(--status-warning); }
    .provider-badge.grok { background: rgba(248, 250, 252, 0.15); color: var(--text-primary); }

    .primary-indicator {
      font-size: 0.72rem;
      color: var(--status-success);
      font-weight: 700;
      background: rgba(16, 185, 129, 0.15);
      padding: 2px 8px;
      border-radius: 12px;
      border: 1px solid rgba(16, 185, 129, 0.3);
    }
    .unconfigured-indicator {
      font-size: 0.7rem;
      color: var(--text-muted);
      background: var(--bg-surface-subtle);
      padding: 2px 8px;
      border-radius: 10px;
      border: 1px solid var(--border-subtle);
    }

    .card-balance-banner {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 10px 14px;
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .unconfigured-banner {
      background: var(--bg-surface);
      border-color: var(--border-subtle);
    }

    .banner-left { display: flex; flex-direction: column; }
    .banner-label { font-size: 0.68rem; color: var(--text-muted); font-weight: 700; }
    .banner-usd { font-size: 1.25rem; font-weight: 800; color: var(--status-success); }
    .banner-right { text-align: right; }
    .banner-try { font-size: 0.88rem; font-weight: 700; color: var(--status-success); }
    .zero-val {
      color: var(--text-muted) !important;
    }

    .provider-desc {
      font-size: 0.8rem;
      color: var(--text-secondary);
      margin: 0;
      line-height: 1.4;
    }
    .tariff-hint { color: var(--text-muted); font-size: 0.72rem; }
    .unconfigured-hint {
      display: block;
      color: #eab308;
      font-size: 0.72rem;
      margin-top: 4px;
      font-style: italic;
    }

    .provider-meta {
      display: flex;
      justify-content: space-between;
      border-top: 1px solid var(--border-subtle);
      padding-top: 10px;
    }
    .meta-item { display: flex; flex-direction: column; }
    .m-label { font-size: 0.68rem; color: var(--text-muted); }
    .m-val { font-size: 0.82rem; color: var(--text-primary); margin-top: 2px; }
    .card-footer-action {
      display: flex;
      gap: 8px;
      margin-top: 4px;
    }
    .card-btn-topup {
      flex: 1;
      text-align: center;
      background: rgba(37, 99, 235, 0.2);
      border: 1px solid rgba(37, 99, 235, 0.4);
      color: #60a5fa;
      padding: 7px 10px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      text-decoration: none;
      transition: all 0.2s;
    }
    .card-btn-topup:hover {
      background: #2563eb;
      color: #fff;
    }
    .card-btn-setup {
      flex: 1;
      text-align: center;
      background: var(--bg-surface-subtle);
      border: 1px dashed var(--border-strong);
      color: var(--text-muted);
      padding: 7px 10px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      text-decoration: none;
      transition: all 0.2s;
    }
    .card-btn-setup:hover {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
      border-style: solid;
    }
    .btn-inspect-brand {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 7px 10px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-inspect-brand:hover {
      background: rgba(255, 255, 255, 0.15);
      color: var(--text-primary);
    }

    /* HISTORY TABLE */
    .history-section {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 22px 26px;
    }
    .table-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 18px;
    }
    .table-title {
      font-size: 1.15rem;
      font-weight: 700;
      color: var(--text-primary);
      margin: 0;
    }
    .table-subtitle {
      font-size: 0.8rem;
      color: var(--text-muted);
      margin: 4px 0 0 0;
    }
    .filter-select {
      background: var(--bg-input);
      color: var(--text-primary);
      border: 1px solid var(--border-subtle);
      border-radius: 6px;
      padding: 6px 12px;
      font-size: 0.82rem;
      font-weight: 600;
    }
    .table-responsive {
      overflow-x: auto;
    }
    .data-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.82rem;
    }
    .data-table th {
      text-align: left;
      padding: 10px 12px;
      border-bottom: 1px solid var(--border-subtle);
      color: var(--text-muted);
      font-weight: 700;
    }
    .data-table td {
      padding: 10px 12px;
      border-bottom: 1px solid var(--border-subtle);
      color: var(--text-secondary);
    }
    .cell-time { color: var(--text-muted); }
    .cell-module { color: var(--text-primary); }
    .table-brand-cell {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .cell-model code {
      color: #38bdf8;
      background: var(--bg-surface);
      padding: 2px 6px;
      border-radius: 4px;
    }
    .badge {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 2px 6px;
      border-radius: 4px;
    }
    .badge.deepseek { background: rgba(2, 132, 199, 0.2); color: #38bdf8; }
    .badge.gemini { background: rgba(155, 114, 203, 0.2); color: #c084fc; }
    .badge.openai { background: rgba(16, 185, 129, 0.2); color: var(--status-success); }
    .badge.claude { background: rgba(217, 119, 6, 0.2); color: var(--status-warning); }
    .badge.grok { background: rgba(248, 250, 252, 0.15); color: var(--text-primary); }

    .status-dot {
      display: inline-block;
      width: 6px;
      height: 6px;
      border-radius: 50%;
      margin-right: 6px;
    }
    .status-dot.green { background: #10b981; box-shadow: 0 0 6px #10b981; }
    .empty-table-cell {
      text-align: center;
      padding: 32px;
      color: var(--text-muted);
      font-style: italic;
    }

    @media (max-width: 767.98px) {
      .usage-header,
      .filter-bar {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .kpi-grid,
      .charts-grid {
        grid-template-columns: 1fr !important;
      }
      .table-wrap,
      .usage-table-wrap {
        overflow-x: auto;
        -webkit-overflow-scrolling: touch;
        max-width: 100%;
      }
    }
  `]
})
export class AiUsageDashboardComponent implements OnInit, AfterViewInit, OnDestroy {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  private localeFormat = inject(LocaleFormatService);
  private readonly themeService = inject(ThemeService);
  etsyApi = inject(EtsyApiService);

  constructor() {
    effect(() => {
      this.themeService.resolvedTheme();
      if (this.donutChart || this.barChart) {
        this.renderDonutChart();
        this.renderBarChart();
      }
    });
  }

  @ViewChild('tokenDonutCanvas') tokenDonutCanvas!: ElementRef<HTMLCanvasElement>;
  @ViewChild('moduleBarCanvas') moduleBarCanvas!: ElementRef<HTMLCanvasElement>;

  providerBalances: AiProviderBalanceDto[] = [];
  selectedBrand: string = 'ALL';
  selectedPeriod: string = '30d';
  selectedBrandInfo: AiProviderBalanceDto | null = null;
  activeProviderInfo: AiProviderBalanceDto | null = null;
  isLoadingBalances: boolean = false;

  // STRICT ZERO-MOCK: Initialized to 0, no mock numbers
  history: UsageRecord[] = [];

  isDonutEmpty = false;
  isBarEmpty = false;
  private donutChart: Chart | null = null;
  private barChart: Chart | null = null;

  get exchangeRate(): number {
    return this.etsyApi.exchangeRate() || 49.38;
  }

  get displayedProviderBalances(): AiProviderBalanceDto[] {
    if (this.selectedBrand === 'ACTIVE_ONLY') {
      return this.providerBalances.filter(p => p.isAvailable);
    }
    return this.providerBalances;
  }

  get displayTokens(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.totalTokensUsed || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.totalTokensUsed || 0), 0);
  }

  get displayPromptTokens(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.promptTokensUsed || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.promptTokensUsed || 0), 0);
  }

  get displayCompletionTokens(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.completionTokensUsed || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.completionTokensUsed || 0), 0);
  }

  get displayCostUsd(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.totalCostUsd || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.totalCostUsd || 0), 0);
  }

  get displayCostTry(): number {
    return Number((this.displayCostUsd * this.exchangeRate).toFixed(2));
  }

  get displayRemainingBalanceUsd(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.totalBalanceUsd || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.totalBalanceUsd || 0), 0);
  }

  get displayRemainingBalanceTry(): number {
    return Number((this.displayRemainingBalanceUsd * this.exchangeRate).toFixed(2));
  }

  get displayCalls(): number {
    if (this.selectedBrand !== 'ALL' && this.selectedBrand !== 'ACTIVE_ONLY' && this.selectedBrandInfo) {
      return this.selectedBrandInfo.totalApiRequests || 0;
    }
    return this.displayedProviderBalances.reduce((sum, b) => sum + (b.totalApiRequests || 0), 0);
  }

  get filteredHistory(): UsageRecord[] {
    if (this.selectedBrand === 'ALL') {
      return this.history;
    }
    if (this.selectedBrand === 'ACTIVE_ONLY') {
      const activeProviders = this.providerBalances.filter(p => p.isAvailable).map(p => p.provider.toLowerCase());
      return this.history.filter(h => activeProviders.some(ap => h.provider.toLowerCase().includes(ap)));
    }
    return this.history.filter(h =>
      h.provider.toLowerCase().includes(this.selectedBrand.toLowerCase()) ||
      this.selectedBrand.toLowerCase().includes(h.provider.toLowerCase())
    );
  }

  getPeriodLabel(): string {
    switch (this.selectedPeriod) {
      case 'this_month': return this.transloco.translate('tools.aiUsage.periods.thisMonth');
      case 'last_month': return this.transloco.translate('tools.aiUsage.periods.lastMonth');
      case '90d': return this.transloco.translate('tools.aiUsage.periods.90d');
      case 'all': return this.transloco.translate('tools.aiUsage.periods.all');
      default: return this.transloco.translate('tools.aiUsage.periods.30d');
    }
  }

  ngOnInit(): void {
    this.loadData();
    this.transloco.langChanges$.pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe(() => {
      scheduleOnPushTimeout(this._onPushCdr, () => this.updateCharts(), 50);
    });
  }

  ngAfterViewInit(): void {
    scheduleOnPushTimeout(this._onPushCdr, () => this.updateCharts(), 50);
  }

  ngOnDestroy(): void {
    if (this.donutChart) {
      this.donutChart.destroy();
      this.donutChart = null;
    }
    if (this.barChart) {
      this.barChart.destroy();
      this.barChart = null;
    }
  }

  loadData(): void {
    this.isLoadingBalances = true;
    this.etsyApi.getAiProviderBalances(undefined, this.exchangeRate, this.selectedPeriod).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (balances) => {
        this.isLoadingBalances = false;
        if (balances && balances.length > 0) {
          this.providerBalances = balances;
          this.activeProviderInfo = balances.find(b => b.isActiveProvider) || balances[0];
          this.updateSelectedBrandInfo();
          this.updateCharts();
        }
      },
      error: () => {
        this.isLoadingBalances = false;
      }
    });

    const provFilter = (this.selectedBrand === 'ALL' || this.selectedBrand === 'ACTIVE_ONLY') ? undefined : this.selectedBrand;
    this.etsyApi.getAiUsageHistory(provFilter, 300, this.selectedPeriod).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (hist) => {
        if (hist && hist.length > 0) {
          this.history = hist.map((h: any) => ({
            id: h.id,
            createdAt: h.createdAt || h.created_at || new Date().toISOString(),
            moduleName: h.moduleName || h.module_name || 'AI Generator',
            provider: h.provider || 'DeepSeek',
            modelName: h.modelName || h.model_name || 'DeepSeek-V4-Flash',
            promptTokens: h.promptTokens || h.prompt_tokens || 0,
            completionTokens: h.completionTokens || h.completion_tokens || 0,
            totalTokens: h.totalTokens || h.total_tokens || 0,
            costUsd: h.costUsd || h.cost_usd || 0,
            costTry: h.costTry || h.cost_try || Number(((h.costUsd || h.cost_usd || 0) * this.exchangeRate).toFixed(2)),
            status: h.status || this.transloco.translate('tools.aiUsage.history.defaultStatus')
          }));
        } else {
          this.history = [];
        }
        this.updateCharts();
      }
    });
  }

  onBrandChange(): void {
    this.updateSelectedBrandInfo();
    this.updateCharts();
  }

  onPeriodChange(): void {
    this.loadData();
  }

  selectBrand(brand: string): void {
    this.selectedBrand = brand;
    this.updateSelectedBrandInfo();
    this.updateCharts();
  }

  private updateSelectedBrandInfo(): void {
    if (this.selectedBrand === 'ALL' || this.selectedBrand === 'ACTIVE_ONLY') {
      this.selectedBrandInfo = null;
    } else {
      this.selectedBrandInfo = this.providerBalances.find(b => b.provider === this.selectedBrand) || null;
    }
  }

  updateCharts(): void {
    this.renderDonutChart();
    this.renderBarChart();
  }

  private renderDonutChart(): void {
    if (!this.tokenDonutCanvas?.nativeElement) return;

    if (this.donutChart) {
      this.donutChart.destroy();
      this.donutChart = null;
    }

    const displayed = this.displayedProviderBalances;
    const labels = displayed.map(p => p.provider);
    const data = displayed.map(p => p.totalTokensUsed || 0);
    const totalTokens = data.reduce((a, b) => a + b, 0);

    this.isDonutEmpty = totalTokens === 0;

    const brandColors: Record<string, string> = {
      'DeepSeek': '#0284c7',
      'Google Gemini': '#8b5cf6',
      'OpenAI': '#10b981',
      'Claude': '#d97706',
      'Grok': '#94a3b8'
    };

    const backgroundColors = labels.map(l => brandColors[l] || '#38bdf8');
    const ctx = this.tokenDonutCanvas.nativeElement.getContext('2d');
    if (!ctx) return;

    const palette = this.themeService.chartPalette();
    const tokenUnit = this.transloco.translate('tools.aiUsage.charts.tokenUnit');
    this.donutChart = new Chart(ctx, {
      type: 'doughnut',
      data: {
        labels: this.isDonutEmpty ? [this.transloco.translate('tools.aiUsage.charts.donutNoDataLabel')] : labels,
        datasets: [{
          data: this.isDonutEmpty ? [1] : data,
          backgroundColor: this.isDonutEmpty ? [palette.gridColor] : backgroundColors,
          borderColor: this.themeService.isDark() ? '#151b26' : '#ffffff',
          borderWidth: 2,
          hoverOffset: 6
        }]
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        plugins: {
          legend: {
            position: 'right',
            labels: {
              color: palette.tickColor,
              font: { size: 11, weight: 'bold' },
              padding: 12
            }
          },
          tooltip: {
            enabled: !this.isDonutEmpty,
            backgroundColor: palette.tooltipBg,
            borderColor: palette.tooltipBorder,
            borderWidth: 1,
            titleColor: palette.tooltipTitle,
            bodyColor: palette.tooltipBody,
            callbacks: {
              label: (context) => {
                const val = Number(context.raw || 0);
                return ` ${context.label}: ${this.localeFormat.formatInteger(val)} ${tokenUnit}`;
              }
            }
          }
        },
        cutout: '72%'
      }
    });
  }

  private renderBarChart(): void {
    if (!this.moduleBarCanvas?.nativeElement) return;

    if (this.barChart) {
      this.barChart.destroy();
      this.barChart = null;
    }

    const defaultModule = this.transloco.translate('tools.aiUsage.charts.defaultModule');
    const tokenUnit = this.transloco.translate('tools.aiUsage.charts.tokenUnit');
    const moduleMap = new Map<string, number>();
    for (const h of this.filteredHistory) {
      const mod = h.moduleName || defaultModule;
      moduleMap.set(mod, (moduleMap.get(mod) || 0) + (h.totalTokens || 0));
    }

    const labels = Array.from(moduleMap.keys());
    const data = Array.from(moduleMap.values());
    const total = data.reduce((a, b) => a + b, 0);

    this.isBarEmpty = total === 0 || labels.length === 0;

    const ctx = this.moduleBarCanvas.nativeElement.getContext('2d');
    if (!ctx) return;

    const palette = this.themeService.chartPalette();
    this.barChart = new Chart(ctx, {
      type: 'bar',
      data: {
        labels: this.isBarEmpty ? [this.transloco.translate('tools.aiUsage.charts.barNoDataLabel')] : labels,
        datasets: [{
          label: this.transloco.translate('tools.aiUsage.charts.barDatasetLabel'),
          data: this.isBarEmpty ? [0] : data,
          backgroundColor: palette.profitFill,
          borderColor: palette.profit,
          borderWidth: 1.5,
          borderRadius: 6
        }]
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        scales: {
          x: {
            grid: { display: false },
            ticks: { color: palette.tickColor, font: { size: 11 } }
          },
          y: {
            grid: { color: palette.gridColor },
            ticks: { color: palette.tickColor, font: { size: 10 } },
            beginAtZero: true
          }
        },
        plugins: {
          legend: { display: false },
          tooltip: {
            enabled: !this.isBarEmpty,
            backgroundColor: palette.tooltipBg,
            borderColor: palette.tooltipBorder,
            borderWidth: 1,
            titleColor: palette.tooltipTitle,
            bodyColor: palette.tooltipBody,
            callbacks: {
              label: (context) => ` ${this.localeFormat.formatInteger(Number(context.raw || 0))} ${tokenUnit}`
            }
          }
        }
      }
    });
  }

  getBrandClass(provider: string): string {
    const p = provider.toLowerCase();
    if (p.includes('deepseek')) return 'deepseek';
    if (p.includes('gemini') || p.includes('google')) return 'gemini';
    if (p.includes('openai') || p.includes('gpt')) return 'openai';
    if (p.includes('claude') || p.includes('anthropic')) return 'claude';
    if (p.includes('grok')) return 'grok';
    return 'default';
  }
}
