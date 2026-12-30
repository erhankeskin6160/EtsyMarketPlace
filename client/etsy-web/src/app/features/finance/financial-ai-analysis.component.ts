import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  signal
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, of, switchMap } from 'rxjs';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { AiFinancialForecastRequestDto, AiFinancialForecastResponseDto } from '../../core/models/accounting.models';
import { CfoHealthHeroComponent } from './components/cfo-health-hero.component';
import { CashflowForecastChartComponent } from './components/cashflow-forecast-chart.component';
import { CroFunnelGuardrailComponent } from './components/cro-funnel-guardrail.component';
import { ProductForecastMatrixComponent } from './components/product-forecast-matrix.component';

type CockpitTab = 'forecast' | 'cro' | 'products' | 'cfo';
type ForecastPeriod = 'this_month' | 'last_month' | 'this_year';
type InsightRouteTarget = '/finance/profit' | '/finance/accounting' | '/finance/product-costs' | '/analytics/ai-audit';

interface FinancialInsight {
  id: string;
  type: 'warning' | 'opportunity' | 'success';
  title: string;
  description: string;
  impactUsd: number;
  actionText: string;
  targetRoute: InsightRouteTarget;
}

interface FinancialAiPerfLike {
  grossSales?: number;
  grossSalesUsd?: number;
  platformFees?: number;
  internalAdsCost?: number;
  externalAdsCost?: number;
  productCosts?: number;
  shippingCosts?: number;
  refundsTotal?: number;
  refunds?: number;
  profitMarginPercent?: number;
  netMarginPercent?: number;
  netProfitMargin?: number;
  netProfit?: number;
  netProfitUsd?: number;
  exchangeRateUsed?: number;
  totalOrders?: number;
  orderCount?: number;
  receiptCount?: number;
  marginPercent?: number;
  netIncome?: number;
  netIncomeUsd?: number;
  bankPayoutsUsd?: number;
  monthlySummaries?: Array<{ periodLabel?: string; grossSalesUsd?: number; realNetProfitUsd?: number; orderCount?: number }>;
}

@Component({
  selector: 'app-financial-ai-analysis',
  standalone: true,
  imports: [
    CommonModule,
    TranslocoDirective,
    CfoHealthHeroComponent,
    CashflowForecastChartComponent,
    CroFunnelGuardrailComponent,
    ProductForecastMatrixComponent
  ],
  providers: [provideTranslocoScope('finance')],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <div class="fin-container">
        <!-- HEADER + TOOLBAR -->
        <header class="page-header">
          <div class="header-top">
            <div class="header-left">
              <div class="icon-box" aria-hidden="true">🧠</div>
              <div class="title-block">
                <div class="title-row">
                  <h1 class="page-title">{{ t('finance.aiAnalysis.title') }}</h1>
                  @if (forecast()?.usedAi) {
                    <span class="ai-status-badge live">
                      ✓ {{ forecast()!.provider }} · {{ forecast()!.model }}
                    </span>
                  } @else if (forecast()) {
                    <span class="ai-status-badge ledger">
                      {{ t('finance.aiAnalysis.liveLedgerBadge') }}
                    </span>
                  }
                </div>
                <p class="page-subtitle">{{ t('finance.aiAnalysis.subtitle') }}</p>
              </div>
            </div>

            <!-- Primary CTA -->
            <button type="button" class="btn-run-audit" [disabled]="aiScanning()" (click)="runLiveAiCfoScan()">
              @if (aiScanning()) {
                ⏳ {{ t('finance.aiAnalysis.aiScanningBtn') }}
              } @else {
                {{ t('finance.aiAnalysis.runAuditBtn') }}
              }
            </button>
          </div>

          <div class="header-toolbar">
            <!-- Period Switcher -->
            <div class="period-group" role="group">
              <button
                type="button"
                class="period-btn"
                [class.active]="selectedPeriod() === 'this_month'"
                (click)="changePeriod('this_month')"
              >
                {{ t('finance.aiAnalysis.periodThisMonth') }}
              </button>
              <button
                type="button"
                class="period-btn"
                [class.active]="selectedPeriod() === 'last_month'"
                (click)="changePeriod('last_month')"
              >
                {{ t('finance.aiAnalysis.periodLastMonth') }}
              </button>
              <button
                type="button"
                class="period-btn"
                [class.active]="selectedPeriod() === 'this_year'"
                (click)="changePeriod('this_year')"
              >
                {{ t('finance.aiAnalysis.periodThisYear') }}
              </button>
            </div>

            <!-- Export Actions -->
            @if (forecast()) {
              <div class="export-group">
                <button type="button" class="btn-secondary" (click)="exportMarkdownReport()" [title]="t('finance.aiAnalysis.exportMdBtn')">
                  ⬇️ {{ t('finance.aiAnalysis.exportMdBtn') }}
                </button>
                <button type="button" class="btn-secondary" (click)="printReport()" [title]="t('finance.aiAnalysis.exportPdfBtn')">
                  🖨️ {{ t('finance.aiAnalysis.exportPdfBtn') }}
                </button>
              </div>
            }
          </div>
        </header>

        <!-- TOAST / STATUS NOTIFICATION -->
        @if (toastMessage()) {
          <div class="toast-box" [class.error-toast]="toastIsError()">
            {{ toastMessage() }}
          </div>
        }

        <!-- DISCONNECTED API WARNING -->
        @if (etsyApi.tokenStatus() !== 'connected') {
          <div class="alert-banner">
            <div class="alert-icon">⚠️</div>
            <div class="alert-body">
              <span class="alert-title">{{ t('finance.aiAnalysis.apiDisconnectedTitle') }}</span>
              <p class="alert-desc">{{ t('finance.aiAnalysis.apiDisconnectedDesc') }}</p>
            </div>
          </div>
        }

        <!-- ERROR BANNER WITH RETRY -->
        @if (errorMessage()) {
          <div class="error-banner">
            <span>⚠️ {{ errorMessage() }}</span>
            <button type="button" class="btn-retry" (click)="loadFinancials()">
              {{ t('finance.aiAnalysis.retryBtn') }}
            </button>
          </div>
        }

        <!-- INITIAL SKELETON STATE (Golden Rule: only when loading and no data yet) -->
        @if (loading() && !forecast() && !lastPerf()) {
          <div class="skeleton-grid">
            <div class="skeleton-card tall"></div>
            <div class="skeleton-card tall"></div>
            <div class="skeleton-card tall"></div>
            <div class="skeleton-card"></div>
            <div class="skeleton-card"></div>
            <div class="skeleton-card"></div>
            <div class="skeleton-card"></div>
          </div>
        } @else {
          <!-- ROW 1: CFO HEALTH SCORE + BREAK-EVEN + 3D OPS -->
          @if (forecast(); as fc) {
            <app-cfo-health-hero
              [healthScore]="fc.healthScore ?? 0"
              [healthGrade]="fc.healthGrade ?? '-'"
              [netMarginPct]="netMarginPercent()"
              [feePct]="feePercentage()"
              [roasScore]="roasScore()"
              [currentOrders]="currentOrderCount()"
              [breakEvenOrders]="fc.breakEvenOrdersPerMonth ?? 0"
              [breakEvenRevenueUsd]="fc.breakEvenRevenueUsd ?? 0"
              [estimatedFilamentKg]="fc.estimatedFilamentKg"
              [estimatedShippingBoxes]="fc.estimatedShippingBoxes"
              [missingCostOrderCount]="fc.missingCostOrderCount"
              [isTry]="etsyApi.isTryCurrency()"
              [exchangeRate]="effectiveRate()"
              (openMissingCosts)="navigateTo('/finance/product-costs')"
            />
          }

          <!-- ROW 2: 4 REACTIVE KPI CARDS -->
          <div class="kpi-grid">
            <div class="kpi-card">
              <span class="kpi-label">{{ t('finance.aiAnalysis.kpiRevenue30d') }}</span>
              <span class="kpi-val text-green">{{ formatMoney(displayedProjectedRevenueUsd()) }}</span>
              <span class="kpi-sub">{{ growthSubtitle() }}</span>
            </div>
            <div class="kpi-card">
              <span class="kpi-label">{{ t('finance.aiAnalysis.kpiNetProfit') }}</span>
              <span class="kpi-val" [class.text-blue]="displayedProjectedProfitUsd() >= 0" [class.text-red]="displayedProjectedProfitUsd() < 0">
                {{ formatMoney(displayedProjectedProfitUsd()) }}
              </span>
              <span class="kpi-sub">{{ t('finance.aiAnalysis.avgMarginSub', { pct: netMarginPercent() }) }}</span>
            </div>
            <div class="kpi-card">
              <span class="kpi-label">{{ t('finance.aiAnalysis.kpiFeeLoad') }}</span>
              <span class="kpi-val text-orange">-%{{ feePercentage() }}</span>
              <span class="kpi-sub">{{ t('finance.aiAnalysis.kpiFeeLoadSub') }}</span>
            </div>
            <div class="kpi-card">
              <span class="kpi-label">{{ t('finance.aiAnalysis.kpiRoas') }}</span>
              <span class="kpi-val text-purple">{{ roasScore() }}x</span>
              <span class="kpi-sub">
                {{ roasScore() > 0 ? t('finance.aiAnalysis.roasSubActive', { score: roasScore() }) : t('finance.aiAnalysis.roasSubEmpty') }}
              </span>
            </div>
          </div>

          <!-- ROW 3: NAVIGATION TABS -->
          <nav class="cockpit-tabs" role="tablist">
            <button type="button" class="tab-btn" [class.active]="activeTab() === 'forecast'" (click)="activeTab.set('forecast')">
              📈 {{ t('finance.aiAnalysis.tabForecast') }}
            </button>
            <button type="button" class="tab-btn" [class.active]="activeTab() === 'cro'" (click)="activeTab.set('cro')">
              🎯 {{ t('finance.aiAnalysis.tabCro') }}
            </button>
            <button type="button" class="tab-btn" [class.active]="activeTab() === 'products'" (click)="activeTab.set('products')">
              📦 {{ t('finance.aiAnalysis.tabProducts') }}
            </button>
            <button type="button" class="tab-btn" [class.active]="activeTab() === 'cfo'" (click)="activeTab.set('cfo')">
              🤖 {{ t('finance.aiAnalysis.tabCfoBrief') }}
            </button>
          </nav>

          <!-- TAB PANELS -->
          @switch (activeTab()) {
            @case ('forecast') {
              <app-cashflow-forecast-chart
                [horizons]="forecast()?.horizonProjections ?? []"
                [scenarios]="forecast()?.scenarios ?? []"
                [selectedScenarioCode]="selectedScenarioCode()"
                [maxSafeCouponWithOffsite]="forecast()?.croElasticity?.couponGuardrail?.maxSafeCouponWithOffsiteAdsPct ?? 12"
                [isTry]="etsyApi.isTryCurrency()"
                [exchangeRate]="effectiveRate()"
                (scenarioSelected)="selectedScenarioCode.set($event)"
              />
            }
            @case ('cro') {
              <app-cro-funnel-guardrail
                [funnel]="forecast()?.trafficFunnel"
                [cro]="forecast()?.croElasticity"
                [isTry]="etsyApi.isTryCurrency()"
                [exchangeRate]="effectiveRate()"
              />
            }
            @case ('products') {
              <app-product-forecast-matrix
                [products]="forecast()?.productForecasts ?? []"
                [isTry]="etsyApi.isTryCurrency()"
                [exchangeRate]="effectiveRate()"
              />
            }
            @case ('cfo') {
              @if (forecast(); as fc) {
                <div class="cfo-brief-grid">
                  <div class="panel-card brief-main">
                    <div class="panel-head">
                      <div>
                        <h2 class="section-title">🤖 {{ t('finance.aiAnalysis.cfoExecutiveTitle') }}</h2>
                        <span class="brief-meta">{{ fc.periodLabel }} · {{ fc.provider }} ({{ fc.model }})</span>
                      </div>
                      <button type="button" class="btn-secondary" [disabled]="aiScanning()" (click)="runLiveAiCfoScan()">
                        🔄 {{ t('finance.aiAnalysis.refreshAiBriefBtn') }}
                      </button>
                    </div>
                    <p class="exec-text">{{ fc.executiveSummary }}</p>

                    <div class="analysis-cards">
                      <div class="analysis-box">
                        <h4>📊 {{ t('finance.aiAnalysis.cfoProductProfitTitle') }}</h4>
                        <p>{{ fc.productProfitabilityAnalysis }}</p>
                      </div>
                      <div class="analysis-box">
                        <h4>📣 {{ t('finance.aiAnalysis.cfoAdRoasTitle') }}</h4>
                        <p>{{ fc.adSpendAndRoasAnalysis }}</p>
                      </div>
                      <div class="analysis-box full-span">
                        <h4>🛡️ {{ t('finance.aiAnalysis.cfoRefundCostTitle') }}</h4>
                        <p>{{ fc.refundAndCostAlertAnalysis }}</p>
                      </div>
                    </div>
                  </div>

                  <div class="panel-card brief-actions">
                    <h2 class="section-title">🎯 {{ t('finance.aiAnalysis.cfoActionPlanTitle') }}</h2>
                    <div class="action-list">
                      @for (step of fc.actionPlan; track step; let idx = $index) {
                        <div class="action-row">
                          <span class="action-num">{{ idx + 1 }}</span>
                          <p class="action-text">{{ step }}</p>
                          <button type="button" class="btn-link" (click)="navigateByActionText(step)">→</button>
                        </div>
                      } @empty {
                        <p class="empty-desc">{{ t('finance.aiAnalysis.emptyDesc') }}</p>
                      }
                    </div>
                  </div>
                </div>
              }
            }
          }

          <!-- SMART AI RECOMMENDATIONS STRIP -->
          <div class="insights-section">
            <h2 class="section-title">{{ t('finance.aiAnalysis.insightsSectionTitle') }}</h2>
            @if (insights().length > 0) {
              <div class="insights-grid">
                @for (item of insights(); track item.id) {
                  <div class="insight-card" [ngClass]="item.type">
                    <div class="card-head">
                      <span class="type-badge" [ngClass]="item.type">
                        {{
                          item.type === 'warning'
                            ? t('finance.aiAnalysis.badgeWarning')
                            : item.type === 'opportunity'
                              ? t('finance.aiAnalysis.badgeOpportunity')
                              : t('finance.aiAnalysis.badgeSuccess')
                        }}
                      </span>
                      <span class="impact-val" [class.text-green]="item.impactUsd > 0" [class.text-red]="item.impactUsd < 0">
                        {{ t('finance.aiAnalysis.impactPerMonth', { sign: item.impactUsd > 0 ? '+' : '', amount: item.impactUsd }) }}
                      </span>
                    </div>
                    <h3 class="insight-title">{{ item.title }}</h3>
                    <p class="insight-desc">{{ item.description }}</p>
                    <div class="card-foot">
                      <button type="button" class="btn-action" (click)="applyRecommendation(item)">
                        {{ item.actionText }} →
                      </button>
                    </div>
                  </div>
                }
              </div>
            } @else {
              <div class="empty-state-box">
                <span class="empty-icon">🧠</span>
                <span class="empty-title">{{ t('finance.aiAnalysis.emptyTitle') }}</span>
                <p class="empty-desc">{{ t('finance.aiAnalysis.emptyDesc') }}</p>
              </div>
            }
          </div>
        }
      </div>
    </ng-container>
  `,
  styles: [`
    .fin-container {
      display: flex;
      flex-direction: column;
      gap: 20px;
      padding: 24px;
      color: var(--text-secondary);
    }
    .page-header {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .header-top {
      display: flex;
      justify-content: space-between;
      align-items: center;
      flex-wrap: wrap;
      gap: 14px;
    }
    .header-left { display: flex; align-items: center; gap: 14px; min-width: 0; }
    .title-block { min-width: 0; }
    .icon-box {
      font-size: 1.8rem;
      background: rgba(139, 92, 246, 0.14);
      border: 1px solid rgba(139, 92, 246, 0.3);
      width: 48px;
      height: 48px;
      border-radius: 12px;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .title-row { display: flex; align-items: center; flex-wrap: wrap; gap: 10px; }
    .page-title { font-size: 1.38rem; font-weight: 800; color: var(--text-primary); margin: 0; text-wrap: balance; }
    .page-subtitle { font-size: 0.82rem; color: var(--text-muted); margin: 4px 0 0 0; text-wrap: pretty; }

    .header-toolbar {
      display: flex;
      justify-content: space-between;
      align-items: center;
      flex-wrap: wrap;
      gap: 10px;
      padding-top: 10px;
      border-top: 1px solid var(--border-subtle);
    }
    .export-group { display: flex; align-items: center; gap: 8px; }

    .ai-status-badge {
      font-size: 0.75rem;
      font-weight: 600;
      padding: 2px 9px;
      border-radius: 6px;
    }
    .ai-status-badge.live { background: rgba(16, 185, 129, 0.16); color: var(--status-success); border: 1px solid rgba(16, 185, 129, 0.32); }
    .ai-status-badge.ledger { background: rgba(56, 189, 248, 0.14); color: #38bdf8; border: 1px solid rgba(56, 189, 248, 0.3); }

    .period-group {
      display: inline-flex;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 2px;
    }
    .period-btn {
      background: transparent;
      border: none;
      color: var(--text-muted);
      padding: 6px 12px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 600;
      cursor: pointer;
    }
    .period-btn.active { background: #7c3aed; color: #fff; }

    .btn-secondary {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 7px 12px;
      border-radius: 8px;
      font-size: 0.78rem;
      font-weight: 600;
      cursor: pointer;
      transition: opacity 150ms ease-out;
    }
    .btn-secondary:hover:not(:disabled) { opacity: 0.85; }
    .btn-run-audit {
      background: #7c3aed;
      color: #fff;
      border: 1px solid rgba(167, 139, 250, 0.4);
      padding: 9px 18px;
      border-radius: 8px;
      font-size: 0.82rem;
      font-weight: 700;
      cursor: pointer;
      white-space: nowrap;
      transition: opacity 150ms ease-out;
    }
    .btn-run-audit:hover:not(:disabled) { opacity: 0.92; }
    .btn-run-audit:disabled { opacity: 0.6; cursor: wait; }

    .toast-box {
      padding: 11px 16px;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      border-radius: 10px;
      font-size: 0.82rem;
      font-weight: 600;
    }
    .toast-box.error-toast {
      background: rgba(239, 68, 68, 0.15);
      border-color: rgba(239, 68, 68, 0.4);
      color: #fca5a5;
    }
    .alert-banner, .error-banner {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      padding: 12px 16px;
      border-radius: 12px;
      background: rgba(245, 158, 11, 0.12);
      border: 1px solid rgba(245, 158, 11, 0.35);
      font-size: 0.82rem;
    }
    .error-banner { background: rgba(239, 68, 68, 0.14); border-color: rgba(239, 68, 68, 0.4); color: #fecaca; }
    .alert-title { font-weight: 700; color: var(--status-warning); }
    .alert-desc { margin: 2px 0 0 0; color: var(--text-secondary); font-size: 0.78rem; }
    .btn-retry {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-strong);
      color: var(--text-primary);
      border-radius: 6px;
      padding: 5px 12px;
      font-size: 0.75rem;
      font-weight: 700;
      cursor: pointer;
    }

    .skeleton-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 16px;
    }
    .skeleton-card {
      height: 104px;
      border-radius: 14px;
      background: linear-gradient(90deg, rgba(30, 41, 59, 0.6) 25%, rgba(51, 65, 85, 0.65) 50%, rgba(30, 41, 59, 0.6) 75%);
      background-size: 200% 100%;
      animation: shimmer 1.4s infinite;
    }
    .skeleton-card.tall { height: 148px; }
    @keyframes shimmer { 0% { background-position: 200% 0; } 100% { background-position: -200% 0; } }

    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 14px;
    }
    .kpi-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 16px 18px;
      display: flex;
      flex-direction: column;
    }
    .kpi-label { font-size: 0.75rem; color: var(--text-muted); font-weight: 700; }
    .kpi-val { font-size: 1.55rem; font-weight: 800; margin: 5px 0; font-variant-numeric: tabular-nums; }
    .kpi-sub { font-size: 0.76rem; color: var(--text-muted); font-variant-numeric: tabular-nums; }
    .text-green { color: var(--status-success); }
    .text-blue { color: #38bdf8; }
    .text-orange { color: var(--accent-brand); }
    .text-purple { color: #c084fc; }
    .text-red { color: var(--status-danger); }

    .cockpit-tabs {
      display: flex;
      gap: 4px;
      overflow-x: auto;
      border-bottom: 1px solid var(--border-subtle);
    }
    .tab-btn {
      background: transparent;
      border: none;
      border-bottom: 2px solid transparent;
      color: var(--text-muted);
      padding: 10px 14px;
      font-size: 0.82rem;
      font-weight: 700;
      cursor: pointer;
      white-space: nowrap;
      transition: color 150ms ease-out, border-color 150ms ease-out;
    }
    .tab-btn:hover { color: var(--text-primary); }
    .tab-btn.active { color: var(--text-primary); border-bottom-color: #8b5cf6; }

    @media (prefers-reduced-motion: reduce) {
      .skeleton-card { animation: none; }
    }

    .cfo-brief-grid {
      display: grid;
      grid-template-columns: minmax(0, 7fr) minmax(0, 5fr);
      gap: 16px;
    }
    .panel-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 16px;
      padding: 20px;
    }
    .panel-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 10px; margin-bottom: 12px; }
    .brief-meta { font-size: 0.74rem; color: var(--text-muted); }
    .exec-text { font-size: 0.85rem; line-height: 1.6; color: var(--text-secondary); margin: 0 0 16px 0; }
    .analysis-cards { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .analysis-box {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 12px 14px;
    }
    .analysis-box.full-span { grid-column: span 2; }
    .analysis-box h4 { margin: 0 0 6px 0; font-size: 0.8rem; color: var(--text-primary); }
    .analysis-box p { margin: 0; font-size: 0.76rem; color: var(--text-muted); line-height: 1.5; }

    .action-list { display: flex; flex-direction: column; gap: 10px; margin-top: 12px; }
    .action-row {
      display: flex;
      align-items: center;
      gap: 10px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 10px 12px;
    }
    .action-num {
      width: 24px;
      height: 24px;
      border-radius: 999px;
      background: rgba(139, 92, 246, 0.22);
      color: #c4b5fd;
      font-size: 0.74rem;
      font-weight: 800;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .action-text { margin: 0; flex: 1; font-size: 0.78rem; color: var(--text-secondary); line-height: 1.4; }
    .btn-link {
      background: rgba(139, 92, 246, 0.18);
      border: 1px solid rgba(139, 92, 246, 0.35);
      color: #c4b5fd;
      border-radius: 6px;
      padding: 4px 9px;
      font-weight: 700;
      cursor: pointer;
    }

    .insights-section { display: flex; flex-direction: column; gap: 14px; }
    .section-title { font-size: 1.05rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .insights-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 280px), 1fr));
      gap: 14px;
    }
    .insight-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 18px;
      display: flex;
      flex-direction: column;
      gap: 10px;
    }
    .insight-card.warning { border-color: rgba(245, 158, 11, 0.32); background: rgba(245, 158, 11, 0.04); }
    .insight-card.opportunity { border-color: rgba(56, 189, 248, 0.32); background: rgba(56, 189, 248, 0.04); }
    .insight-card.success { border-color: rgba(16, 185, 129, 0.32); background: rgba(16, 185, 129, 0.04); }
    .card-head { display: flex; justify-content: space-between; align-items: center; }
    .type-badge { font-size: 0.72rem; font-weight: 700; padding: 2px 8px; border-radius: 4px; }
    .type-badge.warning { background: rgba(245, 158, 11, 0.2); color: var(--status-warning); }
    .type-badge.opportunity { background: rgba(56, 189, 248, 0.2); color: #38bdf8; }
    .type-badge.success { background: rgba(16, 185, 129, 0.2); color: var(--status-success); }
    .impact-val { font-size: 0.84rem; font-weight: 800; }
    .insight-title { font-size: 0.96rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .insight-desc { font-size: 0.79rem; color: var(--text-muted); line-height: 1.45; margin: 0; flex: 1; }
    .btn-action {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-primary);
      padding: 7px 14px;
      border-radius: 7px;
      font-size: 0.76rem;
      font-weight: 600;
      cursor: pointer;
    }
    .btn-action:hover { background: rgba(255, 255, 255, 0.16); }

    .empty-state-box {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 28px;
      text-align: center;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 8px;
    }
    .empty-icon { font-size: 2rem; }
    .empty-title { font-weight: 700; color: var(--text-primary); }
    .empty-desc { font-size: 0.8rem; color: var(--text-muted); margin: 0; max-width: 540px; }

    @media (max-width: 1024px) {
      .cfo-brief-grid, .analysis-cards { grid-template-columns: 1fr; }
      .analysis-box.full-span { grid-column: span 1; }
    }
    @media (max-width: 767.98px) {
      .fin-container { padding: 14px; }
    }
  `]
})
export class FinancialAiAnalysisComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  readonly etsyApi = inject(EtsyApiService);

  readonly activeTab = signal<CockpitTab>('forecast');
  readonly selectedPeriod = signal<ForecastPeriod>('this_month');
  readonly selectedScenarioCode = signal<string>('baseline');

  readonly loading = signal<boolean>(true);
  readonly aiScanning = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly toastMessage = signal<string>('');
  readonly toastIsError = signal<boolean>(false);

  readonly lastPerf = signal<FinancialAiPerfLike | null>(null);
  readonly forecast = signal<AiFinancialForecastResponseDto | null>(null);
  readonly insights = signal<FinancialInsight[]>([]);

  readonly effectiveRate = computed(() =>
    Number(this.forecast()?.exchangeRateUsed ?? this.lastPerf()?.exchangeRateUsed ?? this.etsyApi.exchangeRate() ?? 49.5)
  );

  readonly currentOrderCount = computed(() =>
    Number(this.lastPerf()?.receiptCount ?? 0)
  );

  readonly netMarginPercent = computed(() => {
    const fc = this.forecast();
    if (fc && fc.expectedGrossUsd > 0) return Number(fc.expectedMarginPct.toFixed(1));
    const perf = this.lastPerf();
    return Number((perf?.profitMarginPercent ?? perf?.netMarginPercent ?? perf?.netProfitMargin ?? 0).toFixed(1));
  });

  readonly feePercentage = computed(() => {
    const perf = this.lastPerf();
    const gross = Number(perf?.grossSalesUsd ?? perf?.grossSales ?? 0);
    const fees = Number(perf?.platformFees ?? 0);
    return gross > 0 ? Number(((fees / gross) * 100).toFixed(1)) : 0;
  });

  readonly roasScore = computed(() => {
    const perf = this.lastPerf();
    const gross = Number(perf?.grossSalesUsd ?? perf?.grossSales ?? 0);
    const ads = Number(perf?.internalAdsCost ?? 0) + Number(perf?.externalAdsCost ?? 0);
    return gross > 0 && ads > 0 ? Number((gross / ads).toFixed(1)) : 0;
  });

  readonly displayedProjectedRevenueUsd = computed(() => {
    const fc = this.forecast();
    if (fc) {
      const sc = fc.scenarios?.find(s => s.scenarioCode === this.selectedScenarioCode());
      return sc ? sc.expectedGrossUsd : fc.expectedGrossUsd;
    }
    const gross = Number(this.lastPerf()?.grossSalesUsd ?? this.lastPerf()?.grossSales ?? 0);
    return gross > 0 ? Number((gross * 1.12).toFixed(2)) : 0;
  });

  readonly displayedProjectedProfitUsd = computed(() => {
    const fc = this.forecast();
    if (fc) {
      const sc = fc.scenarios?.find(s => s.scenarioCode === this.selectedScenarioCode());
      return sc ? sc.expectedNetProfitUsd : fc.expectedNetProfitUsd;
    }
    const net = Number(this.lastPerf()?.netProfitUsd ?? this.lastPerf()?.netProfit ?? 0);
    return Number((net * 1.12).toFixed(2));
  });

  readonly growthSubtitle = computed(() => {
    const perf = this.lastPerf();
    const gross = Number(perf?.grossSalesUsd ?? perf?.grossSales ?? 0);
    if (!perf) return this.transloco.translate('finance.aiAnalysis.waitingLedger');
    if (gross <= 0) return this.transloco.translate('finance.aiAnalysis.noCompletedSales');
    const fc = this.forecast();
    const growthPct = fc ? fc.monthlyGrowthPct : 12;
    return `${this.formatMoney(gross)} (+%${growthPct})`;
  });

  ngOnInit(): void {
    this.loadFinancials();
    this.transloco.selectTranslation('finance')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (this.lastPerf()) {
          this.rebuildInsights(this.lastPerf());
        }
      });
  }

  changePeriod(period: ForecastPeriod): void {
    if (this.selectedPeriod() === period) return;
    this.selectedPeriod.set(period);
    this.loadFinancials();
  }

  loadFinancials(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.etsyApi.getFinancialPerformance(this.selectedPeriod()).pipe(
      switchMap((perf: FinancialAiPerfLike) => {
        if (!perf) return of(null);
        this.lastPerf.set(perf);
        this.rebuildInsights(perf);
        const payload = this.buildForecastRequest(perf, 'Offline');
        return this.etsyApi.generateAiFinancialForecast(payload).pipe(
          catchError(() => of(null))
        );
      }),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe({
      next: (fc) => {
        if (fc) {
          this.forecast.set(fc);
        }
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
        this.errorMessage.set(this.transloco.translate('finance.aiAnalysis.auditError'));
      }
    });
  }

  runLiveAiCfoScan(): void {
    const perf = this.lastPerf();
    this.aiScanning.set(true);
    this.showToast(this.transloco.translate('finance.aiAnalysis.auditRunning'), false);

    // Omit provider='Offline' so backend resolves active LLM (DeepSeek/Gemini/OpenAI/Claude/Grok)
    const payload = this.buildForecastRequest(perf, undefined);
    this.etsyApi.generateAiFinancialForecast(payload)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (fc) => {
          this.aiScanning.set(false);
          if (fc) {
            this.forecast.set(fc);
            this.activeTab.set('cfo');
            this.showToast(
              fc.usedAi
                ? this.transloco.translate('finance.aiAnalysis.liveAiScanCompleted', { provider: fc.provider, model: fc.model })
                : this.transloco.translate('finance.aiAnalysis.auditCompletedUpdated'),
              false
            );
          }
        },
        error: () => {
          this.aiScanning.set(false);
          this.showToast(this.transloco.translate('finance.aiAnalysis.auditError'), true);
        }
      });
  }

  applyRecommendation(item: FinancialInsight): void {
    this.router.navigate([item.targetRoute]);
  }

  navigateTo(route: InsightRouteTarget): void {
    this.router.navigate([route]);
  }

  navigateByActionText(text: string): void {
    const lower = text.toLowerCase();
    if (lower.includes('maliyet') || lower.includes('cost') || lower.includes('filament')) {
      this.router.navigate(['/finance/product-costs']);
    } else if (lower.includes('fiyat') || lower.includes('kupon') || lower.includes('price') || lower.includes('coupon')) {
      this.router.navigate(['/finance/profit']);
    } else if (lower.includes('reklam') || lower.includes('ads') || lower.includes('seo') || lower.includes('ilan')) {
      this.router.navigate(['/analytics/ai-audit']);
    } else {
      this.router.navigate(['/finance/accounting']);
    }
  }

  exportMarkdownReport(): void {
    const fc = this.forecast();
    if (!fc) return;
    const lines = [
      `# EtsyMarketPlace — Finansal AI CFO Raporu`,
      `- **Mağaza:** ${fc.shopId}`,
      `- **Dönem:** ${fc.periodLabel}`,
      `- **Motor:** ${fc.provider} (${fc.model}) | Canlı AI: ${fc.usedAi ? 'Evet' : 'Deterministik'}`,
      `- **Sağlık Skoru:** ${fc.healthScore ?? '-'} / 100 (${fc.healthGrade ?? '-'})`,
      `- **30g Beklenen Ciro:** $${fc.expectedGrossUsd.toFixed(2)} (₺${fc.expectedGrossTry.toFixed(0)})`,
      `- **30g Beklenen Net Kâr:** $${fc.expectedNetProfitUsd.toFixed(2)} (₺${fc.expectedNetProfitTry.toFixed(0)}) | Marj: %${fc.expectedMarginPct}`,
      `- **Başabaş (Break-Even):** ${fc.breakEvenOrdersPerMonth ?? 0} sipariş / $${(fc.breakEvenRevenueUsd ?? 0).toFixed(2)}`,
      '',
      `## Yönetici Özeti`,
      fc.executiveSummary,
      '',
      `## Ürün Kârlılık Analizi`,
      fc.productProfitabilityAnalysis,
      '',
      `## Reklam & ROAS Analizi`,
      fc.adSpendAndRoasAnalysis,
      '',
      `## İade & Maliyet Uyarıları`,
      fc.refundAndCostAlertAnalysis,
      '',
      `## Aksiyon Planı`,
      ...fc.actionPlan.map((a, i) => `${i + 1}. ${a}`)
    ];
    const blob = new Blob([lines.join('\n')], { type: 'text/markdown;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `etsy-ai-cfo-raporu-${fc.shopId}-${new Date().toISOString().slice(0, 10)}.md`;
    a.click();
    URL.revokeObjectURL(url);
  }

  printReport(): void {
    window.print();
  }

  formatMoney(usd: number): string {
    if (this.etsyApi.isTryCurrency()) {
      return '₺' + (usd * this.effectiveRate()).toLocaleString('tr-TR', { maximumFractionDigits: 0 });
    }
    return '$' + usd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }

  private buildForecastRequest(perf: FinancialAiPerfLike | null, provider?: string): AiFinancialForecastRequestDto {
    const now = new Date();
    let start = new Date(now.getFullYear(), now.getMonth(), 1);
    let end = now;
    if (this.selectedPeriod() === 'last_month') {
      start = new Date(now.getFullYear(), now.getMonth() - 1, 1);
      end = new Date(now.getFullYear(), now.getMonth(), 0, 23, 59, 59);
    } else if (this.selectedPeriod() === 'this_year') {
      start = new Date(now.getFullYear(), 0, 1);
    }

    const gross = Number(perf?.grossSalesUsd ?? perf?.grossSales ?? 0);
    const net = Number(perf?.netProfitUsd ?? perf?.netProfit ?? 0);
    const fees = Number(perf?.platformFees ?? 0);
    const rate = Number(perf?.exchangeRateUsed ?? this.etsyApi.exchangeRate() ?? 49.5);

    return {
      shopId: this.etsyApi.activeShopId(),
      startDate: start.toISOString(),
      endDate: end.toISOString(),
      provider,
      exchangeRate: rate,
      currentGrossSalesUsd: gross,
      currentEtsyFeesUsd: fees,
      currentInnerAdsUsd: Number(perf?.internalAdsCost ?? 0),
      currentOffsiteAdsUsd: Number(perf?.externalAdsCost ?? 0),
      currentRefundsUsd: Number(perf?.refunds ?? 0),
      currentProductCostsUsd: Number((perf?.productCosts ?? 0) + (perf?.shippingCosts ?? 0)),
      currentRealNetProfitUsd: net,
      currentOrderCount: Number(perf?.receiptCount ?? 0)
    };
  }

  private rebuildInsights(perf: FinancialAiPerfLike | null): void {
    const gross = Number(perf?.grossSalesUsd ?? perf?.grossSales ?? 0);
    const net = Number(perf?.netProfitUsd ?? perf?.netProfit ?? 0);
    const margin = Number(perf?.profitMarginPercent ?? perf?.netMarginPercent ?? perf?.netProfitMargin ?? 0);
    const fees = Number(perf?.platformFees ?? 0);
    const ads = Number(perf?.internalAdsCost ?? 0) + Number(perf?.externalAdsCost ?? 0);

    if (gross <= 0) {
      this.insights.set([]);
      return;
    }

    const feePct = Number(((fees / gross) * 100).toFixed(1));
    const roas = ads > 0 ? Number((gross / ads).toFixed(1)) : 0;
    const list: FinancialInsight[] = [];

    if (feePct > 15) {
      list.push({
        id: 'fee-load',
        type: 'warning',
        title: this.transloco.translate('finance.aiAnalysis.feeWarningTitle'),
        description: this.transloco.translate('finance.aiAnalysis.feeWarningDesc', { pct: feePct }),
        impactUsd: Math.round(gross * 0.05),
        actionText: this.transloco.translate('finance.aiAnalysis.feeWarningAction'),
        targetRoute: '/finance/profit'
      });
    }

    if (margin > 35) {
      list.push({
        id: 'healthy-margin',
        type: 'success',
        title: this.transloco.translate('finance.aiAnalysis.healthyMarginTitle'),
        description: this.transloco.translate('finance.aiAnalysis.healthyMarginDesc', { pct: Number(margin.toFixed(1)) }),
        impactUsd: Math.max(0, Math.round(net * 0.1)),
        actionText: this.transloco.translate('finance.aiAnalysis.healthyMarginAction'),
        targetRoute: '/analytics/ai-audit'
      });
    } else if (net < 0) {
      list.push({
        id: 'net-loss',
        type: 'warning',
        title: this.transloco.translate('finance.aiAnalysis.netLossTitle'),
        description: this.transloco.translate('finance.aiAnalysis.netLossDesc', { amount: Math.abs(net).toFixed(2) }),
        impactUsd: Math.round(net),
        actionText: this.transloco.translate('finance.aiAnalysis.netLossAction'),
        targetRoute: '/finance/accounting'
      });
    }

    if (roas > 0) {
      list.push({
        id: 'ad-roas',
        type: 'opportunity',
        title: this.transloco.translate('finance.aiAnalysis.adEfficiencyTitle', { score: roas }),
        description: this.transloco.translate('finance.aiAnalysis.adEfficiencyDesc', { score: roas }),
        impactUsd: Math.round(gross * 0.12),
        actionText: this.transloco.translate('finance.aiAnalysis.adEfficiencyAction'),
        targetRoute: '/analytics/ai-audit'
      });
    }

    this.insights.set(list);
  }

  private showToast(msg: string, isError: boolean): void {
    this.toastMessage.set(msg);
    this.toastIsError.set(isError);
    setTimeout(() => {
      if (this.toastMessage() === msg) {
        this.toastMessage.set('');
      }
    }, 4500);
  }
}
