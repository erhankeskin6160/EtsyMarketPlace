import { Injectable } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideTransloco, Translation, TranslocoLoader, TranslocoService } from '@jsverse/transloco';
import { Observable, of } from 'rxjs';
import { CompetitorAiMatrixComponent } from './competitor-ai-matrix.component';
import { CompetitorMarketSnapshot } from '../../../core/services/competitor-seo-intelligence.service';

const TRANSLATIONS: Record<string, Translation> = {
  tr: {
    competitorMatrix: {
      edgeTitle: 'Canlı Rakip Zekası & 13 Etiket Matrisi çekmecesini aç/kapat',
      edgeLabel: 'RAKİP AI',
      edgePassive: 'PASİF',
      edgeAi: 'AI',
      panelAria: 'Canlı Rakip Verisiyle AI Besleme Paneli',
      title: 'Canlı Rakip Verisiyle AI Besleme',
      subtitle: 'Gerçek Etsy pazar verisi',
      toggleTitle: 'AI metin üretirken canlı rakip verisini kullan',
      aiActive: 'AI Aktif',
      aiPassive: 'AI Pasif',
      closeAria: 'Rakip panelini kapat',
      searchPlaceholder: 'İngilizce Etsy niş sorgusu veya etsy.com/listing/... linki yapıştırın',
      scanBtn: '🔍 Canlı Rakipleri Çek',
      scanningBtn: '⏳ Rakipler Çekiliyor…',
      resultCountLabel: 'Sonuç:',
      sortLabel: 'Sıralama:',
      sortMarketScore: 'Pazar Skoru',
      sortEstimatedSales: 'Tahm. Aylık Satış',
      sortPriceAsc: 'Fiyat (Düşük → Yüksek)',
      sortPriceDesc: 'Fiyat (Yüksek → Düşük)',
      excludeDigitalLabel: 'Dijital/STL Hariç',
      excludeDigitalTitle: 'Dijital indirme ve STL dosyalarını otomatik hariç tut',
      digitalSellerNotice: 'Dijital ilan modu aktif',
      kpiActiveCompetitors: 'Aktif Rakip',
      kpiMedianPrice: 'Medyan Fiyat',
      kpiAvgMonthlySales: 'Ort. Aylık Satış',
      kpiFreeShipping: 'Ücretsiz Kargo',
      kpiOpportunityScore: 'Fırsat Skoru',
      perMonthSuffix: '/ay',
      priceBandHeading: '💵 Pazar Fiyat Bandı',
      priceBandMin: 'Min',
      priceBandQ1: 'Q1',
      priceBandMedian: 'Medyan',
      priceBandQ3: 'Q3',
      priceBandMax: 'Maks',
      priceBandYourPrice: 'Fiyatınız: ${{price}} · P{{pct}}',
      priceBandSweetSpot: 'Tatlı Nokta (Q1–Q3)',
      priceBandBelowQ1: 'Ekonomik Bölge (< Q1)',
      priceBandAboveQ3: 'Premium Bölge (> Q3)',
      topTagsHeading: '🔥 Pazar Lideri Etiketler',
      selectedTagsQuota: '{{count}}/13 seçili',
      tagTabAll: 'Tümü ({{count}})',
      tagTabLeader: '🔥 Lider ({{count}})',
      tagTabOpportunity: '💎 Fırsat ({{count}})',
      bulkFillBtn: '⚡ Kalan {{count}} Etiketi Doldur',
      bulkFillFullBtn: '✓ 13/13 Etiket Dolu',
      bulkFillTitle: 'Boş etiket yuvalarını doldur',
      usedByCompetitorsTitle: '{{count}} rakipte kullanılıyor',
      usedByCompetitorsStatsTitle: '{{count}} rakipte kullanılıyor · Ort. {{avgSales}} satış/ay',
      noFilteredTagsHint: 'Bu katmanda henüz etiket bulunamadı.',
      emptyLoadingTitle: 'Taranıyor…',
      emptyIdleTitle: 'Veri yok',
      emptyIdleDescPrefix: 'Başlamak için',
      emptyIdleDescAction: '“Canlı Rakipleri Çek”',
      emptyIdleDescSuffix: 'butonuna basın.',
      suggestedQueriesHeading: '💡 Önerilen İngilizce Sorgular (Tıkla → Tara)',
      recentQueriesHeading: '🕒 Son Aramalar',
      clearHistoryBtn: 'Temizle',
      clearHistoryTitle: 'Son arama geçmişini temizle',
      urlHintTitle: '🔗 Rakip Etsy Ürün Linkiniz Var mı?',
      urlHintDesc: 'Yukarıdaki arama kutusuna bir etsy.com/listing/... linki yapıştırın.',
      urlHintAction: 'Arama Kutusuna Odaklan →',
      tableFilterAll: 'Tümü ({{count}})',
      tableFilterBestseller: '⭐ Bestseller ({{count}})',
      tableFilterFreeShipping: '🚚 Ücretsiz Kargo ({{count}})',
      tableFilterPinned: '📌 Sabit ({{count}})',
      hideExcludedToggle: 'Hariç Tutulanları Gizle ({{count}})',
      tableFilterPlaceholder: 'Başlık, mağaza veya etiket ara...',
      tableFilterClearAria: 'Tablo filtresini temizle',
      tableFilterEmpty: 'Mevcut filtreyle eşleşen rakip bulunamadı.',
      tableFilterResetBtn: 'Filtreleri Sıfırla',
      colIndexStatus: '# / Durum',
      colImageTitle: 'Görsel & Rakip Başlığı',
      colPriceShipping: 'Fiyat & Kargo',
      colSalesRevenue: 'Tahm. Aylık Satış / Ciro',
      colTags: 'Rakibin 13 Etiketi',
      pinTitle: 'Sabitle',
      excludeTitle: 'Hariç tut',
      bestsellerBadge: '⭐ Bestseller',
      digitalBadge: '💾 Dijital',
      digitalBadgeTitle: 'Dijital indirme / STL ilanı',
      digitalAutoExcludedTitle: 'Otomatik hariç tutuldu: Dijital indirme / STL ilanı',
      outlierBadge: '⚡ Aykırı',
      outlierBadgeTitle: 'Fiyat aykırısı',
      defaultShopName: 'Etsy Mağazası',
      openEtsyTitle: 'Aç',
      freeShippingBadge: '🚚 Ücretsiz',
      paidShippingBadge: 'Ücretli Kargo',
      salesPerMonth: '{{count}} satış/ay',
      revenuePerMonth: '${{amount}}/ay',
      favoritesCount: '❤️ {{count}} favori',
      noTagsHint: 'Etiket yok',
      footerImpactSummary: 'AI Besleme: {{active}} aktif · {{pinned}} sabit · {{excluded}} gizli · 🛡️ {{shops}} mağaza korumalı',
      showPromptPreviewBtn: '👁️ AI Prompt Önizle',
      hidePromptPreviewBtn: '🙈 Prompt Önizlemeyi Gizle',
      promptPreviewHeading: 'SENTEZLENMİŞ AI PROMPT BAĞLAMI (CANLI)',
      generateWithCompetitorsBtn: '✨ Bu Rakiplerle AI Üret',
      generatingAiBtn: '⏳ Rakiplerle Üretiliyor…'
    }
  },
  en: {
    competitorMatrix: {
      edgeTitle: 'Open/Close Live Competitor Intelligence drawer',
      edgeLabel: 'RIVAL AI',
      edgePassive: 'OFF',
      edgeAi: 'AI',
      panelAria: 'Live Competitor-Grounded AI Panel',
      title: 'Live Competitor-Grounded AI',
      subtitle: 'Real Etsy market data',
      toggleTitle: 'Use live competitor data for AI',
      aiActive: 'AI Active',
      aiPassive: 'AI Passive',
      closeAria: 'Close panel',
      searchPlaceholder: 'English Etsy niche query or paste etsy.com/listing/... link',
      scanBtn: '🔍 Fetch Live Competitors',
      scanningBtn: '⏳ Fetching…',
      resultCountLabel: 'Results:',
      sortLabel: 'Sort:',
      sortMarketScore: 'Market Score',
      sortEstimatedSales: 'Est. Monthly Sales',
      sortPriceAsc: 'Price (Low → High)',
      sortPriceDesc: 'Price (High → Low)',
      excludeDigitalLabel: 'Exclude Digital/STL',
      excludeDigitalTitle: 'Automatically exclude digital downloads and STL files',
      digitalSellerNotice: 'Digital listing mode active',
      kpiActiveCompetitors: 'Active Competitors',
      kpiMedianPrice: 'Median Price',
      kpiAvgMonthlySales: 'Avg Monthly Sales',
      kpiFreeShipping: 'Free Shipping',
      kpiOpportunityScore: 'Opportunity Score',
      perMonthSuffix: '/mo',
      priceBandHeading: '💵 Market Price Band',
      priceBandMin: 'Min',
      priceBandQ1: 'Q1',
      priceBandMedian: 'Median',
      priceBandQ3: 'Q3',
      priceBandMax: 'Max',
      priceBandYourPrice: 'Your Price: ${{price}} · P{{pct}}',
      priceBandSweetSpot: 'Sweet Spot (Q1–Q3)',
      priceBandBelowQ1: 'Value Zone (< Q1)',
      priceBandAboveQ3: 'Premium Zone (> Q3)',
      topTagsHeading: '🔥 Market Leader Tags',
      selectedTagsQuota: '{{count}}/13 selected',
      tagTabAll: 'All ({{count}})',
      tagTabLeader: '🔥 Leader ({{count}})',
      tagTabOpportunity: '💎 Opportunity ({{count}})',
      bulkFillBtn: '⚡ Fill Remaining {{count}} Tags',
      bulkFillFullBtn: '✓ 13/13 Tags Full',
      bulkFillTitle: 'Auto-fill empty tag slots',
      usedByCompetitorsTitle: 'Used by {{count}} competitors',
      usedByCompetitorsStatsTitle: 'Used by {{count}} competitors · Avg {{avgSales}} sales/mo',
      noFilteredTagsHint: 'No tags found in this tier yet.',
      emptyLoadingTitle: 'Scanning…',
      emptyIdleTitle: 'No data',
      emptyIdleDescPrefix: 'Click',
      emptyIdleDescAction: '“Fetch Live Competitors”',
      emptyIdleDescSuffix: 'to start.',
      suggestedQueriesHeading: '💡 Suggested English Queries (Click to Scan)',
      recentQueriesHeading: '🕒 Recent Searches',
      clearHistoryBtn: 'Clear',
      clearHistoryTitle: 'Clear recent search history',
      urlHintTitle: '🔗 Have a Competitor Etsy Listing URL?',
      urlHintDesc: 'Paste an etsy.com/listing/... link into the search bar above.',
      urlHintAction: 'Focus Search Bar →',
      tableFilterAll: 'All ({{count}})',
      tableFilterBestseller: '⭐ Bestseller ({{count}})',
      tableFilterFreeShipping: '🚚 Free Shipping ({{count}})',
      tableFilterPinned: '📌 Pinned ({{count}})',
      hideExcludedToggle: 'Hide Excluded ({{count}})',
      tableFilterPlaceholder: 'Filter title, shop or tag...',
      tableFilterClearAria: 'Clear table filter',
      tableFilterEmpty: 'No competitors match the current filter.',
      tableFilterResetBtn: 'Reset Filters',
      colIndexStatus: '# / Status',
      colImageTitle: 'Image & Competitor Title',
      colPriceShipping: 'Price & Shipping',
      colSalesRevenue: 'Est. Monthly Sales / Rev',
      colTags: "Competitor's 13 Tags",
      pinTitle: 'Pin',
      excludeTitle: 'Exclude',
      bestsellerBadge: '⭐ Bestseller',
      digitalBadge: '💾 Digital',
      digitalBadgeTitle: 'Digital download / STL listing',
      digitalAutoExcludedTitle: 'Auto-excluded: Digital download / STL listing',
      outlierBadge: '⚡ Outlier',
      outlierBadgeTitle: 'Price outlier',
      defaultShopName: 'Etsy Shop',
      openEtsyTitle: 'Open',
      freeShippingBadge: '🚚 Free',
      paidShippingBadge: 'Paid Shipping',
      salesPerMonth: '{{count}} sales/mo',
      revenuePerMonth: '${{amount}}/mo',
      favoritesCount: '❤️ {{count}} favs',
      noTagsHint: 'No tags',
      footerImpactSummary: 'AI Grounding: {{active}} active · {{pinned}} pinned · {{excluded}} hidden · 🛡️ {{shops}} shops shielded',
      showPromptPreviewBtn: '👁️ AI Prompt Preview',
      hidePromptPreviewBtn: '🙈 Hide Prompt Preview',
      promptPreviewHeading: 'DISTILLED AI PROMPT CONTEXT (LIVE)',
      generateWithCompetitorsBtn: '✨ Generate with These Competitors',
      generatingAiBtn: '⏳ Generating with Competitors…'
    }
  }
};

@Injectable()
class DualLangTranslocoLoader implements TranslocoLoader {
  getTranslation(lang: string): Observable<Translation> {
    const clean = lang.replace(/^listings\//, '');
    return of(TRANSLATIONS[clean] || TRANSLATIONS['en']);
  }
}

describe('CompetitorAiMatrixComponent (GSAP Drawer, V2 Cockpit & Dual i18n)', () => {
  let fixture: ComponentFixture<CompetitorAiMatrixComponent>;
  let component: CompetitorAiMatrixComponent;
  let transloco: TranslocoService;

  const mockSnapshot: CompetitorMarketSnapshot = {
    searchKeyword: 'astronaut lamp',
    kpis: null,
    topTags: [
      { tag: 'astronaut lamp', count: 2, usagePct: 100, weightedScore: 95, avgSales: 40, tier: 'leader' },
      { tag: 'lamp', count: 2, usagePct: 100, weightedScore: 40, avgSales: 40, tier: 'saturated' },
      { tag: 'space night light', count: 1, usagePct: 50, weightedScore: 72, avgSales: 60, tier: 'leader' },
      { tag: 'gamer desk decor', count: 1, usagePct: 25, weightedScore: 68, avgSales: 60, tier: 'opportunity' }
    ],
    leaderTags: [
      { tag: 'astronaut lamp', count: 2, usagePct: 100, weightedScore: 95, avgSales: 40, tier: 'leader' },
      { tag: 'space night light', count: 1, usagePct: 50, weightedScore: 72, avgSales: 60, tier: 'leader' }
    ],
    opportunityTags: [
      { tag: 'gamer desk decor', count: 1, usagePct: 25, weightedScore: 68, avgSales: 60, tier: 'opportunity' }
    ],
    minPriceUsd: 24.0,
    p25PriceUsd: 35.0,
    medianPriceUsd: 39.9,
    p75PriceUsd: 48.0,
    maxPriceUsd: 69.0,
    averageMonthlySales: 40,
    freeShippingRatioPct: 50,
    opportunityScore: 76,
    promptPreviewBlock: 'LIVE ETSY COMPETITOR MARKET INTELLIGENCE (REAL DATA — "astronaut lamp")',
    fetchedAtIso: new Date().toISOString(),
    rows: [
      {
        listingId: 101,
        title: 'Astronaut LED Night Light 20cm Handcrafted Space Desk Lamp for Kids Room',
        shopName: 'GalaxyWorkshop',
        priceUsd: 42.5,
        estimatedMonthlySales: 60,
        estimatedMonthlyRevenue: 2550,
        favorites: 420,
        views: 1500,
        isBestseller: true,
        hasFreeShipping: true,
        tags: ['astronaut lamp', 'space night light'],
        materials: ['PLA'],
        descriptionSnippet: 'Warm ambient astronaut desk lamp.',
        imageUrl: 'https://img.etsystatic.com/full-101.jpg',
        thumbnailUrl: 'https://img.etsystatic.com/thumb-101.jpg',
        listingUrl: 'https://www.etsy.com/listing/101',
        seoScore: 88,
        marketScore: 91,
        pinned: true,
        excluded: false,
        isDigital: false,
        isPriceOutlier: false,
        source: 'market_search'
      },
      {
        listingId: 102,
        title: 'Cosmic Space Lamp Gift for Gamers and Astronomy Lovers',
        shopName: 'OrbitArt',
        priceUsd: 37.3,
        estimatedMonthlySales: 20,
        estimatedMonthlyRevenue: 746,
        favorites: 110,
        views: 600,
        isBestseller: false,
        hasFreeShipping: false,
        tags: ['astronaut lamp', 'gamer desk decor'],
        materials: ['PLA'],
        descriptionSnippet: 'Cool desk lamp.',
        imageUrl: 'https://img.etsystatic.com/full-102.jpg',
        thumbnailUrl: '',
        listingUrl: 'https://www.etsy.com/listing/102',
        seoScore: 72,
        marketScore: 74,
        pinned: false,
        excluded: false,
        isDigital: false,
        isPriceOutlier: false,
        source: 'market_search'
      }
    ]
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CompetitorAiMatrixComponent],
      providers: [
        provideTransloco({
          config: {
            availableLangs: ['en', 'tr'],
            defaultLang: 'tr',
            reRenderOnLangChange: true,
            prodMode: false
          },
          loader: DualLangTranslocoLoader
        })
      ]
    }).compileComponents();

    transloco = TestBed.inject(TranslocoService);
    fixture = TestBed.createComponent(CompetitorAiMatrixComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('snapshot', mockSnapshot);
    fixture.componentRef.setInput('currentTags', ['astronaut lamp']);
    fixture.componentRef.setInput('isOpen', true);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  });

  it('renders right-edge RAKİP AI trigger button in TR and switches cleanly to RIVAL AI in EN', async () => {
    const spy = spyOn(component.isOpenChange, 'emit');
    const edgeBtn: HTMLButtonElement = fixture.nativeElement.querySelector('#competitorAiEdgeTriggerBtn');
    expect(edgeBtn).toBeTruthy();
    expect(edgeBtn.textContent).toContain('RAKİP AI');
    edgeBtn.click();
    expect(spy).toHaveBeenCalledWith(false);

    transloco.setActiveLang('en');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const edgeBtnEn: HTMLButtonElement = fixture.nativeElement.querySelector('#competitorAiEdgeTriggerBtn');
    expect(edgeBtnEn.textContent).toContain('RIVAL AI');
    const kpiTextEn: string = fixture.nativeElement.querySelector('.cam-kpis')?.textContent || '';
    expect(kpiTextEn).toContain('Avg Monthly Sales');
    expect(kpiTextEn).toContain('40/mo');
  });

  it('computes and renders Ort. Aylık Satış KPI pill excluding excluded competitors', () => {
    expect(component.averageMonthlySales).toBe(40);
    const kpiText: string = fixture.nativeElement.querySelector('.cam-kpis')?.textContent || '';
    expect(kpiText).toContain('Ort. Aylık Satış');
    expect(kpiText).toContain('40/ay');

    fixture.componentRef.setInput('snapshot', {
      ...mockSnapshot,
      rows: mockSnapshot.rows.map(r => r.listingId === 102 ? { ...r, excluded: true } : r)
    });
    fixture.detectChanges();
    expect(component.averageMonthlySales).toBe(60);
  });

  it('renders # row numbers in the # / Durum column and emits pin/exclude/tag events', () => {
    const rowNums = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('.row-num')).map(el => el.textContent?.trim());
    expect(rowNums).toEqual(['#1', '#2']);

    const pinSpy = spyOn(component.togglePin, 'emit');
    const excSpy = spyOn(component.toggleExclude, 'emit');
    const tagSpy = spyOn(component.tagClicked, 'emit');

    fixture.nativeElement.querySelector('.act-btn.on-pin').click();
    expect(pinSpy).toHaveBeenCalledWith(101);

    const excBtns = fixture.nativeElement.querySelectorAll('.act-btn');
    (excBtns[1] as HTMLButtonElement).click();
    expect(excSpy).toHaveBeenCalledWith(101);

    const topChip: HTMLButtonElement = fixture.nativeElement.querySelector('.cam-top-tags .cam-chip');
    topChip.click();
    expect(tagSpy).toHaveBeenCalledWith('astronaut lamp');
  });

  it('places backdrop (10050) and drawer (10060) above Copilot FAB z-index 9999 with flex header/body/footer', () => {
    const backdrop = fixture.nativeElement.querySelector('.cam-backdrop') as HTMLElement;
    const drawer = fixture.nativeElement.querySelector('.cam-drawer') as HTMLElement;
    expect(Number(getComputedStyle(backdrop).zIndex)).toBe(10050);
    expect(Number(getComputedStyle(drawer).zIndex)).toBe(10060);
    expect(getComputedStyle(drawer).display).toBe('flex');
    expect(getComputedStyle(drawer).flexDirection).toBe('column');
    expect(drawer.querySelector('.cam-head')).toBeTruthy();
    expect(drawer.querySelector('.cam-body')).toBeTruthy();
    expect(drawer.querySelector('.cam-footer')).toBeTruthy();
  });

  it('emits scanOptionsChange when limit, sortBy, or excludeDigital controls change', () => {
    const optSpy = spyOn(component.scanOptionsChange, 'emit');

    const segBtns = fixture.nativeElement.querySelectorAll('.cam-seg-btn') as NodeListOf<HTMLButtonElement>;
    segBtns[1].click(); // 50
    expect(optSpy).toHaveBeenCalledWith({ limit: 50, sortBy: 'market_score', excludeDigital: true });

    const sortSel = fixture.nativeElement.querySelector('#camSortSelect') as HTMLSelectElement;
    sortSel.value = 'estimated_sales';
    sortSel.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(optSpy).toHaveBeenCalledWith({ limit: 50, sortBy: 'estimated_sales', excludeDigital: true });

    const digitalChk = fixture.nativeElement.querySelector('.cam-exclude-digital-chk') as HTMLInputElement;
    digitalChk.click();
    fixture.detectChanges();
    expect(optSpy).toHaveBeenCalledWith({ limit: 50, sortBy: 'estimated_sales', excludeDigital: false });
  });

  it('renders rich empty state cockpit with suggested queries, recent searches + clear, and URL hint card', () => {
    const kwSpy = spyOn(component.searchKeywordChange, 'emit');
    const scanSpy = spyOn(component.scanRequested, 'emit');
    const clearSpy = spyOn(component.clearHistoryRequested, 'emit');

    fixture.componentRef.setInput('snapshot', null);
    fixture.componentRef.setInput('isLoading', false);
    fixture.componentRef.setInput('suggestedQueries', ['astronaut desk lamp', 'space night light']);
    fixture.componentRef.setInput('recentQueries', ['dragon bookend']);
    fixture.detectChanges();

    const suggestedChips = fixture.nativeElement.querySelectorAll('.cam-query-chip.suggested') as NodeListOf<HTMLButtonElement>;
    expect(suggestedChips.length).toBe(2);
    suggestedChips[0].click();
    expect(kwSpy).toHaveBeenCalledWith('astronaut desk lamp');
    expect(scanSpy).toHaveBeenCalledWith('astronaut desk lamp');

    const clearBtn = fixture.nativeElement.querySelector('.cam-clear-history-btn') as HTMLButtonElement;
    expect(clearBtn).toBeTruthy();
    clearBtn.click();
    expect(clearSpy).toHaveBeenCalled();

    const searchInput = fixture.nativeElement.querySelector('.cam-search-input') as HTMLInputElement;
    const focusSpy = spyOn(searchInput, 'focus');
    const urlCard = fixture.nativeElement.querySelector('.cam-url-hint-card') as HTMLButtonElement;
    urlCard.click();
    expect(focusSpy).toHaveBeenCalled();
  });

  it('renders Market Price Band Visualizer with glowing seller marker and percentile badge', () => {
    fixture.componentRef.setInput('sellerPriceUsd', 42.5);
    fixture.detectChanges();

    const bandEl = fixture.nativeElement.querySelector('.cam-price-band') as HTMLElement;
    expect(bandEl).toBeTruthy();
    expect(bandEl.textContent).toContain('$24.00');
    expect(bandEl.textContent).toContain('$69.00');
    expect(bandEl.textContent).toContain('P100');
    expect(bandEl.textContent).toContain('Tatlı Nokta (Q1–Q3)');
    expect(bandEl.querySelector('.cam-pb-seller')).toBeTruthy();
  });

  it('filters Leader / Opportunity tag tabs and emits bulkFillTags capped at remaining 13 slots prioritizing non-saturated tags', () => {
    const bulkSpy = spyOn(component.bulkFillTags, 'emit');

    const tabBtns = fixture.nativeElement.querySelectorAll('.cam-tab-btn') as NodeListOf<HTMLButtonElement>;
    tabBtns[2].click(); // Opportunity tab
    fixture.detectChanges();
    const oppChips = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('.cam-top-tags .cam-chip'));
    expect(oppChips.length).toBe(1);
    expect(oppChips[0].textContent).toContain('gamer desk decor');

    tabBtns[0].click(); // Back to All
    fixture.detectChanges();

    const fillBtn = fixture.nativeElement.querySelector('.cam-bulk-fill-btn') as HTMLButtonElement;
    expect(fillBtn.textContent).toContain('12');
    fillBtn.click();
    expect(bulkSpy).toHaveBeenCalledWith(['space night light', 'gamer desk decor', 'lamp']);

    // Already at 13 tags -> button disabled
    fixture.componentRef.setInput('currentTags', Array.from({ length: 13 }, (_, idx) => `tag-${idx + 1}`));
    fixture.detectChanges();
    expect(fillBtn.disabled).toBeTrue();
  });

  it('filters competitor rows by filter chips, Hide Excluded toggle, and text search, and renders thumbnails + row flags', () => {
    const snapshotWithFlags: CompetitorMarketSnapshot = {
      ...mockSnapshot,
      rows: [
        ...mockSnapshot.rows,
        {
          ...mockSnapshot.rows[1],
          listingId: 103,
          title: '3D STL Digital File Dragon Lamp',
          shopName: 'StlVault',
          priceUsd: 4.5,
          isBestseller: false,
          hasFreeShipping: false,
          pinned: false,
          excluded: true,
          isDigital: true,
          isPriceOutlier: true,
          excludeReason: 'digital',
          tags: ['stl file', 'digital dragon']
        }
      ]
    };
    fixture.componentRef.setInput('snapshot', snapshotWithFlags);
    fixture.detectChanges();

    // Check thumbnail fallback and attributes
    const imgs = fixture.nativeElement.querySelectorAll('.title-cell img') as NodeListOf<HTMLImageElement>;
    expect(imgs[0].getAttribute('src')).toBe('https://img.etsystatic.com/thumb-101.jpg');
    expect(imgs[1].getAttribute('src')).toBe('https://img.etsystatic.com/full-102.jpg');
    expect(imgs[0].getAttribute('width')).toBe('44');
    expect(imgs[0].getAttribute('height')).toBe('44');
    expect(imgs[0].getAttribute('loading')).toBe('lazy');
    expect(imgs[0].getAttribute('decoding')).toBe('async');

    // Digital & Outlier chips present on row 103
    expect(fixture.nativeElement.querySelector('.row-flag-chip.digital')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('.row-flag-chip.outlier')).toBeTruthy();

    // Hide Excluded toggle
    const hideExcChk = fixture.nativeElement.querySelector('.cam-hide-excluded-chk') as HTMLInputElement;
    hideExcChk.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.cam-table tbody tr').length).toBe(2);

    // Filter chip: Bestseller
    const filterChips = fixture.nativeElement.querySelectorAll('.cam-filter-chip') as NodeListOf<HTMLButtonElement>;
    filterChips[1].click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.cam-table tbody tr').length).toBe(1);
    expect(fixture.nativeElement.querySelector('.cam-table tbody tr').textContent).toContain('GalaxyWorkshop');

    // Reset back to All and use text filter matching tag
    filterChips[0].click();
    const filterInput = fixture.nativeElement.querySelector('.cam-table-filter-input') as HTMLInputElement;
    filterInput.value = 'gamer desk decor';
    filterInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.cam-table tbody tr').length).toBe(1);
    expect(fixture.nativeElement.querySelector('.cam-table tbody tr').textContent).toContain('OrbitArt');
  });

  it('renders sticky footer with impact summary, toggleable prompt preview, and generate CTA', () => {
    const genSpy = spyOn(component.generateWithCompetitorsRequested, 'emit');

    const footer = fixture.nativeElement.querySelector('.cam-footer') as HTMLElement;
    expect(footer).toBeTruthy();
    expect(footer.textContent).toContain('2 aktif');
    expect(footer.textContent).toContain('1 sabit');
    expect(footer.textContent).toContain('2 mağaza korumalı');

    expect(footer.querySelector('.cam-prompt-pre')).toBeFalsy();
    const previewBtn = footer.querySelector('.cam-prompt-toggle-btn') as HTMLButtonElement;
    previewBtn.click();
    fixture.detectChanges();
    const pre = footer.querySelector('.cam-prompt-pre') as HTMLElement;
    expect(pre).toBeTruthy();
    expect(pre.textContent).toContain('LIVE ETSY COMPETITOR MARKET INTELLIGENCE');

    const ctaBtn = footer.querySelector('.cam-generate-cta') as HTMLButtonElement;
    expect(ctaBtn.textContent).toContain('✨ Bu Rakiplerle AI Üret');
    ctaBtn.click();
    expect(genSpy).toHaveBeenCalled();
  });

  it('stays backward compatible with legacy partial snapshot objects missing v2 fields', () => {
    const legacySnapshot = {
      searchKeyword: 'legacy lamp',
      kpis: null,
      topTags: [
        { tag: 'legacy lamp', count: 3, usagePct: 100 },
        { tag: 'desk gift', count: 2, usagePct: 66 }
      ],
      medianPriceUsd: 30,
      freeShippingRatioPct: 100,
      opportunityScore: 80,
      fetchedAtIso: new Date().toISOString(),
      rows: [
        {
          listingId: 999,
          title: 'Legacy Physical Lamp',
          shopName: 'LegacyShop',
          priceUsd: 30,
          estimatedMonthlySales: 12,
          estimatedMonthlyRevenue: 360,
          favorites: 50,
          views: 200,
          isBestseller: false,
          hasFreeShipping: true,
          tags: ['legacy lamp'],
          materials: [],
          descriptionSnippet: '',
          imageUrl: 'https://img.etsystatic.com/legacy-999.jpg',
          listingUrl: 'https://www.etsy.com/listing/999',
          seoScore: 70,
          marketScore: 75,
          pinned: false,
          excluded: false,
          source: 'market_search'
        }
      ]
    } as unknown as CompetitorMarketSnapshot;

    fixture.componentRef.setInput('snapshot', legacySnapshot);
    fixture.componentRef.setInput('currentTags', []);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.cam-price-band')).toBeFalsy();
    const img = fixture.nativeElement.querySelector('.title-cell img') as HTMLImageElement;
    expect(img.getAttribute('src')).toBe('https://img.etsystatic.com/legacy-999.jpg');

    const bulkSpy = spyOn(component.bulkFillTags, 'emit');
    const fillBtn = fixture.nativeElement.querySelector('.cam-bulk-fill-btn') as HTMLButtonElement;
    fillBtn.click();
    expect(bulkSpy).toHaveBeenCalledWith(['legacy lamp', 'desk gift']);
  });
});
