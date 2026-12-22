import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslocoDirective } from '@jsverse/transloco';

@Component({
  selector: 'app-cfo-health-hero',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <div class="hero-grid">
        <!-- Health Score Ring -->
        <div class="hero-card score-card">
          <div class="ring-wrap">
            <svg viewBox="0 0 100 100" class="ring-svg">
              <circle cx="50" cy="50" r="42" class="ring-track"></circle>
              <circle
                cx="50"
                cy="50"
                r="42"
                class="ring-progress"
                [style.stroke]="scoreColor()"
                [style.stroke-dasharray]="circumference"
                [style.stroke-dashoffset]="dashOffset()"
              ></circle>
            </svg>
            <div class="ring-center">
              <span class="score-num">{{ healthScore() }}</span>
              <span class="score-grade" [style.color]="scoreColor()">{{ healthGrade() }}</span>
            </div>
          </div>
          <div class="score-info">
            <span class="eyebrow">{{ t('finance.aiAnalysis.healthScoreLabel') }}</span>
            <h3 class="score-headline">{{ t(healthStatusKey()) }}</h3>
            <p class="score-desc">
              {{ t('finance.aiAnalysis.healthScoreSummary', { margin: netMarginPct(), fee: feePct(), roas: roasScore() }) }}
            </p>
          </div>
        </div>

        <!-- Break-Even Progress -->
        <div class="hero-card breakeven-card">
          <div class="card-top-row">
            <span class="eyebrow">{{ t('finance.aiAnalysis.breakEvenTitle') }}</span>
            <span class="status-pill" [class.reached]="breakEvenReached()" [class.pending]="!breakEvenReached()">
              {{ breakEvenReached() ? t('finance.aiAnalysis.breakEvenReached') : t('finance.aiAnalysis.breakEvenPending') }}
            </span>
          </div>
          <div class="be-metrics">
            <div class="be-row">
              <strong class="be-orders">{{ currentOrders() }} / {{ breakEvenOrders() }} {{ t('finance.aiAnalysis.ordersShort') }}</strong>
              <span class="be-rev">{{ t('finance.aiAnalysis.thresholdLabel') }}: {{ formatMoney(breakEvenRevenueUsd()) }}</span>
            </div>
            <div class="progress-track">
              <div
                class="progress-fill"
                [style.width.%]="breakEvenProgressPct()"
                [class.fill-success]="breakEvenReached()"
                [class.fill-warn]="!breakEvenReached()"
              ></div>
            </div>
          </div>
          <p class="hero-footnote">
            {{ breakEvenReached() ? t('finance.aiAnalysis.breakEvenReachedDesc') : t('finance.aiAnalysis.breakEvenPendingDesc', { remaining: remainingOrders() }) }}
          </p>
        </div>

        <!-- 3D Workshop Resource & Missing Cost Card -->
        <div class="hero-card ops-card">
          <span class="eyebrow">{{ t('finance.aiAnalysis.opsReadinessTitle') }}</span>
          <div class="ops-boxes">
            <div class="ops-box">
              <span class="ops-lbl">{{ t('finance.aiAnalysis.filamentLabel') }}</span>
              <strong class="ops-val">{{ estimatedFilamentKg() | number:'1.1-2' }} kg</strong>
            </div>
            <div class="ops-box">
              <span class="ops-lbl">{{ t('finance.aiAnalysis.boxesLabel') }}</span>
              <strong class="ops-val">{{ estimatedShippingBoxes() }} {{ t('finance.aiAnalysis.unitPcs') }}</strong>
            </div>
          </div>
          @if (missingCostOrderCount() > 0) {
            <button type="button" class="missing-cost-btn" (click)="openMissingCosts.emit()">
              ⚠️ {{ t('finance.aiAnalysis.missingCostsAlert', { count: missingCostOrderCount() }) }} →
            </button>
          } @else {
            <div class="all-costs-ok">✓ {{ t('finance.aiAnalysis.allCostsComplete') }}</div>
          }
        </div>
      </div>
    </ng-container>
  `,
  styles: [`
    .hero-grid {
      display: grid;
      grid-template-columns: repeat(12, minmax(0, 1fr));
      gap: 16px;
    }
    .hero-card {
      background: rgba(17, 24, 39, 0.78);
      border: 1px solid rgba(255, 255, 255, 0.08);
      border-radius: 16px;
      padding: 18px 20px;
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      gap: 12px;
      min-width: 0;
    }
    .score-card {
      grid-column: span 5;
      flex-direction: row;
      align-items: center;
      gap: 18px;
    }
    .breakeven-card { grid-column: span 4; }
    .ops-card { grid-column: span 3; }

    .ring-wrap {
      position: relative;
      width: 92px;
      height: 92px;
      flex-shrink: 0;
    }
    .ring-svg { width: 100%; height: 100%; transform: rotate(-90deg); }
    .ring-track { fill: none; stroke: rgba(148, 163, 184, 0.16); stroke-width: 9; }
    .ring-progress {
      fill: none;
      stroke-width: 9;
      stroke-linecap: round;
      transition: stroke-dashoffset 0.55s ease, stroke 0.3s ease;
    }
    .ring-center {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
    }
    .score-num { font-size: 1.55rem; font-weight: 800; color: #fff; line-height: 1; }
    .score-grade { font-size: 0.78rem; font-weight: 800; margin-top: 2px; }

    .score-info { min-width: 0; display: flex; flex-direction: column; gap: 4px; }
    .eyebrow {
      font-size: 0.7rem;
      font-weight: 700;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      color: #94a3b8;
    }
    .score-headline { font-size: 0.96rem; font-weight: 700; color: #f8fafc; margin: 0; }
    .score-desc { font-size: 0.78rem; color: #94a3b8; margin: 0; line-height: 1.45; }

    .card-top-row { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .status-pill {
      font-size: 0.7rem;
      font-weight: 700;
      padding: 3px 9px;
      border-radius: 999px;
    }
    .status-pill.reached { background: rgba(16, 185, 129, 0.16); color: #34d399; border: 1px solid rgba(16, 185, 129, 0.35); }
    .status-pill.pending { background: rgba(245, 158, 11, 0.16); color: #fbbf24; border: 1px solid rgba(245, 158, 11, 0.35); }

    .be-metrics { display: flex; flex-direction: column; gap: 8px; }
    .be-row { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; flex-wrap: wrap; }
    .be-orders { font-size: 0.95rem; color: #f8fafc; }
    .be-rev { font-size: 0.76rem; color: #94a3b8; font-family: ui-monospace, SFMono-Regular, monospace; }
    .progress-track {
      height: 10px;
      border-radius: 999px;
      background: rgba(15, 23, 42, 0.9);
      border: 1px solid rgba(255, 255, 255, 0.08);
      overflow: hidden;
    }
    .progress-fill { height: 100%; border-radius: 999px; transition: width 0.5s ease; }
    .progress-fill.fill-success { background: linear-gradient(90deg, #10b981, #34d399); }
    .progress-fill.fill-warn { background: linear-gradient(90deg, #f59e0b, #fbbf24); }
    .hero-footnote { font-size: 0.76rem; color: #94a3b8; margin: 0; line-height: 1.4; }

    .ops-boxes { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
    .ops-box {
      background: rgba(15, 23, 42, 0.75);
      border: 1px solid rgba(255, 255, 255, 0.06);
      border-radius: 10px;
      padding: 10px 12px;
      display: flex;
      flex-direction: column;
      gap: 3px;
    }
    .ops-lbl { font-size: 0.72rem; color: #94a3b8; }
    .ops-val { font-size: 0.95rem; color: #f8fafc; font-family: ui-monospace, SFMono-Regular, monospace; }

    .missing-cost-btn {
      background: rgba(245, 158, 11, 0.14);
      border: 1px solid rgba(245, 158, 11, 0.35);
      color: #fbbf24;
      border-radius: 8px;
      padding: 7px 10px;
      font-size: 0.75rem;
      font-weight: 700;
      cursor: pointer;
      text-align: left;
      transition: background 0.15s ease;
    }
    .missing-cost-btn:hover { background: rgba(245, 158, 11, 0.24); }
    .all-costs-ok {
      font-size: 0.76rem;
      font-weight: 600;
      color: #34d399;
      background: rgba(16, 185, 129, 0.1);
      border: 1px solid rgba(16, 185, 129, 0.25);
      border-radius: 8px;
      padding: 7px 10px;
    }

    @media (max-width: 1120px) {
      .score-card { grid-column: span 12; }
      .breakeven-card { grid-column: span 6; }
      .ops-card { grid-column: span 6; }
    }
    @media (max-width: 720px) {
      .breakeven-card, .ops-card { grid-column: span 12; }
      .score-card { flex-direction: column; align-items: flex-start; }
    }
  `]
})
export class CfoHealthHeroComponent {
  readonly healthScore = input<number>(0);
  readonly healthGrade = input<string>('-');
  readonly netMarginPct = input<number>(0);
  readonly feePct = input<number>(0);
  readonly roasScore = input<number>(0);
  readonly currentOrders = input<number>(0);
  readonly breakEvenOrders = input<number>(0);
  readonly breakEvenRevenueUsd = input<number>(0);
  readonly estimatedFilamentKg = input<number>(0);
  readonly estimatedShippingBoxes = input<number>(0);
  readonly missingCostOrderCount = input<number>(0);
  readonly isTry = input<boolean>(true);
  readonly exchangeRate = input<number>(49.5);

  readonly openMissingCosts = output<void>();

  readonly circumference = 2 * Math.PI * 42;

  readonly dashOffset = computed(() => {
    const pct = Math.max(0, Math.min(100, this.healthScore()));
    return this.circumference * (1 - pct / 100);
  });

  readonly scoreColor = computed(() => {
    const s = this.healthScore();
    if (s >= 80) return '#34d399';
    if (s >= 60) return '#38bdf8';
    if (s >= 40) return '#fbbf24';
    return '#f87171';
  });

  readonly healthStatusKey = computed(() => {
    const s = this.healthScore();
    if (s >= 80) return 'finance.aiAnalysis.healthStatusStrong';
    if (s >= 60) return 'finance.aiAnalysis.healthStatusBalanced';
    if (s >= 40) return 'finance.aiAnalysis.healthStatusWatch';
    return 'finance.aiAnalysis.healthStatusCritical';
  });

  readonly breakEvenReached = computed(() => {
    const target = this.breakEvenOrders();
    return target > 0 && this.currentOrders() >= target;
  });

  readonly remainingOrders = computed(() => Math.max(0, this.breakEvenOrders() - this.currentOrders()));

  readonly breakEvenProgressPct = computed(() => {
    const target = this.breakEvenOrders();
    if (target <= 0) return 0;
    return Math.min(100, Math.round((this.currentOrders() / target) * 100));
  });

  formatMoney(usd: number): string {
    if (this.isTry()) {
      return '₺' + (usd * this.exchangeRate()).toLocaleString('tr-TR', { maximumFractionDigits: 0 });
    }
    return '$' + usd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }
}
