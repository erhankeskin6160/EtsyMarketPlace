import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  ElementRef,
  OnDestroy,
  OnInit,
  ViewChild,
  effect,
  inject
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { Chart, registerables } from 'chart.js';
import { EtsyApiService, EtsyRateLimitSnapshot, FinancialPerformanceDto } from '../../core/services/etsy-api.service';
import { ThemeService } from '../../core/services/theme.service';
import { DailyBrief } from '../../core/models/etsy.models';
import { UiSkeletonComponent } from '../../shared/ui/ui-skeleton.component';
import { UiEmptyStateComponent } from '../../shared/ui/ui-empty-state.component';
import { UiErrorStateComponent } from '../../shared/ui/ui-error-state.component';

Chart.register(...registerables);

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-dashboard',
  standalone: true,
  imports: [
    CommonModule,
    RouterModule,
    TranslocoDirective,
    UiSkeletonComponent,
    UiEmptyStateComponent,
    UiErrorStateComponent
  ],
  providers: [provideTranslocoScope('dashboard')],
  templateUrl: './dashboard.component.html',
  styleUrls: ['./dashboard.component.css']
})
export class DashboardComponent implements OnInit, OnDestroy {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  readonly apiService = inject(EtsyApiService);
  readonly themeService = inject(ThemeService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('trendChart') chartCanvas?: ElementRef<HTMLCanvasElement>;
  chartInstance?: Chart;
  private chartInitTimer: ReturnType<typeof setTimeout> | null = null;

  loadingKpis = true;
  loadingOrders = true;
  loadingSeries = true;

  hasTrendSeries = false;
  recentOrdersError = false;
  trendError = false;
  topProductTitle: string | null = null;
  topProductRevenueUsd = 0;
  recentOrdersWarning: string | null = null;
  seriesWarning: string | null = null;
  rateLimitStatus: EtsyRateLimitSnapshot | null = null;
  private trendLabels: string[] = [];
  private trendGross: number[] = [];
  private trendNet: number[] = [];

  financialPerformance: FinancialPerformanceDto | null = null;
  dailyBrief: DailyBrief | null = null;
  grossSalesUsd = 0;
  grossSalesTry = 0;
  netProfitUsd = 0;
  netProfitTry = 0;
  etsyFeesUsd = 0;
  internalAdsUsd = 0;
  externalAdsUsd = 0;
  etsyDeductionsUsd = 0;
  etsyDeductionsTry = 0;
  adsTotalUsd = 0;
  billPaymentsUsd = 0;
  billPaymentsTry = 0;
  private activeListingsCount: number | null = null;
  private activeListingsError = false;

  // Expenses popover state
  isHoveringExpenses = false;
  isExpensesPopoverOpen = false;
  private hoverTimer: ReturnType<typeof setTimeout> | null = null;
  private leaveTimer: ReturnType<typeof setTimeout> | null = null;

  expensesBreakdown: Array<{
    type: string;
    typeClass: string;
    name: string;
    rate: string;
    amountText: string;
    desc: string;
    isTotal: boolean;
    isCreditInfo?: boolean;
  }> = [];

  liveOrders: Array<{
    date: string;
    receiptId: number;
    title: string;
    quantity: number;
    totalUsd: number;
    netProfitUsd: number;
    hasCost: boolean;
  }> = [];

  constructor() {
    effect(() => {
      const palette = this.themeService.chartPalette();
      this.applyChartTheme(palette);
    });
  }

  ngOnInit(): void {
    this.loadLiveKpis();
    this.loadRecentOrders();
    this.loadDailySeries();
    this.loadRateLimitStatus();

    this.transloco
      .selectTranslation('dashboard')
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe(() => {
        if (this.financialPerformance) {
          this.buildExpensesBreakdown(this.financialPerformance);
        }
        if (this.chartInstance) {
          this.chartInstance.data.datasets[0].label = this.transloco.translate('dashboard.chart.datasetRevenue');
          this.chartInstance.data.datasets[1].label = this.transloco.translate('dashboard.chart.datasetProfit');
          this.chartInstance.update('none');
        }
      });
  }

  get activeListingsText(): string {
    if (this.activeListingsCount === null) return '—';
    return this.activeListingsCount >= 100
      ? this.transloco.translate('dashboard.kpi.listingsCountPlus')
      : this.transloco.translate('dashboard.kpi.listingsCount', { count: this.activeListingsCount });
  }

  get activeListingsNote(): string {
    if (this.activeListingsError) return this.transloco.translate('dashboard.kpi.listingsAuthNote');
    if (this.activeListingsCount === null) return this.transloco.translate('dashboard.kpi.listingsLoading');
    return this.transloco.translate('dashboard.kpi.listingsLiveNote');
  }

  loadRateLimitStatus(): void {
    this.apiService
      .getEtsyRateLimitStatus()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: status => {
          this.rateLimitStatus = status;
        },
        error: () => {
          // Non-critical telemetry banner
        }
      });
  }

  formatRetryAfter(seconds: number | null): string {
    if (!seconds || seconds <= 0) return this.transloco.translate('dashboard.rateLimit.resetPending');
    const hrs = Math.floor(seconds / 3600);
    const mins = Math.floor((seconds % 3600) / 60);
    return hrs > 0
      ? this.transloco.translate('dashboard.rateLimit.resetHoursMins', { hrs, mins })
      : this.transloco.translate('dashboard.rateLimit.resetMins', { mins });
  }

  loadRecentOrders(): void {
    this.loadingOrders = true;
    this.apiService
      .getRecentOrders(15)
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: res => {
          this.liveOrders = res?.orders ?? [];
          this.recentOrdersError = false;
          this.loadingOrders = false;
          this.recentOrdersWarning = res?.ledgerOk === false && res?.ledgerWarning ? res.ledgerWarning : null;
        },
        error: () => {
          this.liveOrders = [];
          this.recentOrdersError = true;
          this.loadingOrders = false;
          this.recentOrdersWarning = null;
        }
      });
  }

  loadDailySeries(): void {
    this.loadingSeries = true;
    this.apiService
      .getDailySeries()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: res => {
          this.trendLabels = res?.labels ?? [];
          this.trendGross = res?.grossSales ?? [];
          this.trendNet = res?.netProfit ?? [];
          this.topProductTitle = res?.topProductTitle ?? null;
          this.topProductRevenueUsd = res?.topProductRevenueUsd ?? 0;
          this.hasTrendSeries = this.trendLabels.length > 0;
          this.trendError = false;
          this.loadingSeries = false;
          this.seriesWarning = res?.ledgerOk === false && res?.ledgerWarning ? res.ledgerWarning : null;
          this.tryInitChart();
        },
        error: () => {
          this.hasTrendSeries = false;
          this.trendError = true;
          this.loadingSeries = false;
          this.seriesWarning = null;
        }
      });
  }

  get topProductText(): string {
    if (!this.topProductTitle) {
      return this.seriesWarning
        ? this.transloco.translate('dashboard.copilot.topProductApiWarning', { warning: this.seriesWarning })
        : this.transloco.translate('dashboard.copilot.topProductEmpty');
    }
    return this.transloco.translate('dashboard.copilot.topProductSummary', {
      title: this.topProductTitle,
      revenue: this.topProductRevenueUsd.toFixed(2)
    });
  }

  loadLiveKpis(): void {
    this.loadingKpis = true;
    this.apiService
      .getFinancialPerformance('this_month')
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: perf => {
          const fallbackRate = perf.exchangeRateUsed || this.apiService.exchangeRate() || 49.12;
          this.financialPerformance = perf;
          this.grossSalesUsd = perf.grossSales;
          this.grossSalesTry = perf.grossSalesTRY ?? perf.grossSales * fallbackRate;
          this.netProfitUsd = perf.netProfit;
          this.netProfitTry = perf.netProfitTRY ?? perf.netProfit * fallbackRate;
          this.etsyFeesUsd = perf.platformFees;
          this.internalAdsUsd = perf.internalAdsCost ?? 0;
          this.externalAdsUsd = perf.externalAdsCost ?? 0;
          this.adsTotalUsd = this.internalAdsUsd + this.externalAdsUsd;
          this.etsyDeductionsUsd = this.etsyFeesUsd + this.adsTotalUsd;
          const feesTry = perf.platformFeesTRY ?? this.etsyFeesUsd * fallbackRate;
          const intAdsTry = perf.internalAdsCostTRY ?? this.internalAdsUsd * fallbackRate;
          const extAdsTry = perf.externalAdsCostTRY ?? this.externalAdsUsd * fallbackRate;
          this.etsyDeductionsTry = feesTry + intAdsTry + extAdsTry;
          this.billPaymentsUsd = perf.billPaymentsUSD ?? 0;
          this.billPaymentsTry = perf.billPaymentsTRY ?? this.billPaymentsUsd * fallbackRate;
          this.loadingKpis = false;
          this.buildExpensesBreakdown(perf);
          this.tryInitChart();
          this.loadRateLimitStatus();
        },
        error: () => {
          this.loadRateLimitStatus();
          this.financialPerformance = null;
          this.grossSalesUsd = 0;
          this.grossSalesTry = 0;
          this.netProfitUsd = 0;
          this.netProfitTry = 0;
          this.etsyFeesUsd = 0;
          this.internalAdsUsd = 0;
          this.externalAdsUsd = 0;
          this.adsTotalUsd = 0;
          this.etsyDeductionsUsd = 0;
          this.etsyDeductionsTry = 0;
          this.billPaymentsUsd = 0;
          this.billPaymentsTry = 0;
          this.expensesBreakdown = [];
          this.loadingKpis = false;
        }
      });

    this.apiService
      .getDailyBrief()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: brief => {
          this.dailyBrief = brief;
        },
        error: () => {
          this.dailyBrief = null;
        }
      });

    this.apiService
      .getShopActiveListings(undefined, 100)
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this._onPushCdr))
      .subscribe({
        next: items => {
          this.activeListingsCount = items?.length ?? 0;
          this.activeListingsError = false;
        },
        error: () => {
          this.activeListingsCount = null;
          this.activeListingsError = true;
        }
      });
  }

  private buildExpensesBreakdown(perf: FinancialPerformanceDto): void {
    const rate = perf.exchangeRateUsed || this.apiService.exchangeRate() || 49.12;
    const gross = perf.grossSales || 0;
    const tr = (key: string, params?: Record<string, unknown>) => this.transloco.translate(key, params);
    const pct = (value: number) =>
      gross > 0 ? tr('dashboard.popover.ratioOfGross', { pct: ((value / gross) * 100).toFixed(1) }) : '—';
    const money = (usdValue: number, tryOverride?: number) => {
      const tryVal = tryOverride ?? usdValue * rate;
      return `-$${usdValue.toFixed(2)} (-₺${tryVal.toFixed(2)})`;
    };

    const feesTry = perf.platformFeesTRY ?? perf.platformFees * rate;
    const intAdsTry = perf.internalAdsCostTRY ?? (perf.internalAdsCost ?? 0) * rate;
    const extAdsTry = perf.externalAdsCostTRY ?? (perf.externalAdsCost ?? 0) * rate;
    const prodCostTry = perf.productCostsTRY ?? (perf.productCosts ?? 0) * rate;
    const shipCostTry = (perf.shippingCosts ?? 0) * rate;
    const refundsTry = perf.refundsTRY ?? (perf.refunds ?? 0) * rate;

    const rows: Array<{
      type: string;
      typeClass: string;
      name: string;
      rate: string;
      amountText: string;
      desc: string;
      isTotal: boolean;
      isCreditInfo?: boolean;
    }> = [
      {
        type: tr('dashboard.popover.rows.feeType'),
        typeClass: 'badge-fee',
        name: tr('dashboard.popover.rows.feeName'),
        rate: pct(perf.platformFees),
        amountText: money(perf.platformFees, feesTry),
        desc: tr('dashboard.popover.rows.feeDesc'),
        isTotal: false
      },
      {
        type: tr('dashboard.popover.rows.adType'),
        typeClass: 'badge-ad',
        name: tr('dashboard.popover.rows.internalAdName'),
        rate: pct(perf.internalAdsCost),
        amountText: money(perf.internalAdsCost, intAdsTry),
        desc: tr('dashboard.popover.rows.internalAdDesc'),
        isTotal: false
      },
      {
        type: tr('dashboard.popover.rows.adType'),
        typeClass: 'badge-ad',
        name: tr('dashboard.popover.rows.externalAdName'),
        rate: pct(perf.externalAdsCost),
        amountText: money(perf.externalAdsCost, extAdsTry),
        desc: tr('dashboard.popover.rows.externalAdDesc'),
        isTotal: false
      },
      {
        type: tr('dashboard.popover.rows.costType'),
        typeClass: 'badge-cost',
        name: tr('dashboard.popover.rows.productCostName'),
        rate: pct(perf.productCosts),
        amountText: money(perf.productCosts, prodCostTry),
        desc: tr('dashboard.popover.rows.productCostDesc'),
        isTotal: false
      },
      {
        type: tr('dashboard.popover.rows.costType'),
        typeClass: 'badge-cost',
        name: tr('dashboard.popover.rows.shippingCostName'),
        rate: pct(perf.shippingCosts),
        amountText: money(perf.shippingCosts, shipCostTry),
        desc: tr('dashboard.popover.rows.shippingCostDesc'),
        isTotal: false
      },
      {
        type: tr('dashboard.popover.rows.refundType'),
        typeClass: 'badge-refund',
        name: tr('dashboard.popover.rows.refundName'),
        rate: pct(perf.refunds),
        amountText: money(perf.refunds, refundsTry),
        desc: tr('dashboard.popover.rows.refundDesc'),
        isTotal: false
      }
    ];

    const total =
      perf.platformFees +
      perf.internalAdsCost +
      perf.externalAdsCost +
      perf.productCosts +
      perf.shippingCosts +
      perf.refunds;
    const totalTry = feesTry + intAdsTry + extAdsTry + prodCostTry + shipCostTry + refundsTry;

    rows.push({
      type: tr('dashboard.popover.rows.totalType'),
      typeClass: 'badge-total',
      name: tr('dashboard.popover.rows.totalName'),
      rate: pct(total),
      amountText: money(total, totalTry),
      desc: tr('dashboard.popover.rows.totalDesc'),
      isTotal: true
    });

    const billPaidUsd = perf.billPaymentsUSD ?? 0;
    const billPaidTry = perf.billPaymentsTRY ?? billPaidUsd * rate;
    if (billPaidUsd > 0) {
      const etsyNetTry = (perf.netProfitTRY ?? perf.netProfit * rate) + prodCostTry + shipCostTry + billPaidTry;
      const balanceText = `${etsyNetTry < 0 ? '-₺' : '₺'}${Math.abs(etsyNetTry).toFixed(2)}`;
      rows.push({
        type: tr('dashboard.popover.rows.billPaymentType'),
        typeClass: 'badge-payment',
        name: tr('dashboard.popover.rows.billPaymentName'),
        rate: tr('dashboard.popover.rows.billPaymentRate'),
        amountText: `+$${billPaidUsd.toFixed(2)} (+₺${billPaidTry.toFixed(2)})`,
        desc: tr('dashboard.popover.rows.billPaymentDesc', { balance: balanceText }),
        isTotal: false,
        isCreditInfo: true
      });
    }

    this.expensesBreakdown = rows;
  }

  private tryInitChart(): void {
    if (!this.hasTrendSeries || this.chartInstance) return;

    this.chartInitTimer = scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.chartInstance) return;
      const canvas = this.chartCanvas?.nativeElement;
      const ctx = canvas?.getContext('2d');
      if (!ctx) return;

      const palette = this.themeService.chartPalette();

      this.chartInstance = new Chart(ctx, {
        type: 'line',
        data: {
          labels: this.trendLabels,
          datasets: [
            {
              label: this.transloco.translate('dashboard.chart.datasetRevenue'),
              data: this.trendGross,
              borderColor: palette.revenue,
              backgroundColor: palette.revenueFill,
              fill: true,
              tension: 0.2,
              borderWidth: 2,
              pointRadius: 3.5,
              pointHoverRadius: 5,
              pointBackgroundColor: palette.revenue
            },
            {
              label: this.transloco.translate('dashboard.chart.datasetProfit'),
              data: this.trendNet,
              borderColor: palette.brand,
              backgroundColor: 'transparent',
              fill: false,
              tension: 0.2,
              borderWidth: 2,
              pointRadius: 3.5,
              pointHoverRadius: 5,
              pointBackgroundColor: palette.brand
            }
          ]
        },
        options: {
          responsive: true,
          maintainAspectRatio: false,
          interaction: { mode: 'index', intersect: false },
          plugins: {
            legend: { display: false },
            tooltip: {
              backgroundColor: palette.tooltipBg,
              borderColor: palette.tooltipBorder,
              borderWidth: 1,
              titleColor: palette.tooltipTitle,
              bodyColor: palette.tooltipBody
            }
          },
          scales: {
            x: {
              grid: { color: palette.gridColor },
              ticks: { color: palette.tickColor }
            },
            y: {
              grid: { color: palette.gridColor },
              ticks: {
                color: palette.tickColor,
                callback: v => '$' + v
              },
              min: 0
            }
          }
        }
      });
    });
  }

  private applyChartTheme(palette: ReturnType<ThemeService['chartPalette']>): void {
    if (!this.chartInstance) return;
    const ds = this.chartInstance.data.datasets;
    if (ds[0]) {
      ds[0].borderColor = palette.revenue;
      ds[0].backgroundColor = palette.revenueFill;
      (ds[0] as { pointBackgroundColor?: string }).pointBackgroundColor = palette.revenue;
    }
    if (ds[1]) {
      ds[1].borderColor = palette.brand;
      (ds[1] as { pointBackgroundColor?: string }).pointBackgroundColor = palette.brand;
    }
    const scales = this.chartInstance.options.scales;
    if (scales?.['x']) {
      if (scales['x'].grid) scales['x'].grid.color = palette.gridColor;
      if (scales['x'].ticks) scales['x'].ticks.color = palette.tickColor;
    }
    if (scales?.['y']) {
      if (scales['y'].grid) scales['y'].grid.color = palette.gridColor;
      if (scales['y'].ticks) scales['y'].ticks.color = palette.tickColor;
    }
    const tooltip = this.chartInstance.options.plugins?.tooltip;
    if (tooltip) {
      tooltip.backgroundColor = palette.tooltipBg;
      tooltip.borderColor = palette.tooltipBorder;
      tooltip.titleColor = palette.tooltipTitle;
      tooltip.bodyColor = palette.tooltipBody;
    }
    this.chartInstance.update('none');
  }

  onExpensesMouseEnter(): void {
    if (this.leaveTimer) {
      clearTimeout(this.leaveTimer);
      this.leaveTimer = null;
    }
    this.isHoveringExpenses = true;
    if (!this.isExpensesPopoverOpen) {
      this.hoverTimer = scheduleOnPushTimeout(this._onPushCdr, () => {
        this.isExpensesPopoverOpen = true;
      }, 900);
    }
  }

  onExpensesMouseLeave(): void {
    if (this.hoverTimer) {
      clearTimeout(this.hoverTimer);
      this.hoverTimer = null;
    }
    this.isHoveringExpenses = false;
    this.leaveTimer = scheduleOnPushTimeout(this._onPushCdr, () => {
      this.isExpensesPopoverOpen = false;
    }, 300);
  }

  onPopoverMouseEnter(): void {
    if (this.leaveTimer) {
      clearTimeout(this.leaveTimer);
      this.leaveTimer = null;
    }
    this.isHoveringExpenses = true;
    this.isExpensesPopoverOpen = true;
  }

  onPopoverMouseLeave(): void {
    this.onExpensesMouseLeave();
  }

  toggleExpensesPopover(): void {
    if (this.hoverTimer) {
      clearTimeout(this.hoverTimer);
      this.hoverTimer = null;
    }
    this.isExpensesPopoverOpen = !this.isExpensesPopoverOpen;
  }

  closeExpensesPopover(): void {
    if (this.hoverTimer) {
      clearTimeout(this.hoverTimer);
      this.hoverTimer = null;
    }
    this.isExpensesPopoverOpen = false;
    this.isHoveringExpenses = false;
  }

  ngOnDestroy(): void {
    if (this.hoverTimer) clearTimeout(this.hoverTimer);
    if (this.leaveTimer) clearTimeout(this.leaveTimer);
    if (this.chartInitTimer) clearTimeout(this.chartInitTimer);
    if (this.chartInstance) this.chartInstance.destroy();
  }
}
