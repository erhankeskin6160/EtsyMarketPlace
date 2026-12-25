import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, DestroyRef, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { LocaleFormatService } from '../../core/i18n/locale-format.service';
import {
  EtsyApiService,
  CompetitorShopAnalysisDto,
  CompetitorListingDto,
  SeasonalTrendItemDto,
  AiLqsImprovementCommandDto,
  AiLqsImprovementResultDto,
  CompetitorListingInventoryDto
} from '../../core/services/etsy-api.service';
import { AiSettingsService, ClonedMarketListing } from '../../core/services/ai-settings.service';
import { ExtensionBridgeService } from '../../core/services/extension-bridge.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

const COMPETITOR_STORAGE_KEY = 'etsy_competitor_shops_v2';

export interface WatchedCompetitorShop {
  shopName: string;
  shopUrl: string;
  totalSalesCount: number;
  prevTotalSalesCount?: number;
  estimatedMonthlySales: number;
  estimatedMonthlyRevenueUsd: number;
  prevEstimatedMonthlyRevenueUsd?: number;
  activeListingsCount: number;
  prevActiveListingsCount?: number;
  averagePriceUsd: number;
  competitorStrengthScore: number;
  averageLqsGrade: string;
  topItemTitle: string;
  topItemPrice: number;
  topItemTags: string[];
  lastAnalyzedAt: string;
}

export interface LqsAuditCheck {
  icon: '✅' | '⚠️' | '❌';
  label: string;
  detail: string;
  passed: boolean;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-competitor-spy',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('research')],
  templateUrl: './competitor-spy.component.html',
  styleUrls: ['./competitor-spy.component.css']
})
export class CompetitorSpyComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private extensionBridge = inject(ExtensionBridgeService);
  private transloco = inject(TranslocoService);
  private localeFormat = inject(LocaleFormatService);
  activeMainTab: 'competitor' | 'seasonal' = 'competitor';
  activeIntelTab: 'tags' | 'gap' | 'lqs' = 'tags';
  activeProductDetailTab: 'description' | 'tags' | 'ai-doctor' = 'description';

  isImprovingLqs = false;
  cloningListingId: number | null = null;
  lqsImprovementResult: AiLqsImprovementResultDto | null = null;

  get activeAiModelBadge(): string {
    return this.aiSettings.activeBadgeTextClean();
  }

  shopQueryInput = '';
  sampleLimit = 50;
  isAnalyzing = false;
  errorMessage = '';
  toastMessage = '';

  analysisResult: CompetitorShopAnalysisDto | null = null;
  listings: CompetitorListingDto[] = [];
  filteredListings: CompetitorListingDto[] = [];
  selectedListing: CompetitorListingDto | null = null;
  activeImageIndex = 0;

  lightboxListing: CompetitorListingDto | null = null;
  lightboxIndex = 0;

  listingSearchText = '';
  priceBandFilter: 'all' | 'under30' | '30to75' | 'over75' = 'all';
  listingSortBy: 'revenue' | 'sales' | 'favorites' | 'views' | 'lqs' | 'price_desc' | 'price_asc' = 'revenue';

  watchedShops: WatchedCompetitorShop[] = [];
  seasonalTrends: SeasonalTrendItemDto[] = [];

  constructor(
    public etsyApi: EtsyApiService,
    private aiSettings: AiSettingsService,
    private route: ActivatedRoute,
    private router: Router
  ) {}

  ngOnInit(): void {
    this.loadWatchedShops();
    this.loadSeasonalTrends();

    this.route.queryParams.pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe(params => {
      const targetShop = (params['shop'] || '').trim();
      if (targetShop) {
        this.shopQueryInput = targetShop;
        this.analyzeShop(targetShop);
      } else if (this.watchedShops.length > 0 && !this.analysisResult) {
        this.shopQueryInput = this.watchedShops[0].shopName;
      }
    });
  }

  get usdTryRate(): number {
    return this.etsyApi.exchangeRate() || 38;
  }

  analyzeShop(overrideQuery?: string): void {
    const query = (overrideQuery ?? this.shopQueryInput ?? '').trim();
    if (!query) {
      this.showToast(this.transloco.translate('research.competitorSpy.messages.enterShopQuery'));
      return;
    }

    this.shopQueryInput = query;
    this.isAnalyzing = true;
    this.errorMessage = '';

    this.etsyApi.analyzeCompetitorShop(query, this.sampleLimit).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isAnalyzing = false;
        this.analysisResult = res;

        if (!res.found) {
          this.errorMessage = res.errorMessage || this.transloco.translate('research.competitorSpy.messages.shopNotFound', { query });
          this.listings = [];
          this.filteredListings = [];
          this.selectedListing = null;
          return;
        }

        const isListingUrl = /etsy\.com\/(?:[a-z]{2}(?:-[a-z]{2})?\/)?listing\/(\d+)/i.test(query);
        if (isListingUrl && res.shop && res.shop.shopName) {
          this.shopQueryInput = res.shop.shopName;
          this.showToast(this.transloco.translate('research.competitorSpy.messages.shopDetectedFromUrl', {
            shopName: res.shop.shopName,
            sales: this.localeFormat.formatInteger(res.shop.totalSalesCount || 0)
          }));
        }

        this.listings = res.listings || [];
        this.applyListingFilters();
        this.selectListing(this.filteredListings.length > 0 ? this.filteredListings[0] : null);

        // Eğer takip listesinde varsa otomatik snapshot güncelle
        const existingIdx = this.watchedShops.findIndex(
          w => w.shopName.toLowerCase() === res.shop.shopName.toLowerCase()
        );
        if (existingIdx >= 0) {
          this.upsertWatchlistFromAnalysis(res, false);
        }
      },
      error: (err) => {
        this.isAnalyzing = false;
        this.errorMessage = err?.error?.error || err?.message || this.transloco.translate('research.competitorSpy.messages.analyzeError');
      }
    });
  }

  applyListingFilters(): void {
    let list = [...this.listings];

    const q = (this.listingSearchText || '').trim().toLowerCase();
    if (q) {
      list = list.filter(item =>
        item.title.toLowerCase().includes(q) ||
        (item.tags || []).some(t => t.toLowerCase().includes(q))
      );
    }

    if (this.priceBandFilter === 'under30') {
      list = list.filter(i => i.priceUsd < 30);
    } else if (this.priceBandFilter === '30to75') {
      list = list.filter(i => i.priceUsd >= 30 && i.priceUsd <= 75);
    } else if (this.priceBandFilter === 'over75') {
      list = list.filter(i => i.priceUsd > 75);
    }

    list.sort((a, b) => {
      switch (this.listingSortBy) {
        case 'sales': return b.estimatedMonthlySales - a.estimatedMonthlySales;
        case 'favorites': return b.favorites - a.favorites;
        case 'views': return b.views - a.views;
        case 'lqs': return b.lqsScore - a.lqsScore;
        case 'price_desc': return b.priceUsd - a.priceUsd;
        case 'price_asc': return a.priceUsd - b.priceUsd;
        case 'revenue':
        default:
          return b.estimatedMonthlyRevenueUsd - a.estimatedMonthlyRevenueUsd;
      }
    });

    this.filteredListings = list;
    if (this.selectedListing && !this.filteredListings.some(x => x.listingId === this.selectedListing?.listingId)) {
      this.selectListing(this.filteredListings[0] || null);
    }
  }

  selectListing(item: CompetitorListingDto | null): void {
    this.selectedListing = item;
    this.activeImageIndex = 0;
    this.lqsImprovementResult = null;
    this.isImprovingLqs = false;
  }

  getItemImages(item: CompetitorListingDto | null): string[] {
    if (!item) return [];
    if (item.imageUrls && item.imageUrls.length > 0) {
      return item.imageUrls;
    }
    return item.imageUrl ? [item.imageUrl] : [];
  }

  getPrimaryImage(item: CompetitorListingDto): string {
    const imgs = this.getItemImages(item);
    return imgs.length > 0 ? imgs[0] : '';
  }

  getActiveImageUrl(item: CompetitorListingDto): string {
    const imgs = this.getItemImages(item);
    if (imgs.length === 0) return '';
    const idx = Math.min(Math.max(0, this.activeImageIndex), imgs.length - 1);
    return imgs[idx];
  }

  setActiveImage(idx: number): void {
    this.activeImageIndex = idx;
  }

  prevImage(item: CompetitorListingDto, ev: MouseEvent): void {
    ev.stopPropagation();
    const imgs = this.getItemImages(item);
    if (imgs.length <= 1) return;
    this.activeImageIndex = (this.activeImageIndex - 1 + imgs.length) % imgs.length;
  }

  nextImage(item: CompetitorListingDto, ev: MouseEvent): void {
    ev.stopPropagation();
    const imgs = this.getItemImages(item);
    if (imgs.length <= 1) return;
    this.activeImageIndex = (this.activeImageIndex + 1) % imgs.length;
  }

  openLightbox(item: CompetitorListingDto, index: number, ev?: MouseEvent): void {
    if (ev) ev.stopPropagation();
    const imgs = this.getItemImages(item);
    if (imgs.length === 0) return;
    this.lightboxListing = item;
    this.lightboxIndex = Math.min(Math.max(0, index), imgs.length - 1);
  }

  closeLightbox(): void {
    this.lightboxListing = null;
  }

  prevLightboxImage(): void {
    if (!this.lightboxListing) return;
    const imgs = this.getItemImages(this.lightboxListing);
    if (imgs.length <= 1) return;
    this.lightboxIndex = (this.lightboxIndex - 1 + imgs.length) % imgs.length;
  }

  nextLightboxImage(): void {
    if (!this.lightboxListing) return;
    const imgs = this.getItemImages(this.lightboxListing);
    if (imgs.length <= 1) return;
    this.lightboxIndex = (this.lightboxIndex + 1) % imgs.length;
  }

  openListingOnEtsy(item: CompetitorListingDto): void {
    const url = item.listingUrl || (item.listingId > 0 ? `https://www.etsy.com/listing/${item.listingId}` : '');
    if (url) {
      window.open(url, '_blank', 'noopener');
    }
  }

  copyDescription(desc: string): void {
    if (!desc) return;
    navigator.clipboard.writeText(desc);
    this.showToast(this.transloco.translate('research.competitorSpy.messages.descriptionCopied'));
  }

  saveCurrentShopToWatchlist(): void {
    if (!this.analysisResult?.found) return;
    this.upsertWatchlistFromAnalysis(this.analysisResult, true);
  }

  private upsertWatchlistFromAnalysis(res: CompetitorShopAnalysisDto, notify: boolean): void {
    const shop = res.shop;
    const topItem = (res.listings && res.listings.length > 0) ? res.listings[0] : null;
    const idx = this.watchedShops.findIndex(w => w.shopName.toLowerCase() === shop.shopName.toLowerCase());
    const prev = idx >= 0 ? this.watchedShops[idx] : undefined;

    const updated: WatchedCompetitorShop = {
      shopName: shop.shopName,
      shopUrl: shop.shopUrl,
      totalSalesCount: shop.totalSalesCount,
      prevTotalSalesCount: prev ? prev.totalSalesCount : shop.totalSalesCount,
      estimatedMonthlySales: shop.estimatedMonthlySales,
      estimatedMonthlyRevenueUsd: shop.estimatedMonthlyRevenueUsd,
      prevEstimatedMonthlyRevenueUsd: prev ? prev.estimatedMonthlyRevenueUsd : shop.estimatedMonthlyRevenueUsd,
      activeListingsCount: shop.activeListingsCount,
      prevActiveListingsCount: prev ? prev.activeListingsCount : shop.activeListingsCount,
      averagePriceUsd: shop.averagePriceUsd,
      competitorStrengthScore: shop.competitorStrengthScore,
      averageLqsGrade: shop.averageLqsGrade,
      topItemTitle: topItem?.title || '',
      topItemPrice: topItem?.priceUsd || 0,
      topItemTags: topItem?.tags || [],
      lastAnalyzedAt: new Date().toISOString()
    };

    if (idx >= 0) {
      this.watchedShops[idx] = updated;
    } else {
      this.watchedShops.unshift(updated);
    }

    this.saveWatchedShops();

    // Sunucu SQLite takip tablosuna da senkronize et
    this.etsyApi.saveTrackingCapture({
      entityType: 2, // Shop
      externalKey: shop.shopName.toLowerCase(),
      displayName: shop.shopName,
      url: shop.shopUrl,
      price: shop.averagePriceUsd,
      currencyCode: 'USD',
      favorites: shop.totalSalesCount,
      opportunityScore: shop.competitorStrengthScore,
      resultCount: shop.activeListingsCount,
      sampleSize: res.listings?.length || 0
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({ error: () => {} });

    if (notify) {
      this.showToast(this.transloco.translate('research.competitorSpy.messages.watchlistSaved', { shopName: shop.shopName }));
    }
  }

  selectWatchedShop(w: WatchedCompetitorShop): void {
    this.shopQueryInput = w.shopName;
    this.analyzeShop(w.shopName);
  }

  removeWatchedShop(shopName: string, event: MouseEvent): void {
    event.stopPropagation();
    this.watchedShops = this.watchedShops.filter(s => s.shopName.toLowerCase() !== shopName.toLowerCase());
    this.saveWatchedShops();
    this.showToast(this.transloco.translate('research.competitorSpy.messages.watchlistRemoved', { shopName }));
  }

  private loadWatchedShops(): void {
    try {
      const raw = localStorage.getItem(COMPETITOR_STORAGE_KEY) || localStorage.getItem('etsy_competitor_shops_v1');
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed)) {
          this.watchedShops = parsed.map((p: any) => ({
            shopName: p.shopName || '',
            shopUrl: p.shopUrl || `https://www.etsy.com/shop/${p.shopName}`,
            totalSalesCount: p.totalSalesCount || p.sales30d || 0,
            prevTotalSalesCount: p.prevTotalSalesCount,
            estimatedMonthlySales: p.estimatedMonthlySales || p.sales30d || 0,
            estimatedMonthlyRevenueUsd: p.estimatedMonthlyRevenueUsd || p.revenueEstUsd || 0,
            prevEstimatedMonthlyRevenueUsd: p.prevEstimatedMonthlyRevenueUsd,
            activeListingsCount: p.activeListingsCount || p.activeListings || 0,
            prevActiveListingsCount: p.prevActiveListingsCount,
            averagePriceUsd: p.averagePriceUsd || p.topItemPrice || 0,
            competitorStrengthScore: p.competitorStrengthScore || 50,
            averageLqsGrade: p.averageLqsGrade || 'B',
            topItemTitle: p.topItemTitle || '',
            topItemPrice: p.topItemPrice || 0,
            topItemTags: p.topItemTags || [],
            lastAnalyzedAt: p.lastAnalyzedAt || new Date().toISOString()
          })).filter(x => x.shopName);
        }
      }
    } catch {
      this.watchedShops = [];
    }
  }

  private saveWatchedShops(): void {
    try {
      localStorage.setItem(COMPETITOR_STORAGE_KEY, JSON.stringify(this.watchedShops));
    } catch {}
  }

  getDeltaDiff(curr?: number, prev?: number): number {
    if (curr === undefined || prev === undefined) return 0;
    return Math.round((curr - prev) * 100) / 100;
  }

  formatDelta(curr?: number, prev?: number, isCurrency: boolean = false): string {
    const diff = this.getDeltaDiff(curr, prev);
    if (diff === 0) return '';
    const prefix = diff > 0 ? '▲ +' : '▼ -';
    const absVal = this.localeFormat.formatInteger(Math.abs(diff));
    return isCurrency ? `${prefix}$${absVal}` : `${prefix}${absVal}`;
  }

  cloneListingToFastCreator(item: CompetitorListingDto): void {
    if (this.cloningListingId === item.listingId) return;
    this.cloningListingId = item.listingId;

    const imgs = this.getItemImages(item);
    const cloned: ClonedMarketListing = {
      id: item.listingId,
      title: item.title,
      priceUsd: item.priceUsd,
      tags: [...(item.tags || [])],
      description: item.description || '',
      imageUrl: imgs[0] || item.imageUrl || '',
      imageUrls: [...imgs],
      materials: [...(item.materials || [])],
      shopName: this.analysisResult?.shop?.shopName || '',
      seoScore: item.lqsScore,
      marketScore: item.lqsScore,
      taxonomyId: item.taxonomyId,
      sourceListingUrl: item.listingUrl || `https://www.etsy.com/listing/${item.listingId}`
    };

    this.etsyApi.getCompetitorListingInventory(item.listingId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: async (inv) => {
        const warning = await this.resolveVariationsWithExtensionFallback(item, cloned, inv);
        this.cloningListingId = null;
        this.finishCloning(cloned, item, imgs.length, warning);
      },
      error: async () => {
        const warning = await this.resolveVariationsWithExtensionFallback(item, cloned, null, true);
        this.cloningListingId = null;
        this.finishCloning(cloned, item, imgs.length, warning);
      }
    });
  }

  private async resolveVariationsWithExtensionFallback(
    item: CompetitorListingDto,
    cloned: ClonedMarketListing,
    inv: CompetitorListingInventoryDto | null | undefined,
    isApiError: boolean = false
  ): Promise<string | undefined> {
    if (inv && inv.hasVariations) {
      this.applyInventoryToCloned(cloned, inv);
      return inv.warningMessage;
    }

    const targetUrl = cloned.sourceListingUrl || item.listingUrl || `https://www.etsy.com/listing/${item.listingId}`;
    const extInv = await this.extensionBridge.fetchListingVariationsViaExtension(item.listingId, targetUrl);
    if (extInv && extInv.hasVariations) {
      this.applyInventoryToCloned(cloned, extInv);
      return undefined;
    }

    const bridgeHint = this.extensionBridge.isBridgeDetected()
      ? this.transloco.translate('research.competitorSpy.messages.bridgeDetectedNoVariations')
      : this.transloco.translate('research.competitorSpy.messages.bridgeNotDetected');

    if (isApiError) {
      cloned.variationWarning = this.transloco.translate('research.competitorSpy.messages.variationServiceUnreachable', { hint: bridgeHint });
      return this.transloco.translate('research.competitorSpy.messages.variationServiceFallback');
    }

    cloned.variationWarning = `${inv?.warningMessage || this.transloco.translate('research.competitorSpy.messages.etsyApiNoVariations')} — ${bridgeHint}`;
    return inv?.warningMessage;
  }

  private applyInventoryToCloned(cloned: ClonedMarketListing, inv: CompetitorListingInventoryDto | null | undefined): void {
    if (!inv || !inv.hasVariations) return;

    cloned.hasVariations = true;
    cloned.varType1 = inv.varType1;
    cloned.varValues1 = inv.varValues1;
    cloned.enableVar2 = inv.enableVar2;
    cloned.varType2 = inv.varType2;
    cloned.varValues2 = inv.varValues2;
    if (inv.offerings && inv.offerings.length > 0) {
      cloned.variationRows = inv.offerings.map(o => ({
        key: o.key,
        price: o.price,
        quantity: o.quantity,
        active: o.active
      }));
    }
  }

  private finishCloning(cloned: ClonedMarketListing, item: CompetitorListingDto, imgCount: number, warningMessage?: string): void {
    this.aiSettings.setClonedListing(cloned);
    this._onPushCdr.markForCheck();
    this.closeLightbox();
    const varText = (cloned.variationRows && cloned.variationRows.length > 0)
      ? this.transloco.translate('research.competitorSpy.messages.variationSuffix', { count: cloned.variationRows.length })
      : '';
    const warnSuffix = warningMessage && !varText ? ` (${warningMessage})` : '';
    this.showToast(this.transloco.translate('research.competitorSpy.messages.clonedToCreator', {
      title: item.title.slice(0, 32),
      images: imgCount,
      tags: cloned.tags.length,
      varText,
      warnSuffix
    }));
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.router.navigate(['/listings/fast-creator']);
    }, 250);
  }

  cloneListingWithOptimization(item: CompetitorListingDto, opt: AiLqsImprovementResultDto): void {
    const imgs = this.getItemImages(item);
    const cloned: ClonedMarketListing = {
      id: item.listingId,
      title: opt.optimizedTitle || item.title,
      priceUsd: item.priceUsd,
      tags: [...(opt.optimizedTags && opt.optimizedTags.length > 0 ? opt.optimizedTags : (item.tags || []))],
      description: opt.optimizedDescription || item.description || '',
      imageUrl: imgs[0] || item.imageUrl || '',
      imageUrls: [...imgs],
      materials: [...(opt.suggestedMaterials && opt.suggestedMaterials.length > 0 ? opt.suggestedMaterials : (item.materials || []))],
      shopName: this.analysisResult?.shop?.shopName || '',
      seoScore: opt.targetLqsScore || 100,
      marketScore: opt.targetLqsScore || 100,
      taxonomyId: item.taxonomyId,
      sourceListingUrl: item.listingUrl || `https://www.etsy.com/listing/${item.listingId}`
    };

    if (opt.suggestedVariations && opt.suggestedVariations.length > 0) {
      cloned.hasVariations = true;
      cloned.varType1 = opt.suggestedVariations[0].name;
      cloned.varValues1 = opt.suggestedVariations[0].values.join(', ');
      if (opt.suggestedVariations.length > 1) {
        cloned.enableVar2 = true;
        cloned.varType2 = opt.suggestedVariations[1].name;
        cloned.varValues2 = opt.suggestedVariations[1].values.join(', ');
      }
      if (opt.suggestedOfferings && opt.suggestedOfferings.length > 0) {
        cloned.variationRows = opt.suggestedOfferings.map(o => ({
          key: o.key,
          price: o.price,
          quantity: o.quantity,
          active: o.active
        }));
      }
      this.finalizeOptimizedClone(cloned, imgs.length);
      return;
    }

    // AI varyasyon önermediyse rakibin gerçek varyasyonlarını çek
    this.cloningListingId = item.listingId;
    this.etsyApi.getCompetitorListingInventory(item.listingId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: async (inv) => {
        await this.resolveVariationsWithExtensionFallback(item, cloned, inv);
        this.cloningListingId = null;
        this.finalizeOptimizedClone(cloned, imgs.length);
      },
      error: async () => {
        await this.resolveVariationsWithExtensionFallback(item, cloned, null, true);
        this.cloningListingId = null;
        this.finalizeOptimizedClone(cloned, imgs.length);
      }
    });
  }

  private finalizeOptimizedClone(cloned: ClonedMarketListing, imgCount: number): void {
    this.aiSettings.setClonedListing(cloned);
    this.closeLightbox();
    const varText = (cloned.variationRows && cloned.variationRows.length > 0)
      ? this.transloco.translate('research.competitorSpy.messages.variationSuffix', { count: cloned.variationRows.length })
      : '';
    this.showToast(this.transloco.translate('research.competitorSpy.messages.optimizedClonedToCreator', {
      title: cloned.title.slice(0, 30),
      images: imgCount,
      varText
    }));
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.router.navigate(['/listings/fast-creator']);
    }, 250);
  }

  improveSelectedListingLqs(sel: CompetitorListingDto): void {
    this.isImprovingLqs = true;
    this.activeProductDetailTab = 'ai-doctor';
    const s = this.aiSettings.settings();
    const apiKey = this.aiSettings.getActiveApiKey();
    const cmd: AiLqsImprovementCommandDto = {
      listingId: sel.listingId,
      title: sel.title,
      tags: sel.tags,
      description: sel.description,
      materials: sel.materials,
      priceUsd: sel.priceUsd,
      category: 'Handmade',
      currentLqsScore: sel.lqsScore,
      provider: s.provider,
      apiKey: apiKey,
      model: this.aiSettings.activeModelName()
    };

    this.etsyApi.improveListingLqs(cmd).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isImprovingLqs = false;
        this.lqsImprovementResult = res;
        this.showToast(this.transloco.translate('research.competitorSpy.messages.lqsReady', { provider: res.provider }));
      },
      error: () => {
        this.isImprovingLqs = false;
        this.showToast(this.transloco.translate('research.competitorSpy.messages.lqsError'));
      }
    });
  }

  copyText(text: string, label?: string): void {
    if (!text) return;
    navigator.clipboard.writeText(text);
    const resolvedLabel = label || this.transloco.translate('research.competitorSpy.inspector.defaultCopyLabel');
    this.showToast(this.transloco.translate('research.competitorSpy.messages.copiedLabel', { label: resolvedLabel }));
  }

  copyTags(tags: string[]): void {
    if (!tags || tags.length === 0) return;
    navigator.clipboard.writeText(tags.join(', '));
    this.showToast(this.transloco.translate('research.competitorSpy.messages.tagsCopied', { count: tags.length }));
  }

  copyTopShopTags(): void {
    if (!this.analysisResult?.topTags) return;
    const top13 = this.analysisResult.topTags.slice(0, 13).map(t => t.term);
    this.copyTags(top13);
  }

  navigateToMarketResearch(keyword: string): void {
    if (!keyword) return;
    this.router.navigate(['/research/market'], { queryParams: { keyword } });
  }

  openExternalUrl(url: string): void {
    if (!url) return;
    window.open(url, '_blank', 'noopener');
  }

  exportCsv(): void {
    if (!this.analysisResult?.found || this.listings.length === 0) return;
    const shopName = this.analysisResult.shop.shopName;
    const headers = ['Sira', 'ListingId', 'Baslik', 'FiyatUSD', 'TahminiAylikSatis', 'TahminiAylikCiroUSD', 'Favori', 'Goruntulenme', 'GorselSayisi', 'LQSNotu', 'LQSSkor', 'EtiketSayisi', 'EtsyUrl', 'Etiketler'];
    const rows = this.listings.map(l => [
      l.rank,
      l.listingId,
      `"${(l.title || '').replace(/"/g, '""')}"`,
      l.priceUsd.toFixed(2),
      l.estimatedMonthlySales,
      l.estimatedMonthlyRevenueUsd.toFixed(2),
      l.favorites,
      l.views,
      this.getItemImages(l).length,
      l.lqsGrade,
      l.lqsScore,
      l.tagCount,
      l.listingUrl,
      `"${(l.tags || []).join(', ').replace(/"/g, '""')}"`
    ]);

    const csvContent = '\uFEFF' + [headers.join(';'), ...rows.map(r => r.join(';'))].join('\r\n');
    const blob = new Blob([csvContent], { type: 'text/csv;charset=utf-8;' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = `rakip_analizi_${shopName}_${new Date().toISOString().slice(0, 10)}.csv`;
    link.click();
    this.showToast(this.transloco.translate('research.competitorSpy.messages.csvDownloaded', { shopName }));
  }

  getWeakLqsCount(): number {
    return this.listings.filter(l => l.lqsGrade === 'C' || l.lqsGrade === 'D').length;
  }

  getListingLqsAudit(item: CompetitorListingDto): LqsAuditCheck[] {
    const titleLen = (item.title || '').length;
    const imgCount = this.getItemImages(item).length;
    const descLen = (item.description || '').length;
    const checks: LqsAuditCheck[] = [];

    checks.push({
      icon: titleLen >= 70 && titleLen <= 140 ? '✅' : (titleLen >= 40 ? '⚠️' : '❌'),
      label: this.transloco.translate('research.competitorSpy.audit.titleLengthLabel', { len: titleLen }),
      detail: titleLen >= 70
        ? this.transloco.translate('research.competitorSpy.audit.titleLengthPass')
        : this.transloco.translate('research.competitorSpy.audit.titleLengthFail'),
      passed: titleLen >= 70
    });

    checks.push({
      icon: item.tagCount >= 13 ? '✅' : (item.tagCount >= 10 ? '⚠️' : '❌'),
      label: this.transloco.translate('research.competitorSpy.audit.tagUsageLabel', { count: item.tagCount }),
      detail: item.tagCount >= 13
        ? this.transloco.translate('research.competitorSpy.audit.tagUsagePass')
        : this.transloco.translate('research.competitorSpy.audit.tagUsageFail', { missing: 13 - item.tagCount }),
      passed: item.tagCount >= 13
    });

    checks.push({
      icon: imgCount >= 8 ? '✅' : (imgCount >= 5 ? '⚠️' : '❌'),
      label: this.transloco.translate('research.competitorSpy.audit.galleryLabel', { count: imgCount }),
      detail: imgCount >= 8
        ? this.transloco.translate('research.competitorSpy.audit.galleryPass')
        : this.transloco.translate('research.competitorSpy.audit.galleryFail'),
      passed: imgCount >= 8
    });

    checks.push({
      icon: descLen >= 300 ? '✅' : (descLen >= 150 ? '⚠️' : '❌'),
      label: this.transloco.translate('research.competitorSpy.audit.descriptionLabel', { len: descLen }),
      detail: descLen >= 300
        ? this.transloco.translate('research.competitorSpy.audit.descriptionPass')
        : this.transloco.translate('research.competitorSpy.audit.descriptionFail'),
      passed: descLen >= 300
    });

    return checks;
  }

  switchToSeasonalTab(): void {
    this.activeMainTab = 'seasonal';
    if (this.seasonalTrends.length === 0) {
      this.loadSeasonalTrends();
    }
  }

  private loadSeasonalTrends(): void {
    this.etsyApi.getSeasonalTrends().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (list) => {
        this.seasonalTrends = list || [];
      },
      error: () => {}
    });
  }

  sendSeasonalTrendToFastCreator(tr: SeasonalTrendItemDto): void {
    const cloned: ClonedMarketListing = {
      id: 0,
      title: `${tr.eventName} - ${(tr.highDemandKeywords || []).slice(0, 3).join(' | ')}`,
      priceUsd: 39.90,
      tags: [...(tr.winningTags || []).slice(0, 13)],
      description: tr.actionAdvice,
      imageUrl: '',
      imageUrls: [],
      shopName: tr.eventName,
      seoScore: 95,
      marketScore: 95
    };
    this.aiSettings.setClonedListing(cloned);
    this.showToast(this.transloco.translate('research.competitorSpy.messages.seasonalSentToCreator', { eventName: tr.eventName }));
    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.router.navigate(['/listings/fast-creator']);
    }, 350);
  }

  getVelocityBadgeClass(badge: string): string {
    if (!badge) return 'vel-normal';
    if (badge.includes('Best Seller')) return 'vel-bestseller';
    if (badge.includes('Hot')) return 'vel-hot';
    if (badge.includes('İstikrarlı')) return 'vel-steady';
    return 'vel-normal';
  }

  getLqsClass(grade: string): string {
    if (!grade) return 'lqs-b';
    if (grade.startsWith('A')) return 'lqs-a';
    if (grade.startsWith('B')) return 'lqs-b';
    if (grade.startsWith('C')) return 'lqs-c';
    return 'lqs-d';
  }

  getStrengthClass(score: number): string {
    if (score >= 75) return 'strength-high';
    if (score >= 45) return 'strength-mid';
    return 'strength-low';
  }

  private showToast(msg: string): void {
    this.toastMessage = msg;
    scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.toastMessage === msg) {
        this.toastMessage = '';
      }
    }, 3500);
  }
}
