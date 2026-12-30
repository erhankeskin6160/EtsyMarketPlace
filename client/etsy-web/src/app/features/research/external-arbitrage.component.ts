import { scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';

interface ArbitrageItem {
  id: string;
  title: string;
  sourceMarket: 'AliExpress' | 'Amazon' | 'Walmart';
  sourcePrice: number;
  sourceShippingDays: string;
  etsyAvgPrice: number;
  estimatedMargin: number;
  netProfitUsd: number;
  imageUrl: string;
  category: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-external-arbitrage',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('research')],
  template: `
    <ng-container *transloco="let t">
    <div class="arb-container">
      <!-- HEADER -->
      <div class="page-header">
        <div class="header-left">
          <div class="icon-box">🌐</div>
          <div>
            <h1 class="page-title">{{ t('research.externalArbitrage.header.title') }}</h1>
            <p class="page-subtitle">{{ t('research.externalArbitrage.header.subtitle') }}</p>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-scan" (click)="scanMarkets()">
            {{ t('research.externalArbitrage.header.scanBtn') }}
          </button>
        </div>
      </div>

      <!-- KPI METRICS STRIP -->
      <div class="kpi-grid">
        <div class="kpi-card">
          <span class="kpi-label">{{ t('research.externalArbitrage.kpi.listedProducts') }}</span>
          <span class="kpi-val text-blue">{{ t('research.externalArbitrage.kpi.productsCount', { count: items.length }) }}</span>
          <span class="kpi-sub">{{ t('research.externalArbitrage.kpi.sourcesSub') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('research.externalArbitrage.kpi.highMargin') }}</span>
          <span class="kpi-val text-green">{{ t('research.externalArbitrage.kpi.productsCount', { count: highMarginCount }) }}</span>
          <span class="kpi-sub">{{ t('research.externalArbitrage.kpi.highMarginSub') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('research.externalArbitrage.kpi.avgProfit') }}</span>
          <span class="kpi-val text-purple">{{ items.length ? ('+$' + (avgNetProfit | number:'1.2-2')) : '—' }}</span>
          <span class="kpi-sub">{{ t('research.externalArbitrage.kpi.perProductSub') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('research.externalArbitrage.kpi.avgShipping') }}</span>
          <span class="kpi-val text-orange">—</span>
          <span class="kpi-sub">{{ t('research.externalArbitrage.kpi.shippingSub') }}</span>
        </div>
      </div>

      <!-- TOAST NOTIFICATION -->
      <div *ngIf="toastMessage" class="toast-box">
        {{ toastMessage }}
      </div>

      <!-- ITEMS GRID -->
      <div class="items-section">
        <div class="section-top">
          <h2 class="section-title">{{ t('research.externalArbitrage.section.title', { count: items.length }) }}</h2>
          <div class="filter-pills">
            <button [class.active]="marketFilter === 'ALL'" (click)="marketFilter = 'ALL'">{{ t('research.externalArbitrage.section.filterAll') }}</button>
            <button [class.active]="marketFilter === 'AliExpress'" (click)="marketFilter = 'AliExpress'">AliExpress</button>
            <button [class.active]="marketFilter === 'Amazon'" (click)="marketFilter = 'Amazon'">Amazon</button>
          </div>
        </div>

        <div class="items-grid">
          <div *ngIf="filteredItems.length === 0" class="empty-hint">
            {{ items.length === 0
              ? t('research.externalArbitrage.section.emptyNoData')
              : t('research.externalArbitrage.section.emptyFiltered') }}
          </div>
          <div *ngFor="let item of filteredItems" class="item-card glass-card">
            <div class="item-img-wrap">
              <img [src]="item.imageUrl" [alt]="t('research.externalArbitrage.section.productAlt')" class="item-img" />
              <span class="source-badge" [ngClass]="item.sourceMarket.toLowerCase()">{{ item.sourceMarket }}</span>
            </div>

            <div class="item-details">
              <span class="cat-pill">{{ item.category }}</span>
              <h3 class="item-title">{{ item.title }}</h3>

              <!-- PRICE MATRIX -->
              <div class="price-matrix">
                <div class="price-col">
                  <span class="price-label">{{ t('research.externalArbitrage.section.sourcePrice') }}</span>
                  <span class="price-val">\${{ item.sourcePrice | number:'1.2-2' }}</span>
                  <span class="price-sub">{{ t('research.externalArbitrage.section.shipping', { days: item.sourceShippingDays }) }}</span>
                </div>
                <div class="arrow-col">➔</div>
                <div class="price-col">
                  <span class="price-label">{{ t('research.externalArbitrage.section.etsyPrice') }}</span>
                  <span class="price-val text-green">\${{ item.etsyAvgPrice | number:'1.2-2' }}</span>
                  <span class="price-sub">{{ t('research.externalArbitrage.section.netProfit') }} <b>+\${{ item.netProfitUsd }}</b></span>
                </div>
              </div>

              <!-- MARGIN BAR -->
              <div class="margin-row">
                <span>{{ t('research.externalArbitrage.section.marginLabel') }} <b class="text-green">+%{{ item.estimatedMargin }}</b></span>
                <button class="btn-import-listing" (click)="importToCreator(item)">
                  {{ t('research.externalArbitrage.section.createDraftBtn') }}
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .arb-container {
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
      background: rgba(56, 189, 248, 0.15);
      border: 1px solid rgba(56, 189, 248, 0.3);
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
    .btn-scan {
      background: linear-gradient(135deg, #0284c7, #0369a1);
      color: #fff;
      border: none;
      padding: 10px 20px;
      border-radius: 8px;
      font-weight: 700;
      cursor: pointer;
      box-shadow: 0 4px 14px rgba(2, 132, 199, 0.35);
      transition: all 0.2s;
    }
    .btn-scan:hover { filter: brightness(1.1); transform: translateY(-1px); }

    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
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
    .kpi-label { font-size: 0.72rem; color: var(--text-muted); font-weight: 600; }
    .kpi-val { font-size: 1.6rem; font-weight: 800; margin: 4px 0; }
    .kpi-sub { font-size: 0.72rem; color: var(--text-muted); }
    .text-blue { color: #38bdf8; }
    .text-green { color: var(--status-success); }
    .text-purple { color: #c084fc; }
    .text-orange { color: var(--accent-brand); }

    .toast-box {
      padding: 12px 18px;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
    }

    .items-section { display: flex; flex-direction: column; gap: 16px; }
    .empty-hint {
      grid-column: 1 / -1;
      padding: 18px;
      font-size: 0.85rem;
      color: var(--text-muted);
      background: var(--bg-surface);
      border: 1px dashed var(--border-subtle);
      border-radius: 12px;
      line-height: 1.6;
    }
    .section-top { display: flex; justify-content: space-between; align-items: center; }
    .section-title { font-size: 1.15rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .filter-pills {
      display: flex;
      gap: 6px;
      background: var(--bg-surface);
      padding: 4px;
      border-radius: 8px;
    }
    .filter-pills button {
      background: transparent;
      border: none;
      color: var(--text-muted);
      padding: 4px 12px;
      border-radius: 6px;
      font-size: 0.78rem;
      cursor: pointer;
      font-weight: 600;
    }
    .filter-pills button.active {
      background: #0284c7;
      color: #fff;
    }

    .items-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 280px), 1fr));
      gap: 20px;
    }
    .item-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      overflow: hidden;
      display: flex;
      flex-direction: column;
    }
    .item-img-wrap {
      position: relative;
      height: 180px;
      width: 100%;
      background: var(--bg-surface);
    }
    .item-img {
      width: 100%;
      height: 100%;
      object-fit: cover;
    }
    .source-badge {
      position: absolute;
      top: 10px;
      left: 10px;
      font-size: 0.72rem;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 6px;
    }
    .source-badge.aliexpress { background: #e11d48; color: #fff; }
    .source-badge.amazon { background: #f59e0b; color: #000; }
    .source-badge.walmart { background: #0284c7; color: #fff; }

    .item-details {
      padding: 18px;
      display: flex;
      flex-direction: column;
      gap: 12px;
      flex: 1;
    }
    .cat-pill {
      font-size: 0.72rem;
      color: var(--text-muted);
      text-transform: uppercase;
      font-weight: 600;
    }
    .item-title { font-size: 0.95rem; font-weight: 700; color: var(--text-primary); margin: 0; line-height: 1.4; }

    .price-matrix {
      display: flex;
      justify-content: space-between;
      align-items: center;
      background: var(--bg-surface);
      padding: 12px;
      border-radius: 8px;
      border: 1px solid var(--border-subtle);
    }
    .price-col { display: flex; flex-direction: column; gap: 2px; }
    .price-label { font-size: 0.7rem; color: var(--text-muted); }
    .price-val { font-size: 1.1rem; font-weight: 800; }
    .price-sub { font-size: 0.7rem; color: var(--text-muted); }
    .arrow-col { font-size: 1.1rem; color: var(--text-muted); }

    .margin-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      border-top: 1px solid var(--border-subtle);
      padding-top: 12px;
      font-size: 0.85rem;
    }
    .btn-import-listing {
      background: linear-gradient(135deg, #10b981, #059669);
      color: #fff;
      border: none;
      padding: 8px 14px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      cursor: pointer;
    }
    .btn-import-listing:hover { filter: brightness(1.1); }

    @media (max-width: 767.98px) {
      .radar-header,
      .search-strip {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .arbitrage-grid,
      .cards-grid {
        grid-template-columns: 1fr !important;
      }
    }
  `]
})
export class ExternalArbitrageRadarComponent {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  etsyApi = inject(EtsyApiService);
  router = inject(Router);
  private transloco = inject(TranslocoService);

  marketFilter: 'ALL' | 'AliExpress' | 'Amazon' = 'ALL';
  toastMessage = '';

  items: ArbitrageItem[] = [];

  get filteredItems(): ArbitrageItem[] {
    if (this.marketFilter === 'ALL') return this.items;
    return this.items.filter(i => i.sourceMarket === this.marketFilter);
  }

  get highMarginCount(): number {
    return this.items.filter(i => i.estimatedMargin >= 150).length;
  }

  get avgNetProfit(): number {
    if (this.items.length === 0) return 0;
    return this.items.reduce((acc, i) => acc + i.netProfitUsd, 0) / this.items.length;
  }

  scanMarkets(): void {
    this.toastMessage = this.transloco.translate('research.externalArbitrage.messages.scanUnavailable');
    scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 5000);
  }

  importToCreator(item: ArbitrageItem): void {
    this.router.navigate(['/listings/fast-creator'], {
      queryParams: {
        title: item.title,
        price: item.etsyAvgPrice,
        category: item.category,
        imageUrl: item.imageUrl
      }
    });
  }
}
