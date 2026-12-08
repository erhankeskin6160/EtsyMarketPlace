import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CompetitorSeoIntelligenceService } from './competitor-seo-intelligence.service';
import { EtsyApiService } from './etsy-api.service';

describe('CompetitorSeoIntelligenceService', () => {
  let service: CompetitorSeoIntelligenceService;
  let searchMarket: jasmine.Spy;

  const listing = (id: number, shop: string, tags: string[], extra: any = {}) => ({
    id, title: `Astronaut Night Light ${id} by ${shop} for space lovers room decor`, priceUsd: 30 + id,
    shopName: shop, estimatedMonthlySales: 10 * id, estimatedMonthlyRevenue: 300 * id, favorites: 5, views: 50,
    isBestseller: false, hasFreeShipping: true, tags, materials: ['PLA'], description: 'A lamp', imageUrl: '',
    listingUrl: '', seoScore: 50, marketScore: 60, ...extra
  });

  const response = (): any => ({
    kpis: { medianPrice: 33, freeShippingRatioPct: 100, opportunityScore: 70, topTags: [] },
    listings: [
      listing(1, 'SpaceShopOne', ['astronaut lamp', 'space gift']),
      listing(2, 'CosmicCrafts', ['astronaut lamp', 'nursery decor'])
    ]
  });

  beforeEach(() => {
    searchMarket = jasmine.createSpy('searchMarket').and.callFake(() => of(response()));
    TestBed.configureTestingModule({
      providers: [{ provide: EtsyApiService, useValue: { searchMarket } }]
    });
    service = TestBed.inject(CompetitorSeoIntelligenceService);
  });

  it('builds an English query from Turkish input and honors manual override', () => {
    const q = service.buildEnglishMarketQuery('Astronot gece lambası 20 cm');
    expect(q).toContain('astronaut');
    expect(service.buildEnglishMarketQuery('x', '', '', 'space lamp')).toBe('space lamp');
  });

  it('fetches live competitors and caches the response (15 min)', (done) => {
    service.fetchAndFuseCompetitors$('astronaut lamp').subscribe(snap => {
      expect(snap.rows.length).toBe(2);
      expect(snap.topTags[0].tag).toBe('astronaut lamp');
      service.fetchAndFuseCompetitors$('astronaut lamp').subscribe(() => {
        expect(searchMarket).toHaveBeenCalledTimes(1);
        done();
      });
    });
  });

  it('degrades gracefully when the live search fails', (done) => {
    searchMarket.and.returnValue(throwError(() => new Error('boom')));
    service.fetchAndFuseCompetitors$('anything').subscribe(snap => {
      expect(snap.rows.length).toBe(0);
      done();
    });
  });

  it('excludes rows from the prompt and weights pinned rows', (done) => {
    service.fetchAndFuseCompetitors$('astronaut lamp').subscribe(snap => {
      const rows = snap.rows.map(r => r.listingId === 2 ? { ...r, excluded: true } : { ...r, pinned: true });
      const d = service.distillForPrompt({ ...snap, rows })!;
      expect(d.activeCompetitorCount).toBe(1);
      expect(d.pinnedCount).toBe(1);
      expect(d.promptBlock).toContain('50/50');
      expect(d.promptBlock).toContain('ANTI-COPY');
      done();
    });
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
});
