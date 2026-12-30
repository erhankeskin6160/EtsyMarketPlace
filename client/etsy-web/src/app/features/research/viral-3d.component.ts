import { Component, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';

interface ViralModel {
  id: string;
  title: string;
  platform: 'MakerWorld' | 'Printables' | 'CrealityCloud';
  creator: string;
  downloads7d: number;
  likes: number;
  weightGrams: number;
  printHours: number;
  estCostUsd: number;
  etsyAvgPriceUsd: number;
  arbitrageMargin: number;
  isHotOpportunity: boolean;
  imageUrl: string;
  tags: string[];
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-viral-3d',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('research')],
  template: `
    <ng-container *transloco="let t">
    <div class="viral-view">
      <!-- HEADER -->
      <div class="viral-header">
        <div class="header-left">
          <div class="icon-box">
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
              <path d="M21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16z"></path>
              <polyline points="3.27 6.96 12 12.01 20.73 6.96"></polyline>
              <line x1="12" y1="22.08" x2="12" y2="12"></line>
            </svg>
          </div>
          <div>
            <h1 class="page-title">{{ t('research.viral3d.header.title') }}</h1>
            <p class="page-subtitle">{{ t('research.viral3d.header.subtitle') }}</p>
          </div>
        </div>

        <div class="header-actions">
          <div class="arbitrage-badge">
            <span>{{ t('research.viral3d.header.hotBadge', { count: hotOpportunitiesCount }) }}</span>
          </div>
        </div>
      </div>

      <!-- PLATFORM & SEARCH FILTERS -->
      <div class="filter-strip">
        <div class="platform-tabs">
          <button class="p-tab" [class.active]="activePlatform === 'all'" (click)="activePlatform = 'all'">{{ t('research.viral3d.filters.allPlatforms', { count: models.length }) }}</button>
          <button class="p-tab" [class.active]="activePlatform === 'MakerWorld'" (click)="activePlatform = 'MakerWorld'">MakerWorld</button>
          <button class="p-tab" [class.active]="activePlatform === 'Printables'" (click)="activePlatform = 'Printables'">Printables</button>
          <button class="p-tab" [class.active]="activePlatform === 'CrealityCloud'" (click)="activePlatform = 'CrealityCloud'">CrealityCloud</button>
        </div>

        <div class="search-wrap">
          <input type="text" [(ngModel)]="searchQuery" [placeholder]="t('research.viral3d.filters.searchPlaceholder')" class="search-input" />
        </div>
      </div>

      <!-- MAIN GRID OF 3D MODELS -->
      <div class="models-grid">
        <div *ngIf="filteredModels.length === 0" class="empty-hint">
          {{ t('research.viral3d.card.emptyHint') }}
        </div>
        <div 
          *ngFor="let m of filteredModels" 
          class="model-card"
          [class.hot-card]="m.isHotOpportunity">
          
          <div class="model-thumb-wrap">
            <img [src]="m.imageUrl" class="model-img" [alt]="t('research.viral3d.card.imageAlt')" />
            <span class="platform-tag" [ngClass]="m.platform.toLowerCase()">{{ m.platform }}</span>
            <span *ngIf="m.isHotOpportunity" class="hot-badge">{{ t('research.viral3d.card.hotMarginBadge', { margin: m.arbitrageMargin }) }}</span>
          </div>

          <div class="model-info">
            <h3 class="model-title">{{ m.title }}</h3>
            <span class="model-creator">{{ t('research.viral3d.card.creator', { creator: m.creator }) }}</span>

            <div class="model-stats">
              <span>{{ t('research.viral3d.card.downloads7d', { count: (m.downloads7d | number) }) }}</span>
              <span>{{ t('research.viral3d.card.likes', { count: (m.likes | number) }) }}</span>
            </div>

            <!-- ARBITRAGE FINANCIAL MATRIX -->
            <div class="arbitrage-matrix">
              <div class="matrix-item">
                <span class="m-label">{{ t('research.viral3d.card.filamentLabel') }}</span>
                <span class="m-val">{{ t('research.viral3d.card.filamentVal', { grams: m.weightGrams, hours: m.printHours }) }}</span>
              </div>
              <div class="matrix-item">
                <span class="m-label">{{ t('research.viral3d.card.costLabel') }}</span>
                <span class="m-val cost">&#36;{{ m.estCostUsd.toFixed(2) }}</span>
              </div>
              <div class="matrix-item">
                <span class="m-label">{{ t('research.viral3d.card.etsyPriceLabel') }}</span>
                <span class="m-val price">&#36;{{ m.etsyAvgPriceUsd.toFixed(2) }}</span>
              </div>
            </div>

            <!-- NET PROFIT BADGE -->
            <div class="net-arbitrage-banner">
              <div>
                <span class="arb-label">{{ t('research.viral3d.card.estNetProfit') }}</span>
                <span class="arb-val">&#36;{{ (m.etsyAvgPriceUsd - m.estCostUsd - (m.etsyAvgPriceUsd * 0.1)).toFixed(2) }}</span>
                <span class="arb-try">(₺{{ ((m.etsyAvgPriceUsd - m.estCostUsd - (m.etsyAvgPriceUsd * 0.1)) * usdTryRate).toFixed(2) }})</span>
              </div>
              <span class="margin-pill">+%{{ m.arbitrageMargin }}</span>
            </div>

            <button class="btn-create-listing" (click)="createListingFromModel(m)">
              {{ t('research.viral3d.card.createListingBtn') }}
            </button>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .viral-view {
      padding: 24px;
      background: var(--bg-canvas);
      color: var(--text-secondary);
      min-height: calc(100dvh - 70px);
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 20px;
    }
    .viral-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .header-left {
      display: flex;
      align-items: center;
      gap: 14px;
    }
    .icon-box {
      width: 44px;
      height: 44px;
      border-radius: 12px;
      background: linear-gradient(135deg, rgba(245, 158, 11, 0.2), rgba(239, 68, 68, 0.2));
      border: 1px solid rgba(245, 158, 11, 0.4);
      display: flex;
      align-items: center;
      justify-content: center;
      color: var(--status-warning);
    }
    .page-title {
      font-size: 1.35rem;
      font-weight: 700;
      margin: 0;
      color: var(--text-primary);
    }
    .page-subtitle {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin: 2px 0 0 0;
    }
    .arbitrage-badge {
      padding: 8px 16px;
      background: rgba(245, 158, 11, 0.15);
      border: 1px solid rgba(245, 158, 11, 0.35);
      color: var(--status-warning);
      border-radius: 20px;
      font-weight: 700;
      font-size: 0.85rem;
    }

    .filter-strip {
      display: flex;
      justify-content: space-between;
      align-items: center;
      background: var(--bg-surface-subtle);
      padding: 8px 14px;
      border-radius: 10px;
      border: 1px solid var(--border-subtle);
    }
    .platform-tabs {
      display: flex;
      gap: 6px;
    }
    .p-tab {
      padding: 6px 14px;
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 0.82rem;
      border-radius: 6px;
      cursor: pointer;
      transition: all 0.2s;
    }
    .p-tab.active {
      background: var(--accent-brand);
      color: #fff;
      font-weight: 600;
    }
    .search-input {
      width: 280px;
      padding: 7px 12px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 6px;
      color: var(--text-primary);
      font-size: 0.82rem;
      outline: none;
    }

    .models-grid {
      display: grid;
      grid-template-columns: repeat(3, 1fr);
      gap: 20px;
    }
    .model-card {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      overflow: hidden;
      display: flex;
      flex-direction: column;
      transition: all 0.2s;
    }
    .model-card:hover {
      transform: translateY(-2px);
      border-color: var(--border-strong);
    }
    .model-card.hot-card {
      border-color: rgba(245, 158, 11, 0.5);
      box-shadow: 0 0 20px rgba(245, 158, 11, 0.12);
    }
    .model-thumb-wrap {
      position: relative;
      height: 200px;
      background: var(--bg-surface);
    }
    .model-img {
      width: 100%;
      height: 100%;
      object-fit: cover;
    }
    .platform-tag {
      position: absolute;
      top: 10px;
      left: 10px;
      padding: 3px 8px;
      border-radius: 4px;
      font-size: 0.72rem;
      font-weight: 700;
      background: var(--bg-surface);
      color: var(--text-primary);
      border: 1px solid var(--border-subtle);
    }
    .hot-badge {
      position: absolute;
      top: 10px;
      right: 10px;
      padding: 3px 8px;
      border-radius: 4px;
      font-size: 0.72rem;
      font-weight: 700;
      background: #f59e0b;
      color: #000;
    }

    .model-info {
      padding: 16px;
      display: flex;
      flex-direction: column;
      gap: 10px;
      flex: 1;
    }
    .model-title {
      font-size: 0.95rem;
      font-weight: 700;
      margin: 0;
      color: var(--text-primary);
      line-height: 1.35;
    }
    .model-creator {
      font-size: 0.75rem;
      color: var(--text-muted);
    }
    .model-stats {
      display: flex;
      justify-content: space-between;
      font-size: 0.75rem;
      color: var(--text-secondary);
    }

    .arbitrage-matrix {
      display: grid;
      grid-template-columns: repeat(3, 1fr);
      gap: 8px;
      padding: 10px;
      background: var(--bg-surface);
      border-radius: 8px;
    }
    .matrix-item {
      display: flex;
      flex-direction: column;
    }
    .m-label { font-size: 0.68rem; color: var(--text-muted); }
    .m-val { font-size: 0.85rem; font-weight: 700; color: var(--text-primary); margin-top: 2px; }
    .m-val.cost { color: var(--status-danger); }
    .m-val.price { color: var(--status-success); }

    .net-arbitrage-banner {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 8px 12px;
      background: rgba(16, 185, 129, 0.12);
      border: 1px solid rgba(16, 185, 129, 0.3);
      border-radius: 8px;
    }
    .arb-label { font-size: 0.72rem; color: var(--text-muted); display: block; }
    .arb-val { font-size: 1rem; font-weight: 700; color: var(--status-success); }
    .arb-try { font-size: 0.75rem; color: var(--text-muted); margin-left: 4px; }
    .margin-pill {
      background: #10b981;
      color: #000;
      padding: 2px 8px;
      border-radius: 6px;
      font-weight: 800;
      font-size: 0.78rem;
    }

    .btn-create-listing {
      padding: 10px;
      background: var(--accent-brand);
      border: none;
      border-radius: 8px;
      color: #fff;
      font-weight: 700;
      font-size: 0.82rem;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-create-listing:hover {
      filter: brightness(1.1);
      transform: translateY(-1px);
    }

    .empty-hint {
      grid-column: 1 / -1;
      padding: 18px;
      font-size: 0.85rem;
      color: var(--text-muted);
      background: var(--bg-surface-subtle);
      border: 1px dashed var(--border-subtle);
      border-radius: 12px;
      line-height: 1.6;
    }

    @media (max-width: 1200px) {
      .models-grid { grid-template-columns: repeat(2, 1fr); }
    }
    @media (max-width: 768px) {
      .models-grid { grid-template-columns: 1fr; }
      .arbitrage-matrix { grid-template-columns: 1fr; }
      .filter-bar,
      .platform-tabs {
        flex-wrap: wrap;
        gap: 8px;
      }
    }
  `]
})
export class Viral3DComponent {
  activePlatform: 'all' | 'MakerWorld' | 'Printables' | 'CrealityCloud' = 'all';
  searchQuery: string = '';

  models: ViralModel[] = [];

  constructor(
    public etsyApi: EtsyApiService,
    private router: Router
  ) {}

  get usdTryRate(): number {
    return this.etsyApi.exchangeRate();
  }

  get hotOpportunitiesCount(): number {
    return this.models.filter(m => m.isHotOpportunity).length;
  }

  get filteredModels(): ViralModel[] {
    return this.models.filter(m => {
      if (this.activePlatform !== 'all' && m.platform !== this.activePlatform) return false;
      if (this.searchQuery.trim()) {
        const q = this.searchQuery.toLowerCase();
        return m.title.toLowerCase().includes(q) || m.creator.toLowerCase().includes(q);
      }
      return true;
    });
  }

  createListingFromModel(model: ViralModel): void {
    this.router.navigate(['/listings/fast-creator'], {
      queryParams: {
        title: model.title,
        price: model.etsyAvgPriceUsd,
        tags: model.tags.join(','),
        imageUrl: model.imageUrl,
        category: 'Art & Collectibles > Sculptures'
      }
    });
  }
}
