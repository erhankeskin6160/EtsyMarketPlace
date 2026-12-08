export interface PrePublishScoreInput {
  listingType: 'physical' | 'digital';
  title: string;
  tags: string[];
  description: string;
  sellerNotes?: string;
  materials?: string;
  selectedTaxonomyId?: number | null;
  selectedCategory?: string;
  priceUsd?: number | null;
  quantity?: number | null;
  selectedShippingProfileId?: number | null;
  selectedReadinessStateId?: number | null;
  selectedReturnPolicyId?: number | null;
  galleryImagesCount: number;
  hasCoverImage: boolean;
  unansweredQuestionsCount: number;
  trademarkRiskWarningsCount: number;
  geoBuyerPersonasCount?: number;
}

export type ScorePillarKey = 'visuals' | 'seo' | 'clarity' | 'geoCopy' | 'offerLogistics' | 'ipSafety';

export interface ScorePillarResult {
  key: ScorePillarKey;
  label: string;
  score: number;
  maxScore: number;
  pct: number;
  status: 'strong' | 'moderate' | 'weak';
  hint?: string;
}

export interface PrePublishConversionScore {
  totalScore: number;
  maxScore: 100;
  grade: 'A+' | 'A' | 'B' | 'C' | 'D';
  tierLabel: string;
  tierTone: 'emerald' | 'sky' | 'amber' | 'rose';
  pillars: ScorePillarResult[];
  topGaps: string[];
  hasTrademarkWarning: boolean;
  lowScoringTargets: {
    needsTitle: boolean;
    needsTags: boolean;
    needsDescription: boolean;
  };
}

const GENERIC_TITLE_STARTS = /^(unique gift|awesome gift|gift for|best gift|personalized gift|handmade gift|custom gift)/i;
const TURKISH_ONLY_CHARS = /[ğüşöçıİĞÜŞÖÇ]/;
const DIMENSION_REGEX = /(\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|ft|oz|ml|lt|gram|gr|kg)\b|\d+\s*"|\b(height|width|length|depth|diameter|circumference|tall|wide|size)\b)/i;
const MECHANISM_REGEX = /\b(led|usb|battery|batteries|switch|button|static|decorative|non-electronic|no battery|no light|moving|articulated|rotating|hinged|rechargeable|plug-in)\b/i;
const PACKAGE_REGEX = /\b(stand|base|included|includes|in the box|package contents|what you get|comes with|detachable|cable|gift box)\b/i;
const DIGITAL_CLARITY_REGEX = /\b(digital download|instant download|pdf|svg|png|jpg|dpi|resolution|printable|file format|no physical)\b/i;
const GEO_INTENT_REGEX = /\b(perfect for|ideal for|gift for|housewarming|birthday|anniversary|desk|shelf|nursery|living room|bedroom|office|gaming room|styling|placement|lovers|collector|enthusiast)\b/i;

function computeStatus(score: number, maxScore: number): 'strong' | 'moderate' | 'weak' {
  const ratio = maxScore > 0 ? score / maxScore : 1;
  if (ratio >= 0.8) return 'strong';
  if (ratio >= 0.5) return 'moderate';
  return 'weak';
}

export function calculatePrePublishConversionScore(input: PrePublishScoreInput): PrePublishConversionScore {
  const isDigital = input.listingType === 'digital';
  const title = (input.title || '').trim();
  const desc = (input.description || '').trim();
  const notes = (input.sellerNotes || '').trim();
  const materials = (input.materials || '').trim();
  const tags = Array.isArray(input.tags) ? input.tags.map(t => (t || '').trim()).filter(Boolean) : [];
  const gaps: string[] = [];

  // 1. GÖRSEL & CTR HAZIRLIĞI (Max 25)
  let visualsScore = 0;
  const imgCount = Math.max(0, Number(input.galleryImagesCount) || 0);
  if (imgCount >= 7) visualsScore = 23;
  else if (imgCount >= 5) visualsScore = 21;
  else if (imgCount === 4) visualsScore = 17;
  else if (imgCount >= 2) visualsScore = 13;
  else if (imgCount === 1) visualsScore = 7;

  if (imgCount > 0 && input.hasCoverImage) {
    visualsScore += 2;
  }
  visualsScore = Math.min(25, visualsScore);

  let visualsHint: string | undefined;
  if (imgCount === 0) {
    visualsHint = 'En az 5–7 ürün fotoğrafı yükleyin (alıcıların %56’sı önce görsellere bakar).';
    gaps.push('Fotoğraf yüklenmemiş — yüksek CTR için en az 5 fotoğraf ekleyin.');
  } else if (imgCount < 5) {
    visualsHint = `${imgCount}/10 fotoğraf var; farklı açı ve ölçek fotoğrafıyla 5+ adede çıkarın.`;
    gaps.push(`Sadece ${imgCount} fotoğraf var; dönüşüm için 5–7+ açı/ölçek görseli ekleyin.`);
  }

  // 2. SEO ARAMA EŞLEŞMESİ (Max 25)
  let titlePts = 0;
  const first55 = title.slice(0, 55).trim();
  const first55Words = first55.split(/\s+/).filter(w => w.length >= 2);
  if (first55Words.length >= 2 && !GENERIC_TITLE_STARTS.test(first55)) {
    titlePts += 4;
  } else if (title.length > 0) {
    titlePts += 1;
  }

  if (title.length >= 115 && title.length <= 140) titlePts += 4;
  else if (title.length >= 70 && title.length < 115) titlePts += 2;
  else if (title.length > 0) titlePts += 1;

  const pipeCount = (title.match(/\|/g) || []).length;
  const hasAmpersand = title.includes('&');
  if (title.length > 0 && !hasAmpersand && pipeCount <= 2) {
    titlePts += 2;
  }

  let tagsPts = 0;
  const validTags = tags.filter(t => t.length > 0 && t.length <= 20);
  const uniqueLowerTags = Array.from(new Set(validTags.map(t => t.toLowerCase())));
  if (uniqueLowerTags.length >= 13) tagsPts += 6;
  else if (uniqueLowerTags.length >= 10) tagsPts += 4;
  else if (uniqueLowerTags.length >= 5) tagsPts += 2;
  else if (uniqueLowerTags.length >= 1) tagsPts += 1;

  const multiWordCount = uniqueLowerTags.filter(t => t.split(/\s+/).length >= 2).length;
  const multiWordRatio = uniqueLowerTags.length > 0 ? multiWordCount / uniqueLowerTags.length : 0;
  if (uniqueLowerTags.length >= 8 && multiWordRatio >= 0.7) tagsPts += 4;
  else if (uniqueLowerTags.length >= 4 && multiWordRatio >= 0.4) tagsPts += 2;

  const categoryPts = (Number(input.selectedTaxonomyId) || 0) > 0 ? 3 : ((input.selectedCategory || '').trim().length > 0 ? 1 : 0);
  const materialPts = (isDigital || materials.length >= 2) ? 2 : 0;
  const seoScore = Math.min(25, titlePts + tagsPts + categoryPts + materialPts);

  let seoHint: string | undefined;
  if (title.length < 115) {
    seoHint = 'Başlığı 120–139 karaktere çıkarıp ilk 55 kr mobil kancayı güçlendirin.';
    gaps.push(`Başlık ${title.length} karakter — 120–139 karakter arası hedefleyin.`);
  } else if (hasAmpersand) {
    seoHint = 'Etsy API uyumu için başlıktaki "&" karakterini "and" yapın.';
    gaps.push('Başlıkta "&" karakteri var — Etsy API uyumu için "and" kullanın.');
  }
  if (uniqueLowerTags.length < 13) {
    const missing = 13 - uniqueLowerTags.length;
    seoHint = seoHint || `${missing} adet uzun kuyruk (≤20 kr) etiket eksik.`;
    gaps.push(`Etiketler ${uniqueLowerTags.length}/13 — tam 13 uzun kuyruk etiket doldurun.`);
  } else if (multiWordRatio < 0.7) {
    gaps.push('Tek kelimelik etiketleri 2–3 kelimelik uzun kuyruk aramalarla değiştirin.');
  }
  if ((Number(input.selectedTaxonomyId) || 0) <= 0) {
    gaps.push('Resmi Etsy yaprak kategorisi (Taxonomy ID) seçilmemiş.');
  }

  // 3. MÜŞTERİ NETLİĞİ & İTİRAZ GİDERME (Max 20 — Baymard Expectation Gap)
  let clarityScore = 0;
  const buyerText = `${title}\n${desc}`;
  const unanswered = Math.max(0, Number(input.unansweredQuestionsCount) || 0);

  if (isDigital) {
    const hasDigitalClarity = DIGITAL_CLARITY_REGEX.test(buyerText);
    clarityScore += hasDigitalClarity ? 15 : (desc.length >= 120 ? 7 : 0);
    clarityScore += unanswered === 0 ? 5 : (unanswered === 1 ? 2 : 0);
  } else {
    const hasDimensions = DIMENSION_REGEX.test(buyerText);
    const hasMechanism = MECHANISM_REGEX.test(buyerText);
    const hasPackage = PACKAGE_REGEX.test(buyerText);

    if (hasDimensions) clarityScore += 6;
    if (hasMechanism) clarityScore += 5;
    if (hasPackage) clarityScore += 4;
    if (unanswered === 0) clarityScore += 5;
    else if (unanswered === 1) clarityScore += 2;

    if (!hasDimensions) {
      gaps.push('Açıklamada net ölçü (cm/inch) belirtilmemiş — iade riskini düşürmek için ekleyin.');
    }
    if (!hasPackage) {
      gaps.push('Kutu içeriği / stand dahil mi bilgisi açıklamada net değil.');
    }
  }
  if (unanswered > 0) {
    gaps.push(`${unanswered} adet cevaplanmamış AI müşteri sorusu var — notlara ekleyip güncelleyin.`);
  }
  clarityScore = Math.min(20, clarityScore);
  const clarityHint = clarityScore < 16
    ? (unanswered > 0
        ? `${unanswered} eksik müşteri sorusu cevap bekliyor.`
        : (isDigital ? 'Dosya formatı ve anlık indirme detaylarını netleştirin.' : 'Ölçü (cm/inch), mekanizma/güç tipi ve kutu içeriğini netleştirin.'))
    : undefined;

  // 4. GEO & DÖNÜŞÜM METNİ (Max 15)
  let geoCopyScore = 0;
  const hasBulletsOrSections = desc.includes('• ') || /\n\s*\n/.test(desc);
  if (desc.length >= 350 && hasBulletsOrSections) geoCopyScore += 5;
  else if (desc.length >= 150) geoCopyScore += 2;

  const first160 = desc.slice(0, 160);
  const hasTurkishInDesc = TURKISH_ONLY_CHARS.test(desc);
  if (first160.length >= 80 && !hasTurkishInDesc) geoCopyScore += 4;
  else if (desc.length > 0 && !hasTurkishInDesc) geoCopyScore += 2;

  const hasGeoIntent = GEO_INTENT_REGEX.test(desc) || (Number(input.geoBuyerPersonasCount) || 0) > 0;
  if (hasGeoIntent) geoCopyScore += 4;

  const hasMarkdown = /\*\*|__|^[ \t]*#{1,6}[ \t]+/m.test(desc);
  if (desc.length > 0 && !hasMarkdown) geoCopyScore += 2;

  geoCopyScore = Math.min(15, geoCopyScore);
  let geoHint: string | undefined;
  if (desc.length < 150) {
    geoHint = 'İkna edici, GEO ve hediye bağlamı içeren İngilizce açıklama oluşturun.';
    gaps.push('Açıklama çok kısa — AI ile SEO & GEO uyumlu dönüşüm açıklaması üretin.');
  } else if (hasTurkishInDesc) {
    geoHint = 'Açıklamada Türkçe karakterler tespit edildi; %100 doğal İngilizceye çevirin.';
    gaps.push('Alıcı açıklamasında Türkçe karakterler var — İngilizceye optimize edin.');
  } else if (hasMarkdown) {
    geoHint = 'Etsy Markdown desteklemez; "**" veya "#" işaretlerini temizleyin.';
    gaps.push('Açıklamada Markdown işaretleri var — düz metin formatına çevirin.');
  }

  // 5. TEKLİF, KARGO & İADE GÜVENİ (Max 14)
  let offerScore = 0;
  const hasPrice = (Number(input.priceUsd) || 0) > 0;
  const hasQty = (Number(input.quantity) || 0) > 0;
  if (hasPrice && hasQty) offerScore += 5;
  else if (hasPrice) offerScore += 3;

  if (isDigital || (Number(input.selectedShippingProfileId) || 0) > 0) offerScore += 4;
  if (isDigital || (Number(input.selectedReadinessStateId) || 0) > 0) offerScore += 3;
  if (isDigital || (Number(input.selectedReturnPolicyId) || 0) > 0) offerScore += 2;
  offerScore = Math.min(14, offerScore);

  let offerHint: string | undefined;
  if (!hasPrice) {
    offerHint = 'Satış fiyatını ($) belirleyin.';
    gaps.push('Satış fiyatı ($) girilmemiş.');
  } else if (!isDigital && !(Number(input.selectedShippingProfileId) > 0)) {
    offerHint = 'Kargo profili ve hazırlık süresini seçin.';
    gaps.push('Kargo profili seçilmemiş — teslimat netliği sepet dönüşümünü doğrudan artırır.');
  }

  // 6. TELİF / POLİTİKA UYUM KONTROLÜ (Max 1 — kullanıcı tercihi: %1 ağırlık, skoru çökertmez)
  const trademarkCount = Math.max(0, Number(input.trademarkRiskWarningsCount) || 0);
  const ipScore = trademarkCount === 0 ? 1 : 0;
  const ipHint = trademarkCount > 0
    ? `${trademarkCount} telif/marka uyarısı var (skor etkisi %1; yayın öncesi gözden geçirin).`
    : undefined;

  const totalScore = Math.min(100, visualsScore + seoScore + clarityScore + geoCopyScore + offerScore + ipScore);

  let grade: 'A+' | 'A' | 'B' | 'C' | 'D' = 'D';
  let tierLabel = 'Yayın Öncesi Geliştirilmeli';
  let tierTone: 'emerald' | 'sky' | 'amber' | 'rose' = 'rose';

  if (totalScore >= 90) {
    grade = 'A+';
    tierLabel = 'Yüksek Dönüşüme Hazır';
    tierTone = 'emerald';
  } else if (totalScore >= 80) {
    grade = 'A';
    tierLabel = 'Güçlü İlan Kalitesi';
    tierTone = 'emerald';
  } else if (totalScore >= 65) {
    grade = 'B';
    tierLabel = 'İyi — Küçük Dokunuşlarla 90+ Olur';
    tierTone = 'sky';
  } else if (totalScore >= 45) {
    grade = 'C';
    tierLabel = 'Orta — Eksikler Dönüşümü Düşürür';
    tierTone = 'amber';
  }

  const pillars: ScorePillarResult[] = [
    { key: 'visuals', label: 'Görsel & CTR', score: visualsScore, maxScore: 25, pct: Math.round((visualsScore / 25) * 100), status: computeStatus(visualsScore, 25), hint: visualsHint },
    { key: 'seo', label: 'SEO Eşleşme', score: seoScore, maxScore: 25, pct: Math.round((seoScore / 25) * 100), status: computeStatus(seoScore, 25), hint: seoHint },
    { key: 'clarity', label: 'Müşteri Netliği', score: clarityScore, maxScore: 20, pct: Math.round((clarityScore / 20) * 100), status: computeStatus(clarityScore, 20), hint: clarityHint },
    { key: 'geoCopy', label: 'GEO & Metin', score: geoCopyScore, maxScore: 15, pct: Math.round((geoCopyScore / 15) * 100), status: computeStatus(geoCopyScore, 15), hint: geoHint },
    { key: 'offerLogistics', label: 'Kargo & Teklif', score: offerScore, maxScore: 14, pct: Math.round((offerScore / 14) * 100), status: computeStatus(offerScore, 14), hint: offerHint },
    { key: 'ipSafety', label: 'Telif Uyum', score: ipScore, maxScore: 1, pct: ipScore * 100, status: ipScore === 1 ? 'strong' : 'moderate', hint: ipHint }
  ];

  // Low-scoring targets for smart one-click AI auto-fix (only fix weak areas!)
  const needsTitle = titlePts < 8;
  const needsTags = tagsPts < 8;
  const needsDescription = geoCopyScore < 12 || (clarityScore < 14 && (notes.length > 0 || desc.length > 0 || imgCount > 0));

  return {
    totalScore,
    maxScore: 100,
    grade,
    tierLabel,
    tierTone,
    pillars,
    topGaps: gaps.slice(0, 4),
    hasTrademarkWarning: trademarkCount > 0,
    lowScoringTargets: {
      needsTitle,
      needsTags,
      needsDescription
    }
  };
}
