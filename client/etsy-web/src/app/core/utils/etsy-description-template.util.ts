export function formatEtsyDescriptionForReadability(description: string): string {
  if (!description?.trim()) return '';

  const lines = description
    .replace(/\r\n?/g, '\n')
    .split('\n')
    .map(line => line.replace(/[\t ]+/g, ' ').trim())
    .flatMap(expandInlineBullets);
  const blocks: string[] = [];
  let proseLines: string[] = [];
  let listLines: string[] = [];

  const flushProse = (): void => {
    if (proseLines.length === 0) return;
    blocks.push(...groupSentences(proseLines.join(' ')));
    proseLines = [];
  };

  const flushList = (): void => {
    if (listLines.length === 0) return;
    blocks.push(listLines.join('\n'));
    listLines = [];
  };

  for (const line of lines) {
    if (!line) {
      flushProse();
      flushList();
    } else if (isListItem(line)) {
      flushProse();
      listLines.push(line);
    } else if (isHeading(line)) {
      flushProse();
      flushList();
      blocks.push(line);
    } else {
      flushList();
      proseLines.push(line);
    }
  }

  flushProse();
  flushList();
  return blocks.join('\n\n');
}

function isListItem(line: string): boolean {
  return /^(?:[-*]\s+|•\s*|(?:✔|✅|☑️)\s*|\d+[.)]\s+)/u.test(line);
}

function isHeading(line: string): boolean {
  return /^(?:#{1,6}\s|━{3,}|[✨🌟📏📦📥💬]\s)/u.test(line) || line.endsWith(':') || isAllCapsHeading(line);
}

function isAllCapsHeading(line: string): boolean {
  const letters = line.match(/\p{L}/gu) ?? [];
  return letters.length >= 4 && line.length <= 60 && !/\p{Ll}/u.test(line) && !isListItem(line);
}

const BULLET_CHARS = /[•▪●◦‣]/u;
const BULLET_SPLIT = /\s*[•▪●◦‣]\s*/u;

/**
 * Etsy descriptions are often pasted as one long line such as
 * "… WHO IT IS PERFECT FOR • item one • item two STYLING IDEAS • item …".
 * This puts every inline bullet and every inline ALL-CAPS section title on its own line.
 * No word is added, removed or reworded; only line breaks and the bullet prefix are introduced.
 */
function expandInlineBullets(line: string): string[] {
  if (!BULLET_CHARS.test(line)) return [line];

  const segments = line.split(BULLET_SPLIT);
  const isSingleLeadingBullet = segments.length === 2 && segments[0] === '';
  if (isSingleLeadingBullet) return [line];

  const result: string[] = [];
  segments.forEach((segment, index) => {
    const text = segment.trim();
    if (!text) return;

    const isLast = index === segments.length - 1;
    const { body, heading } = isLast ? { body: text, heading: null } : splitTrailingHeading(text);

    if (body) result.push(index === 0 ? body : `• ${body}`);
    if (heading) result.push(heading);
  });
  return result;
}

function splitTrailingHeading(text: string): { body: string; heading: string | null } {
  const tokens = text.split(/\s+/);
  let start = tokens.length;
  while (start > 0 && isCapsToken(tokens[start - 1])) start--;

  const run = tokens.slice(start);
  if (run.length === 0) return { body: text, heading: null };

  const letters = (run.join('').match(/\p{L}/gu) ?? []).length;
  const atStart = start === 0;
  const afterSentenceEnd = start > 0 && /[.!?:;]["'”’)\]]*$/u.test(tokens[start - 1]);

  const isHeading = run.length >= 2
    ? letters >= 10 || ((atStart || afterSentenceEnd) && letters >= 8)
    : letters >= 7 && !/[.:!?,;]/.test(run[0]);

  return isHeading
    ? { body: tokens.slice(0, start).join(' '), heading: run.join(' ') }
    : { body: text, heading: null };
}

function isCapsToken(token: string): boolean {
  return !/\p{Ll}/u.test(token) && /[\p{Lu}&]/u.test(token);
}

function groupSentences(text: string): string[] {
  const sentences: string[] = [];
  let start = 0;

  for (let index = 0; index < text.length; index++) {
    const punctuation = text[index];
    if (!'.!?'.includes(punctuation)) continue;
    if (punctuation === '.' && /\d/.test(text[index - 1] || '') && /\d/.test(text[index + 1] || '')) continue;
    if (/[.!?]/.test(text[index + 1] || '')) continue;

    let end = index + 1;
    while (/["'”’)}\]]/.test(text[end] || '')) end++;
    if (end < text.length && !/\s/.test(text[end])) continue;

    const candidate = text.slice(start, end).trim();
    if (/(?:^|\s)(?:Mr|Mrs|Ms|Dr|Prof|St|Jr|Sr|vs|etc|e\.g|i\.e|U\.S)\.$/i.test(candidate)) continue;
    if (candidate) sentences.push(candidate);

    while (end < text.length && /\s/.test(text[end])) end++;
    start = end;
    index = end - 1;
  }

  const remainder = text.slice(start).trim();
  if (remainder) sentences.push(remainder);
  if (sentences.length < 2) return [text];

  const sentencesPerParagraph = sentences.length === 2 ? 1 : 2;
  const paragraphs: string[] = [];
  for (let index = 0; index < sentences.length; index += sentencesPerParagraph) {
    paragraphs.push(sentences.slice(index, index + sentencesPerParagraph).join(' '));
  }
  return paragraphs;
}
