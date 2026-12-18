import { TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import {
  CompetitorMarketSnapshot,
  CompetitorSeoIntelligenceService
} from './competitor-seo-intelligence.service';
import { EtsyApiService, MarketSearchResponseDto } from './etsy-api.service';

describe('CompetitorSeoIntelligenceService', () => {
  let service: CompetitorSeoIntelligenceService;
  let searchMarket: jasmine.Spy;
  const RECENT_KEY = 'etsy_fc_competitor_recent_v1';

  const listing = (id: number, shop: string, tags: string[], extra: any = {}) => ({
    id,
    listingRank: id,
    title: `Astronaut Night Light ${id} by ${shop} for space lovers room decor`,
    priceUsd: 30 + id,
    currency: 'USD',
    shopName: shop,
    shopSales: 100 * id,
    shopUrl: `https://www.etsy.com/shop/${shop}`,
    listingUrl: `https://www.etsy.com/listing/${id}`,
    favorites: 5,
    views: 50,
    seoScore: 50,
    marketScore: 60,
    estimatedMonthlySales: 10 * id,
    estimatedMonthlyRevenue: (30 + id) * (10 * id),
    salesVelocity: 'Steady',
    conversionRateEst: 2.5,
    isBestseller: false,
    hasFreeShipping: true,
    tags,
    materials: ['PLA'],
    imageUrl: `https://img.example/${id}.jpg`,
    imageUrls: [`https://img.example/${id}.jpg`],
    description: 'A lamp',
    reviewCount: 10,
    reviewAverage: 4.9,
    quantity: 5,
    ...extra
  });

  const response = (): any => ({
    keyword: 'astronaut lamp',
    total: 2,
    kpis: { medianPrice: 33, freeShippingRatioPct: 100, opportunityScore: 70, topTags: [] },
    listings: [
      listing(1, 'SpaceShopOne', ['astronaut lamp', 'space gift']),
      listing(2, 'CosmicCrafts', ['astronaut lamp', 'nursery decor'])
    ]
  });

  beforeEach(() => {
    try {
      localStorage.removeItem(RECENT_KEY);
    } catch {
      // ignore
    }
    searchMarket = jasmine.createSpy('searchMarket').and.callFake(() => of(response()));
    TestBed.configureTestingModule({
      providers: [{ provide: EtsyApiService, useValue: { searchMarket } }]
    });
    service = TestBed.inject(CompetitorSeoIntelligenceService);
  });

  afterEach(() => {
    try {
      localStorage.removeItem(RECENT_KEY);
    } catch {
      // ignore
    }
  });

  it('builds an English query from Turkish input, honors manual/URL overrides, and never corrupts English substrings', () => {
    const q = service.buildEnglishMarketQuery('Astronot gece lambası 20 cm');
    expect(q).toContain('astronaut');
    expect(q).toContain('night light');
    expect(service.buildEnglishMarketQuery('x', '', '', 'space lamp')).toBe('space lamp');

    const longUrl = 'https://www.etsy.com/listing/1234567890/custom-astronaut-night-light-3d-printed-space-desk-lamp-gift';
    expect(service.buildEnglishMarketQuery('x', '', '', longUrl)).toBe(longUrl);

    // Ensure short TR terms ('cam', 'mum', 'raf') never break English words ('camera', 'aluminum', 'craft')
    expect(service.buildEnglishMarketQuery('Vintage camera aluminum craft stand')).toBe('vintage camera aluminum craft');

    // Diverse expanded TR dictionary terms
    expect(service.buildEnglishMarketQuery('El yapımı hakiki deri cüzdan kişiye özel')).toBe('handmade genuine leather wallet');
    expect(service.buildEnglishMarketQuery('3D baskı ejderha kitap desteği hediye')).toBe('3d printed dragon bookend');
    expect(service.buildEnglishMarketQuery('Seramik vazo yeni ev hediyesi')).toBe('ceramic vase housewarming gift');
  });

  it('suggests up to 3 distinct 2-4 word English query candidates and returns empty for blank inputs', () => {
    expect(service.suggestEnglishQueryCandidates('', '', '')).toEqual([]);

    const candidates = service.suggestEnglishQueryCandidates(
      'Astronot gece lambası 20 cm',
      '3D baskı çocuk odası doğum günü hediyesi',
      'Home & Living > Lighting > Night Lights'
    );
    expect(candidates.length).toBeGreaterThan(0);
    expect(candidates.length).toBeLessThanOrEqual(3);
    expect(new Set(candidates).size).toBe(candidates.length);
    for (const c of candidates) {
      const words = c.split(/\s+/).filter(Boolean);
      expect(words.length).toBeGreaterThanOrEqual(2);
      expect(words.length).toBeLessThanOrEqual(4);
    }

    // Single-token fallback still produces valid 2-4 word candidates
    const single = service.suggestEnglishQueryCandidates('Vazo');
    expect(single.length).toBe(3);
    single.forEach(c => expect(c.split(/\s+/).length).toBeGreaterThanOrEqual(2));
  });

  it('detects stale snapshots via normalized keyword comparison', () => {
    const snap = service.fuseFromPricingBenchmarkOnly('Astronaut   Lamp ', null);
    expect(service.isSnapshotStaleForQuery(null, 'astronaut lamp')).toBeFalse();
    expect(service.isSnapshotStaleForQuery(snap, '')).toBeFalse();
    expect(service.isSnapshotStaleForQuery(snap, 'astronaut lamp')).toBeFalse();
    expect(service.isSnapshotStaleForQuery(snap, 'dragon bookend')).toBeTrue();
  });

  it('fetches live competitors, caches 15 min, and deduplicates concurrent in-flight requests with shareReplay + finalize', () => {
    const subject = new Subject<MarketSearchResponseDto>();
    searchMarket.and.returnValue(subject.asObservable());

    let res1: CompetitorMarketSnapshot | undefined;
    let res2: CompetitorMarketSnapshot | undefined;

    service.fetchAndFuseCompetitors$('astronaut lamp', null, [], { limit: 25, sortBy: 'market_score', excludeDigital: true })
      .subscribe(s => (res1 = s));
    service.fetchAndFuseCompetitors$('astronaut lamp', null, [], { limit: 25, sortBy: 'market_score', excludeDigital: true })
      .subscribe(s => (res2 = s));

    expect(searchMarket).toHaveBeenCalledTimes(1);
    expect(searchMarket).toHaveBeenCalledWith('astronaut lamp', 25, 'market_score');
    expect((service as any).inFlight.size).toBe(1);

    subject.next(response());
    subject.complete();

    expect(res1?.rows.length).toBe(2);
    expect(res2?.rows.length).toBe(2);
    expect((service as any).inFlight.size).toBe(0);

    // Subsequent call uses cache
    service.fetchAndFuseCompetitors$('astronaut lamp').subscribe();
    expect(searchMarket).toHaveBeenCalledTimes(1);

    // Force refresh bypasses cache & clamps limit [10, 50]
    service.fetchAndFuseCompetitors$('astronaut lamp', null, [], { limit: 99, sortBy: 'estimated_sales', forceRefresh: true }).subscribe();
    expect(searchMarket).toHaveBeenCalledTimes(2);
    expect(searchMarket).toHaveBeenCalledWith('astronaut lamp', 50, 'estimated_sales');

    service.fetchAndFuseCompetitors$('dragon bookend', null, [], { limit: 3 }).subscribe();
    expect(searchMarket).toHaveBeenCalledWith('dragon bookend', 10, 'market_score');
  });

  it('degrades gracefully when the live search fails', (done) => {
    searchMarket.and.returnValue(throwError(() => new Error('boom')));
    let result: CompetitorMarketSnapshot | undefined;
    service.fetchAndFuseCompetitors$('anything').subscribe({
      next: snap => (result = snap),
      complete: () => {
        expect(result?.rows.length).toBe(0);
        expect((service as any).inFlight.size).toBe(0);
        done();
      }
    });
  });

  it('auto-excludes digital STL items when excludeDigital is true unless pinned or explicitly un-excluded, and maps thumbnailUrl', (done) => {
    searchMarket.and.returnValue(of({
      keyword: 'dragon bookend',
      total: 4,
      kpis: { medianPrice: 25, freeShippingRatioPct: 50, opportunityScore: 70, topTags: [] },
      listings: [
        listing(1, 'PhysicalShop', ['dragon bookend', 'fantasy decor'], {
          priceUsd: 40,
          thumbnailUrl: 'https://img.example/thumb-1.jpg'
        }),
        listing(2, 'StlShopFlag', ['dragon stl', '3d print'], {
          title: 'Dragon Model',
          priceUsd: 5,
          isDigital: true,
          listingType: 'download'
        }),
        listing(3, 'StlShopKeyword', ['stl file', 'instant download'], {
          title: 'Dragon STL File 3D Print File Digital Download',
          priceUsd: 6
        }),
        listing(4, 'NotStlPhysical', ['dragon bookend', '3d printed'], {
          title: 'Physical Item Only Not STL Dragon Bookend',
          priceUsd: 45
        })
      ]
    }));

    service.fetchAndFuseCompetitors$('dragon bookend', null, [], { excludeDigital: true }).subscribe(snap => {
      const r1 = snap.rows.find(r => r.listingId === 1)!;
      const r2 = snap.rows.find(r => r.listingId === 2)!;
      const r3 = snap.rows.find(r => r.listingId === 3)!;
      const r4 = snap.rows.find(r => r.listingId === 4)!;

      expect(r1.thumbnailUrl).toBe('https://img.example/thumb-1.jpg');
      expect(r1.isDigital).toBeFalse();
      expect(r1.excluded).toBeFalse();

      expect(r2.isDigital).toBeTrue();
      expect(r2.excluded).toBeTrue();
      expect(r2.excludeReason).toBe('digital');

      expect(r3.isDigital).toBeTrue();
      expect(r3.excluded).toBeTrue();
      expect(r3.excludeReason).toBe('digital');

      expect(r4.isDigital).toBeFalse();
      expect(r4.excluded).toBeFalse();

      // Re-scan keeping row 2 pinned and row 3 explicitly un-excluded
      const previous = [
        { ...r2, pinned: true, excluded: false },
        { ...r3, pinned: false, excluded: false }
      ];
      service.fetchAndFuseCompetitors$('dragon bookend', null, previous, { excludeDigital: true }).subscribe(snap2 => {
        expect(snap2.rows.find(r => r.listingId === 2)?.excluded).toBeFalse();
        expect(snap2.rows.find(r => r.listingId === 2)?.pinned).toBeTrue();
        expect(snap2.rows.find(r => r.listingId === 3)?.excluded).toBeFalse();

        // With excludeDigital: false on a fresh scan, digital items remain active
        service.fetchAndFuseCompetitors$('dragon bookend', null, [], { excludeDigital: false }).subscribe(snap3 => {
          expect(snap3.rows.find(r => r.listingId === 2)?.excluded).toBeFalse();
          expect(snap3.rows.find(r => r.listingId === 3)?.excluded).toBeFalse();
          done();
        });
      });
    });
  });

  it('computes IQR price bounds, flags extreme outliers when >= 6 active priced rows exist, and computes clean medianPriceUsd', (done) => {
    searchMarket.and.returnValue(of({
      keyword: 'desk lamp',
      total: 7,
      kpis: { medianPrice: 99, freeShippingRatioPct: 50, opportunityScore: 60, topTags: [] },
      listings: [
        listing(1, 'Shop1', ['desk lamp'], { priceUsd: 20 }),
        listing(2, 'Shop2', ['desk lamp'], { priceUsd: 22 }),
        listing(3, 'Shop3', ['desk lamp'], { priceUsd: 25 }),
        listing(4, 'Shop4', ['desk lamp'], { priceUsd: 28 }),
        listing(5, 'Shop5', ['desk lamp'], { priceUsd: 30 }),
        listing(6, 'Shop6', ['desk lamp'], { priceUsd: 32 }),
        listing(7, 'WholesaleOutlier', ['desk lamp'], { priceUsd: 450 })
      ]
    }));

    service.fetchAndFuseCompetitors$('desk lamp').subscribe(snap => {
      expect(snap.minPriceUsd).toBe(20);
      expect(snap.maxPriceUsd).toBe(450);
      expect(snap.p25PriceUsd).toBeGreaterThan(20);
      expect(snap.p75PriceUsd).toBeLessThan(450);
      expect(snap.rows.find(r => r.listingId === 7)?.isPriceOutlier).toBeTrue();
      expect(snap.rows.find(r => r.listingId === 3)?.isPriceOutlier).toBeFalse();
      // Non-outlier prices [20, 22, 25, 28, 30, 32] -> median (25+28)/2 = 26.5
      expect(snap.medianPriceUsd).toBe(26.5);
      done();
    });
  });

  it('classifies sales-weighted tag tiers into leader, opportunity, and saturated', () => {
    const makeRow = (id: number, tags: string[], extra: any = {}) => ({
      listingId: id,
      title: `Product ${id}`,
      shopName: `Shop${id}`,
      priceUsd: 35,
      estimatedMonthlySales: 1,
      estimatedMonthlyRevenue: 35,
      favorites: 5,
      views: 40,
      isBestseller: false,
      hasFreeShipping: true,
      tags,
      materials: ['PLA'],
      descriptionSnippet: '',
      imageUrl: '',
      thumbnailUrl: '',
      listingUrl: '',
      seoScore: 70,
      marketScore: 70,
      pinned: false,
      excluded: false,
      isDigital: false,
      isPriceOutlier: false,
      source: 'market_search' as const,
      ...extra
    });

    const rows = [
      makeRow(1, ['lamp', 'home decor', 'astronaut lamp', 'galaxy night light'], { isBestseller: true, estimatedMonthlySales: 90 }),
      makeRow(2, ['lamp', 'home decor', 'astronaut lamp', 'space nursery decor'], { pinned: true, estimatedMonthlySales: 40 }),
      makeRow(3, ['lamp', 'home decor', 'astronaut lamp'], { estimatedMonthlySales: 15 }),
      makeRow(4, ['lamp', 'home decor', 'astronaut lamp'], { estimatedMonthlySales: 12 }),
      makeRow(5, ['lamp', 'home decor', 'astronaut lamp'], { estimatedMonthlySales: 5 }),
      makeRow(6, ['lamp', 'home decor', 'astronaut lamp'], { estimatedMonthlySales: 4 }),
      makeRow(7, ['lamp', 'home decor', 'low demand niche'], { estimatedMonthlySales: 1 }),
      makeRow(8, ['lamp', 'home decor', 'low demand niche'], { estimatedMonthlySales: 2 }),
      makeRow(9, ['lamp', 'astronaut lamp'], { estimatedMonthlySales: 3 }),
      makeRow(10, ['lamp', 'astronaut lamp'], { estimatedMonthlySales: 2 })
    ];

    const insights = service.computeTagFrequencies(rows);
    const byTag = new Map(insights.map(t => [t.tag, t]));

    expect(byTag.get('lamp')?.tier).toBe('saturated'); // 1-word
    expect(byTag.get('home decor')?.tier).toBe('saturated'); // >=75% generic
    expect(byTag.get('astronaut lamp')?.tier).toBe('leader'); // multi-word >=25% high weighted
    expect(byTag.get('galaxy night light')?.tier).toBe('opportunity'); // <35% used by bestseller (avgSales 90)
    expect(byTag.get('space nursery decor')?.tier).toBe('opportunity'); // <35% used by pinned row
    expect(byTag.get('low demand niche')?.tier).toBe('leader'); // <35% but avgSales < 10 and not pinned -> else 'leader'

    // Sorted by weightedScore descending
    for (let i = 1; i < insights.length; i++) {
      expect(insights[i - 1].weightedScore).toBeGreaterThanOrEqual(insights[i].weightedScore);
    }
  });

  it('purely recalculates snapshot KPIs, tag tiers, sorting, and promptPreviewBlock without mutating input', (done) => {
    service.fetchAndFuseCompetitors$('astronaut lamp').subscribe(snap => {
      const origSnapshotCopy = JSON.parse(JSON.stringify(snap));
      const modified: CompetitorMarketSnapshot = {
        ...snap,
        rows: snap.rows.map(r => r.listingId === 2 ? { ...r, excluded: true } : { ...r, pinned: true })
      };

      const recalculated = service.recalculateSnapshot(modified);
      expect(snap).toEqual(origSnapshotCopy);
      expect(recalculated).not.toBe(modified);
      expect(recalculated.rows[0].listingId).toBe(1); // pinned row first
      expect(recalculated.rows[1].listingId).toBe(2); // excluded row last
      expect(recalculated.averageMonthlySales).toBe(10);
      expect(recalculated.medianPriceUsd).toBe(31);
      expect(recalculated.leaderTags.length).toBeGreaterThan(0);
      expect(recalculated.promptPreviewBlock).toContain('50/50');
      expect(recalculated.promptPreviewBlock).toContain('ANTI-COPY');
      done();
    });
  });

  it('excludes rows from the prompt, feeds leader + opportunity tags & price range, and keeps 50/50 + ANTI-COPY', () => {
    const baseSnap = service.recalculateSnapshot({
      searchKeyword: 'astronaut lamp',
      kpis: null,
      topTags: [],
      leaderTags: [],
      opportunityTags: [],
      minPriceUsd: 0,
      p25PriceUsd: 0,
      medianPriceUsd: 0,
      p75PriceUsd: 0,
      maxPriceUsd: 0,
      averageMonthlySales: 0,
      freeShippingRatioPct: 0,
      opportunityScore: 70,
      promptPreviewBlock: '',
      fetchedAtIso: new Date().toISOString(),
      rows: [
        {
          listingId: 1, title: 'Astronaut Lamp 1', shopName: 'SpaceShopOne', priceUsd: 30,
          estimatedMonthlySales: 80, estimatedMonthlyRevenue: 2400, favorites: 100, views: 500,
          isBestseller: true, hasFreeShipping: true, tags: ['astronaut lamp', 'cosmic night light'],
          materials: ['PLA'], descriptionSnippet: 'Cool lamp', imageUrl: '', thumbnailUrl: '',
          listingUrl: '', seoScore: 80, marketScore: 85, pinned: true, excluded: false,
          isDigital: false, isPriceOutlier: false, source: 'market_search'
        },
        {
          listingId: 2, title: 'Astronaut Lamp 2', shopName: 'CosmicCrafts', priceUsd: 40,
          estimatedMonthlySales: 10, estimatedMonthlyRevenue: 400, favorites: 20, views: 100,
          isBestseller: false, hasFreeShipping: true, tags: ['astronaut lamp'],
          materials: ['PLA'], descriptionSnippet: 'Cool lamp 2', imageUrl: '', thumbnailUrl: '',
          listingUrl: '', seoScore: 70, marketScore: 70, pinned: false, excluded: false,
          isDigital: false, isPriceOutlier: false, source: 'market_search'
        },
        {
          listingId: 3, title: 'Astronaut Lamp 3', shopName: 'ExcludedShop', priceUsd: 50,
          estimatedMonthlySales: 5, estimatedMonthlyRevenue: 250, favorites: 10, views: 50,
          isBestseller: false, hasFreeShipping: false, tags: ['astronaut lamp'],
          materials: ['PLA'], descriptionSnippet: 'Excluded lamp', imageUrl: '', thumbnailUrl: '',
          listingUrl: '', seoScore: 60, marketScore: 60, pinned: false, excluded: true,
          isDigital: false, isPriceOutlier: false, source: 'market_search'
        },
        {
          listingId: 4, title: 'Astronaut Lamp 4', shopName: 'NormalShop', priceUsd: 35,
          estimatedMonthlySales: 5, estimatedMonthlyRevenue: 175, favorites: 10, views: 50,
          isBestseller: false, hasFreeShipping: true, tags: ['astronaut lamp'],
          materials: ['PLA'], descriptionSnippet: 'Normal lamp', imageUrl: '', thumbnailUrl: '',
          listingUrl: '', seoScore: 65, marketScore: 65, pinned: false, excluded: false,
          isDigital: false, isPriceOutlier: false, source: 'market_search'
        }
      ]
    });

    const d = service.distillForPrompt(baseSnap)!;
    expect(d.activeCompetitorCount).toBe(3);
    expect(d.pinnedCount).toBe(1);
    expect(d.promptBlock).toContain('🔥');
    expect(d.promptBlock).toContain('💎');
    expect(d.promptBlock).toContain('cosmic night light');
    expect(d.promptBlock).toContain('$30.00–$40.00');
    expect(d.promptBlock).toContain('50/50');
    expect(d.promptBlock).toContain('ANTI-COPY');
    expect(d.forbiddenShopNames).toContain('ExcludedShop');
  });

  it('returns null when every row is excluded', (done) => {
    service.fetchAndFuseCompetitors$('astronaut lamp').subscribe(snap => {
      const rows = snap.rows.map(r => ({ ...r, excluded: true }));
      expect(service.distillForPrompt({ ...snap, rows })).toBeNull();
      done();
    });
  });

  it('strips competitor shop names and detects them in tags', () => {
    const forbidden = ['SpaceShopOne'];
    expect(service.stripForbiddenShopNames('Astronaut Lamp SpaceShopOne Gift', forbidden)).not.toContain('SpaceShopOne');
    expect(service.containsForbiddenShopName('spaceshopone lamp', forbidden)).toBeTrue();
    expect(service.containsForbiddenShopName('astronaut lamp', forbidden)).toBeFalse();
  });

  it('persists, deduplicates, caps at 5, and clears recent search history in localStorage', () => {
    expect(service.getRecentSearches()).toEqual([]);

    service.saveRecentSearch('a'); // <2 chars ignored
    expect(service.getRecentSearches()).toEqual([]);

    ['lamp one', 'lamp two', 'lamp three', 'lamp four', 'lamp five', 'lamp six'].forEach(q => {
      service.saveRecentSearch(q);
    });
    expect(service.getRecentSearches()).toEqual(['lamp six', 'lamp five', 'lamp four', 'lamp three', 'lamp two']);

    // Case-insensitive deduplication moves existing item to the front
    service.saveRecentSearch('LAMP THREE');
    expect(service.getRecentSearches()).toEqual(['LAMP THREE', 'lamp six', 'lamp five', 'lamp four', 'lamp two']);

    service.clearRecentSearches();
    expect(service.getRecentSearches()).toEqual([]);
  });
});
