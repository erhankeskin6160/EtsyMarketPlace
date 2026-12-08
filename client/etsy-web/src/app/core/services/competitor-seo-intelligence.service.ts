import { Injectable, inject } from '@angular/core';
import { Observable, of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import {
  EtsyApiService,
  MarketListingItemDto,
  MarketSearchResponseDto,
  MarketSummaryKpisDto,
  VariationMarketBenchmarkDto
} from './etsy-api.service';

export interface CompetitorIntelRow {
  listingId: number;
  title: string;
  shopName: string;
  priceUsd: number;
  estimatedMonthlySales: number;
  estimatedMonthlyRevenue: number;
  favorites: number;
  views: number;
  isBestseller: boolean;
  hasFreeShipping: boolean;
  tags: string[];
  materials: string[];
  descriptionSnippet: string;
  imageUrl: string;
  listingUrl: string;
  seoScore: number;
  marketScore: number;
  pinned: boolean;
  excluded: boolean;
  source: 'market_search' | 'pricing_agent' | 'fused';
}

export interface CompetitorMarketSnapshot {
  searchKeyword: string;
  rows: CompetitorIntelRow[];
  kpis: MarketSummaryKpisDto | null;
  topTags: { tag: string; count: number; usagePct: number }[];
  medianPriceUsd: number;
  freeShippingRatioPct: number;
  opportunityScore: number;
  fetchedAtIso: string;
}

export interface DistilledCompetitorPromptContext {
  searchKeyword: string;
  activeCompetitorCount: number;
  pinnedCount: number;
  medianPriceUsd: number;
  freeShippingRatioPct: number;
  winningFrontHooks: string[];
  provenLeaderTags: { tag: string; pct: number }[];
  opportunityGapHints: string[];
  commonMaterials: string[];
  forbiddenShopNames: string[];
  promptBlock: string;
}

const TR_TO_EN_PRODUCT_TERMS: Record<string, string> = {
  'astronot': 'astronaut',
  'gece lambası': 'night light',
  'gece lambasi': 'night light',
  'lamba': 'lamp',
  'lambası': 'lamp',
  'lambasi': 'lamp',
  'ışıklı': 'led light',
  'isikli': 'led light',
  'kitap desteği': 'bookend',
  'kitap destegi': 'bookend',
  'kitaplık': 'bookshelf',
  'ejderha': 'dragon',
  'heykel': 'statue',
  'heykelcik': 'figurine',
  'figür': 'figure',
  'figur': 'figure',
  'büst': 'bust',
  'bust': 'bust',
  'duvar sanatı': 'wall art',
  'duvar dekoru': 'wall decor',
  'masa dekoru': 'desk decor',
  'kulaklık standı': 'headphone stand',
  'kulaklik standi': 'headphone stand',
  'bileklik': 'bracelet',
  'yüzük': 'ring',
  'yuzuk': 'ring',
  'kolye': 'necklace',
  'küpe': 'earrings',
  'kupe': 'earrings',
  'taç': 'crown',
  'tac': 'crown',
  'maske': 'mask',
  'kask': 'helmet',
  'kupa': 'mug',
  'bardak': 'cup',
  'vazo': 'vase',
  'saksı': 'planter',
  'saksi': 'planter',
  'anahtarlık': 'keychain',
  'anahtarlik': 'keychain',
  'çanta': 'bag',
  'canta': 'bag',
  'ahşap': 'wood',
  'ahsap': 'wood',
  'deri': 'leather',
  'seramik': 'ceramic',
  'el yapımı': 'handmade',
  'el yapimi': 'handmade',
  'hediye': 'gift',
  'dekor': 'decor',
  'dekoratif': 'decorative'
};

const TR_NOISE_WORDS = new Set([
  've', 'ile', 'için', 'icin', 'olan', 'özel', 'ozel', 'yeni', 'adet', 'boyut', 'boy', 'taban', 'dahil',
  'renk', 'model', 'tasarım', 'tasarim', 'ürün', 'urun', 'cm', 'mm', 'adet', 'set', 'fiyata', 'pilsiz',
  'ışıksız', 'isiksiz', 'sabit', 'kutu', 'içeriği', 'icerigi'
]);

const CACHE_TTL_MS = 15 * 60 * 1000;

@Injectable({
  providedIn: 'root'
})
export class CompetitorSeoIntelligenceService {
  private etsyApi = inject(EtsyApiService);
  private cache = new Map<string, { expiresAt: number; response: MarketSearchResponseDto }>();

  /**
   * Builds a clean, high-intent 2-5 word English Etsy search query from raw Turkish/English seller inputs.
   */
  public buildEnglishMarketQuery(rawTitle?: string, sellerNotes?: string, categoryPath?: string, explicitOverride?: string): string {
    const manual = (explicitOverride || '').trim();
    if (manual.length >= 2) {
      return manual.slice(0, 80);
    }

    const primarySource = (rawTitle || '').trim() || (sellerNotes || '').split(/\r?\n/)[0]?.trim() || '';
    let working = primarySource.toLowerCase();

    // Multi-word Turkish phrase replacements first
    const sortedEntries = Object.entries(TR_TO_EN_PRODUCT_TERMS).sort((a, b) => b[0].length - a[0].length);
    for (const [trTerm, enTerm] of sortedEntries) {
      if (working.includes(trTerm)) {
        working = working.split(trTerm).join(` ${enTerm} `);
      }
    }

    // Strip measurements and punctuation
    working = working
      .replace(/\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|gr|kg|ml|oz)\b/gi, ' ')
      .replace(/[^a-z0-9ğüşöçı\s-]/gi, ' ');

    const tokens = working
      .split(/\s+/)
      .map(t => t.trim())
      .filter(t => t.length >= 2 && !TR_NOISE_WORDS.has(t) && !/[ğüşöçı]/i.test(t) && !/^\d+$/.test(t));

    const uniqueTokens: string[] = [];
    for (const tok of tokens) {
      if (!uniqueTokens.includes(tok)) {
        uniqueTokens.push(tok);
      }
      if (uniqueTokens.length >= 4) break;
    }

    if (uniqueTokens.length >= 2) {
      return uniqueTokens.join(' ');
    }

    // Fallback to leaf category name + any single English token found
    const leaf = (categoryPath || '').split('>').map(s => s.trim()).filter(Boolean).pop() || '';
    const cleanLeaf = leaf.replace(/&/g, ' ').replace(/\s+/g, ' ').trim().toLowerCase();
    const combined = [...uniqueTokens, ...cleanLeaf.split(/\s+/).filter(Boolean)].slice(0, 4);
    return combined.join(' ').trim();
  }

  /**
   * Hybrid Fusion: Combines live /api/etsy/market/search (cached 15 min) with existing Pricing Agent competitors.
   */
  public fetchAndFuseCompetitors$(
    searchKeyword: string,
    pricingBenchmark?: VariationMarketBenchmarkDto | null,
    existingRows: CompetitorIntelRow[] = [],
    forceRefresh = false
  ): Observable<CompetitorMarketSnapshot> {
    const cleanKw = (searchKeyword || '').trim();
    if (!cleanKw) {
      return of(this.fuseIntoSnapshot('', null, pricingBenchmark, existingRows));
    }

    const cacheKey = cleanKw.toLowerCase();
    const now = Date.now();
    const cached = !forceRefresh ? this.cache.get(cacheKey) : undefined;

    if (cached && cached.expiresAt > now) {
      return of(this.fuseIntoSnapshot(cleanKw, cached.response, pricingBenchmark, existingRows));
    }

    return this.etsyApi.searchMarket(cleanKw, 25, 'market_score').pipe(
      map(res => {
        if (res && Array.isArray(res.listings) && res.listings.length > 0) {
          this.cache.set(cacheKey, { expiresAt: Date.now() + CACHE_TTL_MS, response: res });
        }
        return this.fuseIntoSnapshot(cleanKw, res, pricingBenchmark, existingRows);
      }),
      catchError(err => {
        console.warn('[CompetitorSeoIntelligenceService] Canlı pazar araması hatası:', err);
        return of(this.fuseIntoSnapshot(cleanKw, null, pricingBenchmark, existingRows));
      })
    );
  }

  /**
   * Immediately converts Pricing Agent benchmark competitors into snapshot rows (0 ms, no network) when available.
   */
  public fuseFromPricingBenchmarkOnly(
    keyword: string,
    pricingBenchmark: VariationMarketBenchmarkDto | null | undefined,
    existingRows: CompetitorIntelRow[] = []
  ): CompetitorMarketSnapshot {
    return this.fuseIntoSnapshot(keyword, null, pricingBenchmark, existingRows);
  }

  private fuseIntoSnapshot(
    keyword: string,
    marketRes: MarketSearchResponseDto | null,
    pricingBenchmark?: VariationMarketBenchmarkDto | null,
    existingRows: CompetitorIntelRow[] = []
  ): CompetitorMarketSnapshot {
    const stateMap = new Map<number, { pinned: boolean; excluded: boolean }>();
    for (const prev of existingRows) {
      stateMap.set(prev.listingId, { pinned: !!prev.pinned, excluded: !!prev.excluded });
    }

    const rowMap = new Map<number, CompetitorIntelRow>();

    // 1. Rich Market Search listings (includes 13 tags, materials, descriptions, sales)
    for (const item of (marketRes?.listings || [])) {
      if (!item || !item.id) continue;
      const st = stateMap.get(item.id);
      rowMap.set(item.id, this.mapMarketItemToRow(item, st?.pinned ?? false, st?.excluded ?? false));
    }

    // 2. Fuse Pricing Agent scanned/top competitors
    const agentList = [
      ...(pricingBenchmark?.topCompetitors || []),
      ...(pricingBenchmark?.scannedCompetitors || [])
    ];
    for (const comp of agentList) {
      if (!comp || !comp.listingId || comp.isOutlierFiltered) continue;
      const existing = rowMap.get(comp.listingId);
      if (existing) {
        existing.source = 'fused';
        if (!existing.isBestseller && comp.isBestseller) existing.isBestseller = true;
        if (!existing.estimatedMonthlySales && comp.estimatedMonthlySales) {
          existing.estimatedMonthlySales = comp.estimatedMonthlySales;
          existing.estimatedMonthlyRevenue = Number((comp.estimatedMonthlySales * existing.priceUsd).toFixed(2));
        }
      } else {
        const st = stateMap.get(comp.listingId);
        rowMap.set(comp.listingId, {
          listingId: comp.listingId,
          title: (comp.title || '').trim(),
          shopName: (comp.shopName || '').trim(),
          priceUsd: Number(comp.priceUsd) || 0,
          estimatedMonthlySales: Number(comp.estimatedMonthlySales) || 0,
          estimatedMonthlyRevenue: Number(((Number(comp.estimatedMonthlySales) || 0) * (Number(comp.priceUsd) || 0)).toFixed(2)),
          favorites: Number(comp.favorites) || 0,
          views: Number(comp.views) || 0,
          isBestseller: !!comp.isBestseller,
          hasFreeShipping: !!comp.hasFreeShipping,
          tags: [],
          materials: [],
          descriptionSnippet: '',
          imageUrl: comp.imageUrl || '',
          listingUrl: comp.listingUrl || `https://www.etsy.com/listing/${comp.listingId}`,
          seoScore: 0,
          marketScore: Number(comp.marketScore) || 0,
          pinned: st?.pinned ?? false,
          excluded: st?.excluded ?? false,
          source: 'pricing_agent'
        });
      }
    }

    const rows = Array.from(rowMap.values()).sort((a, b) => {
      if (a.pinned !== b.pinned) return a.pinned ? -1 : 1;
      if (a.excluded !== b.excluded) return a.excluded ? 1 : -1;
      if (a.isBestseller !== b.isBestseller) return a.isBestseller ? -1 : 1;
      return (b.estimatedMonthlySales - a.estimatedMonthlySales) || (b.marketScore - a.marketScore);
    });

    const topTags = this.computeTagFrequencies(rows, marketRes?.kpis);
    const activePrices = rows.filter(r => !r.excluded && r.priceUsd > 0).map(r => r.priceUsd).sort((a, b) => a - b);
    const computedMedian = activePrices.length > 0
      ? activePrices[Math.floor(activePrices.length / 2)]
      : 0;

    const medianPriceUsd = Number(marketRes?.kpis?.medianPrice || pricingBenchmark?.medianPriceUsd || computedMedian || 0);
    const freeShippingRatioPct = Number(
      marketRes?.kpis?.freeShippingRatioPct ??
      pricingBenchmark?.freeShippingRatioPct ??
      (rows.length > 0 ? Math.round((rows.filter(r => r.hasFreeShipping).length / rows.length) * 100) : 0)
    );
    const opportunityScore = Number(marketRes?.kpis?.opportunityScore || 0);

    return {
      searchKeyword: keyword,
      rows,
      kpis: marketRes?.kpis || null,
      topTags,
      medianPriceUsd: Number(medianPriceUsd.toFixed(2)),
      freeShippingRatioPct: Math.round(freeShippingRatioPct),
      opportunityScore,
      fetchedAtIso: new Date().toISOString()
    };
  }

  private mapMarketItemToRow(item: MarketListingItemDto, pinned: boolean, excluded: boolean): CompetitorIntelRow {
    return {
      listingId: item.id,
      title: (item.title || '').trim(),
      shopName: (item.shopName || '').trim(),
      priceUsd: Number(item.priceUsd) || 0,
      estimatedMonthlySales: Number(item.estimatedMonthlySales) || 0,
      estimatedMonthlyRevenue: Number(item.estimatedMonthlyRevenue) || 0,
      favorites: Number(item.favorites) || 0,
      views: Number(item.views) || 0,
      isBestseller: !!item.isBestseller,
      hasFreeShipping: !!item.hasFreeShipping,
      tags: Array.isArray(item.tags) ? item.tags.map(t => String(t).toLowerCase().trim()).filter(Boolean).slice(0, 13) : [],
      materials: Array.isArray(item.materials) ? item.materials.map(m => String(m).trim()).filter(Boolean) : [],
      descriptionSnippet: (item.description || '').replace(/\s+/g, ' ').trim().slice(0, 320),
      imageUrl: item.imageUrl || item.imageUrls?.[0] || '',
      listingUrl: item.listingUrl || `https://www.etsy.com/listing/${item.id}`,
      seoScore: Number(item.seoScore) || 0,
      marketScore: Number(item.marketScore) || 0,
      pinned,
      excluded,
      source: 'market_search'
    };
  }

  public computeTagFrequencies(
    rows: CompetitorIntelRow[],
    kpis?: MarketSummaryKpisDto | null
  ): { tag: string; count: number; usagePct: number }[] {
    const activeWithTags = rows.filter(r => !r.excluded && r.tags && r.tags.length > 0);
    if (activeWithTags.length > 0) {
      const freq = new Map<string, number>();
      for (const row of activeWithTags) {
        const weight = row.pinned ? 2 : 1;
        const uniqueRowTags = new Set(row.tags.map(t => t.toLowerCase().trim()).filter(t => t.length > 0 && t.length <= 20));
        for (const t of uniqueRowTags) {
          freq.set(t, (freq.get(t) || 0) + weight);
        }
      }
      const denom = activeWithTags.reduce((acc, r) => acc + (r.pinned ? 2 : 1), 0) || 1;
      return Array.from(freq.entries())
        .map(([tag, count]) => ({
          tag,
          count,
          usagePct: Math.min(100, Math.round((count / denom) * 100))
        }))
        .sort((a, b) => b.count - a.count)
        .slice(0, 20);
    }

    if (kpis?.topTags && kpis.topTags.length > 0) {
      return kpis.topTags
        .filter(t => t.tag && t.tag.length <= 20)
        .map(t => ({
          tag: t.tag.toLowerCase().trim(),
          count: t.count,
          usagePct: Math.round(t.usagePercentage)
        }))
        .slice(0, 20);
    }

    return [];
  }

  /**
   * Distills active (non-excluded) live competitors into a high-density ~350-token Balanced Market Synthesis block
   * with strict Anti-Copy Guard for all 6 AI providers.
   */
  public distillForPrompt(snapshot: CompetitorMarketSnapshot | null | undefined): DistilledCompetitorPromptContext | null {
    if (!snapshot || !Array.isArray(snapshot.rows)) return null;
    const activeRows = snapshot.rows.filter(r => !r.excluded && r.title.trim().length > 0);
    if (activeRows.length === 0) return null;

    const prioritized = [...activeRows].sort((a, b) => {
      if (a.pinned !== b.pinned) return a.pinned ? -1 : 1;
      if (a.isBestseller !== b.isBestseller) return a.isBestseller ? -1 : 1;
      return (b.estimatedMonthlySales - a.estimatedMonthlySales) || (b.marketScore - a.marketScore);
    });

    const forbiddenShopNames = Array.from(
      new Set(
        snapshot.rows
          .map(r => (r.shopName || '').trim())
          .filter(name => name.length >= 3)
      )
    );

    // 1. Winning Front-55-Char Mobile Hooks (sanitized from competitor shop names)
    const winningFrontHooks = prioritized
      .slice(0, 6)
      .map(r => {
        const hook = this.stripForbiddenShopNames(r.title.slice(0, 75).trim(), forbiddenShopNames);
        const badge = r.pinned ? '[PINNED BENCHMARK]' : (r.isBestseller ? '[BESTSELLER]' : `[~${r.estimatedMonthlySales}/mo]`);
        return `${badge} ($${r.priceUsd.toFixed(2)}): "${hook}"`;
      });

    // 2. Proven Market-Leader Long-Tail Tags (multi-word <=20 chars preferred)
    const liveTagFreqs = this.computeTagFrequencies(activeRows, snapshot.kpis);
    const provenLeaderTags = liveTagFreqs
      .filter(t => t.tag.split(/\s+/).length >= 2 && t.tag.length <= 20 && !this.containsForbiddenShopName(t.tag, forbiddenShopNames))
      .slice(0, 12)
      .map(t => ({ tag: t.tag, pct: t.usagePct }));

    // 3. Common Materials
    const matFreq = new Map<string, number>();
    for (const r of activeRows) {
      for (const m of (r.materials || [])) {
        const cleanM = m.trim();
        if (cleanM) matFreq.set(cleanM, (matFreq.get(cleanM) || 0) + 1);
      }
    }
    const commonMaterials = Array.from(matFreq.entries())
      .sort((a, b) => b[1] - a[1])
      .slice(0, 5)
      .map(([m]) => m);

    // 4. Competitor Description & Clarity Gaps (CRO Advantage)
    const opportunityGapHints: string[] = [];
    const withDesc = activeRows.filter(r => r.descriptionSnippet.length > 25);
    if (withDesc.length >= 3) {
      const missingSizeRatio = withDesc.filter(r => !/\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in)\b/i.test(r.descriptionSnippet)).length / withDesc.length;
      const missingBoxRatio = withDesc.filter(r => !/\b(included|includes|in the box|package|comes with|stand)\b/i.test(r.descriptionSnippet)).length / withDesc.length;
      const missingGiftRatio = withDesc.filter(r => !/\b(gift for|perfect for|housewarming|birthday|anniversary)\b/i.test(r.descriptionSnippet)).length / withDesc.length;

      if (missingSizeRatio >= 0.5) {
        opportunityGapHints.push(`${Math.round(missingSizeRatio * 100)}% of top competitors bury or omit clear cm/inch dimensions in their opening — highlight confirmed sizing clearly.`);
      }
      if (missingBoxRatio >= 0.5) {
        opportunityGapHints.push(`${Math.round(missingBoxRatio * 100)}% of competitors fail to clarify package contents/stand inclusion early — answer "What is in the box" transparently.`);
      }
      if (missingGiftRatio >= 0.5) {
        opportunityGapHints.push('Most competitors write dry spec lists without GEO/Gift Mode buyer personas — win conversion with vivid gifting & room-styling hooks.');
      }
    }
    if (snapshot.freeShippingRatioPct >= 60) {
      opportunityGapHints.push(`${snapshot.freeShippingRatioPct}% of competitors offer Free Shipping (Median price: $${snapshot.medianPriceUsd.toFixed(2)}) — emphasize artisan quality, protective packaging, and gift-worthiness.`);
    }

    const pinnedCount = activeRows.filter(r => r.pinned).length;
    const leaderTagsText = provenLeaderTags.length > 0
      ? provenLeaderTags.map(t => `"${t.tag}" (${t.pct}%)`).join(', ')
      : '(extract high-intent 2-3 word phrases from winning competitor title hooks above)';

    const promptBlock = `=====================================================================
LIVE ETSY COMPETITOR MARKET INTELLIGENCE (REAL DATA — "${snapshot.searchKeyword}")
=====================================================================
- Active Benchmarks Analyzed: ${activeRows.length} live Etsy listings${pinnedCount > 0 ? ` (${pinnedCount} seller-pinned priority benchmarks)` : ''} | Market Median Price: $${snapshot.medianPriceUsd.toFixed(2)} | Free Shipping Ratio: ${snapshot.freeShippingRatioPct}%
- Top-Selling Competitor Front-Loaded Title Hooks:
  ${winningFrontHooks.join('\n  ')}
- Proven High-Traffic Competitor Long-Tail Tags (Usage %):
  ${leaderTagsText}
${commonMaterials.length > 0 ? `- Common Niche Materials Seen in Top Sellers: ${commonMaterials.join(', ')}\n` : ''}${opportunityGapHints.length > 0 ? `- Competitor Conversion & Clarity Weaknesses to Outperform:\n  • ${opportunityGapHints.join('\n  • ')}\n` : ''}
BALANCED MARKET SYNTHESIS & STRICT ANTI-COPY GUARD (MANDATORY):
1. TITLES: Study the front-loaded buyer keywords in top-selling hooks above so we rank for proven demand, then craft 100% ORIGINAL, superior titles tailored ONLY to OUR product's real specs. NEVER copy a competitor title verbatim!
2. 13 TAGS (BALANCED 50/50 SPLIT): Select 5 to 8 proven high-traffic long-tail tags from the market leaders above (ONLY if 100% truthful for our product), and dedicate the remaining 5 to 8 tag slots to high-intent opportunity/gap long-tail phrases (recipient persona, occasion/Gift Mode, specific room/aesthetic) that competitors missed.
3. DESCRIPTION & GEO: Out-convert competitors by directly closing the clarity weaknesses listed above (using ONLY seller-confirmed facts — NEVER hallucinate missing specs!).
4. STRICT ANTI-COPY GUARD: NEVER output any competitor shop/brand name (${forbiddenShopNames.slice(0, 15).join(', ') || 'any third-party shop name'}) in titles, tags, materials, or description!`;

    return {
      searchKeyword: snapshot.searchKeyword,
      activeCompetitorCount: activeRows.length,
      pinnedCount,
      medianPriceUsd: snapshot.medianPriceUsd,
      freeShippingRatioPct: snapshot.freeShippingRatioPct,
      winningFrontHooks,
      provenLeaderTags,
      opportunityGapHints,
      commonMaterials,
      forbiddenShopNames,
      promptBlock
    };
  }

  public stripForbiddenShopNames(text: string, forbiddenShopNames?: string[]): string {
    if (!text || !Array.isArray(forbiddenShopNames) || forbiddenShopNames.length === 0) return text;
    let out = text;
    for (const shop of forbiddenShopNames) {
      const clean = (shop || '').trim();
      if (clean.length < 4) continue;
      const escaped = clean.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
      out = out.replace(new RegExp(`\\b${escaped}\\b`, 'gi'), '').replace(/\s+/g, ' ').trim();
    }
    return out.replace(/^[,|\-–\s]+|[,|\-–\s]+$/g, '').trim();
  }

  public containsForbiddenShopName(tag: string, forbiddenShopNames?: string[]): boolean {
    if (!tag || !Array.isArray(forbiddenShopNames)) return false;
    const lower = tag.toLowerCase();
    return forbiddenShopNames.some(s => {
      const clean = (s || '').trim().toLowerCase();
      return clean.length >= 4 && lower.includes(clean);
    });
  }
}
