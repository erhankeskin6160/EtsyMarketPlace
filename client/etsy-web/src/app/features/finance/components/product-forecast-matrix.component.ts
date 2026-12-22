import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslocoDirective } from '@jsverse/transloco';
import { AiProductForecastItemDto } from '../../../core/models/accounting.models';

@Component({
  selector: 'app-product-forecast-matrix',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <div class="panel-card">
        <div class="panel-head">
          <div>
            <h3 class="panel-title">📦 {{ t('finance.aiAnalysis.productMatrixTitle') }}</h3>
            <p class="panel-sub">{{ t('finance.aiAnalysis.productMatrixSub') }}</p>
          </div>
          <span class="count-pill">{{ products().length }} {{ t('finance.aiAnalysis.productsUnit') }}</span>
        </div>

        <div class="table-responsive">
          <table class="data-table">
            <thead>
              <tr>
                <th>{{ t('finance.aiAnalysis.colProduct') }}</th>
                <th>{{ t('finance.aiAnalysis.colStrategy') }}</th>
                <th>{{ t('finance.aiAnalysis.colIntentScore') }}</th>
                <th>{{ t('finance.aiAnalysis.colSafeCoupon') }}</th>
                <th>{{ t('finance.aiAnalysis.colProjOrders') }}</th>
                <th class="text-right">{{ t('finance.aiAnalysis.colProjProfit') }}</th>
              </tr>
            </thead>
            <tbody>
              @for (item of products(); track item.productTitle) {
                <tr>
                  <td class="product-cell">
                    <strong class="product-name">{{ item.productTitle }}</strong>
                    <p class="product-rec">{{ item.aiRecommendation }}</p>
                    @if (item.upsellBundleSuggestion) {
                      <span class="bundle-hint">🎁 {{ item.upsellBundleSuggestion }}</span>
                    }
                  </td>
                  <td>
                    <span class="strategy-pill">{{ item.aiStrategyTag }}</span>
                  </td>
                  <td>
                    <div class="intent-wrap">
                      <span class="mono">{{ item.intentScore ?? 0 }}/100</span>
                      <div class="intent-track">
                        <div class="intent-fill" [style.width.%]="item.intentScore ?? 0"></div>
                      </div>
                    </div>
                  </td>
                  <td class="mono">
                    <span class="text-green">≤ %{{ item.maxSafeCouponWithOffsiteAdsPct ?? item.maxSafeCouponPct ?? 10 }}</span>
                  </td>
                  <td class="mono">
                    {{ item.projectedNext30dOrders }} {{ t('finance.aiAnalysis.ordersShort') }}
                  </td>
                  <td class="mono text-right" [class.text-green]="item.projectedNext30dProfitUsd >= 0" [class.text-red]="item.projectedNext30dProfitUsd < 0">
                    <strong>{{ formatMoney(item.projectedNext30dProfitUsd) }}</strong>
                    <div class="margin-sub">%{{ item.currentMarginPct }}</div>
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="6" class="empty-cell">{{ t('finance.aiAnalysis.productMatrixEmpty') }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    </ng-container>
  `,
  styles: [`
    .panel-card {
      background: rgba(17, 24, 39, 0.76);
      border: 1px solid rgba(255, 255, 255, 0.08);
      border-radius: 16px;
      padding: 18px 20px;
    }
    .panel-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 10px; margin-bottom: 12px; }
    .panel-title { font-size: 1rem; font-weight: 700; color: #fff; margin: 0; }
    .panel-sub { font-size: 0.76rem; color: #94a3b8; margin: 3px 0 0 0; }
    .count-pill {
      font-size: 0.72rem;
      font-weight: 700;
      padding: 3px 10px;
      border-radius: 999px;
      background: rgba(139, 92, 246, 0.18);
      color: #c4b5fd;
      white-space: nowrap;
    }
    .table-responsive { overflow-x: auto; }
    .data-table { width: 100%; border-collapse: collapse; font-size: 0.8rem; text-align: left; }
    .data-table th {
      padding: 10px 12px;
      color: #94a3b8;
      font-weight: 600;
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      white-space: nowrap;
    }
    .data-table td {
      padding: 12px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.04);
      color: #cbd5e1;
      vertical-align: top;
    }
    .product-cell { min-width: 260px; max-width: 420px; }
    .product-name { color: #f8fafc; font-size: 0.84rem; display: block; }
    .product-rec { font-size: 0.74rem; color: #94a3b8; margin: 4px 0 0 0; line-height: 1.4; }
    .bundle-hint { display: inline-block; margin-top: 5px; font-size: 0.7rem; color: #38bdf8; }
    .strategy-pill {
      display: inline-block;
      font-size: 0.72rem;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 6px;
      background: rgba(56, 189, 248, 0.14);
      color: #38bdf8;
      white-space: nowrap;
    }
    .intent-wrap { display: flex; flex-direction: column; gap: 4px; min-width: 84px; }
    .intent-track { height: 6px; border-radius: 999px; background: rgba(15, 23, 42, 0.9); overflow: hidden; }
    .intent-fill { height: 100%; background: linear-gradient(90deg, #8b5cf6, #34d399); border-radius: 999px; }
    .mono { font-family: ui-monospace, SFMono-Regular, monospace; white-space: nowrap; }
    .text-right { text-align: right; }
    .text-green { color: #34d399; }
    .text-red { color: #f87171; }
    .margin-sub { font-size: 0.7rem; color: #94a3b8; font-weight: 500; margin-top: 2px; }
    .empty-cell { text-align: center; color: #94a3b8; padding: 22px !important; }
  `]
})
export class ProductForecastMatrixComponent {
  readonly products = input<AiProductForecastItemDto[]>([]);
  readonly isTry = input<boolean>(true);
  readonly exchangeRate = input<number>(49.5);

  formatMoney(usd: number): string {
    if (this.isTry()) {
      return '₺' + (usd * this.exchangeRate()).toLocaleString('tr-TR', { maximumFractionDigits: 0 });
    }
    return '$' + usd.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  }
}
