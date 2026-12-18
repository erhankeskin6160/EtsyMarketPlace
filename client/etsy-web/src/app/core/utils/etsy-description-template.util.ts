export function formatEtsyDescriptionForReadability(description: string): string {
  if (!description?.trim()) return '';

  const lines = description
    .replace(/\r\n?/g, '\n')
    .split('\n')
    .map(line => line.replace(/[\t ]+/g, ' ').trim());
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
  return /^(?:[-*]\s+|•\s*|[✔✅☑️]\s*|\d+[.)]\s+)/u.test(line);
}

function isHeading(line: string): boolean {
  return /^(?:#{1,6}\s|━{3,}|[✨🌟📏📦📥💬]\s)/u.test(line) || line.endsWith(':');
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
    while (/[\"'”’)}\]]/.test(text[end] || '')) end++;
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
