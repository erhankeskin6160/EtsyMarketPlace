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
              <span class="score-grade" [style.color]="scoreColor()">{{ shortGrade() }}</span>
            </div>
          </div>
          <div class="score-info">
            <div class="score-meta-row">
              <span class="eyebrow">{{ t('finance.aiAnalysis.healthScoreLabel') }}</span>
              @if (gradeDetail()) {
                <span class="grade-chip" [style.color]="scoreColor()">{{ gradeDetail() }}</span>
              }
            </div>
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
              <span>⚠️ {{ t('finance.aiAnalysis.missingCostsAlert', { count: missingCostOrderCount() }) }}</span>
              <span class="arrow">→</span>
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
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 16px 18px;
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
      gap: 16px;
    }
    .breakeven-card { grid-column: span 4; }
    .ops-card { grid-column: span 3; }

    .ring-wrap {
      position: relative;
      width: 88px;
      height: 88px;
      flex-shrink: 0;
    }
    .ring-svg { width: 100%; height: 100%; transform: rotate(-90deg); }
    .ring-track { fill: none; stroke: rgba(148, 163, 184, 0.16); stroke-width: 8; }
    .ring-progress {
      fill: none;
      stroke-width: 8;
      stroke-linecap: round;
      transition: stroke-dashoffset 200ms ease-out;
    }
    .ring-center {
      position: absolute;
      inset: 0;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      padding: 10px;
      text-align: center;
    }
    .score-num {
      font-size: 1.45rem;
      font-weight: 800;
      color: var(--text-primary);
      line-height: 1;
      font-variant-numeric: tabular-nums;
    }
    .score-grade {
      font-size: 0.75rem;
      font-weight: 800;
      margin-top: 3px;
      line-height: 1;
      white-space: nowrap;
    }

    .score-info { min-width: 0; display: flex; flex-direction: column; gap: 4px; }
    .score-meta-row { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; }
    .eyebrow {
      font-size: 0.75rem;
      font-weight: 700;
      text-transform: uppercase;
      color: var(--text-muted);
    }
    .grade-chip {
      font-size: 0.75rem;
      font-weight: 700;
      padding: 1px 7px;
      border-radius: 6px;
      background: var(--bg-surface-subtle);
      white-space: nowrap;
    }
    .score-headline { font-size: 0.96rem; font-weight: 700; color: var(--text-primary); margin: 0; text-wrap: balance; }
    .score-desc { font-size: 0.8rem; color: var(--text-muted); margin: 0; line-height: 1.45; text-wrap: pretty; }

    .card-top-row { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .status-pill {
      font-size: 0.75rem;
      font-weight: 700;
      padding: 2px 8px;
      border-radius: 6px;
      white-space: nowrap;
    }
    .status-pill.reached { background: rgba(16, 185, 129, 0.16); color: var(--status-success); border: 1px solid rgba(16, 185, 129, 0.35); }
    .status-pill.pending { background: rgba(245, 158, 11, 0.16); color: var(--status-warning); border: 1px solid rgba(245, 158, 11, 0.35); }

    .be-metrics { display: flex; flex-direction: column; gap: 8px; }
    .be-row { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; flex-wrap: wrap; }
    .be-orders { font-size: 0.95rem; color: var(--text-primary); font-variant-numeric: tabular-nums; }
    .be-rev { font-size: 0.78rem; color: var(--text-muted); font-variant-numeric: tabular-nums; }
    .progress-track {
      height: 8px;
      border-radius: 999px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      overflow: hidden;
    }
    .progress-fill { height: 100%; border-radius: 999px; }
    .progress-fill.fill-success { background: #10b981; }
    .progress-fill.fill-warn { background: #f59e0b; }
    .hero-footnote { font-size: 0.78rem; color: var(--text-muted); margin: 0; line-height: 1.45; text-wrap: pretty; }

    .ops-boxes { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
    .ops-box {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 10px 12px;
      display: flex;
      flex-direction: column;
      gap: 3px;
    }
    .ops-lbl { font-size: 0.75rem; color: var(--text-muted); }
    .ops-val { font-size: 0.96rem; color: var(--text-primary); font-variant-numeric: tabular-nums; }

    .missing-cost-btn {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      background: rgba(245, 158, 11, 0.14);
      border: 1px solid rgba(245, 158, 11, 0.35);
      color: var(--status-warning);
      border-radius: 8px;
      padding: 8px 10px;
      font-size: 0.76rem;
      font-weight: 700;
      cursor: pointer;
      text-align: left;
      transition: opacity 150ms ease-out;
    }
    .missing-cost-btn:hover { opacity: 0.9; }
    .missing-cost-btn .arrow { flex-shrink: 0; }
    .all-costs-ok {
      font-size: 0.76rem;
      font-weight: 600;
      color: var(--status-success);
      background: rgba(16, 185, 129, 0.1);
      border: 1px solid rgba(16, 185, 129, 0.25);
      border-radius: 8px;
      padding: 8px 10px;
    }

    @media (prefers-reduced-motion: reduce) {
      .ring-progress { transition: none; }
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

  readonly shortGrade = computed(() => {
    const raw = (this.healthGrade() || '-').trim();
    const token = raw.split(/\s+/)[0];
    return token.length <= 3 ? token : raw.slice(0, 2);
  });

  readonly gradeDetail = computed(() => {
    const raw = (this.healthGrade() || '').trim();
    const match = raw.match(/\(([^)]+)\)/);
    return match ? match[1] : '';
  });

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
