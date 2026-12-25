import type {
  ListingInventoryDto,
  UpdateListingInventoryRequestDto
} from '../../../core/services/etsy-api.service';
import {
  parseInlineVariationOptionPrice,
  resolveVariationOptionPairPrice
} from '../../../core/utils/etsy-variation-parser';
import { parseVariationOptionGroup as parseVariationOptionGroupUtil } from '../utils/fast-creator-variations.util';
import type { VariationRow } from '../fast-creator.component';

export interface RebuildVariationGridInput {
  enableVariations: boolean;
  priceUsd: number | null;
  quantity: number | null;
  varValues1: string;
  enableVar2: boolean;
  varValues2: string;
  customVariationPricing: boolean;
  excludedVariationKeys: string[];
  existingRows: VariationRow[];
  selectedProfitVariationKey: string;
  usdTryRate: number;
}

export interface RebuildVariationGridOutput {
  variationRows: VariationRow[];
  excludedVariationKeys: string[];
  customVariationPricing: boolean;
  selectedProfitVariationKey: string;
}

export function splitTwoGroupKey(key: string): string[] {
  const clean = (key || '').trim();
  if (!clean) return [];
  const spaced = clean
    .split(' / ')
    .map(p => p.trim())
    .filter(Boolean);
  if (spaced.length >= 2) return spaced;
  return clean
    .split('/')
    .map(p => p.trim())
    .filter(Boolean);
}

export function rebuildVariationGridState(input: RebuildVariationGridInput): RebuildVariationGridOutput {
  if (!input.enableVariations) {
    return {
      variationRows: [],
      excludedVariationKeys: input.excludedVariationKeys,
      customVariationPricing: input.customVariationPricing,
      selectedProfitVariationKey: '__base__'
    };
  }

  const basePrice = Number(input.priceUsd) || 0;
  const opts1 = parseVariationOptionGroupUtil(input.varValues1, input.usdTryRate);
  const opts2 = input.enableVar2 ? parseVariationOptionGroupUtil(input.varValues2, input.usdTryRate) : [];

  if (opts1.length === 0 && opts2.length === 0) {
    return {
      variationRows: [],
      excludedVariationKeys: input.excludedVariationKeys,
      customVariationPricing: input.customVariationPricing,
      selectedProfitVariationKey: '__base__'
    };
  }

  const hasAnyInlinePrice =
    opts1.some(o => o.priceUsd !== undefined || o.deltaUsd !== undefined) ||
    opts2.some(o => o.priceUsd !== undefined || o.deltaUsd !== undefined);
  const customVariationPricing = hasAnyInlinePrice ? true : input.customVariationPricing;

  const allCombinations: Array<{ key: string; inlinePrice?: number; active: boolean }> = [];
  if (opts1.length > 0 && input.enableVar2 && opts2.length > 0) {
    for (const o1 of opts1) {
      for (const o2 of opts2) {
        allCombinations.push({
          key: `${o1.cleanValue} / ${o2.cleanValue}`,
          inlinePrice: resolveVariationOptionPairPrice(basePrice, o1, o2),
          active: o1.active && o2.active
        });
      }
    }
  } else if (opts1.length > 0) {
    for (const o1 of opts1) {
      allCombinations.push({
        key: o1.cleanValue,
        inlinePrice: resolveVariationOptionPairPrice(basePrice, o1),
        active: o1.active
      });
    }
  } else {
    for (const o2 of opts2) {
      allCombinations.push({
        key: o2.cleanValue,
        inlinePrice: resolveVariationOptionPairPrice(basePrice, o2),
        active: o2.active
      });
    }
  }

  const validKeySet = new Set(allCombinations.map(c => c.key.trim().toLowerCase()));
  const excludedVariationKeys = (input.excludedVariationKeys || [])
    .map(k => k.trim().toLowerCase())
    .filter((k, idx, arr) => k.length > 0 && validKeySet.has(k) && arr.indexOf(k) === idx);
  const excludedSet = new Set(excludedVariationKeys);

  const combinations = allCombinations.filter(c => !excludedSet.has(c.key.trim().toLowerCase()));
  const existing = new Map(input.existingRows.map(r => [r.key, r]));
  const defaultPerRowQty = Math.max(
    5,
    Math.floor((Number(input.quantity) || 15) / Math.max(1, combinations.length))
  );

  const variationRows: VariationRow[] = combinations.map(combo => {
    const prev = existing.get(combo.key);
    if (prev) {
      let nextPrice = Number(prev.price) || 0;
      if (combo.inlinePrice !== undefined) {
        nextPrice = combo.inlinePrice;
      } else if ((!customVariationPricing || nextPrice <= 0) && basePrice > 0) {
        nextPrice = basePrice;
      }
      return {
        ...prev,
        price: nextPrice,
        active: combo.active ? prev.active : false
      };
    }

    const initialPrice = combo.inlinePrice !== undefined ? combo.inlinePrice : basePrice;
    return {
      key: combo.key,
      price: initialPrice,
      quantity: combo.active ? defaultPerRowQty : 0,
      active: combo.active
    };
  });

  const selectedProfitVariationKey =
    input.selectedProfitVariationKey !== '__base__' &&
    !variationRows.some(r => r.key === input.selectedProfitVariationKey)
      ? '__base__'
      : input.selectedProfitVariationKey;

  return {
    variationRows,
    excludedVariationKeys,
    customVariationPricing,
    selectedProfitVariationKey
  };
}

export function buildSharedVariationSeed(input: {
  enableVariations: boolean;
  varType1: string;
  varOptions1: string[];
  enableVar2: boolean;
  varType2: string;
  varOptions2: string[];
  customVariationPricing: boolean;
  priceUsd: number | null;
  quantity: number | null;
  selectedReadinessStateId: number | null;
  variationRows: VariationRow[];
}): UpdateListingInventoryRequestDto {
  const groups: Array<{ propertyId: number | null; propertyName: string; scaleId: number | null; values: string[] }> =
    [];
  if (input.enableVariations) {
    if (input.varOptions1.length > 0 || (input.varType1 || '').trim()) {
      groups.push({
        propertyId: null,
        propertyName: (input.varType1 || 'Color').trim(),
        scaleId: null,
        values: [...input.varOptions1]
      });
    }
    if (input.enableVar2 && (input.varOptions2.length > 0 || (input.varType2 || '').trim())) {
      groups.push({
        propertyId: null,
        propertyName: (input.varType2 || 'Edition').trim(),
        scaleId: null,
        values: [...input.varOptions2]
      });
    }
  }

  return {
    enableVariations: input.enableVariations,
    groups,
    priceVariesByVariation: input.customVariationPricing,
    quantityVariesByVariation: input.customVariationPricing,
    skuVariesByVariation: false,
    basePrice: Number(input.priceUsd) || 25,
    baseQuantity: Number(input.quantity) || 10,
    baseSku: '',
    defaultReadinessStateId: input.selectedReadinessStateId,
    products: input.variationRows.map(r => ({
      key: r.key,
      price: Number(r.price) || Number(input.priceUsd) || 25,
      quantity: Number(r.quantity) || 1,
      isEnabled: r.active,
      sku: ''
    }))
  };
}

export function mapListingInventoryToEditSeed(
  inventory: ListingInventoryDto,
  fallbackPriceUsd: number | null
): UpdateListingInventoryRequestDto {
  return {
    enableVariations: inventory.isVariationListing && inventory.variationGroups.length > 0,
    groups: (inventory.variationGroups || []).slice(0, 2).map(g => ({
      propertyId: g.propertyId,
      propertyName: g.propertyName || 'Custom',
      scaleId: g.scaleId ?? null,
      values: g.values.map(v => v.value)
    })),
    priceVariesByVariation: (inventory.priceOnProperty?.length || 0) > 0,
    quantityVariesByVariation: (inventory.quantityOnProperty?.length || 0) > 0,
    skuVariesByVariation: (inventory.skuOnProperty?.length || 0) > 0,
    basePrice: inventory.basePrice > 0 ? inventory.basePrice : Number(fallbackPriceUsd) || 25,
    baseQuantity: inventory.isVariationListing
      ? inventory.products[0]?.quantity || 5
      : Math.max(1, inventory.products[0]?.quantity || inventory.totalQuantity || 1),
    baseSku: inventory.products[0]?.sku || '',
    defaultReadinessStateId: inventory.defaultReadinessStateId ?? null,
    products: (inventory.products || []).map(p => ({
      key: p.key,
      price: p.price,
      quantity: p.quantity,
      isEnabled: p.isEnabled,
      sku: p.sku || '',
      readinessStateId: p.readinessStateId ?? inventory.defaultReadinessStateId ?? null,
      values: p.propertyValues.map(pv => pv.values[0] ?? '').filter(Boolean)
    }))
  };
}

export function buildCurrentInventoryPayloadForEdit(input: {
  latestSharedInventoryState: UpdateListingInventoryRequestDto | null;
  editingInventorySnapshot: ListingInventoryDto | null;
  selectedReadinessStateId: number | null;
  enableVariations: boolean;
  varType1: string;
  varOptions1: string[];
  enableVar2: boolean;
  varType2: string;
  varOptions2: string[];
  customVariationPricing: boolean;
  priceUsd: number | null;
  quantity: number | null;
  variationRows: VariationRow[];
}): UpdateListingInventoryRequestDto {
  if (input.latestSharedInventoryState) {
    return {
      ...input.latestSharedInventoryState,
      defaultReadinessStateId:
        input.latestSharedInventoryState.defaultReadinessStateId ??
        input.editingInventorySnapshot?.defaultReadinessStateId ??
        input.selectedReadinessStateId ??
        null
    };
  }

  const groups: Array<{ propertyId: number | null; propertyName: string; scaleId: number | null; values: string[] }> =
    [];
  if (input.enableVariations) {
    if (input.varOptions1.length > 0) {
      groups.push({ propertyId: null, propertyName: input.varType1 || 'Color', scaleId: null, values: [...input.varOptions1] });
    }
    if (input.enableVar2 && input.varOptions2.length > 0) {
      groups.push({ propertyId: null, propertyName: input.varType2 || 'Edition', scaleId: null, values: [...input.varOptions2] });
    }
  }

  return {
    enableVariations: input.enableVariations && groups.length > 0,
    groups,
    priceVariesByVariation: input.enableVariations && input.customVariationPricing,
    quantityVariesByVariation: input.enableVariations && input.customVariationPricing,
    skuVariesByVariation: false,
    basePrice: Number(input.priceUsd) || 25,
    baseQuantity: Math.max(1, Number(input.quantity) || 1),
    baseSku: '',
    defaultReadinessStateId:
      input.editingInventorySnapshot?.defaultReadinessStateId ?? input.selectedReadinessStateId ?? null,
    products:
      input.enableVariations && groups.length > 0
        ? input.variationRows.map(r => ({
            key: r.key,
            price: Number(r.price) || Number(input.priceUsd) || 25,
            quantity: Math.max(0, Number(r.quantity) || 0),
            isEnabled: r.active,
            sku: ''
          }))
        : [
            {
              key: '',
              price: Number(input.priceUsd) || 25,
              quantity: Math.max(1, Number(input.quantity) || 1),
              isEnabled: true,
              sku: ''
            }
          ]
  };
}

export function filterVariationGroupOptionsByUsedSet(
  raw: string,
  usedSet: Set<string>,
  usdTryRate: number
): string {
  return (raw || '')
    .split(',')
    .map(s => s.trim())
    .filter(s => {
      if (!s) return false;
      const clean = parseInlineVariationOptionPrice(s, usdTryRate).cleanValue.trim().toLowerCase();
      return usedSet.has(clean);
    })
    .join(', ');
}
