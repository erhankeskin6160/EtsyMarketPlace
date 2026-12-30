import { markForCheckOnEmit } from '../../../core/utils/onpush-rx.util';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, Input, OnInit, computed, inject, signal, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { finalize, timeout } from 'rxjs';
import {
  EtsyApiService,
  ListingRefundRiskItemDto,
  ProtectionFixSuggestionDto,
  ReviewRefundIntelligenceSummaryDto
} from '../../../core/services/etsy-api.service';
import { AiSettingsService } from '../../../core/services/ai-settings.service';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-review-refund-tab',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('analytics')],
  template: `
<ng-container *transloco="let t">
  <div class="rr-shell">
    <!-- Top Controls -->
    <div class="rr-toolbar">
      <div>
        <h2 class="rr-title">🛡️ {{ t('analytics.conversion.reviews.title') }}</h2>
        <p class="rr-sub">{{ t('analytics.conversion.reviews.subtitle') }}</p>
      </div>
      <div class="rr-controls">
        <select class="rr-select" [ngModel]="lookbackDays()" (ngModelChange)="onLookbackChange($event)">
          <option [ngValue]="90">{{ t('analytics.conversion.reviews.days90') }}</option>
          <option [ngValue]="180">{{ t('analytics.conversion.reviews.days180') }}</option>
          <option [ngValue]="365">{{ t('analytics.conversion.reviews.days365') }}</option>
        </select>
        <button type="button" class="rr-btn primary" (click)="load()" [disabled]="loading()">
          {{ loading() ? t('analytics.conversion.common.loading') : t('analytics.conversion.reviews.scanBtn') }}
        </button>
      </div>
    </div>

    @if (error()) {
      <div class="rr-alert error">⚠️ {{ error() }}</div>
    }
    @if (toast()) {
      <div class="rr-alert success">{{ toast() }}</div>
    }
    @if (summary()?.warning) {
      <div class="rr-alert warn">ℹ️ {{ summary()?.warning }}</div>
    }

    <!-- KPI Strip -->
    @if (summary(); as s) {
      <div class="rr-kpis">
        <div class="rr-kpi">
          <span class="lbl">{{ t('analytics.conversion.reviews.kpiRating') }}</span>
          <strong class="val emerald">★ {{ s.storeAverageRating.toFixed(2) }}</strong>
          <span class="sub">{{ s.totalReviewCount }} {{ t('analytics.conversion.reviews.reviewsUnit') }}</span>
        </div>
        <div class="rr-kpi">
          <span class="lbl">{{ t('analytics.conversion.reviews.kpiLowRatings') }}</span>
          <strong class="val" [class.danger]="s.lowRatingReviewCount > 0">{{ s.lowRatingReviewCount }}</strong>
          <span class="sub">1–3★</span>
        </div>
        <div class="rr-kpi">
          <span class="lbl">{{ t('analytics.conversion.reviews.kpiRefundLoss') }}</span>
          <strong class="val danger">-₺{{ s.totalRefundLossTry | number:'1.2-2' }}</strong>
          <span class="sub">{{ s.totalRefundedOrders }} {{ t('analytics.conversion.reviews.refundedUnit') }} (\${{ s.totalRefundLossUsd | number:'1.2-2' }})</span>
        </div>
        <div class="rr-kpi">
          <span class="lbl">{{ t('analytics.conversion.reviews.kpiHighRisk') }}</span>
          <strong class="val warn">{{ s.highRiskListingCount }} / {{ s.analyzedListingCount }}</strong>
          <span class="sub">{{ t('analytics.conversion.reviews.highRiskSub') }}</span>
        </div>
      </div>

      <!-- Main Table + Diff Workspace -->
      <div class="rr-grid">
        <div class="rr-list-card">
          <div class="rr-list-head">
            <span>{{ t('analytics.conversion.reviews.listTitle') }} ({{ filteredListings().length }})</span>
            <label class="rr-filter-toggle">
              <input type="checkbox" [checked]="onlyRisky()" (change)="onlyRisky.set($any($event.target).checked)" />
              <span>{{ t('analytics.conversion.reviews.onlyRiskyToggle') }}</span>
            </label>
          </div>

          <div class="rr-table-wrap">
            <table class="rr-table">
              <thead>
                <tr>
                  <th>{{ t('analytics.conversion.reviews.colListing') }}</th>
                  <th class="num">{{ t('analytics.conversion.reviews.colHealth') }}</th>
                  <th class="num">{{ t('analytics.conversion.reviews.colRefunds') }}</th>
                  <th class="num">{{ t('analytics.conversion.reviews.colRating') }}</th>
                  <th>{{ t('analytics.conversion.reviews.colCauses') }}</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (item of filteredListings(); track item.listingId) {
                  <tr [class.selected]="selectedListing()?.listingId === item.listingId" (click)="selectListing(item)">
                    <td>
                      <div class="rr-item-cell">
                        @if (item.thumbnailUrl) {
                          <img [src]="item.thumbnailUrl" alt="" class="rr-thumb" />
                        }
                        <div class="rr-item-meta">
                          <div class="rr-item-title">{{ item.title }}</div>
                          <div class="rr-item-sub">#{{ item.listingId }} · \${{ item.priceUsd | number:'1.2-2' }} · {{ item.views }}👁️</div>
                        </div>
                      </div>
                    </td>
                    <td class="num">
                      <span class="rr-score" [ngClass]="'risk-' + item.riskLevel">{{ item.healthScore }}/100</span>
                    </td>
                    <td class="num">
                      <div [class.danger-txt]="item.refundedOrders > 0">{{ item.refundedOrders }} / {{ item.totalOrders }} (%{{ item.refundRatePct }})</div>
                      @if (item.refundLossTry > 0) {
                        <small class="danger-txt">-₺{{ item.refundLossTry | number:'1.0-0' }}</small>
                      }
                    </td>
                    <td class="num">
                      @if (item.reviewCount > 0) {
                        <span>★ {{ item.averageRating.toFixed(1) }}</span>
                        <small class="muted">({{ item.reviewCount }})</small>
                      } @else {
                        <span class="muted">—</span>
                      }
                    </td>
                    <td>
                      <div class="rr-causes">
                        @for (c of item.detectedRootCauses; track c) {
                          <span class="rr-cause-pill">{{ causeLabel(c) }}</span>
                        }
                        @if (item.detectedRootCauses.length === 0) {
                          <span class="muted">—</span>
                        }
                      </div>
                    </td>
                    <td>
                      <button type="button" class="rr-btn sm" (click)="generateFix(item); $event.stopPropagation()" [disabled]="suggesting()">
                        ✨ {{ t('analytics.conversion.reviews.suggestBtn') }}
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </div>

        <!-- Detail & Preview Diff Panel -->
        <div class="rr-detail-card">
          @if (selectedListing(); as sel) {
            <div class="rr-detail-head">
              <h3>{{ sel.title }}</h3>
              <p class="rr-action-hint">{{ sel.recommendedActionSummary }}</p>
            </div>

            @if (sel.recentReviews.length > 0) {
              <div class="rr-reviews-box">
                <div class="rr-box-title">{{ t('analytics.conversion.reviews.recentReviewsTitle') }}</div>
                @for (rev of sel.recentReviews.slice(0, 4); track rev.transactionId) {
                  <div class="rr-review-row" [class.low]="rev.rating <= 3">
                    <span class="rr-stars">{{ '★'.repeat(rev.rating) }}{{ '☆'.repeat(5 - rev.rating) }}</span>
                    <span class="rr-rev-txt">{{ rev.review || '—' }}</span>
                  </div>
                }
              </div>
            }

            <div class="rr-action-row">
              <button type="button" class="rr-btn primary" (click)="generateFix(sel)" [disabled]="suggesting()">
                {{ suggesting() ? t('analytics.conversion.common.loading') : ('✨ ' + t('analytics.conversion.reviews.generateDiffBtn')) }}
              </button>
            </div>

            @if (suggestion(); as sug) {
              <div class="rr-diff-panel">
                <div class="rr-diff-meta">
                  <span class="rr-ai-badge">{{ sug.usedAi ? ('AI: ' + sug.modelUsed) : t('analytics.conversion.reviews.templateBadge') }}</span>
                  <span>{{ sug.rationale }}</span>
                </div>

                <label class="rr-field-lbl">{{ t('analytics.conversion.reviews.addedBlockLabel') }}</label>
                <div class="rr-added-preview">{{ sug.suggestedProtectionBlock }}</div>

                <div class="rr-diff-split">
                  <div>
                    <label class="rr-field-lbl">{{ t('analytics.conversion.reviews.oldDescLabel') }}</label>
                    <textarea class="rr-textarea readonly" [value]="sug.originalDescription" readonly rows="6"></textarea>
                  </div>
                  <div>
                    <label class="rr-field-lbl">{{ t('analytics.conversion.reviews.newDescLabel') }}</label>
                    <textarea class="rr-textarea" [(ngModel)]="editableDescription" rows="6"></textarea>
                  </div>
                </div>

                <!-- Optional Shipping Profile / Readiness State Update -->
                <div class="rr-profiles-row">
                  @if (summary()!.shippingProfiles.length > 0) {
                    <div>
                      <label class="rr-field-lbl">{{ t('analytics.conversion.reviews.shippingProfileLabel') }}</label>
                      <select class="rr-select full" [(ngModel)]="selectedShippingProfileId">
                        <option [ngValue]="null">{{ t('analytics.conversion.reviews.keepCurrentOption') }}</option>
                        @for (p of summary()!.shippingProfiles; track p.shippingProfileId) {
                          <option [ngValue]="p.shippingProfileId">{{ p.title }} ({{ p.minProcessingDays }}-{{ p.maxProcessingDays }}d)</option>
                        }
                      </select>
                      @if (sug.suggestedShippingProfileReason) {
                        <small class="rr-hint-warn">{{ sug.suggestedShippingProfileReason }}</small>
                      }
                    </div>
                  }
                  @if (summary()!.readinessStates.length > 0) {
                    <div>
                      <label class="rr-field-lbl">{{ t('analytics.conversion.reviews.readinessLabel') }}</label>
                      <select class="rr-select full" [(ngModel)]="selectedReadinessStateId">
                        <option [ngValue]="null">{{ t('analytics.conversion.reviews.keepCurrentOption') }}</option>
                        @for (rs of summary()!.readinessStates; track rs.readinessStateId) {
                          <option [ngValue]="rs.readinessStateId">{{ rs.readinessState }} ({{ rs.minProcessingTime }}-{{ rs.maxProcessingTime }} {{ rs.processingTimeUnit }})</option>
                        }
                      </select>
                      @if (sug.suggestedReadinessStateReason) {
                        <small class="rr-hint-warn">{{ sug.suggestedReadinessStateReason }}</small>
                      }
                    </div>
                  }
                </div>

                <div class="rr-apply-bar">
                  <button type="button" class="rr-btn success" (click)="applyFix()" [disabled]="applying()">
                    {{ applying() ? t('analytics.conversion.common.loading') : ('✅ ' + t('analytics.conversion.reviews.applyEtsyBtn')) }}
                  </button>
                </div>
              </div>
            }
          } @else {
            <div class="rr-empty-detail">{{ t('analytics.conversion.reviews.selectHint') }}</div>
          }
        </div>
      </div>
    } @else if (loading()) {
      <div class="rr-empty-detail">⏳ {{ t('analytics.conversion.reviews.scanningHint') }}</div>
    }
  </div>
</ng-container>
  `,
  styles: [`
    .rr-shell { display: flex; flex-direction: column; gap: 16px; color: var(--text-secondary); }
    .rr-toolbar { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; padding: 14px 18px; background: var(--bg-surface); border: 1px solid rgba(99,102,241,0.3); border-radius: 12px; }
    .rr-title { margin: 0; font-size: 1.1rem; font-weight: 800; color: var(--text-primary); }
    .rr-sub { margin: 4px 0 0; font-size: 0.8rem; color: var(--text-muted); }
    .rr-controls { display: flex; gap: 10px; align-items: center; }
    .rr-select { background: var(--bg-input); border: 1px solid var(--border-subtle); color: var(--text-secondary); padding: 7px 10px; border-radius: 8px; font-size: 0.82rem; }
    .rr-select.full { width: 100%; }
    .rr-btn { padding: 8px 14px; border-radius: 8px; border: 1px solid var(--border-subtle); background: var(--bg-surface-subtle); color: var(--text-secondary); font-weight: 700; font-size: 0.8rem; cursor: pointer; }
    .rr-btn.primary { background: var(--accent-brand); border-color: #818cf8; color: #fff; }
    .rr-btn.success { background: linear-gradient(135deg, #10b981, #059669); border-color: #34d399; color: #fff; }
    .rr-btn.sm { padding: 5px 10px; font-size: 0.74rem; }
    .rr-btn:disabled { opacity: 0.55; cursor: not-allowed; }
    .rr-alert { padding: 10px 14px; border-radius: 8px; font-size: 0.82rem; font-weight: 600; }
    .rr-alert.error { background: rgba(239,68,68,0.15); border: 1px solid rgba(239,68,68,0.4); color: #fca5a5; }
    .rr-alert.success { background: rgba(16,185,129,0.15); border: 1px solid rgba(16,185,129,0.4); color: #6ee7b7; }
    .rr-alert.warn { background: rgba(245,158,11,0.15); border: 1px solid rgba(245,158,11,0.4); color: #fde68a; }
    .rr-kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 12px; }
    .rr-kpi { background: var(--bg-surface); border: 1px solid var(--border-subtle); border-radius: 10px; padding: 12px 14px; display: flex; flex-direction: column; gap: 4px; }
    .rr-kpi .lbl { font-size: 0.7rem; color: var(--text-muted); text-transform: uppercase; font-weight: 700; }
    .rr-kpi .val { font-size: 1.25rem; font-weight: 800; color: var(--text-primary); }
    .rr-kpi .val.emerald { color: var(--status-success); }
    .rr-kpi .val.danger { color: var(--status-danger); }
    .rr-kpi .val.warn { color: var(--status-warning); }
    .rr-kpi .sub { font-size: 0.74rem; color: var(--text-muted); }
    .rr-grid { display: grid; grid-template-columns: 1.15fr 1fr; gap: 16px; align-items: start; }
    @media (max-width: 1100px) { .rr-grid { grid-template-columns: 1fr; } }
    .rr-list-card, .rr-detail-card { background: var(--bg-surface); border: 1px solid var(--border-subtle); border-radius: 12px; padding: 14px; }
    .rr-list-head { display: flex; justify-content: space-between; align-items: center; margin-bottom: 10px; font-weight: 700; font-size: 0.86rem; }
    .rr-filter-toggle { display: inline-flex; gap: 6px; align-items: center; font-size: 0.76rem; color: var(--text-secondary); cursor: pointer; }
    .rr-table-wrap { overflow-x: auto; max-height: 540px; overflow-y: auto; }
    .rr-table { width: 100%; border-collapse: collapse; font-size: 0.78rem; }
    .rr-table th { text-align: left; padding: 8px; color: var(--text-muted); border-bottom: 1px solid var(--border-subtle); font-size: 0.7rem; text-transform: uppercase; }
    .rr-table td { padding: 8px; border-bottom: 1px solid rgba(51,65,85,0.45); vertical-align: middle; }
    .rr-table tr { cursor: pointer; }
    .rr-table tr:hover { background: rgba(99,102,241,0.08); }
    .rr-table tr.selected { background: rgba(99,102,241,0.16); }
    .num { text-align: right; white-space: nowrap; }
    .rr-item-cell { display: flex; gap: 8px; align-items: center; }
    .rr-thumb { width: 38px; height: 38px; border-radius: 6px; object-fit: cover; flex-shrink: 0; }
    .rr-item-title { font-weight: 600; color: var(--text-primary); max-width: 220px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .rr-item-sub { font-size: 0.7rem; color: var(--text-muted); }
    .rr-score { padding: 3px 8px; border-radius: 999px; font-weight: 800; font-size: 0.72rem; }
    .rr-score.risk-high { background: rgba(239,68,68,0.2); color: #fca5a5; border: 1px solid rgba(239,68,68,0.45); }
    .rr-score.risk-medium { background: rgba(245,158,11,0.2); color: #fde68a; border: 1px solid rgba(245,158,11,0.45); }
    .rr-score.risk-low { background: rgba(16,185,129,0.2); color: #6ee7b7; border: 1px solid rgba(16,185,129,0.45); }
    .danger-txt { color: var(--status-danger); }
    .muted { color: var(--text-muted); }
    .rr-causes { display: flex; flex-wrap: wrap; gap: 4px; }
    .rr-cause-pill { font-size: 0.68rem; padding: 2px 6px; border-radius: 4px; background: rgba(239,68,68,0.16); color: #fecaca; border: 1px solid rgba(239,68,68,0.3); }
    .rr-detail-head h3 { margin: 0 0 6px; font-size: 0.95rem; color: var(--text-primary); }
    .rr-action-hint { margin: 0 0 12px; font-size: 0.8rem; color: var(--status-warning); }
    .rr-reviews-box { background: var(--bg-surface-subtle); border: 1px solid var(--border-subtle); border-radius: 8px; padding: 10px; margin-bottom: 12px; }
    .rr-box-title { font-size: 0.74rem; font-weight: 700; color: var(--text-muted); margin-bottom: 6px; text-transform: uppercase; }
    .rr-review-row { font-size: 0.78rem; padding: 5px 0; border-bottom: 1px solid rgba(51,65,85,0.4); display: flex; gap: 8px; }
    .rr-review-row.low { color: #fecaca; }
    .rr-stars { color: var(--status-warning); flex-shrink: 0; }
    .rr-action-row { margin-bottom: 12px; }
    .rr-diff-panel { display: flex; flex-direction: column; gap: 10px; border-top: 1px solid var(--border-subtle); padding-top: 12px; }
    .rr-diff-meta { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; font-size: 0.78rem; color: var(--text-secondary); }
    .rr-ai-badge { background: rgba(99,102,241,0.22); border: 1px solid #818cf8; color: #c7d2fe; padding: 2px 8px; border-radius: 999px; font-size: 0.7rem; font-weight: 700; }
    .rr-field-lbl { display: block; font-size: 0.72rem; font-weight: 700; color: var(--text-muted); margin-bottom: 4px; text-transform: uppercase; }
    .rr-added-preview { white-space: pre-wrap; background: rgba(16,185,129,0.1); border: 1px solid rgba(16,185,129,0.35); color: #a7f3d0; padding: 10px; border-radius: 8px; font-size: 0.78rem; }
    .rr-diff-split { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; }
    .rr-textarea { width: 100%; background: var(--bg-canvas); border: 1px solid var(--border-subtle); color: var(--text-secondary); border-radius: 8px; padding: 8px; font-size: 0.76rem; font-family: inherit; resize: vertical; }
    .rr-textarea.readonly { opacity: 0.75; }
    .rr-profiles-row { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; }
    .rr-hint-warn { display: block; margin-top: 4px; color: var(--status-warning); font-size: 0.72rem; }
    .rr-apply-bar { display: flex; justify-content: flex-end; margin-top: 4px; }
    .rr-empty-detail { padding: 32px; text-align: center; color: var(--text-muted); font-size: 0.85rem; }
  `]
})
export class ReviewRefundTabComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly aiSettings = inject(AiSettingsService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  @Input() shopId = '';

  readonly lookbackDays = signal(180);
  readonly loading = signal(false);
  readonly suggesting = signal(false);
  readonly applying = signal(false);
  readonly onlyRisky = signal(false);
  readonly error = signal<string | null>(null);
  readonly toast = signal<string | null>(null);
  readonly summary = signal<ReviewRefundIntelligenceSummaryDto | null>(null);
  readonly selectedListing = signal<ListingRefundRiskItemDto | null>(null);
  readonly suggestion = signal<ProtectionFixSuggestionDto | null>(null);

  editableDescription = '';
  selectedShippingProfileId: number | null = null;
  selectedReadinessStateId: number | null = null;

  readonly filteredListings = computed(() => {
    const list = this.summary()?.listings ?? [];
    if (!this.onlyRisky()) return list;
    return list.filter(x => x.riskLevel !== 'low' || x.refundedOrders > 0 || x.lowRatingCount > 0);
  });

  ngOnInit(): void {
    this.load();
  }

  onLookbackChange(days: number): void {
    this.lookbackDays.set(Number(days) || 180);
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.etsyApi
      .getReviewRefundIntelligence(this.lookbackDays(), 60, this.shopId || undefined)
      .pipe(
        timeout(45000),
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.summary.set(res);
          if (res.listings.length > 0 && !this.selectedListing()) {
            this.selectedListing.set(res.listings[0]);
          }
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.reviews.loadError'));
        }
      });
  }

  selectListing(item: ListingRefundRiskItemDto): void {
    this.selectedListing.set(item);
    this.suggestion.set(null);
    this.editableDescription = '';
    this.selectedShippingProfileId = null;
    this.selectedReadinessStateId = null;
  }

  generateFix(item: ListingRefundRiskItemDto): void {
    this.selectListing(item);
    this.suggesting.set(true);
    this.error.set(null);
    this.toast.set(null);

    const settings = this.aiSettings.settings();
    const lowSamples = item.recentReviews.filter(r => r.rating <= 3 && r.review).map(r => r.review);

    this.etsyApi
      .suggestListingProtectionFix(item.listingId, {
        shopId: this.shopId || undefined,
        title: item.title,
        currentDescription: item.description,
        detectedRootCauses: item.detectedRootCauses,
        lowRatingReviewSamples: lowSamples,
        currentShippingProfileId: item.shippingProfileId,
        currentReadinessStateId: item.readinessStateId,
        apiKey: (settings.geminiApiKey || '').trim() || undefined,
        model: settings.geminiModel || undefined
      })
      .pipe(
        timeout(35000),
        finalize(() => this.suggesting.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: sug => {
          this.suggestion.set(sug);
          this.editableDescription = sug.proposedFullDescription;
          this.selectedShippingProfileId = sug.suggestedShippingProfileId ?? null;
          this.selectedReadinessStateId = sug.suggestedReadinessStateId ?? null;
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.reviews.suggestError'));
        }
      });
  }

  applyFix(): void {
    const sel = this.selectedListing();
    if (!sel) return;
    this.applying.set(true);
    this.error.set(null);
    this.toast.set(null);

    this.etsyApi
      .applyListingProtectionFix(sel.listingId, {
        shopId: this.shopId || undefined,
        newDescription: this.editableDescription?.trim() || null,
        shippingProfileId: this.selectedShippingProfileId,
        readinessStateId: this.selectedReadinessStateId
      })
      .pipe(
        timeout(30000),
        finalize(() => this.applying.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: () => {
          this.toast.set(this.transloco.translate('analytics.conversion.reviews.applySuccess', { id: sel.listingId }));
          sel.description = this.editableDescription;
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.reviews.applyError'));
        }
      });
  }

  causeLabel(code: string): string {
    return this.transloco.translate(`analytics.conversion.causes.${code}`);
  }
}
