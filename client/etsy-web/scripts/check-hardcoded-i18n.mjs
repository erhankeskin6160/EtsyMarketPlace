import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const GUARDED_FILES = [
  'src/app/features/listings/fast-creator.component.html',
  'src/app/features/listings/fast-creator.component.ts',
  'src/app/features/listings/components/fast-creator-net-profit-card.component.html',
  'src/app/features/listings/components/fast-creator-scorecard-panel.component.html',
  'src/app/features/listings/components/fast-creator-publish-modals.component.html',
  'src/app/features/listings/components/fast-creator-logistics-modals.component.html',
  'src/app/features/listings/components/fast-creator-shipping-drawer.component.html',
  'src/app/features/listings/components/competitor-ai-matrix.component.ts',
  'src/app/features/listings/components/listing-video-uploader.component.ts',
  'src/app/core/utils/listing-video-media.util.ts',
  'src/app/core/utils/pre-publish-conversion-scorer.util.ts',
  'src/app/core/services/etsy-listing-ai.service.ts',
  'src/app/core/services/competitor-seo-intelligence.service.ts'
];

const TURKISH_DIACRITIC_REGEX = /[ğüşıöçĞÜŞİÖÇ]/;
const TURKISH_UI_WORD_REGEX =
  /\b(Yayın|Başlık|Açıklama|Etiket|Ücretsiz|Kargo|Medyan|Fiyat|Satış|Ciro|Favori|Rakip|Sabitle|Hariç|Zorunlu|Kişiselleştirme|Özellik|Denetim|Eksik|Uyarı|Rapor|Görsel|Tamamlandı|Aktif|Pasif|Kapat|Ekle)\b/;

function maskPreservingNewlines(text, pattern) {
  return text.replace(pattern, match =>
    match
      .split('\n')
      .map(() => '')
      .join('\n')
  );
}

function stripAllowlistsAndComments(raw, isHtml) {
  let clean = raw.replace(/\r\n/g, '\n');

  // 1. Remove explicit i18n allowlist blocks (for intentional TR->EN input mappers, API constants, etc.)
  clean = maskPreservingNewlines(
    clean,
    /(?:\/\/|<!--)\s*i18n-allow-tr-start[\s\S]*?(?:\/\/|<!--)\s*i18n-allow-tr-end[^\n]*/g
  );

  // 2. Remove HTML comments (also applies to inline component templates inside .ts)
  clean = maskPreservingNewlines(clean, /<!--[\s\S]*?-->/g);

  if (!isHtml) {
    // 3. Remove JS/TS block comments
    clean = maskPreservingNewlines(clean, /\/\*[\s\S]*?\*\//g);
  }

  return clean
    .split('\n')
    .map(line => {
      if (isHtml) return line;
      // Strip leading or whitespace-preceded single-line JS comments without touching https:// URLs
      return line.replace(/(^|\s)\/\/.*$/, '');
    });
}

let violations = 0;

for (const relPath of GUARDED_FILES) {
  const fullPath = join(process.cwd(), relPath);
  const raw = readFileSync(fullPath, 'utf8');
  const lines = stripAllowlistsAndComments(raw, relPath.endsWith('.html'));

  lines.forEach((line, index) => {
    if (!line.trim()) return;
    if (TURKISH_DIACRITIC_REGEX.test(line) || TURKISH_UI_WORD_REGEX.test(line)) {
      console.error(`[FAIL] Hardcoded Turkish string detected in ${relPath}:${index + 1}: ${line.trim().slice(0, 140)}`);
      violations++;
    }
  });
}

if (violations > 0) {
  console.error(`\n❌ Hardcoded Turkish guard failed with ${violations} violation(s). Move UI strings to i18n JSON or wrap intentional TR->EN mappers with i18n-allow-tr-start/end.`);
  process.exit(1);
}

console.log(`✅ Hardcoded Turkish guard passed (${GUARDED_FILES.length} guarded files verified, 0 violations).`);
