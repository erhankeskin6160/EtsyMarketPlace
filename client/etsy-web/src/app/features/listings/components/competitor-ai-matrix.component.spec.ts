import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CompetitorAiMatrixComponent } from './competitor-ai-matrix.component';
import { CompetitorMarketSnapshot } from '../../../core/services/competitor-seo-intelligence.service';

describe('CompetitorAiMatrixComponent (GSAP Drawer & Plan Parity)', () => {
  let fixture: ComponentFixture<CompetitorAiMatrixComponent>;
  let component: CompetitorAiMatrixComponent;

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
      imports: [CompetitorAiMatrixComponent]
    }).compileComponents();

    fixture = TestBed.createComponent(CompetitorAiMatrixComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('snapshot', mockSnapshot);
    fixture.componentRef.setInput('currentTags', ['astronaut lamp']);
    fixture.componentRef.setInput('isOpen', true);
    fixture.detectChanges();
  });

  it('renders right-edge RAKİP AI trigger button and toggles drawer state', () => {
    const spy = spyOn(component.isOpenChange, 'emit');
    const edgeBtn: HTMLButtonElement = fixture.nativeElement.querySelector('#competitorAiEdgeTriggerBtn');
    expect(edgeBtn).toBeTruthy();
    expect(edgeBtn.textContent).toContain('RAKİP AI');
    edgeBtn.click();
    expect(spy).toHaveBeenCalledWith(false);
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
