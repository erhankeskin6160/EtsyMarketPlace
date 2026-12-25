import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { LocaleFormatService } from '../../core/i18n/locale-format.service';
import { EtsyApiService, MarketTagFrequencyDto, MarketSearchResponseDto, TrackedKeywordDto } from '../../core/services/etsy-api.service';
import { forkJoin, of, catchError, map } from 'rxjs';
import { AiSettingsService, ClonedMarketListing } from '../../core/services/ai-settings.service';
import { ExtensionBridgeService } from '../../core/services/extension-bridge.service';
import { AiLogoComponent } from '../../core/components/ai-logo.component';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

export interface MarketItem {
  isTargetListing?: boolean;
  id: number;
  listingRank: number;
  title: string;
  priceUsd: number;
  shopName: string;
  shopSales: number;
  shopUrl: string;
  listingUrl: string;
  favorites: number;
  views: number;
  seoScore: number;
  marketScore: number;
  tags: string[];
  imageUrl: string;
  imageUrls: string[];
  description: string;
  reviewCount: number;
  reviewAverage: number;
  quantity: number;
  estimatedMonthlySales?: number;
  estimatedMonthlyRevenue?: number;
  salesVelocity?: string;
  conversionRateEst?: number;
  isBestseller?: boolean;
  hasFreeShipping?: boolean;
  isOpportunityListing?: boolean;
  taxonomyId?: number;
}

export interface HealthAuditCheckItem {
  icon: '✅' | '⚠️' | '❌';
  statusClass: 'ok' | 'warn' | 'bad';
  title: string;
  detail: string;
}

export interface HealthAuditSummary {
  totalScore: number;
  grade: string;
  gradeClass: 'high' | 'mid' | 'low';
  checks: HealthAuditCheckItem[];
  competitorGaps: string[];
}

export interface CompareResult {
  keyword: string;
  ok: boolean;
  res: MarketSearchResponseDto | null;
  error: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-market-research',
  standalone: true,
  imports: [CommonModule, FormsModule, AiLogoComponent, TranslocoDirective],
  providers: [provideTranslocoScope('research')],
  templateUrl: './market-research.component.html',
  styleUrl: './market-research.component.css'
})
export class MarketResearchComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  private localeFormat = inject(LocaleFormatService);
  etsyApi = inject(EtsyApiService);
  aiService = inject(AiSettingsService);
  extensionBridge = inject(ExtensionBridgeService);
  router = inject(Router);

  activeTab: 'listings' | 'tag_matrix' = 'listings';
  tagSearchQuery = '';
  selectedTagsSet = new Set<string>();

  searchKeyword = '3D Printed Articulated Dragon';
  limit = 25;
  sortBy = 'market_score';
  statusText = this.transloco.translate('research.marketResearch.status.ready');
  isLoading = false;
  isGeneratingReport = false;
  aiReport = '';
  showHealthModal = false;
  toastMessage = '';
  lastUpdatedLabel = '';
  searchHistory: string[] = [];

  filterMinPrice: number | null = null;
  filterMaxPrice: number | null = null;
  filterMinFavorites: number | null = null;
  filterOnlyOpportunity = false;
  filterOnlyWeakSeoOpportunity = false;
  filterOnlyBestseller = false;
  filterOnlyFreeShipping = false;

  showKeywordModal = false;
  showCompareModal = false;
  compareInput = '';
  compareResults: CompareResult[] = [];
  isComparing = false;

  showTrackingModal = false;
  trackedKeywords: TrackedKeywordDto[] = [];
  isLoadingTracked = false;
  isTrackingKeyword = false;

  private static readonly HISTORY_KEY = 'etsy.marketResearch.history';
  private static readonly HISTORY_MAX = 8;

  // NOT: Bu alanlar yalnızca canlı arama yanıtından (kpis) doldurulur;
  // başlangıç değerleri boştur (sıfır-mock ilkesi).
  avgPriceUsd = 0;
  minPriceUsd = 0;
  maxPriceUsd = 0;
  medianPriceUsd = 0;
  avgFavorites = 0;
  avgViews = 0;
  topShopName = '';
  topShopSales = 0;
  uniqueShopCount = 0;
  topShopConcentrationPct = 0;
  freeShippingRatioPct = 0;
  bestsellerCount = 0;
  highOpportunityCount = 0;
  totalEtsyCount = 0;
  opportunityScore = 0;
  totalEstimatedMarketRevenue = 0;
  averageEstimatedMonthlySales = 0;
  topSellerMonthlyRevenue = 0;
  topTags: MarketTagFrequencyDto[] = [];

  /** Canlı aramada gösterilecek sonuç var mı? (KPI kartları / matris boş-durum denetimi) */
  get hasResults(): boolean {
    return this.items.length > 0;
  }

  /** Filtreleri uygulanmış görüntülenecek ilanlar (kaynak liste bozulmaz). */
  get displayItems(): MarketItem[] {
    let list = this.items;
    if (this.filterMinPrice !== null && this.filterMinPrice !== undefined) {
      list = list.filter(i => i.priceUsd >= this.filterMinPrice!);
    }
    if (this.filterMaxPrice !== null && this.filterMaxPrice !== undefined) {
      list = list.filter(i => i.priceUsd <= this.filterMaxPrice!);
    }
    if (this.filterMinFavorites !== null && this.filterMinFavorites !== undefined) {
      list = list.filter(i => i.favorites >= this.filterMinFavorites!);
    }
    if (this.filterOnlyOpportunity) {
      list = list.filter(i => i.marketScore >= 85);
    }
    if (this.filterOnlyWeakSeoOpportunity) {
      list = list.filter(i => i.isOpportunityListing || ((i.estimatedMonthlySales || 0) >= 10 && i.seoScore < 80));
    }
    if (this.filterOnlyBestseller) {
      list = list.filter(i => i.isBestseller || (i.estimatedMonthlySales || 0) >= 35 || i.favorites >= 200);
    }
    if (this.filterOnlyFreeShipping) {
      list = list.filter(i => i.hasFreeShipping || i.priceUsd >= 35);
    }
    return list;
  }

  get isFilterActive(): boolean {
    return this.filterMinPrice !== null || this.filterMaxPrice !== null
      || this.filterMinFavorites !== null || this.filterOnlyOpportunity
      || this.filterOnlyWeakSeoOpportunity || this.filterOnlyBestseller
      || this.filterOnlyFreeShipping;
  }

  favSortDesc = true;
  currentImageIndex = 0;

  items: MarketItem[] = [];

  selectedItem?: MarketItem;

  ngOnInit(): void {
    const savedKeyword = this.readSavedKeyword();
    if (savedKeyword) {
      this.searchKeyword = savedKeyword;
    }
    this.searchHistory = this.readSavedHistory();
    this.onSearch();
  }

  private readSavedKeyword(): string {
    try {
      return localStorage.getItem('etsy.marketResearch.lastKeyword') || '';
    } catch {
      return '';
    }
  }

  private persistKeyword(keyword: string): void {
    try {
      localStorage.setItem('etsy.marketResearch.lastKeyword', keyword);
    } catch {
      // localStorage erişilemezse canlı arama akışı sürdürülür
    }
  }

  private readSavedHistory(): string[] {
    try {
      const raw = localStorage.getItem(MarketResearchComponent.HISTORY_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed)
        ? parsed.filter((x): x is string => typeof x === 'string').slice(0, MarketResearchComponent.HISTORY_MAX)
        : [];
    } catch {
      return [];
    }
  }

  private persistHistory(): void {
    try {
      localStorage.setItem(MarketResearchComponent.HISTORY_KEY, JSON.stringify(this.searchHistory));
    } catch {
      // localStorage erişilemezse geçmiş yalnızca bu oturumda tutulur
    }
  }

  private pushHistory(keyword: string): void {
    const kw = (keyword || '').trim();
    if (!kw) return;
    this.searchHistory = [kw, ...this.searchHistory.filter(h => h.toLowerCase() !== kw.toLowerCase())]
      .slice(0, MarketResearchComponent.HISTORY_MAX);
    this.persistHistory();
  }

  searchFromHistory(keyword: string): void {
    this.searchKeyword = keyword;
    this.onSearch();
  }

  clearHistory(): void {
    this.searchHistory = [];
    this.persistHistory();
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.historyCleared'));
  }

  onSearch(): void {
    if (!this.searchKeyword || !this.searchKeyword.trim()) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.enterKeyword'));
      return;
    }

    this.persistKeyword(this.searchKeyword.trim());
    this.isLoading = true;
    const isListingUrl = /etsy\.com\/(?:[a-z]{2}(?:-[a-z]{2})?\/)?listing\/(\d+)/i.test(this.searchKeyword) || /^#?\d{7,14}$/.test(this.searchKeyword.trim());
    this.statusText = isListingUrl
      ? this.transloco.translate('research.marketResearch.status.scanningUrl')
      : this.transloco.translate('research.marketResearch.status.scanningKeyword', { keyword: this.searchKeyword });

    this.etsyApi.searchMarket(this.searchKeyword, this.limit, this.sortBy).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isLoading = false;
        if (res && res.listings && res.listings.length > 0) {
          this.items = res.listings;
          this.selectedItem = this.items.find(i => i.isTargetListing) ?? this.items[0];
          if (res.targetListingId) {
            const compCount = Math.max(0, this.items.length - 1);
            this.statusText = this.transloco.translate('research.marketResearch.status.loadedTarget', { id: res.targetListingId, count: compCount });
          }
          this.currentImageIndex = 0;
          this.totalEtsyCount = res.total || this.items.length;
          if (res.kpis) {
            this.avgPriceUsd = res.kpis.averagePrice;
            this.minPriceUsd = res.kpis.minPrice || 0;
            this.maxPriceUsd = res.kpis.maxPrice || 0;
            this.medianPriceUsd = res.kpis.medianPrice || res.kpis.averagePrice || 0;
            this.avgFavorites = res.kpis.averageFavorites;
            this.avgViews = res.kpis.averageViews || 0;
            this.topShopName = res.kpis.topShopName;
            this.topShopSales = res.kpis.topShopSales;
            this.uniqueShopCount = res.kpis.uniqueShopCount || new Set(this.items.map(i => i.shopName)).size;
            this.topShopConcentrationPct = res.kpis.topShopConcentrationPct || 0;
            this.freeShippingRatioPct = res.kpis.freeShippingRatioPct || 0;
            this.bestsellerCount = res.kpis.bestsellerCount || this.items.filter(i => i.isBestseller).length;
            this.highOpportunityCount = res.kpis.highOpportunityCount || this.items.filter(i => i.isOpportunityListing).length;
            this.opportunityScore = res.kpis.opportunityScore;
            this.topTags = res.kpis.topTags || [];
            this.totalEstimatedMarketRevenue = res.kpis.totalEstimatedMarketRevenue || 0;
            this.averageEstimatedMonthlySales = res.kpis.averageEstimatedMonthlySales || 0;
            this.topSellerMonthlyRevenue = res.kpis.topSellerMonthlyRevenue || 0;
          }
          const historyTerm = res.targetListingId ? (res.keyword || `#${res.targetListingId}`) : this.searchKeyword.trim();
          this.pushHistory(historyTerm);
          this.lastUpdatedLabel = this.localeFormat.formatTime(new Date());
          if (res.targetListingId) {
            const compCount = Math.max(0, this.items.length - 1);
            this.statusText = this.transloco.translate('research.marketResearch.status.loadedTargetUpdated', {
              id: res.targetListingId,
              count: compCount,
              niche: res.keyword,
              time: this.lastUpdatedLabel
            });
          } else {
            this.statusText = this.transloco.translate('research.marketResearch.status.loadedKeywordUpdated', {
              keyword: this.searchKeyword,
              count: this.items.length,
              total: this.localeFormat.formatInteger(res.total),
              sort: this.getSortLabel(),
              time: this.lastUpdatedLabel
            });
          }
          this.showToastMsg(this.transloco.translate('research.marketResearch.messages.loadedSuccess', { count: this.items.length }));
        } else {
          this.items = [];
          this.selectedItem = undefined;
          this.resetKpis();
          this.statusText = this.transloco.translate('research.marketResearch.status.noResults', { keyword: this.searchKeyword });
          this.showToastMsg(this.transloco.translate('research.marketResearch.messages.noActiveListings'));
        }
      },
      error: (err) => {
        this.isLoading = false;
        const msg = err?.error?.error || err?.message || this.transloco.translate('research.marketResearch.messages.apiError');
        this.statusText = this.transloco.translate('research.marketResearch.status.errorPrefix', { msg });
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.errorToast', { msg }));
      }
    });
  }

  private resetKpis(): void {
    this.avgPriceUsd = 0;
    this.minPriceUsd = 0;
    this.maxPriceUsd = 0;
    this.medianPriceUsd = 0;
    this.avgFavorites = 0;
    this.avgViews = 0;
    this.topShopName = '';
    this.topShopSales = 0;
    this.uniqueShopCount = 0;
    this.topShopConcentrationPct = 0;
    this.freeShippingRatioPct = 0;
    this.bestsellerCount = 0;
    this.highOpportunityCount = 0;
    this.totalEtsyCount = 0;
    this.opportunityScore = 0;
    this.totalEstimatedMarketRevenue = 0;
    this.averageEstimatedMonthlySales = 0;
    this.topSellerMonthlyRevenue = 0;
    this.topTags = [];
  }

  getSortLabel(): string {
    switch (this.sortBy) {
      case 'market_score': return this.transloco.translate('research.marketResearch.sortLabels.market_score');
      case 'estimated_revenue': return this.transloco.translate('research.marketResearch.sortLabels.estimated_revenue');
      case 'estimated_sales': return this.transloco.translate('research.marketResearch.sortLabels.estimated_sales');
      case 'seo_score': return this.transloco.translate('research.marketResearch.sortLabels.seo_score');
      case 'favorites': return this.transloco.translate('research.marketResearch.sortLabels.favorites');
      case 'views': return this.transloco.translate('research.marketResearch.sortLabels.views');
      case 'shop_sales': return this.transloco.translate('research.marketResearch.sortLabels.shop_sales');
      case 'price_asc': return this.transloco.translate('research.marketResearch.sortLabels.price_asc');
      case 'price_desc': return this.transloco.translate('research.marketResearch.sortLabels.price_desc');
      default: return this.sortBy;
    }
  }

  applySort(): void {
    switch (this.sortBy) {
      case 'market_score':
        this.items.sort((a, b) => b.marketScore - a.marketScore);
        break;
      case 'estimated_revenue':
        this.items.sort((a, b) => (b.estimatedMonthlyRevenue || 0) - (a.estimatedMonthlyRevenue || 0));
        break;
      case 'estimated_sales':
        this.items.sort((a, b) => (b.estimatedMonthlySales || 0) - (a.estimatedMonthlySales || 0));
        break;
      case 'seo_score':
        this.items.sort((a, b) => b.seoScore - a.seoScore);
        break;
      case 'favorites':
        this.items.sort((a, b) => b.favorites - a.favorites);
        break;
      case 'views':
        this.items.sort((a, b) => b.views - a.views);
        break;
      case 'shop_sales':
        this.items.sort((a, b) => b.shopSales - a.shopSales);
        break;
      case 'price_asc':
        this.items.sort((a, b) => a.priceUsd - b.priceUsd);
        break;
      case 'price_desc':
        this.items.sort((a, b) => b.priceUsd - a.priceUsd);
        break;
    }
    this.items.forEach((item, idx) => item.listingRank = idx + 1);
  }

  getVelocityClass(velocity?: string): string {
    if (!velocity) return 'vel-steady';
    if (velocity.includes('Çok Hızlı') || velocity.includes('Trend') || velocity.toLowerCase().includes('high')) return 'vel-high';
    if (velocity.includes('Düşük') || velocity.toLowerCase().includes('low')) return 'vel-low';
    return 'vel-steady';
  }

  toggleFavSort(): void {
    this.favSortDesc = !this.favSortDesc;
    this.items.sort((a, b) => this.favSortDesc ? b.favorites - a.favorites : a.favorites - b.favorites);
    this.items.forEach((item, idx) => item.listingRank = idx + 1);
  }

  filterOnlyTopOpportunity(): void {
    if (!this.hasResults) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.searchFirstFilter'));
      return;
    }
    this.filterOnlyOpportunity = !this.filterOnlyOpportunity;
    if (this.filterOnlyOpportunity) {
      this.statusText = this.transloco.translate('research.marketResearch.status.filterOppOn', { count: this.displayItems.length });
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filteredOpp', { count: this.displayItems.length }));
    } else {
      this.statusText = this.transloco.translate('research.marketResearch.status.filterOppOff', { keyword: this.searchKeyword, count: this.items.length });
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filterRemoved'));
    }
  }

  toggleWeakSeoOpportunityFilter(): void {
    if (!this.hasResults) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.searchFirstFilter'));
      return;
    }
    this.filterOnlyWeakSeoOpportunity = !this.filterOnlyWeakSeoOpportunity;
    if (this.filterOnlyWeakSeoOpportunity) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filteredWeakSeo', { count: this.displayItems.length }));
    } else {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.weakSeoRemoved'));
    }
  }

  toggleBestsellerFilter(): void {
    if (!this.hasResults) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.searchFirstFilter'));
      return;
    }
    this.filterOnlyBestseller = !this.filterOnlyBestseller;
    if (this.filterOnlyBestseller) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filteredBestseller', { count: this.displayItems.length }));
    } else {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.bestsellerRemoved'));
    }
  }

  toggleFreeShippingFilter(): void {
    if (!this.hasResults) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.searchFirstFilter'));
      return;
    }
    this.filterOnlyFreeShipping = !this.filterOnlyFreeShipping;
    if (this.filterOnlyFreeShipping) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filteredFreeShipping', { count: this.displayItems.length }));
    } else {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.freeShippingRemoved'));
    }
  }

  resetFilters(): void {
    this.filterMinPrice = null;
    this.filterMaxPrice = null;
    this.filterMinFavorites = null;
    this.filterOnlyOpportunity = false;
    this.filterOnlyWeakSeoOpportunity = false;
    this.filterOnlyBestseller = false;
    this.filterOnlyFreeShipping = false;
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.filtersReset'));
  }

  selectItem(item: MarketItem): void {
    this.selectedItem = item;
    this.currentImageIndex = 0;
  }

  prevImage(): void {
    if (!this.selectedItem || !this.selectedItem.imageUrls.length) return;
    this.currentImageIndex = (this.currentImageIndex - 1 + this.selectedItem.imageUrls.length) % this.selectedItem.imageUrls.length;
  }

  nextImage(): void {
    if (!this.selectedItem || !this.selectedItem.imageUrls.length) return;
    this.currentImageIndex = (this.currentImageIndex + 1) % this.selectedItem.imageUrls.length;
  }

  getScoreColorClass(score: number): string {
    if (score >= 88) return 'high';
    if (score >= 70) return 'mid';
    return 'low';
  }

  getHealthAudit(item?: MarketItem): HealthAuditSummary {
    const target = item || this.selectedItem;
    if (!target) {
      return {
        totalScore: 0,
        grade: '-',
        gradeClass: 'low',
        checks: [],
        competitorGaps: []
      };
    }

    const checks: HealthAuditCheckItem[] = [];
    const gaps: string[] = [];

    // 1. Başlık Uzunluğu ve Anahtar Kelime Yerleşimi
    const titleLen = (target.title || '').trim().length;
    const kwLower = (this.searchKeyword || '').trim().toLowerCase();
    const inFirst55 = kwLower.length > 0 && (target.title || '').toLowerCase().slice(0, 60).includes(kwLower);
    if (titleLen >= 90 && titleLen <= 140) {
      checks.push({
        icon: '✅',
        statusClass: 'ok',
        title: this.transloco.translate('research.marketResearch.audit.titleIdeal', { len: titleLen }),
        detail: inFirst55
          ? this.transloco.translate('research.marketResearch.audit.titleIdealInFirst55')
          : this.transloco.translate('research.marketResearch.audit.titleIdealNotFirst55')
      });
    } else if (titleLen >= 60) {
      checks.push({
        icon: '⚠️',
        statusClass: 'warn',
        title: this.transloco.translate('research.marketResearch.audit.titleIdeal', { len: titleLen }),
        detail: this.transloco.translate('research.marketResearch.audit.titleMidDetail', { remaining: 140 - titleLen })
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.titleMidGap', { remaining: 140 - titleLen }));
    } else {
      checks.push({
        icon: '❌',
        statusClass: 'bad',
        title: this.transloco.translate('research.marketResearch.audit.titleShortTitle', { len: titleLen }),
        detail: this.transloco.translate('research.marketResearch.audit.titleShortDetail')
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.titleShortGap', { len: titleLen, keyword: this.searchKeyword }));
    }

    // 2. 13 Altın Etiket Doluluğu & 20 Karakter Kuralı
    const tagCount = target.tags?.length || 0;
    const over20Tags = (target.tags || []).filter(t => t.length > 20);
    const multiWordTags = (target.tags || []).filter(t => t.trim().split(/\s+/).length >= 2);
    if (tagCount >= 13 && over20Tags.length === 0) {
      checks.push({
        icon: '✅',
        statusClass: 'ok',
        title: this.transloco.translate('research.marketResearch.audit.tagFullTitle', { count: tagCount }),
        detail: this.transloco.translate('research.marketResearch.audit.tagFullDetail', { multiWord: multiWordTags.length })
      });
    } else if (tagCount >= 9) {
      checks.push({
        icon: '⚠️',
        statusClass: 'warn',
        title: this.transloco.translate('research.marketResearch.audit.tagFullTitle', { count: tagCount }),
        detail: this.transloco.translate('research.marketResearch.audit.tagMidDetail', { missing: 13 - tagCount, multiWord: multiWordTags.length })
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.tagMidGap', { missing: 13 - tagCount }));
    } else {
      checks.push({
        icon: '❌',
        statusClass: 'bad',
        title: this.transloco.translate('research.marketResearch.audit.tagLowTitle', { count: tagCount }),
        detail: this.transloco.translate('research.marketResearch.audit.tagLowDetail', { count: tagCount, missing: 13 - tagCount })
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.tagLowGap', { count: tagCount, missing: 13 - tagCount }));
    }

    // 3. Görsel Galeri Derinliği
    const imgCount = target.imageUrls?.length || (target.imageUrl ? 1 : 0);
    if (imgCount >= 5) {
      checks.push({
        icon: '✅',
        statusClass: 'ok',
        title: this.transloco.translate('research.marketResearch.audit.imgGoodTitle', { count: imgCount }),
        detail: this.transloco.translate('research.marketResearch.audit.imgGoodDetail')
      });
    } else if (imgCount >= 2) {
      checks.push({
        icon: '⚠️',
        statusClass: 'warn',
        title: this.transloco.translate('research.marketResearch.audit.imgMidTitle', { count: imgCount }),
        detail: this.transloco.translate('research.marketResearch.audit.imgMidDetail')
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.imgMidGap', { count: imgCount }));
    } else {
      checks.push({
        icon: '❌',
        statusClass: 'bad',
        title: this.transloco.translate('research.marketResearch.audit.imgLowTitle', { count: imgCount }),
        detail: this.transloco.translate('research.marketResearch.audit.imgLowDetail')
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.imgLowGap'));
    }

    // 4. Açıklama Metni Derinliği
    const descLen = (target.description || '').trim().length;
    if (descLen >= 500) {
      checks.push({
        icon: '✅',
        statusClass: 'ok',
        title: this.transloco.translate('research.marketResearch.audit.descGoodTitle', { len: descLen }),
        detail: this.transloco.translate('research.marketResearch.audit.descGoodDetail')
      });
    } else if (descLen >= 200) {
      checks.push({
        icon: '⚠️',
        statusClass: 'warn',
        title: this.transloco.translate('research.marketResearch.audit.descMidTitle', { len: descLen }),
        detail: this.transloco.translate('research.marketResearch.audit.descMidDetail')
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.descMidGap', { len: descLen }));
    } else {
      checks.push({
        icon: '❌',
        statusClass: 'bad',
        title: this.transloco.translate('research.marketResearch.audit.descLowTitle', { len: descLen }),
        detail: this.transloco.translate('research.marketResearch.audit.descLowDetail')
      });
      gaps.push(this.transloco.translate('research.marketResearch.audit.descLowGap', { len: descLen }));
    }

    // 5. Sosyal Kanıt, Fiyat & Dönüşüm Sinyali
    const sales = target.estimatedMonthlySales || 0;
    const favs = target.favorites || 0;
    if (sales >= 20 || favs >= 80) {
      checks.push({
        icon: '✅',
        statusClass: 'ok',
        title: this.transloco.translate('research.marketResearch.audit.demandTitle', { sales, favs }),
        detail: this.transloco.translate('research.marketResearch.audit.demandGoodDetail', {
          cvr: target.conversionRateEst || 2.5,
          rating: target.reviewAverage || 4.8,
          reviews: target.reviewCount || 0
        })
      });
    } else {
      checks.push({
        icon: '⚠️',
        statusClass: 'warn',
        title: this.transloco.translate('research.marketResearch.audit.demandTitle', { sales, favs }),
        detail: this.transloco.translate('research.marketResearch.audit.demandLowDetail', {
          price: target.priceUsd.toFixed(2),
          avgPrice: this.avgPriceUsd.toFixed(2)
        })
      });
    }

    if (target.priceUsd > this.avgPriceUsd * 1.15 && this.avgPriceUsd > 0) {
      gaps.push(this.transloco.translate('research.marketResearch.audit.priceGap', {
        avgPrice: this.avgPriceUsd.toFixed(2),
        price: target.priceUsd.toFixed(2),
        suggested: (this.avgPriceUsd * 0.95).toFixed(2)
      }));
    }

    const missingGold = this.getMissingGoldTags();
    if (missingGold.length > 0) {
      gaps.push(this.transloco.translate('research.marketResearch.audit.missingGoldGap', {
        tags: missingGold.slice(0, 4).map(t => '"' + t + '"').join(', ')
      }));
    }

    const totalScore = Math.round((target.seoScore * 0.55) + (target.marketScore * 0.45));
    let grade = 'C';
    let gradeClass: 'high' | 'mid' | 'low' = 'mid';
    if (totalScore >= 90) { grade = 'A+'; gradeClass = 'high'; }
    else if (totalScore >= 82) { grade = 'A'; gradeClass = 'high'; }
    else if (totalScore >= 70) { grade = 'B'; gradeClass = 'mid'; }
    else if (totalScore >= 58) { grade = 'C'; gradeClass = 'mid'; }
    else { grade = 'D'; gradeClass = 'low'; }

    return {
      totalScore,
      grade,
      gradeClass,
      checks,
      competitorGaps: gaps
    };
  }

  // ==========================================
  // 12 MASAÜSTÜ EYLEM BUTONU İŞLEMLERİ
  // ==========================================

  // 1. 🚀 Taslağa Klonla -> FastCreatorComponent
  cloneSelectedListing(): void {
    if (!this.selectedItem) return;
    const item = this.selectedItem;
    const cloned: ClonedMarketListing = {
      id: item.id,
      title: item.title,
      priceUsd: item.priceUsd,
      tags: [...item.tags],
      description: item.description,
      imageUrl: item.imageUrl,
      imageUrls: (item.imageUrls && item.imageUrls.length > 0)
        ? [...item.imageUrls]
        : (item.imageUrl ? [item.imageUrl] : []),
      shopName: item.shopName,
      seoScore: item.seoScore,
      marketScore: item.marketScore,
      taxonomyId: item.taxonomyId,
      sourceListingUrl: `https://www.etsy.com/listing/${item.id}`
    };

    this.etsyApi.getCompetitorListingInventory(item.id).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: async (inv) => {
        if (inv && inv.hasVariations) {
          this.applyInventory(cloned, inv);
          this.finalizeMarketClone(cloned, item.id);
          return;
        }

        const extInv = await this.extensionBridge.fetchListingVariationsViaExtension(
          item.id,
          cloned.sourceListingUrl || `https://www.etsy.com/listing/${item.id}`
        );
        if (extInv && extInv.hasVariations) {
          this.applyInventory(cloned, extInv);
          this.finalizeMarketClone(cloned, item.id);
          return;
        }

        cloned.variationWarning = inv?.warningMessage || this.transloco.translate('research.marketResearch.messages.variationWarningApi');
        this.finalizeMarketClone(cloned, item.id);
      },
      error: async () => {
        const extInv = await this.extensionBridge.fetchListingVariationsViaExtension(
          item.id,
          cloned.sourceListingUrl || `https://www.etsy.com/listing/${item.id}`
        );
        if (extInv && extInv.hasVariations) {
          this.applyInventory(cloned, extInv);
          this.finalizeMarketClone(cloned, item.id);
          return;
        }

        cloned.variationWarning = this.transloco.translate('research.marketResearch.messages.variationWarningError');
        this.finalizeMarketClone(cloned, item.id);
      }
    });
  }

  private applyInventory(cloned: ClonedMarketListing, inv: any): void {
    cloned.hasVariations = true;
    cloned.varType1 = inv.varType1;
    cloned.varValues1 = inv.varValues1;
    cloned.enableVar2 = inv.enableVar2;
    cloned.varType2 = inv.varType2;
    cloned.varValues2 = inv.varValues2;
    if (inv.offerings && inv.offerings.length > 0) {
      cloned.variationRows = inv.offerings.map((o: any) => ({
        key: o.key,
        price: o.price,
        quantity: o.quantity,
        active: o.active
      }));
    }
  }

  private finalizeMarketClone(cloned: ClonedMarketListing, listingId: number): void {
    this.aiService.setClonedListing(cloned);
    const varText = (cloned.variationRows && cloned.variationRows.length > 0)
      ? this.transloco.translate('research.marketResearch.messages.variationSuffix', { count: cloned.variationRows.length })
      : '';
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.clonedToCreator', { id: listingId, varText }));
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.router.navigate(['/listings/fast-creator']);
    }, 350);
  }

  // 2. ✨ AI Optimizasyon
  optimizeWithAi(): void {
    if (!this.selectedItem) return;
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.aiOptimizeStarting', {
      badge: this.aiService.activeBadgeText(),
      id: this.selectedItem.id
    }));
    this.cloneSelectedListing();
  }

  // 3. 📌 Takibe Ekle (VDS SQLite Persistence)
  trackSelectedListing(): void {
    if (!this.selectedItem) return;
    const item = this.selectedItem;
    const payload = {
      listingId: String(item.id),
      title: item.title,
      priceUsd: item.priceUsd,
      dailyViews: Math.round(item.views / 30),
      dailyFavorites: Math.round(item.favorites / 30),
      dailyOrders: Math.round((item.shopSales || 100) / 100),
      currentRank: item.listingRank || 1,
      snapshotDate: new Date().toISOString()
    };
    this.etsyApi.saveTrackingCapture(payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.trackedVds', {
          id: item.id,
          title: item.title.slice(0, 25)
        }));
      },
      error: () => {
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.trackedFallback', {
          id: item.id,
          title: item.title.slice(0, 25)
        }));
      }
    });
  }

  // 4. 🔍 Kelime Analizi
  openKeywordAnalysisModal(): void {
    if (!this.selectedItem) return;
    this.showKeywordModal = true;
  }

  isTagOwnedByItem(tag: string): boolean {
    if (!this.selectedItem) return false;
    const lower = tag.toLowerCase().trim();
    return this.selectedItem.tags.some(t => t.toLowerCase().trim() === lower);
  }

  getMissingGoldTags(): string[] {
    if (!this.selectedItem) return [];
    return this.topTags
      .slice(0, 10)
      .map(t => t.tag)
      .filter(tag => !this.isTagOwnedByItem(tag));
  }

  copyMissingGoldTags(): void {
    if (!this.selectedItem) return;
    const missing = this.getMissingGoldTags();
    if (missing.length === 0) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.allGoldTagsOwned'));
      return;
    }
    navigator.clipboard.writeText(missing.join(', '));
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.missingGoldCopied', { count: missing.length }));
  }

  // 5. 🕵️ Rakip Analizi
  openCompetitorAnalysisModal(): void {
    if (!this.selectedItem) return;
    const item = this.selectedItem;
    try {
      const storageKey = 'etsy_competitor_shops_v1';
      const existingRaw = localStorage.getItem(storageKey);
      const list: any[] = existingRaw ? (JSON.parse(existingRaw) || []) : [];
      const shopEntry = {
        shopName: item.shopName,
        niche: this.searchKeyword || this.transloco.translate('research.marketResearch.messages.defaultNiche'),
        sales30d: item.estimatedMonthlySales || Math.max(1, Math.round((item.shopSales || 0) / 24)),
        revenueEstUsd: item.estimatedMonthlyRevenue || Math.round((item.estimatedMonthlySales || 1) * item.priceUsd),
        activeListings: this.items.filter(x => x.shopName === item.shopName).length || 1,
        topItemTitle: item.title,
        topItemPrice: item.priceUsd,
        topItemTags: item.tags || []
      };
      const idx = list.findIndex(s => (s.shopName || '').toLowerCase() === item.shopName.toLowerCase());
      if (idx >= 0) {
        list[idx] = shopEntry;
      } else {
        list.unshift(shopEntry);
      }
      localStorage.setItem(storageKey, JSON.stringify(list));
    } catch {
      // localStorage yazımı başarısız olsa da yönlendirme devam eder
    }
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.openingCompetitor', { shopName: item.shopName }));
    this.router.navigate(['/research/competitor'], { queryParams: { shop: item.shopName } });
  }

  // 6. 🏪 Mağaza Aç
  openShopUrl(): void {
    if (this.selectedItem?.shopUrl) {
      window.open(this.selectedItem.shopUrl, '_blank');
    }
  }

  // 7. 🩺 Sağlık Skoru
  openHealthScoreModal(): void {
    this.showHealthModal = true;
  }

  // 8. 🏷️ Tagleri Kopyala
  copySelectedTags(): void {
    if (this.selectedItem) {
      navigator.clipboard.writeText(this.selectedItem.tags.join(', '));
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.selectedTagsCopied', { count: this.selectedItem.tags.length }));
    }
  }

  // 9. 📝 Başlığı Kopyala
  copySelectedTitle(): void {
    if (this.selectedItem) {
      navigator.clipboard.writeText(this.selectedItem.title);
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.titleCopied'));
    }
  }

  // 10. 🌐 Etsy'de Aç
  openEtsyListing(item?: MarketItem): void {
    const itm = item || this.selectedItem;
    if (itm?.listingUrl) {
      window.open(itm.listingUrl, '_blank');
    }
  }

  // 11. 📊 CSV Aktar
  exportCsv(): void {
    if (this.displayItems.length === 0) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.exportNoData'));
      return;
    }
    const headers = 'Sira;ListingId;Baslik;Fiyat_USD;Magaza;Magaza_Satisi;Aylik_Tahmini_Satis;Aylik_Tahmini_Ciro_USD;Favori;Goruntulenme;SEO_Puani;Pazar_Puani;Tagler\n';
    const rows = this.displayItems.map(i => 
      `${i.listingRank};"${i.id}";"${i.title.replace(/"/g, '""')}";${i.priceUsd};"${i.shopName}";${i.shopSales};${i.estimatedMonthlySales || 0};${i.estimatedMonthlyRevenue || 0};${i.favorites};${i.views};${i.seoScore};${i.marketScore};"${i.tags.join(', ')}"`
    ).join('\n');
    
    const blob = new Blob([headers + rows], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `Etsy_Pazar_Arastirmasi_${new Date().toISOString().slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(url);
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.csvExported'));
  }

  // 12. 🔗 Linki Kopyala
  copyListingLink(): void {
    if (this.selectedItem) {
      navigator.clipboard.writeText(this.selectedItem.listingUrl);
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.linkCopied', { url: this.selectedItem.listingUrl }));
    }
  }

  sendToImageStudio(): void {
    if (this.selectedItem) {
      const activeImg = this.selectedItem.imageUrls[this.currentImageIndex] || this.selectedItem.imageUrl || '';
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.sendingToStudio'));
      this.router.navigate(['/ai-studio'], {
        queryParams: {
          imageUrl: activeImg,
          title: this.selectedItem.title,
          listingId: this.selectedItem.id
        }
      });
    }
  }

  openImageZoom(item: MarketItem, ev: MouseEvent): void {
    ev.stopPropagation();
    if (!item.imageUrl) return;
    window.open(item.imageUrl, '_blank');
  }

  copyAllTopTags(): void {
    if (this.topTags && this.topTags.length > 0) {
      const tagList = this.topTags.map(t => t.tag).join(', ');
      navigator.clipboard.writeText(tagList);
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.topTagsCopied', { count: this.topTags.length }));
      return;
    }
    const allTags = Array.from(new Set(this.items.flatMap(i => i.tags))).slice(0, 13);
    if (allTags.length === 0) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.noTagsToCopy'));
      return;
    }
    navigator.clipboard.writeText(allTags.join(', '));
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.top13CommonCopied'));
  }

  generateAiMarketReport(): void {
    if (!this.hasResults) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.searchFirstReport'));
      return;
    }
    this.isGeneratingReport = true;
    const kw = this.searchKeyword.trim() || this.transloco.translate('research.marketResearch.messages.defaultTrendKeyword');
    const topCompetitorTitles = this.items.slice(0, 6).map(i => i.title);
    const topTagList = (this.topTags && this.topTags.length > 0)
      ? this.topTags.slice(0, 15).map(t => t.tag)
      : Array.from(new Set(this.items.flatMap(i => i.tags))).slice(0, 15);

    this.etsyApi.generateMarketAiReport({
      keyword: kw,
      averagePrice: this.avgPriceUsd,
      minPrice: this.minPriceUsd,
      maxPrice: this.maxPriceUsd,
      medianPrice: this.medianPriceUsd,
      averageFavorites: this.avgFavorites,
      averageViews: this.avgViews,
      opportunityScore: this.opportunityScore,
      totalEstimatedMarketRevenue: this.totalEstimatedMarketRevenue,
      uniqueShopCount: this.uniqueShopCount,
      totalListings: this.items.length,
      topShopName: this.topShopName || '-',
      topShopSales: this.topShopSales || 0,
      topCompetitorTitles,
      topTags: topTagList,
      apiKey: this.aiService.getActiveApiKey() || undefined,
      model: this.aiService.activeModelName(),
      provider: this.aiService.activeProvider()
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isGeneratingReport = false;
        this.aiReport = res.reportHtml;
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.reportReady', { keyword: kw }));
      },
      error: (err) => {
        this.isGeneratingReport = false;
        const msg = err?.error?.error || err?.message || this.transloco.translate('research.marketResearch.messages.reportError');
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.errorToast', { msg }));
      }
    });
  }

  trackCurrentKeyword(): void {
    const kw = (this.searchKeyword || '').trim();
    if (!kw) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.enterKeywordTrack'));
      return;
    }

    this.isTrackingKeyword = true;
    this.etsyApi.trackMarketKeyword(kw).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.isTrackingKeyword = false;
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.keywordTracked', { keyword: kw }));
        if (this.showTrackingModal) {
          this.loadTrackedKeywords();
        }
      },
      error: (err) => {
        this.isTrackingKeyword = false;
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.trackSaveError', {
          msg: err?.error?.error || err?.message || this.transloco.translate('research.marketResearch.messages.serverError')
        }));
      }
    });
  }

  openTrackingModal(): void {
    this.showTrackingModal = true;
    this.loadTrackedKeywords();
  }

  loadTrackedKeywords(): void {
    this.isLoadingTracked = true;
    this.etsyApi.getTrackedMarketKeywords().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (list) => {
        this.isLoadingTracked = false;
        this.trackedKeywords = list || [];
      },
      error: () => {
        this.isLoadingTracked = false;
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.trackedLoadError'));
      }
    });
  }

  refreshTrackedKeyword(keyword: string): void {
    this.etsyApi.trackMarketKeyword(keyword).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.snapshotRefreshed', { keyword }));
        this.loadTrackedKeywords();
      },
      error: () => this.showToastMsg(this.transloco.translate('research.marketResearch.messages.snapshotRefreshError'))
    });
  }

  deleteTrackedKeyword(keyword: string): void {
    if (!confirm(this.transloco.translate('research.marketResearch.messages.confirmDeleteTracked', { keyword }))) {
      return;
    }

    this.etsyApi.deleteTrackedMarketKeyword(keyword).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.trackedKeywords = this.trackedKeywords.filter(t => t.item.displayName !== keyword);
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.trackedDeleted', { keyword }));
      },
      error: () => this.showToastMsg(this.transloco.translate('research.marketResearch.messages.deleteFailed'))
    });
  }

  applyTrackedKeyword(keyword: string): void {
    this.searchKeyword = keyword;
    this.showTrackingModal = false;
    this.onSearch();
  }

  formatTrackedDate(iso?: string | null): string {
    return this.localeFormat.formatDateTime(iso, { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
  }

  getDelta(curr?: number | null, prev?: number | null): string {
    if (curr === null || curr === undefined || prev === null || prev === undefined) return '';
    const diff = curr - prev;
    if (Math.abs(diff) < 0.005) return '±0';
    const s = Math.abs(diff);
    const txt = Number.isInteger(curr) && Number.isInteger(prev) ? s.toFixed(0) : s.toFixed(2);
    return diff > 0 ? '▲ +' + txt : '▼ −' + txt;
  }

  deltaClass(curr?: number | null, prev?: number | null): string {
    if (curr === null || curr === undefined || prev === null || prev === undefined) return '';
    const diff = curr - prev;
    if (Math.abs(diff) < 0.005) return '';
    return diff > 0 ? 'delta-up' : 'delta-down';
  }

  openCompareModal(): void {
    this.showCompareModal = true;
  }

  closeCompareModal(): void {
    this.showCompareModal = false;
  }

  runComparison(): void {
    const kws = (this.compareInput || '')
      .split(/[,\n;]+/)
      .map(k => k.trim())
      .filter(k => k.length > 0);
    const unique = Array.from(new Set(kws)).slice(0, 4);
    if (unique.length < 2) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.compareMinTwo'));
      return;
    }

    this.isComparing = true;
    this.compareResults = [];
    forkJoin(
      unique.map(k =>
        this.etsyApi.searchMarket(k, 25, 'market_score').pipe(
          map((res): CompareResult => ({ keyword: k, ok: true, res, error: '' })),
          catchError(err => of<CompareResult>({
            keyword: k,
            ok: false,
            res: null,
            error: err?.error?.error || err?.message || this.transloco.translate('research.marketResearch.messages.compareFetchError')
          }))
        )
      )
    ).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe(results => {
      this.isComparing = false;
      this.compareResults = results;
      const failCount = results.filter(r => !r.ok).length;
      this.showToastMsg(failCount === 0
        ? this.transloco.translate('research.marketResearch.messages.compareDone', { count: results.length })
        : this.transloco.translate('research.marketResearch.messages.compareDonePartial', { failed: failCount }));
    });
  }

  applyKeywordFromCompare(keyword: string): void {
    this.searchKeyword = keyword;
    this.showCompareModal = false;
    this.onSearch();
  }

  get compareRows(): { label: string; values: string[] }[] {
    const rs = this.compareResults;
    if (rs.length === 0) return [];
    const fmtInt = (n?: number | null) => this.localeFormat.formatInteger(n);
    const fmtUsd = (n?: number | null, d: number = 2) => (n === null || n === undefined) ? '—' : '$' + this.localeFormat.formatNumber(Number(n), { minimumFractionDigits: d, maximumFractionDigits: d });
    const cell = (fn: (r: CompareResult) => string) => rs.map(r => (r.ok && r.res) ? fn(r) : '—');
    const unitsSuffix = this.transloco.translate('research.marketResearch.compareModal.unitsSuffix');

    return [
      { label: this.transloco.translate('research.marketResearch.compareModal.rowTotalListings'), values: cell(r => fmtInt(r.res!.total)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowSampleSize'), values: cell(r => fmtInt(r.res!.kpis.totalListings)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowAvgPrice'), values: cell(r => fmtUsd(r.res!.kpis.averagePrice)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowPriceRange'), values: cell(r => fmtUsd(r.res!.kpis.minPrice) + ' – ' + fmtUsd(r.res!.kpis.maxPrice)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowAvgFavorites'), values: cell(r => fmtInt(r.res!.kpis.averageFavorites)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowOpportunityScore'), values: cell(r => '%' + Math.round(r.res!.kpis.opportunityScore)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowAvgMonthlySales'), values: cell(r => fmtInt(r.res!.kpis.averageEstimatedMonthlySales) + unitsSuffix) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowEstMarketRevenue'), values: cell(r => fmtUsd(r.res!.kpis.totalEstimatedMarketRevenue, 0)) },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowTopShop'), values: cell(r => r.res!.kpis.topShopName || '—') },
      { label: this.transloco.translate('research.marketResearch.compareModal.rowTop3Tags'), values: cell(r => (r.res!.kpis.topTags || []).slice(0, 3).map(t => t.tag).join(' • ') || '—') }
    ];
  }

  private showToastMsg(msg: string): void {
    this.toastMessage = msg;
    scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.toastMessage === msg) this.toastMessage = '';
    }, 2800);
  }

  // ==========================================
  // FAZ 2: ERANK & MARMALEAD ETİKET MATRİSİ METODLARI
  // ==========================================

  getFilteredTags(): MarketTagFrequencyDto[] {
    if (!this.tagSearchQuery || !this.tagSearchQuery.trim()) {
      return this.topTags;
    }
    const q = this.tagSearchQuery.toLowerCase().trim();
    return this.topTags.filter(t => t.tag.toLowerCase().includes(q));
  }

  isTagSelected(tag: string): boolean {
    return this.selectedTagsSet.has(tag);
  }

  toggleTagSelection(tag: string): void {
    if (this.selectedTagsSet.has(tag)) {
      this.selectedTagsSet.delete(tag);
    } else {
      if (this.selectedTagsSet.size >= 13) {
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.max13Tags'));
        return;
      }
      this.selectedTagsSet.add(tag);
    }
  }

  selectAllTop13Tags(): void {
    this.selectedTagsSet.clear();
    const top13 = this.topTags.slice(0, 13);
    top13.forEach(t => this.selectedTagsSet.add(t.tag));
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.top13Selected', { count: top13.length }));
  }

  clearSelectedTags(): void {
    this.selectedTagsSet.clear();
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.selectedTagsCleared'));
  }

  getSelectedCount(): number {
    return this.selectedTagsSet.size;
  }

  isAllFilteredSelected(): boolean {
    const filtered = this.getFilteredTags();
    if (filtered.length === 0) return false;
    return filtered.every(t => this.selectedTagsSet.has(t.tag));
  }

  toggleSelectAllFiltered(): void {
    const filtered = this.getFilteredTags();
    if (this.isAllFilteredSelected()) {
      filtered.forEach(t => this.selectedTagsSet.delete(t.tag));
    } else {
      for (const t of filtered) {
        if (this.selectedTagsSet.size >= 13) break;
        this.selectedTagsSet.add(t.tag);
      }
      if (this.selectedTagsSet.size >= 13) {
        this.showToastMsg(this.transloco.translate('research.marketResearch.messages.max13Reached'));
      }
    }
  }

  copySingleTag(tag: string, ev?: MouseEvent): void {
    if (ev) ev.stopPropagation();
    navigator.clipboard.writeText(tag);
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.singleTagCopied', { tag }));
  }

  copySelectedTagsToClipboard(): void {
    if (this.selectedTagsSet.size === 0) return;
    const tagsArr = Array.from(this.selectedTagsSet);
    navigator.clipboard.writeText(tagsArr.join(', '));
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.selectedMatrixTagsCopied', { count: tagsArr.length }));
  }

  sendSelectedTagsToFastCreator(): void {
    const selected = Array.from(this.selectedTagsSet);
    if (selected.length === 0) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.selectAtLeastOneTag'));
      return;
    }
    const base = this.selectedItem || this.items[0];
    if (!base) {
      this.showToastMsg(this.transloco.translate('research.marketResearch.messages.selectListingForTags'));
      return;
    }
    const cloned: ClonedMarketListing = {
      id: base.id,
      title: base.title,
      priceUsd: base.priceUsd,
      tags: [...selected],
      description: base.description,
      imageUrl: base.imageUrl,
      imageUrls: (base.imageUrls && base.imageUrls.length > 0)
        ? [...base.imageUrls]
        : (base.imageUrl ? [base.imageUrl] : []),
      shopName: base.shopName,
      seoScore: base.seoScore,
      marketScore: base.marketScore
    };
    this.aiService.setClonedListing(cloned);
    this.showToastMsg(this.transloco.translate('research.marketResearch.messages.tagsSentToCreator', { count: selected.length }));
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.router.navigate(['/listings/fast-creator']);
    }, 500);
  }

  getAvgTagLength(): number {
    if (this.topTags.length === 0) return 0;
    const totalChars = this.topTags.reduce((acc, t) => acc + (t.charLength || t.tag.length), 0);
    return totalChars / this.topTags.length;
  }

  getLongTailRatio(): number {
    if (this.topTags.length === 0) return 0;
    const longTails = this.topTags.filter(t => t.isLongTail || t.wordCount >= 2).length;
    return (longTails / this.topTags.length) * 100;
  }

  getCompetitionBadgeClass(level: string): string {
    switch (level?.toLowerCase()) {
      case 'düşük': return 'marmameter-low';
      case 'yüksek': return 'marmameter-high';
      default: return 'marmameter-mid';
    }
  }
}
