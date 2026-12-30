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
import {
  CompetitorIntelRow,
  CompetitorMarketSnapshot,
  CompetitorTagInsight
} from '../../../core/services/competitor-seo-intelligence.service';

export interface CompetitorPriceBandViewModel {
  min: number;
  p25: number;
  median: number;
  p75: number;
  max: number;
  iqrLeftPct: number;
  iqrWidthPct: number;
  medianPct: number;
  sellerPct: number | null;
  sellerPercentile: number | null;
  sellerZone: 'below' | 'sweet' | 'above' | null;
}

/**
 * Live Competitor-Grounded AI Feed — Right-edge vertical bar + GSAP animated drawer with full competitor cockpit.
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
              #searchInput
              type="text"
              class="cam-search-input"
              [ngModel]="searchKeyword"
              (ngModelChange)="onSearchKeywordInput($event)"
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

          <!-- SCAN SETTINGS STRIP -->
          <div class="cam-scan-settings">
            <div class="cam-setting-item">
              <span class="cam-setting-lbl">{{ t('listings.competitorMatrix.resultCountLabel') }}</span>
              <div class="cam-limit-group" role="group" [attr.aria-label]="t('listings.competitorMatrix.resultCountLabel')">
                <button
                  type="button"
                  class="cam-seg-btn"
                  [class.active]="scanLimit !== 50"
                  (click)="onLimitChange(25)">25</button>
                <button
                  type="button"
                  class="cam-seg-btn"
                  [class.active]="scanLimit === 50"
                  (click)="onLimitChange(50)">50</button>
              </div>
            </div>

            <div class="cam-setting-item">
              <label class="cam-setting-lbl" for="camSortSelect">{{ t('listings.competitorMatrix.sortLabel') }}</label>
              <select
                id="camSortSelect"
                class="cam-select"
                [ngModel]="scanSortBy"
                (ngModelChange)="onSortChange($event)">
                <option value="market_score">{{ t('listings.competitorMatrix.sortMarketScore') }}</option>
                <option value="estimated_sales">{{ t('listings.competitorMatrix.sortEstimatedSales') }}</option>
                <option value="price_asc">{{ t('listings.competitorMatrix.sortPriceAsc') }}</option>
                <option value="price_desc">{{ t('listings.competitorMatrix.sortPriceDesc') }}</option>
              </select>
            </div>

            <div class="cam-setting-item">
              <label class="cam-chk-pill" [title]="t('listings.competitorMatrix.excludeDigitalTitle')">
                <input
                  type="checkbox"
                  class="cam-exclude-digital-chk"
                  [ngModel]="excludeDigital"
                  (ngModelChange)="onExcludeDigitalChange($event)" />
                <span>{{ t('listings.competitorMatrix.excludeDigitalLabel') }}</span>
              </label>
              <span *ngIf="listingType === 'digital'" class="cam-digital-mode-pill">
                {{ t('listings.competitorMatrix.digitalSellerNotice') }}
              </span>
            </div>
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

          <!-- MARKET PRICE BAND VISUALIZER -->
          <section class="cam-price-band" *ngIf="priceBand as band">
            <div class="cam-pb-head">
              <span class="cam-pb-title">{{ t('listings.competitorMatrix.priceBandHeading') }}</span>
              <div class="cam-pb-seller-wrap" *ngIf="band.sellerPercentile !== null && sellerPriceUsd !== null && sellerPriceUsd > 0">
                <span class="cam-pb-seller-badge">
                  {{ t('listings.competitorMatrix.priceBandYourPrice', { price: (sellerPriceUsd | number:'1.2-2'), pct: band.sellerPercentile }) }}
                </span>
                <span
                  class="cam-pb-zone-pill"
                  [class.zone-sweet]="band.sellerZone === 'sweet'"
                  [class.zone-below]="band.sellerZone === 'below'"
                  [class.zone-above]="band.sellerZone === 'above'">
                  {{ band.sellerZone === 'sweet'
                    ? t('listings.competitorMatrix.priceBandSweetSpot')
                    : (band.sellerZone === 'below'
                      ? t('listings.competitorMatrix.priceBandBelowQ1')
                      : t('listings.competitorMatrix.priceBandAboveQ3')) }}
                </span>
              </div>
            </div>

            <div class="cam-pb-track">
              <div
                class="cam-pb-iqr"
                [style.left.%]="band.iqrLeftPct"
                [style.width.%]="band.iqrWidthPct">
              </div>
              <div
                class="cam-pb-median"
                [style.left.%]="band.medianPct"
                [title]="t('listings.competitorMatrix.priceBandMedian') + ': $' + (band.median | number:'1.2-2')">
              </div>
              <div
                *ngIf="band.sellerPct !== null"
                class="cam-pb-seller"
                [style.left.%]="band.sellerPct">
              </div>
            </div>

            <div class="cam-pb-legend">
              <span>{{ t('listings.competitorMatrix.priceBandMin') }}: <b>\${{ band.min | number:'1.2-2' }}</b></span>
              <span class="q-lbl">{{ t('listings.competitorMatrix.priceBandQ1') }}: <b>\${{ band.p25 | number:'1.2-2' }}</b></span>
              <span class="med-lbl">{{ t('listings.competitorMatrix.priceBandMedian') }}: <b>\${{ band.median | number:'1.2-2' }}</b></span>
              <span class="q-lbl">{{ t('listings.competitorMatrix.priceBandQ3') }}: <b>\${{ band.p75 | number:'1.2-2' }}</b></span>
              <span>{{ t('listings.competitorMatrix.priceBandMax') }}: <b>\${{ band.max | number:'1.2-2' }}</b></span>
            </div>
          </section>

          <!-- COLOR-CODED LEADER & OPPORTUNITY TAG MATRIX + BULK FILL -->
          <section class="cam-section" *ngIf="allTagInsights.length">
            <div class="cam-sec-head cam-tag-header">
              <div class="cam-tag-title-row">
                <span>{{ t('listings.competitorMatrix.topTagsHeading') }}</span>
                <span class="cam-tag-quota">{{ t('listings.competitorMatrix.selectedTagsQuota', { count: currentTags.length || 0 }) }}</span>
              </div>
              <div class="cam-tag-controls">
                <div class="cam-tag-tabs" role="tablist">
                  <button
                    type="button"
                    role="tab"
                    class="cam-tab-btn"
                    [class.active]="tagFilterTab === 'all'"
                    (click)="setTagFilterTab('all')">
                    {{ t('listings.competitorMatrix.tagTabAll', { count: allTagInsights.length }) }}
                  </button>
                  <button
                    type="button"
                    role="tab"
                    class="cam-tab-btn tab-leader"
                    [class.active]="tagFilterTab === 'leader'"
                    (click)="setTagFilterTab('leader')">
                    {{ t('listings.competitorMatrix.tagTabLeader', { count: leaderTagInsights.length }) }}
                  </button>
                  <button
                    type="button"
                    role="tab"
                    class="cam-tab-btn tab-opportunity"
                    [class.active]="tagFilterTab === 'opportunity'"
                    (click)="setTagFilterTab('opportunity')">
                    {{ t('listings.competitorMatrix.tagTabOpportunity', { count: opportunityTagInsights.length }) }}
                  </button>
                </div>

                <button
                  type="button"
                  class="cam-bulk-fill-btn"
                  [disabled]="remainingTagSlots === 0 || getBulkFillCandidates().length === 0"
                  [title]="t('listings.competitorMatrix.bulkFillTitle')"
                  (click)="onBulkFillClick()">
                  {{ remainingTagSlots > 0
                    ? t('listings.competitorMatrix.bulkFillBtn', { count: remainingTagSlots })
                    : t('listings.competitorMatrix.bulkFillFullBtn') }}
                </button>
              </div>
            </div>

            <div class="cam-top-tags" *ngIf="displayedTags.length; else noFilteredTagsTpl">
              <button
                type="button"
                *ngFor="let tagItem of displayedTags"
                class="cam-chip cam-anim-chip"
                [class.used]="isUsed(tagItem.tag)"
                [class.tier-leader]="tagItem.tier === 'leader'"
                [class.tier-opportunity]="tagItem.tier === 'opportunity'"
                [class.tier-saturated]="tagItem.tier === 'saturated'"
                (click)="onChipClick($event, tagItem.tag)"
                [title]="tagItem.avgSales > 0
                  ? t('listings.competitorMatrix.usedByCompetitorsStatsTitle', { count: tagItem.count, avgSales: roundNumber(tagItem.avgSales) })
                  : t('listings.competitorMatrix.usedByCompetitorsTitle', { count: tagItem.count })">
                <span *ngIf="isUsed(tagItem.tag)" class="check-mark">✓</span>
                <span *ngIf="!isUsed(tagItem.tag) && tagItem.tier === 'leader'" class="tier-ico">🔥</span>
                <span *ngIf="!isUsed(tagItem.tag) && tagItem.tier === 'opportunity'" class="tier-ico">💎</span>
                <span>{{ tagItem.tag }}</span>
                <span class="chip-pct">{{ tagItem.usagePct | number:'1.0-0' }}%</span>
              </button>
            </div>
            <ng-template #noFilteredTagsTpl>
              <div class="cam-no-filtered-tags">{{ t('listings.competitorMatrix.noFilteredTagsHint') }}</div>
            </ng-template>
          </section>

          <!-- RICH EMPTY STATE COCKPIT -->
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

            <div class="cam-empty-cockpit" *ngIf="!isLoading">
              <!-- SUGGESTED ENGLISH QUERIES -->
              <div class="cam-cockpit-block" *ngIf="suggestedQueries.length">
                <div class="cam-cockpit-head">
                  <span>{{ t('listings.competitorMatrix.suggestedQueriesHeading') }}</span>
                </div>
                <div class="cam-query-chips">
                  <button
                    type="button"
                    *ngFor="let q of suggestedQueries"
                    class="cam-query-chip suggested"
                    (click)="onQueryChipClick(q)">
                    🔍 {{ q }}
                  </button>
                </div>
              </div>

              <!-- RECENT SEARCHES WITH CLEAR BUTTON -->
              <div class="cam-cockpit-block" *ngIf="recentQueries.length">
                <div class="cam-cockpit-head">
                  <span>{{ t('listings.competitorMatrix.recentQueriesHeading') }}</span>
                  <button
                    type="button"
                    class="cam-clear-history-btn"
                    [title]="t('listings.competitorMatrix.clearHistoryTitle')"
                    (click)="clearHistoryRequested.emit()">
                    🗑️ {{ t('listings.competitorMatrix.clearHistoryBtn') }}
                  </button>
                </div>
                <div class="cam-query-chips">
                  <button
                    type="button"
                    *ngFor="let q of recentQueries"
                    class="cam-query-chip recent"
                    (click)="onQueryChipClick(q)">
                    🕒 {{ q }}
                  </button>
                </div>
              </div>

              <!-- CLICKABLE ETSY LISTING URL HINT CARD -->
              <button
                type="button"
                class="cam-url-hint-card"
                (click)="focusSearchInput()">
                <div class="cam-url-hint-title">{{ t('listings.competitorMatrix.urlHintTitle') }}</div>
                <div class="cam-url-hint-desc">{{ t('listings.competitorMatrix.urlHintDesc') }}</div>
                <span class="cam-url-hint-cta">{{ t('listings.competitorMatrix.urlHintAction') }}</span>
              </button>
            </div>
          </div>

          <!-- LIVE TABLE FILTER & SEARCH BAR -->
          <div class="cam-table-toolbar" *ngIf="snapshot?.rows?.length">
            <div class="cam-table-filters">
              <button
                type="button"
                class="cam-filter-chip"
                [class.active]="rowFilter === 'all'"
                (click)="setRowFilter('all')">
                {{ t('listings.competitorMatrix.tableFilterAll', { count: baseRowsForCounts.length }) }}
              </button>
              <button
                type="button"
                class="cam-filter-chip"
                [class.active]="rowFilter === 'bestseller'"
                (click)="setRowFilter('bestseller')">
                {{ t('listings.competitorMatrix.tableFilterBestseller', { count: bestsellerRowCount }) }}
              </button>
              <button
                type="button"
                class="cam-filter-chip"
                [class.active]="rowFilter === 'free_shipping'"
                (click)="setRowFilter('free_shipping')">
                {{ t('listings.competitorMatrix.tableFilterFreeShipping', { count: freeShippingRowCount }) }}
              </button>
              <button
                type="button"
                class="cam-filter-chip"
                [class.active]="rowFilter === 'pinned'"
                (click)="setRowFilter('pinned')">
                {{ t('listings.competitorMatrix.tableFilterPinned', { count: pinnedRowCount }) }}
              </button>
            </div>

            <div class="cam-table-tools-right">
              <label class="cam-chk-pill compact">
                <input
                  type="checkbox"
                  class="cam-hide-excluded-chk"
                  [ngModel]="hideExcluded"
                  (ngModelChange)="onHideExcludedChange($event)" />
                <span>{{ t('listings.competitorMatrix.hideExcludedToggle', { count: excludedCount }) }}</span>
              </label>

              <div class="cam-table-search-wrap">
                <input
                  type="text"
                  class="cam-table-filter-input"
                  [ngModel]="tableFilterText"
                  (ngModelChange)="onTableFilterTextChange($event)"
                  [placeholder]="t('listings.competitorMatrix.tableFilterPlaceholder')" />
                <button
                  *ngIf="tableFilterText"
                  type="button"
                  class="cam-table-filter-clear"
                  (click)="onTableFilterTextChange('')"
                  [attr.aria-label]="t('listings.competitorMatrix.tableFilterClearAria')">✕</button>
              </div>
            </div>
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
                  *ngFor="let r of filteredRows; let i = index; trackBy: trackRow"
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
                      <img
                        *ngIf="r.thumbnailUrl || r.imageUrl"
                        [src]="r.thumbnailUrl || r.imageUrl"
                        alt=""
                        width="44"
                        height="44"
                        loading="lazy"
                        decoding="async" />
                      <div class="title-body">
                        <div class="t-text">
                          <mark class="t-hook">{{ r.title.slice(0, 55) }}</mark><span>{{ r.title.slice(55) }}</span>
                        </div>
                        <div class="t-meta">
                          <span *ngIf="r.isBestseller" class="bestseller-badge">{{ t('listings.competitorMatrix.bestsellerBadge') }}</span>
                          <span
                            *ngIf="r.isDigital"
                            class="row-flag-chip digital"
                            [title]="r.excludeReason === 'digital' ? t('listings.competitorMatrix.digitalAutoExcludedTitle') : t('listings.competitorMatrix.digitalBadgeTitle')">
                            {{ t('listings.competitorMatrix.digitalBadge') }}
                          </span>
                          <span
                            *ngIf="r.isPriceOutlier"
                            class="row-flag-chip outlier"
                            [title]="t('listings.competitorMatrix.outlierBadgeTitle')">
                            {{ t('listings.competitorMatrix.outlierBadge') }}
                          </span>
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
                <tr *ngIf="filteredRows.length === 0" class="cam-filter-empty-row">
                  <td colspan="5">
                    <div class="cam-filter-empty-box">
                      <span>{{ t('listings.competitorMatrix.tableFilterEmpty') }}</span>
                      <button type="button" class="cam-reset-filters-btn" (click)="resetTableFilters()">
                        {{ t('listings.competitorMatrix.tableFilterResetBtn') }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- STICKY FOOTER BAR -->
        <footer class="cam-footer" *ngIf="snapshot && snapshot.rows.length">
          <div class="cam-prompt-preview" *ngIf="showPromptPreview && snapshot.promptPreviewBlock">
            <div class="cam-prompt-preview-head">
              <span>{{ t('listings.competitorMatrix.promptPreviewHeading') }}</span>
            </div>
            <pre class="cam-prompt-pre">{{ snapshot.promptPreviewBlock }}</pre>
          </div>

          <div class="cam-footer-row">
            <div class="cam-footer-left">
              <span class="cam-impact-summary">
                {{ t('listings.competitorMatrix.footerImpactSummary', {
                  active: activeCount,
                  pinned: pinnedCount,
                  excluded: excludedCount,
                  shops: guardedShopCount
                }) }}
              </span>
              <button
                *ngIf="snapshot.promptPreviewBlock"
                type="button"
                class="cam-prompt-toggle-btn"
                [class.active]="showPromptPreview"
                (click)="togglePromptPreview()"
                [attr.aria-expanded]="showPromptPreview">
                {{ showPromptPreview ? t('listings.competitorMatrix.hidePromptPreviewBtn') : t('listings.competitorMatrix.showPromptPreviewBtn') }}
              </button>
            </div>

            <div class="cam-footer-right">
              <button
                type="button"
                class="cam-generate-cta"
                [disabled]="isGeneratingAi || activeCount === 0"
                (click)="generateWithCompetitorsRequested.emit()">
                {{ isGeneratingAi ? t('listings.competitorMatrix.generatingAiBtn') : t('listings.competitorMatrix.generateWithCompetitorsBtn') }}
              </button>
            </div>
          </div>
        </footer>
      </aside>
    </ng-container>
  `,
  styles: [`
    /* RIGHT-EDGE TRIGGER BAR (ABOVE SHIPPING BAR) */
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
      background: var(--bg-surface);
      border: 1px solid rgba(99, 102, 241, 0.65);
      border-right: none;
      border-radius: 12px 0 0 12px;
      color: var(--text-primary);
      cursor: pointer;
      box-shadow: var(--shadow-md);
      will-change: transform;
    }
    .cam-edge-trigger.is-open {
      border-color: #10b981;
      background: var(--bg-surface);
    }
    .cam-edge-trigger.is-disabled {
      opacity: 0.72;
      border-color: var(--border-strong);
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
      color: var(--text-muted);
      border-color: var(--border-strong);
    }

    /* BACKDROP OVERLAY (ABOVE COPILOT FAB Z-INDEX 9999) */
    .cam-backdrop {
      position: fixed;
      inset: 0;
      background: var(--bg-canvas);
      z-index: 10050;
      opacity: 0;
      pointer-events: none;
      visibility: hidden;
    }
    .cam-backdrop.visible {
      pointer-events: auto;
      visibility: visible;
    }

    /* RIGHT SLIDE-OUT DARK-THEME DRAWER (ABOVE COPILOT FAB Z-INDEX 9999) */
    .cam-drawer {
      position: fixed;
      top: 0;
      right: 0;
      height: 100dvh;
      width: min(1060px, 95vw);
      background: var(--bg-canvas);
      border-left: 1px solid rgba(99, 102, 241, 0.4);
      box-shadow: var(--shadow-md);
      z-index: 10060;
      display: flex;
      flex-direction: column;
      overflow: hidden;
      color: var(--text-secondary);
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
      padding: 13px 18px;
      background: var(--bg-surface);
      border-bottom: 1px solid var(--border-subtle);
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
      color: var(--text-primary);
    }
    .cam-sub {
      margin: 2px 0 0;
      font-size: 0.72rem;
      color: var(--text-muted);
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
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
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
      background: var(--bg-surface-hover);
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
      color: var(--text-secondary);
    }

    .cam-close-btn {
      width: 32px;
      height: 32px;
      border-radius: 8px;
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface);
      color: var(--text-secondary);
      font-size: 0.95rem;
      cursor: pointer;
      transition: background 0.15s, color 0.15s, border-color 0.15s;
    }
    .cam-close-btn:hover {
      background: rgba(239, 68, 68, 0.2);
      border-color: rgba(239, 68, 68, 0.5);
      color: #fecaca;
    }

    /* SCROLLABLE BODY */
    .cam-body {
      flex: 1 1 auto;
      min-height: 0;
      overflow-y: auto;
      padding: 14px 18px 20px;
      display: flex;
      flex-direction: column;
      gap: 11px;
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
      border: 1px solid var(--border-subtle);
      background: var(--bg-input);
      color: var(--text-primary);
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
      background: var(--accent-brand);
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

    /* SCAN SETTINGS STRIP */
    .cam-scan-settings {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      padding: 7px 11px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
    }
    .cam-setting-item {
      display: inline-flex;
      align-items: center;
      gap: 7px;
    }
    .cam-setting-lbl {
      font-size: 0.72rem;
      color: var(--text-muted);
      font-weight: 600;
    }
    .cam-limit-group {
      display: inline-flex;
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 7px;
      overflow: hidden;
    }
    .cam-seg-btn {
      border: none;
      background: transparent;
      color: var(--text-muted);
      font-size: 0.72rem;
      font-weight: 700;
      padding: 3px 10px;
      cursor: pointer;
      transition: background 0.15s, color 0.15s;
    }
    .cam-seg-btn.active {
      background: rgba(99, 102, 241, 0.35);
      color: #e0e7ff;
    }
    .cam-select {
      background: var(--bg-input);
      border: 1px solid var(--border-subtle);
      border-radius: 7px;
      color: var(--text-secondary);
      font-size: 0.73rem;
      padding: 4px 8px;
      outline: none;
      cursor: pointer;
    }
    .cam-select:focus {
      border-color: #818cf8;
    }
    .cam-chk-pill {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      font-size: 0.73rem;
      font-weight: 600;
      color: var(--text-secondary);
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: 7px;
      padding: 4px 9px;
      cursor: pointer;
      user-select: none;
    }
    .cam-chk-pill.compact {
      font-size: 0.71rem;
      padding: 3px 8px;
    }
    .cam-chk-pill input {
      accent-color: #6366f1;
      cursor: pointer;
    }
    .cam-digital-mode-pill {
      font-size: 0.68rem;
      color: #38bdf8;
      background: rgba(56, 189, 248, 0.12);
      border: 1px solid rgba(56, 189, 248, 0.3);
      border-radius: 999px;
      padding: 2px 8px;
      font-weight: 600;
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
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
    }
    .k-lbl {
      font-size: 0.69rem;
      color: var(--text-muted);
      text-transform: uppercase;
      letter-spacing: 0.04em;
    }
    .k-val {
      font-size: 0.95rem;
      font-weight: 800;
      color: var(--text-primary);
    }
    .k-val.emerald { color: var(--status-success); }
    .k-val.sky { color: #38bdf8; }
    .k-val.amber { color: var(--status-warning); }
    .k-val.violet { color: #a78bfa; }

    /* MARKET PRICE BAND VISUALIZER */
    .cam-price-band {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 10px 12px;
      display: flex;
      flex-direction: column;
      gap: 9px;
    }
    .cam-pb-head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
    }
    .cam-pb-title {
      font-size: 0.76rem;
      font-weight: 700;
      color: var(--text-secondary);
    }
    .cam-pb-seller-wrap {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      flex-wrap: wrap;
    }
    .cam-pb-seller-badge {
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      font-size: 0.7rem;
      font-weight: 700;
      color: #67e8f9;
      background: rgba(6, 182, 212, 0.16);
      border: 1px solid rgba(34, 211, 238, 0.45);
      padding: 2px 8px;
      border-radius: 999px;
      box-shadow: 0 0 12px rgba(34, 211, 238, 0.2);
    }
    .cam-pb-zone-pill {
      font-size: 0.68rem;
      font-weight: 700;
      padding: 2px 7px;
      border-radius: 999px;
    }
    .cam-pb-zone-pill.zone-sweet {
      color: #6ee7b7;
      background: rgba(16, 185, 129, 0.18);
      border: 1px solid rgba(16, 185, 129, 0.4);
    }
    .cam-pb-zone-pill.zone-below {
      color: #93c5fd;
      background: rgba(59, 130, 246, 0.18);
      border: 1px solid rgba(59, 130, 246, 0.4);
    }
    .cam-pb-zone-pill.zone-above {
      color: #fcd34d;
      background: rgba(245, 158, 11, 0.18);
      border: 1px solid rgba(245, 158, 11, 0.4);
    }
    .cam-pb-track {
      position: relative;
      height: 12px;
      border-radius: 999px;
      background: linear-gradient(90deg, rgba(30, 41, 59, 0.95) 0%, rgba(51, 65, 85, 0.8) 100%);
      border: 1px solid var(--border-subtle);
      margin: 4px 6px;
    }
    .cam-pb-iqr {
      position: absolute;
      top: 1px;
      bottom: 1px;
      border-radius: 999px;
      background: linear-gradient(90deg, rgba(99, 102, 241, 0.45), rgba(16, 185, 129, 0.55));
      border: 1px solid rgba(129, 140, 248, 0.6);
    }
    .cam-pb-median {
      position: absolute;
      top: -3px;
      bottom: -3px;
      width: 3px;
      transform: translateX(-50%);
      background: #fbbf24;
      border-radius: 2px;
      box-shadow: 0 0 8px rgba(251, 191, 36, 0.7);
    }
    .cam-pb-seller {
      position: absolute;
      top: 50%;
      width: 14px;
      height: 14px;
      transform: translate(-50%, -50%);
      border-radius: 50%;
      background: #22d3ee;
      border: 2px solid #ecfeff;
      box-shadow: 0 0 12px 3px rgba(34, 211, 238, 0.85);
      z-index: 2;
    }
    .cam-pb-legend {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 8px;
      font-size: 0.7rem;
      color: var(--text-muted);
    }
    .cam-pb-legend b {
      color: var(--text-secondary);
      font-family: 'JetBrains Mono', ui-monospace, monospace;
    }
    .cam-pb-legend .q-lbl b { color: #a5b4fc; }
    .cam-pb-legend .med-lbl b { color: var(--status-warning); }

    /* TOP TAGS SECTION */
    .cam-section {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 10px 12px;
    }
    .cam-sec-head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      font-size: 0.76rem;
      font-weight: 700;
      color: var(--text-secondary);
      margin-bottom: 9px;
    }
    .cam-tag-title-row {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
    }
    .cam-tag-controls {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      flex-wrap: wrap;
    }
    .cam-tag-tabs {
      display: inline-flex;
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 2px;
      gap: 2px;
    }
    .cam-tab-btn {
      border: none;
      background: transparent;
      color: var(--text-muted);
      font-size: 0.7rem;
      font-weight: 700;
      padding: 3px 8px;
      border-radius: 6px;
      cursor: pointer;
      transition: background 0.15s, color 0.15s;
    }
    .cam-tab-btn.active {
      background: rgba(99, 102, 241, 0.3);
      color: #e0e7ff;
    }
    .cam-tab-btn.tab-leader.active {
      background: rgba(245, 158, 11, 0.24);
      color: #fde68a;
    }
    .cam-tab-btn.tab-opportunity.active {
      background: rgba(56, 189, 248, 0.24);
      color: #bae6fd;
    }
    .cam-bulk-fill-btn {
      border: 1px solid rgba(16, 185, 129, 0.55);
      background: linear-gradient(135deg, rgba(16, 185, 129, 0.22), rgba(5, 150, 105, 0.28));
      color: #6ee7b7;
      font-size: 0.71rem;
      font-weight: 700;
      padding: 4px 10px;
      border-radius: 7px;
      cursor: pointer;
      transition: filter 0.15s, opacity 0.15s;
    }
    .cam-bulk-fill-btn:hover:not(:disabled) {
      filter: brightness(1.15);
    }
    .cam-bulk-fill-btn:disabled {
      opacity: 0.45;
      cursor: not-allowed;
    }
    .cam-tag-quota {
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      color: var(--status-success);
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
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface);
      color: var(--text-secondary);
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
    .cam-chip.tier-leader {
      border-color: rgba(245, 158, 11, 0.5);
      background: rgba(245, 158, 11, 0.1);
      color: #fde68a;
    }
    .cam-chip.tier-opportunity {
      border-color: rgba(56, 189, 248, 0.5);
      background: rgba(56, 189, 248, 0.1);
      color: #bae6fd;
    }
    .cam-chip.tier-saturated {
      border-color: rgba(100, 116, 139, 0.4);
      background: var(--bg-surface);
      color: var(--text-muted);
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
    .tier-ico {
      font-size: 0.7rem;
      line-height: 1;
    }
    .check-mark {
      color: var(--status-success);
      font-weight: 800;
    }
    .chip-pct {
      font-size: 0.68rem;
      color: var(--text-muted);
    }
    .cam-no-filtered-tags {
      font-size: 0.74rem;
      color: var(--text-muted);
      padding: 6px 2px;
    }

    /* EMPTY STATE COCKPIT */
    .cam-empty {
      padding: 28px 20px;
      text-align: center;
      background: var(--bg-surface);
      border: 1px dashed var(--border-subtle);
      border-radius: 12px;
    }
    .cam-empty-icon {
      font-size: 2rem;
      margin-bottom: 6px;
    }
    .cam-empty-title {
      font-weight: 700;
      font-size: 0.92rem;
      color: var(--text-primary);
    }
    .cam-empty-sub {
      margin: 6px auto 0;
      max-width: 560px;
      color: var(--text-muted);
      font-size: 0.78rem;
      line-height: 1.5;
    }
    .cam-empty-cockpit {
      margin-top: 18px;
      display: flex;
      flex-direction: column;
      gap: 12px;
      text-align: left;
    }
    .cam-cockpit-block {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 9px;
      padding: 10px 12px;
    }
    .cam-cockpit-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      font-size: 0.73rem;
      font-weight: 700;
      color: var(--text-secondary);
      margin-bottom: 8px;
    }
    .cam-query-chips {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .cam-query-chip {
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface);
      color: var(--text-secondary);
      border-radius: 999px;
      padding: 4px 10px;
      font-size: 0.73rem;
      cursor: pointer;
      transition: border-color 0.15s, background 0.15s;
    }
    .cam-query-chip.suggested {
      border-color: rgba(99, 102, 241, 0.45);
      background: rgba(99, 102, 241, 0.12);
      color: #c7d2fe;
    }
    .cam-query-chip:hover {
      border-color: #818cf8;
      background: rgba(99, 102, 241, 0.25);
    }
    .cam-clear-history-btn {
      border: 1px solid var(--border-subtle);
      background: transparent;
      color: var(--text-muted);
      border-radius: 6px;
      padding: 2px 7px;
      font-size: 0.69rem;
      cursor: pointer;
    }
    .cam-clear-history-btn:hover {
      border-color: rgba(239, 68, 68, 0.5);
      color: #fca5a5;
    }
    .cam-url-hint-card {
      width: 100%;
      text-align: left;
      background: linear-gradient(135deg, rgba(15, 23, 42, 0.9), rgba(30, 27, 75, 0.55));
      border: 1px solid rgba(99, 102, 241, 0.35);
      border-radius: 10px;
      padding: 11px 13px;
      cursor: pointer;
      display: flex;
      flex-direction: column;
      gap: 4px;
      transition: border-color 0.15s, transform 0.15s;
    }
    .cam-url-hint-card:hover {
      border-color: #818cf8;
      transform: translateY(-1px);
    }
    .cam-url-hint-title {
      font-size: 0.76rem;
      font-weight: 700;
      color: #e0e7ff;
    }
    .cam-url-hint-desc {
      font-size: 0.72rem;
      color: var(--text-muted);
      line-height: 1.45;
    }
    .cam-url-hint-cta {
      font-size: 0.71rem;
      font-weight: 700;
      color: #38bdf8;
      margin-top: 2px;
    }

    /* LIVE TABLE TOOLBAR */
    .cam-table-toolbar {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      padding: 7px 10px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 9px;
    }
    .cam-table-filters {
      display: flex;
      flex-wrap: wrap;
      gap: 5px;
    }
    .cam-filter-chip {
      border: 1px solid var(--border-subtle);
      background: var(--bg-canvas);
      color: var(--text-muted);
      font-size: 0.71rem;
      font-weight: 600;
      padding: 3px 9px;
      border-radius: 999px;
      cursor: pointer;
      transition: border-color 0.15s, color 0.15s, background 0.15s;
    }
    .cam-filter-chip.active {
      border-color: #818cf8;
      background: rgba(99, 102, 241, 0.25);
      color: #e0e7ff;
    }
    .cam-table-tools-right {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .cam-table-search-wrap {
      position: relative;
      display: inline-flex;
      align-items: center;
    }
    .cam-table-filter-input {
      width: 195px;
      padding: 4px 24px 4px 9px;
      border-radius: 7px;
      border: 1px solid var(--border-subtle);
      background: var(--bg-input);
      color: var(--text-primary);
      font-size: 0.73rem;
      outline: none;
    }
    .cam-table-filter-input:focus {
      border-color: #818cf8;
    }
    .cam-table-filter-clear {
      position: absolute;
      right: 5px;
      border: none;
      background: transparent;
      color: var(--text-muted);
      font-size: 0.72rem;
      cursor: pointer;
      padding: 2px;
    }

    /* TABLE */
    .cam-table-wrap {
      overflow-x: auto;
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      background: var(--bg-surface);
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
      background: var(--bg-surface);
      color: var(--text-muted);
      font-size: 0.71rem;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.04em;
      padding: 9px 8px;
      border-bottom: 1px solid var(--border-subtle);
      text-align: left;
    }
    .cam-table td {
      padding: 9px 8px;
      border-bottom: 1px solid rgba(30, 41, 59, 0.85);
      vertical-align: top;
      color: var(--text-secondary);
    }
    .cam-table tbody tr:hover {
      background: var(--bg-surface-hover);
    }
    .cam-table tbody tr.pinned {
      background: rgba(245, 158, 11, 0.1);
      box-shadow: inset 3px 0 0 #f59e0b;
    }
    .cam-table tbody tr.excluded {
      opacity: 0.38;
      background: var(--bg-surface);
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
      color: var(--text-muted);
      background: var(--bg-surface-subtle);
      padding: 1px 6px;
      border-radius: 5px;
    }
    .row-actions {
      display: flex;
      gap: 3px;
    }
    .act-btn {
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface);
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
      width: 44px;
      height: 44px;
      object-fit: cover;
      border-radius: 7px;
      border: 1px solid var(--border-subtle);
      flex-shrink: 0;
    }
    .title-body { min-width: 0; }
    .t-text {
      font-size: 0.77rem;
      line-height: 1.35;
      color: var(--text-secondary);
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
      gap: 5px;
      font-size: 0.7rem;
      color: var(--text-muted);
    }
    .bestseller-badge {
      background: rgba(245, 158, 11, 0.22);
      color: var(--status-warning);
      border: 1px solid rgba(245, 158, 11, 0.45);
      border-radius: 5px;
      padding: 0 5px;
      font-weight: 700;
    }
    .row-flag-chip {
      border-radius: 5px;
      padding: 0 5px;
      font-size: 0.66rem;
      font-weight: 700;
    }
    .row-flag-chip.digital {
      background: rgba(168, 85, 247, 0.16);
      color: #d8b4fe;
      border: 1px solid rgba(168, 85, 247, 0.4);
    }
    .row-flag-chip.outlier {
      background: rgba(244, 63, 94, 0.16);
      color: #fda4af;
      border: 1px solid rgba(244, 63, 94, 0.4);
    }
    .ext-link {
      color: #38bdf8;
      text-decoration: none;
      font-weight: 600;
    }
    .ext-link:hover { text-decoration: underline; }

    .col-price { width: 105px; white-space: nowrap; }
    .price-val { font-size: 0.88rem; font-weight: 800; color: var(--status-success); }
    .ship-badge { margin-top: 3px; font-size: 0.68rem; border-radius: 5px; padding: 1px 5px; display: inline-block; }
    .ship-badge.free { background: rgba(16, 185, 129, 0.16); color: #6ee7b7; border: 1px solid rgba(16, 185, 129, 0.35); }
    .ship-badge.paid { color: var(--text-muted); }

    .col-sales { width: 132px; white-space: nowrap; }
    .sales-main { font-weight: 700; color: #38bdf8; font-size: 0.8rem; }
    .sales-rev { color: var(--text-secondary); font-size: 0.72rem; margin-top: 2px; }
    .sales-fav { color: #f472b6; font-size: 0.7rem; margin-top: 2px; }

    .col-tags { min-width: 240px; }
    .row-tags-grid { display: flex; flex-wrap: wrap; gap: 4px; }
    .no-tags-hint { font-size: 0.72rem; color: var(--text-muted); font-style: italic; }

    .cam-filter-empty-box {
      padding: 20px 12px;
      text-align: center;
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 8px;
      color: var(--text-muted);
      font-size: 0.77rem;
    }
    .cam-reset-filters-btn {
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface-subtle);
      color: var(--text-secondary);
      border-radius: 6px;
      padding: 4px 10px;
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
    }
    .cam-reset-filters-btn:hover {
      border-color: #818cf8;
    }

    /* STICKY FOOTER BAR */
    .cam-footer {
      flex-shrink: 0;
      position: sticky;
      bottom: 0;
      z-index: 5;
      background: linear-gradient(180deg, rgba(15, 23, 42, 0.97) 0%, #0b1120 100%);
      border-top: 1px solid rgba(99, 102, 241, 0.38);
      padding: 10px 18px;
      display: flex;
      flex-direction: column;
      gap: 9px;
    }
    .cam-prompt-preview {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 8px 10px;
      max-height: 170px;
      overflow-y: auto;
    }
    .cam-prompt-preview-head {
      font-size: 0.67rem;
      font-weight: 800;
      letter-spacing: 0.06em;
      color: #818cf8;
      margin-bottom: 5px;
    }
    .cam-prompt-pre {
      margin: 0;
      font-family: 'JetBrains Mono', ui-monospace, monospace;
      font-size: 0.7rem;
      line-height: 1.45;
      color: var(--text-secondary);
      white-space: pre-wrap;
      word-break: break-word;
    }
    .cam-footer-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
    }
    .cam-footer-left {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .cam-impact-summary {
      font-size: 0.74rem;
      font-weight: 600;
      color: var(--text-secondary);
    }
    .cam-prompt-toggle-btn {
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface-subtle);
      color: #a5b4fc;
      border-radius: 7px;
      padding: 4px 9px;
      font-size: 0.71rem;
      font-weight: 700;
      cursor: pointer;
      transition: border-color 0.15s, background 0.15s;
    }
    .cam-prompt-toggle-btn.active,
    .cam-prompt-toggle-btn:hover {
      border-color: #818cf8;
      background: rgba(99, 102, 241, 0.22);
    }
    .cam-footer-right {
      display: flex;
      align-items: center;
    }
    .cam-generate-cta {
      border: none;
      border-radius: 9px;
      background: var(--accent-brand);
      color: #ffffff;
      font-size: 0.8rem;
      font-weight: 800;
      padding: 9px 16px;
      cursor: pointer;
      white-space: nowrap;
      box-shadow: 0 4px 16px rgba(99, 102, 241, 0.35);
      transition: filter 0.15s, transform 0.15s, opacity 0.15s;
    }
    .cam-generate-cta:hover:not(:disabled) {
      filter: brightness(1.1);
      transform: translateY(-1px);
    }
    .cam-generate-cta:disabled {
      opacity: 0.5;
      cursor: not-allowed;
      transform: none;
    }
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

  @Input() sellerPriceUsd: number | null = null;
  @Input() listingType: 'physical' | 'digital' = 'physical';
  @Input() suggestedQueries: string[] = [];
  @Input() recentQueries: string[] = [];
  @Input() excludeDigital = true;
  @Input() scanLimit = 25;
  @Input() scanSortBy = 'market_score';
  @Input() isGeneratingAi = false;

  @Output() isOpenChange = new EventEmitter<boolean>();
  @Output() enabledChange = new EventEmitter<boolean>();
  @Output() searchKeywordChange = new EventEmitter<string>();
  @Output() scanRequested = new EventEmitter<string>();
  @Output() tagClicked = new EventEmitter<string>();
  @Output() togglePin = new EventEmitter<number>();
  @Output() toggleExclude = new EventEmitter<number>();

  @Output() scanOptionsChange = new EventEmitter<{ limit: number; sortBy: string; excludeDigital: boolean }>();
  @Output() bulkFillTags = new EventEmitter<string[]>();
  @Output() generateWithCompetitorsRequested = new EventEmitter<void>();
  @Output() clearHistoryRequested = new EventEmitter<void>();

  @ViewChild('edgeTrigger') edgeTriggerRef?: ElementRef<HTMLButtonElement>;
  @ViewChild('backdropEl') backdropRef?: ElementRef<HTMLDivElement>;
  @ViewChild('searchInput') searchInputRef?: ElementRef<HTMLInputElement>;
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
  tagFilterTab: 'all' | 'leader' | 'opportunity' = 'all';
  rowFilter: 'all' | 'bestseller' | 'free_shipping' | 'pinned' = 'all';
  hideExcluded = false;
  tableFilterText = '';
  showPromptPreview = false;

  private viewReady = false;
  private drawerTimeline?: gsap.core.Timeline;

  get activeCount(): number {
    return (this.snapshot?.rows || []).filter(r => !r.excluded).length;
  }

  get pinnedCount(): number {
    return (this.snapshot?.rows || []).filter(r => !r.excluded && r.pinned).length;
  }

  get excludedCount(): number {
    return (this.snapshot?.rows || []).filter(r => !!r.excluded).length;
  }

  get guardedShopCount(): number {
    const names = new Set(
      (this.snapshot?.rows || [])
        .map(r => (r.shopName || '').trim())
        .filter(name => name.length >= 3)
    );
    return names.size;
  }

  get averageMonthlySales(): number {
    const active = (this.snapshot?.rows || []).filter(r => !r.excluded);
    if (active.length > 0) {
      const sum = active.reduce((acc, r) => acc + (Number(r.estimatedMonthlySales) || 0), 0);
      return sum / active.length;
    }
    return Number(this.snapshot?.averageMonthlySales ?? this.snapshot?.kpis?.averageEstimatedMonthlySales) || 0;
  }

  get priceBand(): CompetitorPriceBandViewModel | null {
    const max = Number(this.snapshot?.maxPriceUsd) || 0;
    if (!this.snapshot || max <= 0) return null;

    const rawMin = Math.max(0, Number(this.snapshot.minPriceUsd) || 0);
    const safeMin = Math.min(rawMin, max);
    const clampVal = (v: number, lo: number, hi: number) => Math.max(lo, Math.min(hi, v));

    const rawMedian = Number(this.snapshot.medianPriceUsd) || safeMin;
    const rawP25 = Number(this.snapshot.p25PriceUsd) || safeMin;
    const rawP75 = Number(this.snapshot.p75PriceUsd) || max;

    const p25 = clampVal(rawP25, safeMin, max);
    const p75 = clampVal(rawP75, p25, max);
    const median = clampVal(rawMedian, safeMin, max);

    const span = max - safeMin;
    const toPct = (v: number) => {
      if (span <= 0.0001) return 50;
      return clampVal(((v - safeMin) / span) * 100, 0, 100);
    };

    const iqrLeftPct = toPct(p25);
    const iqrRightPct = toPct(p75);
    const iqrWidthPct = span <= 0.0001 ? 8 : Math.max(2, iqrRightPct - iqrLeftPct);
    const medianPct = toPct(median);

    let sellerPct: number | null = null;
    let sellerPercentile: number | null = null;
    let sellerZone: 'below' | 'sweet' | 'above' | null = null;

    const seller = Number(this.sellerPriceUsd);
    if (this.sellerPriceUsd !== null && Number.isFinite(seller) && seller > 0) {
      sellerPct = toPct(seller);
      sellerZone = seller < p25 ? 'below' : (seller > p75 ? 'above' : 'sweet');

      const activeCleanPrices = (this.snapshot.rows || [])
        .filter(r => !r.excluded && !r.isPriceOutlier && Number(r.priceUsd) > 0)
        .map(r => Number(r.priceUsd));
      const fallbackActivePrices = activeCleanPrices.length > 0
        ? activeCleanPrices
        : (this.snapshot.rows || []).filter(r => !r.excluded && Number(r.priceUsd) > 0).map(r => Number(r.priceUsd));

      if (fallbackActivePrices.length > 0) {
        const belowOrEqual = fallbackActivePrices.filter(p => p <= seller).length;
        sellerPercentile = Math.round((belowOrEqual / fallbackActivePrices.length) * 100);
      } else {
        sellerPercentile = Math.round(toPct(seller));
      }
    }

    return {
      min: safeMin,
      p25,
      median,
      p75,
      max,
      iqrLeftPct,
      iqrWidthPct,
      medianPct,
      sellerPct,
      sellerPercentile,
      sellerZone
    };
  }

  get allTagInsights(): CompetitorTagInsight[] {
    if (!this.snapshot) return [];
    const seen = new Set<string>();
    const out: CompetitorTagInsight[] = [];
    const pushUnique = (items?: CompetitorTagInsight[]) => {
      for (const item of items || []) {
        const key = (item?.tag || '').toLowerCase().trim();
        if (!key || seen.has(key)) continue;
        seen.add(key);
        out.push(item);
      }
    };
    pushUnique(this.snapshot.topTags);
    pushUnique(this.snapshot.leaderTags);
    pushUnique(this.snapshot.opportunityTags);
    return out;
  }

  get leaderTagInsights(): CompetitorTagInsight[] {
    if (!this.snapshot) return [];
    if (Array.isArray(this.snapshot.leaderTags) && this.snapshot.leaderTags.length > 0) {
      return this.snapshot.leaderTags;
    }
    return this.allTagInsights.filter(item => item.tier === 'leader');
  }

  get opportunityTagInsights(): CompetitorTagInsight[] {
    if (!this.snapshot) return [];
    if (Array.isArray(this.snapshot.opportunityTags) && this.snapshot.opportunityTags.length > 0) {
      return this.snapshot.opportunityTags;
    }
    return this.allTagInsights.filter(item => item.tier === 'opportunity');
  }

  get displayedTags(): CompetitorTagInsight[] {
    if (this.tagFilterTab === 'leader') return this.leaderTagInsights.slice(0, 20);
    if (this.tagFilterTab === 'opportunity') return this.opportunityTagInsights.slice(0, 20);
    return this.allTagInsights.slice(0, 24);
  }

  get remainingTagSlots(): number {
    const validCurrent = (this.currentTags || []).filter(tag => (tag || '').trim().length > 0);
    return Math.max(0, 13 - validCurrent.length);
  }

  get baseRowsForCounts(): CompetitorIntelRow[] {
    const rows = this.snapshot?.rows || [];
    return this.hideExcluded ? rows.filter(r => !r.excluded) : rows;
  }

  get bestsellerRowCount(): number {
    return this.baseRowsForCounts.filter(r => r.isBestseller).length;
  }

  get freeShippingRowCount(): number {
    return this.baseRowsForCounts.filter(r => r.hasFreeShipping).length;
  }

  get pinnedRowCount(): number {
    return this.baseRowsForCounts.filter(r => r.pinned).length;
  }

  get filteredRows(): CompetitorIntelRow[] {
    let rows = this.baseRowsForCounts;
    if (this.rowFilter === 'bestseller') {
      rows = rows.filter(r => r.isBestseller);
    } else if (this.rowFilter === 'free_shipping') {
      rows = rows.filter(r => r.hasFreeShipping);
    } else if (this.rowFilter === 'pinned') {
      rows = rows.filter(r => r.pinned);
    }

    const q = (this.tableFilterText || '').trim().toLowerCase();
    if (q) {
      rows = rows.filter(r =>
        (r.title || '').toLowerCase().includes(q) ||
        (r.shopName || '').toLowerCase().includes(q) ||
        (r.tags || []).some(tg => (tg || '').toLowerCase().includes(q))
      );
    }

    return rows;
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
      const prev = changes['snapshot'].previousValue as CompetitorMarketSnapshot | null | undefined;
      const curr = changes['snapshot'].currentValue as CompetitorMarketSnapshot | null | undefined;
      const structureChanged =
        !prev ||
        prev.searchKeyword !== curr?.searchKeyword ||
        (prev.rows?.length || 0) !== (curr?.rows?.length || 0);
      if (structureChanged) {
        setTimeout(() => this.animateContentStagger(), 20);
      }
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

  onSearchKeywordInput(value: string): void {
    this.searchKeyword = value;
    this.searchKeywordChange.emit(value);
  }

  onLimitChange(limit: number): void {
    if (this.scanLimit === limit) return;
    this.scanLimit = limit;
    this.emitScanOptions();
  }

  onSortChange(sortBy: string): void {
    this.scanSortBy = sortBy || 'market_score';
    this.emitScanOptions();
  }

  onExcludeDigitalChange(excludeDigital: boolean): void {
    this.excludeDigital = !!excludeDigital;
    this.emitScanOptions();
  }

  onQueryChipClick(query: string): void {
    const clean = (query || '').trim();
    if (!clean) return;
    this.searchKeyword = clean;
    this.searchKeywordChange.emit(clean);
    this.scanRequested.emit(clean);
  }

  focusSearchInput(): void {
    this.searchInputRef?.nativeElement?.focus();
  }

  setTagFilterTab(tab: 'all' | 'leader' | 'opportunity'): void {
    this.tagFilterTab = tab;
  }

  getBulkFillCandidates(): string[] {
    const remaining = this.remainingTagSlots;
    if (remaining <= 0) return [];

    const pool =
      this.tagFilterTab === 'leader'
        ? this.leaderTagInsights
        : this.tagFilterTab === 'opportunity'
          ? this.opportunityTagInsights
          : this.allTagInsights;

    const preferred = pool.filter(item => item.tier !== 'saturated');
    const saturated = pool.filter(item => item.tier === 'saturated');
    const ordered = [...preferred, ...saturated];

    const picks: string[] = [];
    const seen = new Set<string>();
    for (const item of ordered) {
      const clean = (item?.tag || '').trim();
      const lower = clean.toLowerCase();
      if (!clean || clean.length > 20 || seen.has(lower) || this.isUsed(clean)) continue;
      seen.add(lower);
      picks.push(clean);
      if (picks.length >= remaining) break;
    }
    return picks;
  }

  onBulkFillClick(): void {
    const picks = this.getBulkFillCandidates();
    if (picks.length > 0) {
      this.bulkFillTags.emit(picks);
    }
  }

  setRowFilter(filter: 'all' | 'bestseller' | 'free_shipping' | 'pinned'): void {
    this.rowFilter = filter;
  }

  onHideExcludedChange(hide: boolean): void {
    this.hideExcluded = !!hide;
  }

  onTableFilterTextChange(text: string): void {
    this.tableFilterText = text || '';
  }

  resetTableFilters(): void {
    this.rowFilter = 'all';
    this.hideExcluded = false;
    this.tableFilterText = '';
  }

  togglePromptPreview(): void {
    this.showPromptPreview = !this.showPromptPreview;
  }

  roundNumber(val?: number): number {
    return Math.round(Number(val) || 0);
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
    const lowerTag = (tag || '').toLowerCase();
    return (this.currentTags || []).some(x => (x || '').toLowerCase() === lowerTag);
  }

  trackRow = (_: number, r: { listingId: number }) => r.listingId;

  private emitScanOptions(): void {
    this.scanOptionsChange.emit({
      limit: this.scanLimit,
      sortBy: this.scanSortBy,
      excludeDigital: this.excludeDigital
    });
  }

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
