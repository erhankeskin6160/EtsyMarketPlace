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
      searchPlaceholder: 'İngilizce Etsy niş arama sorgusu',
      scanBtn: '🔍 Canlı Rakipleri Çek',
      scanningBtn: '⏳ Rakipler Çekiliyor…',
      kpiActiveCompetitors: 'Aktif Rakip',
      kpiMedianPrice: 'Medyan Fiyat',
      kpiAvgMonthlySales: 'Ort. Aylık Satış',
      kpiFreeShipping: 'Ücretsiz Kargo',
      kpiOpportunityScore: 'Fırsat Skoru',
      perMonthSuffix: '/ay',
      topTagsHeading: '🔥 Pazar Lideri Etiketler',
      selectedTagsQuota: '{{count}}/13 seçili',
      usedByCompetitorsTitle: '{{count}} rakipte kullanılıyor',
      emptyLoadingTitle: 'Taranıyor…',
      emptyIdleTitle: 'Veri yok',
      emptyIdleDescPrefix: 'Başlamak için',
      emptyIdleDescAction: '“Canlı Rakipleri Çek”',
      emptyIdleDescSuffix: 'butonuna basın.',
      colIndexStatus: '# / Durum',
      colImageTitle: 'Görsel & Rakip Başlığı',
      colPriceShipping: 'Fiyat & Kargo',
      colSalesRevenue: 'Tahm. Aylık Satış / Ciro',
      colTags: 'Rakibin 13 Etiketi',
      pinTitle: 'Sabitle',
      excludeTitle: 'Hariç tut',
      bestsellerBadge: '⭐ Bestseller',
      defaultShopName: 'Etsy Mağazası',
      openEtsyTitle: 'Aç',
      freeShippingBadge: '🚚 Ücretsiz',
      paidShippingBadge: 'Ücretli Kargo',
      salesPerMonth: '{{count}} satış/ay',
      revenuePerMonth: '${{amount}}/ay',
      favoritesCount: '❤️ {{count}} favori',
      noTagsHint: 'Etiket yok'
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
      searchPlaceholder: 'English Etsy niche query',
      scanBtn: '🔍 Fetch Live Competitors',
      scanningBtn: '⏳ Fetching…',
      kpiActiveCompetitors: 'Active Competitors',
      kpiMedianPrice: 'Median Price',
      kpiAvgMonthlySales: 'Avg Monthly Sales',
      kpiFreeShipping: 'Free Shipping',
      kpiOpportunityScore: 'Opportunity Score',
      perMonthSuffix: '/mo',
      topTagsHeading: '🔥 Market Leader Tags',
      selectedTagsQuota: '{{count}}/13 selected',
      usedByCompetitorsTitle: 'Used by {{count}} competitors',
      emptyLoadingTitle: 'Scanning…',
      emptyIdleTitle: 'No data',
      emptyIdleDescPrefix: 'Click',
      emptyIdleDescAction: '“Fetch Live Competitors”',
      emptyIdleDescSuffix: 'to start.',
      colIndexStatus: '# / Status',
      colImageTitle: 'Image & Competitor Title',
      colPriceShipping: 'Price & Shipping',
      colSalesRevenue: 'Est. Monthly Sales / Rev',
      colTags: "Competitor's 13 Tags",
      pinTitle: 'Pin',
      excludeTitle: 'Exclude',
      bestsellerBadge: '⭐ Bestseller',
      defaultShopName: 'Etsy Shop',
      openEtsyTitle: 'Open',
      freeShippingBadge: '🚚 Free',
      paidShippingBadge: 'Paid Shipping',
      salesPerMonth: '{{count}} sales/mo',
      revenuePerMonth: '${{amount}}/mo',
      favoritesCount: '❤️ {{count}} favs',
      noTagsHint: 'No tags'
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

describe('CompetitorAiMatrixComponent (GSAP Drawer, Plan Parity & Dual i18n)', () => {
  let fixture: ComponentFixture<CompetitorAiMatrixComponent>;
  let component: CompetitorAiMatrixComponent;
  let transloco: TranslocoService;

  const mockSnapshot: CompetitorMarketSnapshot = {
    searchKeyword: 'astronaut lamp',
    kpis: null,
    topTags: [
      { tag: 'astronaut lamp', count: 2, usagePct: 100 },
      { tag: 'space night light', count: 1, usagePct: 50 }
    ],
    medianPriceUsd: 39.9,
    freeShippingRatioPct: 50,
    opportunityScore: 76,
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
        imageUrl: '',
        listingUrl: 'https://www.etsy.com/listing/101',
        seoScore: 88,
        marketScore: 91,
        pinned: true,
        excluded: false,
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
        tags: ['astronaut lamp'],
        materials: ['PLA'],
        descriptionSnippet: 'Cool desk lamp.',
        imageUrl: '',
        listingUrl: 'https://www.etsy.com/listing/102',
        seoScore: 72,
        marketScore: 74,
        pinned: false,
        excluded: false,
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

    // Exclude second row -> average should reflect only first row (60)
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
});
