import {
  AfterViewInit,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnDestroy,
  ViewChild,
  computed,
  effect,
  inject,
  input,
  output,
  signal
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { Chart, registerables } from 'chart.js';
import { AiForecastHorizonItemDto, AiForecastScenarioItemDto } from '../../../core/models/accounting.models';
import { ThemeService } from '../../../core/services/theme.service';

Chart.register(...registerables);

@Component({
  selector: 'app-cashflow-forecast-chart',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <div class="forecast-stack">
        <!-- 3 SCENARIO MATRIX -->
        @if (scenarios().length > 0) {
          <div class="scenarios-grid">
            @for (sc of scenarios(); track sc.scenarioCode) {
              <button
                type="button"
                class="scenario-card"
                [class.active]="selectedScenarioCode() === sc.scenarioCode"
                [class.conservative]="sc.scenarioCode === 'conservative'"
                [class.optimistic]="sc.scenarioCode === 'optimistic'"
                (click)="scenarioSelected.emit(sc.scenarioCode)"
              >
                <div class="sc-top">
                  <span class="sc-title">{{ sc.scenarioTitle }}</span>
                  <span class="sc-badge">{{ sc.badgeText }}</span>
                </div>
                <div class="sc-profit" [class.text-red]="sc.expectedNetProfitUsd < 0">
                  {{ formatMoney(sc.expectedNetProfitUsd) }}
                </div>
                <div class="sc-sub">
                  {{ t('finance.aiAnalysis.scenarioMeta', { gross: formatMoney(sc.expectedGrossUsd), orders: sc.estimatedOrders, margin: sc.expectedMarginPct }) }}
                </div>
                <p class="sc-driver">{{ sc.keyDriverSummary }}</p>
              </button>
            }
          </div>
        }

        <!-- CHART.JS + WHAT-IF SIMULATOR ROW -->
        <div class="chart-whatif-grid">
          <div class="panel-card chart-panel">
            <div class="panel-head">
              <div>
                <h3 class="panel-title">{{ t('finance.aiAnalysis.cashflowChartTitle') }}</h3>
                <p class="panel-sub">{{ t('finance.aiAnalysis.cashflowChartSub') }}</p>
              </div>
              <span class="scenario-pill">{{ activeScenarioLabel() }}</span>
            </div>
            <div class="chart-canvas-wrap">
              <canvas #forecastCanvas></canvas>
            </div>
          </div>

          <!-- WHAT-IF INTERACTIVE SIMULATOR (FAZ 2) -->
          <div class="panel-card whatif-panel">
            <div class="panel-head">
              <div>
                <h3 class="panel-title">🎛️ {{ t('finance.aiAnalysis.whatIfTitle') }}</h3>
                <p class="panel-sub">{{ t('finance.aiAnalysis.whatIfSub') }}</p>
              </div>
              @if (hasWhatIfChange()) {
                <button type="button" class="btn-reset" (click)="resetWhatIf()">
                  {{ t('finance.aiAnalysis.whatIfReset') }}
                </button>
              }
            </div>

            <div class="slider-group">
              <div class="slider-row">
                <span>{{ t('finance.aiAnalysis.whatIfPriceLabel') }}</span>
                <strong [class.text-green]="priceDeltaPct() > 0" [class.text-orange]="priceDeltaPct() < 0">
                  {{ priceDeltaPct() > 0 ? '+' : '' }}{{ priceDeltaPct() }}%
                </strong>
              </div>
              <input type="range" min="-15" max="25" step="1" [ngModel]="priceDeltaPct()" (ngModelChange)="priceDeltaPct.set($event)" />
            </div>

            <div class="slider-group">
              <div class="slider-row">
                <span>{{ t('finance.aiAnalysis.whatIfAdLabel') }}</span>
                <strong class="text-purple">{{ adDeltaPct() > 0 ? '+' : '' }}{{ adDeltaPct() }}%</strong>
              </div>
              <input type="range" min="-30" max="60" step="5" [ngModel]="adDeltaPct()" (ngModelChange)="adDeltaPct.set($event)" />
            </div>

            <div class="slider-group">
              <div class="slider-row">
                <span>{{ t('finance.aiAnalysis.whatIfCouponLabel') }}</span>
                <strong [class.text-red]="couponPct() > maxSafeCouponWithOffsite()">{{ couponPct() }}%</strong>
              </div>
              <input type="range" min="0" max="25" step="1" [ngModel]="couponPct()" (ngModelChange)="couponPct.set($event)" />
            </div>

            <div class="sim-output">
              <div class="sim-kv">
                <span>{{ t('finance.aiAnalysis.whatIfSimProfit') }}</span>
                <strong [class.text-green]="whatIfResult().netProfitUsd >= 0" [class.text-red]="whatIfResult().netProfitUsd < 0">
                  {{ formatMoney(whatIfResult().netProfitUsd) }}
                </strong>
              </div>
              <div class="sim-kv">
                <span>{{ t('finance.aiAnalysis.whatIfDelta') }}</span>
                <strong [class.text-green]="whatIfResult().deltaUsd >= 0" [class.text-red]="whatIfResult().deltaUsd < 0">
                  {{ whatIfResult().deltaUsd >= 0 ? '+' : '' }}{{ formatMoney(whatIfResult().deltaUsd) }}
                </strong>
              </div>
              <div class="sim-kv">
                <span>{{ t('finance.aiAnalysis.whatIfMargin') }}</span>
                <strong>%{{ whatIfResult().marginPct }}</strong>
              </div>
            </div>

            @if (couponPct() > maxSafeCouponWithOffsite()) {
              <div class="guardrail-warn">
                ⚠️ {{ t('finance.aiAnalysis.whatIfOffsiteWarn', { maxSafe: maxSafeCouponWithOffsite() }) }}
              </div>
            }
          </div>
        </div>

        <!-- MULTI-HORIZON TABLE -->
        <div class="panel-card">
          <h3 class="panel-title">{{ t('finance.aiAnalysis.projectionTitle') }}</h3>
          <div class="table-responsive">
            <table class="data-table">
              <thead>
                <tr>
                  <th>{{ t('finance.aiAnalysis.colPeriod') }}</th>
                  <th>{{ t('finance.aiAnalysis.colEstOrders') }}</th>
                  <th>{{ t('finance.aiAnalysis.colGrossRevenue') }}</th>
                  <th>{{ t('finance.aiAnalysis.colFeesAndAds') }}</th>
                  <th>{{ t('finance.aiAnalysis.colProductionShipping') }}</th>
                  <th>{{ t('finance.aiAnalysis.colEstNetProfit') }}</th>
                  <th>{{ t('finance.aiAnalysis.colEstBankPayout') }}</th>
                  <th>{{ t('finance.aiAnalysis.colReserveRelease') }}</th>
                </tr>
              </thead>
              <tbody>
                @for (row of adjustedHorizons(); track row.horizonCode) {
                  <tr>
                    <td><strong>{{ row.horizonTitle }}</strong></td>
                    <td>{{ t('finance.aiAnalysis.ordersUnit', { count: row.estimatedOrders }) }}</td>
                    <td class="mono">{{ formatMoney(row.expectedGrossUsd) }}</td>
                    <td class="mono text-orange">-{{ formatMoney(row.expectedFeesAndAdsUsd) }}</td>
                    <td class="mono text-orange">-{{ formatMoney(row.expectedCostsUsd) }}</td>
                    <td class="mono" [class.text-green]="row.expectedNetProfitUsd >= 0" [class.text-red]="row.expectedNetProfitUsd < 0">
                      <strong>{{ formatMoney(row.expectedNetProfitUsd) }}</strong>
                    </td>
                    <td>
                      <span class="conf-pill high">
                        ₺{{ row.estimatedBankPayoutTry | number:'1.0-0' }} (%{{ row.expectedMarginPct }})
                      </span>
                    </td>
                    <td class="mono text-blue">₺{{ row.estimatedReserveReleaseTry | number:'1.0-0' }}</td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="8" class="empty-cell">{{ t('finance.aiAnalysis.projectionEmpty') }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </ng-container>
  `,
  styles: [`
    .forecast-stack { display: flex; flex-direction: column; gap: 18px; }
    .scenarios-grid {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 14px;
    }
    .scenario-card {
      text-align: left;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 16px;
      color: var(--text-secondary);
      cursor: pointer;
      display: flex;
      flex-direction: column;
      gap: 8px;
      transition: border-color 150ms ease-out;
    }
    .scenario-card:hover { border-color: rgba(139, 92, 246, 0.45); }
    .scenario-card.active {
      border-color: #8b5cf6;
      box-shadow: inset 0 0 0 1px #8b5cf6;
      background: rgba(139, 92, 246, 0.09);
    }
    .sc-top {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 6px;
    }
    .sc-title { font-size: 0.88rem; font-weight: 700; color: var(--text-primary); text-wrap: balance; line-height: 1.3; }
    .sc-badge {
      font-size: 0.75rem;
      font-weight: 600;
      padding: 2px 8px;
      border-radius: 6px;
      background: rgba(139, 92, 246, 0.16);
      color: #c4b5fd;
      line-height: 1.3;
    }
    .scenario-card.conservative .sc-badge { background: rgba(245, 158, 11, 0.16); color: var(--status-warning); }
    .scenario-card.optimistic .sc-badge { background: rgba(16, 185, 129, 0.16); color: var(--status-success); }
    .sc-profit {
      font-size: 1.4rem;
      font-weight: 800;
      color: var(--status-success);
      font-variant-numeric: tabular-nums;
      line-height: 1.1;
    }
    .sc-sub { font-size: 0.76rem; color: var(--text-muted); font-variant-numeric: tabular-nums; }
    .sc-driver { font-size: 0.78rem; color: var(--text-secondary); margin: 0; line-height: 1.45; text-wrap: pretty; }

    .chart-whatif-grid {
      display: grid;
      grid-template-columns: minmax(0, 7fr) minmax(0, 5fr);
      gap: 16px;
    }
    .panel-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 16px;
      padding: 18px 20px;
      min-width: 0;
    }
    .panel-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 10px; margin-bottom: 14px; }
    .panel-title { font-size: 1rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .panel-sub { font-size: 0.76rem; color: var(--text-muted); margin: 3px 0 0 0; }
    .scenario-pill {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 4px 10px;
      border-radius: 999px;
      background: rgba(56, 189, 248, 0.14);
      color: #38bdf8;
      white-space: nowrap;
    }
    .chart-canvas-wrap { position: relative; height: 260px; width: 100%; }

    .whatif-panel { display: flex; flex-direction: column; gap: 12px; }
    .btn-reset {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      border-radius: 6px;
      padding: 4px 10px;
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
    }
    .slider-group { display: flex; flex-direction: column; gap: 5px; }
    .slider-row { display: flex; justify-content: space-between; font-size: 0.78rem; color: var(--text-secondary); }
    .slider-group input[type="range"] { width: 100%; accent-color: #8b5cf6; cursor: pointer; }

    .sim-output {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 12px 14px;
      display: flex;
      flex-direction: column;
      gap: 7px;
      margin-top: 2px;
    }
    .sim-kv { display: flex; justify-content: space-between; align-items: center; font-size: 0.8rem; color: var(--text-muted); }
    .sim-kv strong { font-family: ui-monospace, SFMono-Regular, monospace; font-size: 0.9rem; color: var(--text-primary); }
    .guardrail-warn {
      font-size: 0.74rem;
      color: var(--status-warning);
      background: rgba(245, 158, 11, 0.12);
      border: 1px solid rgba(245, 158, 11, 0.32);
      border-radius: 8px;
      padding: 8px 10px;
      line-height: 1.4;
    }

    .table-responsive { overflow-x: auto; margin-top: 12px; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 0.8rem; text-align: left; }
    .data-table th {
      padding: 10px 12px;
      color: var(--text-muted);
      font-weight: 600;
      border-bottom: 1px solid var(--border-subtle);
      white-space: nowrap;
    }
    .data-table td {
      padding: 11px 12px;
      border-bottom: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      white-space: nowrap;
    }
    .mono { font-variant-numeric: tabular-nums; }
    .text-green { color: var(--status-success) !important; }
    .text-blue { color: #38bdf8 !important; }
    .text-orange { color: var(--accent-brand) !important; }
    .text-purple { color: #c084fc !important; }
    .text-red { color: var(--status-danger) !important; }
    .conf-pill.high {
      font-size: 0.72rem;
      padding: 3px 8px;
      border-radius: 6px;
      font-weight: 700;
      background: rgba(16, 185, 129, 0.15);
      color: var(--status-success);
    }
    .empty-cell { text-align: center; color: var(--text-muted); padding: 22px !important; white-space: normal !important; }

    @media (max-width: 1024px) {
      .scenarios-grid, .chart-whatif-grid { grid-template-columns: 1fr; }
    }
  `]
})
export class CashflowForecastChartComponent implements AfterViewInit, OnDestroy {
  @ViewChild('forecastCanvas') private canvasRef?: ElementRef<HTMLCanvasElement>;

  readonly horizons = input<AiForecastHorizonItemDto[]>([]);
  readonly scenarios = input<AiForecastScenarioItemDto[]>([]);
  readonly selectedScenarioCode = input<string>('baseline');
  readonly maxSafeCouponWithOffsite = input<number>(12);
  readonly isTry = input<boolean>(true);
  readonly exchangeRate = input<number>(49.5);

  readonly scenarioSelected = output<string>();

  // What-If interactive sliders
  readonly priceDeltaPct = signal<number>(0);
  readonly adDeltaPct = signal<number>(0);
  readonly couponPct = signal<number>(0);

  private chartInstance: Chart | null = null;
  private viewReady = signal(false);

  readonly hasWhatIfChange = computed(() =>
    this.priceDeltaPct() !== 0 || this.adDeltaPct() !== 0 || this.couponPct() !== 0
  );

  readonly scenarioMultiplier = computed(() => {
    const code = this.selectedScenarioCode();
    const list = this.scenarios();
    const base = list.find(s => s.scenarioCode === 'baseline');
    const selected = list.find(s => s.scenarioCode === code);
    if (base && selected && base.expectedGrossUsd > 0) {
      return selected.expectedGrossUsd / base.expectedGrossUsd;
    }
    if (code === 'conservative') return 0.85;
    if (code === 'optimistic') return 1.18;
    return 1.0;
  });

  readonly activeScenarioLabel = computed(() => {
    const sc = this.scenarios().find(s => s.scenarioCode === this.selectedScenarioCode());
    return sc ? `${sc.scenarioTitle} (${sc.badgeText})` : 'Baz';
  });

  readonly adjustedHorizons = computed<AiForecastHorizonItemDto[]>(() => {
    const mult = this.scenarioMultiplier();
    return this.horizons().map(h => {
      const gross = Number((h.expectedGrossUsd * mult).toFixed(2));
      const fees = Number((h.expectedFeesAndAdsUsd * mult).toFixed(2));
      const costs = Number((h.expectedCostsUsd * mult).toFixed(2));
      const profit = Number((gross - fees - costs).toFixed(2));
      const margin = gross > 0 ? Number(((profit / gross) * 100).toFixed(1)) : 0;
      return {
        ...h,
        estimatedOrders: Math.max(0, Math.round(h.estimatedOrders * mult)),
        expectedGrossUsd: gross,
        expectedGrossTry: Number((gross * this.exchangeRate()).toFixed(2)),
        expectedFeesAndAdsUsd: fees,
        expectedCostsUsd: costs,
        expectedNetProfitUsd: profit,
        expectedNetProfitTry: Number((profit * this.exchangeRate()).toFixed(2)),
        expectedMarginPct: margin,
        estimatedBankPayoutTry: Number((h.estimatedBankPayoutTry * mult).toFixed(2)),
        estimatedReserveReleaseTry: Number((h.estimatedReserveReleaseTry * mult).toFixed(2))
      };
    });
  });

  readonly whatIfResult = computed(() => {
    const first = this.adjustedHorizons()[0];
    if (!first || first.expectedGrossUsd <= 0) {
      return { netProfitUsd: 0, deltaUsd: 0, marginPct: 0 };
    }

    const priceFactor = 1 + this.priceDeltaPct() / 100;
    const couponFactor = 1 - this.couponPct() / 100;
    // Price elasticity approximation: +10% price slightly reduces order volume (~-3.5%), ad increase lifts volume (~+0.35x)
    const volumeElasticity = Math.max(0.5, 1 - this.priceDeltaPct() * 0.0035 + this.adDeltaPct() * 0.0035 + this.couponPct() * 0.008);

    const simGross = first.expectedGrossUsd * priceFactor * couponFactor * volumeElasticity;
    const baseFeeRatio = first.expectedFeesAndAdsUsd / first.expectedGrossUsd;
    const adBump = (this.adDeltaPct() / 100) * 0.06;
    const simFees = simGross * Math.max(0.1, baseFeeRatio + adBump);
    const simCosts = first.expectedCostsUsd * volumeElasticity;
    const simProfit = Number((simGross - simFees - simCosts).toFixed(2));
    const delta = Number((simProfit - first.expectedNetProfitUsd).toFixed(2));
    const margin = simGross > 0 ? Number(((simProfit / simGross) * 100).toFixed(1)) : 0;
    return { netProfitUsd: simProfit, deltaUsd: delta, marginPct: margin };
  });

  private readonly themeService = inject(ThemeService);

  constructor() {
    effect(() => {
      const ready = this.viewReady();
      const rows = this.adjustedHorizons();
      const isTry = this.isTry();
      const rate = this.exchangeRate();
      const palette = this.themeService.chartPalette();
      if (ready) {
        this.renderChart(rows, isTry, rate, palette);
      }
    });
  }

  ngAfterViewInit(): void {
    this.viewReady.set(true);
  }

  ngOnDestroy(): void {
    this.chartInstance?.destroy();
    this.chartInstance = null;
  }

  resetWhatIf(): void {
    this.priceDeltaPct.set(0);
    this.adDeltaPct.set(0);
    this.couponPct.set(0);
  }

  formatMoney(usd: number): string {
    if (this.isTry()) {
      return '₺' + (usd * this.exchangeRate()).toLocaleString('tr-TR', { maximumFractionDigits: 0 });
    }
    return '$' + usd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }

  private renderChart(
    rows: AiForecastHorizonItemDto[],
    isTry: boolean,
    rate: number,
    palette: ReturnType<ThemeService['chartPalette']>
  ): void {
    const canvas = this.canvasRef?.nativeElement;
    if (!canvas) return;

    this.chartInstance?.destroy();
    const mult = isTry ? rate : 1;
    const sym = isTry ? '₺' : '$';

    this.chartInstance = new Chart(canvas, {
      type: 'bar',
      data: {
        labels: rows.map(r => r.horizonTitle),
        datasets: [
          {
            label: `Brüt Ciro (${sym})`,
            data: rows.map(r => Number((r.expectedGrossUsd * mult).toFixed(2))),
            backgroundColor: palette.profitFill,
            borderColor: palette.profit,
            borderWidth: 1.5,
            borderRadius: 6
          },
          {
            label: `Net Kâr (${sym})`,
            data: rows.map(r => Number((r.expectedNetProfitUsd * mult).toFixed(2))),
            backgroundColor: palette.revenueFill,
            borderColor: palette.revenue,
            borderWidth: 1.5,
            borderRadius: 6
          },
          {
            label: `Kesinti & Maliyet (${sym})`,
            data: rows.map(r => Number(((r.expectedFeesAndAdsUsd + r.expectedCostsUsd) * mult).toFixed(2))),
            backgroundColor: 'rgba(249, 115, 22, 0.25)',
            borderColor: palette.brand,
            borderWidth: 1.5,
            borderRadius: 6
          }
        ]
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        plugins: {
          legend: {
            labels: { color: palette.tickColor, font: { size: 11 } }
          },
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
            ticks: { color: palette.tickColor, font: { size: 11 } },
            grid: { color: palette.gridColor }
          },
          y: {
            ticks: {
              color: palette.tickColor,
              font: { size: 11 },
              callback: (v) => `${sym}${Number(v).toLocaleString(isTry ? 'tr-TR' : 'en-US')}`
            },
            grid: { color: palette.gridColor }
          }
        }
      }
    });
  }
}
