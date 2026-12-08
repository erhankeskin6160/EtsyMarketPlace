import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { CompetitorMarketSnapshot } from '../../../core/services/competitor-seo-intelligence.service';

/**
 * Canlı Rakip Verisiyle AI Besleme — tam detaylı rakip tablosu.
 * Yalnızca gerçek (canlı) veriyi gösterir; mock satır üretmez.
 */
@Component({
  selector: 'app-competitor-ai-matrix',
  standalone: true,
  imports: [CommonModule, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="cam">
      <header class="cam-head">
        <div class="cam-title">📊 Canlı Rakip Verisiyle AI Besleme</div>
        <label class="cam-switch">
          <input type="checkbox" [ngModel]="enabled" (ngModelChange)="enabledChange.emit($event)" />
          <span>{{ enabled ? 'Aktif' : 'Pasif' }}</span>
        </label>
        <button type="button" class="cam-btn ghost" (click)="collapsed = !collapsed">{{ collapsed ? '▼ Aç' : '▲ Kapat' }}</button>
      </header>

      <div class="cam-kpis" *ngIf="snapshot">
        <span class="pill">Aktif Rakip: <b>{{ activeCount }}</b></span>
        <span class="pill">Ort. Aylık Satış: <b>{{ avgMonthlySales | number:'1.0-0' }}</b></span>
        <span class="pill">Medyan: <b>\${{ snapshot.medianPriceUsd | number:'1.2-2' }}</b></span>
        <span class="pill">Ücretsiz Kargo: <b>%{{ snapshot.freeShippingRatioPct | number:'1.0-0' }}</b></span>
        <span class="pill">Fırsat Skoru: <b>{{ snapshot.opportunityScore | number:'1.0-0' }}</b></span>
      </div>

      <ng-container *ngIf="!collapsed">
        <div class="cam-search">
          <input type="text" [ngModel]="searchKeyword" (ngModelChange)="searchKeywordChange.emit($event)"
                 placeholder="İngilizce Etsy arama sorgusu (örn. astronaut lamp)" (keyup.enter)="scanRequested.emit(searchKeyword)" />
          <button type="button" class="cam-btn" [disabled]="isLoading" (click)="scanRequested.emit(searchKeyword)">
            {{ isLoading ? '⏳ Çekiliyor…' : '🔍 Canlı Rakipleri Çek' }}
          </button>
        </div>

        <div class="cam-top" *ngIf="snapshot?.topTags?.length">
          <button type="button" *ngFor="let t of snapshot!.topTags | slice:0:20" class="chip" [class.used]="isUsed(t.tag)"
                  (click)="tagClicked.emit(t.tag)" [title]="t.count + ' rakipte kullanılıyor'">
            {{ isUsed(t.tag) ? '✓ ' : '' }}{{ t.tag }} %{{ t.usagePct | number:'1.0-0' }}
          </button>
        </div>

        <div class="cam-empty" *ngIf="!snapshot || !snapshot.rows.length">
          {{ isLoading ? 'Canlı rakipler yükleniyor…' : 'Henüz rakip verisi yok. Sorguyu girip “Canlı Rakipleri Çek”e basın veya sağdaki Fiyat Ajanı taramasını çalıştırın.' }}
        </div>

        <div class="cam-table-wrap" *ngIf="snapshot?.rows?.length">
          <table class="cam-table">
            <thead>
              <tr>
                <th>#</th>
                <th>📌 / 🚫</th>
                <th>Görsel &amp; Rakip Başlığı</th>
                <th>Fiyat &amp; Kargo</th>
                <th>Tahm. Aylık Satış / Ciro &amp; Favori</th>
                <th>Rakibin Etiketleri (Tıkla Ekle)</th>
              </tr>
            </thead>
            <tbody>
              <tr *ngFor="let r of snapshot!.rows; let i = index; trackBy: trackRow" [class.excluded]="r.excluded" [class.pinned]="r.pinned">
                <td class="idx">{{ i + 1 }}</td>
                <td class="actions">
                  <button type="button" class="icon" [class.on]="r.pinned" (click)="togglePin.emit(r.listingId)" title="Öncelikli rakip">📌</button>
                  <button type="button" class="icon" [class.on]="r.excluded" (click)="toggleExclude.emit(r.listingId)" title="AI'dan hariç tut">🚫</button>
                </td>
                <td class="title-cell">
                  <img *ngIf="r.imageUrl" [src]="r.imageUrl" alt="" loading="lazy" />
                  <div>
                    <div class="t"><mark>{{ r.title.slice(0, 55) }}</mark>{{ r.title.slice(55) }}</div>
                    <div class="sub">
                      <span *ngIf="r.isBestseller" class="badge">⭐ Bestseller</span>
                      {{ r.shopName }}
                      <a *ngIf="r.listingUrl" [href]="r.listingUrl" target="_blank" rel="noopener noreferrer">↗</a>
                    </div>
                  </div>
                </td>
                <td>
                  <b>\${{ r.priceUsd | number:'1.2-2' }}</b>
                  <div class="sub" *ngIf="r.hasFreeShipping">🚚 Ücretsiz Kargo</div>
                </td>
                <td>
                  <div>{{ r.estimatedMonthlySales | number:'1.0-0' }} satış/ay</div>
                  <div class="sub">\${{ r.estimatedMonthlyRevenue | number:'1.0-0' }} ciro • ❤️ {{ r.favorites | number:'1.0-0' }}</div>
                </td>
                <td class="tags">
                  <button type="button" *ngFor="let tg of r.tags" class="chip mini" [class.used]="isUsed(tg)" (click)="tagClicked.emit(tg)">{{ tg }}</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </ng-container>
    </section>
  `,
  styles: [`
    .cam { border: 1px solid #e0e4ea; border-radius: 10px; padding: 10px 12px; margin: 10px 0; background: #fafbfd; font-size: 12.5px; }
    .cam-head { display: flex; align-items: center; gap: 10px; }
    .cam-title { font-weight: 700; flex: 1; }
    .cam-switch { display: flex; gap: 4px; align-items: center; cursor: pointer; }
    .cam-kpis, .cam-top { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 8px; }
    .pill { background: #eef2ff; border-radius: 12px; padding: 2px 9px; }
    .cam-search { display: flex; gap: 6px; margin-top: 8px; }
    .cam-search input { flex: 1; padding: 6px 8px; border: 1px solid #cdd3dd; border-radius: 6px; }
    .cam-btn { padding: 6px 10px; border: 0; border-radius: 6px; background: #f1641e; color: #fff; cursor: pointer; }
    .cam-btn.ghost { background: transparent; color: #555; border: 1px solid #cdd3dd; }
    .cam-btn:disabled { opacity: .6; cursor: wait; }
    .chip { border: 1px solid #cdd3dd; background: #fff; border-radius: 12px; padding: 2px 8px; cursor: pointer; font-size: 12px; }
    .chip.mini { font-size: 11px; padding: 1px 6px; margin: 1px; }
    .chip.used { background: #dcfce7; border-color: #86efac; }
    .cam-empty { margin-top: 8px; color: #666; }
    .cam-table-wrap { overflow-x: auto; margin-top: 8px; max-height: 420px; overflow-y: auto; }
    .cam-table { width: 100%; border-collapse: collapse; min-width: 760px; }
    .cam-table th, .cam-table td { border-bottom: 1px solid #e8ebf0; padding: 6px; text-align: left; vertical-align: top; }
    .cam-table tr.excluded { opacity: .4; }
    .cam-table tr.pinned { background: #fff8e6; }
    .title-cell { display: flex; gap: 8px; min-width: 260px; }
    .title-cell img { width: 44px; height: 44px; object-fit: cover; border-radius: 6px; }
    .t mark { background: #fff3b0; padding: 0; }
    .sub { color: #666; font-size: 11px; }
    .badge { background: #fde68a; border-radius: 6px; padding: 0 5px; margin-right: 4px; }
    .idx { color: #888; }
    .actions { white-space: nowrap; }
    .icon { border: 0; background: transparent; cursor: pointer; opacity: .45; font-size: 15px; }
    .icon.on { opacity: 1; }
    .tags { max-width: 360px; }
  `]
})
export class CompetitorAiMatrixComponent {
  @Input() enabled = true;
  @Input() isLoading = false;
  @Input() searchKeyword = '';
  @Input() snapshot: CompetitorMarketSnapshot | null = null;
  @Input() currentTags: string[] = [];

  @Output() enabledChange = new EventEmitter<boolean>();
  @Output() searchKeywordChange = new EventEmitter<string>();
  @Output() scanRequested = new EventEmitter<string>();
  @Output() tagClicked = new EventEmitter<string>();
  @Output() togglePin = new EventEmitter<number>();
  @Output() toggleExclude = new EventEmitter<number>();

  collapsed = false;

  get activeCount(): number {
    return (this.snapshot?.rows || []).filter(r => !r.excluded).length;
  }

  get avgMonthlySales(): number {
    const active = (this.snapshot?.rows || []).filter(r => !r.excluded);
    return active.length ? active.reduce((a, r) => a + (r.estimatedMonthlySales || 0), 0) / active.length : 0;
  }

  isUsed(tag: string): boolean {
    const t = (tag || '').toLowerCase();
    return (this.currentTags || []).some(x => (x || '').toLowerCase() === t);
  }

  trackRow = (_: number, r: { listingId: number }) => r.listingId;
}
