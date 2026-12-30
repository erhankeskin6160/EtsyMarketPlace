import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslocoDirective } from '@jsverse/transloco';
import { AiCroElasticitySummaryDto, AiTrafficFunnelSnapshotDto } from '../../../core/models/accounting.models';

@Component({
  selector: 'app-cro-funnel-guardrail',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <div class="cro-stack">
        <div class="cro-top-grid">
          <!-- 5-STAGE CONVERSION FUNNEL -->
          <div class="panel-card">
            <div class="panel-head">
              <div>
                <h3 class="panel-title">🎯 {{ t('finance.aiAnalysis.funnelTitle') }}</h3>
                <p class="panel-sub">{{ t('finance.aiAnalysis.funnelSub') }}</p>
              </div>
              @if (funnel(); as f) {
                <span class="bottleneck-badge">{{ f.funnelBottleneckStage }}</span>
              }
            </div>

            @if (funnel(); as f) {
              <div class="funnel-bars">
                @for (step of funnelSteps(); track step.key) {
                  <div class="funnel-row">
                    <div class="funnel-labels">
                      <span>{{ t(step.labelKey) }}</span>
                      <strong class="mono">{{ step.count | number }} <span class="rate-muted">({{ step.rateText }})</span></strong>
                    </div>
                    <div class="bar-track">
                      <div class="bar-fill" [style.width.%]="step.widthPct" [style.background]="step.color"></div>
                    </div>
                  </div>
                }
              </div>

              <div class="ai-diagnosis-box">
                <strong>💡 {{ t('finance.aiAnalysis.funnelAiDiagnosisLabel') }}:</strong>
                <span>{{ f.funnelAiDiagnosis }}</span>
              </div>
            } @else {
              <div class="empty-msg">{{ t('finance.aiAnalysis.funnelEmpty') }}</div>
            }
          </div>

          <!-- OFFSITE ADS COUPON GUARDRAIL -->
          <div class="panel-card">
            <div class="panel-head">
              <div>
                <h3 class="panel-title">🛡️ {{ t('finance.aiAnalysis.guardrailTitle') }}</h3>
                <p class="panel-sub">{{ t('finance.aiAnalysis.guardrailSub') }}</p>
              </div>
              @if (cro()?.couponGuardrail; as g) {
                <span class="risk-pill" [class.safe]="g.riskCode === 'SAFE'" [class.warn]="g.riskCode !== 'SAFE'">
                  {{ g.riskBadge }}
                </span>
              }
            </div>

            @if (cro()?.couponGuardrail; as g) {
              <div class="guardrail-metrics">
                <div class="g-tile">
                  <span class="g-lbl">{{ t('finance.aiAnalysis.maxSafeStdCoupon') }}</span>
                  <strong class="g-val text-green">%{{ g.maxSafeCouponStandardPct | number:'1.0-1' }}</strong>
                </div>
                <div class="g-tile warn-tile">
                  <span class="g-lbl">{{ t('finance.aiAnalysis.maxSafeOffsiteCoupon') }}</span>
                  <strong class="g-val text-orange">%{{ g.maxSafeCouponWithOffsiteAdsPct | number:'1.0-1' }}</strong>
                </div>
                <div class="g-tile">
                  <span class="g-lbl">{{ t('finance.aiAnalysis.breakEvenOffsiteCoupon') }}</span>
                  <strong class="g-val text-blue">%{{ g.breakEvenCouponWithOffsiteAdsPct | number:'1.0-1' }}</strong>
                </div>
              </div>

              <p class="guardrail-note">{{ g.guardrailDiagnosis }}</p>

              @if (cro()?.offerLadderTiers?.length) {
                <div class="ladder-section">
                  <h4 class="sub-heading">{{ t('finance.aiAnalysis.offerLadderTitle') }}</h4>
                  <div class="ladder-list">
                    @for (tier of cro()!.offerLadderTiers; track tier.tierOrder) {
                      <div class="ladder-row">
                        <div>
                          <strong>{{ tier.tierOrder }}. {{ tier.tierName }}</strong>
                          <span class="ladder-meta">{{ tier.targetSegment }} · {{ tier.triggerTiming }}</span>
                        </div>
                        <div class="ladder-right">
                          <span class="coupon-code">{{ tier.couponCode }}</span>
                          <span class="discount-tag">{{ tier.discountSpec }}</span>
                        </div>
                      </div>
                    }
                  </div>
                </div>
              }
            } @else {
              <div class="empty-msg">{{ t('finance.aiAnalysis.guardrailEmpty') }}</div>
            }
          </div>
        </div>

        <!-- PRICE ELASTICITY SCENARIOS -->
        @if (cro()?.elasticityScenarios?.length) {
          <div class="panel-card">
            <h3 class="panel-title">⚖️ {{ t('finance.aiAnalysis.elasticityTitle') }}</h3>
            <div class="table-responsive">
              <table class="data-table">
                <thead>
                  <tr>
                    <th>{{ t('finance.aiAnalysis.colScenario') }}</th>
                    <th>{{ t('finance.aiAnalysis.colListPrice') }}</th>
                    <th>{{ t('finance.aiAnalysis.colCoupon') }}</th>
                    <th>{{ t('finance.aiAnalysis.colEstCr') }}</th>
                    <th>{{ t('finance.aiAnalysis.colUnitProfit') }}</th>
                    <th>{{ t('finance.aiAnalysis.colMonthlyProfit') }}</th>
                  </tr>
                </thead>
                <tbody>
                  @for (sc of cro()!.elasticityScenarios; track sc.scenarioCode) {
                    <tr [class.recommended-row]="sc.isRecommended">
                      <td>
                        <strong>{{ sc.scenarioTitle }}</strong>
                        @if (sc.isRecommended) {
                          <span class="rec-tag">{{ t('finance.aiAnalysis.recommendedBadge') }}</span>
                        }
                        <div class="note-sub">{{ sc.strategyNote }}</div>
                      </td>
                      <td class="mono">{{ formatMoney(sc.itemListPriceUsd) }}</td>
                      <td class="mono">%{{ sc.couponDiscountPct }}</td>
                      <td class="mono">%{{ sc.estimatedConversionRatePct | number:'1.1-2' }}</td>
                      <td class="mono text-green">{{ formatMoney(sc.unitNetProfitUsd) }}</td>
                      <td class="mono text-green"><strong>{{ formatMoney(sc.expectedMonthlyNetProfitUsd) }}</strong></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
        }
      </div>
    </ng-container>
  `,
  styles: [`
    .cro-stack { display: flex; flex-direction: column; gap: 18px; }
    .cro-top-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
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

    .bottleneck-badge, .risk-pill {
      font-size: 0.7rem;
      font-weight: 700;
      padding: 3px 9px;
      border-radius: 999px;
      white-space: nowrap;
    }
    .bottleneck-badge { background: rgba(245, 158, 11, 0.16); color: var(--status-warning); border: 1px solid rgba(245, 158, 11, 0.35); }
    .risk-pill.safe { background: rgba(16, 185, 129, 0.16); color: var(--status-success); border: 1px solid rgba(16, 185, 129, 0.35); }
    .risk-pill.warn { background: rgba(245, 158, 11, 0.16); color: var(--status-warning); border: 1px solid rgba(245, 158, 11, 0.35); }

    .funnel-bars { display: flex; flex-direction: column; gap: 11px; }
    .funnel-labels { display: flex; justify-content: space-between; font-size: 0.78rem; color: var(--text-secondary); margin-bottom: 4px; }
    .rate-muted { color: var(--text-muted); font-weight: 500; }
    .bar-track { height: 10px; border-radius: 6px; background: var(--bg-surface); overflow: hidden; }
    .bar-fill { height: 100%; border-radius: 6px; transition: width 0.5s ease; }

    .ai-diagnosis-box {
      margin-top: 14px;
      background: var(--bg-surface);
      border: 1px solid rgba(139, 92, 246, 0.25);
      border-radius: 10px;
      padding: 10px 12px;
      font-size: 0.78rem;
      color: var(--text-secondary);
      line-height: 1.45;
      display: flex;
      flex-direction: column;
      gap: 4px;
    }

    .guardrail-metrics { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; margin-bottom: 12px; }
    .g-tile {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 10px 12px;
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .g-tile.warn-tile { border-color: rgba(245, 158, 11, 0.35); background: rgba(245, 158, 11, 0.08); }
    .g-lbl { font-size: 0.7rem; color: var(--text-muted); }
    .g-val { font-size: 1.2rem; font-weight: 800; font-family: ui-monospace, SFMono-Regular, monospace; }
    .guardrail-note { font-size: 0.77rem; color: var(--text-muted); line-height: 1.45; margin: 0 0 12px 0; }

    .sub-heading { font-size: 0.8rem; font-weight: 700; color: var(--text-primary); margin: 0 0 8px 0; }
    .ladder-list { display: flex; flex-direction: column; gap: 8px; }
    .ladder-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 10px;
      padding: 8px 10px;
      border-radius: 9px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      font-size: 0.76rem;
    }
    .ladder-meta { display: block; font-size: 0.7rem; color: var(--text-muted); margin-top: 2px; }
    .ladder-right { display: flex; align-items: center; gap: 6px; shrink: 0; }
    .coupon-code {
      font-family: ui-monospace, SFMono-Regular, monospace;
      font-size: 0.72rem;
      padding: 2px 7px;
      border-radius: 4px;
      background: rgba(139, 92, 246, 0.2);
      color: #c4b5fd;
      font-weight: 700;
    }
    .discount-tag { font-weight: 700; color: var(--status-success); white-space: nowrap; }

    .table-responsive { overflow-x: auto; margin-top: 12px; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 0.8rem; text-align: left; }
    .data-table th {
      padding: 10px 12px;
      color: var(--text-muted);
      font-weight: 600;
      border-bottom: 1px solid var(--border-subtle);
    }
    .data-table td {
      padding: 10px 12px;
      border-bottom: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      vertical-align: top;
    }
    .recommended-row { background: rgba(16, 185, 129, 0.06); }
    .rec-tag {
      margin-left: 6px;
      font-size: 0.68rem;
      padding: 2px 7px;
      border-radius: 999px;
      background: rgba(16, 185, 129, 0.2);
      color: var(--status-success);
      font-weight: 700;
    }
    .note-sub { font-size: 0.72rem; color: var(--text-muted); margin-top: 3px; }
    .mono { font-variant-numeric: tabular-nums; }
    .text-green { color: var(--status-success); }
    .text-blue { color: #38bdf8; }
    .text-orange { color: var(--accent-brand); }
    .empty-msg { font-size: 0.8rem; color: var(--text-muted); padding: 14px 0; }

    @media (max-width: 1024px) {
      .cro-top-grid { grid-template-columns: 1fr; }
      .guardrail-metrics { grid-template-columns: 1fr; }
    }
  `]
})
export class CroFunnelGuardrailComponent {
  readonly funnel = input<AiTrafficFunnelSnapshotDto | null | undefined>(null);
  readonly cro = input<AiCroElasticitySummaryDto | null | undefined>(null);
  readonly isTry = input<boolean>(true);
  readonly exchangeRate = input<number>(49.5);

  readonly funnelSteps = computed(() => {
    const f = this.funnel();
    if (!f) return [];
    const maxViews = Math.max(1, f.totalViews);
    return [
      {
        key: 'views',
        labelKey: 'finance.aiAnalysis.funnelViews',
        count: f.totalViews,
        rateText: '100%',
        widthPct: 100,
        color: '#38bdf8'
      },
      {
        key: 'visits',
        labelKey: 'finance.aiAnalysis.funnelVisits',
        count: f.estimatedUniqueVisits,
        rateText: `%${f.viewToVisitRatePct}`,
        widthPct: Math.max(14, Math.min(100, (f.estimatedUniqueVisits / maxViews) * 100)),
        color: '#818cf8'
      },
      {
        key: 'favorites',
        labelKey: 'finance.aiAnalysis.funnelFavorites',
        count: f.totalFavorites,
        rateText: `%${f.favoriteToViewRatePct}`,
        widthPct: Math.max(12, Math.min(100, (f.totalFavorites / maxViews) * 100 * 3)),
        color: '#c084fc'
      },
      {
        key: 'carts',
        labelKey: 'finance.aiAnalysis.funnelCarts',
        count: f.estimatedAddToCarts,
        rateText: `%${f.addToCartRatePct}`,
        widthPct: Math.max(10, Math.min(100, (f.estimatedAddToCarts / maxViews) * 100 * 4)),
        color: '#f59e0b'
      },
      {
        key: 'orders',
        labelKey: 'finance.aiAnalysis.funnelOrders',
        count: f.realizedOrders,
        rateText: `CR %${f.overallConversionRatePct}`,
        widthPct: Math.max(8, Math.min(100, (f.realizedOrders / maxViews) * 100 * 6)),
        color: '#34d399'
      }
    ];
  });

  formatMoney(usd: number): string {
    if (this.isTry()) {
      return '₺' + (usd * this.exchangeRate()).toLocaleString('tr-TR', { maximumFractionDigits: 0 });
    }
    return '$' + usd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }
}
