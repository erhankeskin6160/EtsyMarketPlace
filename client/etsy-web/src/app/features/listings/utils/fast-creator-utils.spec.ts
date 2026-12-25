import {
  expandTaxonomySearchTerms,
  extractTaxonomyDepartments,
  getDepartmentIcon,
  TR_TO_EN_TAXONOMY_MAP
} from './fast-creator-taxonomy.util';
import {
  computeMaxVariationPrice,
  computeMinVariationPrice,
  computeTotalVariationStock,
  parseVariationOptionGroup
} from './fast-creator-variations.util';

describe('fast-creator-taxonomy.util', () => {
  it('expands Turkish search terms into English taxonomy keywords', () => {
    const terms = expandTaxonomySearchTerms('gece lambası ejderha');
    expect(terms).toContain('gece lambası ejderha');
    expect(terms).toContain('dragon');
    expect(terms).toContain('figurines');
  });

  it('returns empty array for empty or whitespace queries', () => {
    expect(expandTaxonomySearchTerms('')).toEqual([]);
    expect(expandTaxonomySearchTerms('   ')).toEqual([]);
  });

  it('extracts departments sorted descending by count with icons', () => {
    const categories = [
      { id: 1, name: 'Rings', path: 'Jewelry > Rings' },
      { id: 2, name: 'Mugs', path: 'Home & Living > Kitchen > Mugs' },
      { id: 3, name: 'Vases', path: 'Home & Living > Decor > Vases' },
      { id: 4, name: 'Other', path: 'Custom Dept > Sub' }
    ];

    const depts = extractTaxonomyDepartments(categories);
    expect(depts.length).toBe(3);
    expect(depts[0]).toEqual({ name: 'Home & Living', count: 2, icon: '🏠' });
    expect(depts.find(d => d.name === 'Jewelry')?.icon).toBe('💎');
    expect(depts.find(d => d.name === 'Custom Dept')?.icon).toBe('📁');
    expect(getDepartmentIcon('Unknown')).toBe('📁');
    expect(TR_TO_EN_TAXONOMY_MAP['lamba']).toContain('lamp');
  });
});

describe('fast-creator-variations.util', () => {
  it('parses and deduplicates variation options case-insensitively while reading inline prices', () => {
    const parsed = parseVariationOptionGroup('Small ($19.99), large ($29.99), SMALL ($25.00), ', 35);
    expect(parsed.length).toBe(2);
    expect(parsed[0].cleanValue).toBe('Small');
    expect(parsed[0].priceUsd).toBe(19.99);
    expect(parsed[1].cleanValue).toBe('large');
    expect(parsed[1].priceUsd).toBe(29.99);
  });

  it('computes min and max variation prices favoring active positive rows', () => {
    const rows = [
      { price: 10, quantity: 5, active: false },
      { price: 24.5, quantity: 4, active: true },
      { price: 39.0, quantity: 2, active: true },
      { price: 0, quantity: 10, active: true }
    ];

    expect(computeMinVariationPrice(rows, 50)).toBe(24.5);
    expect(computeMaxVariationPrice(rows, 50)).toBe(39.0);
  });

  it('falls back to inactive positive rows or base price when no active positive rows exist', () => {
    const inactiveOnly = [{ price: 18, quantity: 3, active: false }];
    expect(computeMinVariationPrice(inactiveOnly, 50)).toBe(18);
    expect(computeMaxVariationPrice(inactiveOnly, 50)).toBe(18);
    expect(computeMinVariationPrice([], 42)).toBe(42);
    expect(computeMaxVariationPrice(null, 42)).toBe(42);
  });

  it('sums stock only across active variation rows and falls back when empty', () => {
    const rows = [
      { price: 20, quantity: 5, active: true },
      { price: 25, quantity: 9, active: false },
      { price: 30, quantity: 7, active: true }
    ];

    expect(computeTotalVariationStock(rows, 15)).toBe(12);
    expect(computeTotalVariationStock([], 15)).toBe(15);
  });
});
