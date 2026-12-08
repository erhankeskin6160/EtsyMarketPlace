import {
  AfterViewInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  ElementRef,
  EventEmitter,
  Input,
  OnChanges,
  OnDestroy,
  Output,
  SimpleChanges,
  ViewChild,
  inject
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, provideTranslocoScope } from '@jsverse/transloco';
import gsap from 'gsap';
import { CompetitorMarketSnapshot } from '../../../core/services/competitor-seo-intelligence.service';

/**
 * Live Competitor-Grounded AI Feed — Right-edge vertical bar + GSAP animated drawer with full competitor matrix.
 * Renders only real live data; never fabricates mock rows.
 */
@Component({
  selector: 'app-competitor-ai-matrix',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('listings')],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <!-- RIGHT-EDGE COMPETITOR AI TRIGGER BAR -->
      <button
        #edgeTrigger
        type="button"
        id="competitorAiEdgeTriggerBtn"
        class="cam-edge-trigger notranslate"
        [class.is-open]="isOpen"
        [class.is-disabled]="!enabled"
        [class.is-loading]="isLoading"
        translate="no"
        (click)="toggleDrawer()"
        (mouseenter)="onEdgeMouseEnter()"
        (mouseleave)="onEdgeMouseLeave()"
        [attr.aria-expanded]="isOpen"
        [title]="t('listings.competitorMatrix.edgeTitle')">
        <span class="cam-edge-icon">{{ isLoading ? '⏳' : '📊' }}</span>
        <span class="cam-edge-label">{{ t('listings.competitorMatrix.edgeLabel') }}</span>
        <span class="cam-edge-badge" [class.off]="!enabled">
          {{ !enabled ? t('listings.competitorMatrix.edgePassive') : (activeCount > 0 ? activeCount : t('listings.competitorMatrix.edgeAi')) }}
        </span>
      </button>

      <!-- BACKDROP BLUR OVERLAY -->
      <div
        #backdropEl
        class="cam-backdrop"
        [class.visible]="isVisible"
        (click)="requestClose()">
      </div>

      <!-- GSAP SLIDE-OUT COMPETITOR MATRIX DRAWER -->
      <aside
        #drawerEl
        class="cam-drawer notranslate"
        [class.visible]="isVisible"
        translate="no"
        [attr.aria-label]="t('listings.competitorMatrix.panelAria')"
        (click)="$event.stopPropagation()">

        <header class="cam-head">
          <div class="cam-head-left">
            <span class="cam-head-icon">📊</span>
            <div>
              <h3 class="cam-title">{{ t('listings.competitorMatrix.title') }}</h3>
              <p class="cam-sub">{{ t('listings.competitorMatrix.subtitle') }}</p>
            </div>
          </div>
          <div class="cam-head-right">
            <label class="cam-switch" [title]="t('listings.competitorMatrix.toggleTitle')">
              <input type="checkbox" [ngModel]="enabled" (ngModelChange)="enabledChange.emit($event)" />
              <span class="cam-switch-track"><span class="cam-switch-thumb"></span></span>
              <span class="cam-switch-text">{{ enabled ? t('listings.competitorMatrix.aiActive') : t('listings.competitorMatrix.aiPassive') }}</span>
            </label>
            <button type="button" class="cam-close-btn" (click)="requestClose()" [attr.aria-label]="t('listings.competitorMatrix.closeAria')">✕</button>
          </div>
        </header>

        <div class="cam-body">
          <!-- SEARCH & LIVE SCAN BAR -->
          <div class="cam-search-bar">
            <input
              type="text"
              class="cam-search-input"
              [ngModel]="searchKeyword"
              (ngModelChange)="searchKeywordChange.emit($event)"
              [placeholder]="t('listings.competitorMatrix.searchPlaceholder')"
              (keyup.enter)="scanRequested.emit(searchKeyword)" />
            <button
              type="button"
              class="cam-scan-btn"
              [disabled]="isLoading"
              (click)="scanRequested.emit(searchKeyword)">
              {{ isLoading ? t('listings.competitorMatrix.scanningBtn') : t('listings.competitorMatrix.scanBtn') }}
            </button>
          </div>

          <!-- KPI SUMMARY PILLS (INCLUDING AVG MONTHLY SALES) -->
          <div class="cam-kpis" *ngIf="snapshot">
            <span class="cam-pill cam-anim-kpi">
              <span class="k-lbl">{{ t('listings.competitorMatrix.kpiActiveCompetitors') }}</span>
              <b class="k-val">{{ activeCount }}</b>
            </span>
            <span class="cam-pill cam-anim-kpi">
              <span class="k-lbl">{{ t('listings.competitorMatrix.kpiMedianPrice') }}</span>
              <b class="k-val emerald">\${{ snapshot.medianPriceUsd | number:'1.2-2' }}</b>
            </span>
            <span class="cam-pill cam-anim-kpi">
              <span class="k-lbl">{{ t('listings.competitorMatrix.kpiAvgMonthlySales') }}</span>
              <b class="k-val sky">{{ averageMonthlySales | number:'1.0-1' }}{{ t('listings.competitorMatrix.perMonthSuffix') }}</b>
            </span>
            <span class="cam-pill cam-anim-kpi">
              <span class="k-lbl">{{ t('listings.competitorMatrix.kpiFreeShipping') }}</span>
              <b class="k-val amber">{{ snapshot.freeShippingRatioPct | number:'1.0-0' }}%</b>
            </span>
            <span class="cam-pill cam-anim-kpi">
              <span class="k-lbl">{{ t('listings.competitorMatrix.kpiOpportunityScore') }}</span>
              <b class="k-val violet">{{ snapshot.opportunityScore | number:'1.0-0' }}/100</b>
            </span>
          </div>

          <!-- MARKET LEADER TAG FREQUENCY STRIP (TOPTAGS) -->
          <section class="cam-section" *ngIf="snapshot?.topTags?.length">
            <div class="cam-sec-head">
              <span>{{ t('listings.competitorMatrix.topTagsHeading') }}</span>
              <span class="cam-tag-quota">{{ t('listings.competitorMatrix.selectedTagsQuota', { count: currentTags.length || 0 }) }}</span>
            </div>
            <div class="cam-top-tags">
              <button
                type="button"
                *ngFor="let tagItem of snapshot!.topTags | slice:0:20"
                class="cam-chip cam-anim-chip"
                [class.used]="isUsed(tagItem.tag)"
                (click)="onChipClick($event, tagItem.tag)"
                [title]="t('listings.competitorMatrix.usedByCompetitorsTitle', { count: tagItem.count })">
                <span *ngIf="isUsed(tagItem.tag)" class="check-mark">✓</span>
                <span>{{ tagItem.tag }}</span>
                <span class="chip-pct">{{ tagItem.usagePct | number:'1.0-0' }}%</span>
              </button>
            </div>
          </section>

          <!-- EMPTY STATE -->
          <div class="cam-empty" *ngIf="!snapshot || !snapshot.rows.length">
            <div class="cam-empty-icon">{{ isLoading ? '⏳' : '🛰️' }}</div>
            <div class="cam-empty-title">
              {{ isLoading ? t('listings.competitorMatrix.emptyLoadingTitle') : t('listings.competitorMatrix.emptyIdleTitle') }}
            </div>
            <p class="cam-empty-sub" *ngIf="!isLoading">
              {{ t('listings.competitorMatrix.emptyIdleDescPrefix') }}
              <b>{{ t('listings.competitorMatrix.emptyIdleDescAction') }}</b>
              {{ t('listings.competitorMatrix.emptyIdleDescSuffix') }}
            </p>
          </div>

          <!-- FULL DETAILED COMPETITOR TABLE (# / STATUS COLUMN INCLUDED) -->
          <div class="cam-table-wrap" *ngIf="snapshot?.rows?.length">
            <table class="cam-table">
              <thead>
                <tr>
                  <th class="col-idx">{{ t('listings.competitorMatrix.colIndexStatus') }}</th>
                  <th class="col-title">{{ t('listings.competitorMatrix.colImageTitle') }}</th>
                  <th class="col-price">{{ t('listings.competitorMatrix.colPriceShipping') }}</th>
                  <th class="col-sales">{{ t('listings.competitorMatrix.colSalesRevenue') }}</th>
                  <th class="col-tags">{{ t('listings.competitorMatrix.colTags') }}</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  *ngFor="let r of snapshot!.rows; let i = index; trackBy: trackRow"
                  class="cam-anim-row"
                  [class.excluded]="r.excluded"
                  [class.pinned]="r.pinned">
                  <td class="col-idx">
                    <div class="idx-wrap">
                      <span class="row-num">#{{ i + 1 }}</span>
                      <div class="row-actions">
                        <button
                          type="button"
                          class="act-btn"
                          [class.on-pin]="r.pinned"
                          (click)="togglePin.emit(r.listingId)"
                          [title]="t('listings.competitorMatrix.pinTitle')">📌</button>
                        <button
                          type="button"
                          class="act-btn"
                          [class.on-exc]="r.excluded"
                          (click)="toggleExclude.emit(r.listingId)"
                          [title]="t('listings.competitorMatrix.excludeTitle')">🚫</button>
                      </div>
                    </div>
                  </td>
                  <td class="col-title">
                    <div class="title-cell">
                      <img *ngIf="r.imageUrl" [src]="r.imageUrl" alt="" loading="lazy" />
                      <div class="title-body">
                        <div class="t-text">
                          <mark class="t-hook">{{ r.title.slice(0, 55) }}</mark><span>{{ r.title.slice(55) }}</span>
                        </div>
                        <div class="t-meta">
                          <span *ngIf="r.isBestseller" class="bestseller-badge">{{ t('listings.competitorMatrix.bestsellerBadge') }}</span>
                          <span class="shop-name">{{ r.shopName || t('listings.competitorMatrix.defaultShopName') }}</span>
                          <a *ngIf="r.listingUrl" class="ext-link" [href]="r.listingUrl" target="_blank" rel="noopener noreferrer" [title]="t('listings.competitorMatrix.openEtsyTitle')">Etsy ↗</a>
                        </div>
                      </div>
                    </div>
                  </td>
                  <td class="col-price">
                    <div class="price-val">\${{ r.priceUsd | number:'1.2-2' }}</div>
                    <div class="ship-badge free" *ngIf="r.hasFreeShipping">{{ t('listings.competitorMatrix.freeShippingBadge') }}</div>
                    <div class="ship-badge paid" *ngIf="!r.hasFreeShipping">{{ t('listings.competitorMatrix.paidShippingBadge') }}</div>
                  </td>
                  <td class="col-sales">
                    <div class="sales-main">{{ t('listings.competitorMatrix.salesPerMonth', { count: (r.estimatedMonthlySales | number:'1.0-0') }) }}</div>
                    <div class="sales-rev">{{ t('listings.competitorMatrix.revenuePerMonth', { amount: (r.estimatedMonthlyRevenue | number:'1.0-0') }) }}</div>
                    <div class="sales-fav">{{ t('listings.competitorMatrix.favoritesCount', { count: (r.favorites | number:'1.0-0') }) }}</div>
                  </td>
                  <td class="col-tags">
                    <div class="row-tags-grid" *ngIf="r.tags.length; else noTagsTpl">
                      <button
                        type="button"
                        *ngFor="let tg of r.tags"
                        class="cam-chip mini"
                        [class.used]="isUsed(tg)"
                        (click)="onChipClick($event, tg)">
                        {{ isUsed(tg) ? '✓ ' : '' }}{{ tg }}
                      </button>
                    </div>
                    <ng-template #noTagsTpl>
                      <span class="no-tags-hint">{{ t('listings.competitorMatrix.noTagsHint') }}</span>
                    </ng-template>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </aside>
    </ng-container>
  `,
  styles: [`
    /* SAĞ KENAR TETİKLEYİCİ ÇUBUĞU (KARGO ÇUBUĞUNUN ÜSTÜNDE) */
    .cam-edge-trigger {
      position: fixed;
      right: 0;
      top: calc(50% - 142px);
      transform: translateY(-50%);
      z-index: 1041;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 6px;
      padding: 12px 9px;
      background: linear-gradient(180deg, #0f172a 0%, #1e1b4b 100%);
      border: 1px solid rgba(99, 102, 241, 0.65);
      border-right: none;
      border-radius: 12px 0 0 12px;
      color: #f8fafc;
      cursor: pointer;
      box-shadow: -4px 6px 22px rgba(0, 0, 0, 0.5);
      will-change: transform;
    }
    .cam-edge-trigger.is-open {
      border-color: #10b981;
      background: linear-gradient(180deg, #064e3b 0%, #0f172a 100%);
    }
    .cam-edge-trigger.is-disabled {
      opacity: 0.72;
      border-color: rgba(148, 163, 184, 0.45);
    }
    .cam-edge-trigger.is-loading {
      border-color: #38bdf8;
    }
    .cam-edge-icon {
      font-size: 1.15rem;
      line-height: 1;
    }
    .cam-edge-label {
      writing-mode: vertical-rl;
      text-orientation: mixed;
      font-size: 0.7rem;
      font-weight: 800;
      letter-spacing: 0.1em;
      color: #c7d2fe;
    }
    .cam-edge-badge {
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      font-size: 0.65rem;
      font-weight: 700;
      background: rgba(99, 102, 241, 0.28);
      color: #a5b4fc;
      border: 1px solid rgba(129, 140, 248, 0.5);
      padding: 2px 5px;
      border-radius: 6px;
    }
    .cam-edge-badge.off {
      background: rgba(100, 116, 139, 0.25);
      color: #94a3b8;
      border-color: rgba(148, 163, 184, 0.35);
    }

    /* BACKDROP */
    .cam-backdrop {
      position: fixed;
      inset: 0;
      background: rgba(2, 6, 23, 0.72);
      backdrop-filter: blur(4px);
      z-index: 1052;
      opacity: 0;
      pointer-events: none;
      visibility: hidden;
    }
    .cam-backdrop.visible {
      pointer-events: auto;
      visibility: visible;
    }

    /* SAĞDAN KAYAR DARK-THEME ÇEKMECE PANELİ */
    .cam-drawer {
      position: fixed;
      top: 0;
      right: 0;
      height: 100vh;
      width: min(1040px, 95vw);
      background: #0b1120;
      border-left: 1px solid rgba(99, 102, 241, 0.4);
      box-shadow: -16px 0 48px rgba(0, 0, 0, 0.72);
      z-index: 1062;
      display: flex;
      flex-direction: column;
      color: #e2e8f0;
      font-size: 12.5px;
      visibility: hidden;
      pointer-events: none;
      will-change: transform;
    }
    .cam-drawer.visible {
      visibility: visible;
      pointer-events: auto;
    }

    /* HEADER */
    .cam-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      padding: 14px 18px;
      background: linear-gradient(90deg, #111827 0%, #172038 100%);
      border-bottom: 1px solid #1e293b;
      flex-shrink: 0;
    }
    .cam-head-left {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .cam-head-icon {
      font-size: 1.45rem;
    }
    .cam-title {
      margin: 0;
      font-size: 0.98rem;
      font-weight: 700;
      color: #f8fafc;
    }
    .cam-sub {
      margin: 2px 0 0;
      font-size: 0.72rem;
      color: #94a3b8;
    }
    .cam-head-right {
      display: flex;
      align-items: center;
      gap: 12px;
    }

    /* TOGGLE SWITCH */
    .cam-switch {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      cursor: pointer;
      user-select: none;
      background: rgba(30, 41, 59, 0.85);
      border: 1px solid #334155;
      border-radius: 999px;
      padding: 4px 10px 4px 6px;
    }
    .cam-switch input {
      display: none;
    }
    .cam-switch-track {
      width: 32px;
      height: 18px;
      border-radius: 999px;
      background: #475569;
      position: relative;
      transition: background 0.2s ease;
    }
    .cam-switch-thumb {
      position: absolute;
      top: 2px;
      left: 2px;
      width: 14px;
      height: 14px;
      border-radius: 50%;
      background: #f8fafc;
      transition: transform 0.2s ease;
    }
    .cam-switch input:checked + .cam-switch-track {
      background: #10b981;
    }
    .cam-switch input:checked + .cam-switch-track .cam-switch-thumb {
      transform: translateX(14px);
    }
    .cam-switch-text {
      font-size: 0.74rem;
      font-weight: 700;
      color: #e2e8f0;
    }

    .cam-close-btn {
      width: 32px;
      height: 32px;
      border-radius: 8px;
      border: 1px solid #334155;
      background: rgba(15, 23, 42, 0.8);
      color: #cbd5e1;
      font-size: 0.95rem;
      cursor: pointer;
      transition: background 0.15s, color 0.15s, border-color 0.15s;
    }
    .cam-close-btn:hover {
      background: rgba(239, 68, 68, 0.2);
      border-color: rgba(239, 68, 68, 0.5);
      color: #fecaca;
    }

    /* BODY */
    .cam-body {
      flex: 1;
      overflow-y: auto;
      padding: 14px 18px 24px;
      display: flex;
      flex-direction: column;
      gap: 12px;
    }

    /* SEARCH BAR */
    .cam-search-bar {
      display: flex;
      gap: 8px;
    }
    .cam-search-input {
      flex: 1;
      padding: 9px 12px;
      border-radius: 8px;
      border: 1px solid #334155;
      background: #0f172a;
      color: #f8fafc;
      font-size: 0.84rem;
      outline: none;
    }
    .cam-search-input:focus {
      border-color: #818cf8;
      box-shadow: 0 0 0 2px rgba(99, 102, 241, 0.25);
    }
    .cam-scan-btn {
      padding: 9px 16px;
      border: none;
      border-radius: 8px;
      background: linear-gradient(135deg, #f97316, #ea580c);
      color: #fff;
      font-weight: 700;
      font-size: 0.82rem;
      cursor: pointer;
      white-space: nowrap;
      transition: filter 0.15s;
    }
    .cam-scan-btn:hover:not(:disabled) {
      filter: brightness(1.1);
    }
    .cam-scan-btn:disabled {
      opacity: 0.6;
      cursor: wait;
    }

    /* KPI STRIP */
    .cam-kpis {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(138px, 1fr));
      gap: 8px;
    }
    .cam-pill {
      display: flex;
      flex-direction: column;
      gap: 2px;
      padding: 8px 11px;
      border-radius: 9px;
      background: rgba(15, 23, 42, 0.9);
      border: 1px solid #1e293b;
    }
    .k-lbl {
      font-size: 0.69rem;
      color: #94a3b8;
      text-transform: uppercase;
      letter-spacing: 0.04em;
    }
    .k-val {
      font-size: 0.95rem;
      font-weight: 800;
      color: #f8fafc;
    }
    .k-val.emerald { color: #34d399; }
    .k-val.sky { color: #38bdf8; }
    .k-val.amber { color: #fbbf24; }
    .k-val.violet { color: #a78bfa; }

    /* TOP TAGS SECTION */
    .cam-section {
      background: rgba(15, 23, 42, 0.85);
      border: 1px solid #1e293b;
      border-radius: 10px;
      padding: 10px 12px;
    }
    .cam-sec-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      font-size: 0.76rem;
      font-weight: 700;
      color: #cbd5e1;
      margin-bottom: 8px;
    }
    .cam-tag-quota {
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      color: #34d399;
      background: rgba(16, 185, 129, 0.14);
      border: 1px solid rgba(16, 185, 129, 0.35);
      padding: 2px 7px;
      border-radius: 999px;
      font-size: 0.7rem;
    }
    .cam-top-tags {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .cam-chip {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      border: 1px solid #334155;
      background: #111827;
      color: #e2e8f0;
      border-radius: 999px;
      padding: 4px 10px;
      cursor: pointer;
      font-size: 0.75rem;
      transition: border-color 0.15s, background 0.15s;
    }
    .cam-chip:hover {
      border-color: #818cf8;
      background: rgba(99, 102, 241, 0.18);
    }
    .cam-chip.used {
      background: rgba(16, 185, 129, 0.18);
      border-color: rgba(16, 185, 129, 0.6);
      color: #6ee7b7;
    }
    .cam-chip.mini {
      font-size: 0.69rem;
      padding: 2px 7px;
      border-radius: 6px;
    }
    .check-mark {
      color: #34d399;
      font-weight: 800;
    }
    .chip-pct {
      font-size: 0.68rem;
      color: #94a3b8;
    }

    /* EMPTY STATE */
    .cam-empty {
      padding: 36px 20px;
      text-align: center;
      background: rgba(15, 23, 42, 0.65);
      border: 1px dashed #334155;
      border-radius: 12px;
    }
    .cam-empty-icon {
      font-size: 2rem;
      margin-bottom: 6px;
    }
    .cam-empty-title {
      font-weight: 700;
      font-size: 0.92rem;
      color: #f8fafc;
    }
    .cam-empty-sub {
      margin: 6px auto 0;
      max-width: 520px;
      color: #94a3b8;
      font-size: 0.78rem;
      line-height: 1.5;
    }

    /* TABLE */
    .cam-table-wrap {
      overflow-x: auto;
      border: 1px solid #1e293b;
      border-radius: 10px;
      background: rgba(15, 23, 42, 0.85);
    }
    .cam-table {
      width: 100%;
      border-collapse: collapse;
      min-width: 860px;
    }
    .cam-table thead th {
      position: sticky;
      top: 0;
      z-index: 2;
      background: #111827;
      color: #94a3b8;
      font-size: 0.71rem;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      padding: 9px 8px;
      border-bottom: 1px solid #1e293b;
      text-align: left;
    }
    .cam-table td {
      padding: 9px 8px;
      border-bottom: 1px solid rgba(30, 41, 59, 0.85);
      vertical-align: top;
      color: #e2e8f0;
    }
    .cam-table tbody tr:hover {
      background: rgba(30, 41, 59, 0.45);
    }
    .cam-table tbody tr.pinned {
      background: rgba(245, 158, 11, 0.1);
      box-shadow: inset 3px 0 0 #f59e0b;
    }
    .cam-table tbody tr.excluded {
      opacity: 0.38;
      background: rgba(15, 23, 42, 0.4);
    }

    .col-idx {
      width: 82px;
      white-space: nowrap;
    }
    .idx-wrap {
      display: flex;
      flex-direction: column;
      gap: 4px;
      align-items: flex-start;
    }
    .row-num {
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      font-size: 0.72rem;
      font-weight: 700;
      color: #94a3b8;
      background: #1e293b;
      padding: 1px 6px;
      border-radius: 5px;
    }
    .row-actions {
      display: flex;
      gap: 3px;
    }
    .act-btn {
      border: 1px solid #334155;
      background: #0f172a;
      border-radius: 6px;
      padding: 2px 5px;
      cursor: pointer;
      opacity: 0.55;
      font-size: 0.82rem;
      transition: opacity 0.15s, border-color 0.15s, background 0.15s;
    }
    .act-btn:hover { opacity: 1; border-color: #64748b; }
    .act-btn.on-pin { opacity: 1; border-color: #f59e0b; background: rgba(245, 158, 11, 0.22); }
    .act-btn.on-exc { opacity: 1; border-color: #ef4444; background: rgba(239, 68, 68, 0.22); }

    .title-cell {
      display: flex;
      gap: 9px;
      min-width: 260px;
      max-width: 340px;
    }
    .title-cell img {
      width: 48px;
      height: 48px;
      object-fit: cover;
      border-radius: 7px;
      border: 1px solid #334155;
      flex-shrink: 0;
    }
    .title-body { min-width: 0; }
    .t-text {
      font-size: 0.77rem;
      line-height: 1.35;
      color: #cbd5e1;
      word-break: break-word;
    }
    .t-hook {
      background: rgba(251, 191, 36, 0.2);
      color: #fde68a;
      padding: 0 2px;
      border-radius: 3px;
      font-weight: 600;
    }
    .t-meta {
      margin-top: 4px;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      font-size: 0.7rem;
      color: #94a3b8;
    }
    .bestseller-badge {
      background: rgba(245, 158, 11, 0.22);
      color: #fbbf24;
      border: 1px solid rgba(245, 158, 11, 0.45);
      border-radius: 5px;
      padding: 0 5px;
      font-weight: 700;
    }
    .ext-link {
      color: #38bdf8;
      text-decoration: none;
      font-weight: 600;
    }
    .ext-link:hover { text-decoration: underline; }

    .col-price { width: 105px; white-space: nowrap; }
    .price-val { font-size: 0.88rem; font-weight: 800; color: #34d399; }
    .ship-badge { margin-top: 3px; font-size: 0.68rem; border-radius: 5px; padding: 1px 5px; display: inline-block; }
    .ship-badge.free { background: rgba(16, 185, 129, 0.16); color: #6ee7b7; border: 1px solid rgba(16, 185, 129, 0.35); }
    .ship-badge.paid { color: #94a3b8; }

    .col-sales { width: 132px; white-space: nowrap; }
    .sales-main { font-weight: 700; color: #38bdf8; font-size: 0.8rem; }
    .sales-rev { color: #cbd5e1; font-size: 0.72rem; margin-top: 2px; }
    .sales-fav { color: #f472b6; font-size: 0.7rem; margin-top: 2px; }

    .col-tags { min-width: 240px; }
    .row-tags-grid { display: flex; flex-wrap: wrap; gap: 4px; }
    .no-tags-hint { font-size: 0.72rem; color: #64748b; font-style: italic; }
  `]
})
export class CompetitorAiMatrixComponent implements AfterViewInit, OnChanges, OnDestroy {
  private cdr = inject(ChangeDetectorRef);

  @Input() isOpen = false;
  @Input() enabled = true;
  @Input() isLoading = false;
  @Input() searchKeyword = '';
  @Input() snapshot: CompetitorMarketSnapshot | null = null;
  @Input() currentTags: string[] = [];

  @Output() isOpenChange = new EventEmitter<boolean>();
  @Output() enabledChange = new EventEmitter<boolean>();
  @Output() searchKeywordChange = new EventEmitter<string>();
  @Output() scanRequested = new EventEmitter<string>();
  @Output() tagClicked = new EventEmitter<string>();
  @Output() togglePin = new EventEmitter<number>();
  @Output() toggleExclude = new EventEmitter<number>();

  @ViewChild('edgeTrigger') edgeTriggerRef?: ElementRef<HTMLButtonElement>;
  @ViewChild('backdropEl') backdropRef?: ElementRef<HTMLDivElement>;
  drawerRef?: ElementRef<HTMLElement>;

  @ViewChild('drawerEl')
  set drawerElSetter(ref: ElementRef<HTMLElement> | undefined) {
    const firstMount = !this.drawerRef && !!ref;
    this.drawerRef = ref;
    if (firstMount && ref?.nativeElement) {
      gsap.set(ref.nativeElement, { xPercent: this.isOpen ? 0 : 100 });
      if (this.viewReady && this.isOpen && !this.isVisible) {
        this.animateOpen();
      }
    }
  }

  isVisible = false;
  private viewReady = false;
  private drawerTimeline?: gsap.core.Timeline;

  get activeCount(): number {
    return (this.snapshot?.rows || []).filter(r => !r.excluded).length;
  }

  get averageMonthlySales(): number {
    const active = (this.snapshot?.rows || []).filter(r => !r.excluded);
    if (active.length > 0) {
      const sum = active.reduce((acc, r) => acc + (Number(r.estimatedMonthlySales) || 0), 0);
      return sum / active.length;
    }
    return Number(this.snapshot?.kpis?.averageEstimatedMonthlySales) || 0;
  }

  ngAfterViewInit(): void {
    this.viewReady = true;
    if (this.drawerRef?.nativeElement) {
      gsap.set(this.drawerRef.nativeElement, { xPercent: this.isOpen ? 0 : 100 });
    }
    if (this.isOpen && !this.isVisible) {
      this.animateOpen();
    }
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.viewReady) return;
    if (changes['isOpen']) {
      if (this.isOpen) {
        this.animateOpen();
      } else if (this.isVisible) {
        this.animateClose();
      }
    } else if (changes['snapshot'] && this.isOpen && this.snapshot?.rows?.length) {
      setTimeout(() => this.animateContentStagger(), 20);
    }
  }

  ngOnDestroy(): void {
    this.drawerTimeline?.kill();
    if (this.edgeTriggerRef?.nativeElement) gsap.killTweensOf(this.edgeTriggerRef.nativeElement);
    if (this.drawerRef?.nativeElement) gsap.killTweensOf(this.drawerRef.nativeElement);
    if (this.backdropRef?.nativeElement) gsap.killTweensOf(this.backdropRef.nativeElement);
  }

  toggleDrawer(): void {
    this.isOpenChange.emit(!this.isOpen);
  }

  requestClose(): void {
    if (this.isOpen) {
      this.isOpenChange.emit(false);
    }
  }

  onEdgeMouseEnter(): void {
    const el = this.edgeTriggerRef?.nativeElement;
    if (!el) return;
    gsap.to(el, { x: -6, duration: 0.25, ease: 'power3.out', overwrite: 'auto' });
  }

  onEdgeMouseLeave(): void {
    const el = this.edgeTriggerRef?.nativeElement;
    if (!el) return;
    gsap.to(el, { x: 0, duration: 0.45, ease: 'elastic.out(1, 0.55)', overwrite: 'auto' });
  }

  onChipClick(event: MouseEvent, tag: string): void {
    const target = event.currentTarget as HTMLElement | null;
    if (target) {
      gsap.fromTo(target, { scale: 0.9 }, { scale: 1, duration: 0.28, ease: 'back.out(2.2)', overwrite: 'auto' });
    }
    this.tagClicked.emit(tag);
  }

  isUsed(tag: string): boolean {
    const t = (tag || '').toLowerCase();
    return (this.currentTags || []).some(x => (x || '').toLowerCase() === t);
  }

  trackRow = (_: number, r: { listingId: number }) => r.listingId;

  private animateOpen(): void {
    this.drawerTimeline?.kill();
    this.isVisible = true;
    this.cdr.markForCheck();

    const drawer = this.drawerRef?.nativeElement;
    const backdrop = this.backdropRef?.nativeElement;
    if (!drawer || !backdrop) return;

    this.drawerTimeline = gsap.timeline();
    this.drawerTimeline
      .fromTo(backdrop, { opacity: 0 }, { opacity: 1, duration: 0.26, ease: 'power2.out' }, 0)
      .fromTo(drawer, { xPercent: 100 }, { xPercent: 0, duration: 0.42, ease: 'expo.out' }, 0);

    setTimeout(() => this.animateContentStagger(), 90);
  }

  private animateClose(): void {
    this.drawerTimeline?.kill();
    const drawer = this.drawerRef?.nativeElement;
    const backdrop = this.backdropRef?.nativeElement;
    if (!drawer || !backdrop) {
      this.isVisible = false;
      this.cdr.markForCheck();
      return;
    }

    this.drawerTimeline = gsap.timeline({
      onComplete: () => {
        this.isVisible = false;
        this.cdr.markForCheck();
      }
    });
    this.drawerTimeline
      .to(drawer, { xPercent: 100, duration: 0.28, ease: 'power3.in' }, 0)
      .to(backdrop, { opacity: 0, duration: 0.22, ease: 'power2.in' }, 0.04);
  }

  private animateContentStagger(): void {
    const drawer = this.drawerRef?.nativeElement;
    if (!drawer || !this.isOpen) return;

    const kpis = drawer.querySelectorAll('.cam-anim-kpi');
    if (kpis.length) {
      gsap.fromTo(kpis, { y: 10, opacity: 0 }, { y: 0, opacity: 1, duration: 0.28, stagger: 0.035, ease: 'power3.out', overwrite: 'auto' });
    }

    const rows = drawer.querySelectorAll('.cam-anim-row');
    if (rows.length) {
      gsap.fromTo(
        Array.from(rows).slice(0, 12),
        { y: 12, opacity: 0 },
        { y: 0, opacity: 1, duration: 0.3, stagger: 0.025, ease: 'power3.out', overwrite: 'auto' }
      );
    }
  }
}
