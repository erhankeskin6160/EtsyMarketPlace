import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

export interface ListingProductCost {
  listingId: string;
  title: string;
  sku: string;
  salePriceUsd: number;
  materialCostUsd: number;
  packagingCostUsd: number;
  shippingCostUsd: number;
  lastUpdated: string;
}

const STORAGE_KEY = 'etsy_product_costs_v1';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-product-cost-manager',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('finance')],
  template: `
    <ng-container *transloco="let t">
    <div class="cost-mgr-container">
      <!-- HEADER -->
      <div class="cost-header">
        <div class="header-left">
          <div class="icon-box">🏷️</div>
          <div>
            <h1 class="page-title">{{ t('finance.costManager.title') }}</h1>
            <p class="page-subtitle">{{ t('finance.costManager.subtitle') }}</p>
          </div>
        </div>

        <div class="header-actions">
          <button type="button" class="btn-back" (click)="returnToAccounting()">
            {{ t('finance.costManager.backToAccountingBtn') }}
          </button>
          <button type="button" class="btn-sync" [disabled]="isLoading" (click)="syncWithShopListings()">
            <span *ngIf="isLoading">{{ t('finance.costManager.syncingBtn') }}</span>
            <span *ngIf="!isLoading">{{ t('finance.costManager.syncBtn') }}</span>
          </button>
          <button type="button" class="btn-save-all" (click)="saveAll()">
            {{ t('finance.costManager.saveAllBtn') }}
          </button>
        </div>
      </div>

      <!-- KPI METRIC CARDS -->
      <div class="kpi-grid">
        <div class="glass-card kpi-card">
          <span class="kpi-lbl">{{ t('finance.costManager.kpiTotalListings') }}</span>
          <span class="kpi-val">{{ t('finance.costManager.listingsUnit', { count: items.length }) }}</span>
          <span class="kpi-sub">{{ t('finance.costManager.completedListingsSub', { count: completedCount }) }}</span>
        </div>
        <div class="glass-card kpi-card">
          <span class="kpi-lbl">{{ t('finance.costManager.kpiAvgMaterial') }}</span>
          <span class="kpi-val text-amber">&#36;{{ avgMaterialCost.toFixed(2) }}</span>
          <span class="kpi-sub">≈ ₺{{ (avgMaterialCost * usdTryRate).toFixed(2) }}</span>
        </div>
        <div class="glass-card kpi-card">
          <span class="kpi-lbl">{{ t('finance.costManager.kpiAvgMargin') }}</span>
          <span class="kpi-val text-emerald">%{{ avgMargin.toFixed(1) }}</span>
          <span class="kpi-sub">{{ t('finance.costManager.kpiAvgMarginSub') }}</span>
        </div>
        <div class="glass-card kpi-card">
          <span class="kpi-lbl">{{ t('finance.costManager.kpiMissingAlert') }}</span>
          <span class="kpi-val" [class.text-rose]="missingCount > 0" [class.text-emerald]="missingCount === 0">
            {{ t('finance.costManager.listingsUnit', { count: missingCount }) }}
          </span>
          <span class="kpi-sub">{{ missingCount > 0 ? t('finance.costManager.missingAlertWarn') : t('finance.costManager.missingAlertOk') }}</span>
        </div>
      </div>

      <!-- TOOLBAR & SEARCH -->
      <div class="glass-card toolbar-card">
        <div class="search-wrap">
          <span class="search-icon">🔍</span>
          <input 
            type="text" 
            class="std-input" 
            [(ngModel)]="searchQuery" 
            [placeholder]="t('finance.costManager.searchPlaceholder')" />
        </div>

        <div class="filter-wrap">
          <button 
            type="button" 
            class="filter-pill" 
            [class.active]="filterMode === 'all'" 
            (click)="filterMode = 'all'">
            {{ t('finance.costManager.filterAll', { count: items.length }) }}
          </button>
          <button 
            type="button" 
            class="filter-pill" 
            [class.active]="filterMode === 'missing'" 
            (click)="filterMode = 'missing'">
            {{ t('finance.costManager.filterMissing', { count: missingCount }) }}
          </button>
          <button 
            type="button" 
            class="filter-pill" 
            [class.active]="filterMode === 'completed'" 
            (click)="filterMode = 'completed'">
            {{ t('finance.costManager.filterCompleted', { count: completedCount }) }}
          </button>
        </div>
      </div>

      <!-- TABLE CARD -->
      <div class="glass-card table-card">
        <div class="table-wrap">
          <table class="cost-table">
            <thead>
              <tr>
                <th style="width: 32%;">{{ t('finance.costManager.colTitleSku') }}</th>
                <th style="width: 10%;">{{ t('finance.costManager.colSalePrice') }}</th>
                <th style="width: 14%;">{{ t('finance.costManager.colMaterial') }}</th>
                <th style="width: 12%;">{{ t('finance.costManager.colPackaging') }}</th>
                <th style="width: 14%;">{{ t('finance.costManager.colShipping') }}</th>
                <th style="width: 10%;">{{ t('finance.costManager.colEstProfit') }}</th>
                <th style="width: 8%;">{{ t('finance.costManager.colStatus') }}</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let item of filteredItems" [class.row-missing]="isItemCostMissing(item)">
                <td>
                  <div class="title-cell">
                    <span class="prod-title" title="{{ item.title }}">{{ item.title }}</span>
                    <span class="sku-tag">SKU: {{ item.sku || t('finance.costManager.noSku') }} | #{{ item.listingId }}</span>
                  </div>
                </td>
                <td>
                  <span class="price-val">&#36;{{ item.salePriceUsd.toFixed(2) }}</span>
                </td>
                <td>
                  <div class="input-cell-wrap">
                    <span class="cell-curr">&#36;</span>
                    <input 
                      type="number" 
                      step="0.1" 
                      min="0" 
                      class="cell-input" 
                      [(ngModel)]="item.materialCostUsd" 
                      (ngModelChange)="onCostChange(item)" />
                  </div>
                </td>
                <td>
                  <div class="input-cell-wrap">
                    <span class="cell-curr">&#36;</span>
                    <input 
                      type="number" 
                      step="0.05" 
                      min="0" 
                      class="cell-input" 
                      [(ngModel)]="item.packagingCostUsd" 
                      (ngModelChange)="onCostChange(item)" />
                  </div>
                </td>
                <td>
                  <div class="input-cell-wrap">
                    <span class="cell-curr">&#36;</span>
                    <input 
                      type="number" 
                      step="0.1" 
                      min="0" 
                      class="cell-input" 
                      [(ngModel)]="item.shippingCostUsd" 
                      (ngModelChange)="onCostChange(item)" />
                  </div>
                </td>
                <td>
                  <div class="profit-cell">
                    <span class="p-usd" [class.text-emerald]="calcNetProfit(item) > 0" [class.text-rose]="calcNetProfit(item) <= 0">
                      &#36;{{ calcNetProfit(item).toFixed(2) }}
                    </span>
                    <span class="p-pct">
                      %{{ calcMarginPercent(item).toFixed(0) }}
                    </span>
                  </div>
                </td>
                <td>
                  <span class="status-badge" [class.badge-ok]="!isItemCostMissing(item)" [class.badge-warn]="isItemCostMissing(item)">
                    {{ isItemCostMissing(item) ? t('finance.costManager.statusMissing') : t('finance.costManager.statusSaved') }}
                  </span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- TOAST MESSAGE -->
      <div *ngIf="toastMessage" class="toast-popup">
        {{ toastMessage }}
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .cost-mgr-container {
      display: flex;
      flex-direction: column;
      gap: 16px;
      padding: 4px;
    }

    .cost-header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      flex-wrap: wrap;
    }

    .header-left {
      display: flex;
      align-items: center;
      gap: 14px;
    }

    .icon-box {
      font-size: 2rem;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.35);
      padding: 10px;
      border-radius: 12px;
    }

    .page-title {
      margin: 0;
      font-size: 1.35rem;
      font-weight: 800;
      color: var(--text-primary);
    }

    .page-subtitle {
      margin: 3px 0 0 0;
      font-size: 0.82rem;
      color: var(--text-muted);
    }

    .header-actions {
      display: flex;
      align-items: center;
      gap: 10px;
    }

    .btn-back {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 9px 16px;
      font-weight: 600;
      font-size: 0.82rem;
      border-radius: 8px;
      cursor: pointer;
      transition: all 0.2s;
    }

    .btn-back:hover {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
    }

    .btn-sync {
      background: rgba(99, 102, 241, 0.2);
      border: 1px solid rgba(99, 102, 241, 0.45);
      color: #a5b4fc;
      font-weight: 700;
      font-size: 0.82rem;
      padding: 9px 16px;
      border-radius: 8px;
      cursor: pointer;
      transition: all 0.2s;
    }

    .btn-sync:hover:not(:disabled) {
      background: rgba(99, 102, 241, 0.35);
      color: var(--text-primary);
    }

    .btn-sync:disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }

    .btn-save-all {
      background: linear-gradient(135deg, #10b981 0%, #059669 100%);
      color: #fff;
      border: none;
      font-weight: 700;
      font-size: 0.85rem;
      padding: 9px 18px;
      border-radius: 8px;
      cursor: pointer;
      box-shadow: 0 4px 14px rgba(16, 185, 129, 0.35);
      transition: all 0.2s;
    }

    .btn-save-all:hover {
      transform: translateY(-1px);
      box-shadow: 0 6px 18px rgba(16, 185, 129, 0.5);
    }

    .glass-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 14px;
    }

    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
      gap: 12px;
    }

    .kpi-card {
      display: flex;
      flex-direction: column;
      gap: 3px;
    }

    .kpi-lbl {
      font-size: 0.7rem;
      font-weight: 700;
      color: var(--text-muted);
    }

    .kpi-val {
      font-size: 1.3rem;
      font-weight: 800;
      color: var(--text-primary);
    }

    .kpi-sub {
      font-size: 0.72rem;
      color: var(--text-muted);
    }

    .text-emerald { color: var(--status-success) !important; }
    .text-amber { color: var(--status-warning) !important; }
    .text-rose { color: #f43f5e !important; }

    .toolbar-card {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      flex-wrap: wrap;
    }

    .search-wrap {
      position: relative;
      flex: 1;
      min-width: 250px;
    }

    .search-icon {
      position: absolute;
      left: 10px;
      top: 50%;
      transform: translateY(-50%);
      color: var(--text-muted);
    }

    .std-input {
      width: 100%;
      box-sizing: border-box;
      background: var(--bg-input);
      border: 1px solid var(--border-subtle);
      color: var(--text-primary);
      border-radius: 6px;
      padding: 8px 10px 8px 32px;
      font-size: 0.82rem;
      outline: none;
    }

    .std-input:focus {
      border-color: #10b981;
    }

    .filter-wrap {
      display: flex;
      gap: 8px;
    }

    .filter-pill {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-muted);
      padding: 6px 12px;
      border-radius: 20px;
      font-size: 0.76rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.15s;
    }

    .filter-pill.active {
      background: rgba(16, 185, 129, 0.2);
      border-color: #10b981;
      color: var(--status-success);
    }

    .table-card {
      padding: 0;
      overflow: hidden;
    }

    .table-wrap {
      overflow-x: auto;
    }

    .cost-table {
      width: 100%;
      border-collapse: collapse;
      text-align: left;
      font-size: 0.82rem;
    }

    .cost-table th {
      background: var(--bg-surface);
      color: var(--text-muted);
      font-weight: 700;
      padding: 12px 14px;
      border-bottom: 1px solid var(--border-subtle);
      white-space: nowrap;
    }

    .cost-table td {
      padding: 10px 14px;
      border-bottom: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      vertical-align: middle;
    }

    .cost-table tr:hover {
      background: var(--bg-surface-hover);
    }

    .cost-table tr.row-missing {
      background: rgba(244, 63, 94, 0.04);
    }

    .title-cell {
      display: flex;
      flex-direction: column;
      gap: 2px;
    }

    .prod-title {
      font-weight: 600;
      color: var(--text-primary);
      display: -webkit-box;
      -webkit-line-clamp: 1;
      -webkit-box-orient: vertical;
      overflow: hidden;
    }

    .sku-tag {
      font-size: 0.7rem;
      color: var(--text-muted);
      font-family: monospace;
    }

    .price-val {
      font-weight: 700;
      color: var(--text-primary);
    }

    .input-cell-wrap {
      display: inline-flex;
      align-items: center;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 6px;
      padding: 2px 6px;
      width: 90px;
    }

    .input-cell-wrap:focus-within {
      border-color: #10b981;
    }

    .cell-curr {
      font-size: 0.74rem;
      color: var(--text-muted);
      margin-right: 2px;
    }

    .cell-input {
      width: 100%;
      background: transparent;
      border: none;
      color: var(--text-primary);
      font-size: 0.8rem;
      font-weight: 600;
      outline: none;
    }

    .profit-cell {
      display: flex;
      flex-direction: column;
      gap: 1px;
    }

    .p-usd {
      font-weight: 800;
      font-size: 0.85rem;
    }

    .p-pct {
      font-size: 0.68rem;
      color: var(--text-muted);
    }

    .status-badge {
      font-size: 0.7rem;
      font-weight: 700;
      padding: 2px 7px;
      border-radius: 4px;
    }

    .badge-ok {
      background: rgba(16, 185, 129, 0.15);
      color: var(--status-success);
      border: 1px solid rgba(16, 185, 129, 0.3);
    }

    .badge-warn {
      background: rgba(244, 63, 94, 0.15);
      color: var(--status-danger);
      border: 1px solid rgba(244, 63, 94, 0.3);
    }

    .toast-popup {
      position: fixed;
      bottom: 24px;
      right: 24px;
      background: #065f46;
      border: 1px solid #10b981;
      color: #ecfdf5;
      padding: 12px 20px;
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
      box-shadow: var(--shadow-md);
      z-index: 1000;
      animation: fadeIn 0.2s ease;
    }

    @keyframes fadeIn {
      from { opacity: 0; transform: translateY(8px); }
      to { opacity: 1; transform: translateY(0); }
    }

    @media (max-width: 767.98px) {
      .toolbar,
      .header-bar,
      .filter-bar {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .table-wrap,
      .cost-table-wrap {
        overflow-x: auto;
        -webkit-overflow-scrolling: touch;
        max-width: 100%;
      }
      .summary-grid,
      .stats-grid {
        grid-template-columns: 1fr !important;
      }
    }
  `]
})
export class ProductCostManagerComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private apiService = inject(EtsyApiService);
  private router = inject(Router);
  private transloco = inject(TranslocoService);

  searchQuery = '';
  filterMode: 'all' | 'missing' | 'completed' = 'all';
  toastMessage = '';

  get usdTryRate(): number {
    return this.apiService.exchangeRate();
  }

  isLoading = false;
  items: ListingProductCost[] = [];

  ngOnInit(): void {
    this.loadCosts();
  }

  loadCosts(showSyncToast = false): void {
    const savedMap = new Map<string, ListingProductCost>();
    const savedRaw = localStorage.getItem(STORAGE_KEY);
    if (savedRaw) {
      try {
        const parsed: any[] = JSON.parse(savedRaw);
        parsed.forEach(p => {
          const normalized: ListingProductCost = {
            listingId: String(p.listingId),
            title: p.title || p.productName || this.transloco.translate('finance.costManager.fallbackListingTitle', { id: p.listingId }),
            sku: p.sku || `SKU-${String(p.listingId).slice(-4)}`,
            salePriceUsd: Number(p.salePriceUsd ?? 0),
            materialCostUsd: Number(p.materialCostUsd ?? p.productCostUsd ?? p.costUsd ?? 0),
            packagingCostUsd: Number(p.packagingCostUsd ?? 0),
            shippingCostUsd: Number(p.shippingCostUsd ?? 0),
            lastUpdated: p.lastUpdated || p.updatedAt || new Date().toISOString()
          };
          savedMap.set(normalized.listingId, normalized);
        });
      } catch {}
    }

    this.isLoading = true;
    this.apiService.getShopActiveListings(undefined, 100).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (listings) => {
        this.isLoading = false;
        if (listings && listings.length > 0) {
          this.items = listings.map(l => {
            const idStr = String(l.listingId);
            const savedItem = savedMap.get(idStr);
            const price = l.priceAmount || l.price || 0;
            const skuVal = (l.tags && l.tags.length ? `TAG-${l.tags[0].toUpperCase().replace(/\s+/g, '')}` : `SKU-${idStr.slice(-4)}`);
            return {
              listingId: idStr,
              title: l.title,
              sku: skuVal,
              salePriceUsd: price,
              materialCostUsd: savedItem ? savedItem.materialCostUsd : 0,
              packagingCostUsd: savedItem ? savedItem.packagingCostUsd : 0,
              shippingCostUsd: savedItem ? savedItem.shippingCostUsd : 0,
              lastUpdated: savedItem?.lastUpdated || new Date().toISOString()
            };
          });
          if (showSyncToast) {
            this.toastMessage = this.transloco.translate('finance.costManager.syncSuccessToast', { count: this.items.length });
            scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
          }
          return;
        }
        this.loadSavedOnly(savedMap);
      },
      error: () => {
        this.isLoading = false;
        this.loadSavedOnly(savedMap);
        if (showSyncToast) {
          this.toastMessage = this.transloco.translate('finance.costManager.syncErrorToast');
          scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
        }
      }
    });
  }

  syncWithShopListings(): void {
    this.loadCosts(true);
  }

  private loadSavedOnly(savedMap: Map<string, ListingProductCost>): void {
    // Sıfır Mock ilkesi: API başarısızsa yalnızca kullanıcının kendi kaydettiği kayıtlar gösterilir, sahte seed ürün üretilmez.
    this.items = Array.from(savedMap.values());
  }

  isItemCostMissing(item: ListingProductCost): boolean {
    return (item.materialCostUsd || 0) <= 0 || (item.shippingCostUsd || 0) <= 0;
  }

  get completedCount(): number {
    return this.items.filter(i => !this.isItemCostMissing(i)).length;
  }

  get missingCount(): number {
    return this.items.filter(i => this.isItemCostMissing(i)).length;
  }

  get avgMaterialCost(): number {
    const list = this.items.filter(i => (i.materialCostUsd || 0) > 0);
    if (list.length === 0) return 0;
    const sum = list.reduce((acc, curr) => acc + curr.materialCostUsd, 0);
    return sum / list.length;
  }

  get avgMargin(): number {
    const list = this.items.filter(i => !this.isItemCostMissing(i));
    if (list.length === 0) return 0;
    const sumMargin = list.reduce((acc, curr) => acc + this.calcMarginPercent(curr), 0);
    return sumMargin / list.length;
  }

  calcNetProfit(item: ListingProductCost): number {
    // TR Etsy kesintileri: işlem %6.5 + ödeme %6.5 + düzenleyici %1.1 + %20 KDV + sabit işlem/ilan payı (~%22.05)
    const etsyFees = (item.salePriceUsd * 0.2205);
    const totalCosts = (item.materialCostUsd || 0) + (item.packagingCostUsd || 0) + (item.shippingCostUsd || 0) + etsyFees;
    return Number((item.salePriceUsd - totalCosts).toFixed(2));
  }

  calcMarginPercent(item: ListingProductCost): number {
    if (item.salePriceUsd <= 0) return 0;
    const profit = this.calcNetProfit(item);
    return Number(((profit / item.salePriceUsd) * 100).toFixed(1));
  }

  onCostChange(item: ListingProductCost): void {
    item.lastUpdated = new Date().toISOString();
  }

  saveAll(): void {
    try {
      const payload = this.items.map(i => ({
        ...i,
        productName: i.title,
        productCostUsd: i.materialCostUsd
      }));
      localStorage.setItem(STORAGE_KEY, JSON.stringify(payload));
      this.toastMessage = this.transloco.translate('finance.costManager.saveSuccessToast');
      scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 3500);
    } catch (e) {
      alert(this.transloco.translate('finance.costManager.saveErrorAlert'));
    }
  }

  returnToAccounting(): void {
    this.router.navigate(['/finance/accounting']);
  }

  get filteredItems(): ListingProductCost[] {
    return this.items.filter(item => {
      if (this.filterMode === 'missing' && !this.isItemCostMissing(item)) return false;
      if (this.filterMode === 'completed' && this.isItemCostMissing(item)) return false;

      if (this.searchQuery.trim()) {
        const q = this.searchQuery.trim().toLowerCase();
        return item.title.toLowerCase().includes(q) || item.sku.toLowerCase().includes(q);
      }
      return true;
    });
  }
}
