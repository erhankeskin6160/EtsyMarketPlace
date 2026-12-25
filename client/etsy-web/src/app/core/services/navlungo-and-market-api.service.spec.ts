import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NavlungoApiService } from './navlungo-api.service';
import { EtsyMarketResearchApiService } from './etsy-market-research-api.service';

describe('Domain API Services (NavlungoApiService & EtsyMarketResearchApiService)', () => {
  let httpMock: HttpTestingController;
  let navlungoApi: NavlungoApiService;
  let marketApi: EtsyMarketResearchApiService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
    navlungoApi = TestBed.inject(NavlungoApiService);
    marketApi = TestBed.inject(EtsyMarketResearchApiService);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('NavlungoApiService encodes returnUrl for OAuth connect URL', () => {
    navlungoApi.getOAuthConnectUrl('/orders?tab=carriers').subscribe();
    const req = httpMock.expectOne(r => r.url.includes('/api/etsy/shipping/navlungo/oauth/connect-url'));
    expect(req.request.method).toBe('GET');
    expect(req.request.url).toContain(encodeURIComponent('/orders?tab=carriers'));
    req.flush({ authorizeUrl: 'https://navlungo.test', state: 'st', callbackUrl: '', environment: 'Qa' });
  });

  it('NavlungoApiService posts void shipment with encoded shipmentId', () => {
    navlungoApi.voidShipment('SHP/123').subscribe();
    const req = httpMock.expectOne(r => r.url.endsWith('/api/etsy/shipping/navlungo/shipments/SHP%2F123/void'));
    expect(req.request.method).toBe('POST');
    req.flush({ ok: true });
  });

  it('EtsyMarketResearchApiService trims keyword and sends query params on searchMarket', () => {
    marketApi.searchMarket('  dragon lamp  ', 30, 'market_score', 'shop-99').subscribe();
    const req = httpMock.expectOne(r => r.url.endsWith('/api/etsy/market/search'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('keyword')).toBe('dragon lamp');
    expect(req.request.params.get('limit')).toBe('30');
    expect(req.request.params.get('shopId')).toBe('shop-99');
    req.flush({ keyword: 'dragon lamp', total: 0, kpis: {} as any, listings: [] });
  });

  it('EtsyMarketResearchApiService queries review refund intelligence with shopId and lookbackDays', () => {
    marketApi.getReviewRefundIntelligence(90, 25, 'shop-42').subscribe();
    const req = httpMock.expectOne(r => r.url.includes('/api/etsy/conversion/review-refund-intelligence'));
    expect(req.request.method).toBe('GET');
    expect(req.request.url).toContain('shopId=shop-42');
    expect(req.request.url).toContain('lookbackDays=90');
    expect(req.request.url).toContain('limit=25');
    req.flush({ shopId: 'shop-42', listings: [] } as any);
  });
});
