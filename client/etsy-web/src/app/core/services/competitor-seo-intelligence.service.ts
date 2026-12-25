import { appLogger } from '../utils/app-logger.util';
import { Injectable, inject } from '@angular/core';
import { Observable, of } from 'rxjs';
import { catchError, finalize, map, shareReplay, tap } from 'rxjs/operators';
import {
  EtsyApiService,
  MarketListingItemDto,
  MarketSearchResponseDto,
  MarketSummaryKpisDto,
  VariationMarketBenchmarkDto
} from './etsy-api.service';

export type CompetitorTagTier = 'leader' | 'opportunity' | 'saturated';

export interface CompetitorTagInsight {
  tag: string;
  count: number;
  usagePct: number;
  weightedScore: number;
  avgSales: number;
  tier: CompetitorTagTier;
}

export interface CompetitorScanOptions {
  limit?: number;
  sortBy?: string;
  excludeDigital?: boolean;
  forceRefresh?: boolean;
}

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
  thumbnailUrl: string;
  listingUrl: string;
  seoScore: number;
  marketScore: number;
  pinned: boolean;
  excluded: boolean;
  isDigital: boolean;
  isPriceOutlier: boolean;
  excludeReason?: 'manual' | 'digital' | 'outlier';
  source: 'market_search' | 'pricing_agent' | 'fused';
}

export interface CompetitorMarketSnapshot {
  searchKeyword: string;
  rows: CompetitorIntelRow[];
  kpis: MarketSummaryKpisDto | null;
  topTags: CompetitorTagInsight[];
  leaderTags: CompetitorTagInsight[];
  opportunityTags: CompetitorTagInsight[];
  minPriceUsd: number;
  p25PriceUsd: number;
  medianPriceUsd: number;
  p75PriceUsd: number;
  maxPriceUsd: number;
  averageMonthlySales: number;
  freeShippingRatioPct: number;
  opportunityScore: number;
  promptPreviewBlock: string;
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

// i18n-allow-tr-start
const TR_TO_EN_PRODUCT_TERMS: Record<string, string> = {
  // Lighting & Lamps
  'çocuk odası lambası': 'kids room lamp',
  'cocuk odasi lambasi': 'kids room lamp',
  'gece lambası': 'night light',
  'gece lambasi': 'night light',
  'masa lambası': 'desk lamp',
  'masa lambasi': 'desk lamp',
  'duvar lambası': 'wall sconce',
  'duvar lambasi': 'wall sconce',
  'başucu lambası': 'bedside lamp',
  'basucu lambasi': 'bedside lamp',
  'ay lambası': 'moon lamp',
  'ay lambasi': 'moon lamp',
  'neon tabela': 'neon sign',
  'led ışık': 'led light',
  'led isik': 'led light',
  'lamba': 'lamp',
  'lambası': 'lamp',
  'lambasi': 'lamp',
  'abajur': 'lampshade',
  'ışıklı': 'led light',
  'isikli': 'led light',
  'ışık': 'light',
  'isik': 'light',
  'litofan': 'lithophane',

  // 3D Print, Desk & Tech Accessories
  '3d baskı': '3d printed',
  '3d baski': '3d printed',
  '3d yazıcı': '3d printed',
  '3d yazici': '3d printed',
  'kulaklık standı': 'headphone stand',
  'kulaklik standi': 'headphone stand',
  'telefon standı': 'phone stand',
  'telefon standi': 'phone stand',
  'tablet standı': 'tablet stand',
  'tablet standi': 'tablet stand',
  'oyun kolu standı': 'controller stand',
  'oyun kolu standi': 'controller stand',
  'kontrolcü standı': 'controller holder',
  'kontrolcu standi': 'controller holder',
  'klavye bilek desteği': 'keyboard wrist rest',
  'klavye tutucu': 'keyboard stand',
  'kablo düzenleyici': 'cable organizer',
  'kablo duzenleyici': 'cable organizer',
  'kablo tutucu': 'cable holder',
  'masa düzenleyici': 'desk organizer',
  'masa duzenleyici': 'desk organizer',
  'kalemlik': 'pen holder',
  'kartvizitlik': 'business card holder',
  'stant': 'stand',
  'standı': 'stand',
  'standi': 'stand',
  'tutucu': 'holder',
  'askılık': 'wall rack',
  'askilik': 'wall rack',
  'askı': 'hook',
  'aski': 'hook',

  // Figurines, Statues, Fantasy & Collectibles
  'astronot': 'astronaut',
  'ejderha': 'dragon',
  'kafatası': 'skull',
  'kafatasi': 'skull',
  'iskelet': 'skeleton',
  'heykelcik': 'figurine',
  'heykel': 'statue',
  'figür': 'figure',
  'figur': 'figure',
  'büst': 'bust',
  'bust': 'bust',
  'biblo': 'figurine',
  'minyatür': 'miniature',
  'minyatur': 'miniature',
  'diorama': 'diorama',
  'samuray': 'samurai',
  'şövalye': 'knight',
  'sovalye': 'knight',
  'mitoloji': 'mythology',
  'gotik': 'gothic',
  'baykuş': 'owl',
  'baykus': 'owl',
  'kurt': 'wolf',
  'aslan': 'lion',
  'kartal': 'eagle',
  'kelebek': 'butterfly',
  'kedi figürü': 'cat figurine',
  'kedi figuru': 'cat figurine',
  'köpek figürü': 'dog figurine',
  'kopek figuru': 'dog figurine',

  // Books, Props & Cosplay
  'kitap desteği': 'bookend',
  'kitap destegi': 'bookend',
  'kitap ayracı': 'bookmark',
  'kitap ayraci': 'bookmark',
  'kitaplık': 'bookshelf',
  'kitaplik': 'bookshelf',
  'maske': 'mask',
  'miğfer': 'helmet',
  'migfer': 'helmet',
  'kask': 'helmet',
  'kılıç': 'sword',
  'kilic': 'sword',
  'sihirli asa': 'magic wand',
  'kostüm': 'costume',
  'kostum': 'costume',

  // Home Decor & Living
  'metal duvar sanatı': 'metal wall art',
  'kanvas tablo': 'canvas wall art',
  'ahşap tablo': 'wood wall art',
  'ahsap tablo': 'wood wall art',
  'duvar sanatı': 'wall art',
  'duvar sanati': 'wall art',
  'duvar dekoru': 'wall decor',
  'masa dekoru': 'desk decor',
  'ev dekorasyonu': 'home decor',
  'ev dekoru': 'home decor',
  'oda dekoru': 'room decor',
  'bebek odası': 'nursery decor',
  'bebek odasi': 'nursery decor',
  'çocuk odası': 'kids room',
  'cocuk odasi': 'kids room',
  'oyun odası': 'gaming room',
  'oyun odasi': 'gaming room',
  'ofis dekoru': 'office decor',
  'dekorasyon': 'home decor',
  'dekoratif': 'decorative',
  'dekor': 'decor',
  'tablo': 'wall art',
  'duvar saati': 'wall clock',
  'duvar rafı': 'wall shelf',
  'duvar rafi': 'wall shelf',
  'ayna': 'mirror',
  'saat': 'clock',
  'raf': 'shelf',
  'sunum tepsisi': 'serving tray',
  'tepsi': 'tray',
  'bardak altlığı': 'coaster',
  'bardak altligi': 'coaster',
  'nihale': 'trivet',
  'kokulu mum': 'scented candle',
  'soya mumu': 'soy candle',
  'mumluk': 'candle holder',
  'şamdan': 'candlestick',
  'samdan': 'candlestick',
  'mum': 'candle',
  'tütsülük': 'incense holder',
  'tutsuluk': 'incense holder',
  'tütsü': 'incense',
  'tutsu': 'incense',
  'vazo': 'vase',
  'saksı': 'planter',
  'saksi': 'planter',
  'çiçeklik': 'flower pot',
  'ciceklik': 'flower pot',
  'teraryum': 'terrarium',
  'yastık': 'pillow',
  'yastik': 'pillow',
  'kırlent': 'throw pillow',
  'kirlent': 'throw pillow',
  'battaniye': 'blanket',
  'halı': 'rug',
  'hali': 'rug',
  'kilim': 'kilim rug',
  'kapı süsü': 'door wreath',
  'kapi susu': 'door wreath',
  'rüzgar çanı': 'wind chime',
  'ruzgar cani': 'wind chime',
  'düş kapanı': 'dreamcatcher',
  'dus kapani': 'dreamcatcher',

  // Kitchen & Drinkware
  'kahve fincanı': 'coffee cup',
  'kahve fincani': 'coffee cup',
  'fincan': 'espresso cup',
  'kupa': 'mug',
  'bardak': 'tumbler',
  'termos': 'insulated tumbler',
  'matara': 'water bottle',
  'sürahi': 'carafe',
  'surahi': 'carafe',
  'tabak': 'plate',
  'kase': 'bowl',
  'sunumluk': 'serving board',
  'peçetelik': 'napkin holder',
  'pecetelik': 'napkin holder',
  'kesme tahtası': 'cutting board',
  'kesme tahtasi': 'cutting board',
  'baharatlık': 'spice rack',
  'baharatlik': 'spice rack',
  'şaraplık': 'wine rack',
  'saraplik': 'wine rack',

  // Jewelry & Accessories
  'takı kutusu': 'jewelry box',
  'taki kutusu': 'jewelry box',
  'takı': 'jewelry',
  'taki': 'jewelry',
  'nişan yüzüğü': 'engagement ring',
  'nisan yuzugu': 'engagement ring',
  'alyans': 'wedding band',
  'yüzük': 'ring',
  'yuzuk': 'ring',
  'kolye': 'necklace',
  'madalyon': 'pendant',
  'küpe': 'earrings',
  'kupe': 'earrings',
  'bileklik': 'bracelet',
  'bilezik': 'bangle',
  'halhal': 'anklet',
  'broş': 'brooch',
  'bros': 'brooch',
  'saç tokası': 'hair clip',
  'sac tokasi': 'hair clip',
  'toka': 'hair clip',
  'gelin tacı': 'bridal crown',
  'gelin taci': 'bridal crown',
  'taç': 'crown',
  'tac': 'crown',
  'güneş gözlüğü': 'sunglasses',
  'gunes gozlugu': 'sunglasses',
  'cüzdan': 'wallet',
  'cuzdan': 'wallet',
  'kartlık': 'card holder',
  'kartlik': 'card holder',
  'anahtarlık': 'keychain',
  'anahtarlik': 'keychain',
  'bez çanta': 'tote bag',
  'bez canta': 'tote bag',
  'omuz çantası': 'shoulder bag',
  'omuz cantasi': 'shoulder bag',
  'sırt çantası': 'backpack',
  'sirt cantasi': 'backpack',
  'makyaj çantası': 'makeup bag',
  'makyaj cantasi': 'makeup bag',
  'çanta': 'bag',
  'canta': 'bag',
  'kemer': 'leather belt',
  'saat kordonu': 'watch band',
  'şapka': 'hat',
  'sapka': 'hat',
  'bere': 'beanie',
  'atkı': 'scarf',
  'atki': 'scarf',
  'şal': 'shawl',
  'sal': 'shawl',
  'eşarp': 'silk scarf',
  'esarp': 'silk scarf',
  'eldiven': 'gloves',

  // Materials & Craft Techniques
  'hakiki deri': 'genuine leather',
  'deri': 'leather',
  'ahşap': 'wood',
  'ahsap': 'wood',
  'meşe': 'oak wood',
  'mese': 'oak wood',
  'ceviz': 'walnut wood',
  'bambu': 'bamboo',
  'seramik': 'ceramic',
  'porselen': 'porcelain',
  'çini': 'ceramic tile',
  'cini': 'ceramic tile',
  'vitray': 'stained glass',
  'cam': 'glass',
  'mozaik': 'mosaic',
  'epoksi': 'epoxy resin',
  'reçine': 'resin',
  'recine': 'resin',
  'pirinç': 'brass',
  'pirinc': 'brass',
  'bakır': 'copper',
  'bakir': 'copper',
  'gümüş': 'silver',
  'gumus': 'silver',
  'altın kaplama': 'gold plated',
  'altin kaplama': 'gold plated',
  'çelik': 'stainless steel',
  'celik': 'stainless steel',
  'mermer': 'marble',
  'beton': 'concrete',
  'alçı': 'plaster',
  'alci': 'plaster',
  'polimer kil': 'polymer clay',
  'kil': 'clay',
  'makrome': 'macrame',
  'tığ işi': 'crochet',
  'tig isi': 'crochet',
  'örgü': 'knitted',
  'orgu': 'knitted',
  'amigurumi': 'amigurumi',
  'nakış': 'embroidery',
  'nakis': 'embroidery',
  'keçe': 'felt',
  'kece': 'felt',
  'pamuk': 'cotton',
  'keten': 'linen',
  'kadife': 'velvet',
  'lazer kesim': 'laser cut',
  'el boyaması': 'hand painted',
  'el boyamasi': 'hand painted',
  'el yapımı': 'handmade',
  'el yapimi': 'handmade',
  'el işçiliği': 'handcrafted',
  'el isciligi': 'handcrafted',

  // Gifts, Occasions, Stationery & Pets
  'yeni ev hediyesi': 'housewarming gift',
  'ev hediyesi': 'housewarming gift',
  'ofis hediyesi': 'office gift',
  'doğum günü': 'birthday',
  'dogum gunu': 'birthday',
  'yıldönümü': 'anniversary',
  'yildonumu': 'anniversary',
  'sevgililer günü': 'valentines day',
  'sevgililer gunu': 'valentines day',
  'anneler günü': 'mothers day',
  'anneler gunu': 'mothers day',
  'babalar günü': 'fathers day',
  'babalar gunu': 'fathers day',
  'öğretmenler günü': 'teacher gift',
  'ogretmenler gunu': 'teacher gift',
  'cadılar bayramı': 'halloween',
  'cadilar bayrami': 'halloween',
  'yılbaşı': 'christmas',
  'yilbasi': 'christmas',
  'noel': 'christmas',
  'nikah şekeri': 'wedding favor',
  'nikah sekeri': 'wedding favor',
  'düğün': 'wedding',
  'dugun': 'wedding',
  'nişan': 'engagement',
  'nisan': 'engagement',
  'gelin': 'bridal',
  'damat': 'groom',
  'mezuniyet': 'graduation',
  'sevgiliye hediye': 'romantic gift',
  'erkeğe hediye': 'gift for him',
  'erkek hediye': 'gift for him',
  'kadına hediye': 'gift for her',
  'kadin hediye': 'gift for her',
  'baba hediye': 'gift for dad',
  'anne hediye': 'gift for mom',
  'hediye kutusu': 'gift box',
  'hediyelik': 'gift',
  'hediye': 'gift',
  'kişiye özel': 'personalized',
  'kisiye ozel': 'personalized',
  'kişiselleştirilmiş': 'personalized',
  'kisisellestirilmis': 'personalized',
  'isimli': 'custom name',
  'özel tasarım': 'custom design',
  'ozel tasarim': 'custom design',
  'kutu': 'box',
  'defter': 'notebook',
  'günlük': 'journal',
  'gunluk': 'journal',
  'ajanda': 'planner',
  'davetiye': 'invitation',
  'tebrik kartı': 'greeting card',
  'tebrik karti': 'greeting card',
  'çıkartma': 'sticker',
  'cikartma': 'sticker',
  'evcil hayvan': 'pet',
  'kedi': 'cat',
  'köpek': 'dog',
  'kopek': 'dog',
  'tasma': 'pet collar',
  'ahşap oyuncak': 'wooden toy',
  'ahsap oyuncak': 'wooden toy',
  'oyuncak': 'toy',
  'yapboz': 'puzzle',

  // Styles & Attributes
  'siyah': 'black',
  'beyaz': 'white',
  'altın': 'gold',
  'altin': 'gold',
  'antik': 'antique',
  'bohem': 'boho',
  'rustik': 'rustic',
  'kablosuz': 'wireless',
  'şarjlı': 'rechargeable',
  'sarjli': 'rechargeable',
  'manyetik': 'magnetic',
  'katlanabilir': 'foldable',
  'taşınabilir': 'portable',
  'tasinabilir': 'portable',
  'masaüstü': 'desktop',
  'masaustu': 'desktop',
  'duvara monte': 'wall mounted'
};

const TR_NOISE_WORDS = new Set([
  've', 'ile', 'için', 'icin', 'olan', 'özel', 'ozel', 'yeni', 'adet', 'boyut', 'boy', 'taban', 'dahil',
  'renk', 'model', 'tasarım', 'tasarim', 'ürün', 'urun', 'cm', 'mm', 'set', 'fiyata', 'pilsiz',
  'ışıksız', 'isiksiz', 'sabit', 'içeriği', 'icerigi', 'kaliteli', 'uygun', 'ucuz', 'hızlı', 'hizli',
  'kargo', 'bedava', 'ücretsiz', 'ucretsiz', 'toptan', 'stok', 'stokta', 'hemen', 'teslim', 'orijinal',
  'garantili', 'sağlam', 'saglam', 'şık', 'sik', 'güzel', 'guzel', 'harika', 'mükemmel', 'mukemmel',
  'büyük', 'buyuk', 'küçük', 'kucuk', 'orta', 'yaklaşık', 'yaklasik', 'malzeme'
]);

const TR_CHAR_REGEX = /[ğüşöçı]/i;
const TR_ALLOWED_CHAR_STRIP_REGEX = /[^a-z0-9ğüşöçı\s-]/gi;
const TR_WORD_BOUNDARY_CHAR_CLASS = 'a-z0-9ğüşöçı';
const TR_SUFFIX_REGEX = /(?:ları|leri|lar|ler|sını|sini|sunu|sünü|lığı|liği|luğu|lüğü|lık|lik|luk|lük|sı|si|su|sü|lı|li|lu|lü|cı|ci|cu|cü)$/;

function normalizeTurkishLower(input: string): string {
  return (input || '').replace(/İ/g, 'i').toLowerCase().replace(/\u0307/g, '');
}
// i18n-allow-tr-end

const SORTED_TR_TERM_ENTRIES = Object.entries(TR_TO_EN_PRODUCT_TERMS).sort((a, b) => b[0].length - a[0].length);
const EN_OUTPUT_WORDS = new Set(
  Object.values(TR_TO_EN_PRODUCT_TERMS)
    .flatMap(phrase => phrase.toLowerCase().split(/\s+/))
    .filter(Boolean)
);

const EN_STOP_WORDS = new Set([
  'the', 'and', 'with', 'from', 'that', 'this', 'your', 'our', 'into', 'for', 'pcs', 'size', 'inch', 'inches'
]);

const GENERIC_SATURATED_TAGS = new Set([
  'home decor',
  'wall decor',
  'room decor',
  'desk decor',
  'office decor',
  'modern decor',
  'boho decor',
  'gift for him',
  'gift for her',
  'gifts for him',
  'gifts for her',
  'gift for mom',
  'gift for dad',
  'handmade gift',
  'personalized gift',
  'custom gift',
  'unique gift',
  'birthday gift',
  'housewarming gift',
  'christmas gift',
  'holiday gift',
  'gift ideas',
  'gift idea',
  'special gift',
  'cute gift',
  'cool gift'
]);

const CACHE_TTL_MS = 15 * 60 * 1000;
const RECENT_SEARCHES_STORAGE_KEY = 'etsy_fc_competitor_recent_v1';
const MAX_RECENT_SEARCHES = 5;

@Injectable({
  providedIn: 'root'
})
export class CompetitorSeoIntelligenceService {
  private etsyApi = inject(EtsyApiService);
  private cache = new Map<string, { expiresAt: number; response: MarketSearchResponseDto }>();
  private inFlight = new Map<string, Observable<CompetitorMarketSnapshot>>();

  /**
   * Builds a clean, high-intent 2-4 word English Etsy search query from raw Turkish/English seller inputs.
   */
  public buildEnglishMarketQuery(rawTitle?: string, sellerNotes?: string, categoryPath?: string, explicitOverride?: string): string {
    const manual = (explicitOverride || '').trim();
    if (manual.length >= 2) {
      if (/etsy\.com\/listing\/\d+/i.test(manual)) {
        return manual.slice(0, 240);
      }
      return manual.slice(0, 80);
    }

    const primarySource = (rawTitle || '').trim() || (sellerNotes || '').split(/\r?\n/)[0]?.trim() || '';
    const uniqueTokens = this.extractEnglishTokens(primarySource).slice(0, 4);

    if (uniqueTokens.length >= 2) {
      return uniqueTokens.join(' ');
    }

    // Fallback to leaf category name + any single English token found
    const leaf = (categoryPath || '').split('>').map(s => s.trim()).filter(Boolean).pop() || '';
    const cleanLeaf = leaf.replace(/&/g, ' ').replace(/\s+/g, ' ').trim();
    const leafTokens = this.extractEnglishTokens(cleanLeaf);
    const combined: string[] = [...uniqueTokens];
    for (const tok of leafTokens) {
      if (!combined.includes(tok)) combined.push(tok);
      if (combined.length >= 4) break;
    }
    return combined.join(' ').trim();
  }

  /**
   * Generates up to 3 distinct, 2-4 word English Etsy search query candidates from seller inputs.
   */
  public suggestEnglishQueryCandidates(
    rawTitle?: string,
    sellerNotes?: string,
    categoryPath?: string
  ): string[] {
    const titleTokens = this.extractEnglishTokens(rawTitle || '');
    const notesTokens = this.extractEnglishTokens(sellerNotes || '');
    const leafSegment = (categoryPath || '').split('>').map(s => s.trim()).filter(Boolean).pop() || '';
    const leafTokens = this.extractEnglishTokens(leafSegment);

    const candidates: string[] = [];
    const seen = new Set<string>();

    const isPluralOrSame = (tok: string, existing: string[]): boolean =>
      existing.some(e => e === tok || `${e}s` === tok || `${tok}s` === e);

    const pushCandidate = (tokens: string[]) => {
      const deduped: string[] = [];
      for (const tok of tokens) {
        if (tok && !deduped.includes(tok)) {
          deduped.push(tok);
        }
        if (deduped.length >= 4) break;
      }
      if (deduped.length < 2 || deduped.length > 4) return;
      const phrase = deduped.join(' ');
      if (!seen.has(phrase)) {
        seen.add(phrase);
        candidates.push(phrase);
      }
    };

    const primary = this.buildEnglishMarketQuery(rawTitle, sellerNotes, categoryPath);
    const primaryTokens = primary.split(/\s+/).filter(Boolean);
    if (primaryTokens.length >= 2 && primaryTokens.length <= 4) {
      pushCandidate(primaryTokens);
    }

    // Candidate based on seller notes (concise 2-4 words) or title + distinct notes
    if (notesTokens.length >= 2) {
      pushCandidate(notesTokens.slice(0, 4));
      if (titleTokens.length >= 1) {
        const distinctNotes = notesTokens.filter(t => !isPluralOrSame(t, titleTokens.slice(0, 2)));
        if (distinctNotes.length > 0) {
          pushCandidate([...titleTokens.slice(0, 2), ...distinctNotes]);
        }
      }
    }

    // Candidate combining core title tokens with distinct category leaf tokens
    if (titleTokens.length >= 1 && leafTokens.length > 0) {
      const base = titleTokens.slice(0, 2);
      const distinctLeaf = leafTokens.filter(t => !isPluralOrSame(t, base));
      if (distinctLeaf.length > 0) {
        pushCandidate([...base, ...distinctLeaf]);
      }
    }

    // Shorter 3-word core when primary was 4 words
    if (primaryTokens.length >= 4) {
      pushCandidate(primaryTokens.slice(0, 3));
    }

    // Secondary angle from remaining title tokens when title is descriptive (5+ tokens)
    if (candidates.length < 3 && titleTokens.length >= 5) {
      pushCandidate([...titleTokens.slice(0, 2), ...titleTokens.slice(4, 6)]);
    }

    // Buyer-intent variations if fewer than 3 distinct candidates
    const anchor = titleTokens.length > 0 ? titleTokens : (notesTokens.length > 0 ? notesTokens : leafTokens);
    if (candidates.length < 3 && anchor.length >= 1) {
      const base = anchor.slice(0, Math.min(3, anchor.length));
      if (!base.includes('gift')) {
        pushCandidate([...base.slice(0, 3), 'gift']);
      }
      if (candidates.length < 3 && !base.includes('decor')) {
        pushCandidate([...base.slice(0, 3), 'decor']);
      }
      if (candidates.length < 3 && !base.includes('handmade')) {
        pushCandidate(['handmade', ...base.slice(0, 3)]);
      }
    }

    return candidates.slice(0, 3);
  }

  /**
   * Returns true when an existing snapshot was fetched for a different normalized keyword than targetQuery.
   */
  public isSnapshotStaleForQuery(
    snapshot: CompetitorMarketSnapshot | null | undefined,
    targetQuery: string | null | undefined
  ): boolean {
    const snapshotKw = this.normalizeSearchKeyword(snapshot?.searchKeyword);
    const targetKw = this.normalizeSearchKeyword(targetQuery);
    if (!snapshot || !snapshotKw || !targetKw) {
      return false;
    }
    return snapshotKw !== targetKw;
  }

  /**
   * Hybrid Fusion: Combines live /api/etsy/market/search (cached 15 min, deduplicated in-flight) with Pricing Agent competitors.
   */
  public fetchAndFuseCompetitors$(
    searchKeyword: string,
    pricingBenchmark?: VariationMarketBenchmarkDto | null,
    existingRows: CompetitorIntelRow[] = [],
    forceRefreshOrOptions: boolean | CompetitorScanOptions = false
  ): Observable<CompetitorMarketSnapshot> {
    const opts: CompetitorScanOptions = typeof forceRefreshOrOptions === 'boolean'
      ? { forceRefresh: forceRefreshOrOptions }
      : (forceRefreshOrOptions || {});
    const forceRefresh = !!opts.forceRefresh;
    const limit = Math.min(50, Math.max(10, Math.round(Number(opts.limit) || 25)));
    const sortBy = (opts.sortBy || 'market_score').trim() || 'market_score';
    const excludeDigital = opts.excludeDigital !== undefined ? !!opts.excludeDigital : true;

    const cleanKw = (searchKeyword || '').trim();
    if (!cleanKw) {
      return of(this.fuseIntoSnapshot('', null, pricingBenchmark, existingRows, excludeDigital));
    }

    const cacheKey = `${cleanKw.toLowerCase()}|${limit}|${sortBy}|${excludeDigital}`;
    const now = Date.now();
    const cached = !forceRefresh ? this.cache.get(cacheKey) : undefined;

    if (cached && cached.expiresAt > now) {
      return of(this.fuseIntoSnapshot(cleanKw, cached.response, pricingBenchmark, existingRows, excludeDigital));
    }

    if (!forceRefresh) {
      const existingFlight = this.inFlight.get(cacheKey);
      if (existingFlight) {
        return existingFlight;
      }
    }

    const request$ = this.etsyApi.searchMarket(cleanKw, limit, sortBy).pipe(
      map(res => {
        if (res && Array.isArray(res.listings) && res.listings.length > 0) {
          this.cache.set(cacheKey, { expiresAt: Date.now() + CACHE_TTL_MS, response: res });
        }
        return this.fuseIntoSnapshot(cleanKw, res, pricingBenchmark, existingRows, excludeDigital);
      }),
      catchError(err => {
        appLogger.warn('[CompetitorSeoIntelligenceService] Live market search failed:', err);
        return of(this.fuseIntoSnapshot(cleanKw, null, pricingBenchmark, existingRows, excludeDigital));
      }),
      tap(() => {
        if (this.inFlight.get(cacheKey) === request$) {
          this.inFlight.delete(cacheKey);
        }
      }),
      finalize(() => {
        if (this.inFlight.get(cacheKey) === request$) {
          this.inFlight.delete(cacheKey);
        }
      }),
      shareReplay(1)
    );

    this.inFlight.set(cacheKey, request$);
    return request$;
  }

  /**
   * Immediately converts Pricing Agent benchmark competitors into snapshot rows (0 ms, no network) when available.
   */
  public fuseFromPricingBenchmarkOnly(
    keyword: string,
    pricingBenchmark: VariationMarketBenchmarkDto | null | undefined,
    existingRows: CompetitorIntelRow[] = []
  ): CompetitorMarketSnapshot {
    return this.fuseIntoSnapshot(keyword, null, pricingBenchmark, existingRows, true);
  }

  /**
   * Pure recalculation of sorted rows, IQR price bounds/outliers, weighted tag tiers, KPIs, and prompt preview block.
   */
  public recalculateSnapshot(snapshot: CompetitorMarketSnapshot): CompetitorMarketSnapshot {
    const clonedRows: CompetitorIntelRow[] = (snapshot.rows || []).map(row => {
      const isDigital = typeof row.isDigital === 'boolean'
        ? row.isDigital
        : this.detectDigitalListing({ title: row.title, tags: row.tags });
      const { excludeReason: prevReason, ...rest } = row;
      const cleanRow: CompetitorIntelRow = {
        ...rest,
        tags: Array.isArray(row.tags) ? [...row.tags] : [],
        materials: Array.isArray(row.materials) ? [...row.materials] : [],
        thumbnailUrl: row.thumbnailUrl || row.imageUrl || '',
        imageUrl: row.imageUrl || row.thumbnailUrl || '',
        isDigital,
        isPriceOutlier: false
      };
      if (row.excluded) {
        cleanRow.excludeReason = prevReason || 'manual';
      }
      return cleanRow;
    });

    const priceStats = this.computePriceStats(clonedRows);
    const outlierIds = priceStats.outlierIds;

    const flaggedRows = clonedRows.map(row => ({
      ...row,
      isPriceOutlier: !row.excluded && outlierIds.has(row.listingId)
    }));

    const sortedRows = flaggedRows.sort((a, b) => {
      if (a.pinned !== b.pinned) return a.pinned ? -1 : 1;
      if (a.excluded !== b.excluded) return a.excluded ? 1 : -1;
      if (a.isBestseller !== b.isBestseller) return a.isBestseller ? -1 : 1;
      return (b.estimatedMonthlySales - a.estimatedMonthlySales) || (b.marketScore - a.marketScore);
    });

    const topTags = this.computeTagFrequencies(sortedRows, snapshot.kpis);
    const leaderTags = topTags.filter(t => t.tier === 'leader').slice(0, 12);
    const opportunityTags = topTags.filter(t => t.tier === 'opportunity').slice(0, 12);

    const activeRows = sortedRows.filter(r => !r.excluded);
    const averageMonthlySales = activeRows.length > 0
      ? Number((activeRows.reduce((acc, r) => acc + (Number(r.estimatedMonthlySales) || 0), 0) / activeRows.length).toFixed(1))
      : Number(snapshot.kpis?.averageEstimatedMonthlySales || 0);

    const freeShippingRatioPct = activeRows.length > 0
      ? Math.round((activeRows.filter(r => r.hasFreeShipping).length / activeRows.length) * 100)
      : Math.round(Number(snapshot.kpis?.freeShippingRatioPct ?? snapshot.freeShippingRatioPct ?? 0));

    const fallbackMedian = activeRows.length === 0 && sortedRows.length === 0
      ? Number((snapshot.medianPriceUsd || snapshot.kpis?.medianPrice || 0).toFixed(2))
      : Number((snapshot.kpis?.medianPrice || 0).toFixed(2));

    const medianPriceUsd = priceStats.activeCount > 0
      ? priceStats.medianPriceUsd
      : fallbackMedian;

    const minPriceUsd = priceStats.activeCount > 0 ? priceStats.minPriceUsd : Number((snapshot.minPriceUsd || 0).toFixed(2));
    const p25PriceUsd = priceStats.activeCount > 0 ? priceStats.p25PriceUsd : Number((snapshot.p25PriceUsd || 0).toFixed(2));
    const p75PriceUsd = priceStats.activeCount > 0 ? priceStats.p75PriceUsd : Number((snapshot.p75PriceUsd || 0).toFixed(2));
    const maxPriceUsd = priceStats.activeCount > 0 ? priceStats.maxPriceUsd : Number((snapshot.maxPriceUsd || 0).toFixed(2));

    const next: CompetitorMarketSnapshot = {
      searchKeyword: snapshot.searchKeyword || '',
      rows: sortedRows,
      kpis: snapshot.kpis || null,
      topTags,
      leaderTags,
      opportunityTags,
      minPriceUsd,
      p25PriceUsd,
      medianPriceUsd,
      p75PriceUsd,
      maxPriceUsd,
      averageMonthlySales,
      freeShippingRatioPct,
      opportunityScore: Number(snapshot.opportunityScore ?? snapshot.kpis?.opportunityScore ?? 0),
      promptPreviewBlock: '',
      fetchedAtIso: snapshot.fetchedAtIso || new Date().toISOString()
    };

    next.promptPreviewBlock = this.distillForPrompt(next)?.promptBlock || '';
    return next;
  }

  private fuseIntoSnapshot(
    keyword: string,
    marketRes: MarketSearchResponseDto | null,
    pricingBenchmark?: VariationMarketBenchmarkDto | null,
    existingRows: CompetitorIntelRow[] = [],
    excludeDigital = true
  ): CompetitorMarketSnapshot {
    const stateMap = new Map<number, {
      pinned: boolean;
      excluded: boolean;
      excludeReason?: 'manual' | 'digital' | 'outlier';
    }>();
    for (const prev of existingRows) {
      stateMap.set(prev.listingId, {
        pinned: !!prev.pinned,
        excluded: !!prev.excluded,
        excludeReason: prev.excludeReason
      });
    }

    const rowMap = new Map<number, CompetitorIntelRow>();

    // 1. Rich Market Search listings (includes 13 tags, materials, descriptions, sales)
    for (const item of (marketRes?.listings || [])) {
      if (!item || !item.id) continue;
      const isDigital = this.detectDigitalListing(item);
      const st = stateMap.get(item.id);
      const { pinned, excluded, excludeReason } = this.resolveInitialRowState(st, isDigital, excludeDigital);
      rowMap.set(item.id, this.mapMarketItemToRow(item, pinned, excluded, isDigital, excludeReason));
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
        const isDigital = this.detectDigitalListing({ title: comp.title });
        const st = stateMap.get(comp.listingId);
        const { pinned, excluded, excludeReason } = this.resolveInitialRowState(st, isDigital, excludeDigital);
        const img = comp.imageUrl || '';
        const newRow: CompetitorIntelRow = {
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
          imageUrl: img,
          thumbnailUrl: img,
          listingUrl: comp.listingUrl || `https://www.etsy.com/listing/${comp.listingId}`,
          seoScore: 0,
          marketScore: Number(comp.marketScore) || 0,
          pinned,
          excluded,
          isDigital,
          isPriceOutlier: false,
          source: 'pricing_agent'
        };
        if (excludeReason) {
          newRow.excludeReason = excludeReason;
        }
        rowMap.set(comp.listingId, newRow);
      }
    }

    const initialRows = Array.from(rowMap.values());
    const baseMedian = Number(marketRes?.kpis?.medianPrice || pricingBenchmark?.medianPriceUsd || 0);
    const baseFreeShipping = Number(marketRes?.kpis?.freeShippingRatioPct ?? pricingBenchmark?.freeShippingRatioPct ?? 0);

    return this.recalculateSnapshot({
      searchKeyword: keyword,
      rows: initialRows,
      kpis: marketRes?.kpis || null,
      topTags: [],
      leaderTags: [],
      opportunityTags: [],
      minPriceUsd: Number(pricingBenchmark?.minPriceUsd || marketRes?.kpis?.minPrice || 0),
      p25PriceUsd: 0,
      medianPriceUsd: baseMedian,
      p75PriceUsd: Number(pricingBenchmark?.p75PriceUsd || 0),
      maxPriceUsd: Number(pricingBenchmark?.maxPriceUsd || marketRes?.kpis?.maxPrice || 0),
      averageMonthlySales: Number(marketRes?.kpis?.averageEstimatedMonthlySales || 0),
      freeShippingRatioPct: Math.round(baseFreeShipping),
      opportunityScore: Number(marketRes?.kpis?.opportunityScore || 0),
      promptPreviewBlock: '',
      fetchedAtIso: new Date().toISOString()
    });
  }

  private resolveInitialRowState(
    prev: { pinned: boolean; excluded: boolean; excludeReason?: 'manual' | 'digital' | 'outlier' } | undefined,
    isDigital: boolean,
    excludeDigital: boolean
  ): { pinned: boolean; excluded: boolean; excludeReason?: 'manual' | 'digital' | 'outlier' } {
    if (prev) {
      if (prev.pinned) {
        return { pinned: true, excluded: false };
      }
      if (prev.excluded) {
        if (prev.excludeReason === 'digital' && !excludeDigital) {
          return { pinned: false, excluded: false };
        }
        return { pinned: false, excluded: true, excludeReason: prev.excludeReason || 'manual' };
      }
      // Explicitly present in existingRows and un-excluded
      return { pinned: false, excluded: false };
    }

    if (excludeDigital && isDigital) {
      return { pinned: false, excluded: true, excludeReason: 'digital' };
    }
    return { pinned: false, excluded: false };
  }

  private mapMarketItemToRow(
    item: MarketListingItemDto,
    pinned: boolean,
    excluded: boolean,
    isDigital: boolean,
    excludeReason?: 'manual' | 'digital' | 'outlier'
  ): CompetitorIntelRow {
    const fallbackImg = item.imageUrl || item.imageUrls?.[0] || '';
    const thumbnailUrl = item.thumbnailUrl || fallbackImg;
    const imageUrl = item.imageUrl || thumbnailUrl || '';
    const row: CompetitorIntelRow = {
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
      imageUrl,
      thumbnailUrl,
      listingUrl: item.listingUrl || `https://www.etsy.com/listing/${item.id}`,
      seoScore: Number(item.seoScore) || 0,
      marketScore: Number(item.marketScore) || 0,
      pinned,
      excluded,
      isDigital,
      isPriceOutlier: false,
      source: 'market_search'
    };
    if (excludeReason) {
      row.excludeReason = excludeReason;
    }
    return row;
  }

  /**
   * Computes sales-weighted tag insights and classifies each tag into 'leader', 'opportunity', or 'saturated'.
   */
  public computeTagFrequencies(
    rows: CompetitorIntelRow[],
    kpis?: MarketSummaryKpisDto | null
  ): CompetitorTagInsight[] {
    const activeWithTags = rows.filter(r => !r.excluded && Array.isArray(r.tags) && r.tags.length > 0);
    if (activeWithTags.length > 0) {
      interface TagAccumulator {
        count: number;
        weightedScore: number;
        salesSum: number;
        hasPinned: boolean;
        hasStrong: boolean;
      }

      const accMap = new Map<string, TagAccumulator>();
      for (const row of activeWithTags) {
        const monthlySales = Math.max(0, Number(row.estimatedMonthlySales) || 0);
        const weight =
          (row.pinned ? 2.5 : 1) *
          (row.isBestseller ? 1.8 : 1) *
          (1 + Math.log10(1 + monthlySales));
        const isStrongRow = !!(row.pinned || row.isBestseller || monthlySales >= 10);

        const uniqueRowTags = new Set(
          row.tags
            .map(t => String(t || '').toLowerCase().trim())
            .filter(t => t.length > 0 && t.length <= 20)
        );

        for (const t of uniqueRowTags) {
          const prev = accMap.get(t);
          if (prev) {
            prev.count += 1;
            prev.weightedScore += weight;
            prev.salesSum += monthlySales;
            prev.hasPinned = prev.hasPinned || !!row.pinned;
            prev.hasStrong = prev.hasStrong || isStrongRow;
          } else {
            accMap.set(t, {
              count: 1,
              weightedScore: weight,
              salesSum: monthlySales,
              hasPinned: !!row.pinned,
              hasStrong: isStrongRow
            });
          }
        }
      }

      const totalTaggedListings = activeWithTags.length;
      const maxWeightedScore = Array.from(accMap.values()).reduce((m, v) => Math.max(m, v.weightedScore), 0) || 1;

      return Array.from(accMap.entries())
        .map(([tag, acc]): CompetitorTagInsight => {
          const usagePct = Math.min(100, Math.round((acc.count / totalTaggedListings) * 100));
          const avgSales = Number((acc.salesSum / acc.count).toFixed(1));
          const weightedScore = Number(acc.weightedScore.toFixed(2));
          const wordCount = tag.split(/\s+/).filter(Boolean).length;

          let tier: CompetitorTagTier = 'leader';
          if (wordCount < 2 || (usagePct >= 75 && this.isGenericSaturatedTag(tag))) {
            tier = 'saturated';
          } else if (
            usagePct < 35 &&
            (acc.hasPinned || (acc.hasStrong && avgSales >= 10)) &&
            (usagePct < 25 || acc.count <= 2 || weightedScore < maxWeightedScore * 0.55)
          ) {
            tier = 'opportunity';
          } else {
            tier = 'leader';
          }

          return {
            tag,
            count: acc.count,
            usagePct,
            weightedScore,
            avgSales,
            tier
          };
        })
        .sort((a, b) => (b.weightedScore - a.weightedScore) || (b.count - a.count) || (b.avgSales - a.avgSales))
        .slice(0, 36);
    }

    if (kpis?.topTags && kpis.topTags.length > 0) {
      const avgMarketSales = Math.max(0, Number(kpis.averageEstimatedMonthlySales) || 0);
      return kpis.topTags
        .filter(t => t.tag && t.tag.length <= 20)
        .map((t): CompetitorTagInsight => {
          const tag = t.tag.toLowerCase().trim();
          const usagePct = Math.min(100, Math.round(t.usagePercentage));
          const wordCount = tag.split(/\s+/).filter(Boolean).length;
          const weightedScore = Number((t.count * (1 + Math.log10(1 + avgMarketSales))).toFixed(2));
          let tier: CompetitorTagTier = 'leader';
          if (wordCount < 2 || (usagePct >= 75 && this.isGenericSaturatedTag(tag))) {
            tier = 'saturated';
          } else if (usagePct < 35 && avgMarketSales >= 10 && (usagePct < 25 || t.count <= 2)) {
            tier = 'opportunity';
          }
          return {
            tag,
            count: t.count,
            usagePct,
            weightedScore,
            avgSales: Number(avgMarketSales.toFixed(1)),
            tier
          };
        })
        .sort((a, b) => b.weightedScore - a.weightedScore)
        .slice(0, 36);
    }

    return [];
  }

  /**
   * Distills active (non-excluded) live competitors into a high-density Balanced Market Synthesis block
   * with strict Anti-Copy Guard for all AI providers.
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

    // 2. Sales-Weighted Market-Leader Tags & Hidden-Gem Opportunity Tags
    const liveTagFreqs = this.computeTagFrequencies(activeRows, snapshot.kpis)
      .filter(t => t.tag.length <= 20 && !this.containsForbiddenShopName(t.tag, forbiddenShopNames));

    const leaderInsights = liveTagFreqs.filter(t => t.tier === 'leader').slice(0, 12);
    const fallbackLeaderInsights = leaderInsights.length > 0
      ? leaderInsights
      : liveTagFreqs.filter(t => t.tag.split(/\s+/).length >= 2).slice(0, 12);

    const provenLeaderTags = fallbackLeaderInsights.map(t => ({ tag: t.tag, pct: t.usagePct }));
    const opportunityInsights = liveTagFreqs.filter(t => t.tier === 'opportunity').slice(0, 12);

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

    // 4. Active Price Range & Free Shipping Ratio
    const priceStats = this.computePriceStats(activeRows);
    const medianPriceUsd = priceStats.activeCount > 0 ? priceStats.medianPriceUsd : Number(snapshot.medianPriceUsd || 0);
    const minPriceUsd = priceStats.activeCount > 0 ? priceStats.minPriceUsd : Number(snapshot.minPriceUsd || 0);
    const p25PriceUsd = priceStats.activeCount > 0 ? priceStats.p25PriceUsd : Number(snapshot.p25PriceUsd || 0);
    const p75PriceUsd = priceStats.activeCount > 0 ? priceStats.p75PriceUsd : Number(snapshot.p75PriceUsd || 0);
    const maxPriceUsd = priceStats.activeCount > 0 ? priceStats.maxPriceUsd : Number(snapshot.maxPriceUsd || 0);
    const freeShippingRatioPct = activeRows.length > 0
      ? Math.round((activeRows.filter(r => r.hasFreeShipping).length / activeRows.length) * 100)
      : Math.round(Number(snapshot.freeShippingRatioPct || 0));

    // 5. Competitor Description & Clarity Gaps (CRO Advantage)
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
    if (freeShippingRatioPct >= 60) {
      opportunityGapHints.push(`${freeShippingRatioPct}% of competitors offer Free Shipping (Median price: $${medianPriceUsd.toFixed(2)}) — emphasize artisan quality, protective packaging, and gift-worthiness.`);
    }

    const pinnedCount = activeRows.filter(r => r.pinned).length;
    const leaderTagsText = provenLeaderTags.length > 0
      ? provenLeaderTags.map(t => `"${t.tag}" (${t.pct}%)`).join(', ')
      : '(extract high-intent 2-3 word phrases from winning competitor title hooks above)';
    const opportunityTagsText = opportunityInsights.length > 0
      ? opportunityInsights.map(t => `"${t.tag}" (${t.usagePct}%, avg ${t.avgSales}/mo)`).join(', ')
      : '(mine high-converting recipient, occasion, and aesthetic long-tail gaps missed by top sellers)';
    const priceRangeText = maxPriceUsd > 0
      ? `$${minPriceUsd.toFixed(2)}–$${maxPriceUsd.toFixed(2)} (Q1–Q3: $${p25PriceUsd.toFixed(2)}–$${p75PriceUsd.toFixed(2)}, Clean Median: $${medianPriceUsd.toFixed(2)})`
      : `Median: $${medianPriceUsd.toFixed(2)}`;

    const promptBlock = `=====================================================================
LIVE ETSY COMPETITOR MARKET INTELLIGENCE (REAL DATA — "${snapshot.searchKeyword}")
=====================================================================
- Active Benchmarks Analyzed: ${activeRows.length} live Etsy listings${pinnedCount > 0 ? ` (${pinnedCount} seller-pinned priority benchmarks)` : ''} | Price Range: ${priceRangeText} | Free Shipping Ratio: ${freeShippingRatioPct}%
- Top-Selling Competitor Front-Loaded Title Hooks:
  ${winningFrontHooks.join('\n  ')}
- 🔥 Market Leader Long-Tail Tags (Proven High-Traffic):
  ${leaderTagsText}
- 💎 Opportunity Gap Long-Tail Tags (High-Sales / Lower Saturation):
  ${opportunityTagsText}
${commonMaterials.length > 0 ? `- Common Niche Materials Seen in Top Sellers: ${commonMaterials.join(', ')}\n` : ''}${opportunityGapHints.length > 0 ? `- Competitor Conversion & Clarity Weaknesses to Outperform:\n  • ${opportunityGapHints.join('\n  • ')}\n` : ''}
BALANCED MARKET SYNTHESIS & STRICT ANTI-COPY GUARD (MANDATORY):
1. TITLES: Study the front-loaded buyer keywords in top-selling hooks above so we rank for proven demand, then craft 100% ORIGINAL, superior titles tailored ONLY to OUR product's real specs. NEVER copy a competitor title verbatim!
2. 13 TAGS (BALANCED 50/50 SPLIT): Select 5 to 8 proven high-traffic 🔥 Leader tags above (ONLY if 100% truthful for our product), and dedicate the remaining 5 to 8 tag slots to 💎 Opportunity Gap long-tail phrases (recipient persona, occasion/Gift Mode, specific room/aesthetic) that competitors missed.
3. DESCRIPTION & GEO: Out-convert competitors by directly closing the clarity weaknesses listed above (using ONLY seller-confirmed facts — NEVER hallucinate missing specs!).
4. STRICT ANTI-COPY GUARD: NEVER output any competitor shop/brand name (${forbiddenShopNames.slice(0, 15).join(', ') || 'any third-party shop name'}) in titles, tags, materials, or description!`;

    return {
      searchKeyword: snapshot.searchKeyword,
      activeCompetitorCount: activeRows.length,
      pinnedCount,
      medianPriceUsd,
      freeShippingRatioPct,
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

  public getRecentSearches(): string[] {
    try {
      if (typeof localStorage === 'undefined') return [];
      const raw = localStorage.getItem(RECENT_SEARCHES_STORAGE_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      if (!Array.isArray(parsed)) return [];
      const out: string[] = [];
      const seen = new Set<string>();
      for (const item of parsed) {
        const clean = typeof item === 'string' ? item.trim() : '';
        if (!clean) continue;
        const norm = clean.toLowerCase();
        if (!seen.has(norm)) {
          seen.add(norm);
          out.push(clean);
        }
        if (out.length >= MAX_RECENT_SEARCHES) break;
      }
      return out;
    } catch {
      return [];
    }
  }

  public saveRecentSearch(keyword: string): string[] {
    const clean = (keyword || '').trim();
    if (clean.length < 2) {
      return this.getRecentSearches();
    }
    const existing = this.getRecentSearches().filter(k => k.toLowerCase() !== clean.toLowerCase());
    const next = [clean, ...existing].slice(0, MAX_RECENT_SEARCHES);
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.setItem(RECENT_SEARCHES_STORAGE_KEY, JSON.stringify(next));
      }
    } catch {
      // Ignore storage quota or SSR access errors
    }
    return next;
  }

  public clearRecentSearches(): void {
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.removeItem(RECENT_SEARCHES_STORAGE_KEY);
      }
    } catch {
      // Ignore storage access errors
    }
  }

  private extractEnglishTokens(source: string): string[] {
    const raw = (source || '').trim();
    if (!raw) return [];

    // Strip URLs before tokenizing
    const withoutUrls = raw.replace(/https?:\/\/\S+/gi, ' ');

    // i18n-allow-tr-start
    let working = normalizeTurkishLower(withoutUrls);

    // 1. Word-boundary phrase & term replacements (longest first)
    for (const [trTerm, enTerm] of SORTED_TR_TERM_ENTRIES) {
      if (!working.includes(trTerm)) continue;
      const escaped = trTerm.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
      const regex = new RegExp(
        `(^|[^${TR_WORD_BOUNDARY_CHAR_CLASS}])${escaped}(?=$|[^${TR_WORD_BOUNDARY_CHAR_CLASS}])`,
        'g'
      );
      working = working.replace(regex, `$1 ${enTerm} `);
    }

    // 2. Strip measurements and disallowed punctuation while keeping Turkish chars for suffix resolution
    working = working
      .replace(/\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|gr|kg|ml|oz)\b/gi, ' ')
      .replace(TR_ALLOWED_CHAR_STRIP_REGEX, ' ');

    // 3. Suffix-aware fallback for remaining inflected Turkish words
    const expandedTokens: string[] = [];
    for (const rawTok of working.split(/\s+/)) {
      const tok = rawTok.trim();
      if (!tok) continue;
      if (!EN_OUTPUT_WORDS.has(tok) && !TR_NOISE_WORDS.has(tok)) {
        const stem = tok.replace(TR_SUFFIX_REGEX, '');
        if (stem.length >= 4 && stem !== tok && TR_TO_EN_PRODUCT_TERMS[stem]) {
          expandedTokens.push(...TR_TO_EN_PRODUCT_TERMS[stem].split(/\s+/));
          continue;
        }
        const vowelStem = tok.replace(/[ıiuü]$/, '');
        if (vowelStem.length >= 5 && vowelStem !== tok && TR_TO_EN_PRODUCT_TERMS[vowelStem]) {
          expandedTokens.push(...TR_TO_EN_PRODUCT_TERMS[vowelStem].split(/\s+/));
          continue;
        }
      }
      expandedTokens.push(tok);
    }

    const cleaned = expandedTokens.filter(
      t =>
        t.length >= 2 &&
        !TR_NOISE_WORDS.has(t) &&
        !EN_STOP_WORDS.has(t) &&
        !TR_CHAR_REGEX.test(t) &&
        !/^\d+$/.test(t)
    );
    // i18n-allow-tr-end

    const unique: string[] = [];
    for (const tok of cleaned) {
      const normalized = tok.replace(/^-+|-+$/g, '');
      if (normalized.length >= 2 && !unique.includes(normalized)) {
        unique.push(normalized);
      }
    }
    return unique;
  }

  private normalizeSearchKeyword(query: string | null | undefined): string {
    return (query || '').trim().toLowerCase().replace(/\s+/g, ' ');
  }

  private detectDigitalListing(item: { isDigital?: boolean; listingType?: string; title?: string; tags?: string[] }): boolean {
    if (item.isDigital === true) return true;
    const lt = (item.listingType || '').toLowerCase().trim();
    if (lt === 'download' || lt === 'digital') return true;
    const haystack = [item.title || '', ...(Array.isArray(item.tags) ? item.tags : [])].join(' ').toLowerCase();
    if (!haystack) return false;
    if (/\b(not\s+(?:an?\s+)?stl|not\s+(?:a\s+)?digital|physical\s+(?:item|product|print)\s+only)\b/i.test(haystack)) {
      return false;
    }
    return /\b(stl|stl\s+files?|stl\s+models?|3d\s+print(?:er)?\s+files?|digital\s+downloads?|instant\s+downloads?|digital\s+files?|printable\s+files?)\b/i.test(haystack);
  }

  private isGenericSaturatedTag(tag: string): boolean {
    if (GENERIC_SATURATED_TAGS.has(tag)) return true;
    return /^(home|wall|room|desk|office|living room|modern|boho)\s+decor$/.test(tag) ||
      /^(handmade|personalized|custom|unique|birthday|christmas|holiday|cute|cool|special)?\s*gifts?(\s+for\s+(him|her|mom|dad|men|women|friends|couples))?(\s+ideas?)?$/.test(tag);
  }

  private computePriceStats(rows: CompetitorIntelRow[]): {
    activeCount: number;
    minPriceUsd: number;
    p25PriceUsd: number;
    medianPriceUsd: number;
    p75PriceUsd: number;
    maxPriceUsd: number;
    outlierIds: Set<number>;
  } {
    const priced = rows
      .filter(r => !r.excluded && Number(r.priceUsd) > 0)
      .sort((a, b) => a.priceUsd - b.priceUsd);

    if (priced.length === 0) {
      return {
        activeCount: 0,
        minPriceUsd: 0,
        p25PriceUsd: 0,
        medianPriceUsd: 0,
        p75PriceUsd: 0,
        maxPriceUsd: 0,
        outlierIds: new Set<number>()
      };
    }

    const prices = priced.map(r => Number(r.priceUsd));
    const minPriceUsd = Number(prices[0].toFixed(2));
    const maxPriceUsd = Number(prices[prices.length - 1].toFixed(2));
    const p25 = this.quantile(prices, 0.25);
    const rawMedian = this.quantile(prices, 0.5);
    const p75 = this.quantile(prices, 0.75);
    const iqr = p75 - p25;

    const outlierIds = new Set<number>();
    if (priced.length >= 6) {
      const upperFence = iqr > 0 ? p75 + 2.5 * iqr : p75 * 2;
      const lowerFence = iqr > 0 ? p25 - 1.5 * iqr : p25 * 0.5;
      for (const row of priced) {
        if (row.priceUsd > upperFence || row.priceUsd < lowerFence) {
          outlierIds.add(row.listingId);
        }
      }
    }

    const nonOutlierPrices = priced
      .filter(r => !outlierIds.has(r.listingId))
      .map(r => Number(r.priceUsd));
    const cleanMedian = nonOutlierPrices.length > 0
      ? this.quantile(nonOutlierPrices, 0.5)
      : rawMedian;

    return {
      activeCount: priced.length,
      minPriceUsd,
      p25PriceUsd: Number(p25.toFixed(2)),
      medianPriceUsd: Number(cleanMedian.toFixed(2)),
      p75PriceUsd: Number(p75.toFixed(2)),
      maxPriceUsd,
      outlierIds
    };
  }

  private quantile(sorted: number[], q: number): number {
    if (sorted.length === 0) return 0;
    if (sorted.length === 1) return sorted[0];
    const pos = (sorted.length - 1) * q;
    const lo = Math.floor(pos);
    const hi = Math.ceil(pos);
    const frac = pos - lo;
    return sorted[lo] + (sorted[hi] - sorted[lo]) * frac;
  }
}
