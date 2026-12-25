import { TaxonomyNodeLike } from '../../utils/taxonomy-shortlist';
import type {
  AiShippingContext,
  CategoryAiSuggestion
} from '../etsy-listing-ai.service';

export type ListingAiTranslatorFn = (
  key: string,
  fallback: string,
  params?: Record<string, unknown>
) => string;

export function isMissingCustomerInfoWarning(warning: string): boolean {
  const lower = (warning || '').trim().toLowerCase();
  // i18n-allow-tr-start
  return lower.startsWith('eksik müşteri bilgisi:') || lower.startsWith('missing customer info:');
  // i18n-allow-tr-end
}

export function stripMissingInfoPrefix(warning: string): string {
  const trimmed = (warning || '').trim();
  const lower = trimmed.toLowerCase();
  // i18n-allow-tr-start
  for (const prefix of ['eksik müşteri bilgisi:', 'missing customer info:']) {
    if (lower.startsWith(prefix)) {
      return trimmed
        .slice(prefix.length)
        .trim()
        .replace(/,?\s*(?:yayınlamadan önce ekleyin|add before publishing)\.?$/i, '')
        .trim();
    }
  }
  // i18n-allow-tr-end
  return '';
}

export function extractQuestionsFromWarnings(warnings: string[], tr: ListingAiTranslatorFn): string[] {
  if (!Array.isArray(warnings) || warnings.length === 0) return [];
  const questions: string[] = [];
  for (const w of warnings) {
    if (!w) continue;
    if (isMissingCustomerInfoWarning(w)) {
      const body = stripMissingInfoPrefix(w);
      if (body) {
        questions.push(
          body.endsWith('?')
            ? body
            : tr('core.listingAi.brieflySpecifySuffix', `${body} (Please specify briefly)`, { question: body })
        );
      }
    }
  }
  return questions;
}

export function sanitizeEtsyPlainText(raw: string): string {
  if (!raw) return '';
  let cleaned = raw;
  cleaned = cleaned.replace(/^[ \t]*#{1,6}[ \t]*(?=[^\d\r\n])(.+?)[ \t]*#*[ \t]*$/gm, (_m, heading: string) =>
    heading.trim().toUpperCase()
  );
  cleaned = cleaned.replace(/\*\*(.+?)\*\*|__(.+?)__/gs, (_m, g1: string, g2: string) => g1 ?? g2 ?? '');
  cleaned = cleaned.replace(/\*\*/g, '').replace(/__/g, '');
  cleaned = cleaned.replace(/#{2,}/g, '');
  cleaned = cleaned.replace(/^[ \t]*[*\-+][ \t]+/gm, '• ');
  return cleaned.trim();
}

export function hasUnansweredSellerPlaceholder(text: string): boolean {
  return /\[[^\]]*(?:seller|provide|insert|enter|confirm|pending|unknown|tbd|not specified|not provided)[^\]]*\]|\b(?:seller\s+(?:to|must|should)\s+(?:provide|confirm|answer)|(?:to be|yet to be)\s+(?:provided|confirmed|determined)|awaiting\s+(?:the\s+)?seller|not\s+(?:provided|specified|confirmed)\s+by\s+(?:the\s+)?seller|tbd)\b/i.test(
    text
  );
}

export function removeUnansweredSellerFaq(description: string): string {
  if (!description) return '';

  const withoutUnansweredFaq = description.replace(
    /\bQ\s*:\s*([\s\S]*?)(?=\s*\bQ\s*:|$)/gi,
    (entry, content: string) => {
      const answerMarker = /\bA\s*:\s*/i.exec(content);
      const answer = answerMarker ? content.slice(answerMarker.index + answerMarker[0].length).trim() : '';

      if (!answer || hasUnansweredSellerPlaceholder(answer)) return '';
      return entry;
    }
  );

  const cleanedLines = withoutUnansweredFaq.split(/\r?\n/).map(line => {
    if (!hasUnansweredSellerPlaceholder(line)) return line;
    return line
      .split(/(?<=[.!?])\s+/u)
      .filter(sentence => !hasUnansweredSellerPlaceholder(sentence))
      .join(' ');
  });

  return cleanedLines
    .join('\n')
    .replace(/[\t ]{2,}/g, ' ')
    .replace(/[\t ]+\n/g, '\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

export function detectMissingCustomerInfoWarnings(
  tr: ListingAiTranslatorFn,
  title: string,
  notes?: string,
  materials?: string,
  variationsSummary?: string,
  isDigital?: boolean,
  hasImages?: boolean
): string[] {
  if (isDigital) return [];
  const blob = `${title || ''} ${notes || ''} ${materials || ''} ${variationsSummary || ''}`.toLowerCase();
  const warnings: string[] = [];

  // i18n-allow-tr-start
  const hasMeasurement =
    /(\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|ft|oz|ml|lt|gram|gr|kg)\b|\d+\s*"|\b(boyut|olcu|ölçü|ebat|height|width|length|depth|diameter|yukseklik|yükseklik|genislik|genişlik|derinlik|cap|çap|capacity|kapasite|hacim)\b)/i.test(
      blob
    );
  // i18n-allow-tr-end
  if (!hasMeasurement) {
    warnings.push(
      tr(
        'core.listingAi.missingInfoSize',
        'Missing Customer Info: What are the exact dimensions (cm/inch) and what do they measure (e.g. total height incl. base, diameter, or circumference)?'
      )
    );
  }

  // i18n-allow-tr-start
  const mentionsLighting =
    /\b(led|lamp|lamba|lambasi|lambası|night\s*light|isikli|ışıklı|light-up|light\s*up|aydinlatma|aydınlatma|neon)\b/i.test(
      blob
    );
  // i18n-allow-tr-end
  if (mentionsLighting) {
    // i18n-allow-tr-start
    const hasPowerInfo =
      /\b(usb|type-c|type\s*c|pil|pilli|battery|batteries|rechargeable|sarj|şarj|sarjli|şarjlı|adapter|adaptör|adaptor|plug|fis|fiş|fisli|fişli|aa|aaa|cr2032|solar)\b/i.test(
        blob
      );
    // i18n-allow-tr-end
    if (!hasPowerInfo) {
      warnings.push(
        tr(
          'core.listingAi.missingInfoLedPower',
          'Missing Customer Info: Does the LED/light run on an internal battery or USB cable, and how is it switched on/off?'
        )
      );
    }
  } else {
    // i18n-allow-tr-start
    const hasStaticMarker =
      /\b(pilsiz|ışıksız|isiksiz|no\s*battery|no\s*light|static|sabit|mekanik|hareketli|eklemli)\b/i.test(blob);
    // i18n-allow-tr-end
    if (!hasStaticMarker) {
      warnings.push(
        tr(
          'core.listingAi.missingInfoMechanism',
          'Missing Customer Info: Is the item purely static/mechanical or does it include moving parts, LED lighting, or batteries?'
        )
      );
    }
  }

  // i18n-allow-tr-start
  const isWearable =
    /\b(bracelet|bileklik|watch|kol\s*saati|crown|tac|taç|tiara|mask|maske|helmet|kask|ring|yuzuk|yüzük|bangle|choker)\b/i.test(
      blob
    );
  // i18n-allow-tr-end
  if (isWearable) {
    // i18n-allow-tr-start
    const hasSizingGuidance =
      /\b(circumference|cevre|çevre|mezura|measuring\s*tape|adjustable|ayarlanabilir|one\s*size\s*fits|ring\s*size|us\s*size|wrist\s*size|head\s*size|size\s*chart|beden\s*tablosu|personalization|kisisellestirme|kişiselleştirme)\b/i.test(
        blob
      );
    // i18n-allow-tr-end
    if (!hasSizingGuidance) {
      warnings.push(
        tr(
          'core.listingAi.missingInfoWearableSizing',
          'Missing Customer Info: How should the buyer measure their fit (e.g. flexible tape circumference) and use size/Personalization options?'
        )
      );
    }
  }

  // i18n-allow-tr-start
  const hasPackageInfo =
    /\b(stand|taban|kaide|kutu\s*içeriği|kutu\s*icerigi|paket\s*içeriği|paket\s*icerigi|box\s*includes|package\s*includes|dahil)\b/i.test(
      blob
    );
  // i18n-allow-tr-end
  if (!hasPackageInfo) {
    warnings.push(
      hasImages
        ? tr(
            'core.listingAi.missingInfoBoxWithImage',
            'Missing Customer Info: What is included in the box (is the display stand/base shown in the photo included, and does it detach from the base)?'
          )
        : tr(
            'core.listingAi.missingInfoBoxGeneric',
            'Missing Customer Info: What is included in the package (is a display stand/base or extra parts included)?'
          )
    );
  }

  return warnings;
}

export function formatProcessingDuration(shippingInfo?: AiShippingContext): string | null {
  if (!shippingInfo) return null;
  const isWeeks = (shippingInfo.processingTimeUnit || '').toLowerCase() === 'weeks';
  const singular = isWeeks ? 'week' : 'business day';
  const plural = isWeeks ? 'weeks' : 'business days';
  const minP = shippingInfo.minProcessingDays;
  const maxP = shippingInfo.maxProcessingDays;

  if (minP != null && maxP != null && (minP > 0 || maxP > 0)) {
    if (minP === maxP) return `${minP} ${minP === 1 ? singular : plural}`;
    return `${minP}-${maxP} ${plural}`;
  }
  if (minP != null && minP > 0) return `${minP} ${minP === 1 ? singular : plural}`;
  if (maxP != null && maxP > 0) return `up to ${maxP} ${maxP === 1 ? singular : plural}`;
  if (shippingInfo.processingDaysDisplay?.trim()) {
    // i18n-allow-tr-start
    return shippingInfo.processingDaysDisplay
      .replace(/iş günü/gi, 'business days')
      .replace(/hafta/gi, 'weeks')
      .trim();
    // i18n-allow-tr-end
  }
  return null;
}

export function formatDeliveryDuration(shippingInfo?: AiShippingContext): string | null {
  if (!shippingInfo) return null;
  const minD = shippingInfo.minDeliveryDays;
  const maxD = shippingInfo.maxDeliveryDays;
  if (minD != null && maxD != null && (minD > 0 || maxD > 0)) {
    if (minD === maxD) return `${minD} ${minD === 1 ? 'business day' : 'business days'}`;
    return `${minD}-${maxD} business days`;
  }
  if (minD != null && minD > 0) return `${minD} ${minD === 1 ? 'business day' : 'business days'}`;
  if (maxD != null && maxD > 0) return `up to ${maxD} ${maxD === 1 ? 'business day' : 'business days'}`;
  return null;
}

export function buildShippingPromptBlock(shippingInfo?: AiShippingContext): {
  ruleInstruction: string;
  contextBlock: string;
} {
  if (shippingInfo?.isDigital) {
    return {
      ruleInstruction: `5. DIGITAL DELIVERY (NO PHYSICAL SHIPPING):
   - This is a DIGITAL DOWNLOAD listing. State clearly that it is an instant digital download available immediately after purchase — NEVER mention physical shipping, business days, packaging, or transit times.`,
      contextBlock: `SHIPPING & FULFILLMENT PROFILE DATA:
- Product Type: Digital Download (Instant Digital Delivery — No physical shipping)`
    };
  }

  const processingText = formatProcessingDuration(shippingInfo);
  const deliveryText = formatDeliveryDuration(shippingInfo);
  const readinessRaw = (shippingInfo?.readinessState || '').toLowerCase();
  const readinessMode =
    readinessRaw === 'made_to_order'
      ? 'Made to Order (crafted individually upon order)'
      : readinessRaw === 'ready_to_ship'
        ? 'Ready to Ship (in stock)'
        : null;

  const lines: string[] = [];
  if (readinessMode) lines.push(`- Production / Readiness Status: ${readinessMode}`);
  if (processingText) lines.push(`- Processing / Dispatch Time: ${processingText}`);
  if (deliveryText) lines.push(`- Estimated Shipping Transit Time: ${deliveryText}`);
  if (shippingInfo?.destinationsSummary)
    lines.push(`- Destination Transit Breakdown: ${shippingInfo.destinationsSummary}`);
  if (shippingInfo?.hasFreeShipping) lines.push(`- Shipping Cost Benefit: Free Shipping available`);
  if (shippingInfo?.mailClass) lines.push(`- Shipping Method / Mail Class: ${shippingInfo.mailClass}`);
  if (shippingInfo?.originCountryIso) lines.push(`- Ships From (Origin Country): ${shippingInfo.originCountryIso}`);
  if (shippingInfo?.returnPolicySummary)
    lines.push(`- Return & Exchange Policy: ${shippingInfo.returnPolicySummary}`);
  if (shippingInfo?.profileTitle) {
    lines.push(
      `- Internal Seller Profile Reference Label (DO NOT PRINT THIS NAME AS A CARRIER OR SHIPPING METHOD): "${shippingInfo.profileTitle}"`
    );
  }

  if (lines.length === 0) {
    return {
      ruleInstruction: `5. TRUST & SHIPPING GUARANTEE:
   - Include secure tracked shipping and 100% satisfaction / safe delivery guarantee. Do NOT fabricate specific processing day counts (such as "1-3 business days") if none are provided in the shipping data.`,
      contextBlock: ''
    };
  }

  return {
    ruleInstruction: `5. TRUST & EXACT SHIPPING PROFILE COMPLIANCE (MANDATORY):
   - You MUST write the shipping/processing section using ONLY the EXACT processing/dispatch time, production mode (Made to Order vs Ready to Ship), estimated transit days, free shipping status, and return policy provided in "SHIPPING & FULFILLMENT PROFILE DATA" below.
   - NEVER invent, guess, or default to "Ships within 1-3 business days" unless the provided shipping profile data explicitly specifies 1-3 business days!
   - If the profile specifies a different timeframe (e.g. 3-5 business days, 1-2 weeks, or destination-specific delivery windows), state those EXACT timeframes naturally in English.
   - CRITICAL PROFILE NAME RULE: NEVER output the seller's internal shipping profile reference label (e.g. an internal profile nickname) as a carrier, courier, or service name in the buyer-facing description.`,
    contextBlock: `SHIPPING & FULFILLMENT PROFILE DATA (USE THESE EXACT NUMBERS & CONDITIONS):
${lines.join('\n')}`
  };
}

export function formatInputSourcesDescription(
  sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
  tr: ListingAiTranslatorFn
): string {
  const list: string[] = [];
  if (sources.hasTitle) list.push(tr('core.listingAi.sourceTitle', '✍️ Title'));
  if (sources.hasImage) list.push(tr('core.listingAi.sourceImage', '📷 Image'));
  if (sources.hasDescription) list.push(tr('core.listingAi.sourceDescription', '📝 Description'));
  return list.length > 0 ? `(${list.join(' + ')})` : '';
}

export function parseTaxonomyJsonResponse(raw: string): Record<string, unknown> {
  if (!raw) return {};
  let clean = raw.trim();
  if (clean.startsWith('```json')) clean = clean.substring(7);
  else if (clean.startsWith('```')) clean = clean.substring(3);
  if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
  clean = clean.trim();

  const firstBrace = clean.indexOf('{');
  const lastBrace = clean.lastIndexOf('}');
  if (firstBrace >= 0 && lastBrace > firstBrace) {
    clean = clean.substring(firstBrace, lastBrace + 1);
  }

  try {
    return JSON.parse(clean) as Record<string, unknown>;
  } catch {
    return {};
  }
}

export function suggestOfflineCategoryDetailed(
  tr: ListingAiTranslatorFn,
  title: string,
  desc: string,
  sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
  isFallbackFromError: boolean,
  candidates: TaxonomyNodeLike[] = []
): CategoryAiSuggestion {
  const text = `${title} ${desc}`.toLowerCase();
  const sourcesText = formatInputSourcesDescription(sources, tr);

  const localProvider = isFallbackFromError
    ? tr('core.listingAi.localRuleEngineFallback', 'Local Rule Engine (Fallback)')
    : tr('core.listingAi.localTaxonomyEngine', 'Local Rule Engine');
  const localBase = tr('core.listingAi.localTaxonomyEngine', 'Local Rule Engine');

  if (candidates.length > 0) {
    const [best, ...rest] = candidates;
    return {
      taxonomyId: best.id,
      categoryPath: best.path,
      confidenceScore: 70,
      reasoning: tr(
        'core.listingAi.categoryReasoningTaxonomyMatch',
        'Keywords in the title/description achieved the highest score in the live Etsy Seller Taxonomy tree.'
      ),
      providerUsed: localProvider,
      isLive: false,
      message: tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #${best.id} ${best.path}`, {
        sources: sourcesText,
        id: best.id,
        path: best.path
      }),
      inputSources: sources,
      alternatives: rest.slice(0, 3).map((c, i) => ({
        taxonomyId: c.id,
        categoryPath: c.path,
        confidenceScore: 65 - i * 5
      }))
    };
  }

  // i18n-allow-tr-start
  const isBags =
    text.includes('çanta') ||
    text.includes('bag') ||
    text.includes('purse') ||
    text.includes('omuz çantası') ||
    text.includes('handbag');
  const isTote = text.includes('tote') || text.includes('bez çanta') || text.includes('kanvas');
  const isJewelry =
    text.includes('kolye') ||
    text.includes('necklace') ||
    text.includes('takı') ||
    text.includes('jewelry') ||
    text.includes('pendant');
  const isFigurines =
    text.includes('3d') ||
    text.includes('baskı') ||
    text.includes('print') ||
    text.includes('figür') ||
    text.includes('ejderha') ||
    text.includes('dragon') ||
    text.includes('fidget');
  const isLighting =
    text.includes('lamba') || text.includes('lamp') || text.includes('ışık') || text.includes('gece lambası');
  const isMugs =
    text.includes('seramik') || text.includes('kupa') || text.includes('mug') || text.includes('fincan');
  // i18n-allow-tr-end

  if (isBags) {
    return {
      taxonomyId: 132,
      categoryPath: 'Bags & Purses > Handbags > Shoulder Bags',
      confidenceScore: 92,
      reasoning: tr(
        'core.listingAi.categoryReasoningBags',
        'Bag, handbag, and tote keywords matched Etsy Bags & Purses taxonomy.'
      ),
      providerUsed: localProvider,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #132 Bags & Purses > Handbags > Shoulder Bags`,
        { sources: sourcesText, id: 132, path: 'Bags & Purses > Handbags > Shoulder Bags' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 134, categoryPath: 'Bags & Purses > Handbags > Tote Bags', confidenceScore: 85 },
        { taxonomyId: 133, categoryPath: 'Bags & Purses > Handbags > Crossbody Bags', confidenceScore: 80 }
      ]
    };
  }

  if (isTote) {
    return {
      taxonomyId: 134,
      categoryPath: 'Bags & Purses > Handbags > Tote Bags',
      confidenceScore: 93,
      reasoning: tr(
        'core.listingAi.categoryReasoningTote',
        'Tote and canvas bag terms align cleanly with Etsy Tote Bags leaf category.'
      ),
      providerUsed: localBase,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #134 Bags & Purses > Handbags > Tote Bags`,
        { sources: sourcesText, id: 134, path: 'Bags & Purses > Handbags > Tote Bags' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 132, categoryPath: 'Bags & Purses > Handbags > Shoulder Bags', confidenceScore: 82 }
      ]
    };
  }

  if (isJewelry) {
    return {
      taxonomyId: 204,
      categoryPath: 'Jewelry > Necklaces',
      confidenceScore: 94,
      reasoning: tr(
        'core.listingAi.categoryReasoningJewelry',
        'Jewelry and necklace terms matched Etsy Jewelry > Necklaces department.'
      ),
      providerUsed: localBase,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #204 Jewelry > Necklaces`,
        { sources: sourcesText, id: 204, path: 'Jewelry > Necklaces' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 211, categoryPath: 'Jewelry > Necklaces > Pendants', confidenceScore: 88 },
        { taxonomyId: 220, categoryPath: 'Jewelry > Rings', confidenceScore: 70 }
      ]
    };
  }

  if (isFigurines) {
    return {
      taxonomyId: 130,
      categoryPath: 'Art & Collectibles > Sculpture > Figurines',
      confidenceScore: 92,
      reasoning: tr(
        'core.listingAi.categoryReasoningFigurines',
        '3D print, figurine, and sculpture keywords matched Etsy Sculptures & Figurines.'
      ),
      providerUsed: localBase,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #130 Art & Collectibles > Sculpture > Figurines`,
        { sources: sourcesText, id: 130, path: 'Art & Collectibles > Sculpture > Figurines' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 69, categoryPath: 'Art & Collectibles > Collectibles > Figurines & Knick Knacks', confidenceScore: 85 },
        { taxonomyId: 6785, categoryPath: 'Craft Supplies & Tools > Blanks > Figurines > Monsters & Fantasy', confidenceScore: 80 },
        { taxonomyId: 68, categoryPath: 'Craft Supplies & Tools > Digital', confidenceScore: 75 }
      ]
    };
  }

  if (isLighting) {
    return {
      taxonomyId: 1041,
      categoryPath: 'Home & Living > Lighting > Lamps',
      confidenceScore: 90,
      reasoning: tr(
        'core.listingAi.categoryReasoningLighting',
        'Lighting and decorative lamp terms matched Etsy Lighting department.'
      ),
      providerUsed: localBase,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #1041 Home & Living > Lighting > Lamps`,
        { sources: sourcesText, id: 1041, path: 'Home & Living > Lighting > Lamps' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 1042, categoryPath: 'Home & Living > Lighting > Night Lights', confidenceScore: 86 }
      ]
    };
  }

  if (isMugs) {
    return {
      taxonomyId: 943,
      categoryPath: 'Home & Living > Kitchen & Dining > Drinkware > Mugs',
      confidenceScore: 95,
      reasoning: tr(
        'core.listingAi.categoryReasoningMugs',
        'Drinkware and ceramic mug keywords matched Etsy Mugs leaf category.'
      ),
      providerUsed: localBase,
      isLive: false,
      message: tr(
        'core.listingAi.localTaxonomyMessage',
        `⚡ Local Taxonomy Engine ${sourcesText}: #943 Home & Living > Kitchen & Dining > Drinkware > Mugs`,
        { sources: sourcesText, id: 943, path: 'Home & Living > Kitchen & Dining > Drinkware > Mugs' }
      ),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 992, categoryPath: 'Home & Living > Outdoor & Gardening > Planters & Pots', confidenceScore: 70 }
      ]
    };
  }

  return {
    taxonomyId: 130,
    categoryPath: 'Art & Collectibles > Sculptures > Busts & Statues',
    confidenceScore: 75,
    reasoning: tr('core.listingAi.categoryReasoningGeneral', 'General handmade art & craft leaf category selected.'),
    providerUsed: localBase,
    isLive: false,
    message: tr(
      'core.listingAi.localTaxonomyMessage',
      `⚡ Local Taxonomy Engine ${sourcesText}: #130 Art & Collectibles > Sculpture > Figurines`,
      { sources: sourcesText, id: 130, path: 'Art & Collectibles > Sculpture > Figurines' }
    ),
    inputSources: sources,
    alternatives: [
      { taxonomyId: 1054, categoryPath: 'Home & Living > Home Decor > Wall Decor', confidenceScore: 70 }
    ]
  };
}

export function detectCategoryFromKeywords(text: string): string {
  // i18n-allow-tr-start
  const lower = text.toLowerCase();

  if (
    lower.includes('çanta') ||
    lower.includes('bag') ||
    lower.includes('purse') ||
    lower.includes('tote') ||
    lower.includes('cüzdan') ||
    lower.includes('crossbody')
  ) {
    return 'Bags & Purses > Handbags > Shoulder Bags';
  }
  if (
    lower.includes('kolye') ||
    lower.includes('necklace') ||
    lower.includes('takı') ||
    lower.includes('jewelry') ||
    lower.includes('yüzük') ||
    lower.includes('ring') ||
    lower.includes('bileklik') ||
    lower.includes('küpe') ||
    lower.includes('silver') ||
    lower.includes('gümüş')
  ) {
    return 'Jewelry > Necklaces > Pendants';
  }
  if (
    lower.includes('3d') ||
    lower.includes('baskı') ||
    lower.includes('print') ||
    lower.includes('figür') ||
    lower.includes('ejderha') ||
    lower.includes('fidget') ||
    lower.includes('balisong')
  ) {
    return 'Art & Collectibles > Sculptures > 3D Printed Figurines';
  }
  if (
    lower.includes('ahşap') ||
    lower.includes('wood') ||
    lower.includes('lamba') ||
    lower.includes('lamp') ||
    lower.includes('tablo') ||
    lower.includes('dekor') ||
    lower.includes('mobilya') ||
    lower.includes('mum') ||
    lower.includes('candle')
  ) {
    return 'Home & Living > Lighting > Lamps';
  }
  if (
    lower.includes('seramik') ||
    lower.includes('ceramic') ||
    lower.includes('kupa') ||
    lower.includes('mug') ||
    lower.includes('fincan') ||
    lower.includes('saksı') ||
    lower.includes('porselen')
  ) {
    return 'Home & Living > Kitchen & Dining > Drinkware > Mugs';
  }
  if (
    lower.includes('tişört') ||
    lower.includes('t-shirt') ||
    lower.includes('hoodie') ||
    lower.includes('sweatshirt') ||
    lower.includes('giyim') ||
    lower.includes('shirt')
  ) {
    return 'Clothing > Unisex Adult Clothing > Tops & Tees > T-shirts';
  }
  // i18n-allow-tr-end
  return 'Art & Collectibles > Fine Art Ceramics & Crafts';
}

export function normalizeTitleLength(title: string): string {
  if (!title) return '';
  const clean = title
    .replace(/\s*&\s*/g, ' and ')
    .replace(/\s+/g, ' ')
    .trim();
  if (clean.length <= 140) return clean;
  const sub = clean.slice(0, 140);
  const lastComma = sub.lastIndexOf(',');
  const lastPipe = sub.lastIndexOf('|');
  const lastSpace = sub.lastIndexOf(' ');
  const cutPoint = Math.max(lastComma, lastPipe, lastSpace);
  const trimmed = cutPoint > 100 ? sub.slice(0, cutPoint).trim() : sub.trim();
  return trimmed.replace(/[,|\-–]+$/g, '').trim();
}

export function generateRuleBasedTitle(userInput: string): string {
  // i18n-allow-tr-start
  const lower = (userInput || '').toLowerCase().trim();

  if (lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote')) {
    return 'Handmade Women Handbag, Genuine Leather Shoulder Bag, Artisan Crafted Boho Tote Purse, Minimalist Casual Crossbody, Elegant Gift for Her';
  }
  if (
    lower.includes('kolye') ||
    lower.includes('necklace') ||
    lower.includes('takı') ||
    lower.includes('jewelry') ||
    lower.includes('gümüş') ||
    lower.includes('silver') ||
    lower.includes('bileklik') ||
    lower.includes('yüzük')
  ) {
    return 'Handmade 925 Sterling Silver Pendant Necklace, Dainty Personalized Nameplate Charm, Minimalist Celestial Choker, Birthday Gift for Her';
  }
  if (
    lower.includes('3d') ||
    lower.includes('baskı') ||
    lower.includes('figür') ||
    lower.includes('ejderha') ||
    lower.includes('dragon') ||
    lower.includes('fidget')
  ) {
    return 'Articulated Crystal Dragon 3D Printed Fidget Toy, Flexible Dragon Desk Pet, Fantasy Mythical Beast Figurine Birthday Gift';
  }
  if (
    lower.includes('ahşap') ||
    lower.includes('wood') ||
    lower.includes('lamba') ||
    lower.includes('lamp') ||
    lower.includes('ışık')
  ) {
    return 'Handcrafted Wooden Ambient Desk Lamp, Modern Geometric Table Night Light, Rustic Walnut Wood Light, Unique Housewarming Birthday Gift';
  }
  if (
    lower.includes('seramik') ||
    lower.includes('ceramic') ||
    lower.includes('kupa') ||
    lower.includes('mug') ||
    lower.includes('fincan')
  ) {
    return 'Handmade Ceramic Coffee Mug, Artisan Pottery Speckled Tea Cup, Rustic Stoneware Mug, Aesthetic Kitchenware, Unique Housewarming Gift';
  }
  if (
    lower.includes('tişört') ||
    lower.includes('t-shirt') ||
    lower.includes('hoodie') ||
    lower.includes('sweatshirt')
  ) {
    return 'Comfortable Vintage Graphic T-Shirt, Premium Cotton Aesthetic Tee, Minimalist Retro Streetwear Top, Unisex Casual Everyday Shirt Gift';
  }

  if (userInput && userInput.trim().length > 2) {
    const clean = userInput.trim().replace(/[^\w\sğüşıöçĞÜŞİÖÇ-]/gi, '');
    const candidate = `Handmade ${clean} Artisan Design, Custom Personalized Gift for Her or Him, Aesthetic Minimalist Decor, Premium Unique Keepsake`;
    return normalizeTitleLength(candidate);
  }
  // i18n-allow-tr-end
  return 'Handmade Artisan Crafted Gift, Custom Personalized Keepsake Design, Minimalist Aesthetic Decor, Unique Birthday Present for Her';
}

export function generateRuleBasedTags(userInput: string): string[] {
  // i18n-allow-tr-start
  const lower = (userInput || '').toLowerCase().trim();

  if (lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote')) {
    return [
      'handmade handbag',
      'women leather bag',
      'shoulder tote bag',
      'artisan crafted bag',
      'boho chic purse',
      'gift for her',
      'minimalist handbag',
      'everyday crossbody',
      'custom women purse',
      'casual tote purse',
      'unique gift for mom',
      'brown leather purse',
      'fashion accessory'
    ];
  }
  if (
    lower.includes('kolye') ||
    lower.includes('necklace') ||
    lower.includes('takı') ||
    lower.includes('jewelry') ||
    lower.includes('gümüş') ||
    lower.includes('silver')
  ) {
    return [
      'silver necklace',
      'handmade jewelry',
      'dainty pendant',
      'gift for her',
      '925 sterling silver',
      'minimalist necklace',
      'personalized gift',
      'celestial jewelry',
      'bridesmaid gift',
      'birthday gift mom',
      'custom charm pendant',
      'boho choker',
      'everyday necklace'
    ];
  }
  if (
    lower.includes('3d') ||
    lower.includes('baskı') ||
    lower.includes('figür') ||
    lower.includes('ejderha') ||
    lower.includes('fidget')
  ) {
    return [
      'crystal dragon',
      '3d printed dragon',
      'articulated dragon',
      'fidget dragon toy',
      'desk pet figurine',
      'fantasy room decor',
      'sensory fidget toy',
      'flexi dragon 3d',
      'bambu lab print',
      'dnd mythical gift',
      'birthday gift boy',
      'unique desk decor',
      'dragon sculpture'
    ];
  }
  if (lower.includes('ahşap') || lower.includes('wood') || lower.includes('lamba') || lower.includes('lamp')) {
    return [
      'wooden desk lamp',
      'table night light',
      'rustic wood lamp',
      'modern home decor',
      'geometric lamp',
      'housewarming gift',
      'artisan wood craft',
      'ambient room light',
      'minimalist decor',
      'bedside night lamp',
      'unique wood gift',
      'handmade table lamp',
      'cozy home light'
    ];
  }
  if (lower.includes('seramik') || lower.includes('ceramic') || lower.includes('kupa') || lower.includes('mug')) {
    // i18n-allow-tr-end
    return [
      'ceramic coffee mug',
      'artisan pottery cup',
      'handmade stoneware',
      'aesthetic tea mug',
      'speckled mug',
      'kitchen aesthetic',
      'housewarming gift',
      'pottery coffee cup',
      'boho kitchenware',
      'cozy morning mug',
      'gift for coffee lover',
      'unique ceramic cup',
      'tableware gift'
    ];
  }

  return [
    'handmade artisan gift',
    'personalized present',
    'custom order gift',
    'aesthetic room decor',
    'unique handcrafted',
    'gift for her',
    'gift for him',
    'birthday gift idea',
    'minimalist design',
    'premium craft item',
    'keepsake souvenir',
    'trend etsy item',
    'handcrafted delight'
  ];
}

export function normalizeTagsList(tags: unknown[], contextHint?: string): string[] {
  if (!Array.isArray(tags)) return [];
  const cleanList = tags
    .map(t => String(t).toLowerCase().replace(/[^a-z0-9\s]/g, '').trim())
    .filter(t => t.length > 0 && t.length <= 20);

  const unique = Array.from(new Set(cleanList));
  if (unique.length >= 13) return unique.slice(0, 13);

  if (contextHint && contextHint.trim().length > 0) {
    const dynamicPool = generateRuleBasedTags(contextHint)
      .map(t => t.toLowerCase().replace(/[^a-z0-9\s]/g, '').trim())
      .filter(t => t.length > 0 && t.length <= 20);
    for (const dyn of dynamicPool) {
      if (unique.length >= 13) break;
      if (!unique.includes(dyn)) unique.push(dyn);
    }
  }

  const padPool = [
    'handmade gift',
    'unique keepsake',
    'artisan crafted',
    'custom home decor',
    'thoughtful gift',
    'birthday present',
    'housewarming gift'
  ];
  for (const p of padPool) {
    if (unique.length >= 13) break;
    if (!unique.includes(p)) unique.push(p);
  }
  return unique.slice(0, 13);
}

export function buildRuleBasedShippingLine(shippingInfo?: AiShippingContext): string {
  if (shippingInfo?.isDigital) {
    return 'Instant digital download available immediately after purchase (no physical shipping)';
  }

  const parts: string[] = [];
  const processing = formatProcessingDuration(shippingInfo);
  const delivery = formatDeliveryDuration(shippingInfo);
  const readiness = (shippingInfo?.readinessState || '').toLowerCase() === 'made_to_order' ? 'Made to order; ' : '';

  if (processing) {
    parts.push(`${readiness}Dispatched within ${processing}`);
  } else if (readiness) {
    parts.push('Made to order with tracked shipping');
  }

  if (delivery) {
    parts.push(`Estimated delivery: ${delivery}`);
  }
  if (shippingInfo?.hasFreeShipping) {
    parts.push('Free Shipping included');
  }

  if (parts.length > 0) {
    return `${parts.join(' • ')} in protective packaging`;
  }
  return 'Secure tracked shipping in protective gift-ready packaging';
}

export function generateRuleBasedDescription(
  userInput: string,
  materials?: string,
  preliminaryNotes?: string,
  shippingInfo?: AiShippingContext
): string {
  const combined = `${userInput || ''} ${preliminaryNotes || ''}`.trim();
  const lower = combined.toLowerCase();
  const shippingLine = buildRuleBasedShippingLine(shippingInfo);

  // i18n-allow-tr-start
  let customSizeLine = '';
  const sizeMatch = combined.match(/(?:boyut|ölçü|ebat|size|dimension|height|width|cm|mm|inch)[^.\n,]*/i);
  if (sizeMatch && sizeMatch[0]) {
    customSizeLine = `\n• Dimensions: ${sizeMatch[0].trim()}`;
  }

  let customColorLine = '';
  const colorMatch = combined.match(/(?:renk|color|led|işık|shade)[^.\n,]*/i);
  if (colorMatch && colorMatch[0]) {
    customColorLine = `\n• Color & Finish Details: ${colorMatch[0].trim()}`;
  }

  const materialLine = (materials || '').trim() ? `\n• Materials: ${materials!.trim()}` : '';

  const isBagItem = lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote');
  const isJewelryItem =
    lower.includes('kolye') ||
    lower.includes('takı') ||
    lower.includes('necklace') ||
    lower.includes('jewelry') ||
    lower.includes('yüzük');
  // i18n-allow-tr-end

  if (isBagItem) {
    return (
      `ARTISAN HANDCRAFTED BAG\n\n` +
      `Expertly crafted for everyday versatility and refined style, combining durable artisan stitching with comfortable daily practicality.\n\n` +
      `KEY HIGHLIGHTS & SPECIFICATIONS` +
      customSizeLine +
      customColorLine +
      materialLine +
      `\n• Handcrafted construction with reinforced stitching` +
      `\n• Designed for comfortable everyday carry (non-electronic mechanical accessory)\n\n` +
      `PACKAGING & SHIPPING\n` +
      `• ${shippingLine}\n` +
      `• Carefully packed in protective wrapping to ensure safe arrival.`
    );
  }

  if (isJewelryItem) {
    return (
      `HANDCRAFTED ARTISAN JEWELRY\n\n` +
      `Crafted with attention to detail for comfortable wear and lasting everyday elegance.\n\n` +
      `SPECIFICATIONS & SIZING CLARITY` +
      customSizeLine +
      customColorLine +
      materialLine +
      `\n• Wearable Fit Guidance: Measure the intended area gently with a flexible measuring tape in cm or inches and select your option before checkout\n\n` +
      `PACKAGING & SHIPPING\n` +
      `• ${shippingLine}\n` +
      `• Packed in a protective jewelry box for safe transit.`
    );
  }

  return (
    `HANDCRAFTED ARTISAN CREATION\n\n` +
    `Individually crafted with care to bring authentic artisan character and lasting quality to your space.\n\n` +
    `DETAILS & SPECIFICATIONS` +
    customSizeLine +
    customColorLine +
    materialLine +
    `\n• Handcrafted finish with careful quality inspection prior to dispatch\n\n` +
    `PACKAGING & SHIPPING\n` +
    `• ${shippingLine}\n` +
    `• Feel free to message our workshop via Etsy Messages for custom requests or sizing questions.`
  );
}
