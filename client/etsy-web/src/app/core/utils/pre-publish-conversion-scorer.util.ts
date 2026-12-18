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
  hasListingVideo?: boolean;
}

export type ScorePillarKey = 'visuals' | 'seo' | 'clarity' | 'geoCopy' | 'offerLogistics' | 'ipSafety';

export type ScoreTranslateFn = (key: string, params?: Record<string, string | number>) => string;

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
// i18n-allow-tr-start
const TURKISH_ONLY_CHARS = /[ğüşöçıİĞÜŞÖÇ]/;
// i18n-allow-tr-end
const DIMENSION_REGEX = /(\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|ft|oz|ml|lt|gram|gr|kg)\b|\d+\s*"|\b(height|width|length|depth|diameter|circumference|tall|wide|size)\b)/i;
const MECHANISM_REGEX = /\b(led|usb|battery|batteries|switch|button|static|decorative|non-electronic|no battery|no light|moving|articulated|rotating|hinged|rechargeable|plug-in)\b/i;
const PACKAGE_REGEX = /\b(stand|base|included|includes|in the box|package contents|what you get|comes with|detachable|cable|gift box)\b/i;
const DIGITAL_CLARITY_REGEX = /\b(digital download|instant download|pdf|svg|png|jpg|dpi|resolution|printable|file format|no physical)\b/i;
const GEO_INTENT_REGEX = /\b(perfect for|ideal for|gift for|housewarming|birthday|anniversary|desk|shelf|nursery|living room|bedroom|office|gaming room|styling|placement|lovers|collector|enthusiast)\b/i;

const DEFAULT_SCORE_EN: Record<string, string> = {
  'listings.fastCreator.scorecard.tiers.ready': 'Ready for High Conversion',
  'listings.fastCreator.scorecard.tiers.strong': 'Strong Listing Quality',
  'listings.fastCreator.scorecard.tiers.good': 'Good — Polish to Hit 90+',
  'listings.fastCreator.scorecard.tiers.moderate': 'Fair — Gaps Hurt Conversion',
  'listings.fastCreator.scorecard.tiers.needsWork': 'Needs Pre-Publish Improvements',
  'listings.fastCreator.scorecard.pillars.visuals': 'Visuals & CTR',
  'listings.fastCreator.scorecard.pillars.seo': 'SEO Match',
  'listings.fastCreator.scorecard.pillars.clarity': 'Buyer Clarity',
  'listings.fastCreator.scorecard.pillars.geoCopy': 'GEO & Copy',
  'listings.fastCreator.scorecard.pillars.offerLogistics': 'Shipping & Offer',
  'listings.fastCreator.scorecard.pillars.ipSafety': 'IP Compliance',
  'listings.fastCreator.scorecard.hints.noPhotos': 'Upload at least 5–7 product photos (56% of buyers look at images first).',
  'listings.fastCreator.scorecard.hints.fewPhotos': '{{count}}/10 photos uploaded; add scale and detail shots to reach 5+.',
  'listings.fastCreator.scorecard.hints.videoReady': 'Product video ready — strong boost for Etsy CTR & conversion.',
  'listings.fastCreator.scorecard.hints.addVideoBoost': 'Optional tip: Adding a 3–15s product video boosts Etsy search click-through and checkout conversion.',
  'listings.fastCreator.scorecard.hints.titleShort': 'Expand title to 120–139 chars and strengthen the first 55-char mobile hook.',
  'listings.fastCreator.scorecard.hints.titleAmpersand': 'Replace "&" with "and" in the title for Etsy API compliance.',
  'listings.fastCreator.scorecard.hints.missingTags': '{{missing}} long-tail tag(s) (≤20 chars) missing.',
  'listings.fastCreator.scorecard.hints.unansweredQuestions': '{{count}} missing buyer question(s) awaiting answers.',
  'listings.fastCreator.scorecard.hints.digitalClarity': 'Clarify file formats and instant download delivery details.',
  'listings.fastCreator.scorecard.hints.physicalClarity': 'Clarify dimensions (cm/inch), mechanism/power type, and box contents.',
  'listings.fastCreator.scorecard.hints.descShort': 'Generate a persuasive English description with GEO and gifting context.',
  'listings.fastCreator.scorecard.hints.descTurkish': 'Non-English characters detected in buyer description; translate to 100% natural English.',
  'listings.fastCreator.scorecard.hints.descMarkdown': 'Etsy does not support Markdown; remove "**" or "#" markers.',
  'listings.fastCreator.scorecard.hints.missingPrice': 'Set the sale price ($).',
  'listings.fastCreator.scorecard.hints.missingShipping': 'Select a shipping profile and readiness state.',
  'listings.fastCreator.scorecard.hints.trademarkWarning': '{{count}} trademark/IP warning(s) present (1% score weight; review before publishing).',
  'listings.fastCreator.scorecard.gaps.noPhotos': 'No photos uploaded — add at least 5 photos for high CTR.',
  'listings.fastCreator.scorecard.gaps.fewPhotos': 'Only {{count}} photo(s) uploaded — add 5–7+ angle & scale shots for conversion.',
  'listings.fastCreator.scorecard.gaps.titleLength': 'Title is {{length}} chars — target 120–139 chars.',
  'listings.fastCreator.scorecard.gaps.titleAmpersand': 'Title contains "&" — use "and" for Etsy API compliance.',
  'listings.fastCreator.scorecard.gaps.tagsCount': 'Tags {{count}}/13 — fill all 13 long-tail tags.',
  'listings.fastCreator.scorecard.gaps.tagsSingleWord': 'Replace single-word tags with 2–3 word long-tail buyer phrases.',
  'listings.fastCreator.scorecard.gaps.missingTaxonomy': 'Official Etsy leaf category (Taxonomy ID) is not selected.',
  'listings.fastCreator.scorecard.gaps.missingDimensions': 'Clear dimensions (cm/inch) missing in description — add to cut return risk.',
  'listings.fastCreator.scorecard.gaps.missingPackage': 'Package contents / stand inclusion is not clearly stated in description.',
  'listings.fastCreator.scorecard.gaps.unansweredQuestions': '{{count}} unanswered AI buyer question(s) — answer in notes & update.',
  'listings.fastCreator.scorecard.gaps.descShort': 'Description is too short — generate SEO & GEO conversion copy with AI.',
  'listings.fastCreator.scorecard.gaps.descTurkish': 'Buyer description contains non-English characters — optimize in English.',
  'listings.fastCreator.scorecard.gaps.descMarkdown': 'Description contains Markdown symbols — convert to Etsy plain-text format.',
  'listings.fastCreator.scorecard.gaps.missingPrice': 'Sale price ($) is missing.',
  'listings.fastCreator.scorecard.gaps.missingShipping': 'Shipping profile not selected — delivery clarity directly boosts checkout conversion.'
};

function resolveScoreText(translate: ScoreTranslateFn | undefined, key: string, params?: Record<string, string | number>): string {
  const translated = translate?.(key, params);
  if (translated && translated !== key) {
    return translated;
  }
  let tpl = DEFAULT_SCORE_EN[key] || key;
  if (params) {
    for (const [k, v] of Object.entries(params)) {
      tpl = tpl.replace(new RegExp(`\\{\\{\\s*${k}\\s*\\}\\}`, 'g'), String(v));
    }
  }
  return tpl;
}

function computeStatus(score: number, maxScore: number): 'strong' | 'moderate' | 'weak' {
  const ratio = maxScore > 0 ? score / maxScore : 1;
  if (ratio >= 0.8) return 'strong';
  if (ratio >= 0.5) return 'moderate';
  return 'weak';
}

export function calculatePrePublishConversionScore(
  input: PrePublishScoreInput,
  translate?: ScoreTranslateFn
): PrePublishConversionScore {
  const t = (key: string, params?: Record<string, string | number>) => resolveScoreText(translate, key, params);
  const isDigital = input.listingType === 'digital';
  const title = (input.title || '').trim();
  const desc = (input.description || '').trim();
  const notes = (input.sellerNotes || '').trim();
  const materials = (input.materials || '').trim();
  const tags = Array.isArray(input.tags) ? input.tags.map(tg => (tg || '').trim()).filter(Boolean) : [];
  const gaps: string[] = [];

  // 1. VISUALS & CTR READINESS (Max 25)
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
    visualsHint = t('listings.fastCreator.scorecard.hints.noPhotos');
    gaps.push(t('listings.fastCreator.scorecard.gaps.noPhotos'));
  } else if (imgCount < 5) {
    visualsHint = t('listings.fastCreator.scorecard.hints.fewPhotos', { count: imgCount });
    gaps.push(t('listings.fastCreator.scorecard.gaps.fewPhotos', { count: imgCount }));
  } else if (typeof input.hasListingVideo === 'boolean') {
    visualsHint = input.hasListingVideo
      ? t('listings.fastCreator.scorecard.hints.videoReady')
      : t('listings.fastCreator.scorecard.hints.addVideoBoost');
  }

  // 2. SEO SEARCH MATCH (Max 25)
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
  const validTags = tags.filter(tg => tg.length > 0 && tg.length <= 20);
  const uniqueLowerTags = Array.from(new Set(validTags.map(tg => tg.toLowerCase())));
  if (uniqueLowerTags.length >= 13) tagsPts += 6;
  else if (uniqueLowerTags.length >= 10) tagsPts += 4;
  else if (uniqueLowerTags.length >= 5) tagsPts += 2;
  else if (uniqueLowerTags.length >= 1) tagsPts += 1;

  const multiWordCount = uniqueLowerTags.filter(tg => tg.split(/\s+/).length >= 2).length;
  const multiWordRatio = uniqueLowerTags.length > 0 ? multiWordCount / uniqueLowerTags.length : 0;
  if (uniqueLowerTags.length >= 8 && multiWordRatio >= 0.7) tagsPts += 4;
  else if (uniqueLowerTags.length >= 4 && multiWordRatio >= 0.4) tagsPts += 2;

  const categoryPts = (Number(input.selectedTaxonomyId) || 0) > 0 ? 3 : ((input.selectedCategory || '').trim().length > 0 ? 1 : 0);
  const materialPts = (isDigital || materials.length >= 2) ? 2 : 0;
  const seoScore = Math.min(25, titlePts + tagsPts + categoryPts + materialPts);

  let seoHint: string | undefined;
  if (title.length < 115) {
    seoHint = t('listings.fastCreator.scorecard.hints.titleShort');
    gaps.push(t('listings.fastCreator.scorecard.gaps.titleLength', { length: title.length }));
  } else if (hasAmpersand) {
    seoHint = t('listings.fastCreator.scorecard.hints.titleAmpersand');
    gaps.push(t('listings.fastCreator.scorecard.gaps.titleAmpersand'));
  }
  if (uniqueLowerTags.length < 13) {
    const missing = 13 - uniqueLowerTags.length;
    seoHint = seoHint || t('listings.fastCreator.scorecard.hints.missingTags', { missing });
    gaps.push(t('listings.fastCreator.scorecard.gaps.tagsCount', { count: uniqueLowerTags.length }));
  } else if (multiWordRatio < 0.7) {
    gaps.push(t('listings.fastCreator.scorecard.gaps.tagsSingleWord'));
  }
  if ((Number(input.selectedTaxonomyId) || 0) <= 0) {
    gaps.push(t('listings.fastCreator.scorecard.gaps.missingTaxonomy'));
  }

  // 3. BUYER CLARITY & EXPECTATION GAP (Max 20)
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
      gaps.push(t('listings.fastCreator.scorecard.gaps.missingDimensions'));
    }
    if (!hasPackage) {
      gaps.push(t('listings.fastCreator.scorecard.gaps.missingPackage'));
    }
  }
  if (unanswered > 0) {
    gaps.push(t('listings.fastCreator.scorecard.gaps.unansweredQuestions', { count: unanswered }));
  }
  clarityScore = Math.min(20, clarityScore);
  const clarityHint = clarityScore < 16
    ? (unanswered > 0
        ? t('listings.fastCreator.scorecard.hints.unansweredQuestions', { count: unanswered })
        : (isDigital
            ? t('listings.fastCreator.scorecard.hints.digitalClarity')
            : t('listings.fastCreator.scorecard.hints.physicalClarity')))
    : undefined;

  // 4. GEO & CONVERSION COPY (Max 15)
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
    geoHint = t('listings.fastCreator.scorecard.hints.descShort');
    gaps.push(t('listings.fastCreator.scorecard.gaps.descShort'));
  } else if (hasTurkishInDesc) {
    geoHint = t('listings.fastCreator.scorecard.hints.descTurkish');
    gaps.push(t('listings.fastCreator.scorecard.gaps.descTurkish'));
  } else if (hasMarkdown) {
    geoHint = t('listings.fastCreator.scorecard.hints.descMarkdown');
    gaps.push(t('listings.fastCreator.scorecard.gaps.descMarkdown'));
  }

  // 5. OFFER, SHIPPING & RETURNS (Max 14)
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
    offerHint = t('listings.fastCreator.scorecard.hints.missingPrice');
    gaps.push(t('listings.fastCreator.scorecard.gaps.missingPrice'));
  } else if (!isDigital && !(Number(input.selectedShippingProfileId) > 0)) {
    offerHint = t('listings.fastCreator.scorecard.hints.missingShipping');
    gaps.push(t('listings.fastCreator.scorecard.gaps.missingShipping'));
  }

  // 6. IP / POLICY SAFETY CHECK (Max 1 — 1% weight so score does not collapse)
  const trademarkCount = Math.max(0, Number(input.trademarkRiskWarningsCount) || 0);
  const ipScore = trademarkCount === 0 ? 1 : 0;
  const ipHint = trademarkCount > 0
    ? t('listings.fastCreator.scorecard.hints.trademarkWarning', { count: trademarkCount })
    : undefined;

  const totalScore = Math.min(100, visualsScore + seoScore + clarityScore + geoCopyScore + offerScore + ipScore);

  let grade: 'A+' | 'A' | 'B' | 'C' | 'D' = 'D';
  let tierLabel = t('listings.fastCreator.scorecard.tiers.needsWork');
  let tierTone: 'emerald' | 'sky' | 'amber' | 'rose' = 'rose';

  if (totalScore >= 90) {
    grade = 'A+';
    tierLabel = t('listings.fastCreator.scorecard.tiers.ready');
    tierTone = 'emerald';
  } else if (totalScore >= 80) {
    grade = 'A';
    tierLabel = t('listings.fastCreator.scorecard.tiers.strong');
    tierTone = 'emerald';
  } else if (totalScore >= 65) {
    grade = 'B';
    tierLabel = t('listings.fastCreator.scorecard.tiers.good');
    tierTone = 'sky';
  } else if (totalScore >= 45) {
    grade = 'C';
    tierLabel = t('listings.fastCreator.scorecard.tiers.moderate');
    tierTone = 'amber';
  }

  const pillars: ScorePillarResult[] = [
    { key: 'visuals', label: t('listings.fastCreator.scorecard.pillars.visuals'), score: visualsScore, maxScore: 25, pct: Math.round((visualsScore / 25) * 100), status: computeStatus(visualsScore, 25), hint: visualsHint },
    { key: 'seo', label: t('listings.fastCreator.scorecard.pillars.seo'), score: seoScore, maxScore: 25, pct: Math.round((seoScore / 25) * 100), status: computeStatus(seoScore, 25), hint: seoHint },
    { key: 'clarity', label: t('listings.fastCreator.scorecard.pillars.clarity'), score: clarityScore, maxScore: 20, pct: Math.round((clarityScore / 20) * 100), status: computeStatus(clarityScore, 20), hint: clarityHint },
    { key: 'geoCopy', label: t('listings.fastCreator.scorecard.pillars.geoCopy'), score: geoCopyScore, maxScore: 15, pct: Math.round((geoCopyScore / 15) * 100), status: computeStatus(geoCopyScore, 15), hint: geoHint },
    { key: 'offerLogistics', label: t('listings.fastCreator.scorecard.pillars.offerLogistics'), score: offerScore, maxScore: 14, pct: Math.round((offerScore / 14) * 100), status: computeStatus(offerScore, 14), hint: offerHint },
    { key: 'ipSafety', label: t('listings.fastCreator.scorecard.pillars.ipSafety'), score: ipScore, maxScore: 1, pct: ipScore * 100, status: ipScore === 1 ? 'strong' : 'moderate', hint: ipHint }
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
