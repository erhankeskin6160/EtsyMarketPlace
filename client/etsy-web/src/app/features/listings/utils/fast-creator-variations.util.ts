import { parseInlineVariationOptionPrice } from '../../../core/utils/etsy-variation-parser';

export interface VariationPricingRow {
  price: number;
  quantity: number;
  active: boolean;
}

export function parseVariationOptionGroup(raw: string, usdTryRate: number) {
  const parsed = (raw || '')
    .split(',')
    .map(s => s.trim())
    .filter(s => s.length > 0)
    .map(s => parseInlineVariationOptionPrice(s, usdTryRate))
    .filter(o => o.cleanValue.length > 0);

  const unique: typeof parsed = [];
  const seen = new Set<string>();
  for (const option of parsed) {
    const key = option.cleanValue.toLowerCase();
    if (!seen.has(key)) {
      seen.add(key);
      unique.push(option);
    }
  }
  return unique;
}

export function computeMinVariationPrice(
  rows: readonly VariationPricingRow[] | null | undefined,
  fallbackPriceUsd: number | null
): number {
  const fallback = Number(fallbackPriceUsd) || 0;
  if (!rows || rows.length === 0) return fallback;

  const active = rows.filter(r => r.active !== false && Number(r.price) > 0);
  if (active.length > 0) return Math.min(...active.map(r => Number(r.price)));

  const anyPositive = rows.filter(r => Number(r.price) > 0);
  return anyPositive.length > 0 ? Math.min(...anyPositive.map(r => Number(r.price))) : fallback;
}

export function computeMaxVariationPrice(
  rows: readonly VariationPricingRow[] | null | undefined,
  fallbackPriceUsd: number | null
): number {
  const fallback = Number(fallbackPriceUsd) || 0;
  if (!rows || rows.length === 0) return fallback;

  const active = rows.filter(r => r.active !== false && Number(r.price) > 0);
  if (active.length > 0) return Math.max(...active.map(r => Number(r.price)));

  const anyPositive = rows.filter(r => Number(r.price) > 0);
  return anyPositive.length > 0 ? Math.max(...anyPositive.map(r => Number(r.price))) : fallback;
}

export function computeTotalVariationStock(
  rows: readonly VariationPricingRow[] | null | undefined,
  fallbackQuantity: number | null
): number {
  if (!rows || rows.length === 0) return Number(fallbackQuantity) || 0;
  return rows
    .filter(r => r.active !== false)
    .reduce((sum, r) => sum + (Number(r.quantity) || 0), 0);
}
