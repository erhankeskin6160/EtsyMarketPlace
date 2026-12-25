import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  input,
  output,
  signal
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  ListingInventoryDto,
  UpdateListingInventoryGroupInput,
  UpdateListingInventoryProductInput,
  UpdateListingInventoryRequestDto
} from '../../../core/services/etsy-api.service';

export interface EditableVariationGroup {
  uid: string;
  propertyId: number | null;
  propertyName: string;
  scaleId: number | null;
  values: string[];
  newValueInput: string;
}

export interface EditableInventoryRow {
  key: string;
  values: string[];
  price: number;
  quantity: number;
  isEnabled: boolean;
  sku: string;
  readinessStateId: number | null;
}

export interface InventoryDiffPreview {
  createdCount: number;
  updatedCount: number;
  disabledCount: number;
  removedCount: number;
  totalCount: number;
}

export interface VariationPresetOption {
  label: string;
  propertyName: string;
  propertyId: number | null;
}

export const DEFAULT_VARIATION_PRESETS: VariationPresetOption[] = [
  { label: 'Color', propertyName: 'Color', propertyId: null },
  { label: 'Size', propertyName: 'Size', propertyId: null },
  { label: 'Edition', propertyName: 'Edition', propertyId: null },
  { label: 'Material', propertyName: 'Material', propertyId: null },
  { label: 'Style', propertyName: 'Style', propertyId: null },
  { label: 'Packaging', propertyName: 'Packaging', propertyId: null },
  { label: 'Finish', propertyName: 'Finish', propertyId: null }
];

@Component({
  selector: 'app-listing-variations-editor',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './listing-variations-editor.component.html',
  styleUrls: ['./listing-variations-editor.component.css']
})
export class ListingVariationsEditorComponent {
  // Inputs
  mode = input<'live-inventory' | 'fast-creator'>('live-inventory');
  listingId = input<number | null>(null);
  listingTitle = input<string>('');
  inventory = input<ListingInventoryDto | null>(null);
  loading = input<boolean>(false);
  saving = input<boolean>(false);
  errorMessage = input<string | null>(null);
  usdTryRate = input<number>(38.5);
  externalSeed = input<UpdateListingInventoryRequestDto | null>(null);

  // Outputs
  saveInventory = output<UpdateListingInventoryRequestDto>();
  reloadRequested = output<void>();
  stateChanged = output<UpdateListingInventoryRequestDto>();

  readonly presets = DEFAULT_VARIATION_PRESETS;
  readonly maxGroups = 2;
  readonly maxValuesPerGroup = 70;
  readonly maxCombinations = 4900;
  readonly rowPageSize = 25;

  // Editable Signal State
  enableVariations = signal<boolean>(false);
  groups = signal<EditableVariationGroup[]>([]);
  priceVaries = signal<boolean>(false);
  quantityVaries = signal<boolean>(false);
  skuVaries = signal<boolean>(false);
  basePrice = signal<number>(25);
  baseQuantity = signal<number>(10);
  baseSku = signal<string>('');
  defaultReadinessStateId = signal<number | null>(null);
  rows = signal<EditableInventoryRow[]>([]);

  // Matrix search & pagination for large variation sets (e.g. 19x19 = 361)
  rowSearchQuery = signal<string>('');
  rowPage = signal<number>(1);

  // Bulk-fill toolbar state
  bulkAllPrice = signal<number | null>(null);
  bulkAllQuantity = signal<number | null>(null);
  bulkTargetValue = signal<string>('');
  bulkTargetPrice = signal<number | null>(null);
  bulkTargetQuantity = signal<number | null>(null);

  // Confirm modal state
  showConfirmModal = signal<boolean>(false);
  localValidationError = signal<string | null>(null);

  private lastHydratedSignature = '';
  private uidCounter = 1;

  // Computed helpers
  allDistinctOptionValues = computed(() => {
    const out: Array<{ groupName: string; value: string }> = [];
    for (const g of this.groups()) {
      for (const v of g.values) {
        out.push({ groupName: g.propertyName || 'Variation', value: v });
      }
    }
    return out;
  });

  activeRowCount = computed(() => this.rows().filter(r => r.isEnabled).length);

  filteredRows = computed(() => {
    const q = (this.rowSearchQuery() || '').trim().toLowerCase();
    const all = this.rows();
    if (!q) return all;
    return all.filter(r => r.key.toLowerCase().includes(q) || (r.sku || '').toLowerCase().includes(q));
  });

  totalRowPages = computed(() => Math.max(1, Math.ceil(this.filteredRows().length / this.rowPageSize)));

  pagedRows = computed(() => {
    const filtered = this.filteredRows();
    const page = Math.min(this.rowPage(), this.totalRowPages());
    const start = (page - 1) * this.rowPageSize;
    return filtered.slice(start, start + this.rowPageSize);
  });

  totalStock = computed(() => {
    if (!this.enableVariations() || this.groups().length === 0) {
      return Math.max(0, Number(this.baseQuantity()) || 0);
    }
    if (!this.quantityVaries()) {
      return this.activeRowCount() * Math.max(0, Number(this.baseQuantity()) || 0);
    }
    return this.rows()
      .filter(r => r.isEnabled)
      .reduce((acc, r) => acc + Math.max(0, Number(r.quantity) || 0), 0);
  });

  priceRangeLabel = computed(() => {
    const currency = this.inventory()?.currencyCode || 'USD';
    const sym = currency === 'USD' ? '$' : `${currency} `;
    if (!this.enableVariations() || this.groups().length === 0 || !this.priceVaries()) {
      return `${sym}${(Number(this.basePrice()) || 0).toFixed(2)}`;
    }
    const activePrices = this.rows()
      .filter(r => r.isEnabled && Number(r.price) > 0)
      .map(r => Number(r.price));
    if (activePrices.length === 0) {
      return `${sym}${(Number(this.basePrice()) || 0).toFixed(2)}`;
    }
    const min = Math.min(...activePrices);
    const max = Math.max(...activePrices);
    return min === max ? `${sym}${min.toFixed(2)}` : `${sym}${min.toFixed(2)} – ${sym}${max.toFixed(2)}`;
  });

  diffPreview = computed<InventoryDiffPreview>(() => {
    const before = this.inventory();
    const beforeKeys = new Set<string>(
      (before?.products || []).map(p => (p.key?.trim() || '__SINGLE__').toLowerCase())
    );

    const currentRows = this.enableVariations() && this.groups().length > 0
      ? this.rows()
      : [{ key: '__SINGLE__', isEnabled: true } as EditableInventoryRow];

    const afterKeys = new Set<string>();
    let created = 0;
    let updated = 0;
    let disabled = 0;

    for (const r of currentRows) {
      const k = (r.key?.trim() || '__SINGLE__').toLowerCase();
      afterKeys.add(k);
      if (!r.isEnabled) disabled++;
      if (beforeKeys.has(k)) {
        updated++;
      } else {
        created++;
      }
    }

    let removed = 0;
    for (const bk of beforeKeys) {
      if (!afterKeys.has(bk)) removed++;
    }

    return {
      createdCount: created,
      updatedCount: updated,
      disabledCount: disabled,
      removedCount: removed,
      totalCount: currentRows.length
    };
  });

  validationWarning = computed<string | null>(() => {
    if (this.localValidationError()) return this.localValidationError();
    if (!this.enableVariations() || this.groups().length === 0) {
      if ((Number(this.basePrice()) || 0) < 0.2) return 'Fiyat en az $0.20 olmalıdır.';
      if ((Number(this.baseQuantity()) || 0) < 1) return 'Tekil ilan stok adedi en az 1 olmalıdır.';
      return null;
    }
    if (this.groups().length > this.maxGroups) return 'Etsy en fazla 2 varyasyon grubunu destekler.';
    const emptyGroup = this.groups().find(g => g.values.length === 0);
    if (emptyGroup) return `"${emptyGroup.propertyName || 'Varyasyon'}" grubu için en az 1 değer ekleyin.`;
    const overGroup = this.groups().find(g => g.values.length > this.maxValuesPerGroup);
    if (overGroup) return `"${overGroup.propertyName || 'Varyasyon'}" grubunda en fazla ${this.maxValuesPerGroup} değer olabilir.`;
    if (this.rows().length > this.maxCombinations) {
      return `Kombinasyon sayısı (${this.rows().length}) Etsy sınırını (${this.maxCombinations}) aşıyor.`;
    }
    if (this.activeRowCount() === 0) return 'En az 1 kombinasyon aktif (satışta) olmalıdır.';
    if (this.priceVaries()) {
      const invalidPrice = this.rows().find(r => (Number(r.price) || 0) < 0.2);
      if (invalidPrice) return `"${invalidPrice.key}" kombinasyonu için fiyat en az $0.20 olmalıdır.`;
    } else if ((Number(this.basePrice()) || 0) < 0.2) {
      return 'Taban fiyat en az $0.20 olmalıdır.';
    }
    return null;
  });

  constructor() {
    // Hydrate from live Etsy inventory when loaded or updated
    effect(() => {
      const inv = this.inventory();
      if (this.mode() !== 'live-inventory' || !inv) return;

      const sig = JSON.stringify({
        id: inv.listingId,
        isVar: inv.isVariationListing,
        g: inv.variationGroups,
        p: inv.products,
        pop: inv.priceOnProperty,
        qop: inv.quantityOnProperty,
        sop: inv.skuOnProperty
      });
      if (sig === this.lastHydratedSignature) return;
      this.lastHydratedSignature = sig;
      this.hydrateFromInventory(inv);
    }, { allowSignalWrites: true });

    // Hydrate from external seed in fast-creator mode
    effect(() => {
      const seed = this.externalSeed();
      if (this.mode() !== 'fast-creator' || !seed) return;
      const sig = JSON.stringify(seed);
      if (sig === this.lastHydratedSignature) return;
      this.lastHydratedSignature = sig;
      this.hydrateFromSeed(seed);
    }, { allowSignalWrites: true });
  }

  hydrateFromInventory(inv: ListingInventoryDto): void {
    this.localValidationError.set(null);
    this.showConfirmModal.set(false);
    this.defaultReadinessStateId.set(inv.defaultReadinessStateId ?? null);

    const firstProd = inv.products[0];
    this.basePrice.set(inv.basePrice > 0 ? inv.basePrice : (firstProd?.price ?? 25));
    this.baseQuantity.set(
      inv.isVariationListing
        ? (firstProd?.quantity ?? 5)
        : Math.max(1, firstProd?.quantity ?? inv.totalQuantity ?? 1)
    );
    this.baseSku.set(firstProd?.sku ?? '');

    if (!inv.isVariationListing || inv.variationGroups.length === 0) {
      this.enableVariations.set(false);
      this.groups.set([]);
      this.priceVaries.set(false);
      this.quantityVaries.set(false);
      this.skuVaries.set(false);
      this.rows.set([]);
      return;
    }

    this.enableVariations.set(true);
    this.priceVaries.set((inv.priceOnProperty?.length || 0) > 0);
    this.quantityVaries.set((inv.quantityOnProperty?.length || 0) > 0);
    this.skuVaries.set((inv.skuOnProperty?.length || 0) > 0);

    const mappedGroups: EditableVariationGroup[] = inv.variationGroups.slice(0, this.maxGroups).map(g => ({
      uid: `grp_${this.uidCounter++}`,
      propertyId: g.propertyId,
      propertyName: g.propertyName || 'Custom',
      scaleId: g.scaleId ?? null,
      values: g.values.map(v => v.value),
      newValueInput: ''
    }));
    this.groups.set(mappedGroups);

    const mappedRows: EditableInventoryRow[] = inv.products.map(p => ({
      key: p.key,
      values: p.propertyValues.map(pv => pv.values[0] ?? '').filter(Boolean),
      price: p.price,
      quantity: p.quantity,
      isEnabled: p.isEnabled,
      sku: p.sku || '',
      readinessStateId: p.readinessStateId ?? inv.defaultReadinessStateId ?? null
    }));
    this.rows.set(mappedRows);
    this.rowSearchQuery.set('');
    this.rowPage.set(1);
    this.rebuildMatrix(true);
  }

  private hydrateFromSeed(seed: UpdateListingInventoryRequestDto): void {
    this.localValidationError.set(null);
    this.enableVariations.set(seed.enableVariations);
    this.priceVaries.set(seed.priceVariesByVariation);
    this.quantityVaries.set(seed.quantityVariesByVariation);
    this.skuVaries.set(seed.skuVariesByVariation);
    this.basePrice.set(seed.basePrice || 0);
    this.baseQuantity.set(seed.baseQuantity || 1);
    this.baseSku.set(seed.baseSku || '');
    this.defaultReadinessStateId.set(seed.defaultReadinessStateId ?? null);

    const mappedGroups: EditableVariationGroup[] = (seed.groups || []).slice(0, this.maxGroups).map(g => ({
      uid: `grp_${this.uidCounter++}`,
      propertyId: g.propertyId ?? null,
      propertyName: g.propertyName || 'Custom',
      scaleId: g.scaleId ?? null,
      values: [...(g.values || [])],
      newValueInput: ''
    }));
    this.groups.set(mappedGroups);

    const mappedRows: EditableInventoryRow[] = (seed.products || []).map(p => ({
      key: p.key,
      values: p.values ? [...p.values] : p.key.split(' / ').map(s => s.trim()).filter(Boolean),
      price: p.price,
      quantity: p.quantity,
      isEnabled: p.isEnabled,
      sku: p.sku || '',
      readinessStateId: p.readinessStateId ?? seed.defaultReadinessStateId ?? null
    }));
    this.rows.set(mappedRows);
  }

  onToggleEnableVariations(enabled: boolean): void {
    this.enableVariations.set(enabled);
    this.localValidationError.set(null);
    if (enabled && this.groups().length === 0) {
      this.addVariationGroup('Color');
    } else {
      this.emitStateChanged();
    }
  }

  addVariationGroup(defaultName?: string): void {
    const current = this.groups();
    if (current.length >= this.maxGroups) return;

    const fallbackName = defaultName || (current.length === 0 ? 'Color' : 'Edition');
    const nextGroup: EditableVariationGroup = {
      uid: `grp_${this.uidCounter++}`,
      propertyId: null,
      propertyName: fallbackName,
      scaleId: null,
      values: [],
      newValueInput: ''
    };
    this.enableVariations.set(true);
    this.groups.set([...current, nextGroup]);
    this.rebuildMatrix();
  }

  removeVariationGroup(index: number): void {
    const current = this.groups();
    const updated = current.filter((_, i) => i !== index);
    this.groups.set(updated);
    if (updated.length === 0) {
      this.enableVariations.set(false);
      this.rows.set([]);
      this.emitStateChanged();
      return;
    }
    this.rebuildMatrix();
  }

  applyPresetToGroup(index: number, preset: VariationPresetOption): void {
    const updated = this.groups().map((g, i) =>
      i === index
        ? { ...g, propertyName: preset.propertyName, propertyId: preset.propertyId }
        : g
    );
    this.groups.set(updated);
    this.emitStateChanged();
  }

  updateGroupName(index: number, name: string): void {
    const updated = this.groups().map((g, i) =>
      i === index ? { ...g, propertyName: name } : g
    );
    this.groups.set(updated);
    this.emitStateChanged();
  }

  updateGroupNewValueInput(index: number, val: string): void {
    const updated = this.groups().map((g, i) =>
      i === index ? { ...g, newValueInput: val } : g
    );
    this.groups.set(updated);
  }

  addValuesToGroup(index: number): void {
    const current = this.groups();
    const target = current[index];
    if (!target) return;

    const raw = (target.newValueInput || '').trim();
    if (!raw) return;

    const incoming = raw
      .split(/[,;\n\r]+/)
      .map(s => s.trim())
      .filter(s => s.length > 0);

    if (incoming.length === 0) return;

    const existingLower = new Set(target.values.map(v => v.toLowerCase()));
    const merged = [...target.values];
    for (const item of incoming) {
      if (!existingLower.has(item.toLowerCase())) {
        existingLower.add(item.toLowerCase());
        merged.push(item);
      }
    }

    const updated = current.map((g, i) =>
      i === index ? { ...g, values: merged, newValueInput: '' } : g
    );
    this.groups.set(updated);
    this.rebuildMatrix();
  }

  removeValueFromGroup(groupIndex: number, valueIndex: number): void {
    const updated = this.groups().map((g, i) => {
      if (i !== groupIndex) return g;
      return { ...g, values: g.values.filter((_, vi) => vi !== valueIndex) };
    });
    this.groups.set(updated);
    this.rebuildMatrix();
  }

  onPriceVariesChange(val: boolean): void {
    this.priceVaries.set(val);
    if (!val) {
      const bp = Number(this.basePrice()) || 0;
      this.rows.set(this.rows().map(r => ({ ...r, price: bp })));
    }
    this.emitStateChanged();
  }

  onQuantityVariesChange(val: boolean): void {
    this.quantityVaries.set(val);
    if (!val) {
      const bq = Math.max(1, Number(this.baseQuantity()) || 1);
      this.rows.set(this.rows().map(r => ({ ...r, quantity: bq })));
    }
    this.emitStateChanged();
  }

  onSkuVariesChange(val: boolean): void {
    this.skuVaries.set(val);
    this.emitStateChanged();
  }

  onBasePriceChange(val: number): void {
    const num = Number(val) || 0;
    this.basePrice.set(num);
    if (!this.priceVaries()) {
      this.rows.set(this.rows().map(r => ({ ...r, price: num })));
    }
    this.emitStateChanged();
  }

  onBaseQuantityChange(val: number): void {
    const num = Math.max(0, Math.floor(Number(val) || 0));
    this.baseQuantity.set(num);
    if (!this.quantityVaries()) {
      this.rows.set(this.rows().map(r => ({ ...r, quantity: num })));
    }
    this.emitStateChanged();
  }

  onBaseSkuChange(val: string): void {
    this.baseSku.set(val || '');
    if (!this.skuVaries()) {
      this.rows.set(this.rows().map(r => ({ ...r, sku: val || '' })));
    }
    this.emitStateChanged();
  }

  applyBulkToAll(): void {
    const p = this.bulkAllPrice();
    const q = this.bulkAllQuantity();
    if (p === null && q === null) return;

    if (p !== null && p > 0) {
      this.basePrice.set(p);
    }
    if (q !== null && q >= 0) {
      this.baseQuantity.set(Math.floor(q));
    }

    this.rows.set(
      this.rows().map(r => ({
        ...r,
        price: p !== null && p > 0 ? Number(p) : r.price,
        quantity: q !== null && q >= 0 ? Math.floor(Number(q)) : r.quantity
      }))
    );
    this.emitStateChanged();
  }

  applyBulkToMatchingValue(): void {
    const targetVal = (this.bulkTargetValue() || '').trim().toLowerCase();
    const p = this.bulkTargetPrice();
    const q = this.bulkTargetQuantity();
    if (!targetVal || (p === null && q === null)) return;

    if (p !== null && p > 0 && !this.priceVaries()) {
      this.priceVaries.set(true);
    }
    if (q !== null && q >= 0 && !this.quantityVaries()) {
      this.quantityVaries.set(true);
    }

    this.rows.set(
      this.rows().map(r => {
        const matches = r.values.some(v => v.trim().toLowerCase() === targetVal);
        if (!matches) return r;
        return {
          ...r,
          price: p !== null && p > 0 ? Number(p) : r.price,
          quantity: q !== null && q >= 0 ? Math.floor(Number(q)) : r.quantity
        };
      })
    );
    this.emitStateChanged();
  }

  updateRowField(index: number, patch: Partial<EditableInventoryRow>): void {
    const updated = this.rows().map((r, i) => (i === index ? { ...r, ...patch } : r));
    this.rows.set(updated);
    this.emitStateChanged();
  }

  updateRowFieldByKey(key: string, patch: Partial<EditableInventoryRow>): void {
    const updated = this.rows().map(r => (r.key === key ? { ...r, ...patch } : r));
    this.rows.set(updated);
    this.emitStateChanged();
  }

  onRowSearchChange(query: string): void {
    this.rowSearchQuery.set(query || '');
    this.rowPage.set(1);
  }

  prevRowPage(): void {
    if (this.rowPage() > 1) this.rowPage.set(this.rowPage() - 1);
  }

  nextRowPage(): void {
    if (this.rowPage() < this.totalRowPages()) this.rowPage.set(this.rowPage() + 1);
  }

  rebuildMatrix(silent = false): void {
    const activeGroups = this.groups().filter(g => g.values.length > 0);
    if (!this.enableVariations() || activeGroups.length === 0) {
      this.rows.set([]);
      if (!silent) this.emitStateChanged();
      return;
    }

    const existingMap = new Map<string, EditableInventoryRow>(
      this.rows().map(r => [r.key.trim().toLowerCase(), r])
    );

    const combos: string[][] = [];
    if (activeGroups.length === 1) {
      for (const v1 of activeGroups[0].values) {
        combos.push([v1]);
      }
    } else {
      for (const v1 of activeGroups[0].values) {
        for (const v2 of activeGroups[1].values) {
          combos.push([v1, v2]);
        }
      }
    }

    const fallbackPrice = Number(this.basePrice()) || 25;
    const fallbackQty = Math.max(1, Number(this.baseQuantity()) || 5);
    const fallbackSku = this.baseSku() || '';
    const defaultReadiness = this.defaultReadinessStateId();

    const nextRows: EditableInventoryRow[] = combos.map(vals => {
      const key = vals.join(' / ');
      const prev = existingMap.get(key.toLowerCase());
      if (prev) {
        return {
          ...prev,
          key,
          values: vals,
          price: this.priceVaries() ? prev.price : fallbackPrice,
          quantity: this.quantityVaries() ? prev.quantity : fallbackQty
        };
      }
      return {
        key,
        values: vals,
        price: fallbackPrice,
        quantity: fallbackQty,
        isEnabled: true,
        sku: this.skuVaries() ? '' : fallbackSku,
        readinessStateId: defaultReadiness
      };
    });

    this.rows.set(nextRows);
    if (!silent) this.emitStateChanged();
  }

  buildRequestPayload(): UpdateListingInventoryRequestDto {
    const isVar = this.enableVariations() && this.groups().length > 0;
    const groupsPayload: UpdateListingInventoryGroupInput[] = isVar
      ? this.groups().map(g => ({
          propertyId: g.propertyId,
          propertyName: (g.propertyName || 'Custom').trim(),
          scaleId: g.scaleId,
          values: g.values
        }))
      : [];

    const productsPayload: UpdateListingInventoryProductInput[] = isVar
      ? this.rows().map(r => ({
          key: r.key,
          price: Number(this.priceVaries() ? r.price : this.basePrice()) || 0,
          quantity: Math.max(0, Math.floor(Number(this.quantityVaries() ? r.quantity : this.baseQuantity()) || 0)),
          isEnabled: r.isEnabled,
          sku: this.skuVaries() ? (r.sku || '').trim() : (this.baseSku() || '').trim(),
          readinessStateId: r.readinessStateId ?? this.defaultReadinessStateId(),
          values: r.values
        }))
      : [
          {
            key: '',
            price: Number(this.basePrice()) || 0,
            quantity: Math.max(1, Math.floor(Number(this.baseQuantity()) || 1)),
            isEnabled: true,
            sku: (this.baseSku() || '').trim(),
            readinessStateId: this.defaultReadinessStateId()
          }
        ];

    return {
      enableVariations: isVar,
      groups: groupsPayload,
      priceVariesByVariation: isVar && this.priceVaries(),
      quantityVariesByVariation: isVar && this.quantityVaries(),
      skuVariesByVariation: isVar && this.skuVaries(),
      basePrice: Number(this.basePrice()) || 0,
      baseQuantity: Math.max(1, Math.floor(Number(this.baseQuantity()) || 1)),
      baseSku: (this.baseSku() || '').trim(),
      defaultReadinessStateId: this.defaultReadinessStateId(),
      products: productsPayload
    };
  }

  openConfirmModal(): void {
    this.localValidationError.set(null);
    const err = this.validationWarning();
    if (err) {
      this.localValidationError.set(err);
      return;
    }
    this.showConfirmModal.set(true);
  }

  closeConfirmModal(): void {
    this.showConfirmModal.set(false);
  }

  confirmSave(): void {
    this.showConfirmModal.set(false);
    this.saveInventory.emit(this.buildRequestPayload());
  }

  resetChanges(): void {
    const inv = this.inventory();
    if (inv) {
      this.hydrateFromInventory(inv);
    }
  }

  private emitStateChanged(): void {
    if (this.mode() === 'fast-creator') {
      const payload = this.buildRequestPayload();
      this.lastHydratedSignature = JSON.stringify(payload);
      this.stateChanged.emit(payload);
    }
  }
}
