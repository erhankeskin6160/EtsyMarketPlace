import { markForCheckOnEmit } from '../../core/utils/onpush-rx.util';
import { Component, DestroyRef, OnInit, computed, inject, signal, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  ShopierBatchExportResultDto,
  ShopierExportPreviewDto,
  ShopierExportResultDto,
  ShopierListingItemDto,
  ShopierService,
  ShopierSettingsDto
} from '../../core/services/shopier.service';
import { EtsyApiService } from '../../core/services/etsy-api.service';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-shopier-export',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  templateUrl: './shopier-export.component.html',
  styleUrls: ['./shopier-export.component.css']
})
export class ShopierExportComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly shopierService = inject(ShopierService);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly destroyRef = inject(DestroyRef);

  // Settings state
  settings = signal<ShopierSettingsDto | null>(null);
  settingsExpanded = signal(false);
  savingSettings = signal(false);
  testingConnection = signal(false);

  patInput = '';
  marginPercent = 0;
  fixedShippingFeeTry = 0;
  customExchangeRate: number | null = null;
  shippingPayer: 'sellerPays' | 'buyerPays' = 'sellerPays';
  customListing = false;
  roundTo90 = true;

  // Listings state
  listings = signal<ShopierListingItemDto[]>([]);
  loadingListings = signal(false);
  searchTerm = signal('');
  selectedIds = signal<Set<string>>(new Set());

  // Export state
  busyListingId = signal<string | null>(null);
  batchExporting = signal(false);
  exportedMap = signal<Record<string, ShopierExportResultDto>>({});
  batchSummary = signal<ShopierBatchExportResultDto | null>(null);

  // Preview modal state
  previewOpen = signal(false);
  previewLoading = signal(false);
  preview = signal<ShopierExportPreviewDto | null>(null);
  editTitle = '';
  editDescription = '';
  editPriceTry = 0;
  editStock = 0;
  editShippingPayer: 'sellerPays' | 'buyerPays' = 'sellerPays';
  editCustomListing = false;

  // Toast / banner state
  statusBanner = signal<{ type: 'success' | 'error' | 'info'; message: string } | null>(null);

  readonly filteredListings = computed(() => {
    const q = this.searchTerm().trim().toLowerCase();
    const list = this.listings();
    if (!q) return list;
    return list.filter(
      item =>
        item.title.toLowerCase().includes(q) ||
        item.listingId.toLowerCase().includes(q) ||
        (item.tags || []).some(t => t.toLowerCase().includes(q))
    );
  });

  readonly selectedCount = computed(() => this.selectedIds().size);
  readonly activeShopId = computed(() => this.etsyApi.activeShopId());

  ngOnInit(): void {
    this.loadSettings();
    this.loadListings();
  }

  loadSettings(): void {
    this.shopierService
      .getSettings()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: dto => {
          this.settings.set(dto);
          this.marginPercent = dto.defaultMarginPercent ?? 0;
          this.fixedShippingFeeTry = dto.fixedShippingFeeTry ?? 0;
          this.customExchangeRate = dto.customExchangeRate ?? null;
          this.shippingPayer = dto.defaultShippingPayer === 'buyerPays' ? 'buyerPays' : 'sellerPays';
          this.customListing = !!dto.defaultCustomListing;
          this.roundTo90 = dto.defaultRoundTo90 !== false;
          if (!dto.hasToken) {
            this.settingsExpanded.set(true);
          }
        },
        error: err => this.showBanner('error', this.extractError(err, 'Shopier ayarları yüklenemedi.'))
      });
  }

  saveSettings(): void {
    this.savingSettings.set(true);
    this.shopierService
      .saveSettings({
        personalAccessToken: this.patInput.trim() || null,
        defaultMarginPercent: Number(this.marginPercent) || 0,
        fixedShippingFeeTry: Number(this.fixedShippingFeeTry) || 0,
        customExchangeRate: this.customExchangeRate && this.customExchangeRate > 0 ? Number(this.customExchangeRate) : null,
        defaultShippingPayer: this.shippingPayer,
        defaultCustomListing: this.customListing,
        defaultRoundTo90: this.roundTo90
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: dto => {
          this.savingSettings.set(false);
          this.settings.set(dto);
          this.patInput = '';
          this.showBanner('success', 'Shopier bağlantı ve fiyatlandırma ayarları şifreli olarak kaydedildi.');
        },
        error: err => {
          this.savingSettings.set(false);
          this.showBanner('error', this.extractError(err, 'Shopier ayarları kaydedilemedi.'));
        }
      });
  }

  testConnection(): void {
    this.testingConnection.set(true);
    this.shopierService
      .testConnection(this.patInput.trim() || undefined)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.testingConnection.set(false);
          this.showBanner('success', res.message || 'Shopier bağlantısı doğrulandı.');
          this.loadSettings();
        },
        error: err => {
          this.testingConnection.set(false);
          this.showBanner('error', this.extractError(err, 'Shopier API bağlantısı başarısız.'));
        }
      });
  }

  loadListings(): void {
    this.loadingListings.set(true);
    this.shopierService
      .getEtsyListings(100)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: items => {
          this.listings.set(items || []);
          this.loadingListings.set(false);
        },
        error: err => {
          this.loadingListings.set(false);
          this.showBanner('error', this.extractError(err, 'Aktif Etsy ilanları alınamadı.'));
        }
      });
  }

  toggleSelect(listingId: string): void {
    const next = new Set(this.selectedIds());
    if (next.has(listingId)) {
      next.delete(listingId);
    } else {
      next.add(listingId);
    }
    this.selectedIds.set(next);
  }

  toggleSelectAll(): void {
    const visible = this.filteredListings();
    const current = this.selectedIds();
    const allSelected = visible.length > 0 && visible.every(i => current.has(i.listingId));
    const next = new Set(current);
    if (allSelected) {
      visible.forEach(i => next.delete(i.listingId));
    } else {
      visible.forEach(i => next.add(i.listingId));
    }
    this.selectedIds.set(next);
  }

  openPreview(item: ShopierListingItemDto): void {
    this.previewOpen.set(true);
    this.previewLoading.set(true);
    this.preview.set(null);

    this.shopierService
      .previewExport(item.listingId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: data => {
          this.preview.set(data);
          this.editTitle = data.turkishTitle;
          this.editDescription = data.turkishDescription;
          this.editPriceTry = data.calculatedPriceTry;
          this.editStock = data.stockQuantity;
          this.editShippingPayer = data.shippingPayer === 'buyerPays' ? 'buyerPays' : 'sellerPays';
          this.editCustomListing = data.customListing;
          this.previewLoading.set(false);
        },
        error: err => {
          this.previewLoading.set(false);
          this.previewOpen.set(false);
          this.showBanner('error', this.extractError(err, 'Türkçe çeviri önizlemesi alınamadı.'));
        }
      });
  }

  closePreview(): void {
    this.previewOpen.set(false);
    this.preview.set(null);
  }

  confirmPreviewExport(): void {
    const p = this.preview();
    if (!p) return;

    this.busyListingId.set(p.listingId);
    this.shopierService
      .exportSingle(p.listingId, {
        turkishTitleOverride: this.editTitle.trim(),
        turkishDescriptionOverride: this.editDescription.trim(),
        priceTryOverride: Number(this.editPriceTry),
        stockQuantityOverride: Math.max(0, Number(this.editStock)),
        shippingPayer: this.editShippingPayer,
        customListing: this.editCustomListing
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.busyListingId.set(null);
          this.recordExportResult(res);
          this.closePreview();
          this.showBanner('success', `"${res.turkishTitle}" Shopier'e başarıyla yüklendi (${res.exportedPriceTry.toFixed(2)} TL).`);
        },
        error: err => {
          this.busyListingId.set(null);
          this.showBanner('error', this.extractError(err, 'Shopier ürün yükleme hatası.'));
        }
      });
  }

  quickExport(item: ShopierListingItemDto): void {
    if (!this.settings()?.hasToken) {
      this.settingsExpanded.set(true);
      this.showBanner('info', 'Tek tıkla aktarmak için önce Shopier Personal Access Token (PAT) kaydedin.');
      return;
    }

    this.busyListingId.set(item.listingId);
    this.shopierService
      .exportSingle(item.listingId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.busyListingId.set(null);
          this.recordExportResult(res);
          this.showBanner('success', `"${res.turkishTitle}" Türkçe'ye çevrilip Shopier'e yüklendi (${res.exportedPriceTry.toFixed(2)} TL).`);
        },
        error: err => {
          this.busyListingId.set(null);
          this.showBanner('error', this.extractError(err, 'Tek tıkla aktarım başarısız oldu.'));
        }
      });
  }

  exportSelectedBatch(): void {
    const ids = Array.from(this.selectedIds());
    if (ids.length === 0) return;

    if (!this.settings()?.hasToken) {
      this.settingsExpanded.set(true);
      this.showBanner('info', 'Toplu aktarım için önce Shopier Personal Access Token (PAT) kaydedin.');
      return;
    }

    if (ids.length > 25) {
      this.showBanner('info', 'Tek seferde en fazla 25 ilan toplu olarak aktarılabilir.');
      return;
    }

    this.batchExporting.set(true);
    this.batchSummary.set(null);
    this.shopierService
      .exportBatch(ids)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: summary => {
          this.batchExporting.set(false);
          this.batchSummary.set(summary);
          summary.results.forEach(r => this.recordExportResult(r));
          this.showBanner(
            summary.failedCount === 0 ? 'success' : 'info',
            `Toplu aktarım tamamlandı: ${summary.succeededCount} başarılı, ${summary.failedCount} başarısız.`
          );
        },
        error: err => {
          this.batchExporting.set(false);
          this.showBanner('error', this.extractError(err, 'Toplu aktarım sırasında hata oluştu.'));
        }
      });
  }

  estimatedTry(item: ShopierListingItemDto): number {
    const rate = this.customExchangeRate && this.customExchangeRate > 0 ? this.customExchangeRate : this.etsyApi.exchangeRate() || 48.25;
    const sourcePrice = item.priceAmount > 0 ? item.priceAmount : item.price;
    const curr = (item.currencyCode || item.currency || 'USD').toUpperCase();
    const base = curr === 'TRY' || curr === 'TL' ? sourcePrice : curr === 'EUR' ? sourcePrice * rate * 1.09 : sourcePrice * rate;
    const total = base * (1 + (Number(this.marginPercent) || 0) / 100) + Math.max(0, Number(this.fixedShippingFeeTry) || 0);
    if (!this.roundTo90) return Math.round(total * 100) / 100;
    const floored = Math.floor(total);
    let rounded = floored + 0.9;
    if (rounded < total) rounded += 1;
    return Math.round(rounded * 100) / 100;
  }

  getResult(listingId: string): ShopierExportResultDto | undefined {
    return this.exportedMap()[listingId];
  }

  dismissBanner(): void {
    this.statusBanner.set(null);
  }

  private recordExportResult(res: ShopierExportResultDto): void {
    this.exportedMap.update(map => ({ ...map, [res.listingId]: res }));
  }

  private showBanner(type: 'success' | 'error' | 'info', message: string): void {
    this.statusBanner.set({ type, message });
  }

  private extractError(err: any, fallback: string): string {
    return err?.error?.message || err?.error?.Message || err?.error?.errorMessage || err?.message || fallback;
  }
}
