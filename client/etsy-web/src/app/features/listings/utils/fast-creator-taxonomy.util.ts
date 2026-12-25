import { EtsyTaxonomyItemDto } from '../../../core/services/etsy-api.service';

export interface TaxonomyDepartmentSummary {
  name: string;
  count: number;
  icon: string;
}

// i18n-allow-tr-start
export const TR_TO_EN_TAXONOMY_MAP: Record<string, string[]> = {
  'lamba': ['lamp', 'lighting', 'lights'],
  'ışık': ['light', 'lighting'],
  'abajur': ['lamp', 'lighting'],
  'gece lambası': ['night lights', 'lighting'],
  'ejderha': ['dragon', 'monsters & fantasy', 'fantasy', 'figurines', 'sculpture'],
  'figür': ['figurines', 'sculpture', 'collectibles'],
  'biblo': ['figurines', 'knick knacks', 'sculpture'],
  'heykel': ['sculpture', 'statues', 'figurines', 'art objects'],
  'yüzük': ['rings', 'solitaire rings', 'band rings'],
  'kolye': ['necklaces', 'pendants', 'pendant necklaces'],
  'küpe': ['earrings', 'drop & dangle earrings', 'stud earrings'],
  'bileklik': ['bracelets', 'charm bracelets'],
  'takı': ['jewelry'],
  'çanta': ['bags & purses', 'handbags', 'shoulder bags', 'tote bags', 'crossbody bags', 'backpacks'],
  'omuz çantası': ['shoulder bags'],
  'sırt çantası': ['backpacks'],
  'el çantası': ['top handle bags', 'clutches & evening bags'],
  'bez çanta': ['tote bags'],
  'cüzdan': ['wallets', 'money clips', 'wallets & money clips'],
  'tişört': ['t-shirts', 'tops & tees'],
  'gömlek': ['dress shirts', 'button downs', 'oxfords'],
  'elbise': ['dresses'],
  'sweatshirt': ['sweatshirts', 'hoodies & sweatshirts'],
  'kapüşonlu': ['hoodies', 'hoodies & sweatshirts'],
  'şapka': ['hats & caps', 'hats & head coverings'],
  'bere': ['beanies', 'hats & caps'],
  'ayakkabı': ['shoes', 'boots', 'sneakers'],
  'terlik': ['slippers'],
  'kupa': ['mugs', 'drinkware'],
  'bardak': ['drinkware', 'tumblers', 'glassware'],
  'mum': ['candles', 'candleholders'],
  'mumluk': ['candleholders'],
  'vazo': ['vases', 'vessels'],
  'saksı': ['planters & pots', 'planters'],
  'yastık': ['pillows', 'cushions'],
  'kırlent': ['pillow covers', 'pillows'],
  'tablo': ['paintings', 'prints', 'canvas'],
  'resim': ['paintings', 'prints', 'drawing & illustration'],
  'duvar': ['wall decor', 'wall hangings'],
  'poster': ['posters', 'music & movie posters', 'prints'],
  'anahtarlık': ['keychains', 'keychains & lanyards'],
  'oyuncak': ['toys', 'games', 'puzzles'],
  'bebek': ['dolls', 'baby'],
  'çocuk': ['kids', 'child'],
  'evcil': ['pet supplies', 'pet'],
  'köpek': ['dog', 'pet supplies'],
  'kedi': ['cat', 'pet supplies'],
  'düğün': ['weddings', 'bridal'],
  'kırtasiye': ['paper & party supplies', 'stationery'],
  'defter': ['journals & notebooks', 'blank books'],
  'kart': ['greeting cards', 'invitations'],
  'dijital': ['digital', 'digital prints', 'craft machine files'],
  '3d': ['3d printer files', 'figurines', 'sculpture', 'monsters & fantasy'],
  'stl': ['3d printer files', 'digital'],
  'maske': ['masks', 'costume masks', 'face masks', 'masquerade masks', 'costumes'],
  'yüz maskesi': ['face masks', 'costume masks', 'masks'],
  'cosplay': ['costumes', 'costume accessories', 'costume masks', 'props'],
  'kostüm': ['costumes', 'costume accessories', 'costume masks'],
  'kask': ['helmets', 'costume hats & headpieces', 'costumes'],
  'büst': ['busts', 'sculpture', 'figurines', 'statues'],
  'stand': ['stands', 'holders', 'display stands', 'organizers'],
  'tutucu': ['holders', 'stands', 'organizers'],
  'saat': ['clocks', 'watches', 'wall clocks'],
  'kutu': ['boxes', 'storage', 'jewelry boxes', 'gift boxes'],
  'raf': ['shelves', 'wall shelves', 'storage']
};
// i18n-allow-tr-end

export const DEPT_ICONS: Record<string, string> = {
  'Home & Living': '🏠',
  'Craft Supplies & Tools': '🎨',
  'Clothing': '👕',
  'Toys & Games': '🧸',
  'Bath & Beauty': '🧼',
  'Shoes': '👟',
  'Paper & Party Supplies': '🎉',
  'Weddings': '💍',
  'Electronics & Accessories': '🔌',
  'Books, Movies & Music': '📚',
  'Accessories': '🧢',
  'Art & Collectibles': '🖼️',
  'Jewelry': '💎',
  'Pet Supplies': '🐾',
  'Bags & Purses': '👜'
};

export function getDepartmentIcon(deptName: string): string {
  return DEPT_ICONS[deptName] || '📁';
}

export function extractTaxonomyDepartments(categories: readonly EtsyTaxonomyItemDto[]): TaxonomyDepartmentSummary[] {
  const counts = new Map<string, number>();
  for (const cat of categories) {
    const dept = cat.path.split(' > ')[0]?.trim();
    if (dept) {
      counts.set(dept, (counts.get(dept) || 0) + 1);
    }
  }
  return Array.from(counts.entries())
    .map(([name, count]) => ({
      name,
      count,
      icon: getDepartmentIcon(name)
    }))
    .sort((a, b) => b.count - a.count);
}

export function expandTaxonomySearchTerms(
  rawQ: string,
  taxonomyMap: Record<string, string[]> = TR_TO_EN_TAXONOMY_MAP
): string[] {
  if (!rawQ) return [];
  const lower = rawQ.toLowerCase().trim();
  if (!lower) return [];

  const terms = new Set<string>();
  terms.add(lower);

  if (taxonomyMap[lower]) {
    taxonomyMap[lower].forEach(t => terms.add(t.toLowerCase()));
  }

  const words = lower.split(/\s+/);
  for (const word of words) {
    if (word.length >= 2) {
      terms.add(word);
      if (taxonomyMap[word]) {
        taxonomyMap[word].forEach(t => terms.add(t.toLowerCase()));
      }
    }
  }

  return Array.from(terms);
}
