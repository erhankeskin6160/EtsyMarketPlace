import { TaxonomyNodeLike } from '../../utils/taxonomy-shortlist';
import type { DistilledCompetitorPromptContext } from '../competitor-seo-intelligence.service';
import type {
  AiDescriptionContext,
  AiTagsContext,
  AiTitleContext,
  AiTitleSuggestionOption,
  CompleteListingOptions
} from '../etsy-listing-ai.service';
import {
  ListingAiTranslatorFn,
  buildShippingPromptBlock,
  detectMissingCustomerInfoWarnings,
  extractQuestionsFromWarnings,
  generateRuleBasedDescription,
  generateRuleBasedTags,
  generateRuleBasedTitle,
  normalizeTitleLength,
  sanitizeEtsyPlainText
} from './listing-ai-rules-and-offline.helper';

export function appendCompetitorBlock(
  userPrompt: string,
  intel?: DistilledCompetitorPromptContext | null
): string {
  const block = intel?.promptBlock?.trim();
  return block ? `${userPrompt}\n\n${block}` : userPrompt;
}

export function parseTagsJsonResponse(raw: string, fallbackInput: string): string[] {
  if (!raw) return generateRuleBasedTags(fallbackInput);
  let clean = raw.trim();
  if (clean.startsWith('```json')) clean = clean.substring(7);
  else if (clean.startsWith('```')) clean = clean.substring(3);
  if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
  clean = clean.trim();

  const firstBracket = clean.indexOf('[');
  const lastBracket = clean.lastIndexOf(']');
  if (firstBracket >= 0 && lastBracket > firstBracket) {
    clean = clean.substring(firstBracket, lastBracket + 1);
  }

  try {
    const parsed = JSON.parse(clean) as unknown;
    if (Array.isArray(parsed)) {
      return parsed.map(s => String(s).toLowerCase().trim());
    }
    if (parsed && typeof parsed === 'object' && Array.isArray((parsed as { tags?: unknown[] }).tags)) {
      return (parsed as { tags: unknown[] }).tags.map(s => String(s).toLowerCase().trim());
    }
  } catch {
    // ignore invalid JSON and fall back to rule-based tags
  }
  return generateRuleBasedTags(fallbackInput);
}

export function normalizeTitleSuggestionsArray(
  rawSuggestions: unknown,
  defaultAngles: [string, string, string],
  tr: ListingAiTranslatorFn,
  fallbackTitle?: string
): AiTitleSuggestionOption[] {
  const result: AiTitleSuggestionOption[] = [];

  if (Array.isArray(rawSuggestions)) {
    rawSuggestions.forEach((entry, idx) => {
      if (typeof entry === 'string' && entry.trim()) {
        result.push({
          angle: defaultAngles[idx] || tr('core.listingAi.strategyLabel', `Strategy ${idx + 1}`, { index: idx + 1 }),
          title: normalizeTitleLength(entry)
        });
      } else if (entry && typeof entry === 'object') {
        const obj = entry as { title?: unknown; text?: unknown; angle?: unknown; label?: unknown };
        const text = String(obj.title || obj.text || '').trim();
        const angle = String(
          obj.angle ||
            obj.label ||
            defaultAngles[idx] ||
            tr('core.listingAi.strategyLabel', `Strategy ${idx + 1}`, { index: idx + 1 })
        ).trim();
        if (text) {
          result.push({ angle, title: normalizeTitleLength(text) });
        }
      }
    });
  }

  const seen = new Set<string>();
  const unique = result.filter(item => {
    const key = item.title.toLowerCase();
    if (!item.title || seen.has(key)) return false;
    seen.add(key);
    return true;
  });

  if (unique.length === 0 && fallbackTitle && fallbackTitle.trim()) {
    unique.push({ angle: defaultAngles[0], title: normalizeTitleLength(fallbackTitle) });
  }

  return unique.slice(0, 3);
}

export function parseTitleSuggestionsPayload(
  raw: string,
  fallbackInput: string,
  defaultAngles: [string, string, string],
  tr: ListingAiTranslatorFn
): { title: string; titleSuggestions: AiTitleSuggestionOption[] } {
  if (!raw || !raw.trim()) {
    const fallback = generateRuleBasedTitle(fallbackInput);
    return { title: fallback, titleSuggestions: [{ angle: defaultAngles[0], title: fallback }] };
  }

  let clean = raw.trim();
  if (clean.startsWith('```json')) clean = clean.substring(7);
  else if (clean.startsWith('```')) clean = clean.substring(3);
  if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
  clean = clean.trim();

  const firstBrace = clean.indexOf('{');
  const lastBrace = clean.lastIndexOf('}');
  if (firstBrace >= 0 && lastBrace > firstBrace) {
    try {
      const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1)) as {
        title?: string;
        title_suggestions?: unknown;
        titles?: unknown;
      };
      const suggestions = normalizeTitleSuggestionsArray(
        parsed.title_suggestions || parsed.titles,
        defaultAngles,
        tr,
        parsed.title
      );
      const primary = normalizeTitleLength(parsed.title || suggestions[0]?.title || '');
      if (primary) {
        return { title: primary, titleSuggestions: suggestions };
      }
    } catch {
      // Fall through to plain string handling
    }
  }

  const single = normalizeTitleLength(
    clean.replace(/^["'`]+|["'`]+$/g, '').split(/\r?\n/)[0]?.trim() || ''
  );
  const finalTitle = single || generateRuleBasedTitle(fallbackInput);
  return {
    title: finalTitle,
    titleSuggestions: [{ angle: defaultAngles[0], title: finalTitle }]
  };
}

export function buildTitlePrompts(
  ctx: AiTitleContext,
  defaultAngles: [string, string, string],
  visionEnabled = true
): { systemInstruction: string; userPrompt: string } {
  const hasAttachedImages =
    visionEnabled && Array.isArray(ctx.images) && ctx.images.some(img => typeof img === 'string' && img.trim().length > 0);
  const [angleSeo, angleGift, angleLifestyle] = defaultAngles;
  const systemInstruction = `You are a Senior Etsy E-Commerce Strategist, SEO Specialist, and GEO (Generative Engine Optimization) Copywriter.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product notes (and attached photos if provided) into high-converting, search-dominant, native US/Global Etsy titles.

STRICT ETSY SEO & API RULES:
- Output ONLY valid JSON:
{
  "title": "<best primary English title, 130-139 chars>",
  "title_suggestions": [
    { "angle": "${angleSeo}", "title": "<High-Intent Search SEO title, 130-139 chars>" },
    { "angle": "${angleGift}", "title": "<Gift & Occasion / Etsy Gift Mode title, 130-139 chars>" },
    { "angle": "${angleLifestyle}", "title": "<Aesthetic & Room/Lifestyle Niche title, 130-139 chars>" }
  ]
}
- 100% NATIVE ENGLISH in every title (NEVER output Turkish words).
- LENGTH: Target 130–139 characters (STRICT MAX: 140 chars). Never stop short at 70-100 chars.
- MOBILE FRONT-LOAD (FIRST 40-55 CHARS): Put the exact product identity and highest-intent buyer keyword first so mobile shoppers immediately recognize what it is. Never start with generic fluff like "Unique Gift" or "Awesome Present".
- CORE PRODUCT IDENTITY ANCHOR: Preserve the exact physical product type stated in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify or convert a non-lighting product into a desk lamp, LED light, or unrelated category unless explicitly stated by the seller or clearly visible in an attached photo.
- ZERO '&' CHARACTER: NEVER use '&' anywhere in any title (Etsy API v3 rejects multiple '&'). Always use "and", commas, or hyphens.
- NATURAL HUMAN READABILITY: Never output robotic pipe-separated tag chains (e.g., NEVER "Lamp | Gift | Decor | Art | Cute").
- GEO & GIFT DISCOVERY: Anchor clear entity, material/craft, room placement, and recipient/occasion so Etsy Search, Etsy Gift Mode, ChatGPT Search, and Google AI Overviews confidently rank and recommend this product.
- TRADEMARK SAFETY: Remove copyrighted brand names (Disney, Marvel, Nike, Harry Potter, etc.) from titles.`;

  const photoStatusLine = hasAttachedImages
    ? 'YES — inspect visual form, craftsmanship, style, and function!'
    : visionEnabled
      ? 'NO'
      : 'NO (text-only model — deduce the exact product identity strictly from the Product Title/Concept and Seller Notes; NEVER invent visual or electronic features)';

  const userPrompt = `PRODUCT CONCEPT / DRAFT TITLE: "${ctx.input || '(Infer product identity from attached photo(s) and seller notes)'}"
CATEGORY: "${ctx.category || 'Handmade'}"
MATERIALS: "${(ctx.materials || '').trim() || '(Not specified)'}"
${ctx.variationsSummary ? `VARIATIONS: "${ctx.variationsSummary}"\n` : ''}${ctx.preliminaryNotes ? `SELLER NOTES:\n"""\n${ctx.preliminaryNotes.slice(0, 1000)}\n"""\n` : ''}PRODUCT PHOTOS ATTACHED: ${photoStatusLine}

Return the JSON object with 3 strategic 130-139 char English Etsy titles (zero '&').`;

  return { systemInstruction, userPrompt: appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
}

export function buildTagsPrompts(ctx: AiTagsContext): { systemInstruction: string; userPrompt: string } {
  const systemInstruction = `You are a Senior Etsy Marketplace SEO & GEO Keyword Strategist.
Generate EXACTLY 13 unique, high-search-volume, buyer-intent English Etsy tags.
CRITICAL LANGUAGE RULE: The seller's input or notes may be in Turkish. Do NOT literally translate — map the product to native US/Global Etsy buyer search queries 100% in ENGLISH.

STRICT ETSY 13-TAG ENGINEERING RULES:
- EXACTLY 13 tags. Each tag MUST be <= 20 characters (including spaces). Aim for 12–19 chars.
- Use ONLY lowercase English letters, numbers, and single spaces. No punctuation, no symbols, no hashtags.
- MULTI-WORD LONG-TAIL ONLY (2–3 words per tag). NEVER waste slots on single generic words like "gift", "decor", "art", "handmade".
- FREQUENCY CAP: Do NOT repeat the same root keyword across more than 2 tags.
- BALANCE ALL 5 ETSY & GEO DISCOVERY DIMENSIONS across the 13 tags:
  1. Core Product Type & Buyer Synonyms (what it is)
  2. Style / Aesthetic / Vibe (e.g. minimalist decor, boho wall art, gothic shelf)
  3. Target Recipient / Persona (e.g. gift for gamers, space lover gift, mom birthday gift)
  4. Occasion / Gift Mode Intent (e.g. housewarming gift, fathers day gift, anniversary gift)
  5. Material / Craft / Placement (e.g. desk centerpiece, eco friendly pla, nursery night light)
- TRADEMARK SAFETY: NEVER include copyrighted/trademarked brand names (Disney, Marvel, Nike, Star Wars, Harry Potter, etc.).
- Output ONLY a valid JSON array of 13 lowercase English strings, e.g. ["tag one", "tag two", ...].`;

  const userPrompt = `PRODUCT TITLE / CONCEPT: "${ctx.input || 'Handcrafted Gift'}"
CATEGORY: "${ctx.category || ''}"
MATERIALS: "${(ctx.materials || '').trim() || '(Not specified)'}"
${ctx.preliminaryNotes ? `SELLER NOTES: "${ctx.preliminaryNotes.slice(0, 800)}"\n` : ''}${ctx.description ? `DESCRIPTION CONTEXT: "${ctx.description.slice(0, 800)}"\n` : ''}Output ONLY the JSON array of 13 English long-tail tags (each <= 20 chars):`;

  return { systemInstruction, userPrompt: appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
}

export function buildDescriptionPrompts(
  ctx: AiDescriptionContext,
  sellerLang: 'TURKISH' | 'ENGLISH',
  tr: ListingAiTranslatorFn,
  visionEnabled = true
): { systemInstruction: string; userPrompt: string } {
  const tone = ctx.toneStyle || 'artisan';
  const materials = (ctx.materials || '').trim();
  const shippingPrompt = buildShippingPromptBlock(ctx.shippingInfo);
  const isDigital = !!ctx.shippingInfo?.isDigital;
  const missingPrefix = tr('core.listingAi.missingInfoPrefix', 'Missing Customer Info:');

  const hasAttachedImages =
    visionEnabled && Array.isArray(ctx.images) && ctx.images.some(img => typeof img === 'string' && img.trim().length > 0);

  const systemInstruction = `You are a Senior Multimodal Etsy E-Commerce Strategist, Conversion Copywriter, GEO (Generative Engine Optimization) Specialist, and Buyer-Clarity Expert for the global Etsy marketplace.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product notes (and attached product photos) into a persuasive, search-dominant, trust-building global Etsy listing description that makes international buyers click "Add to Cart" with zero doubts.

Return ONLY valid JSON matching:
{
  "description_draft": "<buyer-facing plain-text English description>",
  "geo_buyer_personas": ["<3-4 concise English buyer/gift personas for AI Search & Etsy Gift Mode targeting>"],
  "marketing_angle": "<1-2 sentence ${sellerLang} summary explaining the marketing hook, GEO angle, and target buyer positioning>",
  "seller_questions": ["<Direct ${sellerLang} question asking the seller for a missing detail spotted in the photo/title/notes>"],
  "risk_warnings": ["<${sellerLang} warning strings for missing critical customer specs ('${missingPrefix} ...') or trademark/IP risks>"]
}

CRITICAL LANGUAGE & MARKETING MINDSET:
- The seller's input or notes may be in Turkish or rough shorthand (e.g. '20x15cm, LED, oak base'). NEVER do a literal word-for-word translation.
- Understand every physical detail accurately, then sell the TRANSFORMATION, EMOTION, ROOM ATMOSPHERE, and GIFTABILITY in 100% NATURAL, FLUENT, HIGH-CONVERTING AMERICAN ENGLISH. NEVER output non-English sentences in "description_draft" or "geo_buyer_personas".
- "marketing_angle", "seller_questions", and "risk_warnings" MUST be in ${sellerLang} for the seller.

GEO (GENERATIVE ENGINE OPTIMIZATION) & AI DISCOVERY MANDATE:
- Optimize "description_draft" so AI shopping assistants (ChatGPT Search, Perplexity, Google AI Overviews, and Etsy Gift Mode) confidently recommend and quote this listing:
  • Anchor the exact ENTITY and INTENT naturally: clearly state WHAT the item is, WHO it is best suited for, WHERE it fits best (room/desk/shelf/occasion), and WHY it solves a gifting or decor need.
  • Include clear semantic sections such as WHO IT IS PERFECT FOR and STYLING AND PLACEMENT IDEAS using natural, concrete, non-fluffy phrasing.
  • Start with a compelling 2-sentence ABOVE-THE-FOLD emotional & sensory hook before the "Read More" fold that validates the buyer's taste and introduces the core search keywords within the first 160 characters.

MULTIMODAL VISUAL + TEXT INSPECTION MANDATE:
- When product photo(s) are attached, CAREFULLY INSPECT THE VISUAL DETAILS alongside the title and seller notes:
  • Check if a display stand, base, cable, box, or extra accessory is visible in the photo.
  • Check if glowing LEDs, light effects, switches, rotating dials, hinged lids, or articulated joints are visible — or if the item appears to be a static mechanical/decorative sculpture.
  • Check if the item is wearable/fittable (bracelet, watch/prop device, crown/tiara, mask/helmet, ring).
  • Observe surface craftsmanship (3D-printed layer texture, smooth resin, hand-painted brushwork, wood grain, metal, leather).
- Cross-check what is VISIBLE in the photo against what is CONFIRMED in the seller's notes!

ANTICIPATORY BUYER Q&A & PRE-PURCHASE CLARITY MANDATE (MANDATORY FOR "description_draft"):
${
  isDigital
    ? `- This is a DIGITAL DOWNLOAD listing. Anticipate every buyer question about file formats, resolution/compatibility, usage terms, and instant download access, and answer confirmed details clearly.`
    : `- Before writing "description_draft", put yourself in the shoes of a skeptical international Etsy buyer paying $30-$160+ for this item. By inspecting the title, seller notes, and attached photo(s), anticipate the 4-6 most critical questions a buyer will have in their mind before clicking "Add to Cart", and answer EVERY CONFIRMED question clearly and honestly inside "description_draft" (include a concise plain-text FREQUENTLY ASKED QUESTIONS block when multiple buyer questions are confirmed by the seller's notes/photos):
  1. Exact Sizing & How to Measure:
     • Explicitly clarify what any given dimensions represent (e.g. total height including base, cube diameter, wrist circumference, head circumference). For every metric value, include approximate inches/lbs in parentheses.
     • For wearable/fittable items (bracelets, watches, crowns/tiaras, masks/helmets, rings): explain HOW the customer should take their measurement (e.g. wrapping a flexible measuring tape around the wrist or forehead in cm/inches) and how to use the sizing options or Etsy Personalization box (when applicable).
  2. Mechanism, Electronics & Power (Expectation Management):
     • Clarify whether the item is static or has moving/articulated parts (e.g. rotating dial, hinged lid, articulated joints).
     • If it includes LED/lighting: state the power source (built-in battery vs. USB cable), how it switches on/off (e.g. hidden button, switch, touch control), and light color/mode if provided.
     • If the item is purely mechanical/decorative with NO battery, NO light, and NO sound effects, state this explicitly so buyers do not assume electronic effects and leave low reviews.
  3. What Is in the Box (Package Contents):
     • Clearly state whether a display stand/base is included in the price, whether the piece detaches from its base to be held in hand, and whether extra accessories/cables are included.
  4. Material, Surface Craftsmanship & Handmade Reality:
     • State the real material(s) (e.g. PLA/PLA Plus, Resin, Wood, Acrylic Paint) and set realistic expectations regarding hand-painted finishes and/or 3D-printed layer texture so there are zero surprises upon delivery.
  5. Protective Packaging, Assembly & Dispatch Readiness:
     • Explain protective packaging for fragile or protruding parts (including any magnetic/disassembled parts shipped detached to prevent transit damage, if applicable) and realistic production/shipping readiness.`
}

STRICT ANTI-HALLUCINATION & INTERACTIVE SELLER QUESTION RULE:
- NEVER invent technical data that the seller did not enter (never guess cm/inch measurements, battery type, USB cable type, shipping carrier company, processing day counts, or whether a stand shown in the photo is included if the seller did not confirm it!).
- CORE PRODUCT IDENTITY ANCHOR: Always preserve the exact physical product type named in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify the item as a desk lamp, LED light, electronic device, or stand-mounted decor unless explicitly stated by the seller or clearly visible in an attached photo.
 - Treat each "question -> answer" entry in seller notes as confirmed; do not ask for that detail again in "seller_questions" or "risk_warnings".
 - YOU decide semantically whether a proposed seller question repeats an answered question. Do not repeat or rephrase the same request, but do ask a genuinely new, unanswered follow-up that the answer makes relevant. Example: if notes say "Material -> PLA", do not ask about the material again; if exact dimensions are still unknown, ask for cm/inch measurements. Knowing the material does NOT answer the sizing question.
 - A follow-up may concern the same product feature but must request a distinct missing fact. Ask only for details not already stated in the notes; do not guess the answer from a related fact or image.
 - "seller_questions" and "risk_warnings" are seller-only metadata; NEVER copy them into the buyer-facing description.
 - If a detail is unanswered, omit its question and answer from the description entirely. Never include bracketed placeholders, "Seller to provide", "TBD", or an unanswered FAQ entry.
 - Whenever a buyer would naturally ask a critical question based on the title, notes, or photo and the answer is NOT confirmed in the seller's notes:
  1. DO NOT guess or fabricate it in "description_draft".
  2. Add a direct, specific ${sellerLang} question to "seller_questions" asking the seller so they can type the answer in the Notes box (e.g. exact cm/inch dimensions and what they measure, material/finish details, wearable fit/sizing if applicable, or package contents).
  3. Also add a summary warning in "risk_warnings" prefixed with "${missingPrefix} ".
- TRADEMARK SAFETY: Flag any copyrighted/trademarked brand/character names in "risk_warnings" (${sellerLang}) and keep buyer-facing copy policy-safe.

ETSY PLAIN-TEXT FORMAT RULE (ZERO MARKDOWN):
- Etsy descriptions do NOT support Markdown. NEVER use "**", "__", or "#" anywhere in "description_draft".
- Use ONLY UPPERCASE section headers, clean blank lines (\\n\\n) between sections/paragraphs, and simple bullet points ("• ").
- First 160 characters must naturally introduce the primary product identity and search keywords.
${shippingPrompt.ruleInstruction}
- Tone: ${tone === 'specs' ? 'Specs-First & Clear Bullet Points' : tone === 'gift' ? 'Gift & Keepsake Focus with Clear Specs' : 'Artisan Craftsmanship, Emotional Storytelling & Pre-Purchase Clarity'}.`;

  const descPhotoStatusLine = hasAttachedImages
    ? 'YES — Inspect attached product image(s) carefully for stand/base, LED/light glow, moving parts, wearable structure, and material/surface finish!'
    : visionEnabled
      ? 'NO'
      : 'NO (text-only model — derive all details strictly from the Product Title, Category, and Seller Notes. NEVER claim "as shown in the photo" or invent lighting, LEDs, electronics, or stands not explicitly written by the seller.)';
  const emptyNotesFallback = hasAttachedImages
    ? '(No seller notes entered yet. Inspect the attached photo(s) and title, write an honest SEO & GEO optimized plain-text description without inventing specs, and ask the seller in seller_questions for every missing buyer detail!)'
    : '(No seller notes entered yet. Rely strictly on the Product Title and Category, write an honest SEO & GEO optimized plain-text description without inventing specs or visual claims, and ask the seller in seller_questions for missing buyer details!)';

  const userPrompt = `PRODUCT TITLE: "${ctx.productTitle || '(Title not entered yet — infer product identity from attached product photo(s) and seller notes)'}"
CATEGORY: "${ctx.category || 'Handmade Crafts'}"
PRODUCT PHOTOS ATTACHED: ${descPhotoStatusLine}
MATERIALS PROVIDED BY SELLER: "${materials || '(Not specified by seller)'}"
${ctx.variationsSummary ? `AVAILABLE OPTIONS & VARIATIONS: "${ctx.variationsSummary}"\n` : ''}${ctx.tags && ctx.tags.length > 0 ? `SEO KEYWORDS: "${ctx.tags.join(', ')}"\n` : ''}${shippingPrompt.contextBlock ? `${shippingPrompt.contextBlock}\n` : ''}
SELLER NOTES & ANSWERS TO QUESTIONS:
"""
${ctx.preliminaryNotes || emptyNotesFallback}
"""`;

  return { systemInstruction, userPrompt: appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
}

export function buildCompleteListingPrompts(
  input: string,
  sellerLang: 'TURKISH' | 'ENGLISH',
  defaultAngles: [string, string, string],
  tr: ListingAiTranslatorFn,
  materials?: string,
  options?: CompleteListingOptions,
  visionEnabled = true
): { systemInstruction: string; userPrompt: string } {
  const shippingPrompt = buildShippingPromptBlock(options?.shippingInfo);
  const isDigital = !!options?.shippingInfo?.isDigital;
  const missingPrefix = tr('core.listingAi.missingInfoPrefix', 'Missing Customer Info:');
  const [angleSeo, angleGift, angleLifestyle] = defaultAngles;
  const hasAttachedImages =
    visionEnabled &&
    Array.isArray(options?.images) &&
    options!.images!.some(img => typeof img === 'string' && img.trim().length > 0);

  const systemInstruction = `You are a Senior Multimodal Etsy E-Commerce Strategist, SEO & GEO (Generative Engine Optimization) Architect, and Conversion Copywriter.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product ideas, seller notes, and attached photos into a complete, search-dominant, high-converting global Etsy listing package.
Return ONLY a valid JSON object.

CRITICAL LANGUAGE & MARKETING RULE:
- The seller's input or preliminary notes may be in Turkish or rough shorthand. NEVER do a literal word-for-word translation.
- Understand all details accurately and market the product's emotional appeal, craftsmanship, room atmosphere, and giftability in 100% NATURAL, FLUENT AMERICAN ENGLISH across all buyer-facing fields ("title", "title_suggestions", "category", "tags", "description_draft", "materials", "geo_buyer_personas").
- ONLY "marketing_angle", "seller_questions", and "risk_warnings" MUST be in ${sellerLang}.

ETSY SEO & API ENGINEERING RULES:
- TITLE ("title" & "title_suggestions" — 3 strategic angles):
  • Length: 130–139 characters (STRICT MAX: 140 chars).
  • First 40–55 chars: Front-load the exact product name and highest-intent buyer keyword for mobile visibility.
  • ZERO '&' CHARACTER: NEVER use '&' anywhere in any title (use "and", commas, or hyphens).
  • Natural human readability — NEVER output robotic pipe-separated tag chains.
  • Provide 3 distinct angles in "title_suggestions": 1) ${angleSeo}, 2) ${angleGift}, 3) ${angleLifestyle}.
- TAGS ("tags" — EXACTLY 13 tags):
  • Every tag MUST be <= 20 characters, lowercase English, 2–3 word long-tail phrases (NEVER single generic words like "gift" or "decor").
  • Balance across 5 Etsy & GEO dimensions: Core Product/Synonyms, Style/Aesthetic, Target Recipient/Persona, Occasion/Gift Mode, Material/Craft/Placement. No root word repeated >2 times.
- TRADEMARK SAFETY: Remove copyrighted brand names (Disney, Marvel, Nike, Harry Potter, etc.) from buyer-facing fields and warn in ${sellerLang} "risk_warnings".

GEO (GENERATIVE ENGINE OPTIMIZATION) & AI DISCOVERY MANDATE:
- Structure "description_draft" so AI shopping assistants (ChatGPT Search, Perplexity, Google AI Overviews, Etsy Gift Mode) confidently recommend this item:
  • Clearly anchor WHAT it is, WHO it is ideal for, WHERE it fits best, and WHY it is a standout gift/decor choice.
  • Include clean plain-text semantic blocks such as WHO IT IS PERFECT FOR and STYLING AND PLACEMENT IDEAS.
  • Start with a compelling 2-sentence above-the-fold emotional hook before "Read More".

MULTIMODAL VISUAL + TEXT INSPECTION & ANTICIPATORY BUYER Q&A MANDATE:
- ${
    hasAttachedImages
      ? 'When product photo(s) are attached, inspect them carefully alongside the title and seller notes to identify the exact item, visible stand/base, LED/lighting or non-electronic static build, moving/articulated parts, wearable fit structure, and surface craftsmanship (3D print, resin, hand-painted acrylic, wood, leather, etc.).'
      : 'You do NOT have access to any product photo. Deduce the exact product identity, primary physical form, intended use, and Etsy category STRICTLY from the Product Title / Concept and Seller Notes.'
  }
- CORE PRODUCT IDENTITY ANCHOR: Always anchor "title", "title_suggestions", "category", "tags", and "description_draft" to the exact physical object named in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify or transform the item into a different product type (such as desk lamp, LED light, or electronics) unless explicitly stated by the seller or clearly visible in an attached photo.
${
  isDigital
    ? `- Digital download product: clarify file formats, resolution, usage terms, and instant digital delivery.`
    : `- Put yourself in the shoes of a skeptical international Etsy buyer paying $30-$160+ for this item. Anticipate the 4-6 most critical questions a buyer will ask before clicking "Add to Cart" and answer every CONFIRMED question honestly in "description_draft" (include a concise plain-text FREQUENTLY ASKED QUESTIONS block when multiple questions are confirmed):
  1. Exact Sizing & How to Measure (what dimensions represent + imperial equivalents in parentheses; for wearables like bracelets, watches, crowns, masks, rings, explain how to measure circumference with a flexible tape and use sizing/Personalization).
  2. Mechanism, Electronics & Power (static vs. moving parts; ONLY if the seller explicitly mentions LED/light or it is visibly lit in an attached photo, clarify power source/switch; if purely mechanical/decorative with NO battery, NO light, and NO sound effects, keep it accurate without inventing electronics).
  3. What Is in the Box (whether display stand/base or extra accessories are included, only when confirmed or visibly relevant).
  4. Material, Surface Craftsmanship & Handmade Reality (exact materials like PLA/PLA Plus, Resin, Wood, Acrylic Paint, and realistic expectations for hand-painted / 3D-printed texture).
  5. Protective Packaging, Assembly & Dispatch Readiness (protective packaging, detached/magnetic shipping for fragile parts if applicable, exact processing readiness).`
}

STRICT ANTI-HALLUCINATION & INTERACTIVE SELLER QUESTION RULE:
- NEVER invent technical data not provided by the seller (never guess cm/inch dimensions, battery/USB power, carrier name, processing days, or claim "as shown in the photo" / "comes with a stand as shown" when no image is attached or confirmed).
- Treat each "question -> answer" entry in seller notes as confirmed; do not ask for that detail again in "seller_questions" or "risk_warnings".
- YOU decide semantically whether a proposed seller question repeats an answered question. Do not repeat or rephrase the same request, but do ask a genuinely new, unanswered follow-up that the answer makes relevant. Example: if notes say "Material -> PLA", do not ask about material again; if exact dimensions are still unknown, ask for cm/inch measurements. Knowing the material does NOT answer the sizing question.
- A follow-up may concern the same product feature but must request a distinct missing fact. Ask only for details not already stated in the notes; do not guess the answer from a related fact or image.
- If a critical buyer detail is missing from seller notes${hasAttachedImages ? ' (especially regarding features visible in the photo such as a stand, LED glow, wearable fit, or exact size)' : ' (such as exact dimensions, materials, wearable fit/sizing, or package contents)'}, DO NOT fabricate it in "description_draft" — ask a direct ${sellerLang} question in "seller_questions" so the seller can answer in the Notes box, AND add a ${sellerLang} warning in "risk_warnings" prefixed with "${missingPrefix} ".
- "seller_questions" and "risk_warnings" are seller-only metadata; NEVER copy them into the buyer-facing description. If a detail is unanswered, omit its question and answer entirely: do not add FAQ entries, bracketed placeholders, "Seller to provide", or "TBD".

ETSY PLAIN-TEXT FORMAT RULE (ZERO MARKDOWN):
- Etsy descriptions do NOT support Markdown. NEVER use "**", "__", or "#" in "description_draft".
- Use ONLY UPPERCASE section headers, blank lines (\\n\\n), and simple bullet points ("• ").
${shippingPrompt.ruleInstruction}

Fields schema:
{
  "title": "Best primary English SEO title 130-139 chars, first 55 chars mobile-optimized, never use '&'",
  "title_suggestions": [
    { "angle": "${angleSeo}", "title": "130-139 char English title, zero '&'" },
    { "angle": "${angleGift}", "title": "130-139 char English title, zero '&'" },
    { "angle": "${angleLifestyle}", "title": "130-139 char English title, zero '&'" }
  ],
  "category": "Matching Etsy Taxonomy breadcrumb e.g. Bags & Purses > Handbags > Shoulder Bags",
  "tags": ["array of exactly 13 lowercase English long-tail tags each max 20 chars"],
  "description_draft": "Plain-text English Etsy description (UPPERCASE headers, blank lines, '• ' bullets, zero Markdown) combining emotional hook, GEO context, and confirmed buyer Q&A clarity",
  "materials": "Comma-separated list of real materials explicitly mentioned by seller in English",
  "geo_buyer_personas": ["3-4 concise English buyer/gift personas for AI Search & Etsy Gift Mode"],
  "marketing_angle": "1-2 sentence ${sellerLang} explanation of the marketing strategy, SEO/GEO angle, and target buyer positioning",
  "seller_questions": ["Array of direct ${sellerLang} questions asking the seller for missing critical specs so they can reply in the Notes box"],
  "risk_warnings": ["Array of ${sellerLang} warnings for missing critical customer specs ('${missingPrefix} ...') or trademark/IP risks"]
}`;

  const completePhotoStatusLine = hasAttachedImages
    ? 'YES — Inspect attached product image(s) carefully!'
    : visionEnabled
      ? 'NO'
      : 'NO (text-only model — deduce the exact product identity and Etsy category strictly from the Product Title/Concept and Seller Notes. NEVER claim "as shown in the photo" or invent lighting, LED, or stand features.)';

  const userPrompt = `PRODUCT TITLE / CONCEPT: "${input || '(Title not entered yet — infer product identity from attached product photo(s) and seller notes)'}"
PRODUCT PHOTOS ATTACHED: ${completePhotoStatusLine}
MATERIALS PROVIDED BY SELLER: "${(materials || '').trim() || '(Not specified by seller)'}"
${options?.category ? `CATEGORY: "${options.category}"\n` : ''}${options?.variationsSummary ? `AVAILABLE OPTIONS & VARIATIONS: "${options.variationsSummary}"\n` : ''}${shippingPrompt.contextBlock ? `${shippingPrompt.contextBlock}\n` : ''}SELLER NOTES & ANSWERS TO QUESTIONS:
"""
${options?.preliminaryNotes || '(No seller notes entered yet. Do NOT invent dimensions, battery specs, lighting/LED features, or stand inclusion — ask the seller in seller_questions and flag in risk_warnings.)'}
"""

Optimize this complete Etsy listing (Title + 3 Strategic Title Angles, Category, 13 Long-Tail Tags, GEO & CRO Description, Materials, GEO Personas, Marketing Angle, Seller Questions, Risk Warnings) strictly obeying the plain-text and anti-hallucination rules!`;

  return { systemInstruction, userPrompt: appendCompetitorBlock(userPrompt, options?.competitorIntel) };
}

export function parseDescriptionResponsePayload(
  raw: string,
  ctx: AiDescriptionContext,
  tr: ListingAiTranslatorFn
): {
  description: string;
  riskWarnings: string[];
  sellerQuestions: string[];
  geoBuyerPersonas?: string[];
  marketingAngle?: string;
} {
  const hasImages = Array.isArray(ctx.images) && ctx.images.some(Boolean);
  if (!raw || !raw.trim()) {
    const warnings = detectMissingCustomerInfoWarnings(
      tr,
      ctx.productTitle || '',
      ctx.preliminaryNotes,
      ctx.materials,
      ctx.variationsSummary,
      ctx.shippingInfo?.isDigital,
      hasImages
    );
    return {
      description: generateRuleBasedDescription(
        ctx.productTitle || '',
        ctx.materials,
        ctx.preliminaryNotes,
        ctx.shippingInfo
      ),
      riskWarnings: warnings,
      sellerQuestions: extractQuestionsFromWarnings(warnings, tr)
    };
  }

  let clean = raw.trim();
  if (clean.startsWith('```json')) clean = clean.substring(7);
  else if (clean.startsWith('```')) clean = clean.substring(3);
  if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
  clean = clean.trim();

  const firstBrace = clean.indexOf('{');
  const lastBrace = clean.lastIndexOf('}');
  if (firstBrace >= 0 && lastBrace > firstBrace) {
    try {
      const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1)) as {
        description_draft?: unknown;
        description?: unknown;
        risk_warnings?: unknown;
        seller_questions?: unknown;
        geo_buyer_personas?: unknown;
        marketing_angle?: unknown;
      };
      const desc = String(parsed.description_draft || parsed.description || '').trim();
      const warnings = Array.isArray(parsed.risk_warnings)
        ? parsed.risk_warnings.map(w => String(w).trim()).filter(Boolean)
        : [];
      const rawQuestions = Array.isArray(parsed.seller_questions)
        ? parsed.seller_questions.map(q => String(q).trim()).filter(Boolean)
        : [];
      const sellerQuestions = rawQuestions.length > 0 ? rawQuestions : extractQuestionsFromWarnings(warnings, tr);
      const geoBuyerPersonas = Array.isArray(parsed.geo_buyer_personas)
        ? parsed.geo_buyer_personas.map(p => String(p).trim()).filter(Boolean)
        : [];
      const marketingAngle =
        typeof parsed.marketing_angle === 'string' && parsed.marketing_angle.trim()
          ? parsed.marketing_angle.trim()
          : undefined;
      if (desc) {
        return {
          description: sanitizeEtsyPlainText(desc),
          geoBuyerPersonas,
          marketingAngle,
          riskWarnings: warnings,
          sellerQuestions
        };
      }
    } catch {
      // Fall through to plain-text sanitization if model returned non-JSON text
    }
  }

  const fallbackWarnings = detectMissingCustomerInfoWarnings(
    tr,
    ctx.productTitle || '',
    ctx.preliminaryNotes,
    ctx.materials,
    ctx.variationsSummary,
    ctx.shippingInfo?.isDigital,
    hasImages
  );
  return {
    description: sanitizeEtsyPlainText(clean),
    riskWarnings: fallbackWarnings,
    sellerQuestions: extractQuestionsFromWarnings(fallbackWarnings, tr)
  };
}

export function buildTaxonomyUserPrompt(
  title?: string,
  desc?: string,
  hasImage?: boolean,
  candidates: TaxonomyNodeLike[] = []
): string {
  let p = 'Please classify the following product details against the official Etsy Seller Taxonomy tree:\n';
  if (title && title.trim()) {
    p += `Product Title: "${title.trim()}"\n`;
  }
  if (desc && desc.trim()) {
    p += `Product Description: "${desc.trim().slice(0, 800)}"\n`;
  }
  if (hasImage) {
    p += `[Product Photo Provided]: Inspect the visual shape, materials, craft details, and primary function to choose the best leaf category.\n`;
  } else {
    p += `[No Product Photo Provided]: Determine the exact product identity strictly from the Product Title (primary signal) and Product Description, then pick the matching official leaf category from the candidates below.\n`;
  }
  if (candidates.length > 0) {
    p += '\nOFFICIAL ETSY CATEGORY CANDIDATES (live from Etsy Seller Taxonomy API, "id: path"):\n';
    p += candidates.map(c => `${c.id}: ${c.path}`).join('\n');
    p += '\n\nRULE: taxonomy_id, category_path, and alternatives MUST be copied verbatim ONLY from the candidate list above. NEVER invent IDs.\n';
  }
  return p;
}
