import {
  buildShippingPromptBlock,
  detectMissingCustomerInfoWarnings,
  normalizeTagsList,
  normalizeTitleLength,
  removeUnansweredSellerFaq,
  sanitizeEtsyPlainText
} from './listing-ai-rules-and-offline.helper';
import {
  parseDescriptionResponsePayload,
  parseTagsJsonResponse,
  parseTitleSuggestionsPayload
} from './listing-ai-prompts.helper';

const identityTr = (_key: string, fallback: string) => fallback;

describe('listing-ai pure helpers (Phase 4 Step 3)', () => {
  it('normalizes title length under 140 chars and replaces ampersands', () => {
    const raw =
      'Handmade Crystal Dragon & Fantasy Desk Figurine, Articulated 3D Printed Collectible Sculpture & Room Decor, Unique Birthday Gift for Gamers and Collectors';
    const result = normalizeTitleLength(raw);
    expect(result.length).toBeLessThanOrEqual(140);
    expect(result).not.toContain('&');
    expect(result).toContain('and');
  });

  it('normalizes tags to exactly 13 lowercase unique tags <= 20 chars', () => {
    const tags = normalizeTagsList(['Crystal Dragon!', 'crystal dragon', 'Too Long Tag Exceeding Twenty Chars', 'desk pet'], '3d dragon');
    expect(tags.length).toBe(13);
    expect(new Set(tags).size).toBe(13);
    expect(tags.every(t => t.length <= 20 && t === t.toLowerCase())).toBeTrue();
  });

  it('sanitizes markdown headings, bold markers, and bullet prefixes for Etsy plain text', () => {
    const raw = '## Product Details\n**Handcrafted** with care\n- Made from PLA\n* Safe packaging';
    const clean = sanitizeEtsyPlainText(raw);
    expect(clean).toContain('PRODUCT DETAILS');
    expect(clean).toContain('Handcrafted with care');
    expect(clean).toContain('• Made from PLA');
    expect(clean).toContain('• Safe packaging');
    expect(clean).not.toContain('##');
    expect(clean).not.toContain('**');
  });

  it('strips unanswered seller FAQ placeholders while keeping confirmed Q&A', () => {
    const text =
      'Q: What material is it?\nA: Eco-friendly PLA.\n\nQ: What are the dimensions?\nA: [Seller to provide exact cm]';
    const cleaned = removeUnansweredSellerFaq(text);
    expect(cleaned).toContain('Eco-friendly PLA.');
    expect(cleaned).not.toContain('Seller to provide');
  });

  it('builds digital shipping prompt block without physical transit rules', () => {
    const block = buildShippingPromptBlock({ isDigital: true });
    expect(block.ruleInstruction).toContain('DIGITAL DOWNLOAD');
    expect(block.contextBlock).toContain('Instant Digital Delivery');
  });

  it('detects missing dimensions and package info for physical items', () => {
    const warnings = detectMissingCustomerInfoWarnings(identityTr, 'Handmade Dragon Figurine', '', 'PLA', '', false, false);
    expect(warnings.some(w => w.includes('dimensions'))).toBeTrue();
    expect(warnings.some(w => w.includes('package'))).toBeTrue();
  });

  it('parses fenced JSON title suggestions and tag arrays cleanly', () => {
    const rawTitle = '```json\n{"title":"Handcrafted Wooden Desk Lamp & Decor","title_suggestions":[{"angle":"SEO","title":"Handcrafted Wooden Desk Lamp & Decor"}]}\n```';
    const parsedTitle = parseTitleSuggestionsPayload(rawTitle, 'lamp', ['SEO', 'Gift', 'Style'], identityTr);
    expect(parsedTitle.title).toBe('Handcrafted Wooden Desk Lamp and Decor');
    expect(parsedTitle.titleSuggestions.length).toBe(1);

    const parsedTags = parseTagsJsonResponse('```json\n["wooden lamp", "desk light"]\n```', 'lamp');
    expect(parsedTags).toEqual(['wooden lamp', 'desk light']);
  });

  it('parses JSON description response payload and sanitizes plain text', () => {
    const raw = '{"description_draft":"## Features\\n**Solid Wood**","risk_warnings":["Missing Customer Info: Exact height?"],"seller_questions":[]}';
    const parsed = parseDescriptionResponsePayload(raw, { productTitle: 'Wood Lamp' }, identityTr);
    expect(parsed.description).toContain('FEATURES');
    expect(parsed.description).toContain('Solid Wood');
    expect(parsed.sellerQuestions.length).toBe(1);
  });
});
