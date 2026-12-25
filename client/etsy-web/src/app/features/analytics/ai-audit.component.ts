import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { appLogger } from '../../core/utils/app-logger.util';
import { Component, OnInit, inject, signal, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  EtsyApiService,
  ShopListingItemDto,
  SavedListingAuditDto,
  OptimizeListingResponseDto,
  ListingImageDetailDto,
  SyncListingImageItemDto,
  CoverCtrAuditDto,
  AnalyzeListingImagesResultDto,
  UpdateListingImageAltTextItemDto,
  ListingInventoryDto,
  UpdateListingInventoryRequestDto
} from '../../core/services/etsy-api.service';
import { AiSettingsService } from '../../core/services/ai-settings.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { ReviewRefundTabComponent } from './conversion/review-refund-tab.component';
import { VideoStudioTabComponent } from './conversion/video-studio-tab.component';
import { ListingVariationsEditorComponent } from '../../shared/components/listing-variations-editor/listing-variations-editor.component';

type FilterType = 'all' | 'lowSeo' | 'missingTags' | 'hasAudit' | 'zeroFav';
type SortColumn = 'seoScore' | 'aiScore' | 'tags' | 'price' | 'favorites' | 'stock';

export interface EditableListingImage {
  listingImageId: number | null;
  url: string;
  fullUrl: string;
  dataUrl?: string | null;
  fileName?: string | null;
  isNew?: boolean;
  altText: string;
  angleLabel?: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-ai-audit',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective, ReviewRefundTabComponent, VideoStudioTabComponent, ListingVariationsEditorComponent],
  providers: [provideTranslocoScope('analytics')],
  templateUrl: './ai-audit.component.html',
  styleUrls: ['./ai-audit.component.css']
})
export class AiAuditComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private router = inject(Router);
  private transloco = inject(TranslocoService);
  etsyApi = inject(EtsyApiService);
  aiSettings = inject(AiSettingsService);
  readonly Math = Math;
  activeStudioTab: 'seo' | 'reviews' | 'video' = 'seo';
  activeDetailTab: 'seo' | 'images' | 'inventory' = 'seo';
  showBeforeDiff = false;

  // Live Listing Variations & Inventory State
  selectedInventory = signal<ListingInventoryDto | null>(null);
  isLoadingInventory = signal<boolean>(false);
  isSavingInventory = signal<boolean>(false);
  inventoryError = signal<string | null>(null);

  // Listing Image Management State
  listingImages: EditableListingImage[] = [];
  private originalImagesSignature = '';
  activeImageIndex = 0;
  isLoadingImages = false;
  isSyncingImages = false;
  isImageDragOver = false;
  lightboxImageUrl: string | null = null;
  readonly maxListingImages = 10;

  // Image Alt-Text SEO & Visual Cover CTR Audit State
  coverCtrAudit: CoverCtrAuditDto | null = null;
  isAnalyzingImages = false;
  isSavingAltText = false;
  showAltTextModal = false;

  // Data & State
  listings: ShopListingItemDto[] = [];
  filteredListings: ShopListingItemDto[] = [];
  selectedListing: ShopListingItemDto | null = null;
  isLoading = false;
  isAuditingSelected = false;
  isBatchAuditing = false;
  batchProgress = { current: 0, total: 0 };
  isUpdatingEtsy = false;
  inlineUpdateError: string | null = null;
  showConfirmPushModal = false;
  toastMessage: string | null = null;
  toastType: 'success' | 'error' | 'info' = 'info';

  // Filters, Search & Sort
  activeFilter: FilterType = 'all';
  searchQuery = '';
  fetchLimit = 25;
  sortColumn: SortColumn | null = null;
  sortDirection: 'asc' | 'desc' = 'asc';

  // Pagination
  currentPage = 1;
  pageSize = 15;

  // AI Editor / After Fields
  afterTitle = '';
  titleSuggestions: string[] = [];
  afterTags: string[] = [];
  afterMaterials: string[] = [];
  newMaterialInput = '';
  afterDescription = '';
  aiCritique = '';
  riskWarnings: string[] = [];
  checklist: string[] = [];
  aiScoreAfter: number | null = null;
  aiModelUsed = '';
  aiProviderUsed = '';
  newTagInput = '';
  private batchCancelRequested = false;

  // AI Settings Dialog
  showSettingsModal = false;
  get selectedAiModel(): string {
    return this.aiSettings.activeBadgeTextClean();
  }

  getActiveApiKey(): string {
    const s = this.aiSettings.settings();
    switch (s.provider) {
      case 'Gemini': return (s.geminiApiKey || '').trim();
      case 'DeepSeek': return (s.deepSeekApiKey || '').trim();
      case 'Evren': return (s.evrenApiKey || '').trim();
      case 'OpenAI': return (s.openAiApiKey || '').trim();
      case 'Claude': return (s.claudeApiKey || '').trim();
      case 'Grok': return (s.grokApiKey || '').trim();
      default: return '';
    }
  }

  openGlobalAiModelHub(): void {
    this.showSettingsModal = false;
    this.aiSettings.openAiSettingsModal();
  }
  focusKeywords = '';
  targetBuyerPersona = 'Hediye arayanlar, düğün ve özel gün alıcıları, estetik ev dekorasyonu sevenler';
  aiTone = 'Profesyonel & İkna Edici';

  // KPIs
  get totalCount(): number {
    return this.listings.length;
  }

  get averageSeoScore(): number {
    if (this.listings.length === 0) return 0;
    const sum = this.listings.reduce((acc, l) => acc + (l.seoScore || 0), 0);
    return Math.round(sum / this.listings.length);
  }

  get criticalCount(): number {
    return this.listings.filter(l => (l.seoScore || 0) < 60).length;
  }

  get optimizedCount(): number {
    return this.listings.filter(l => l.hasSavedAudit).length;
  }

  get lowSeoCount(): number {
    return this.criticalCount;
  }

  get missingTagCount(): number {
    return this.listings.filter(l => (l.tags?.length || 0) < 13).length;
  }

  get zeroFavCount(): number {
    return this.listings.filter(l => ((l.numFavorers != null ? l.numFavorers : l.favorites) || 0) === 0).length;
  }

  // Pagination Computed
  get totalPages(): number {
    return Math.max(1, Math.ceil(this.filteredListings.length / this.pageSize));
  }

  get paginatedListings(): ShopListingItemDto[] {
    const startIndex = (this.currentPage - 1) * this.pageSize;
    return this.filteredListings.slice(startIndex, startIndex + this.pageSize);
  }

  get startIndexDisplay(): number {
    if (this.filteredListings.length === 0) return 0;
    return (this.currentPage - 1) * this.pageSize + 1;
  }

  get endIndexDisplay(): number {
    return Math.min(this.currentPage * this.pageSize, this.filteredListings.length);
  }

  ngOnInit(): void {
    this.loadListings();
  }

  loadListings(): void {
    this.isLoading = true;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.loadingListings'), 'info');

    this.etsyApi.getShopActiveListings(undefined, this.fetchLimit).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (data) => {
        this.isLoading = false;
        this.listings = data || [];
        this.applyFilter();

        if (this.listings.length > 0) {
          this.selectListing(this.listings[0]);
          this.showToast(this.transloco.translate('analytics.aiAudit.messages.listingsLoaded', { count: this.listings.length }), 'success');
        } else {
          this.selectedListing = null;
          this.showToast(this.transloco.translate('analytics.aiAudit.messages.noActiveListings'), 'info');
        }
      },
      error: (err) => {
        this.isLoading = false;
        appLogger.error('Listings fetch error:', err);
        const errDetail = err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.connectionError');
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.listingsLoadFailed', { detail: errDetail }), 'error');
      }
    });
  }

  selectListing(listing: ShopListingItemDto): void {
    this.selectedListing = listing;
    this.newTagInput = '';
    this.inlineUpdateError = null;
    this.showConfirmPushModal = false;
    this.loadListingImages(listing);
    this.loadListingInventory(listing.listingId);

    if (listing.savedAudit || (listing.hasSavedAudit && listing.resultJson)) {
      this.populateFromAudit(listing.savedAudit || {
        resultJson: listing.resultJson,
        optimizedSeoScore: listing.aiScore,
        status: listing.status,
        title: listing.title
      });
    } else {
      // Initialize with current listing content as baseline
      this.afterTitle = listing.title;
      this.titleSuggestions = [];
      this.afterTags = [...(listing.tags || [])];
      this.afterMaterials = [...(listing.materials || [])];
      this.afterDescription = listing.description;
      this.aiCritique = listing.riskWarnings && listing.riskWarnings.length > 0
        ? this.transloco.translate('analytics.aiAudit.messages.critiqueRiskDetected')
        : '';
      this.riskWarnings = [...(listing.riskWarnings || [])];
      this.checklist = [];
      this.aiScoreAfter = null;
      this.aiModelUsed = this.aiSettings.activeModelName();
      this.aiProviderUsed = this.transloco.translate('analytics.aiAudit.messages.liveApiProvider', { provider: this.aiSettings.activeProvider() });
    }
  }

  populateFromAudit(audit: any): void {
    if (!audit) return;

    let parsedResult: any = null;
    const rawJson = audit.resultJson || audit.ResultJson;
    if (rawJson) {
      try {
        parsedResult = typeof rawJson === 'string' ? JSON.parse(rawJson) : rawJson;
      } catch (e) {
        appLogger.warn('Audit resultJson parse error:', e);
      }
    }

    const titleSuggestions: string[] = parsedResult?.TitleSuggestions || parsedResult?.titleSuggestions || [];
    const tagSuggestions: string[] = parsedResult?.TagSuggestions || parsedResult?.tagSuggestions || [];
    const materialSuggestions: string[] = parsedResult?.MaterialSuggestions || parsedResult?.materialSuggestions || [];
    const descDraft: string = parsedResult?.DescriptionDraft || parsedResult?.descriptionDraft || '';
    const risks: string[] = parsedResult?.RiskWarnings || parsedResult?.riskWarnings || [];
    const actions: string[] = parsedResult?.ActionChecklist || parsedResult?.actionChecklist || [];
    const critique: string = parsedResult?.SeoCritique || parsedResult?.seoCritique || '';
    const scoreAfter: number = audit.seoScoreAfter || audit.optimizedSeoScore || parsedResult?.OptimizedSeoScore || 0;

    this.titleSuggestions = titleSuggestions;
    this.afterTitle = audit.optimizedTitle || titleSuggestions[0] || audit.title || '';
    this.afterMaterials = materialSuggestions.length > 0
      ? [...materialSuggestions]
      : [...(this.selectedListing?.materials || [])];

    if (audit.optimizedTagsJson) {
      try {
        this.afterTags = JSON.parse(audit.optimizedTagsJson);
      } catch {
        this.afterTags = [];
      }
    } else if (audit.optimizedTags && Array.isArray(audit.optimizedTags)) {
      this.afterTags = audit.optimizedTags;
    } else if (tagSuggestions.length > 0) {
      this.afterTags = tagSuggestions;
    } else {
      this.afterTags = [];
    }

    this.afterDescription = audit.optimizedDescription || descDraft || '';
    this.aiScoreAfter = scoreAfter > 0 ? scoreAfter : null;
    this.aiModelUsed = audit.aiModel || audit.model || parsedResult?.ExecutedModel || this.selectedAiModel;
    this.aiProviderUsed = audit.provider || parsedResult?.ExecutedProvider || this.transloco.translate('analytics.aiAudit.messages.liveApiProvider', { provider: this.aiSettings.activeProvider() });

    if (audit.riskWarningsJson) {
      try {
        this.riskWarnings = JSON.parse(audit.riskWarningsJson);
      } catch {
        this.riskWarnings = [];
      }
    } else if (risks.length > 0) {
      this.riskWarnings = risks;
    } else {
      this.riskWarnings = [];
    }

    if (audit.checklistJson) {
      try {
        this.checklist = JSON.parse(audit.checklistJson);
      } catch {
        this.checklist = [];
      }
    } else if (actions.length > 0) {
      this.checklist = actions;
    } else {
      this.checklist = [];
    }

    this.aiCritique = critique || this.transloco.translate('analytics.aiAudit.messages.critiqueLoadedFromAudit');
  }

  setFilter(filter: FilterType): void {
    this.activeFilter = filter;
    this.currentPage = 1;
    this.applyFilter();
  }

  onSearchChange(): void {
    this.currentPage = 1;
    this.applyFilter();
  }

  toggleSort(column: SortColumn): void {
    if (this.sortColumn === column) {
      this.sortDirection = this.sortDirection === 'asc' ? 'desc' : 'asc';
    } else {
      this.sortColumn = column;
      this.sortDirection = 'asc';
    }
    this.currentPage = 1;
    this.applyFilter();
  }

  private getSortValue(item: ShopListingItemDto, col: SortColumn): number {
    switch (col) {
      case 'seoScore': return item.seoScore ?? 0;
      case 'aiScore': return item.aiScore ?? -1;
      case 'tags': return item.tags?.length ?? 0;
      case 'price': return item.priceAmount ?? item.price ?? 0;
      case 'favorites': return (item.numFavorers != null ? item.numFavorers : item.favorites) ?? 0;
      case 'stock': return item.quantity ?? 0;
    }
  }

  applyFilter(): void {
    let result = [...this.listings];

    // Filter Chips
    if (this.activeFilter === 'lowSeo') {
      result = result.filter(l => (l.seoScore || 0) < 60);
    } else if (this.activeFilter === 'missingTags') {
      result = result.filter(l => (l.tags?.length || 0) < 13);
    } else if (this.activeFilter === 'hasAudit') {
      result = result.filter(l => l.hasSavedAudit);
    } else if (this.activeFilter === 'zeroFav') {
      result = result.filter(l => ((l.numFavorers != null ? l.numFavorers : l.favorites) || 0) === 0);
    }

    // Search query
    if (this.searchQuery.trim()) {
      const q = this.searchQuery.trim().toLowerCase();
      result = result.filter(l =>
        l.title.toLowerCase().includes(q) ||
        l.listingId.toString().includes(q) ||
        (l.tags && l.tags.some(t => t.toLowerCase().includes(q)))
      );
    }

    // Sort
    if (this.sortColumn) {
      const col = this.sortColumn;
      const dir = this.sortDirection === 'asc' ? 1 : -1;
      result.sort((a, b) => (this.getSortValue(a, col) - this.getSortValue(b, col)) * dir);
    }

    this.filteredListings = result;

    // Maintain selection or select first
    if (this.selectedListing && !this.filteredListings.some(l => l.listingId === this.selectedListing?.listingId)) {
      if (this.filteredListings.length > 0) {
        this.selectListing(this.filteredListings[0]);
      } else {
        this.selectedListing = null;
      }
    }
  }

  // ── AI Optimization Actions ───────────────────────────────────────────────
  runAiOptimizationForSelected(): void {
    if (!this.selectedListing) return;

    const settings = this.aiSettings.settings();
    const isStrict = settings.strictNeverOffline;
    const apiKey = this.getActiveApiKey();

    if (isStrict && !apiKey && settings.provider !== 'Offline') {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.strictApiKeyMissing', { provider: settings.provider }), 'error');
      return;
    }

    this.isAuditingSelected = true;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.optimizingListing', {
      listingId: this.selectedListing.listingId,
      model: this.aiSettings.activeBadgeTextClean()
    }), 'info');

    const payload = {
      shopId: this.etsyApi.activeShopId(),
      title: this.selectedListing.title,
      tags: this.selectedListing.tags,
      description: this.selectedListing.description,
      focusKeywords: this.focusKeywords,
      targetBuyerPersona: this.targetBuyerPersona,
      tone: this.aiTone,
      model: this.aiSettings.activeModelName(),
      apiKey: apiKey,
      provider: settings.provider
    };

    this.etsyApi.optimizeListingWithAi(this.selectedListing.listingId, payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res: OptimizeListingResponseDto) => {
        this.isAuditingSelected = false;
        if (res.success) {
          this.afterTitle = res.optimizedTitle;
          this.titleSuggestions = res.titleSuggestions && res.titleSuggestions.length > 0
            ? res.titleSuggestions
            : (res.optimizedTitle ? [res.optimizedTitle] : []);
          this.afterTags = res.optimizedTags || [];
          this.afterMaterials = res.materialSuggestions && res.materialSuggestions.length > 0
            ? [...res.materialSuggestions]
            : [...(this.selectedListing?.materials || [])];
          this.afterDescription = res.optimizedDescription;
          this.aiCritique = res.critique || this.transloco.translate('analytics.aiAudit.messages.critiqueCompleted');
          this.riskWarnings = res.riskWarnings || [];
          this.checklist = res.checklist || [];
          this.aiScoreAfter = res.seoScoreAfter;
          this.aiModelUsed = res.aiModel || res.model || this.selectedAiModel;
          this.aiProviderUsed = res.provider || this.transloco.translate('analytics.aiAudit.messages.liveApiProvider', { provider: this.aiSettings.activeProvider() });

          // Update in-memory item
          if (this.selectedListing) {
            this.selectedListing.aiScore = res.seoScoreAfter;
            this.selectedListing.hasSavedAudit = true;
            this.selectedListing.status = res.riskWarnings && res.riskWarnings.length > 0 ? '⚠️ AI: Risk Var' : '✨ AI: Hazır';
            this.selectedListing.riskWarnings = res.riskWarnings || [];
            this.selectedListing.savedAudit = {
              id: 0,
              shopId: this.etsyApi.activeShopId(),
              listingId: this.selectedListing.listingId.toString(),
              originalTitle: this.selectedListing.title,
              originalTagsJson: JSON.stringify(this.selectedListing.tags || []),
              originalDescription: this.selectedListing.description,
              optimizedTitle: res.optimizedTitle,
              optimizedTagsJson: JSON.stringify(res.optimizedTags || []),
              optimizedDescription: res.optimizedDescription,
              aiModel: res.aiModel,
              seoScoreBefore: res.seoScoreBefore,
              seoScoreAfter: res.seoScoreAfter,
              riskWarningsJson: JSON.stringify(res.riskWarnings || []),
              checklistJson: JSON.stringify(res.checklist || []),
              isAppliedToEtsy: false,
              createdAt: new Date().toISOString()
            };
          }

          this.showToast(this.transloco.translate('analytics.aiAudit.messages.optimizeSuccess', {
            listingId: res.listingId,
            provider: this.aiProviderUsed,
            score: res.seoScoreAfter
          }), 'success');
        } else {
          this.showToast(this.transloco.translate('analytics.aiAudit.messages.optimizeIncomplete', {
            message: res.message || this.transloco.translate('analytics.aiAudit.messages.unknownError')
          }), 'error');
        }
      },
      error: (err) => {
        this.isAuditingSelected = false;
        appLogger.error('AI optimize error:', err);
        const msg = err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.aiServiceNoResponse');
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.optimizeError', { message: msg }), 'error');
      }
    });
  }

  runBatchAiAudit(): void {
    if (this.filteredListings.length === 0) return;
    if (this.isBatchAuditing) return;

    const targets = this.filteredListings.filter(l => !l.hasSavedAudit || (l.seoScore || 0) < 70);
    if (targets.length === 0) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.allFilteredAlreadyOptimized'), 'info');
      return;
    }

    const settings = this.aiSettings.settings();
    const isStrict = settings.strictNeverOffline;
    const apiKey = this.getActiveApiKey();

    if (isStrict && !apiKey && settings.provider !== 'Offline') {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.strictApiKeyMissing', { provider: settings.provider }), 'error');
      return;
    }

    if (!confirm(this.transloco.translate('analytics.aiAudit.batch.confirmPrompt', {
      count: targets.length,
      model: this.aiSettings.activeBadgeTextClean()
    }))) {
      return;
    }

    this.batchCancelRequested = false;
    this.isBatchAuditing = true;
    this.batchProgress = { current: 0, total: targets.length };

    const processNext = (index: number) => {
      if (this.batchCancelRequested) {
        this.isBatchAuditing = false;
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.batchStopped', {
          current: this.batchProgress.current,
          total: targets.length
        }), 'info');
        return;
      }
      if (index >= targets.length) {
        this.isBatchAuditing = false;
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.batchCompleted', { count: targets.length }), 'success');
        return;
      }

      const item = targets[index];
      this.batchProgress.current = index + 1;

      const payload = {
        shopId: this.etsyApi.activeShopId(),
        title: item.title,
        tags: item.tags,
        description: item.description,
        focusKeywords: this.focusKeywords,
        targetBuyerPersona: this.targetBuyerPersona,
        tone: this.aiTone,
        model: this.aiSettings.activeModelName(),
        apiKey: apiKey,
        provider: settings.provider
      };

      this.etsyApi.optimizeListingWithAi(item.listingId, payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: (res) => {
          if (res.success) {
            item.aiScore = res.seoScoreAfter;
            item.hasSavedAudit = true;
            item.status = res.riskWarnings && res.riskWarnings.length > 0 ? '⚠️ AI: Risk Var' : '✨ AI: Hazır';
            item.riskWarnings = res.riskWarnings || [];
            if (this.selectedListing?.listingId === item.listingId) {
              this.populateFromAudit({
                id: 0,
                shopId: this.etsyApi.activeShopId(),
                listingId: item.listingId.toString(),
                originalTitle: item.title,
                originalTagsJson: JSON.stringify(item.tags || []),
                originalDescription: item.description,
                optimizedTitle: res.optimizedTitle,
                optimizedTagsJson: JSON.stringify(res.optimizedTags || []),
                optimizedDescription: res.optimizedDescription,
                aiModel: res.aiModel,
                seoScoreBefore: res.seoScoreBefore,
                seoScoreAfter: res.seoScoreAfter,
                riskWarningsJson: JSON.stringify(res.riskWarnings || []),
                checklistJson: JSON.stringify(res.checklist || []),
                isAppliedToEtsy: false,
                createdAt: new Date().toISOString()
              });
            }
          }
          scheduleOnPushTimeout(this._onPushCdr, () => processNext(index + 1), 800);
        },
        error: (err) => {
          appLogger.warn(`Batch item error on ${item.listingId}:`, err);
          scheduleOnPushTimeout(this._onPushCdr, () => processNext(index + 1), 800);
        }
      });
    };

    processNext(0);
  }

  cancelBatchAudit(): void {
    this.batchCancelRequested = true;
  }

  // ── Etsy Direct Update ───────────────────────────────────────────────────
  updateListingOnEtsy(): void {
    if (!this.selectedListing || this.isUpdatingEtsy) return;
    this.inlineUpdateError = null;

    // Validation matching Etsy API constraints
    if (!this.afterTitle || this.afterTitle.trim().length === 0) {
      const msg = this.transloco.translate('analytics.aiAudit.messages.titleEmpty');
      this.inlineUpdateError = msg;
      this.showToast(msg, 'error');
      return;
    }

    if (this.afterTitle.length > 140) {
      const msg = this.transloco.translate('analytics.aiAudit.messages.titleTooLong', { length: this.afterTitle.length });
      this.inlineUpdateError = msg;
      this.showToast(msg, 'error');
      return;
    }

    if ((this.afterTitle.match(/&/g) || []).length > 1) {
      const msg = this.transloco.translate('analytics.aiAudit.messages.titleMultipleAmpersands');
      this.inlineUpdateError = msg;
      this.showToast(msg, 'error');
      return;
    }

    if (this.afterTags.length > 13) {
      const msg = this.transloco.translate('analytics.aiAudit.messages.tagsTooMany', { count: this.afterTags.length });
      this.inlineUpdateError = msg;
      this.showToast(msg, 'error');
      return;
    }

    const invalidTag = this.afterTags.find(t => t.length > 20);
    if (invalidTag) {
      const msg = this.transloco.translate('analytics.aiAudit.messages.tagTooLong', { tag: invalidTag, length: invalidTag.length });
      this.inlineUpdateError = msg;
      this.showToast(msg, 'error');
      return;
    }

    this.showConfirmPushModal = true;
  }

  confirmUpdateListingOnEtsy(): void {
    if (!this.selectedListing || this.isUpdatingEtsy) return;
    this.showConfirmPushModal = false;
    this.inlineUpdateError = null;
    this.isUpdatingEtsy = true;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.uploadingToEtsy'), 'info');

    const payload = {
      title: this.afterTitle.trim(),
      description: this.afterDescription.trim(),
      tags: this.afterTags,
      materials: this.afterMaterials
    };

    this.etsyApi.updateEtsyListing(this.selectedListing.listingId, payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.isUpdatingEtsy = false;
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.etsyUpdateSuccess', { listingId: this.selectedListing?.listingId }), 'success');

        if (this.selectedListing) {
          this.selectedListing.title = this.afterTitle;
          this.selectedListing.tags = [...this.afterTags];
          this.selectedListing.materials = [...this.afterMaterials];
          this.selectedListing.description = this.afterDescription;
          this.selectedListing.seoScore = this.aiScoreAfter || 95;
          if (this.selectedListing.savedAudit) {
            this.selectedListing.savedAudit.isAppliedToEtsy = true;
            this.selectedListing.savedAudit.appliedAt = new Date().toISOString();
          }
        }
      },
      error: (err) => {
        this.isUpdatingEtsy = false;
        appLogger.error('Update Etsy listing error:', err);
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.etsyUpdateRejected');
        const updateError = this.transloco.translate('analytics.aiAudit.messages.etsyUpdateError', { message: msg });
        this.inlineUpdateError = updateError;
        this.showToast(updateError, 'error');
      }
    });
  }

  // ── Helper Actions ────────────────────────────────────────────────────────
  selectTitleSuggestion(title: string): void {
    this.afterTitle = title;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.altTitleSelected'), 'info');
  }

  addMaterial(): void {
    const mat = this.newMaterialInput.trim();
    if (!mat) return;
    if (this.afterMaterials.length >= 13) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.materialsTooMany'), 'error');
      return;
    }
    if (mat.length > 45) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.materialTooLong', { length: mat.length }), 'error');
      return;
    }
    if (!this.afterMaterials.some(m => m.toLowerCase() === mat.toLowerCase())) {
      this.afterMaterials.push(mat);
    }
    this.newMaterialInput = '';
  }

  removeMaterial(index: number): void {
    this.afterMaterials.splice(index, 1);
  }

  resetToOriginal(): void {
    if (!this.selectedListing) return;
    this.afterTitle = this.selectedListing.title;
    this.afterTags = [...(this.selectedListing.tags || [])];
    this.afterMaterials = [...(this.selectedListing.materials || [])];
    this.afterDescription = this.selectedListing.description;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.resetToOriginal'), 'info');
  }

  formatDescriptionTemplate(): void {
    if (!this.selectedListing) return;

    const baseDesc = (this.afterDescription || this.selectedListing.description || '').trim();

    const formatted = `✦ HIGHLIGHTS ✦
${baseDesc}

✦ DIMENSIONS & MATERIALS ✦
- Crafted with durable, high-quality materials for long-lasting display and daily use.
- Please check the listing photos and variations for exact sizing and color options.

✦ PERSONALIZATION & CUSTOM ORDERS ✦
- Looking for a custom size, color, or gift note? Leave a note at checkout or message us before ordering.

✦ SHIPPING & PACKAGING ✦
- Carefully packed with protective materials and dispatched within 1-3 business days.
- All orders ship with international tracking for safe delivery.

✦ CARE INSTRUCTIONS ✦
- Wipe gently with a soft, dry or slightly damp cloth. Avoid harsh chemicals.`;

    this.afterDescription = formatted;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.templateApplied'), 'success');
  }

  copySuggestionToClipboard(): void {
    if (!this.afterTitle) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.nothingToCopy'), 'info');
      return;
    }

    const titleHeader = this.transloco.translate('analytics.aiAudit.messages.clipboardTitleHeader');
    const tagsHeader = this.transloco.translate('analytics.aiAudit.messages.clipboardTagsHeader', { count: this.afterTags.length });
    const descHeader = this.transloco.translate('analytics.aiAudit.messages.clipboardDescHeader');
    const textToCopy = `${titleHeader}\n${this.afterTitle}\n\n${tagsHeader}\n${this.afterTags.join(', ')}\n\n${descHeader}\n${this.afterDescription}`;

    navigator.clipboard.writeText(textToCopy).then(() => {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.copiedToClipboard'), 'success');
    }).catch(() => {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.copyFailed'), 'error');
    });
  }

  addTag(): void {
    const tag = this.newTagInput.trim().toLowerCase();
    if (!tag) return;

    if (this.afterTags.length >= 13) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.tagMax13'), 'error');
      return;
    }

    if (tag.length > 20) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.tagMax20', { tag, length: tag.length }), 'error');
      return;
    }

    if (this.afterTags.includes(tag)) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.tagDuplicate'), 'info');
      return;
    }

    this.afterTags.push(tag);
    this.newTagInput = '';
  }

  removeTag(index: number): void {
    this.afterTags.splice(index, 1);
  }

  // ── Pagination Actions ────────────────────────────────────────────────────
  firstPage(): void {
    this.currentPage = 1;
  }

  prevPage(): void {
    if (this.currentPage > 1) this.currentPage--;
  }

  nextPage(): void {
    if (this.currentPage < this.totalPages) this.currentPage++;
  }

  lastPage(): void {
    this.currentPage = this.totalPages;
  }

  // ── Listing Image Management ──────────────────────────────────────────────
  get activePreviewUrl(): string {
    const active = this.listingImages[this.activeImageIndex] || this.listingImages[0];
    return active?.url || this.selectedListing?.primaryImageUrl || this.selectedListing?.thumbnail || '';
  }

  get activeFullPreviewUrl(): string {
    const active = this.listingImages[this.activeImageIndex] || this.listingImages[0];
    return active?.fullUrl || active?.url || this.activePreviewUrl;
  }

  get pendingImageChangesCount(): number {
    if (!this.originalImagesSignature) return 0;
    const current = this.buildImagesSignature(this.listingImages);
    if (current === this.originalImagesSignature) return 0;

    const origIds: (number | null)[] = JSON.parse(this.originalImagesSignature);
    let changes = 0;
    const newCount = this.listingImages.filter(i => i.isNew).length;
    changes += newCount;

    const currentIds = new Set(this.listingImages.filter(i => i.listingImageId).map(i => i.listingImageId));
    for (const id of origIds) {
      if (id && !currentIds.has(id)) changes++;
    }

    // Check rank changes for remaining existing images
    this.listingImages.forEach((img, idx) => {
      if (!img.isNew && img.listingImageId && origIds[idx] !== img.listingImageId) {
        changes++;
      }
    });

    return Math.max(changes, 1);
  }

  private buildImagesSignature(imgs: EditableListingImage[]): string {
    return JSON.stringify(imgs.map(i => (i.isNew ? `new:${i.fileName || i.url.slice(0, 32)}` : i.listingImageId)));
  }

  loadListingImages(listing: ShopListingItemDto): void {
    this.isLoadingImages = true;
    this.activeImageIndex = 0;
    this.coverCtrAudit = null;
    const fallbackUrls = (listing.images && listing.images.length > 0)
      ? listing.images
      : (listing.primaryImageUrl ? [listing.primaryImageUrl] : []);

    this.listingImages = fallbackUrls.map(u => ({
      listingImageId: null,
      url: u,
      fullUrl: u,
      isNew: false,
      altText: ''
    }));
    this.originalImagesSignature = '';

    this.etsyApi.getListingImages(listing.listingId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (imgs: ListingImageDetailDto[]) => {
        if (this.selectedListing?.listingId !== listing.listingId) return;
        this.isLoadingImages = false;
        if (imgs && imgs.length > 0) {
          this.listingImages = imgs.map(i => ({
            listingImageId: i.listingImageId,
            url: i.url570xN || i.urlFullxfull || i.url75x75,
            fullUrl: i.urlFullxfull || i.url570xN,
            isNew: false,
            altText: i.altText || ''
          }));
          this.originalImagesSignature = this.buildImagesSignature(this.listingImages);
        } else {
          this.originalImagesSignature = this.buildImagesSignature(this.listingImages);
        }
      },
      error: () => {
        this.isLoadingImages = false;
        this.originalImagesSignature = this.buildImagesSignature(this.listingImages);
      }
    });
  }

  selectImageIndex(index: number): void {
    if (index >= 0 && index < this.listingImages.length) {
      this.activeImageIndex = index;
    }
  }

  moveImage(index: number, delta: number, event?: Event): void {
    event?.stopPropagation();
    const target = index + delta;
    if (target < 0 || target >= this.listingImages.length) return;
    const copy = [...this.listingImages];
    const [moved] = copy.splice(index, 1);
    copy.splice(target, 0, moved);
    this.listingImages = copy;
    if (this.activeImageIndex === index) {
      this.activeImageIndex = target;
    } else if (this.activeImageIndex === target) {
      this.activeImageIndex = index;
    }
  }

  setAsCover(index: number, event?: Event): void {
    event?.stopPropagation();
    if (index <= 0 || index >= this.listingImages.length) return;
    const copy = [...this.listingImages];
    const [moved] = copy.splice(index, 1);
    copy.unshift(moved);
    this.listingImages = copy;
    this.activeImageIndex = 0;
  }

  removeImage(index: number, event?: Event): void {
    event?.stopPropagation();
    if (this.listingImages.length <= 1) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.minOneImage'), 'error');
      return;
    }
    this.listingImages = this.listingImages.filter((_, i) => i !== index);
    if (this.activeImageIndex >= this.listingImages.length) {
      this.activeImageIndex = Math.max(0, this.listingImages.length - 1);
    }
  }

  onImageFilesSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (input.files && input.files.length > 0) {
      this.processImageFiles(Array.from(input.files));
      input.value = '';
    }
  }

  onImageDragOver(event: DragEvent): void {
    event.preventDefault();
    this.isImageDragOver = true;
  }

  onImageDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.isImageDragOver = false;
  }

  onImageDrop(event: DragEvent): void {
    event.preventDefault();
    this.isImageDragOver = false;
    if (event.dataTransfer?.files && event.dataTransfer.files.length > 0) {
      this.processImageFiles(Array.from(event.dataTransfer.files));
    }
  }

  private processImageFiles(files: File[]): void {
    const remaining = this.maxListingImages - this.listingImages.length;
    if (remaining <= 0) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.maxImagesReached', { max: this.maxListingImages }), 'error');
      return;
    }

    const validFiles = files
      .filter(f => f.type.startsWith('image/'))
      .slice(0, remaining);

    if (validFiles.length === 0) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.invalidImageFile'), 'error');
      return;
    }

    const targetListingId = this.selectedListing?.listingId;
    for (const file of validFiles) {
      const reader = new FileReader();
      reader.onload = () => {
        if (this.selectedListing?.listingId !== targetListingId) return;
        const dataUrl = reader.result as string;
        if (!dataUrl) return;
        this.listingImages = [
          ...this.listingImages,
          {
            listingImageId: null,
            url: dataUrl,
            fullUrl: dataUrl,
            dataUrl,
            fileName: file.name,
            isNew: true,
            altText: ''
          }
        ];
        this.activeImageIndex = this.listingImages.length - 1;
        this._onPushCdr.markForCheck();
      };
      reader.readAsDataURL(file);
    }
  }

  syncImagesToEtsy(): void {
    if (!this.selectedListing || this.isSyncingImages) return;
    if (this.listingImages.length === 0) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.minOneImage'), 'error');
      return;
    }

    const items: SyncListingImageItemDto[] = this.listingImages.map((img, idx) => ({
      listingImageId: img.isNew ? null : img.listingImageId,
      dataUrl: img.isNew ? img.dataUrl : null,
      fileName: img.isNew ? img.fileName : null,
      rank: idx + 1
    }));

    this.isSyncingImages = true;
    const targetListing = this.selectedListing;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.syncingImagesToast', { listingId: targetListing.listingId }), 'info');

    this.etsyApi.syncListingImages(targetListing.listingId, items).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isSyncingImages = false;
        if (res?.images && res.images.length > 0) {
          this.listingImages = res.images.map(i => ({
            listingImageId: i.listingImageId,
            url: i.url570xN || i.urlFullxfull || i.url75x75,
            fullUrl: i.urlFullxfull || i.url570xN,
            isNew: false,
            altText: i.altText || ''
          }));
          this.originalImagesSignature = this.buildImagesSignature(this.listingImages);
          this.activeImageIndex = 0;

          const newCover = this.listingImages[0]?.url;
          if (newCover) {
            targetListing.primaryImageUrl = newCover;
            targetListing.thumbnail = newCover;
            targetListing.images = this.listingImages.map(i => i.url);
          }
        }
        this.showToast(
          this.transloco.translate('analytics.aiAudit.messages.syncImagesSuccess', {
            uploaded: res.uploadedCount,
            reordered: res.reorderedCount,
            deleted: res.deletedCount
          }),
          'success'
        );
      },
      error: (err) => {
        this.isSyncingImages = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.syncImagesFallbackError');
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.syncImagesError', { message: msg }), 'error');
      }
    });
  }

  openImageInAiStudio(): void {
    if (!this.selectedListing) return;
    const url = this.activeFullPreviewUrl;
    if (!url || url.startsWith('data:')) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.studioRequiresUploadedImage'), 'info');
      return;
    }
    this.router.navigate(['/ai-studio'], {
      queryParams: {
        imageUrl: url,
        title: this.selectedListing.title,
        listingId: this.selectedListing.listingId
      }
    });
  }

  openLightbox(url: string, event?: Event): void {
    event?.stopPropagation();
    if (url) this.lightboxImageUrl = url;
  }

  closeLightbox(): void {
    this.lightboxImageUrl = null;
  }

  // ── Görsel Alt-Text SEO & Tahmini Kapak CTR Analizi ───────────────────────
  get altTextFilledCount(): number {
    return this.listingImages.filter(i => (i.altText || '').trim().length > 0).length;
  }

  analyzeImagesWithAi(): void {
    if (!this.selectedListing || this.listingImages.length === 0 || this.isAnalyzingImages) return;

    const targetListing = this.selectedListing;
    const settings = this.aiSettings.settings();
    const apiKey = this.getActiveApiKey();

    this.isAnalyzingImages = true;
    this.showToast(this.transloco.translate('analytics.aiAudit.messages.analyzingImagesToast'), 'info');

    this.etsyApi.analyzeListingImages(targetListing.listingId, {
      shopId: this.etsyApi.activeShopId(),
      title: targetListing.title,
      provider: settings.provider,
      model: this.aiSettings.activeModelName(),
      apiKey
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res: AnalyzeListingImagesResultDto) => {
        if (this.selectedListing?.listingId !== targetListing.listingId) return;
        this.isAnalyzingImages = false;
        this.coverCtrAudit = res.coverCtr;

        if (res.altTextSuggestions && res.altTextSuggestions.length > 0) {
          for (const suggestion of res.altTextSuggestions) {
            const match = this.listingImages.find(
              (img, idx) =>
                (suggestion.listingImageId > 0 && img.listingImageId === suggestion.listingImageId) ||
                idx + 1 === suggestion.rank
            );
            if (match) {
              match.altText = suggestion.suggestedAltText;
              match.angleLabel = suggestion.angleLabel;
            }
          }
        }

        this.showToast(
          res.coverCtr?.isVisionAnalyzed
            ? this.transloco.translate('analytics.aiAudit.messages.visionAnalysisSuccess', { score: res.coverCtr.overallScore })
            : this.transloco.translate('analytics.aiAudit.messages.altTextDraftsSuccess', { score: res.coverCtr?.overallScore ?? 0 }),
          'success'
        );
      },
      error: (err) => {
        this.isAnalyzingImages = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.imageAnalysisFallbackError');
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.imageAnalysisError', { message: msg }), 'error');
      }
    });
  }

  openAltTextModal(): void {
    if (this.listingImages.length === 0) return;
    this.showAltTextModal = true;
  }

  closeAltTextModal(): void {
    this.showAltTextModal = false;
  }

  saveAltTextsToEtsy(): void {
    if (!this.selectedListing || this.isSavingAltText) return;
    const targetListing = this.selectedListing;

    const items: UpdateListingImageAltTextItemDto[] = [];
    for (let i = 0; i < this.listingImages.length; i++) {
      const img = this.listingImages[i];
      if (!img.listingImageId) continue;
      const trimmed = (img.altText || '').trim();
      if (trimmed.length > 250) {
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.altTextTooLong', { index: i + 1, length: trimmed.length }), 'error');
        return;
      }
      items.push({
        listingImageId: img.listingImageId,
        rank: i + 1,
        altText: trimmed
      });
    }

    if (items.length === 0) {
      this.showToast(this.transloco.translate('analytics.aiAudit.messages.noExistingImagesForAltText'), 'info');
      return;
    }

    this.isSavingAltText = true;
    this.etsyApi.updateListingImagesAltText(targetListing.listingId, items).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isSavingAltText = false;
        if (this.selectedListing?.listingId === targetListing.listingId && res.images) {
          for (const updated of res.images) {
            const match = this.listingImages.find(img => img.listingImageId === updated.listingImageId);
            if (match) {
              match.altText = updated.altText || '';
            }
          }
        }
        this.showAltTextModal = false;
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.altTextSaved', { count: res.updatedCount }), 'success');
      },
      error: (err) => {
        this.isSavingAltText = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('analytics.aiAudit.messages.altTextFallbackError');
        this.showToast(this.transloco.translate('analytics.aiAudit.messages.altTextSaveError', { message: msg }), 'error');
      }
    });
  }

  // ── Live Listing Inventory (Etsy OpenAPI v3) ──────────────────────────────
  openSelectedInFastCreator(): void {
    if (!this.selectedListing) return;
    this.router.navigate(['/listings/fast-creator'], {
      queryParams: { editListingId: this.selectedListing.listingId }
    });
  }

  loadListingInventory(listingId: number): void {
    if (!listingId) return;
    this.isLoadingInventory.set(true);
    this.inventoryError.set(null);
    if (this.selectedInventory()?.listingId !== listingId) {
      this.selectedInventory.set(null);
    }

    this.etsyApi.getListingInventory(listingId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (inv) => {
        if (this.selectedListing?.listingId !== listingId) return;
        this.isLoadingInventory.set(false);
        this.selectedInventory.set(inv);
      },
      error: (err) => {
        if (this.selectedListing?.listingId !== listingId) return;
        this.isLoadingInventory.set(false);
        const msg = err?.error?.message || err?.error?.error || err?.message || 'Envanter bilgisi alınamadı.';
        this.inventoryError.set(msg);
      }
    });
  }

  onSaveListingInventory(payload: UpdateListingInventoryRequestDto): void {
    const targetListing = this.selectedListing;
    if (!targetListing || this.isSavingInventory()) return;

    this.isSavingInventory.set(true);
    this.inventoryError.set(null);

    this.etsyApi.updateListingInventory(targetListing.listingId, payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.isSavingInventory.set(false);
        if (this.selectedListing?.listingId === targetListing.listingId && res?.inventory) {
          this.selectedInventory.set(res.inventory);
          targetListing.priceAmount = res.inventory.basePrice;
          targetListing.quantity = res.inventory.totalQuantity;
        }
        const sum = res?.summary;
        const detail = sum
          ? `(+${sum.createdCount} yeni, ${sum.updatedCount} güncellendi, -${sum.removedCount} silindi)`
          : '';
        this.showToast(`Varyasyonlar Etsy'de güncellendi ve doğrulandı ${detail}`.trim(), 'success');
      },
      error: (err) => {
        this.isSavingInventory.set(false);
        const msg = err?.error?.message || err?.error?.error || err?.message || 'Etsy envanter güncellemesi reddedildi.';
        this.inventoryError.set(msg);
        this.showToast(msg, 'error');
      }
    });
  }

  // ── Image Error Fallback ──────────────────────────────────────────────────
  onImgError(event: Event): void {
    const target = event.target as HTMLElement;
    if (target) {
      target.style.display = 'none';
      if (target.parentElement) {
        const placeholder = document.createElement('div');
        placeholder.className = 'thumb-placeholder';
        placeholder.textContent = '🖼️';
        target.parentElement.appendChild(placeholder);
      }
    }
  }

  // ── Toast Helper ──────────────────────────────────────────────────────────
  showToast(message: string, type: 'success' | 'error' | 'info' = 'info'): void {
    this.toastMessage = message;
    this.toastType = type;
    scheduleOnPushTimeout(this._onPushCdr, () => {
      if (this.toastMessage === message) {
        this.toastMessage = null;
      }
    }, 4500);
  }
}
