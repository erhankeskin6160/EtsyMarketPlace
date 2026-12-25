import { Component, OnInit, OnDestroy, HostListener, inject, ViewChild, ElementRef, DestroyRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
import { Router, ActivatedRoute } from '@angular/router';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { LocaleFormatService } from '../../core/i18n/locale-format.service';
import { EtsyApiService, EtsyTaxonomyItemDto, EtsyReturnPolicyDto, VariationPricingAgentResultDto, AgentCarrierQuoteSummaryDto, CompetitorListingInventoryDto, EtsyTaxonomyPropertyDto, CreateListingAttributePayload, CreateListingPersonalizationQuestionPayload, EtsyListingVideoDto, FastCreatorDraftDetailDto, FastCreatorDraftSummaryDto, SaveFastCreatorDraftRequestDto, UpdateListingInventoryRequestDto, ShopListingItemDto, ListingInventoryDto, SyncListingImageItemDto, UpdateListingImageAltTextItemDto } from '../../core/services/etsy-api.service';
import { ListingVariationsEditorComponent } from '../../shared/components/listing-variations-editor/listing-variations-editor.component';
import { AiSettingsService, ClonedMarketListing } from '../../core/services/ai-settings.service';
import { ExtensionBridgeService } from '../../core/services/extension-bridge.service';
import { EtsyListingAiService, CategoryAiSuggestion, TaxonomyCandidateItem, AiDescriptionContext, AiShippingContext, DescriptionVariantsResult, AiTitleSuggestionOption, AiSuggestedPersonalizationQuestion, PrePublishAiAuditResult } from '../../core/services/etsy-listing-ai.service';
import { CompetitorSeoIntelligenceService, CompetitorMarketSnapshot, DistilledCompetitorPromptContext } from '../../core/services/competitor-seo-intelligence.service';
import { CompetitorAiMatrixComponent } from './components/competitor-ai-matrix.component';
import { ListingVideoUploaderComponent } from './components/listing-video-uploader.component';
import { AiLogoComponent } from '../../core/components/ai-logo.component';
import { PricingCompetitorsDrawerComponent } from './components/pricing-competitors-drawer.component';
import { buildTaxonomyShortlist, taxonomyLeafName } from '../../core/utils/taxonomy-shortlist';
import { extractClientValidationErrors, FieldValidationError } from '../../core/utils/validation-error.util';
import { buildEtsyVariationBookmarkletUrl, parseEtsyVariationsFromClipboard, parseInlineVariationOptionPrice, resolveVariationOptionPairPrice } from '../../core/utils/etsy-variation-parser';
import { extractEtsyListingRef } from '../../core/utils/etsy-listing-url.util';
import { calculateEtsyNetProfit, calculateVariationNetProfits, EtsyNetProfitBreakdown, VariationNetProfitRow, VariationNetProfitSummary } from '../../core/utils/etsy-fee-calculator';
import { formatEtsyDescriptionForReadability } from '../../core/utils/etsy-description-template.util';
import { calculatePrePublishConversionScore, PrePublishConversionScore } from '../../core/utils/pre-publish-conversion-scorer.util';
import { StagedListingVideo, formatVideoDuration } from '../../core/utils/listing-video-media.util';
import { Observable, firstValueFrom, forkJoin, of } from 'rxjs';
import { catchError, map, switchMap, tap } from 'rxjs/operators';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

export interface GalleryImage {
  id: string;
  url: string;
  isCover: boolean;
  name: string;
  altText?: string;
  serverImageId?: string;
}

export interface CreatorTemplate {
  id: string;
  name: string;
  category: string;
  defaultPrice: number;
  sampleTitle: string;
  sampleTags: string[];
  sampleDesc: string;
  materials: string;
}

export interface FastCreatorDraft {
  listingType: 'physical' | 'digital';
  priceUsd: number | null;
  priceTry: number;
  quantity: number | null;
  title: string;
  selectedCategory: string;
  selectedTaxonomyId: number;
  selectedCategoryCombo: string;
  selectedDepartment: string;
  shippingProfile: string;
  selectedShippingProfileId: number | null;
  readinessState: string;
  selectedReadinessStateId: number | null;
  selectedReturnPolicyId?: number | null;
  tags: string[];
  description: string;
  materials: string;
  galleryImages: GalleryImage[];
  enableVariations: boolean;
  varType1: string;
  varValues1: string;
  enableVar2: boolean;
  varType2: string;
  varValues2: string;
  customVariationPricing: boolean;
  variationRows: VariationRow[];
  excludedVariationKeys?: string[];
  selectedTemplateId: string;
  isLivePublish: boolean;
  savedAt: string;
  sellerNotes?: string;
  originalNotesBackup?: string;
  estimatedShippingCostUsd?: number | null;
  includeOffsiteAdsFee?: boolean;
  isPersonalizable?: boolean;
  personalizationIsRequired?: boolean;
  personalizationCharCountMax?: number;
  personalizationInstructions?: string;
  personalizationQuestions?: CreateListingPersonalizationQuestionPayload[];
  aiSuggestedPersonalizationQuestions?: AiSuggestedPersonalizationQuestion[];
  selectedAttributeValues?: Record<number, number | null>;
  savedDraftId?: string;
}

export interface SavedFastCreatorDraft {
  id: string;
  name: string;
  savedAt: string;
  draft?: FastCreatorDraft;
  createdAtUtc?: string;
  updatedAtUtc?: string;
  localUpdatedAtUtc?: string;
}

export interface VariationRow {
  key: string;
  price: number;
  quantity: number;
  active: boolean;
  imageRank?: number;
  agentNetProfitUsd?: number;
  agentNetMarginPct?: number;
  agentTierLabel?: string;
  agentShippingUsd?: number;
}

@Component({
  selector: 'app-fast-creator',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective, AiLogoComponent, PricingCompetitorsDrawerComponent, CompetitorAiMatrixComponent, ListingVideoUploaderComponent, ListingVariationsEditorComponent],
  providers: [provideTranslocoScope('listings')],
  templateUrl: './fast-creator.component.html',
  styleUrls: ['./fast-creator.component.css']
})
export class FastCreatorComponent implements OnInit, OnDestroy {
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  private localeFormat = inject(LocaleFormatService);
  etsyApi = inject(EtsyApiService);
  aiService = inject(AiSettingsService);
  extensionBridge = inject(ExtensionBridgeService);
  listingAiService = inject(EtsyListingAiService);
  private competitorIntelSvc = inject(CompetitorSeoIntelligenceService);
  router = inject(Router);
  route = inject(ActivatedRoute);

  @ViewChild('fileInput') fileInputRef?: ElementRef<HTMLInputElement>;

  // --- TEMPLATES ---
  templates: CreatorTemplate[] = [];

  selectedTemplateId = '';

  // --- COLUMN 1: ÜRÜN & SEO BİLGİLERİ ---
  listingType: 'physical' | 'digital' = 'physical';
  priceUsd: number | null = null;
  priceTry = 0;
  estimatedShippingCostUsd: number | null = null;
  includeOffsiteAdsFee = false;
  quantity: number | null = 15;
  title = '';
  selectedCategory = '';
  selectedTaxonomyId = 0;
  categoryAiResult: CategoryAiSuggestion | null = null;
  categoryAlternatives: TaxonomyCandidateItem[] = [];
  selectedCategoryCombo = '';
  categoriesList: EtsyTaxonomyItemDto[] = [];
  filteredCategories: EtsyTaxonomyItemDto[] = [];
  categorySearchTerm = '';
  selectedDepartment = '';
  departmentsList: Array<{ name: string; count: number; icon: string }> = [];
  isLoadingCategories = false;
  shippingProfile = '';
  shippingProfilesList: Array<{
    id: number;
    title: string;
    minDays?: number;
    maxDays?: number;
    processingDaysDisplay?: string;
    minDeliveryDays?: number;
    maxDeliveryDays?: number;
    deliveryDaysDisplay?: string;
    hasFreeShipping?: boolean;
    originCountryIso?: string;
    mailClass?: string;
    destinationsSummary?: string;
    primaryCostDisplay?: string;
  }> = [];
  selectedShippingProfileId: number | null = null;
  isLoadingShippingProfiles = false;
  isShippingProfileModalOpen = false;
  isCreatingShippingProfile = false;
  shippingProfileModalError = '';
  newSpTitle = '';
  newSpOriginCountry = 'TR';
  newSpOriginPostalCode = '';
  newSpDestinationKey = 'region:none';
  newSpMinDeliveryDays = 3;
  newSpMaxDeliveryDays = 7;
  newSpFreeShipping = true;
  newSpPrimaryCost = 0;
  newSpSecondaryCost = 0;
  readonly shippingOriginOptions: string[] = ['TR', 'US', 'GB', 'DE', 'CA', 'FR', 'NL'];
  readinessStatesList: Array<{ id: number; title: string; minDays?: number; maxDays?: number; state?: string; unit?: string }> = [];
  selectedReadinessStateId: number | null = null;
  isLoadingReadinessStates = false;
  readinessState = '';
  isReadinessStateModalOpen = false;
  isCreatingReadinessState = false;
  readinessStateModalError = '';
  newRsType: 'made_to_order' | 'ready_to_ship' = 'made_to_order';
  newRsMinTime = 1;
  newRsMaxTime = 3;
  newRsUnit: 'days' | 'weeks' = 'days';
  readonly readinessDurationOptions: number[] = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
  returnPoliciesList: EtsyReturnPolicyDto[] = [];
  selectedReturnPolicyId: number | null = null;
  isLoadingReturnPolicies = false;
  isReturnPolicyModalOpen = false;
  newPolicyAcceptsReturns = true;
  newPolicyAcceptsExchanges = true;
  newPolicyDeadline: number | null = 30;
  readonly returnPolicyDeadlineOptions: number[] = [7, 14, 21, 30, 45, 60, 90];
  isCreatingReturnPolicy = false;
  returnPolicyModalError = '';
  tags: string[] = [];
  newTagInput = '';
  description = '';
  materials = '';

  // --- AI GENERATION LOADING STATES ---
  isGeneratingTitle = false;
  isGeneratingCategory = false;
  isGeneratingTags = false;
  isGeneratingDesc = false;
  isGeneratingAll = false;

  // --- COLUMN 2: GÖRSELLER & AI MOTORU (0/10) ---
  galleryImages: GalleryImage[] = [];
  stagedVideo: StagedListingVideo | null = null;
  pendingRetryVideo: StagedListingVideo | null = null;
  isUploadingVideo = false;

  // AI Image Studio
  aiPrompt = '';
  lastGeneratedImage: string | null = null;
  isGeneratingAiImage = false;
  isStudioPickerOpen = false;

  // Studio gallery sample pool
  studioPool: string[] = [];

  // --- COLUMN 3: VARYASYONLAR & KONTROL ---
  enableVariations = false;
  useSharedVariationsEditor = false;
  sharedVariationSeed: UpdateListingInventoryRequestDto | null = null;
  latestSharedInventoryState: UpdateListingInventoryRequestDto | null = null;

  // --- LIVE LISTING EDIT MODE (Mevcut İlanı Düzenle) ---
  editingListingId: number | null = null;
  editingListingOriginalTitle = '';
  editingInventorySnapshot: ListingInventoryDto | null = null;
  isEditListingPickerOpen = false;
  isLoadingShopListingsForPicker = false;
  isLoadingEditListing = false;
  editListingSearchQuery = '';
  shopListingsForPicker: ShopListingItemDto[] = [];
  private editingOriginalImagesSig = '';
  private editingOriginalAltTextsSig = '';
  showVariationImportBox = false;
  variationPasteInput = '';
  extensionListingUrlInput = '';
  isFetchingVariationsViaExtension = false;
  clonedSourceListingUrl = '';
  variationImportWarning = '';
  private readonly sanitizer = inject(DomSanitizer);
  readonly bookmarkletSafeUrl: SafeUrl = this.sanitizer.bypassSecurityTrustUrl(buildEtsyVariationBookmarkletUrl());
  varType1 = 'Boyut / Size';
  varValues1 = '';
  enableVar2 = false;
  varType2 = 'Renk / Color';
  varValues2 = '';
  customVariationPricing = false;
  variationRows: VariationRow[] = [];
  excludedVariationKeys: string[] = [];
  selectedProfitVariationKey = '__base__';
  isGeneratingVariations = false;
  variationAiAnalysis: {
    provider: string;
    model: string;
    usedAi: boolean;
    summary: string;
    warning?: string | null;
  } | null = null;

  // --- AI PRICING, COMPETITOR & SHIPPING AGENT ---
  agentTargetCountry = 'US';
  agentBaseWeightGrams = 250;
  agentLengthCm = 18;
  agentWidthCm = 14;
  agentHeightCm = 8;
  agentProductionCostUsd = 0;
  agentTargetMarginPct = 30;
  showAgentSettings = false;
  isRunningPricingAgent = false;
  pricingAgentResult: VariationPricingAgentResultDto | null = null;

  // --- Canlı Rakip Verisiyle AI Besleme ---
  useCompetitorAiGrounding = true;
  isLoadingCompetitorIntel = false;
  isCompetitorAiDrawerOpen = false;
  competitorSearchKeyword = '';
  competitorSearchManuallyEdited = false;
  competitorScanLimit = 25;
  competitorScanSortBy = 'market_score';
  competitorExcludeDigital = true;
  recentCompetitorQueries: string[] = [];
  private _cachedSuggestedQueriesKey: string | null = null;
  private _cachedSuggestedQueries: string[] = [];
  competitorSnapshot: CompetitorMarketSnapshot | null = null;
  pricingAgentError = '';

  // --- RIGHT-SIDE SHIPPING & PRICING DRAWER ---
  isShippingDrawerOpen = false;
  isCompetitorPanelOpen = false;
  agentCustomSearchKeyword = '';
  isLoadingCarrierQuotes = false;
  carrierQuotesError = '';
  drawerCarrierQuotes: AgentCarrierQuoteSummaryDto[] = [];
  selectedCarrierKey = '';
  selectedCarrierName = '';

  // Publish Status & Checklist
  isLivePublish = false;
  isPreviewModalOpen = false;
  isGeneratingAi = false;
  isSavingDraft = false;
  successMessage = '';
  validationErrorSummary = '';
  validationFieldErrors: FieldValidationError[] = [];
  clonedNotice = '';
  hasRestoredDraft = false;
  draftSavedAt = '';
  savedDrafts: SavedFastCreatorDraft[] = [];
  isSavedDraftsPanelOpen = false;
  draftStorageError = '';
  isSyncingSavedDrafts = false;
  isSavingSavedDraft = false;
  private readonly serverDraftIds = new Set<string>();
  private readonly serverDraftSummaries = new Map<string, FastCreatorDraftSummaryDto>();
  private readonly lastServerDraftFingerprints = new Map<string, string>();
  private readonly failedServerDraftFingerprints = new Map<string, string>();
  private readonly serverDraftSaveTimers = new Map<string, ReturnType<typeof setTimeout>>();
  private readonly pendingServerDrafts = new Map<string, FastCreatorDraft>();
  private readonly serverDraftSaveInFlight = new Set<string>();
  private activeSavedDraftId: string | null = null;
  private readonly DRAFT_STORAGE_KEY = 'etsy_fast_creator_draft_v1';
  private readonly SAVED_DRAFTS_STORAGE_KEY = 'etsy_fast_creator_saved_drafts_v1';
  private autoSaveTimer: any = null;

  // Orijinal satıcı notları yedeği & etkileşimli AI Soru-Cevap kutusu
  sellerNotes = '';
  originalNotesBackup = '';
  hasBackupNotes = false;
  descRiskWarnings: string[] = [];
  aiQuestionItems: { question: string; answer: string }[] = [];
  aiTitleSuggestions: AiTitleSuggestionOption[] = [];
  aiGeoPersonas: string[] = [];
  aiMarketingAngle = '';
  isAuditingConversion = false;
  isAutoImprovingGaps = false;
  deepConversionAudit: PrePublishAiAuditResult | null = null;

  // --- ETSY ATTRIBUTES, PERSONALIZATION & ALT-TEXT SEO ---
  taxonomyPropertiesList: EtsyTaxonomyPropertyDto[] = [];
  selectedAttributeValues: Record<number, number | null> = {};
  isLoadingTaxonomyProperties = false;
  isGeneratingAttributes = false;
  isGeneratingAltTexts = false;
  aiAttributesReasoning = '';
  isPersonalizable = false;
  personalizationIsRequired = false;
  personalizationCharCountMax = 256;
  personalizationInstructions = '';
  personalizationQuestions: CreateListingPersonalizationQuestionPayload[] = [];
  aiSuggestedPersonalizationQuestions: AiSuggestedPersonalizationQuestion[] = [];

  ngOnInit(): void {
    this.recentCompetitorQueries = this.competitorIntelSvc.getRecentSearches();
    this.loadSavedDraftsFromStorage();
    const cloned = this.aiService.clonedListing();
    if (cloned) {
      this.selectedTemplateId = '';
      this.title = cloned.title;
      this.priceUsd = cloned.priceUsd;
      this.tags = [...cloned.tags];
      if (cloned.description) this.description = cloned.description;
      if (cloned.category) this.selectedCategory = cloned.category;
      if (cloned.taxonomyId && cloned.taxonomyId > 0) { this.selectedTaxonomyId = cloned.taxonomyId; }
      if (cloned.materials && cloned.materials.length > 0) {
        this.materials = cloned.materials.join(', ');
      }

      const allUrls = (cloned.imageUrls && cloned.imageUrls.length > 0)
        ? cloned.imageUrls.filter(Boolean).slice(0, 10)
        : (cloned.imageUrl ? [cloned.imageUrl] : []);

      if (allUrls.length > 0) {
        this.galleryImages = allUrls.map((url, idx) => ({
          id: `cloned-${idx + 1}`,
          url,
          isCover: idx === 0,
          name: idx === 0
            ? this.transloco.translate('listings.fastCreator.messages.clonedCoverName')
            : this.transloco.translate('listings.fastCreator.messages.clonedImageName', { index: idx + 1 })
        }));
      }

      if (cloned.sourceListingUrl) {
        this.clonedSourceListingUrl = cloned.sourceListingUrl;
        this.extensionListingUrlInput = cloned.sourceListingUrl;
      }

      if (cloned.hasVariations) {
        this.enableVariations = true;
        this.excludedVariationKeys = [];
        this.variationAiAnalysis = null;
        if (cloned.varType1) this.varType1 = cloned.varType1;
        if (cloned.varValues1) this.varValues1 = cloned.varValues1;
        if (cloned.enableVar2) {
          this.enableVar2 = true;
          if (cloned.varType2) this.varType2 = cloned.varType2;
          if (cloned.varValues2) this.varValues2 = cloned.varValues2;
        }
        if (cloned.variationRows && cloned.variationRows.length > 0) {
          this.variationRows = cloned.variationRows.map(r => ({ ...r }));
          this.customVariationPricing = true;

          if (!this.varValues1) {
            const g1 = new Set<string>();
            const g2 = new Set<string>();
            for (const row of this.variationRows) {
              const parts = row.key.split('/').map(p => p.trim()).filter(Boolean);
              if (parts[0]) g1.add(parts[0]);
              if (parts[1]) g2.add(parts[1]);
            }
            if (g1.size > 0) this.varValues1 = Array.from(g1).join(', ');
            if (g2.size > 0) {
              this.enableVar2 = true;
              this.varValues2 = Array.from(g2).join(', ');
            }
          }
        } else {
          this.rebuildVariationGrid();
        }
      } else if (cloned.variationWarning) {
        this.variationImportWarning = cloned.variationWarning;
        this.showVariationImportBox = true;
      }

      const varCount = (this.variationRows && this.variationRows.length > 0)
        ? this.transloco.translate('listings.fastCreator.messages.clonedVariationPart', { count: this.variationRows.length })
        : '';
      this.clonedNotice = this.transloco.translate('listings.fastCreator.messages.clonedNotice', {
        id: cloned.id,
        title: cloned.title.slice(0, 48),
        shop: cloned.shopName,
        images: allUrls.length,
        tags: this.tags.length,
        variations: varCount
      });
      this.updatePriceTry();
      this.saveDraftToStorage();
    }

    // QueryParams aktarımı (Dış Pazarlar, Viral 3D, Canlı İlan Düzenleme vb.)
    this.route.queryParams.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      const editIdParam = Number(params['editListingId']);
      if (editIdParam > 0 && editIdParam !== this.editingListingId) {
        this.loadExistingListingForEdit(editIdParam);
        return;
      }
      if (params['title']) {
        this.selectedTemplateId = '';
        this.title = params['title'];
      }
      if (params['price']) {
        this.priceUsd = Number(params['price']) || this.priceUsd;
      }
      if (params['category']) {
        this.selectedCategory = params['category'];
      }
      if (params['description']) {
        this.description = params['description'];
      }
      if (params['tags']) {
        const rawTags = params['tags'];
        this.tags = typeof rawTags === 'string' ? rawTags.split(',').map((t: string) => t.trim()).filter(Boolean) : rawTags;
      }
      if (params['imageUrl']) {
        this.galleryImages = [{
          id: 'imported-1',
          url: params['imageUrl'],
          isCover: true,
          name: this.transloco.translate('listings.fastCreator.messages.importedImageName')
        }];
      }
      if (params['title'] || params['category']) {
        this.clonedNotice = this.transloco.translate('listings.fastCreator.messages.importedNotice', {
          title: this.title.slice(0, 48),
          category: this.selectedCategory
        });
        this.updatePriceTry();
      }
    });

    if (!cloned) {
      const hasRouteParams = !!(
        this.route.snapshot.queryParams['title'] ||
        this.route.snapshot.queryParams['category'] ||
        this.route.snapshot.queryParams['editListingId']
      );
      if (!hasRouteParams) {
        this.loadDraftFromStorage();
      }
    }

    // Auto-save timer: arka planda her 4 saniyede bir formu otomatik yedekler
    this.autoSaveTimer = setInterval(() => {
      this.saveDraftToStorage();
    }, 4000);

    this.rebuildVariationGrid();
    this.loadLogisticsData();
  }

  loadLogisticsData(): void {
    this.loadShippingProfiles();
    this.loadReadinessStates();
    this.loadReturnPolicies();
    this.loadCategories();
  }

  refreshLogistics(): void {
    this.loadLogisticsData();
  }

  @HostListener('window:copilot_draft_updated')
  onCopilotDraftUpdated(): void {
    this.loadDraftFromStorage();
    this.clonedNotice = this.transloco.translate('listings.fastCreator.messages.copilotDraftRestored');
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.isCompetitorAiDrawerOpen) {
      this.isCompetitorAiDrawerOpen = false;
      return;
    }
    if (this.isCompetitorPanelOpen) {
      this.closeCompetitorPanel();
      return;
    }
    if (this.isShippingDrawerOpen) {
      this.closeShippingDrawer();
    }
  }

  @HostListener('window:beforeunload')
  onBeforeUnload(): void {
    this.saveDraftToStorage();
  }

  ngOnDestroy(): void {
    if (this.autoSaveTimer) {
      clearInterval(this.autoSaveTimer);
      this.autoSaveTimer = null;
    }
    for (const timer of this.serverDraftSaveTimers.values()) {
      clearTimeout(timer);
    }
    this.serverDraftSaveTimers.clear();
    this.saveDraftToStorage();
  }

  saveDraftToStorage(): void {
    if (this.editingListingId !== null) {
      return;
    }
    if (!this.hasAnyDraftContent()) {
      return;
    }

    try {
      this.draftStorageError = '';
      const now = new Date();
      const timeStr = this.localeFormat.formatTime(now);
      const draft = this.createCurrentDraftSnapshot(timeStr);

      if (this.activeSavedDraftId) {
        const draftId = this.activeSavedDraftId;
        this.persistSavedDraft(draftId, draft);
        try {
          localStorage.setItem(this.DRAFT_STORAGE_KEY, JSON.stringify({ savedDraftId: draftId, savedAt: timeStr }));
        } catch (storageError) {
          console.warn('FastCreator active draft pointer save failed:', storageError);
          this.draftStorageError = this.transloco.translate('listings.fastCreator.savedDrafts.saveFailed');
        }
        this.draftSavedAt = timeStr;
        this.queueServerDraftSave(draftId, draft);
        return;
      }

      let persistedDraft = draft;
      try {
        localStorage.setItem(this.DRAFT_STORAGE_KEY, JSON.stringify(draft));
        this.draftSavedAt = timeStr;
      } catch (storageError) {
        // QuotaExceeded: base64 buyuk resimleri bosaltarak metin ve diger verileri koru
        const safeImages = this.galleryImages.map(img => ({
          ...img,
          url: img.url.startsWith('data:') ? '' : img.url
        }));
        persistedDraft = { ...draft, galleryImages: safeImages };
        localStorage.setItem(this.DRAFT_STORAGE_KEY, JSON.stringify(persistedDraft));
        this.draftSavedAt = timeStr;
      }

    } catch (e) {
      console.warn('FastCreator draft autosave failed:', e);
      this.draftStorageError = this.transloco.translate('listings.fastCreator.savedDrafts.saveFailed');
    }
  }

  private createCurrentDraftSnapshot(savedAt = this.localeFormat.formatTime(new Date())): FastCreatorDraft {
    return {
      listingType: this.listingType,
      priceUsd: this.priceUsd,
      priceTry: this.priceTry,
      quantity: this.quantity,
      title: this.title,
      selectedCategory: this.selectedCategory,
      selectedTaxonomyId: this.selectedTaxonomyId,
      selectedCategoryCombo: this.selectedCategoryCombo,
      selectedDepartment: this.selectedDepartment,
      shippingProfile: this.shippingProfile,
      selectedShippingProfileId: this.selectedShippingProfileId,
      readinessState: this.readinessState,
      selectedReadinessStateId: this.selectedReadinessStateId,
      selectedReturnPolicyId: this.selectedReturnPolicyId,
      tags: [...this.tags],
      description: this.description,
      materials: this.materials,
      galleryImages: this.galleryImages.map(image => ({ ...image })),
      enableVariations: this.enableVariations,
      varType1: this.varType1,
      varValues1: this.varValues1,
      enableVar2: this.enableVar2,
      varType2: this.varType2,
      varValues2: this.varValues2,
      customVariationPricing: this.customVariationPricing,
      variationRows: this.variationRows.map(row => ({ ...row })),
      excludedVariationKeys: [...this.excludedVariationKeys],
      selectedTemplateId: this.selectedTemplateId,
      isLivePublish: this.isLivePublish,
      savedAt,
      sellerNotes: this.sellerNotes,
      originalNotesBackup: this.originalNotesBackup,
      estimatedShippingCostUsd: this.estimatedShippingCostUsd,
      includeOffsiteAdsFee: this.includeOffsiteAdsFee,
      isPersonalizable: this.isPersonalizable,
      personalizationIsRequired: this.personalizationIsRequired,
      personalizationCharCountMax: this.personalizationCharCountMax,
      personalizationInstructions: this.personalizationInstructions,
      personalizationQuestions: this.personalizationQuestions.map(question => ({ ...question, options: question.options ? [...question.options] : null })),
      aiSuggestedPersonalizationQuestions: this.aiSuggestedPersonalizationQuestions.map(question => ({ ...question, options: [...question.options] })),
      selectedAttributeValues: { ...this.selectedAttributeValues },
      savedDraftId: this.activeSavedDraftId || undefined
    };
  }

  private applyDraftToForm(draft: FastCreatorDraft): void {
    this.listingType = draft.listingType || 'physical';
    this.priceUsd = draft.priceUsd ?? null;
    this.priceTry = draft.priceTry || 0;
    this.quantity = draft.quantity ?? 15;
    this.title = draft.title || '';
    this.selectedCategory = draft.selectedCategory || '';
    this.selectedTaxonomyId = draft.selectedTaxonomyId || 0;
    this.selectedCategoryCombo = draft.selectedCategoryCombo || '';
    this.selectedDepartment = draft.selectedDepartment || '';
    this.shippingProfile = draft.shippingProfile || '';
    this.selectedShippingProfileId = draft.selectedShippingProfileId ?? null;
    this.readinessState = draft.readinessState || '';
    this.selectedReadinessStateId = draft.selectedReadinessStateId ?? null;
    this.selectedReturnPolicyId = draft.selectedReturnPolicyId ?? null;
    this.tags = Array.isArray(draft.tags) ? [...draft.tags] : [];
    this.description = draft.description || '';
    this.materials = draft.materials || '';
    this.galleryImages = Array.isArray(draft.galleryImages) ? draft.galleryImages.map(image => ({ ...image })) : [];
    this.enableVariations = !!draft.enableVariations;
    this.varType1 = draft.varType1 || 'Boyut / Size';
    this.varValues1 = draft.varValues1 || '';
    this.enableVar2 = !!draft.enableVar2;
    this.varType2 = draft.varType2 || 'Renk / Color';
    this.varValues2 = draft.varValues2 || '';
    this.customVariationPricing = !!draft.customVariationPricing;
    this.variationRows = Array.isArray(draft.variationRows) ? draft.variationRows.map(row => ({ ...row })) : [];
    this.excludedVariationKeys = Array.isArray(draft.excludedVariationKeys) ? [...draft.excludedVariationKeys] : [];
    this.selectedTemplateId = draft.selectedTemplateId || '';
    this.isLivePublish = !!draft.isLivePublish;
    this.estimatedShippingCostUsd = draft.estimatedShippingCostUsd ?? null;
    this.includeOffsiteAdsFee = !!draft.includeOffsiteAdsFee;
    this.isPersonalizable = !!draft.isPersonalizable;
    this.personalizationIsRequired = !!draft.personalizationIsRequired;
    this.personalizationCharCountMax = Number(draft.personalizationCharCountMax) > 0 ? Number(draft.personalizationCharCountMax) : 256;
    this.personalizationInstructions = draft.personalizationInstructions || '';
    this.personalizationQuestions = Array.isArray(draft.personalizationQuestions)
      ? draft.personalizationQuestions.map(question => ({ ...question, options: question.options ? [...question.options] : null }))
      : [];
    this.aiSuggestedPersonalizationQuestions = Array.isArray(draft.aiSuggestedPersonalizationQuestions)
      ? draft.aiSuggestedPersonalizationQuestions.map(question => ({ ...question, options: [...question.options] }))
      : [];
    if (this.personalizationQuestions.length === 0 && draft.isPersonalizable) {
      this.personalizationQuestions = [{
        questionText: 'Personalization details',
        questionType: 'text_input',
        required: !!draft.personalizationIsRequired,
        instructions: (draft.personalizationInstructions || '').trim().slice(0, 120) || null,
        maxAllowedCharacters: Math.min(1024, Math.max(1, Number(draft.personalizationCharCountMax) || 256)),
        options: [],
        addOnPrice: null
      }];
    }
    this.selectedAttributeValues = draft.selectedAttributeValues ? { ...draft.selectedAttributeValues } : {};
    this.draftSavedAt = draft.savedAt || '';
    this.activeSavedDraftId = draft.savedDraftId || null;
    this.sellerNotes = draft.sellerNotes || '';
    this.originalNotesBackup = draft.originalNotesBackup || '';
    this.hasBackupNotes = !!draft.originalNotesBackup;
    this.hasRestoredDraft = true;

    if (this.selectedTaxonomyId > 0) {
      this.loadTaxonomyProperties(this.selectedTaxonomyId);
    }

    this.updatePriceTry();
    this.selectedProfitVariationKey = '__base__';
    if (this.enableVariations) {
      if (this.variationRows.length === 0) {
        this.rebuildVariationGrid();
      } else if (!this.customVariationPricing) {
        const activePrices = this.variationRows
          .filter(row => row.active !== false && Number(row.price) > 0)
          .map(row => Number(row.price));
        if (new Set(activePrices).size > 1) {
          this.customVariationPricing = true;
        }
      }
    }
  }

  loadDraftFromStorage(): boolean {
    try {
      const raw = localStorage.getItem(this.DRAFT_STORAGE_KEY);
      if (!raw) return false;

      let draft: FastCreatorDraft = JSON.parse(raw);
      if (!draft) return false;

      let hasContent = !!(
        draft.title?.trim() ||
        (draft.priceUsd !== null && draft.priceUsd !== undefined && draft.priceUsd > 0) ||
        (draft.tags && draft.tags.length > 0) ||
        draft.description?.trim() ||
        draft.materials?.trim() ||
        (draft.galleryImages && draft.galleryImages.length > 0) ||
        (draft.enableVariations && draft.variationRows && draft.variationRows.length > 0)
      );

      if (!hasContent && draft.savedDraftId) {
        const savedDraft = this.readSavedDraftsFromStorage().find(entry => entry.id === draft.savedDraftId);
        if (savedDraft?.draft) {
          draft = savedDraft.draft;
          hasContent = true;
        }
      }

      if (!hasContent) return false;

      this.applyDraftToForm(draft);

      return true;
    } catch (e) {
      console.warn('FastCreator load draft error:', e);
      return false;
    }
  }

  clearDraftFromStorage(): void {
    try {
      localStorage.removeItem(this.DRAFT_STORAGE_KEY);
      this.hasRestoredDraft = false;
      this.draftSavedAt = '';
      this.activeSavedDraftId = null;
    } catch (e) {
      console.warn('FastCreator clear draft error:', e);
    }
  }

  get canSaveCurrentDraft(): boolean {
    return this.hasAnyDraftContent();
  }

  toggleSavedDraftsPanel(): void {
    this.loadSavedDraftsFromStorage();
    this.isSavedDraftsPanelOpen = !this.isSavedDraftsPanelOpen;
    if (this.isSavedDraftsPanelOpen) {
      void this.syncSavedDraftsFromServer();
    }
  }

  async saveDraftAndStartNew(): Promise<void> {
    if (!this.hasAnyDraftContent()) {
      this.showToast(this.transloco.translate('listings.fastCreator.savedDrafts.noContent'));
      return;
    }

    const id = this.activeSavedDraftId || this.createSavedDraftId();
    this.isSavingSavedDraft = true;
    try {
      const savedDraft = await this.persistDraftToServer(id, this.createCurrentDraftSnapshot());
      this.activeSavedDraftId = id;
      this.persistSavedDraft(id, savedDraft, this.serverDraftSummaries.get(id)?.updatedAtUtc);
      this.resetForm();
      this.showToast(this.transloco.translate('listings.fastCreator.savedDrafts.savedAndNew'));
    } catch (error) {
      console.warn('FastCreator database draft save failed:', error);
      this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverSaveFailed');
      this.showToast(this.draftStorageError);
    } finally {
      this.isSavingSavedDraft = false;
    }
  }

  async loadSavedDraft(id: string): Promise<void> {
    const requestedDraft = this.savedDrafts.find(entry => entry.id === id);
    if (!requestedDraft) {
      this.showToast(this.transloco.translate('listings.fastCreator.savedDrafts.loadFailed'));
      return;
    }
    if (this.activeSavedDraftId === id) {
      this.isSavedDraftsPanelOpen = false;
      return;
    }

    if (this.hasAnyDraftContent()) {
      const currentId = this.activeSavedDraftId || this.createSavedDraftId();
      try {
        const currentDraft = await this.persistDraftToServer(currentId, this.createCurrentDraftSnapshot());
        this.activeSavedDraftId = currentId;
        this.persistSavedDraft(currentId, currentDraft, this.serverDraftSummaries.get(currentId)?.updatedAtUtc);
      } catch (error) {
        console.warn('FastCreator current draft sync failed before switching:', error);
        this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverSaveFailed');
        this.showToast(this.draftStorageError);
        return;
      }
    }

    const savedDraft = this.savedDrafts.find(entry => entry.id === id);
    if (!savedDraft) {
      this.showToast(this.transloco.translate('listings.fastCreator.savedDrafts.loadFailed'));
      return;
    }

    let restoredDraft: FastCreatorDraft;
    if (this.serverDraftIds.has(id) || !savedDraft.draft) {
      try {
        const detail = await firstValueFrom(this.etsyApi.getFastCreatorDraft(id));
        restoredDraft = this.decodeServerDraft(detail);
        this.serverDraftIds.add(id);
        this.lastServerDraftFingerprints.set(id, this.serverDraftFingerprint(restoredDraft));
      } catch (error) {
        console.warn('FastCreator database draft load failed:', error);
        const localDraftHasUnavailableImages = savedDraft.draft?.galleryImages.some(image => image.serverImageId && !image.url);
        if (!savedDraft.draft || localDraftHasUnavailableImages) {
          this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverLoadFailed');
          this.showToast(this.draftStorageError);
          return;
        }
        restoredDraft = savedDraft.draft;
      }
    } else {
      restoredDraft = savedDraft.draft;
    }

    this.resetForm();
    restoredDraft.savedDraftId = id;
    this.applyDraftToForm(restoredDraft);
    this.saveDraftToStorage();
    this.isSavedDraftsPanelOpen = false;
    this.showToast(this.transloco.translate('listings.fastCreator.savedDrafts.restored'));
  }

  async deleteSavedDraft(id: string): Promise<void> {
    const entry = this.savedDrafts.find(savedDraft => savedDraft.id === id);
    if (!entry || !window.confirm(this.transloco.translate('listings.fastCreator.savedDrafts.deleteConfirm', { name: entry.name }))) {
      return;
    }

    if (this.serverDraftIds.has(id)) {
      try {
        await firstValueFrom(this.etsyApi.deleteFastCreatorDraft(id));
        this.serverDraftIds.delete(id);
        this.serverDraftSummaries.delete(id);
        this.lastServerDraftFingerprints.delete(id);
      } catch (error) {
        console.warn('FastCreator database draft delete failed:', error);
        this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.deleteFailed');
        this.showToast(this.draftStorageError);
        return;
      }
    }

    try {
      const savedDrafts = this.readSavedDraftsFromStorage().filter(savedDraft => savedDraft.id !== id);
      localStorage.setItem(this.SAVED_DRAFTS_STORAGE_KEY, JSON.stringify(savedDrafts));
      this.mergeSavedDraftLists(savedDrafts);
      if (this.activeSavedDraftId === id) {
        this.activeSavedDraftId = null;
        this.saveDraftToStorage();
      }
    } catch (error) {
      console.warn('FastCreator saved draft delete failed:', error);
      this.draftStorageError = this.transloco.translate('listings.fastCreator.savedDrafts.deleteFailed');
    }
  }

  private loadSavedDraftsFromStorage(): void {
    try {
      this.savedDrafts = this.readSavedDraftsFromStorage();
    } catch (error) {
      console.warn('FastCreator saved drafts could not be read:', error);
      this.savedDrafts = [];
      this.draftStorageError = this.transloco.translate('listings.fastCreator.savedDrafts.loadFailed');
    }
  }

  private readSavedDraftsFromStorage(): SavedFastCreatorDraft[] {
    const raw = localStorage.getItem(this.SAVED_DRAFTS_STORAGE_KEY);
    if (!raw) return [];
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    return parsed.filter((entry): entry is SavedFastCreatorDraft =>
      !!entry && typeof entry === 'object' && typeof entry.id === 'string' &&
      typeof entry.name === 'string' && typeof entry.savedAt === 'string' &&
      !!entry.draft && typeof entry.draft === 'object'
    );
  }

  private persistSavedDraft(id: string, draft: FastCreatorDraft, syncedAtUtc?: string): boolean {
    try {
      const savedDrafts = this.readSavedDraftsFromStorage();
      const current = savedDrafts.find(entry => entry.id === id);
      const contentChanged = !current?.draft || this.serverDraftFingerprint(current.draft) !== this.serverDraftFingerprint(draft);
      const summary = this.serverDraftSummaries.get(id);
      const entry: SavedFastCreatorDraft = {
        id,
        name: draft.title.trim() || this.transloco.translate('listings.fastCreator.savedDrafts.untitled'),
        savedAt: draft.savedAt,
        createdAtUtc: summary?.createdAtUtc || current?.createdAtUtc,
        updatedAtUtc: summary?.updatedAtUtc || current?.updatedAtUtc,
        localUpdatedAtUtc: syncedAtUtc || (contentChanged ? new Date().toISOString() : current?.localUpdatedAtUtc),
        draft: {
          ...draft,
          savedDraftId: id,
          galleryImages: draft.galleryImages.map(image => ({
            ...image,
            url: image.serverImageId ? '' : image.url
          }))
        }
      };
      const updated = current
        ? savedDrafts.map(savedDraft => savedDraft.id === id ? entry : savedDraft)
        : [entry, ...savedDrafts];
      localStorage.setItem(this.SAVED_DRAFTS_STORAGE_KEY, JSON.stringify(updated));
      this.mergeSavedDraftLists(updated);
      this.draftStorageError = '';
      return true;
    } catch (error) {
      console.warn('FastCreator saved draft autosave failed:', error);
      this.draftStorageError = this.transloco.translate('listings.fastCreator.savedDrafts.saveFailed');
      return false;
    }
  }

  private async syncSavedDraftsFromServer(): Promise<void> {
    if (this.isSyncingSavedDrafts) return;

    this.isSyncingSavedDrafts = true;
    this.draftStorageError = '';
    try {
      const summaries = await firstValueFrom(this.etsyApi.getFastCreatorDrafts());
      this.serverDraftIds.clear();
      this.serverDraftSummaries.clear();
      for (const summary of summaries) {
        this.serverDraftIds.add(summary.id);
        this.serverDraftSummaries.set(summary.id, summary);
      }

      const localDrafts = this.readSavedDraftsFromStorage();
      for (const localDraft of localDrafts) {
        if (!localDraft.draft) continue;
        const serverSummary = this.serverDraftSummaries.get(localDraft.id);
        if (serverSummary) {
          const localUpdatedAt = Date.parse(localDraft.localUpdatedAtUtc || '');
          const serverUpdatedAt = Date.parse(serverSummary.updatedAtUtc);
          if (!Number.isFinite(localUpdatedAt) || !Number.isFinite(serverUpdatedAt) || localUpdatedAt <= serverUpdatedAt) continue;
        }
        try {
          const serverDraft = await this.persistDraftToServer(localDraft.id, localDraft.draft);
          this.persistSavedDraft(localDraft.id, serverDraft, this.serverDraftSummaries.get(localDraft.id)?.updatedAtUtc);
        } catch (error) {
          console.warn('FastCreator local draft migration failed:', error);
          this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverSaveFailed');
        }
      }

      this.mergeSavedDraftLists(this.readSavedDraftsFromStorage());
    } catch (error) {
      console.warn('FastCreator database draft list failed:', error);
      this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverLoadFailed');
    } finally {
      this.isSyncingSavedDrafts = false;
    }
  }

  private mergeSavedDraftLists(localDrafts: SavedFastCreatorDraft[]): void {
    const merged = localDrafts.map(localDraft => {
      const summary = this.serverDraftSummaries.get(localDraft.id);
      return summary
        ? {
            ...localDraft,
            name: summary.name,
            savedAt: this.localeFormat.formatTime(new Date(summary.updatedAtUtc)),
            createdAtUtc: summary.createdAtUtc,
            updatedAtUtc: summary.updatedAtUtc
          }
        : localDraft;
    });
    const includedIds = new Set(merged.map(draft => draft.id));

    for (const summary of this.serverDraftSummaries.values()) {
      if (includedIds.has(summary.id)) continue;
      merged.push({
        id: summary.id,
        name: summary.name,
        savedAt: this.localeFormat.formatTime(new Date(summary.updatedAtUtc)),
        createdAtUtc: summary.createdAtUtc,
        updatedAtUtc: summary.updatedAtUtc
      });
    }

    this.savedDrafts = merged;
  }

  private async persistDraftToServer(id: string, draft: FastCreatorDraft): Promise<FastCreatorDraft> {
    const images: SaveFastCreatorDraftRequestDto['images'] = [];
    const galleryImages = draft.galleryImages.map(image => {
      const dataUrlMatch = /^data:(image\/[a-z0-9.+-]+);base64,([\s\S]+)$/i.exec(image.url);
      if (dataUrlMatch) {
        const serverImageId = image.serverImageId || image.id;
        images.push({
          imageId: serverImageId,
          fileName: image.name,
          contentType: dataUrlMatch[1],
          base64Data: dataUrlMatch[2]
        });
        return { ...image, url: '', serverImageId };
      }

      if (image.serverImageId) {
        return { ...image, url: '', serverImageId: image.serverImageId };
      }

      if (image.url.startsWith('data:')) {
        throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.imageDataMissing'));
      }

      if (!image.url) {
        throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.imageDataMissing'));
      }

      return { ...image, serverImageId: undefined };
    });

    const serverDraft: FastCreatorDraft = {
      ...draft,
      savedDraftId: id,
      galleryImages
    };
    const request: SaveFastCreatorDraftRequestDto = {
      name: draft.title.trim() || this.transloco.translate('listings.fastCreator.savedDrafts.untitled'),
      draftJson: JSON.stringify(serverDraft),
      images
    };
    const summary = await firstValueFrom(this.etsyApi.saveFastCreatorDraft(id, request));
    this.serverDraftIds.add(id);
    this.serverDraftSummaries.set(id, summary);
    this.lastServerDraftFingerprints.set(id, this.serverDraftFingerprint(serverDraft));
    this.failedServerDraftFingerprints.delete(id);

    return {
      ...draft,
      savedDraftId: id,
      galleryImages: draft.galleryImages.map(image => {
        const uploaded = images.find(item => item.imageId === (image.serverImageId || image.id));
        return uploaded ? { ...image, serverImageId: uploaded.imageId } : { ...image };
      })
    };
  }

  private decodeServerDraft(detail: FastCreatorDraftDetailDto): FastCreatorDraft {
    let parsed: unknown;
    try {
      parsed = JSON.parse(detail.draftJson);
    } catch {
      throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }

    if (!Array.isArray(detail.images)) {
      throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }
    const rawGalleryImages = (parsed as Record<string, unknown>)['galleryImages'];
    if (rawGalleryImages !== undefined && rawGalleryImages !== null && !Array.isArray(rawGalleryImages)) {
      throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
    }
    const draft = parsed as FastCreatorDraft;
    const imageContents = new Map(detail.images.map(image => [image.imageId, image]));
    const galleryImages = (Array.isArray(rawGalleryImages) ? rawGalleryImages : []).map(rawImage => {
      if (!rawImage || typeof rawImage !== 'object' || Array.isArray(rawImage)) {
        throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
      }
      const source = rawImage as Partial<GalleryImage>;
      if (typeof source.id !== 'string' || typeof source.name !== 'string' ||
          (source.url !== undefined && typeof source.url !== 'string') ||
          (source.serverImageId !== undefined && typeof source.serverImageId !== 'string')) {
        throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverLoadFailed'));
      }
      const image: GalleryImage = {
        id: source.id,
        name: source.name,
        url: source.url || '',
        isCover: !!source.isCover,
        altText: source.altText,
        serverImageId: source.serverImageId
      };
      if (!image.serverImageId) return { ...image };
      const storedImage = imageContents.get(image.serverImageId);
      if (!storedImage) {
        throw new Error(this.transloco.translate('listings.fastCreator.savedDrafts.serverImageMissing'));
      }
      return {
        ...image,
        url: `data:${storedImage.contentType};base64,${storedImage.data}`
      };
    });

    return { ...draft, savedDraftId: detail.id, galleryImages };
  }

  private async restoreActiveDraftImagesFromServer(id: string): Promise<void> {
    try {
      const detail = await firstValueFrom(this.etsyApi.getFastCreatorDraft(id));
      const serverDraft = this.decodeServerDraft(detail);
      if (this.activeSavedDraftId !== id) return;

      const imageById = new Map(serverDraft.galleryImages.map(image => [image.serverImageId, image]));
      this.galleryImages = this.galleryImages.map(image => {
        const restoredImage = image.serverImageId ? imageById.get(image.serverImageId) : undefined;
        return restoredImage && !image.url ? { ...image, url: restoredImage.url } : image;
      });
      this.serverDraftIds.add(id);
      this.serverDraftSummaries.set(id, {
        id: detail.id,
        name: detail.name,
        createdAtUtc: detail.createdAtUtc,
        updatedAtUtc: detail.updatedAtUtc
      });
      this.lastServerDraftFingerprints.set(id, this.serverDraftFingerprint(serverDraft));
      this.saveDraftToStorage();
    } catch (error) {
      console.warn('FastCreator active database draft restore failed:', error);
      this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverLoadFailed');
    }
  }

  private queueServerDraftSave(id: string, draft: FastCreatorDraft): void {
    if (!this.serverDraftIds.has(id) || this.serverDraftFingerprint(draft) === this.lastServerDraftFingerprints.get(id)) return;

    const previousTimer = this.serverDraftSaveTimers.get(id);
    if (previousTimer) clearTimeout(previousTimer);
    const timer = setTimeout(() => {
      this.serverDraftSaveTimers.delete(id);
      void this.flushServerDraftSave(id, draft);
    }, 1200);
    this.serverDraftSaveTimers.set(id, timer);
  }

  private async flushServerDraftSave(id: string, draft: FastCreatorDraft): Promise<void> {
    if (this.serverDraftSaveInFlight.has(id)) {
      this.pendingServerDrafts.set(id, draft);
      return;
    }

    const fingerprint = this.serverDraftFingerprint(draft);
    if (fingerprint === this.lastServerDraftFingerprints.get(id)) return;
    this.serverDraftSaveInFlight.add(id);

    try {
      const savedDraft = await this.persistDraftToServer(id, draft);
      const currentFingerprint = this.activeSavedDraftId === id
        ? this.serverDraftFingerprint(this.createCurrentDraftSnapshot())
        : '';
      if (currentFingerprint === fingerprint) {
        this.galleryImages = savedDraft.galleryImages;
        this.persistSavedDraft(id, savedDraft, this.serverDraftSummaries.get(id)?.updatedAtUtc);
      }
      this.draftStorageError = '';
    } catch (error) {
      console.warn('FastCreator automatic database draft save failed:', error);
      this.draftStorageError = this.getServerErrorMessage(error, 'listings.fastCreator.savedDrafts.serverSaveFailed');
      if (this.failedServerDraftFingerprints.get(id) !== fingerprint) {
        this.failedServerDraftFingerprints.set(id, fingerprint);
        this.showToast(this.draftStorageError);
      }
    } finally {
      this.serverDraftSaveInFlight.delete(id);
      const pendingDraft = this.pendingServerDrafts.get(id);
      if (pendingDraft) {
        this.pendingServerDrafts.delete(id);
        void this.flushServerDraftSave(id, pendingDraft);
      }
    }
  }

  private serverDraftFingerprint(draft: FastCreatorDraft): string {
    const { savedAt: _savedAt, savedDraftId: _savedDraftId, ...content } = draft;
    return JSON.stringify({
      ...content,
      galleryImages: (content.galleryImages || []).map(image => ({
        ...image,
        url: image.serverImageId ? '' : image.url
      }))
    });
  }

  private getServerErrorMessage(error: unknown, fallbackKey: string): string {
    if (error instanceof HttpErrorResponse) {
      const response = error.error as { detail?: unknown } | null;
      if (response && typeof response.detail === 'string' && response.detail.trim()) return response.detail;
    }
    if (error instanceof Error && error.message) return error.message;
    return this.transloco.translate(fallbackKey);
  }

  private createSavedDraftId(): string {
    return `draft-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 9)}`;
  }

  private hasAnyDraftContent(): boolean {
    return !!(
      this.title?.trim() ||
      (this.priceUsd !== null && this.priceUsd !== undefined && this.priceUsd > 0) ||
      this.tags.length > 0 ||
      this.description?.trim() ||
      this.materials?.trim() ||
      this.galleryImages.length > 0 ||
      (this.enableVariations && this.variationRows.length > 0)
    );
  }

  // i18n-allow-tr-start
  private readonly TR_TO_EN_TAXONOMY_MAP: Record<string, string[]> = {
    'lamba': ['lamp', 'lighting', 'lights'],
    'ışık': ['light', 'lighting'],
    'abajur': ['lamp', 'lighting'],
    'gece lambası': ['night lights', 'lighting'],
    'ejderha': ['dragon', 'monsters & fantasy', 'fantasy', 'figurines', 'sculpture'],
    'figür': ['figurines', 'sculpture', 'collectibles'],
    'biblo': ['figurines', 'knick knacks', 'sculpture'],
    'heykel': ['sculpture', 'statues', 'figurines', 'art objects'],
    'yüzük': ['rings', 'solitaire rings', 'band rings'],
    'kolye': ['necklaces', 'pendants', 'pendant necklaces'],
    'küpe': ['earrings', 'drop & dangle earrings', 'stud earrings'],
    'bileklik': ['bracelets', 'charm bracelets'],
    'takı': ['jewelry'],
    'çanta': ['bags & purses', 'handbags', 'shoulder bags', 'tote bags', 'crossbody bags', 'backpacks'],
    'omuz çantası': ['shoulder bags'],
    'sırt çantası': ['backpacks'],
    'el çantası': ['top handle bags', 'clutches & evening bags'],
    'bez çanta': ['tote bags'],
    'cüzdan': ['wallets', 'money clips', 'wallets & money clips'],
    'tişört': ['t-shirts', 'tops & tees'],
    'gömlek': ['dress shirts', 'button downs', 'oxfords'],
    'elbise': ['dresses'],
    'sweatshirt': ['sweatshirts', 'hoodies & sweatshirts'],
    'kapüşonlu': ['hoodies', 'hoodies & sweatshirts'],
    'şapka': ['hats & caps', 'hats & head coverings'],
    'bere': ['beanies', 'hats & caps'],
    'ayakkabı': ['shoes', 'boots', 'sneakers'],
    'terlik': ['slippers'],
    'kupa': ['mugs', 'drinkware'],
    'bardak': ['drinkware', 'tumblers', 'glassware'],
    'mum': ['candles', 'candleholders'],
    'mumluk': ['candleholders'],
    'vazo': ['vases', 'vessels'],
    'saksı': ['planters & pots', 'planters'],
    'yastık': ['pillows', 'cushions'],
    'kırlent': ['pillow covers', 'pillows'],
    'tablo': ['paintings', 'prints', 'canvas'],
    'resim': ['paintings', 'prints', 'drawing & illustration'],
    'duvar': ['wall decor', 'wall hangings'],
    'poster': ['posters', 'music & movie posters', 'prints'],
    'anahtarlık': ['keychains', 'keychains & lanyards'],
    'oyuncak': ['toys', 'games', 'puzzles'],
    'bebek': ['dolls', 'baby'],
    'çocuk': ['kids', 'child'],
    'evcil': ['pet supplies', 'pet'],
    'köpek': ['dog', 'pet supplies'],
    'kedi': ['cat', 'pet supplies'],
    'düğün': ['weddings', 'bridal'],
    'kırtasiye': ['paper & party supplies', 'stationery'],
    'defter': ['journals & notebooks', 'blank books'],
    'kart': ['greeting cards', 'invitations'],
    'dijital': ['digital', 'digital prints', 'craft machine files'],
    '3d': ['3d printer files', 'figurines', 'sculpture', 'monsters & fantasy'],
    'stl': ['3d printer files', 'digital'],
    'maske': ['masks', 'costume masks', 'face masks', 'masquerade masks', 'costumes'],
    'yüz maskesi': ['face masks', 'costume masks', 'masks'],
    'cosplay': ['costumes', 'costume masks', 'costume accessories', 'props'],
    'kostüm': ['costumes', 'costume accessories', 'costume masks'],
    'kask': ['helmets', 'costume hats & headpieces', 'costumes'],
    'büst': ['busts', 'sculpture', 'figurines', 'statues'],
    'stand': ['stands', 'holders', 'display stands', 'organizers'],
    'tutucu': ['holders', 'stands', 'organizers'],
    'saat': ['clocks', 'watches', 'wall clocks'],
    'kutu': ['boxes', 'storage', 'jewelry boxes', 'gift boxes'],
    'raf': ['shelves', 'wall shelves', 'storage']
  };
  // i18n-allow-tr-end

  private readonly DEPT_ICONS: Record<string, string> = {
    'Home & Living': '🏠',
    'Craft Supplies & Tools': '🎨',
    'Clothing': '👕',
    'Toys & Games': '🧸',
    'Bath & Beauty': '🧼',
    'Shoes': '👟',
    'Paper & Party Supplies': '🎉',
    'Weddings': '💍',
    'Electronics & Accessories': '🔌',
    'Books, Movies & Music': '📚',
    'Accessories': '🧢',
    'Art & Collectibles': '🖼️',
    'Jewelry': '💎',
    'Pet Supplies': '🐾',
    'Bags & Purses': '👜'
  };

  getDepartmentIcon(deptName: string): string {
    return this.DEPT_ICONS[deptName] || '📁';
  }

  extractDepartments(): void {
    const counts = new Map<string, number>();
    for (const cat of this.categoriesList) {
      const dept = cat.path.split(' > ')[0]?.trim();
      if (dept) {
        counts.set(dept, (counts.get(dept) || 0) + 1);
      }
    }
    this.departmentsList = Array.from(counts.entries())
      .map(([name, count]) => ({
        name,
        count,
        icon: this.getDepartmentIcon(name)
      }))
      .sort((a, b) => b.count - a.count);
  }

  clearCategorySearch(): void {
    this.categorySearchTerm = '';
    this.filterCategories();
  }

  expandSearchTerms(rawQ: string): string[] {
    if (!rawQ) return [];
    const lower = rawQ.toLowerCase().trim();
    const terms = new Set<string>();
    terms.add(lower);

    if (this.TR_TO_EN_TAXONOMY_MAP[lower]) {
      this.TR_TO_EN_TAXONOMY_MAP[lower].forEach(t => terms.add(t.toLowerCase()));
    }

    const words = lower.split(/\s+/);
    for (const word of words) {
      if (word.length >= 2) {
        terms.add(word);
        if (this.TR_TO_EN_TAXONOMY_MAP[word]) {
          this.TR_TO_EN_TAXONOMY_MAP[word].forEach(t => terms.add(t.toLowerCase()));
        }
      }
    }

    return Array.from(terms);
  }

  loadCategories(): void {
    this.isLoadingCategories = true;
    this.etsyApi.getSellerTaxonomy().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isLoadingCategories = false;
        this.categoriesList = res?.results || [];
        this.extractDepartments();

        if (this.selectedTaxonomyId > 0) {
          const match = this.categoriesList.find(c => c.id === this.selectedTaxonomyId);
          if (match) {
            this.selectedCategory = match.path;
            this.selectedCategoryCombo = `${match.id}|${match.path}`;
            const dept = match.path.split(' > ')[0]?.trim();
            if (dept) this.selectedDepartment = dept;
          }
        } else if (this.selectedCategory) {
          const norm = (s: string) => (s || '').toLowerCase().replace(/\s*>\s*/g, ' > ').trim();
          const selNorm = norm(this.selectedCategory);
          const leaf = taxonomyLeafName(this.selectedCategory);
          const match = this.categoriesList.find(c => norm(c.path) === selNorm || norm(c.name) === selNorm || (leaf && taxonomyLeafName(c.path) === leaf));
          if (match) {
            this.selectedTaxonomyId = match.id;
            this.selectedCategory = match.path;
            this.selectedCategoryCombo = `${match.id}|${match.path}`;
            const dept = match.path.split(' > ')[0]?.trim();
            if (dept) this.selectedDepartment = dept;
          }
        }
        this.filterCategories();
      },
      error: () => {
        this.isLoadingCategories = false;
      }
    });
  }

  filterCategories(): void {
    const rawQ = (this.categorySearchTerm || '').trim().toLowerCase();
    const queryTerms = this.expandSearchTerms(rawQ);
    const dept = this.selectedDepartment;

    let filtered = this.categoriesList;

    // 1. Bölüm filtresi
    if (dept) {
      filtered = filtered.filter(c => c.path.startsWith(dept + ' > ') || c.path === dept);
    }

    // 2. Arama terimleri filtresi (TR & EN)
    if (queryTerms.length > 0) {
      filtered = filtered.filter(c => {
        const p = c.path.toLowerCase();
        const n = c.name.toLowerCase();
        return queryTerms.some(term => p.includes(term) || n.includes(term));
      });
    }

    // 3. Gösterim listesi (bölüm seçiliyse veya arama yapılıyorsa ilk 300, yoksa ilk 250)
    let baseList = filtered.slice(0, 300);

    // Aktif seçili olan kategori listede yoksa en başa ekle (kullanıcı seçimini kaybetmesin)
    if (this.selectedTaxonomyId > 0) {
      const selectedItem: EtsyTaxonomyItemDto | undefined =
        this.categoriesList.find(c => c.id === this.selectedTaxonomyId)
        ?? (this.selectedCategory
          ? { id: this.selectedTaxonomyId, path: this.selectedCategory, name: this.selectedCategory.split('>').pop()?.trim() || this.selectedCategory }
          : undefined);
      if (selectedItem && !baseList.some(c => c.id === this.selectedTaxonomyId)) {
        baseList.unshift(selectedItem);
      }
      // Combo değeri, listede render edilen option değeriyle birebir aynı olmalı (aksi halde select boş görünür)
      if (selectedItem) {
        this.selectedCategoryCombo = `${selectedItem.id}|${selectedItem.path}`;
      }
    }

    this.filteredCategories = baseList;
  }

  trackByTaxonomyId(_: number, cat: EtsyTaxonomyItemDto): number {
    return cat.id;
  }

  selectCategoryItem(cat: EtsyTaxonomyItemDto): void {
    this.selectedTaxonomyId = cat.id;
    this.selectedCategory = cat.path;
    this.selectedCategoryCombo = `${cat.id}|${cat.path}`;
    this.loadTaxonomyProperties(cat.id);
    this.showToast(this.transloco.translate('listings.fastCreator.messages.categorySelected', { id: cat.id, path: cat.path }));
  }

  loadShippingProfiles(): void {
    this.isLoadingShippingProfiles = true;
    this.etsyApi.getShippingProfiles().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isLoadingShippingProfiles = false;
        const results = res?.results || (Array.isArray(res) ? res : []);
        if (results.length > 0) {
          this.shippingProfilesList = results
            .map((p: any) => {
              const id = Number(p.shippingProfileId ?? p.shipping_profile_id ?? p.id ?? 0);
              return {
                id,
                title: p.title || this.transloco.translate('listings.fastCreator.messages.profileFallback', { id }),
                minDays: p.minProcessingDays ?? p.min_processing_days ?? undefined,
                maxDays: p.maxProcessingDays ?? p.max_processing_days ?? undefined,
                processingDaysDisplay: p.processingDaysDisplay ?? p.processing_days_display ?? p.processing_days_display_label ?? undefined,
                minDeliveryDays: p.minDeliveryDays ?? p.min_delivery_days ?? undefined,
                maxDeliveryDays: p.maxDeliveryDays ?? p.max_delivery_days ?? undefined,
                deliveryDaysDisplay: p.deliveryDaysDisplay ?? p.delivery_days_display ?? undefined,
                hasFreeShipping: !!(p.hasFreeShipping ?? p.has_free_shipping),
                originCountryIso: p.originCountryIso ?? p.origin_country_iso ?? undefined,
                mailClass: p.mailClass ?? p.mail_class ?? undefined,
                destinationsSummary: p.destinationsSummary ?? p.destinations_summary ?? undefined,
                primaryCostDisplay: p.primaryCostDisplay ?? p.primary_cost_display ?? undefined
              };
            })
            .filter((p: { id: number }) => p.id > 0);
          if (this.shippingProfilesList.length > 0 &&
              (!this.selectedShippingProfileId || !this.shippingProfilesList.some(p => p.id === Number(this.selectedShippingProfileId)))) {
            this.selectedShippingProfileId = this.shippingProfilesList[0].id;
          }
        }
      },
      error: () => {
        this.isLoadingShippingProfiles = false;
      }
    });
  }

  loadReadinessStates(): void {
    this.isLoadingReadinessStates = true;
    this.etsyApi.getReadinessStates().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isLoadingReadinessStates = false;
        const results = res?.results || (Array.isArray(res) ? res : []);
        if (results.length > 0) {
          this.readinessStatesList = results
            .map((r: any) => {
              const id = Number(r.readinessStateId ?? r.readiness_state_id ?? r.id ?? 0);
              return {
                id,
                title: r.title || this.transloco.translate('listings.fastCreator.messages.readinessFallback', { id }),
                minDays: r.minProcessingTime ?? r.min_processing_time ?? undefined,
                maxDays: r.maxProcessingTime ?? r.max_processing_time ?? undefined,
                state: r.readinessState ?? r.readiness_state ?? undefined,
                unit: r.processingTimeUnit ?? r.processing_time_unit ?? undefined
              };
            })
            .filter((r: { id: number }) => r.id > 0);
          if (this.readinessStatesList.length > 0 &&
              (!this.selectedReadinessStateId || !this.readinessStatesList.some(r => r.id === Number(this.selectedReadinessStateId)))) {
            this.selectedReadinessStateId = this.readinessStatesList[0].id;
          }
        }
      },
      error: () => {
        this.isLoadingReadinessStates = false;
      }
    });
  }

  loadReturnPolicies(): void {
    this.isLoadingReturnPolicies = true;
    this.etsyApi.getReturnPolicies().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isLoadingReturnPolicies = false;
        const results = res?.results || (Array.isArray(res) ? res : []);
        this.returnPoliciesList = results
          .map((p: any) => ({
            returnPolicyId: Number(p.returnPolicyId ?? p.return_policy_id ?? 0),
            acceptsReturns: !!(p.acceptsReturns ?? p.accepts_returns),
            acceptsExchanges: !!(p.acceptsExchanges ?? p.accepts_exchanges),
            returnDeadline: p.returnDeadline ?? p.return_deadline ?? null,
            title: p.title || this.transloco.translate('listings.fastCreator.messages.returnPolicyFallback', { id: p.returnPolicyId ?? p.return_policy_id })
          }))
          .filter(p => p.returnPolicyId > 0);

        if (this.returnPoliciesList.length > 0 &&
            (!this.selectedReturnPolicyId || !this.returnPoliciesList.some(p => p.returnPolicyId === this.selectedReturnPolicyId))) {
          this.selectedReturnPolicyId = this.returnPoliciesList[0].returnPolicyId;
        }
      },
      error: () => {
        this.isLoadingReturnPolicies = false;
      }
    });
  }

  openReturnPolicyModal(): void {
    this.newPolicyAcceptsReturns = true;
    this.newPolicyAcceptsExchanges = true;
    this.newPolicyDeadline = 30;
    this.returnPolicyModalError = '';
    this.isCreatingReturnPolicy = false;
    this.isReturnPolicyModalOpen = true;
  }

  closeReturnPolicyModal(): void {
    if (this.isCreatingReturnPolicy) return;
    this.isReturnPolicyModalOpen = false;
  }

  get newPolicyPreviewTitle(): string {
    const days = (this.newPolicyAcceptsReturns || this.newPolicyAcceptsExchanges) && this.newPolicyDeadline
      ? this.transloco.translate('listings.fastCreator.messages.rpPreviewDays', { days: this.newPolicyDeadline })
      : '';
    if (this.newPolicyAcceptsReturns && this.newPolicyAcceptsExchanges) {
      return this.transloco.translate('listings.fastCreator.messages.rpPreviewBoth', { days });
    }
    if (this.newPolicyAcceptsReturns) {
      return this.transloco.translate('listings.fastCreator.messages.rpPreviewReturns', { days });
    }
    if (this.newPolicyAcceptsExchanges) {
      return this.transloco.translate('listings.fastCreator.messages.rpPreviewExchanges', { days });
    }
    return this.transloco.translate('listings.fastCreator.messages.rpPreviewNone');
  }

  submitCreateReturnPolicy(): void {
    const requiresDeadline = this.newPolicyAcceptsReturns || this.newPolicyAcceptsExchanges;
    if (requiresDeadline && (!this.newPolicyDeadline || this.newPolicyDeadline <= 0)) {
      this.returnPolicyModalError = this.transloco.translate('listings.fastCreator.messages.rpSelectDeadlineError');
      return;
    }

    this.isCreatingReturnPolicy = true;
    this.returnPolicyModalError = '';

    this.etsyApi.createReturnPolicy({
      acceptsReturns: this.newPolicyAcceptsReturns,
      acceptsExchanges: this.newPolicyAcceptsExchanges,
      returnDeadline: requiresDeadline ? Number(this.newPolicyDeadline) : null
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.isCreatingReturnPolicy = false;
        const createdId = Number((created as any)?.returnPolicyId ?? (created as any)?.return_policy_id ?? 0);
        if (created && createdId > 0) {
          const normalized: EtsyReturnPolicyDto = {
            returnPolicyId: createdId,
            acceptsReturns: !!(created as any).acceptsReturns,
            acceptsExchanges: !!(created as any).acceptsExchanges,
            returnDeadline: (created as any).returnDeadline ?? null,
            title: created.title || this.newPolicyPreviewTitle
          };
          const existingIdx = this.returnPoliciesList.findIndex(p => p.returnPolicyId === createdId);
          if (existingIdx >= 0) {
            this.returnPoliciesList[existingIdx] = normalized;
          } else {
            this.returnPoliciesList = [normalized, ...this.returnPoliciesList];
          }
          this.selectedReturnPolicyId = createdId;
          this.saveDraftToStorage();
          this.isReturnPolicyModalOpen = false;
          this.showToast(this.transloco.translate('listings.fastCreator.messages.rpCreatedToast', { title: normalized.title, id: createdId }));
        } else {
          this.isReturnPolicyModalOpen = false;
          this.loadReturnPolicies();
        }
      },
      error: (err) => {
        this.isCreatingReturnPolicy = false;
        const parsed = extractClientValidationErrors(err, this.transloco.translate('listings.fastCreator.messages.rpCreateError'));
        this.returnPolicyModalError = parsed.summary;
      }
    });
  }

  get selectedShippingProfileDetail() {
    if (!this.selectedShippingProfileId) return null;
    return this.shippingProfilesList.find(p => p.id === Number(this.selectedShippingProfileId)) || null;
  }

  formatShippingProfileOption(prof: {
    id: number;
    title: string;
    minDeliveryDays?: number;
    maxDeliveryDays?: number;
    deliveryDaysDisplay?: string;
    processingDaysDisplay?: string;
    hasFreeShipping?: boolean;
    primaryCostDisplay?: string;
  }): string {
    const parts: string[] = [];
    const deliverySuffix = this.transloco.translate('listings.fastCreator.messages.spDeliveryDaysSuffix');
    let duration = '';
    if (prof.minDeliveryDays && prof.maxDeliveryDays) {
      duration = prof.minDeliveryDays === prof.maxDeliveryDays
        ? `${prof.minDeliveryDays} ${deliverySuffix}`
        : `${prof.minDeliveryDays}-${prof.maxDeliveryDays} ${deliverySuffix}`;
    } else {
      duration = prof.deliveryDaysDisplay || prof.processingDaysDisplay || '';
    }
    if (duration) {
      parts.push(duration);
    }
    const costLabel = prof.hasFreeShipping
      ? this.transloco.translate('listings.fastCreator.messages.spFreeLabel')
      : (prof.primaryCostDisplay || '');
    if (costLabel) {
      parts.push(costLabel);
    }
    const name = (prof.title || '').trim();
    if (name) {
      parts.push(name);
    }
    if (parts.length === 0) {
      return `${this.transloco.translate('listings.fastCreator.messages.spNoDurationFallback')} (#${prof.id})`;
    }
    return parts.join(' · ');
  }

  formatReadinessStateOption(rState: {
    id: number;
    title: string;
    minDays?: number;
    maxDays?: number;
    state?: string;
    unit?: string;
  }): string {
    const min = Number(rState.minDays ?? 0);
    const max = Number(rState.maxDays ?? 0);
    const isWeeks = (rState.unit || '').toLowerCase() === 'weeks';
    const unitLabel = isWeeks
      ? this.transloco.translate('listings.fastCreator.messages.rsUnitWeeks')
      : this.transloco.translate('listings.fastCreator.messages.rsUnitDays');
    const prepSuffix = this.transloco.translate('listings.fastCreator.messages.rsPrepSuffix');
    const stateLabel = (rState.state || '').toLowerCase() === 'made_to_order'
      ? this.transloco.translate('listings.fastCreator.messages.rsMadeToOrderShort')
      : ((rState.state || '').toLowerCase() === 'ready_to_ship'
        ? this.transloco.translate('listings.fastCreator.messages.rsReadyToShipShort')
        : '');

    if (min > 0 || max > 0) {
      const range = min > 0 && max > 0
        ? (min === max ? `${min} ${unitLabel}` : `${min}-${max} ${unitLabel}`)
        : `${max || min} ${unitLabel}`;
      return stateLabel ? `${range} ${prepSuffix} · ${stateLabel}` : `${range} ${prepSuffix}`;
    }

    return rState.title || this.transloco.translate('listings.fastCreator.messages.readinessFallback', { id: rState.id });
  }

  openShippingProfileModal(): void {
    this.newSpOriginCountry = 'TR';
    this.newSpOriginPostalCode = '';
    this.newSpDestinationKey = 'region:none';
    this.newSpMinDeliveryDays = 3;
    this.newSpMaxDeliveryDays = 7;
    this.newSpFreeShipping = true;
    this.newSpPrimaryCost = 0;
    this.newSpSecondaryCost = 0;
    this.newSpTitle = this.buildSuggestedShippingProfileTitle();
    this.shippingProfileModalError = '';
    this.isCreatingShippingProfile = false;
    this.isShippingProfileModalOpen = true;
  }

  closeShippingProfileModal(): void {
    if (this.isCreatingShippingProfile) return;
    this.isShippingProfileModalOpen = false;
  }

  onNewSpFreeShippingChange(): void {
    if (this.newSpFreeShipping) {
      this.newSpPrimaryCost = 0;
      this.newSpSecondaryCost = 0;
    }
  }

  onNewSpMinDeliveryDaysChange(): void {
    const min = Number(this.newSpMinDeliveryDays);
    const max = Number(this.newSpMaxDeliveryDays);
    if (Number.isFinite(min) && (!Number.isFinite(max) || max < min)) {
      this.newSpMaxDeliveryDays = Math.min(45, Math.max(1, min));
    }
  }

  private buildSuggestedShippingProfileTitle(): string {
    const min = Math.max(1, Number(this.newSpMinDeliveryDays) || 3);
    const max = Math.max(min, Number(this.newSpMaxDeliveryDays) || 7);
    const daysText = min === max ? `${min}d` : `${min}-${max}d`;
    const costText = this.newSpFreeShipping || Number(this.newSpPrimaryCost) === 0 ? 'Free' : `$${Number(this.newSpPrimaryCost || 0).toFixed(0)}`;
    const destCode = this.newSpDestinationKey.startsWith('country:')
      ? this.newSpDestinationKey.replace('country:', '')
      : (this.newSpDestinationKey === 'region:eu' ? 'EU' : (this.newSpDestinationKey === 'region:non_eu' ? 'Non-EU' : 'Global'));
    return `${this.newSpOriginCountry}-${destCode} ${daysText} ${costText}`;
  }

  get newSpPreviewLabel(): string {
    const min = Math.max(1, Number(this.newSpMinDeliveryDays) || 1);
    const max = Math.max(min, Number(this.newSpMaxDeliveryDays) || min);
    const deliverySuffix = this.transloco.translate('listings.fastCreator.messages.spDeliveryDaysSuffix');
    const daysText = min === max ? `${min} ${deliverySuffix}` : `${min}-${max} ${deliverySuffix}`;
    const costText = this.newSpFreeShipping || Number(this.newSpPrimaryCost) === 0
      ? this.transloco.translate('listings.fastCreator.messages.spFreeLabel')
      : `$${Number(this.newSpPrimaryCost || 0).toFixed(2)}`;
    const title = (this.newSpTitle || '').trim() || this.buildSuggestedShippingProfileTitle();
    return `${daysText} · ${costText} · ${title}`;
  }

  submitCreateShippingProfile(): void {
    const title = (this.newSpTitle || '').trim();
    if (!title) {
      this.shippingProfileModalError = this.transloco.translate('listings.fastCreator.messages.spTitleRequiredError');
      return;
    }

    const minDays = Number(this.newSpMinDeliveryDays);
    const maxDays = Number(this.newSpMaxDeliveryDays);
    if (!Number.isFinite(minDays) || !Number.isFinite(maxDays) || minDays < 1 || maxDays > 45 || minDays > maxDays) {
      this.shippingProfileModalError = this.transloco.translate('listings.fastCreator.messages.spDaysRangeError');
      return;
    }

    const primaryCost = this.newSpFreeShipping ? 0 : Number(this.newSpPrimaryCost);
    const secondaryCost = this.newSpFreeShipping ? 0 : Number(this.newSpSecondaryCost);
    if (!Number.isFinite(primaryCost) || !Number.isFinite(secondaryCost) || primaryCost < 0 || secondaryCost < 0) {
      this.shippingProfileModalError = this.transloco.translate('listings.fastCreator.messages.spCostError');
      return;
    }

    const originIso = (this.newSpOriginCountry || 'TR').trim().toUpperCase();
    const postalCode = (this.newSpOriginPostalCode || '').trim();
    if ((originIso === 'US' || originIso === 'CA') && !postalCode) {
      this.shippingProfileModalError = this.transloco.translate('listings.fastCreator.messages.spPostalRequiredError');
      return;
    }

    const isCountryDest = this.newSpDestinationKey.startsWith('country:');
    const destinationCountryIso = isCountryDest ? this.newSpDestinationKey.replace('country:', '') : null;
    const destinationRegion = !isCountryDest ? this.newSpDestinationKey.replace('region:', '') : null;

    this.isCreatingShippingProfile = true;
    this.shippingProfileModalError = '';

    this.etsyApi.createShippingProfile({
      title,
      originCountryIso: originIso,
      originPostalCode: postalCode || null,
      primaryCost,
      secondaryCost,
      destinationCountryIso,
      destinationRegion,
      minDeliveryDays: Math.round(minDays),
      maxDeliveryDays: Math.round(maxDays)
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.isCreatingShippingProfile = false;
        const createdId = Number(created?.shippingProfileId ?? created?.shipping_profile_id ?? created?.id ?? 0);
        if (created && createdId > 0) {
          const normalized = {
            id: createdId,
            title: created.title || title,
            minDays: created.minProcessingDays ?? created.min_processing_days ?? undefined,
            maxDays: created.maxProcessingDays ?? created.max_processing_days ?? undefined,
            processingDaysDisplay: created.processingDaysDisplay ?? created.processing_days_display ?? undefined,
            minDeliveryDays: created.minDeliveryDays ?? created.min_delivery_days ?? Math.round(minDays),
            maxDeliveryDays: created.maxDeliveryDays ?? created.max_delivery_days ?? Math.round(maxDays),
            deliveryDaysDisplay: created.deliveryDaysDisplay ?? created.delivery_days_display ?? (minDays === maxDays
              ? `${minDays} ${this.transloco.translate('listings.fastCreator.messages.spDeliveryDaysSuffix')}`
              : `${minDays}-${maxDays} ${this.transloco.translate('listings.fastCreator.messages.spDeliveryDaysSuffix')}`),
            hasFreeShipping: !!(created.hasFreeShipping ?? created.has_free_shipping ?? (primaryCost === 0)),
            originCountryIso: created.originCountryIso ?? created.origin_country_iso ?? originIso,
            mailClass: created.mailClass ?? created.mail_class ?? undefined,
            destinationsSummary: created.destinationsSummary ?? created.destinations_summary ?? undefined,
            primaryCostDisplay: created.primaryCostDisplay ?? created.primary_cost_display ?? (primaryCost === 0 ? this.transloco.translate('listings.fastCreator.messages.spFreeLabel') : `$${primaryCost.toFixed(2)}`)
          };
          const existingIdx = this.shippingProfilesList.findIndex(p => p.id === createdId);
          if (existingIdx >= 0) {
            this.shippingProfilesList[existingIdx] = normalized;
          } else {
            this.shippingProfilesList = [normalized, ...this.shippingProfilesList];
          }
          this.selectedShippingProfileId = createdId;
          this.saveDraftToStorage();
          this.isShippingProfileModalOpen = false;
          this.showToast(this.transloco.translate('listings.fastCreator.messages.spCreatedToast', {
            label: this.formatShippingProfileOption(normalized)
          }));
        } else {
          this.isShippingProfileModalOpen = false;
          this.loadShippingProfiles();
        }
      },
      error: (err) => {
        this.isCreatingShippingProfile = false;
        const parsed = extractClientValidationErrors(err, this.transloco.translate('listings.fastCreator.messages.spCreateError'));
        this.shippingProfileModalError = parsed.summary;
      }
    });
  }

  openReadinessStateModal(): void {
    this.newRsType = 'made_to_order';
    this.newRsMinTime = 1;
    this.newRsMaxTime = 3;
    this.newRsUnit = 'days';
    this.readinessStateModalError = '';
    this.isCreatingReadinessState = false;
    this.isReadinessStateModalOpen = true;
  }

  closeReadinessStateModal(): void {
    if (this.isCreatingReadinessState) return;
    this.isReadinessStateModalOpen = false;
  }

  onNewRsMinChange(): void {
    if (Number(this.newRsMaxTime) < Number(this.newRsMinTime)) {
      this.newRsMaxTime = Number(this.newRsMinTime);
    }
  }

  get newRsPreviewLabel(): string {
    return this.formatReadinessStateOption({
      id: 0,
      title: '',
      minDays: Number(this.newRsMinTime),
      maxDays: Number(this.newRsMaxTime),
      state: this.newRsType,
      unit: this.newRsUnit
    });
  }

  submitCreateReadinessState(): void {
    const min = Number(this.newRsMinTime);
    const max = Number(this.newRsMaxTime);
    if (!Number.isFinite(min) || !Number.isFinite(max) || min < 1 || max > 10 || min > max) {
      this.readinessStateModalError = this.transloco.translate('listings.fastCreator.messages.rsDaysRangeError');
      return;
    }

    this.isCreatingReadinessState = true;
    this.readinessStateModalError = '';

    this.etsyApi.createReadinessState({
      readinessState: this.newRsType,
      minProcessingTime: Math.round(min),
      maxProcessingTime: Math.round(max),
      processingTimeUnit: this.newRsUnit
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.isCreatingReadinessState = false;
        const createdId = Number(created?.readinessStateId ?? created?.readiness_state_id ?? created?.id ?? 0);
        if (created && createdId > 0) {
          const normalized = {
            id: createdId,
            title: created.title || this.newRsPreviewLabel,
            minDays: created.minProcessingTime ?? created.min_processing_time ?? Math.round(min),
            maxDays: created.maxProcessingTime ?? created.max_processing_time ?? Math.round(max),
            state: created.readinessState ?? created.readiness_state ?? this.newRsType,
            unit: created.processingTimeUnit ?? created.processing_time_unit ?? this.newRsUnit
          };
          const existingIdx = this.readinessStatesList.findIndex(r => r.id === createdId);
          if (existingIdx >= 0) {
            this.readinessStatesList[existingIdx] = normalized;
          } else {
            this.readinessStatesList = [normalized, ...this.readinessStatesList];
          }
          this.selectedReadinessStateId = createdId;
          this.saveDraftToStorage();
          this.isReadinessStateModalOpen = false;
          this.showToast(this.transloco.translate('listings.fastCreator.messages.rsCreatedToast', {
            label: this.formatReadinessStateOption(normalized)
          }));
        } else {
          this.isReadinessStateModalOpen = false;
          this.loadReadinessStates();
        }
      },
      error: (err) => {
        this.isCreatingReadinessState = false;
        const parsed = extractClientValidationErrors(err, this.transloco.translate('listings.fastCreator.messages.rsCreateError'));
        this.readinessStateModalError = parsed.summary;
      }
    });
  }

  get usdTryRate(): number {
    return this.etsyApi.exchangeRate();
  }

  get variationProfitSummary(): VariationNetProfitSummary {
    return calculateVariationNetProfits(
      this.variationRows || [],
      Number(this.priceUsd) || 0,
      Number(this.estimatedShippingCostUsd) || 0,
      this.usdTryRate,
      this.includeOffsiteAdsFee
    );
  }

  get variationProfitRows(): VariationNetProfitRow[] {
    return this.variationProfitSummary.rows;
  }

  get netProfitBreakdown(): EtsyNetProfitBreakdown {
    if (this.hasActiveVariations && this.selectedProfitVariationKey !== '__base__') {
      const selected = this.variationProfitRows.find(r => r.key === this.selectedProfitVariationKey);
      if (selected) {
        return selected.breakdown;
      }
    }
    return calculateEtsyNetProfit({
      salePriceUsd: this.effectivePrice,
      shippingCostUsd: this.estimatedShippingCostUsd ?? 0,
      usdTryRate: this.usdTryRate,
      includeOffsiteAds: this.includeOffsiteAdsFee
    });
  }

  getRowNetProfit(row: VariationRow): EtsyNetProfitBreakdown {
    const rowPrice = Number(row.price) > 0 ? Number(row.price) : (Number(this.priceUsd) || 0);
    return calculateEtsyNetProfit({
      salePriceUsd: rowPrice,
      shippingCostUsd: this.estimatedShippingCostUsd ?? 0,
      usdTryRate: this.usdTryRate,
      includeOffsiteAds: this.includeOffsiteAdsFee
    });
  }

  selectProfitVariation(key: string): void {
    this.selectedProfitVariationKey = key || '__base__';
  }

  // --- TEMPLATE ACTIONS ---
  applyTemplateById(id: string): void {
    const tmpl = this.templates.find(t => t.id === id);
    if (!tmpl) return;
    this.selectedTemplateId = tmpl.id;
    this.title = tmpl.sampleTitle;
    this.priceUsd = tmpl.defaultPrice;
    this.updatePriceTry();
    this.tags = [...tmpl.sampleTags];
    this.description = tmpl.sampleDesc;
    this.selectedCategory = tmpl.category;
    this.materials = tmpl.materials;
    this.rebuildVariationGrid();
  }

  saveCurrentAsTemplate(): void {
    const name = prompt(
      this.transloco.translate('listings.fastCreator.messages.promptTemplateName'),
      this.transloco.translate('listings.fastCreator.messages.defaultTemplateName', { num: this.templates.length + 1 })
    );
    if (!name) return;
    const newId = 'custom_' + Date.now();
    this.templates.push({
      id: newId,
      name: '📁 ' + name,
      category: this.selectedCategory,
      defaultPrice: this.priceUsd || 0,
      sampleTitle: this.title,
      sampleTags: [...this.tags],
      sampleDesc: this.description,
      materials: this.materials
    });
    this.selectedTemplateId = newId;
    this.showToast(this.transloco.translate('listings.fastCreator.messages.templateSaved'));
  }

  deleteCurrentTemplate(): void {
    if (this.templates.length === 0) {
      alert(this.transloco.translate('listings.fastCreator.messages.noTemplateToDelete'));
      return;
    }
    if (confirm(this.transloco.translate('listings.fastCreator.messages.confirmDeleteTemplate'))) {
      this.templates = this.templates.filter(t => t.id !== this.selectedTemplateId);
      this.selectedTemplateId = '';
      this.resetForm();
      this.showToast(this.transloco.translate('listings.fastCreator.messages.templateDeleted'));
    }
  }

  // --- PRICING & LOGISTICS ---
  onPriceChange(): void {
    this.updatePriceTry();
    this.propagateBasePriceToVariations();
  }

  onPriceTryChange(): void {
    if (this.usdTryRate > 0) {
      this.priceUsd = Number((this.priceTry / this.usdTryRate).toFixed(2));
      this.propagateBasePriceToVariations();
    }
  }

  private propagateBasePriceToVariations(): void {
    if (this.enableVariations && this.variationRows.length > 0) {
      const base = Number(this.priceUsd) || 0;
      if (!this.customVariationPricing || this.variationRows.every(r => (Number(r.price) || 0) <= 0)) {
        this.variationRows.forEach(r => {
          r.price = base;
        });
      }
    }
    this.rebuildVariationGrid();
  }

  updatePriceTry(): void {
    this.priceTry = Number(((this.priceUsd || 0) * this.usdTryRate).toFixed(2));
  }

  clearCloned(): void {
    this.aiService.clonedListing.set(null);
    this.clonedNotice = '';
    this.resetForm();
  }

  resetForm(): void {
    this.clearValidationErrors();
    this.clearDraftFromStorage();
    this.hasRestoredDraft = false;
    this.draftSavedAt = '';
    this.sellerNotes = '';
    this.originalNotesBackup = '';
    this.hasBackupNotes = false;
    this.descRiskWarnings = [];
    this.aiQuestionItems = [];
    this.aiTitleSuggestions = [];
    this.aiGeoPersonas = [];
    this.aiMarketingAngle = '';
    this.deepConversionAudit = null;
    this.taxonomyPropertiesList = [];
    this.selectedAttributeValues = {};
    this.aiAttributesReasoning = '';
    this.isPersonalizable = false;
    this.personalizationIsRequired = false;
    this.personalizationCharCountMax = 256;
    this.personalizationInstructions = '';
    this.personalizationQuestions = [];
    this.aiSuggestedPersonalizationQuestions = [];

    // 1. Ürün & SEO Bilgileri
    this.title = '';
    this.priceUsd = null;
    this.priceTry = 0;
    this.quantity = null;
    this.tags = [];
    this.newTagInput = '';
    this.description = '';
    this.materials = '';

    // 2. Görseller & AI Motoru
    this.galleryImages = [];
    this.stagedVideo = null;
    this.lastGeneratedImage = null;
    this.aiPrompt = '';
    this.isGeneratingAiImage = false;
    if (this.fileInputRef?.nativeElement) {
      this.fileInputRef.nativeElement.value = '';
    }

    // 3. Varyasyonlar & Kontrol
    this.enableVariations = false;
    this.varValues1 = '';
    this.enableVar2 = false;
    this.varValues2 = '';
    this.customVariationPricing = false;
    this.variationRows = [];
    this.excludedVariationKeys = [];
    this.variationAiAnalysis = null;
    this.selectedProfitVariationKey = '__base__';
    this.pricingAgentResult = null;
    this.competitorSnapshot = null;
    this.competitorSearchKeyword = '';
    this.competitorSearchManuallyEdited = false;
    this.isCompetitorAiDrawerOpen = false;
    this.pricingAgentError = '';
    this.isCompetitorPanelOpen = false;
    this.agentCustomSearchKeyword = '';
    this.drawerCarrierQuotes = [];
    this.carrierQuotesError = '';
    this.selectedCarrierKey = '';
    this.selectedCarrierName = '';

    // 4. Şablon & Klonlanan
    this.selectedTemplateId = '';
    this.clonedNotice = '';

    this.showToast(this.transloco.translate('listings.fastCreator.messages.formReset'));
  }

  // --- TAGS ---
  addTag(): void {
    const clean = this.newTagInput.trim().toLowerCase();
    if (!clean || clean.length > 20 || this.tags.length >= 13) return;
    if (!this.tags.includes(clean)) {
      this.tags.push(clean);
    }
    this.newTagInput = '';
  }

  removeTag(index: number): void {
    this.tags.splice(index, 1);
  }

  trimTags(): void {
    this.tags = this.tags.map(t => t.slice(0, 20).trim().toLowerCase()).filter(t => t.length > 0);
    this.showToast(this.transloco.translate('listings.fastCreator.messages.tagsTrimmed'));
  }

  // --- AI SUGGESTIONS ---
  suggestAiTitle(): void {
    const titleInput = this.title.trim();
    const notesInput = this.sellerNotes.trim();
    const descInput = this.description.trim();
    const imageUrls = this.galleryImages.map(img => img.url).filter((u): u is string => !!u && u.trim().length > 0);
    const input = titleInput || notesInput || descInput;

    if (!input && imageUrls.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterBasicInfoForAi'));
      return;
    }

    this.isGeneratingTitle = true;
    this.resolveCompetitorIntelForAi$().pipe(switchMap(competitorIntel => this.listingAiService.suggestTitle({
      input,
      category: this.selectedCategory,
      preliminaryNotes: this.buildEffectiveSellerNotes(descInput),
      materials: this.materials.trim(),
      variationsSummary: this.getVariationsSummary(),
      images: imageUrls,
      competitorIntel
    }))).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingTitle = false;
        this.title = res.value;
        this.aiTitleSuggestions = res.titleSuggestions || [];
        this.saveDraftToStorage();
        this.showToast(res.message);
      },
      error: (err) => {
        this.isGeneratingTitle = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.aiTitleError'));
      }
    });
  }

  selectAiTitleSuggestion(option: AiTitleSuggestionOption): void {
    if (!option?.title) return;
    this.title = option.title;
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.titleAngleApplied', { angle: option.angle }));
  }

  /**
   * AI yanıtını canlı Etsy taksonomisine karşı KATI doğrular.
   * - ID gerçek listede var ve yaprak adı AI'nın path'iyle tutarlıysa → kabul
   * - Aksi halde path / yaprak adı eşleşmesi (önce AI'ya gönderilen adaylar içinde)
   * - AI'ya gönderilen aday listesindeki ID → kabul
   * - Hiçbiri tutmazsa: kısa listenin 1. adayı "düşük güven" uyarısıyla (başlık kelimeleriyle körlemesine arama YOK)
   */
  groundTaxonomyRecommendation(res: CategoryAiSuggestion, candidates: EtsyTaxonomyItemDto[] = []): CategoryAiSuggestion {
    const list = this.categoriesList;
    if (!list || list.length === 0) return res;

    const resolve = (id: number, path: string): EtsyTaxonomyItemDto | undefined => {
      const norm = (s: string) => (s || '').toLowerCase().replace(/\s*>\s*/g, ' > ').trim();
      const cleanPath = norm(path);
      const leaf = taxonomyLeafName(path);
      const byId = id > 0 ? list.find(c => c.id === id) : undefined;

      // 1. ID canlı aday listesindeyse (AI'ya verdiğimiz resmi liste) ve ID veritabanında varsa → en güvenilir eşleşme
      if (byId && candidates.some(c => c.id === byId.id)) {
        return byId;
      }
      // 2. ID + path / yaprak adı tutarlı
      if (byId && (!cleanPath || norm(byId.path) === cleanPath || taxonomyLeafName(byId.path) === leaf)) {
        return byId;
      }
      // 3. Tam path eşleşmesi (normalize edilmiş)
      if (cleanPath) {
        const exact = list.find(c => norm(c.path) === cleanPath);
        if (exact) return exact;
        // 4. Yaprak adı eşleşmesi — önce AI'ya gönderilen adaylar içinde, sonra tüm listede
        if (leaf) {
          const leafMatch = candidates.find(c => taxonomyLeafName(c.path) === leaf)
            ?? list.find(c => norm(c.name) === leaf || taxonomyLeafName(c.path) === leaf);
          if (leafMatch) return leafMatch;
        }
      }
      // 5. Herhangi bir geçerli ID eşleşmesi
      if (byId) return byId;

      return undefined;
    };

    const match = resolve(res.taxonomyId, res.categoryPath);
    if (match) {
      res.taxonomyId = match.id;
      res.categoryPath = match.path;
    } else if (candidates.length > 0) {
      const fallback = candidates[0];
      const aiSaid = res.categoryPath || (res.taxonomyId ? `#${res.taxonomyId}` : this.transloco.translate('listings.fastCreator.messages.invalidAiResponse'));
      res.taxonomyId = fallback.id;
      res.categoryPath = fallback.path;
      res.confidenceScore = Math.min(res.confidenceScore || 40, 40);
      res.reasoning = this.transloco.translate('listings.fastCreator.messages.lowConfidenceReasoning', {
        aiSaid,
        original: res.reasoning || ''
      }).trim();
      res.message = this.transloco.translate('listings.fastCreator.messages.lowConfidenceMessage', {
        id: fallback.id,
        path: fallback.path
      });
    } else {
      // Doğrulanamadı ve aday yok → seçim yapılmasın
      res.taxonomyId = 0;
    }

    // Alternatifleri de aynı katı kuralla doğrula; doğrulanamayanları ve tekrarları at
    const seen = new Set<number>([res.taxonomyId]);
    res.alternatives = (res.alternatives || [])
      .map(alt => {
        const m = resolve(alt.taxonomyId, alt.categoryPath);
        return m ? { taxonomyId: m.id, categoryPath: m.path, confidenceScore: alt.confidenceScore } : null;
      })
      .filter((alt): alt is TaxonomyCandidateItem => !!alt && !seen.has(alt.taxonomyId) && !!seen.add(alt.taxonomyId));

    // Alternatif yoksa kısa listeden tamamla
    if (res.alternatives.length === 0 && candidates.length > 0) {
      res.alternatives = candidates
        .filter(c => !seen.has(c.id))
        .slice(0, 3)
        .map((c, i) => ({ taxonomyId: c.id, categoryPath: c.path, confidenceScore: 60 - i * 5 }));
    }

    return res;
  }

  /** Canlı Etsy taksonomisi henüz yüklenmediyse önce yükler (AI'ya gerçek aday listesi verebilmek için). */
  private ensureTaxonomyLoaded(): Observable<EtsyTaxonomyItemDto[]> {
    if (this.categoriesList.length > 0) return of(this.categoriesList);
    return this.etsyApi.getSellerTaxonomy().pipe(
      map(res => res?.results || []),
      tap(results => {
        if (results.length > 0 && this.categoriesList.length === 0) {
          this.categoriesList = results;
          this.extractDepartments();
          this.filterCategories();
        }
      }),
      catchError(() => of([] as EtsyTaxonomyItemDto[]))
    );
  }

  suggestAiCategory(autoFillAttributes = false): void {
    const title = this.title.trim();
    const desc = this.description.trim();
    const images = this.galleryImages.map(img => img.url).filter(u => !!u);

    if (!title && !desc && images.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterInputForCategory'));
      return;
    }

    this.isGeneratingCategory = true;
    let candidates: EtsyTaxonomyItemDto[] = [];
    this.ensureTaxonomyLoaded().pipe(
      switchMap(taxonomy => {
        // Canlı Etsy listesinden ürüne en alakalı gerçek kategoriler → AI yalnız bunlardan seçer
        candidates = buildTaxonomyShortlist(taxonomy, title, desc, this.TR_TO_EN_TAXONOMY_MAP, 80);
        return this.listingAiService.suggestCategoryMultimodal(title, desc, images, candidates);
      })
    ).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingCategory = false;
        const grounded = this.groundTaxonomyRecommendation(res, candidates);

        if (!grounded.taxonomyId) {
          this.categoryAiResult = grounded;
          this.categoryAlternatives = grounded.alternatives || [];
          this.showToast(this.transloco.translate('listings.fastCreator.messages.invalidCategoryReturned'));
          return;
        }

        this.selectedTaxonomyId = grounded.taxonomyId;
        this.selectedCategory = grounded.categoryPath;
        this.categoryAiResult = grounded;
        this.categoryAlternatives = grounded.alternatives || [];
        this.selectedCategoryCombo = `${grounded.taxonomyId}|${grounded.categoryPath}`;

        // İlgili bölümü otomatik seç
        const dept = grounded.categoryPath.split(' > ')[0]?.trim();
        if (dept && this.departmentsList.some(d => d.name === dept)) {
          this.selectedDepartment = dept;
        }

        this.filterCategories();
        this.loadTaxonomyProperties(grounded.taxonomyId, autoFillAttributes);
        this.showToast(grounded.message || this.transloco.translate('listings.fastCreator.messages.aiCategoryDetected', { id: grounded.taxonomyId, path: grounded.categoryPath }));
      },
      error: (err) => {
        this.isGeneratingCategory = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.aiCategoryError'));
      }
    });
  }

  onTaxonomyComboChange(val: string): void {
    if (!val) return;
    if (val.includes('|')) {
      const parts = val.split('|');
      const id = parseInt(parts[0], 10);
      const path = parts.slice(1).join('|');
      if (id > 0) {
        this.selectedTaxonomyId = id;
        this.loadTaxonomyProperties(id);
      }
      if (path) {
        this.selectedCategory = path;
        const dept = path.split(' > ')[0]?.trim();
        if (dept && !this.selectedDepartment) {
          this.selectedDepartment = dept;
        }
      }
    } else {
      this.selectedCategory = val;
    }
  }

  selectAlternativeCategory(alt: TaxonomyCandidateItem): void {
    this.selectedTaxonomyId = alt.taxonomyId;
    this.selectedCategory = alt.categoryPath;
    this.selectedCategoryCombo = `${alt.taxonomyId}|${alt.categoryPath}`;
    this.loadTaxonomyProperties(alt.taxonomyId);

    const dept = alt.categoryPath.split(' > ')[0]?.trim();
    if (dept && this.departmentsList.some(d => d.name === dept)) {
      this.selectedDepartment = dept;
    }

    this.filterCategories();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.categoryUpdated', { id: alt.taxonomyId, path: alt.categoryPath }));
  }

  suggestAiTags(): void {
    const input = this.title.trim() || this.sellerNotes.trim() || this.description.trim();
    if (!input) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterBasicInfoForAi'));
      return;
    }
    this.isGeneratingTags = true;
    this.resolveCompetitorIntelForAi$().pipe(switchMap(competitorIntel => this.listingAiService.suggestTags({
      input,
      category: this.selectedCategory,
      preliminaryNotes: this.buildEffectiveSellerNotes(this.description.trim()),
      materials: this.materials.trim(),
      description: this.description.trim(),
      competitorIntel
    }))).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingTags = false;
        this.tags = res.value;
        this.saveDraftToStorage();
        this.showToast(res.message);
      },
      error: (err) => {
        this.isGeneratingTags = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.aiTagsError'));
      }
    });
  }

  // --- AI AÇIKLAMA MOTORU (ÖN BİLGİ & BOYUT/RENK KORUMA) ---

  restoreOriginalNotes(): void {
    if (!this.originalNotesBackup) return;
    this.description = this.originalNotesBackup;
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.originalNotesRestored'));
  }

  applyDescriptionTemplate(): void {
    const currentDesc = this.description;
    if (!currentDesc.trim()) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.descriptionRequiredForFormatting'));
      return;
    }

    if (!this.originalNotesBackup) {
      this.originalNotesBackup = currentDesc;
      this.hasBackupNotes = true;
    }

    this.description = formatEtsyDescriptionForReadability(currentDesc);

    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.descTemplateApplied'));
  }

  suggestAiDescription(): void {
    const descText = this.description.trim();
    const titleText = this.title.trim();
    const notesText = this.sellerNotes.trim();
    const imageUrls = this.galleryImages.map(img => img.url).filter((u): u is string => !!u && u.trim().length > 0);

    if (!descText && !titleText && !notesText && imageUrls.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterInfoForDesc'));
      return;
    }

    // İlk kez üretiliyorsa ve açıklama kutusunda ham notlar varsa hem yedeğe hem Satıcı Notları alanına koru
    if (descText && !this.hasBackupNotes) {
      this.originalNotesBackup = descText;
      this.hasBackupNotes = true;
      if (!notesText) {
        this.sellerNotes = descText;
      }
    }

    const effectiveNotes = this.buildEffectiveSellerNotes(descText);
    const variationsSummary = this.getVariationsSummary();
    const shippingInfo = this.buildShippingAiContext();

    const context: AiDescriptionContext = {
      productTitle: titleText || notesText || descText,
      preliminaryNotes: effectiveNotes,
      materials: this.materials.trim(),
      category: this.selectedCategory,
      tags: this.tags,
      variationsSummary,
      images: imageUrls,
      shippingInfo
    };

    this.isGeneratingDesc = true;
    this.resolveCompetitorIntelForAi$().pipe(switchMap(competitorIntel => this.listingAiService.suggestDescription({ ...context, competitorIntel }))).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingDesc = false;
        this.description = res.value;
        if (res.geoBuyerPersonas && res.geoBuyerPersonas.length > 0) {
          this.aiGeoPersonas = res.geoBuyerPersonas;
        }
        if (res.marketingAngle) {
          this.aiMarketingAngle = res.marketingAngle;
        }
        this.applyAiQuestionsAndWarnings(res.sellerQuestions, res.riskWarnings);
        this.saveDraftToStorage();
        this.showToast(res.message);
      },
      error: (err) => {
        this.isGeneratingDesc = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.aiDescError'));
      }
    });
  }

  private buildEffectiveSellerNotes(currentDescText: string): string {
    const parts: string[] = [];
    const cleanSellerNotes = (this.sellerNotes || '').trim();
    if (cleanSellerNotes) {
      parts.push(cleanSellerNotes);
    } else if (this.originalNotesBackup.trim()) {
      parts.push(this.originalNotesBackup.trim());
    } else if (currentDescText) {
      parts.push(currentDescText);
    }
    return parts.join('\n');
  }

  private isMissingCustomerInfoWarning(warning: string): boolean {
    const lower = (warning || '').trim().toLowerCase();
    // i18n-allow-tr-start
    return lower.startsWith('eksik müşteri bilgisi:') || lower.startsWith('missing customer info:');
    // i18n-allow-tr-end
  }

  private applyAiQuestionsAndWarnings(questions?: string[], warnings?: string[]): void {
    const cleanQuestions = Array.isArray(questions)
      ? questions.map(q => String(q).trim()).filter(Boolean)
      : [];
    const cleanWarnings = Array.isArray(warnings)
      ? warnings.map(w => String(w).trim()).filter(Boolean)
      : [];
    const answeredQuestionNotes = this.getAnsweredAiQuestionNotes();
    const unansweredQuestions = cleanQuestions.filter(question =>
      !this.isExactPreviouslyAnsweredAiQuestion(question, answeredQuestionNotes)
    );

    this.aiQuestionItems = unansweredQuestions.map(question => ({ question, answer: '' }));
    this.descRiskWarnings = unansweredQuestions.length > 0
      ? cleanWarnings.filter(warning => !this.isMissingCustomerInfoWarning(warning))
      : cleanWarnings.filter(warning =>
          !this.isMissingCustomerInfoWarning(warning) ||
          !this.isExactPreviouslyAnsweredAiQuestion(warning, answeredQuestionNotes)
        );
  }

  private getAnsweredAiQuestionNotes(): Array<{ question: string; answer: string }> {
    const answered: Array<{ question: string; answer: string }> = [];
    for (const line of (this.sellerNotes || '').split(/\r?\n/)) {
      const match = line.match(/^\s*•\s*(.*?)\s*->\s*(.*?)\s*$/);
      const question = match?.[1]?.trim();
      const answer = match?.[2]?.trim();
      if (question && answer) answered.push({ question, answer });
    }
    return answered;
  }

  private isExactPreviouslyAnsweredAiQuestion(
    question: string,
    answeredQuestions: Array<{ question: string; answer: string }>
  ): boolean {
    const normalized = this.normalizeAiQuestion(question);
    return !!normalized && answeredQuestions.some(answered => normalized === this.normalizeAiQuestion(answered.question));
  }

  private normalizeAiQuestion(question: string): string {
    return question
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .replace(/\u0131/g, 'i')
      .toLowerCase()
      .replace(/^(?:missing customer info|eksik musteri bilgisi)\s*:\s*/, '')
      .replace(/[^a-z0-9]+/g, ' ')
      .trim();
  }

  hasAnyAnsweredAiQuestion(): boolean {
    return this.aiQuestionItems.some(item => item.answer && item.answer.trim().length > 0);
  }

  applyQuestionAnswersAndRegenerate(): void {
    const answeredQuestionNotes = this.getAnsweredAiQuestionNotes();
    const answeredLines = this.aiQuestionItems
      .filter(item => item.answer && item.answer.trim().length > 0)
      .filter(item => !this.isExactPreviouslyAnsweredAiQuestion(item.question, answeredQuestionNotes))
      .map(item => `• ${item.question} -> ${item.answer.trim()}`);

    if (answeredLines.length > 0) {
      const existing = (this.sellerNotes || '').trim();
      this.sellerNotes = existing
        ? `${existing}\n${answeredLines.join('\n')}`
        : answeredLines.join('\n');
    }

    this.saveDraftToStorage();
    this.suggestAiDescription();
  }

  private buildShippingAiContext(): AiShippingContext {
    if (this.listingType === 'digital') {
      return { isDigital: true };
    }

    const profile =
      this.shippingProfilesList.find(p => p.id === Number(this.selectedShippingProfileId))
      ?? this.shippingProfilesList[0];
    const readiness =
      this.readinessStatesList.find(r => r.id === Number(this.selectedReadinessStateId))
      ?? this.readinessStatesList[0];
    const returnPolicy =
      this.returnPoliciesList.find(rp => rp.returnPolicyId === Number(this.selectedReturnPolicyId))
      ?? this.returnPoliciesList[0];

    let minProcessingDays: number | null = null;
    let maxProcessingDays: number | null = null;
    let processingTimeUnit: string = readiness?.unit || 'business_days';

    if (readiness && ((readiness.minDays ?? 0) > 0 || (readiness.maxDays ?? 0) > 0)) {
      minProcessingDays = readiness.minDays ?? null;
      maxProcessingDays = readiness.maxDays ?? null;
    } else if (profile && ((profile.minDays ?? 0) > 0 || (profile.maxDays ?? 0) > 0)) {
      minProcessingDays = profile.minDays ?? null;
      maxProcessingDays = profile.maxDays ?? null;
    } else {
      const readinessMatch = readiness?.title?.match(/(\d+)\s*[-–]\s*(\d+)/);
      const displayMatch = profile?.processingDaysDisplay?.match(/(\d+)\s*[-–]\s*(\d+)/);
      // i18n-allow-tr-start
      const titleMatch = profile?.title?.match(/(\d+)\s*[-–]\s*(\d+)\s*(?:iş günü|gün|business\s*days?|days?|hafta|weeks?)/i);
      // i18n-allow-tr-end
      const matched = readinessMatch || displayMatch || titleMatch;
      if (matched) {
        minProcessingDays = Number(matched[1]);
        maxProcessingDays = Number(matched[2]);
        // i18n-allow-tr-start
        if (/hafta|week/i.test(matched[0]) || (readiness?.title && /hafta|week/i.test(readiness.title))) {
        // i18n-allow-tr-end
          processingTimeUnit = 'weeks';
        }
      }
    }

    let returnPolicySummary: string | undefined;
    if (returnPolicy) {
      const deadlineText = returnPolicy.returnDeadline && returnPolicy.returnDeadline > 0
        ? ` within ${returnPolicy.returnDeadline} days`
        : '';
      if (returnPolicy.acceptsReturns && returnPolicy.acceptsExchanges) {
        returnPolicySummary = `Returns and exchanges accepted${deadlineText}`;
      } else if (returnPolicy.acceptsReturns) {
        returnPolicySummary = `Returns accepted${deadlineText}`;
      } else if (returnPolicy.acceptsExchanges) {
        returnPolicySummary = `Exchanges accepted${deadlineText}`;
      } else {
        returnPolicySummary = 'Returns and exchanges are not accepted';
      }
    }

    return {
      isDigital: false,
      profileId: profile?.id ?? this.selectedShippingProfileId,
      profileTitle: profile?.title,
      minProcessingDays,
      maxProcessingDays,
      processingDaysDisplay: profile?.processingDaysDisplay,
      readinessState: readiness?.state,
      readinessTitle: readiness?.title,
      minDeliveryDays: profile?.minDeliveryDays ?? null,
      maxDeliveryDays: profile?.maxDeliveryDays ?? null,
      processingTimeUnit,
      hasFreeShipping: profile?.hasFreeShipping ?? false,
      originCountryIso: profile?.originCountryIso,
      mailClass: profile?.mailClass,
      destinationsSummary: profile?.destinationsSummary,
      returnPolicySummary
    };
  }

  private getVariationsSummary(): string {
    if (!this.enableVariations) return '';
    const parts: string[] = [];
    if (this.varType1 && this.varValues1) {
      parts.push(`${this.varType1}: ${this.varValues1}`);
    }
    if (this.enableVar2 && this.varType2 && this.varValues2) {
      parts.push(`${this.varType2}: ${this.varValues2}`);
    }
    return parts.join(' | ');
  }

  // --- Canlı Rakip Verisiyle AI Besleme ---
  get competitorSuggestedQueries(): string[] {
    const notesOrDesc = this.sellerNotes || this.description;
    const key = `${this.title}\u0000${notesOrDesc}\u0000${this.selectedCategory}`;
    if (key !== this._cachedSuggestedQueriesKey) {
      this._cachedSuggestedQueriesKey = key;
      this._cachedSuggestedQueries = this.competitorIntelSvc.suggestEnglishQueryCandidates(
        this.title,
        notesOrDesc,
        this.selectedCategory
      );
    }
    return this._cachedSuggestedQueries;
  }

  private resolveCompetitorIntelForAi$(): Observable<DistilledCompetitorPromptContext | null> {
    if (!this.useCompetitorAiGrounding) return of(null);

    const query = this.competitorIntelSvc.buildEnglishMarketQuery(
      this.title,
      this.sellerNotes || this.description,
      this.selectedCategory,
      this.competitorSearchManuallyEdited ? this.competitorSearchKeyword : undefined
    );

    const hasRows = !!this.competitorSnapshot?.rows?.some(r => !r.excluded && r.tags.length > 0);
    const isStale = this.competitorIntelSvc.isSnapshotStaleForQuery(this.competitorSnapshot, query);
    if (hasRows && !isStale) {
      return of(this.competitorIntelSvc.distillForPrompt(this.competitorSnapshot));
    }

    if (!query && !this.pricingAgentResult?.marketBenchmark) return of(null);

    const existingRows = isStale ? [] : (this.competitorSnapshot?.rows || []);
    this.isLoadingCompetitorIntel = true;
    return this.competitorIntelSvc.fetchAndFuseCompetitors$(
      query,
      this.pricingAgentResult?.marketBenchmark,
      existingRows,
      {
        limit: this.competitorScanLimit,
        sortBy: this.competitorScanSortBy,
        excludeDigital: this.listingType === 'physical' && this.competitorExcludeDigital
      }
    ).pipe(
      tap(snap => {
        this.competitorSnapshot = snap;
        if (query && !this.competitorSearchManuallyEdited) {
          this.competitorSearchKeyword = query;
        }
        this.isLoadingCompetitorIntel = false;
        if (!snap.rows.some(r => !r.excluded)) {
          this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorNotFoundFallback'));
        }
      }),
      map(snap => this.competitorIntelSvc.distillForPrompt(snap)),
      catchError(() => {
        this.isLoadingCompetitorIntel = false;
        this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorErrorFallback'));
        return of(null);
      })
    );
  }

  onCompetitorAiDrawerToggle(open: boolean): void {
    this.isCompetitorAiDrawerOpen = open;
    if (open) {
      this.closeShippingDrawer();
      const inferred = this.competitorIntelSvc.buildEnglishMarketQuery(
        this.title,
        this.sellerNotes || this.description,
        this.selectedCategory,
        this.competitorSearchManuallyEdited ? this.competitorSearchKeyword : undefined
      );
      const isStale =
        !this.competitorSearchManuallyEdited &&
        !!inferred &&
        this.competitorIntelSvc.isSnapshotStaleForQuery(this.competitorSnapshot, inferred);
      if ((!this.competitorSnapshot?.rows?.length || isStale) && !this.isLoadingCompetitorIntel && inferred) {
        this.competitorSearchKeyword = inferred;
        this.scanLiveCompetitorsForAi(inferred, false);
      } else if (!this.competitorSearchKeyword.trim() && inferred) {
        this.competitorSearchKeyword = inferred;
      }
    }
  }

  scanLiveCompetitorsForAi(keyword?: string, forceRefresh = true): void {
    const query = (keyword || '').trim() || this.competitorIntelSvc.buildEnglishMarketQuery(
      this.title,
      this.sellerNotes || this.description,
      this.selectedCategory,
      this.competitorSearchManuallyEdited ? this.competitorSearchKeyword : undefined
    );
    if (!query) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorEnterQuery'));
      return;
    }
    this.competitorSearchKeyword = query;
    const isStale = this.competitorIntelSvc.isSnapshotStaleForQuery(this.competitorSnapshot, query);
    const existingRows = isStale ? [] : (this.competitorSnapshot?.rows || []);
    this.isLoadingCompetitorIntel = true;
    this.competitorIntelSvc.fetchAndFuseCompetitors$(
      query,
      this.pricingAgentResult?.marketBenchmark,
      existingRows,
      {
        limit: this.competitorScanLimit,
        sortBy: this.competitorScanSortBy,
        excludeDigital: this.listingType === 'physical' && this.competitorExcludeDigital,
        forceRefresh
      }
    ).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: snap => {
        this.isLoadingCompetitorIntel = false;
        this.competitorSnapshot = snap;
        if (snap.rows.length > 0 && query) {
          this.recentCompetitorQueries = this.competitorIntelSvc.saveRecentSearch(query);
        }
        this.showToast(snap.rows.length > 0
          ? this.transloco.translate('listings.fastCreator.messages.competitorLoaded', { count: snap.rows.length })
          : this.transloco.translate('listings.fastCreator.messages.competitorNoResults'));
      },
      error: () => {
        this.isLoadingCompetitorIntel = false;
        this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorErrorFallback'));
      }
    });
  }

  onCompetitorSearchKeywordChange(kw: string): void {
    this.competitorSearchKeyword = kw;
    this.competitorSearchManuallyEdited = kw.trim().length > 0;
  }

  onCompetitorScanOptionsChange(opts: { limit: number; sortBy: string; excludeDigital: boolean }): void {
    this.competitorScanLimit = opts.limit;
    this.competitorScanSortBy = opts.sortBy;
    this.competitorExcludeDigital = !!opts.excludeDigital;
    if (this.competitorSnapshot && this.competitorSearchKeyword.trim()) {
      this.scanLiveCompetitorsForAi(this.competitorSearchKeyword, false);
    }
  }

  onTogglePinCompetitor(listingId: number): void {
    this.updateCompetitorRow(listingId, r => {
      const nextPinned = !r.pinned;
      return {
        ...r,
        pinned: nextPinned,
        excluded: nextPinned ? false : r.excluded,
        excludeReason: nextPinned ? undefined : r.excludeReason
      };
    });
  }

  onToggleExcludeCompetitor(listingId: number): void {
    this.updateCompetitorRow(listingId, r => {
      const nextExcluded = !r.excluded;
      return {
        ...r,
        excluded: nextExcluded,
        pinned: nextExcluded ? false : r.pinned,
        excludeReason: nextExcluded ? 'manual' : undefined
      };
    });
  }

  private updateCompetitorRow(listingId: number, fn: (r: CompetitorMarketSnapshot['rows'][number]) => CompetitorMarketSnapshot['rows'][number]): void {
    if (!this.competitorSnapshot) return;
    const nextSnapshot: CompetitorMarketSnapshot = {
      ...this.competitorSnapshot,
      rows: this.competitorSnapshot.rows.map(r => r.listingId === listingId ? fn(r) : r)
    };
    this.competitorSnapshot = this.competitorIntelSvc.recalculateSnapshot(nextSnapshot);
  }

  onAddCompetitorTag(tag: string): void {
    const clean = (tag || '').trim().toLowerCase();
    if (!clean || clean.length > 20) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagInvalid'));
      return;
    }
    if (this.tags.some(t => t.toLowerCase() === clean)) return;
    if (this.tags.length >= 13) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagLimit'));
      return;
    }
    this.tags = [...this.tags, clean];
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagAdded', { tag: clean }));
  }

  onBulkFillCompetitorTags(tagsToAdd: string[]): void {
    if (!Array.isArray(tagsToAdd) || tagsToAdd.length === 0) return;
    if (this.tags.length >= 13) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagLimit'));
      return;
    }

    const seen = new Set(this.tags.map(t => (t || '').trim().toLowerCase()).filter(Boolean));
    const added: string[] = [];
    for (const raw of tagsToAdd) {
      if (this.tags.length + added.length >= 13) break;
      const clean = (raw || '').trim().toLowerCase();
      if (!clean || clean.length > 20 || seen.has(clean)) continue;
      seen.add(clean);
      added.push(clean);
    }

    if (added.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagLimit'));
      return;
    }

    this.tags = [...this.tags, ...added];
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.competitorTagsBulkAdded', { count: added.length }));
  }

  onGenerateWithCompetitors(): void {
    this.isCompetitorAiDrawerOpen = false;
    this.generateWithAi();
  }

  onClearRecentCompetitorQueries(): void {
    this.competitorIntelSvc.clearRecentSearches();
    this.recentCompetitorQueries = [];
  }

  generateWithAi(): void {
    const titleInput = this.title.trim();
    const descInput = this.description.trim();
    const notesInput = this.sellerNotes.trim();
    const imageUrls = this.galleryImages.map(img => img.url).filter((u): u is string => !!u && u.trim().length > 0);
    const input = titleInput || notesInput || descInput;

    if (!input && imageUrls.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterTitleForFullAi'));
      return;
    }

    // Kullanıcının açıklamadaki ham notlarını koru ve Satıcı Notlarına aktar
    if (descInput && !this.hasBackupNotes) {
      this.originalNotesBackup = descInput;
      this.hasBackupNotes = true;
      if (!notesInput) {
        this.sellerNotes = descInput;
      }
    }

    const effectiveNotes = this.buildEffectiveSellerNotes(descInput);
    const variationsSummary = this.getVariationsSummary();
    const shippingInfo = this.buildShippingAiContext();

    this.isGeneratingAll = true;
    this.resolveCompetitorIntelForAi$().pipe(switchMap(competitorIntel => this.listingAiService.generateCompleteListing(input, this.materials, {
      preliminaryNotes: effectiveNotes,
      variationsSummary,
      category: this.selectedCategory,
      images: imageUrls,
      shippingInfo,
      competitorIntel
    }))).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingAll = false;
        this.title = res.title;
        this.aiTitleSuggestions = res.titleSuggestions || [];
        this.selectedCategory = res.category;
        this.tags = res.tags;
        this.description = res.description;
        this.aiGeoPersonas = res.geoBuyerPersonas || [];
        this.aiMarketingAngle = res.marketingAngle || '';
        this.applyAiQuestionsAndWarnings(res.sellerQuestions, res.riskWarnings);
        if (res.materials) this.materials = res.materials;
        this.saveDraftToStorage();

        // Üretilen başlık ve açıklamayla resmi Etsy taksonomi eşleştirmesini + Attributes/Personalization'ı tetikle
        this.suggestAiCategory(true);
        if (this.galleryImages.length > 0) {
          this.generateAiAltTexts();
        }

        this.showToast(res.summaryMessage);
      },
      error: (err) => {
        this.isGeneratingAll = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.fullAiError'));
      }
    });
  }

  // --- YAYIN ÖNCESİ CANLI DÖNÜŞÜM SKORU & DERİN AI DENETİMİ ---
  get prePublishScore(): PrePublishConversionScore {
    const answeredQuestionNotes = this.getAnsweredAiQuestionNotes();
    const unansweredQuestionsCount = this.aiQuestionItems.filter(q =>
      (!q.answer || !q.answer.trim()) && !this.isExactPreviouslyAnsweredAiQuestion(q.question, answeredQuestionNotes)
    ).length;
    const trademarkRiskWarningsCount = this.descRiskWarnings.filter(w => !this.isMissingCustomerInfoWarning(w)).length;
    return calculatePrePublishConversionScore(
      {
        listingType: this.listingType,
        title: this.title,
        tags: this.tags,
        description: this.description,
        sellerNotes: this.sellerNotes,
        materials: this.materials,
        selectedTaxonomyId: this.selectedTaxonomyId,
        selectedCategory: this.selectedCategory,
        priceUsd: this.effectivePrice > 0 ? this.effectivePrice : this.priceUsd,
        quantity: this.effectiveQuantity > 0 ? this.effectiveQuantity : this.quantity,
        selectedShippingProfileId: this.selectedShippingProfileId,
        selectedReadinessStateId: this.selectedReadinessStateId,
        selectedReturnPolicyId: this.selectedReturnPolicyId,
        galleryImagesCount: this.galleryImages.length,
        hasCoverImage: this.galleryImages.some(g => g.isCover) || this.galleryImages.length > 0,
        unansweredQuestionsCount,
        trademarkRiskWarningsCount,
        geoBuyerPersonasCount: this.aiGeoPersonas.length,
        hasListingVideo: !!this.stagedVideo
      },
      (key, params) => this.transloco.translate(key, params)
    );
  }

  scrollToScorecard(): void {
    const el = document.getElementById('prePublishScorecard');
    if (el) {
      el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  }

  runDeepConversionAudit(): void {
    const score = this.prePublishScore;
    const imageUrls = this.galleryImages.map(img => img.url).filter((u): u is string => !!u && u.trim().length > 0);
    if (!this.title.trim() && !this.description.trim() && !this.sellerNotes.trim() && imageUrls.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.deepAuditNeedInput'));
      return;
    }

    this.isAuditingConversion = true;
    this.listingAiService.auditPrePublishConversion({
      title: this.title.trim(),
      tags: this.tags,
      description: this.description.trim(),
      sellerNotes: this.sellerNotes.trim(),
      materials: this.materials.trim(),
      category: this.selectedCategory,
      priceUsd: this.effectivePrice > 0 ? this.effectivePrice : this.priceUsd,
      listingType: this.listingType,
      images: imageUrls,
      deterministicScore: score.totalScore,
      topGaps: score.topGaps
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isAuditingConversion = false;
        this.deepConversionAudit = res;
        this.showToast(res.message);
      },
      error: (err) => {
        this.isAuditingConversion = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.deepAuditError'));
      }
    });
  }

  autoImproveWeakFieldsWithAi(): void {
    const score = this.prePublishScore;
    const { needsTitle, needsTags, needsDescription } = score.lowScoringTargets;

    if (!needsTitle && !needsTags && !needsDescription) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.autoFixAlreadyStrong'));
      return;
    }

    if (needsTitle && needsTags && needsDescription) {
      this.generateWithAi();
      return;
    }

    const improvedParts: string[] = [];
    if (needsTitle) {
      this.suggestAiTitle();
      improvedParts.push(this.transloco.translate('listings.fastCreator.messages.autoFixPartTitle'));
    }
    if (needsTags) {
      this.suggestAiTags();
      improvedParts.push(this.transloco.translate('listings.fastCreator.messages.autoFixPartTags'));
    }
    if (needsDescription) {
      this.suggestAiDescription();
      improvedParts.push(this.transloco.translate('listings.fastCreator.messages.autoFixPartDesc'));
    }

    this.showToast(this.transloco.translate('listings.fastCreator.messages.autoFixImproving', { parts: improvedParts.join(', ') }));
  }

  // --- ETSY ATTRIBUTES, PERSONALIZATION & GÖRSEL ALT-TEXT SEO ---
  loadTaxonomyProperties(taxonomyId: number, autoRunAi = false): void {
    if (!taxonomyId || taxonomyId <= 0) {
      this.taxonomyPropertiesList = [];
      this.selectedAttributeValues = {};
      return;
    }

    this.isLoadingTaxonomyProperties = true;
    this.etsyApi.getTaxonomyProperties(taxonomyId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (props) => {
        this.isLoadingTaxonomyProperties = false;
        this.taxonomyPropertiesList = Array.isArray(props) ? props : [];
        // Keep only attribute selections still valid for this taxonomy
        const validPropIds = new Set(this.taxonomyPropertiesList.map(p => p.propertyId));
        const nextSelections: Record<number, number | null> = {};
        for (const [k, v] of Object.entries(this.selectedAttributeValues)) {
          const id = Number(k);
          if (validPropIds.has(id)) nextSelections[id] = v;
        }
        this.selectedAttributeValues = nextSelections;

        if (autoRunAi && this.taxonomyPropertiesList.length > 0) {
          this.suggestAiAttributesAndPersonalization();
        }
      },
      error: () => {
        this.isLoadingTaxonomyProperties = false;
        this.taxonomyPropertiesList = [];
      }
    });
  }

  suggestAiAttributesAndPersonalization(): void {
    const titleInput = this.title.trim() || this.sellerNotes.trim() || this.description.trim();
    const imageUrls = this.galleryImages.map(img => img.url).filter((u): u is string => !!u && u.trim().length > 0);
    if (!titleInput && imageUrls.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.attributesNeedInput'));
      return;
    }

    this.isGeneratingAttributes = true;
    this.listingAiService.suggestAttributesAndPersonalization({
      title: titleInput,
      description: this.description.trim(),
      sellerNotes: this.buildEffectiveSellerNotes(this.description.trim()),
      materials: this.materials.trim(),
      category: this.selectedCategory,
      images: imageUrls,
      properties: this.taxonomyPropertiesList
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingAttributes = false;
        const updated: Record<number, number | null> = { ...this.selectedAttributeValues };
        for (const attr of res.attributes) {
          if (attr.valueIds && attr.valueIds.length > 0) {
            updated[attr.propertyId] = attr.valueIds[0];
          }
        }
        this.selectedAttributeValues = updated;
        this.aiSuggestedPersonalizationQuestions = res.personalizationQuestions;
        this.isPersonalizable = this.personalizationQuestions.length > 0;
        this.personalizationIsRequired = false;
        this.personalizationCharCountMax = 256;
        this.personalizationInstructions = '';
        this.aiAttributesReasoning = res.reasoning || '';
        this.saveDraftToStorage();
        this.showToast(res.message);
      },
      error: (err) => {
        this.isGeneratingAttributes = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.attributesError'));
      }
    });
  }

  acceptAiPersonalizationSuggestion(index: number): void {
    const suggestion = this.aiSuggestedPersonalizationQuestions[index];
    if (!suggestion) return;
    if (this.personalizationQuestions.length >= 5) {
      this.showToast(this.transloco.translate('listings.fastCreator.personalization.maxQuestions'));
      return;
    }

    this.personalizationQuestions = [...this.personalizationQuestions, {
      questionText: suggestion.questionText,
      questionType: suggestion.questionType,
      required: suggestion.required,
      instructions: suggestion.instructions,
      maxAllowedCharacters: suggestion.maxAllowedCharacters,
      options: suggestion.questionType === 'dropdown' ? [...suggestion.options] : [],
      addOnPrice: suggestion.questionType === 'text_input' && !suggestion.required ? suggestion.addOnPrice : null
    }];
    this.aiSuggestedPersonalizationQuestions = this.aiSuggestedPersonalizationQuestions.filter((_, itemIndex) => itemIndex !== index);
    this.isPersonalizable = true;
    this.saveDraftToStorage();
  }

  dismissAiPersonalizationSuggestion(index: number): void {
    this.aiSuggestedPersonalizationQuestions = this.aiSuggestedPersonalizationQuestions.filter((_, itemIndex) => itemIndex !== index);
    this.saveDraftToStorage();
  }

  addManualPersonalizationQuestion(): void {
    if (this.personalizationQuestions.length >= 5) {
      this.showToast(this.transloco.translate('listings.fastCreator.personalization.maxQuestions'));
      return;
    }

    this.personalizationQuestions = [...this.personalizationQuestions, {
      questionText: '',
      questionType: 'text_input',
      required: false,
      instructions: null,
      maxAllowedCharacters: 256,
      options: [],
      addOnPrice: null
    }];
    this.isPersonalizable = true;
    this.saveDraftToStorage();
  }

  removePersonalizationQuestion(index: number): void {
    this.personalizationQuestions = this.personalizationQuestions.filter((_, itemIndex) => itemIndex !== index);
    this.isPersonalizable = this.personalizationQuestions.length > 0;
    this.saveDraftToStorage();
  }

  onPersonalizationQuestionTypeChanged(question: CreateListingPersonalizationQuestionPayload): void {
    if (question.questionType === 'dropdown') {
      question.instructions = null;
      question.maxAllowedCharacters = null;
      question.options = question.options?.length ? question.options : ['', ''];
      question.addOnPrice = null;
    } else {
      question.options = [];
      question.maxAllowedCharacters = question.maxAllowedCharacters || 256;
      question.instructions = question.instructions || null;
    }
    this.saveDraftToStorage();
  }

  onPersonalizationRequiredChanged(question: CreateListingPersonalizationQuestionPayload): void {
    if (question.required) question.addOnPrice = null;
    this.saveDraftToStorage();
  }

  updatePersonalizationOptions(question: CreateListingPersonalizationQuestionPayload, rawOptions: string): void {
    question.options = rawOptions.split(/\r?\n/).map(option => option.trim()).filter(Boolean);
    this.saveDraftToStorage();
  }

  getPersonalizationValidationError(): string | null {
    if (this.personalizationQuestions.length > 5) return this.transloco.translate('listings.fastCreator.personalization.maxQuestions');
    for (const [index, question] of this.personalizationQuestions.entries()) {
      if (!question.questionText.trim() || question.questionText.trim().length > 45) {
        return this.transloco.translate('listings.fastCreator.personalization.questionTextInvalid');
      }
      if (question.questionType === 'text_input') {
        if (!Number.isInteger(question.maxAllowedCharacters) || (question.maxAllowedCharacters ?? 0) < 1 || (question.maxAllowedCharacters ?? 0) > 1024) {
          return this.transloco.translate('listings.fastCreator.personalization.maxCharactersInvalid');
        }
        if ((question.instructions?.length || 0) > 120) return this.transloco.translate('listings.fastCreator.personalization.instructionsTooLong');
        if (question.addOnPrice != null) {
          const priceInCents = question.addOnPrice * 100;
          if (question.required || question.addOnPrice < 0.2 || question.addOnPrice > 500 || Math.abs(priceInCents - Math.round(priceInCents)) > 1e-8) {
            return this.transloco.translate('listings.fastCreator.personalization.addOnPriceInvalid');
          }
        }
      } else {
        // Etsy: dropdown talimat alamaz, en az 2 benzersiz seçenek ister ve her seçenek en fazla 20 karakter olabilir.
        const number = index + 1;
        const labels = (question.options || []).map(option => option.trim()).filter(Boolean);
        if (question.instructions != null) {
          return this.transloco.translate('listings.fastCreator.personalization.dropdownOptionsInvalid', { number });
        }
        if (labels.length < 2) {
          return this.transloco.translate('listings.fastCreator.personalization.dropdownMinOptions', { number });
        }
        if (labels.some(label => label.length > 20)) {
          return this.transloco.translate('listings.fastCreator.personalization.dropdownOptionTooLong', { number });
        }
        if (new Set(labels.map(label => label.toLowerCase())).size !== labels.length) {
          return this.transloco.translate('listings.fastCreator.personalization.dropdownOptionsDuplicate', { number });
        }
      }
    }
    return null;
  }

  generateAiAltTexts(): void {
    if (this.galleryImages.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.altTextNeedImage'));
      return;
    }

    this.isGeneratingAltTexts = true;
    this.listingAiService.generateGalleryAltTexts({
      title: this.title.trim() || this.sellerNotes.trim(),
      description: this.description.trim(),
      sellerNotes: this.buildEffectiveSellerNotes(this.description.trim()),
      materials: this.materials.trim(),
      tags: this.tags,
      category: this.selectedCategory,
      images: this.galleryImages.map((img, i) => ({
        id: img.id,
        url: img.url,
        name: img.name,
        isCover: i === 0 || img.isCover
      }))
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: res => {
        this.isGeneratingAltTexts = false;
        this.galleryImages = this.galleryImages.map((img, idx) => ({
          ...img,
          altText: res.altTexts[idx] || img.altText || ''
        }));
        this.saveDraftToStorage();
        this.showToast(res.message);
      },
      error: (err) => {
        this.isGeneratingAltTexts = false;
        this.showToast(err?.message || this.transloco.translate('listings.fastCreator.messages.altTextError'));
      }
    });
  }

  private buildAttributesPayload(): CreateListingAttributePayload[] {
    const result: CreateListingAttributePayload[] = [];
    for (const prop of this.taxonomyPropertiesList) {
      const selectedId = Number(this.selectedAttributeValues[prop.propertyId]);
      if (!selectedId || selectedId <= 0) continue;
      const opt = prop.possibleValues.find(v => v.valueId === selectedId);
      if (!opt) continue;
      result.push({
        propertyId: prop.propertyId,
        valueIds: [opt.valueId],
        values: [opt.name],
        scaleId: opt.scaleId ?? null
      });
    }
    return result;
  }

  // --- GALLERY IMAGE OPERATIONS (0/10) ---
  onImgError(event: any): void {
    const label = this.transloco.translate('listings.fastCreator.messages.imagePlaceholderText') || '🎨 Product Image';
    const safeLabel = label.replace(/[<>&]/g, '');
    event.target.src = `data:image/svg+xml;utf8,<svg xmlns="http://www.w3.org/2000/svg" width="400" height="400" viewBox="0 0 400 400"><rect width="400" height="400" fill="%231e293b"/><text x="50%" y="50%" fill="%2394a3b8" font-family="sans-serif" font-size="20" text-anchor="middle" dominant-baseline="middle">${encodeURIComponent(safeLabel)}</text></svg>`;
  }

  onFilesSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (!input.files || input.files.length === 0) return;

    const files = Array.from(input.files);
    for (const file of files) {
      if (this.galleryImages.length >= 10) {
        alert(this.transloco.translate('listings.fastCreator.messages.maxImagesAlert'));
        break;
      }
      const reader = new FileReader();
      reader.onload = (e: ProgressEvent<FileReader>) => {
        if (e.target?.result && this.galleryImages.length < 10) {
          const isFirst = this.galleryImages.length === 0;
          this.galleryImages.push({
            id: 'local_' + Date.now() + '_' + Math.random().toString(36).substr(2, 4),
            url: e.target.result as string,
            isCover: isFirst,
            name: file.name
          });
          this.updateCoverStatus();
        }
      };
      reader.readAsDataURL(file);
    }
    input.value = '';
  }

  removeImage(index: number): void {
    this.galleryImages.splice(index, 1);
    this.updateCoverStatus();
  }

  moveImageLeft(index: number): void {
    if (index <= 0) return;
    const temp = this.galleryImages[index];
    this.galleryImages[index] = this.galleryImages[index - 1];
    this.galleryImages[index - 1] = temp;
    this.updateCoverStatus();
  }

  moveImageRight(index: number): void {
    if (index >= this.galleryImages.length - 1) return;
    const temp = this.galleryImages[index];
    this.galleryImages[index] = this.galleryImages[index + 1];
    this.galleryImages[index + 1] = temp;
    this.updateCoverStatus();
  }

  setAsCover(index: number): void {
    if (index <= 0 || index >= this.galleryImages.length) return;
    const target = this.galleryImages.splice(index, 1)[0];
    this.galleryImages.unshift(target);
    this.updateCoverStatus();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.coverUpdated'));
  }

  updateCoverStatus(): void {
    this.galleryImages.forEach((img, idx) => {
      img.isCover = (idx === 0);
    });
  }

  openStudioGalleryPicker(): void {
    this.isStudioPickerOpen = true;
  }

  closeStudioGalleryPicker(): void {
    this.isStudioPickerOpen = false;
  }

  pickFromStudio(url: string): void {
    if (this.galleryImages.length >= 10) {
      alert(this.transloco.translate('listings.fastCreator.messages.maxImagesStudioAlert'));
      return;
    }
    this.galleryImages.push({
      id: 'studio_' + Date.now(),
      url: url,
      isCover: this.galleryImages.length === 0,
      name: this.transloco.translate('listings.fastCreator.messages.studioImageName')
    });
    this.updateCoverStatus();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.studioImageAdded'));
  }

  // --- AI IMAGE STUDIO ACTIONS ---
  applyPromptPreset(presetName: string, styleKeyword: string): void {
    const prod = this.title ? this.title.slice(0, 50).trim() : 'Etsy handcrafted product';
    this.aiPrompt = `Professional commercial product photography of ${prod}, ${styleKeyword}, high detail, studio lighting, 8k render, etsy showcase`;
  }

  fillPromptFromTitle(): void {
    if (!this.title.trim()) {
      alert(this.transloco.translate('listings.fastCreator.messages.enterTitleFirstAlert'));
      return;
    }
    this.aiPrompt = `Professional commercial product photography of ${this.title.trim()}, isolated on clean studio lighting, high detail, 8k render, etsy showcase`;
  }

  generateAiImage(): void {
    if (!this.aiPrompt.trim()) {
      this.fillPromptFromTitle();
    }
    this.isGeneratingAiImage = false;
    this.showToast(this.transloco.translate('listings.fastCreator.messages.aiImageNotConnected'));
  }

  addGeneratedToGallery(): void {
    if (!this.lastGeneratedImage) return;
    if (this.galleryImages.length >= 10) {
      alert(this.transloco.translate('listings.fastCreator.messages.maxImagesAlert'));
      return;
    }
    this.galleryImages.push({
      id: 'ai_gen_' + Date.now(),
      url: this.lastGeneratedImage,
      isCover: this.galleryImages.length === 0,
      name: this.transloco.translate('listings.fastCreator.messages.aiStudioImageName')
    });
    this.updateCoverStatus();
    this.lastGeneratedImage = null;
    this.showToast(this.transloco.translate('listings.fastCreator.messages.generatedImageAdded'));
  }

  // --- VARIATIONS & PRICING LOCK LOGIC ---
  get hasActiveVariations(): boolean {
    return this.enableVariations && Array.isArray(this.variationRows) && this.variationRows.length > 0;
  }

  get hasPricingVariations(): boolean {
    return this.enableVariations && (
      this.variationRows.length > 0 ||
      this.varOptions1.length > 0 ||
      (this.enableVar2 && this.varOptions2.length > 0)
    );
  }

  get varOptions1(): string[] {
    return this.parseVariationOptionGroup(this.varValues1).map(o => o.cleanValue);
  }

  get varOptions2(): string[] {
    return this.parseVariationOptionGroup(this.varValues2).map(o => o.cleanValue);
  }

  get isVariationPricingActive(): boolean {
    return this.hasActiveVariations && this.customVariationPricing;
  }

  get minVariationPrice(): number {
    if (!this.variationRows || this.variationRows.length === 0) return Number(this.priceUsd) || 0;
    const active = this.variationRows.filter(r => r.active !== false && Number(r.price) > 0);
    if (active.length > 0) return Math.min(...active.map(r => Number(r.price)));
    const anyPositive = this.variationRows.filter(r => Number(r.price) > 0);
    return anyPositive.length > 0 ? Math.min(...anyPositive.map(r => Number(r.price))) : (Number(this.priceUsd) || 0);
  }

  get maxVariationPrice(): number {
    if (!this.variationRows || this.variationRows.length === 0) return Number(this.priceUsd) || 0;
    const active = this.variationRows.filter(r => r.active !== false && Number(r.price) > 0);
    if (active.length > 0) return Math.max(...active.map(r => Number(r.price)));
    const anyPositive = this.variationRows.filter(r => Number(r.price) > 0);
    return anyPositive.length > 0 ? Math.max(...anyPositive.map(r => Number(r.price))) : (Number(this.priceUsd) || 0);
  }

  get effectivePrice(): number {
    return this.isVariationPricingActive ? this.minVariationPrice : (Number(this.priceUsd) || 0);
  }

  get effectiveQuantity(): number {
    return this.isVariationPricingActive ? this.totalVariationStock : (Number(this.quantity) || 0);
  }

  get totalVariationStock(): number {
    if (!this.variationRows || this.variationRows.length === 0) return Number(this.quantity) || 0;
    return this.variationRows
      .filter(r => r.active !== false)
      .reduce((sum, r) => sum + (Number(r.quantity) || 0), 0);
  }

  onVariationRowChange(): void {
    if (this.variationRows && this.variationRows.length > 0) {
      for (const row of this.variationRows) {
        if (row.agentShippingUsd !== undefined || row.agentNetMarginPct !== undefined) {
          const breakdown = calculateEtsyNetProfit({
            salePriceUsd: Number(row.price) || 0,
            shippingCostUsd: row.agentShippingUsd ?? (this.estimatedShippingCostUsd ?? 0),
            usdTryRate: this.usdTryRate,
            includeOffsiteAds: this.includeOffsiteAdsFee
          });
          const net = breakdown.netRemainingUsd - (this.agentProductionCostUsd || 0);
          row.agentNetProfitUsd = Math.round(net * 100) / 100;
          row.agentNetMarginPct = row.price > 0 ? Math.round((net / row.price) * 1000) / 10 : 0;
        }
      }
    }

    if (this.isVariationPricingActive) {
      const minP = this.minVariationPrice;
      if (minP > 0) {
        this.priceUsd = minP;
        this.updatePriceTry();
      }
      const totalQ = this.totalVariationStock;
      if (totalQ > 0) {
        this.quantity = totalQ;
      }
    }
    this.saveDraftToStorage();
  }

  onVariationPricingToggle(): void {
    if (this.isVariationPricingActive) {
      this.onVariationRowChange();
    } else if (this.enableVariations && this.variationRows.length > 0) {
      const base = Number(this.priceUsd) || 0;
      if (base > 0) {
        this.variationRows.forEach(r => {
          r.price = base;
        });
      }
      this.saveDraftToStorage();
    }
  }

  onVariationsToggled(): void {
    if (this.enableVariations) {
      this.customVariationPricing = true;
    } else {
      this.selectedProfitVariationKey = '__base__';
      if (this.variationAiAnalysis && !this.variationAiAnalysis.warning) {
        this.variationAiAnalysis = null;
      }
    }
    this.rebuildVariationGrid();
    if (this.isVariationPricingActive) {
      this.onVariationRowChange();
    }
    this.saveDraftToStorage();
  }

  setVarType(groupIndex: number, typeName: string): void {
    if (groupIndex === 1) {
      this.varType1 = typeName;
    } else {
      this.varType2 = typeName;
    }
    this.rebuildVariationGrid();
  }

  onVariationPaste(event: ClipboardEvent): void {
    const pasted = event.clipboardData?.getData('text') || '';
    if (pasted.trim()) {
      setTimeout(() => this.applyPastedVariations(pasted, true), 0);
    }
  }

  applyPastedVariations(rawInput?: string, silentOnMiss = false): void {
    const input = (rawInput ?? this.variationPasteInput).trim();
    const urlRef = extractEtsyListingRef(input);
    if (urlRef) {
      this.extensionListingUrlInput = urlRef.listingUrl;
      this.variationPasteInput = '';
      void this.fetchVariationsViaExtension(urlRef.listingUrl);
      return;
    }

    const parsed = parseEtsyVariationsFromClipboard(input, this.priceUsd || 0, this.usdTryRate);
    if (!parsed.hasVariations) {
      if (!silentOnMiss) {
        this.showToast(this.transloco.translate('listings.fastCreator.messages.noVariationDetected'));
      }
      return;
    }

    this.enableVariations = true;
    this.varType1 = parsed.varType1;
    this.varValues1 = parsed.varValues1;
    this.enableVar2 = parsed.enableVar2;
    this.varType2 = parsed.varType2;
    this.varValues2 = parsed.varValues2;
    this.variationRows = parsed.variationRows.map(r => ({ ...r }));
    this.excludedVariationKeys = [];
    this.variationAiAnalysis = null;
    this.customVariationPricing = true;
    this.selectedProfitVariationKey = '__base__';
    this.variationImportWarning = '';
    this.showVariationImportBox = false;
    this.variationPasteInput = '';

    this.onVariationRowChange();
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.pastedVariationsSuccess', {
      count: parsed.variationRows.length,
      format: parsed.sourceFormat.toUpperCase()
    }));
  }

  async fetchVariationsViaExtension(rawInput?: string): Promise<void> {
    const targetInput = (rawInput ?? this.extensionListingUrlInput ?? this.clonedSourceListingUrl).trim();
    const ref = extractEtsyListingRef(targetInput);
    if (!ref) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.invalidEtsyUrl'));
      return;
    }

    if (this.isFetchingVariationsViaExtension) return;
    this.isFetchingVariationsViaExtension = true;
    this.variationImportWarning = '';

    try {
      const bridgeReady = await this.extensionBridge.checkBridgeAvailable(600);
      if (!bridgeReady) {
        this.variationImportWarning = this.transloco.translate('listings.fastCreator.messages.extBridgeWarning');
        this.showToast(this.transloco.translate('listings.fastCreator.messages.extBridgeToast'));
        return;
      }

      const inv = await this.extensionBridge.fetchListingVariationsViaExtension(ref.listingId, ref.listingUrl);
      if (!inv || !inv.hasVariations) {
        this.variationImportWarning = this.transloco.translate('listings.fastCreator.messages.extNoVariationsWarning');
        this.showToast(this.transloco.translate('listings.fastCreator.messages.extNoVariationsToast'));
        return;
      }

      this.applyExtensionInventoryToForm(inv);
    } finally {
      this.isFetchingVariationsViaExtension = false;
    }
  }

  private applyExtensionInventoryToForm(inv: CompetitorListingInventoryDto): void {
    this.enableVariations = true;
    this.excludedVariationKeys = [];
    this.variationAiAnalysis = null;
    this.varType1 = inv.varType1 || this.varType1;
    this.varValues1 = inv.varValues1 || '';
    this.enableVar2 = Boolean(inv.enableVar2 && inv.varType2 && inv.varValues2);
    this.varType2 = this.enableVar2 ? (inv.varType2 || 'Renk / Color') : this.varType2;
    this.varValues2 = this.enableVar2 ? (inv.varValues2 || '') : '';

    if (inv.offerings && inv.offerings.length > 0) {
      this.variationRows = inv.offerings.map(o => ({
        key: o.key,
        price: Number(o.price) > 0 ? Number(o.price) : (this.priceUsd || 0),
        quantity: Number(o.quantity) > 0 ? Number(o.quantity) : 15,
        active: o.active !== false
      }));
      this.customVariationPricing = true;
    } else {
      this.customVariationPricing = true;
      this.rebuildVariationGrid();
    }

    this.selectedProfitVariationKey = '__base__';
    this.variationImportWarning = '';
    this.showVariationImportBox = false;
    this.onVariationRowChange();
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.extVariationsSuccess', { count: this.variationRows.length }));
  }

  private parseVariationOptionGroup(raw: string) {
    const parsed = (raw || '')
      .split(',')
      .map(s => s.trim())
      .filter(s => s.length > 0)
      .map(s => parseInlineVariationOptionPrice(s, this.usdTryRate))
      .filter(o => o.cleanValue.length > 0);

    const unique: typeof parsed = [];
    const seen = new Set<string>();
    for (const o of parsed) {
      const k = o.cleanValue.toLowerCase();
      if (!seen.has(k)) {
        seen.add(k);
        unique.push(o);
      }
    }
    return unique;
  }

  rebuildVariationGrid(): void {
    if (!this.enableVariations) {
      this.variationRows = [];
      this.selectedProfitVariationKey = '__base__';
      return;
    }

    const basePrice = Number(this.priceUsd) || 0;
    const opts1 = this.parseVariationOptionGroup(this.varValues1);
    const opts2 = this.enableVar2 ? this.parseVariationOptionGroup(this.varValues2) : [];

    if (opts1.length === 0 && opts2.length === 0) {
      this.variationRows = [];
      this.selectedProfitVariationKey = '__base__';
      return;
    }

    const hasAnyInlinePrice =
      opts1.some(o => o.priceUsd !== undefined || o.deltaUsd !== undefined) ||
      opts2.some(o => o.priceUsd !== undefined || o.deltaUsd !== undefined);
    if (hasAnyInlinePrice) {
      this.customVariationPricing = true;
    }

    const allCombinations: Array<{ key: string; inlinePrice?: number; active: boolean }> = [];
    if (opts1.length > 0 && this.enableVar2 && opts2.length > 0) {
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
    this.excludedVariationKeys = (this.excludedVariationKeys || [])
      .map(k => k.trim().toLowerCase())
      .filter((k, idx, arr) => k.length > 0 && validKeySet.has(k) && arr.indexOf(k) === idx);
    const excludedSet = new Set(this.excludedVariationKeys);

    const combinations = allCombinations.filter(c => !excludedSet.has(c.key.trim().toLowerCase()));
    const existing = new Map(this.variationRows.map(r => [r.key, r]));
    const defaultPerRowQty = Math.max(5, Math.floor((Number(this.quantity) || 15) / Math.max(1, combinations.length)));

    this.variationRows = combinations.map(combo => {
      const prev = existing.get(combo.key);
      if (prev) {
        let nextPrice = Number(prev.price) || 0;
        if (combo.inlinePrice !== undefined) {
          nextPrice = combo.inlinePrice;
        } else if ((!this.customVariationPricing || nextPrice <= 0) && basePrice > 0) {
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

    if (
      this.selectedProfitVariationKey !== '__base__' &&
      !this.variationRows.some(r => r.key === this.selectedProfitVariationKey)
    ) {
      this.selectedProfitVariationKey = '__base__';
    }

    if (this.isVariationPricingActive) {
      this.onVariationRowChange();
    }
  }

  dismissVariationAiAnalysis(): void {
    this.variationAiAnalysis = null;
  }

  toggleSharedVariationsEditor(): void {
    this.useSharedVariationsEditor = !this.useSharedVariationsEditor;
    if (this.useSharedVariationsEditor) {
      this.syncFastCreatorToSharedSeed();
    }
  }

  private syncFastCreatorToSharedSeed(): void {
    const groups: Array<{ propertyId: number | null; propertyName: string; scaleId: number | null; values: string[] }> = [];
    if (this.enableVariations) {
      if (this.varOptions1.length > 0 || (this.varType1 || '').trim()) {
        groups.push({
          propertyId: null,
          propertyName: (this.varType1 || 'Color').trim(),
          scaleId: null,
          values: [...this.varOptions1]
        });
      }
      if (this.enableVar2 && (this.varOptions2.length > 0 || (this.varType2 || '').trim())) {
        groups.push({
          propertyId: null,
          propertyName: (this.varType2 || 'Edition').trim(),
          scaleId: null,
          values: [...this.varOptions2]
        });
      }
    }

    this.sharedVariationSeed = {
      enableVariations: this.enableVariations,
      groups,
      priceVariesByVariation: this.customVariationPricing,
      quantityVariesByVariation: this.customVariationPricing,
      skuVariesByVariation: false,
      basePrice: Number(this.priceUsd) || 25,
      baseQuantity: Number(this.quantity) || 10,
      baseSku: '',
      defaultReadinessStateId: this.selectedReadinessStateId,
      products: this.variationRows.map(r => ({
        key: r.key,
        price: Number(r.price) || Number(this.priceUsd) || 25,
        quantity: Number(r.quantity) || 1,
        isEnabled: r.active,
        sku: ''
      }))
    };
  }

  onSharedVariationsChanged(state: UpdateListingInventoryRequestDto): void {
    this.latestSharedInventoryState = state;
    const existingMeta = new Map(this.variationRows.map(r => [r.key.trim().toLowerCase(), r]));
    this.enableVariations = state.enableVariations;
    this.customVariationPricing = state.priceVariesByVariation || state.quantityVariesByVariation;

    if (!state.enableVariations || state.groups.length === 0) {
      this.varValues1 = '';
      this.enableVar2 = false;
      this.varValues2 = '';
      this.variationRows = [];
      if (state.basePrice > 0) {
        this.priceUsd = state.basePrice;
        this.updatePriceTry();
      }
      if (state.baseQuantity > 0) {
        this.quantity = state.baseQuantity;
      }
      this.saveDraftToStorage();
      return;
    }

    this.varType1 = state.groups[0].propertyName || 'Color';
    this.varValues1 = state.groups[0].values.join(', ');
    if (state.groups.length >= 2) {
      this.enableVar2 = true;
      this.varType2 = state.groups[1].propertyName || 'Edition';
      this.varValues2 = state.groups[1].values.join(', ');
    } else {
      this.enableVar2 = false;
      this.varValues2 = '';
    }

    this.excludedVariationKeys = [];
    this.variationRows = (state.products || []).map(p => {
      const prev = existingMeta.get(p.key.trim().toLowerCase());
      return {
        key: p.key,
        price: Number(p.price) || Number(state.basePrice) || 0,
        quantity: Number(p.quantity) || 0,
        active: p.isEnabled,
        imageRank: prev?.imageRank,
        agentNetProfitUsd: prev?.agentNetProfitUsd,
        agentNetMarginPct: prev?.agentNetMarginPct,
        agentTierLabel: prev?.agentTierLabel,
        agentShippingUsd: prev?.agentShippingUsd
      };
    });

    this.onVariationRowChange();
    this.saveDraftToStorage();
  }

  removeVariationGroup(groupIndex: 1 | 2): void {
    const preservedBase = this.effectivePrice || Number(this.priceUsd) || 0;

    if (groupIndex === 1) {
      const hasGroup2 = this.enableVar2 && this.varOptions2.length > 0;
      if (hasGroup2) {
        this.varType1 = this.varType2.trim() || 'Color';
        this.varValues1 = this.varValues2;
        this.enableVar2 = false;
        this.varType2 = 'Renk / Color';
        this.varValues2 = '';
        this.excludedVariationKeys = [];
        if (preservedBase > 0 && !(Number(this.priceUsd) > 0)) {
          this.priceUsd = preservedBase;
          this.updatePriceTry();
        }
        this.variationRows = [];
        this.rebuildVariationGrid();
        this.saveDraftToStorage();
        this.showToast(this.transloco.translate('listings.fastCreator.messages.group1RemovedPromoted'));
      } else {
        if (preservedBase > 0 && !(Number(this.priceUsd) > 0)) {
          this.priceUsd = preservedBase;
          this.updatePriceTry();
        }
        this.varValues1 = '';
        this.enableVar2 = false;
        this.varValues2 = '';
        this.variationRows = [];
        this.excludedVariationKeys = [];
        this.enableVariations = false;
        this.customVariationPricing = false;
        this.variationAiAnalysis = null;
        this.selectedProfitVariationKey = '__base__';
        this.saveDraftToStorage();
        this.showToast(this.transloco.translate('listings.fastCreator.messages.group1Removed'));
      }
      return;
    }

    this.enableVar2 = false;
    this.varValues2 = '';
    this.excludedVariationKeys = [];
    if (this.varOptions1.length === 0) {
      if (preservedBase > 0 && !(Number(this.priceUsd) > 0)) {
        this.priceUsd = preservedBase;
        this.updatePriceTry();
      }
      this.enableVariations = false;
      this.customVariationPricing = false;
      this.variationRows = [];
      this.variationAiAnalysis = null;
      this.selectedProfitVariationKey = '__base__';
    } else {
      this.rebuildVariationGrid();
    }
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.group2Removed'));
  }

  removeVariationOption(groupIndex: 1 | 2, optionIndex: number): void {
    const options = groupIndex === 1 ? this.varOptions1 : this.varOptions2;
    const targetOption = options[optionIndex];
    if (!targetOption) return;

    const targetNorm = targetOption.trim().toLowerCase();
    const raw = groupIndex === 1 ? this.varValues1 : this.varValues2;
    const parts = (raw || '')
      .split(',')
      .map(s => s.trim())
      .filter(s => s.length > 0);

    const nextParts = parts.filter(part => {
      const clean = parseInlineVariationOptionPrice(part, this.usdTryRate).cleanValue.trim().toLowerCase();
      return clean !== targetNorm;
    });

    if (nextParts.length === 0) {
      this.removeVariationGroup(groupIndex);
      return;
    }

    if (groupIndex === 1) {
      this.varValues1 = nextParts.join(', ');
    } else {
      this.varValues2 = nextParts.join(', ');
    }
    this.rebuildVariationGrid();
    this.saveDraftToStorage();
  }

  private splitTwoGroupKey(key: string): string[] {
    const clean = (key || '').trim();
    if (!clean) return [];
    const spaced = clean.split(' / ').map(p => p.trim()).filter(Boolean);
    if (spaced.length >= 2) return spaced;
    return clean.split('/').map(p => p.trim()).filter(Boolean);
  }

  removeVariationRow(rowIndex: number): void {
    if (!this.variationRows || rowIndex < 0 || rowIndex >= this.variationRows.length) return;

    const removed = this.variationRows[rowIndex];
    const preservedBase = this.effectivePrice || Number(this.priceUsd) || 0;
    const removedNorm = (removed.key || '').trim().toLowerCase();
    const hasTwoGroups = this.enableVar2 && this.varOptions1.length > 0 && this.varOptions2.length > 0;

    if (!hasTwoGroups) {
      const targetGroup: 1 | 2 = this.varOptions1.length > 0 ? 1 : 2;
      const raw = targetGroup === 1 ? this.varValues1 : this.varValues2;
      const parts = (raw || '').split(',').map(s => s.trim()).filter(s => s.length > 0);
      const nextParts = parts.filter(part => {
        const parsed = parseInlineVariationOptionPrice(part, this.usdTryRate);
        return parsed.cleanValue.trim().toLowerCase() !== removedNorm && part.toLowerCase() !== removedNorm;
      });

      if (nextParts.length === 0) {
        this.removeVariationGroup(targetGroup);
        return;
      }

      if (targetGroup === 1) {
        this.varValues1 = nextParts.join(', ');
      } else {
        this.varValues2 = nextParts.join(', ');
      }
      this.variationRows.splice(rowIndex, 1);
      if (this.selectedProfitVariationKey === removed.key) {
        this.selectedProfitVariationKey = '__base__';
      }
      this.onVariationRowChange();
      this.saveDraftToStorage();
      return;
    }

    if (removedNorm && !this.excludedVariationKeys.includes(removedNorm)) {
      this.excludedVariationKeys = [...this.excludedVariationKeys, removedNorm];
    }
    this.variationRows.splice(rowIndex, 1);

    if (this.selectedProfitVariationKey === removed.key) {
      this.selectedProfitVariationKey = '__base__';
    }

    if (this.variationRows.length === 0) {
      if (preservedBase > 0 && !(Number(this.priceUsd) > 0)) {
        this.priceUsd = preservedBase;
        this.updatePriceTry();
      }
      this.enableVariations = false;
      this.enableVar2 = false;
      this.varValues1 = '';
      this.varValues2 = '';
      this.excludedVariationKeys = [];
      this.customVariationPricing = false;
      this.variationAiAnalysis = null;
      this.selectedProfitVariationKey = '__base__';
      this.saveDraftToStorage();
      return;
    }

    const usedG1 = new Set<string>();
    const usedG2 = new Set<string>();
    for (const row of this.variationRows) {
      const segs = this.splitTwoGroupKey(row.key || '');
      if (segs[0]) usedG1.add(segs[0].toLowerCase());
      if (segs[1]) usedG2.add(segs[1].toLowerCase());
    }

    const filterGroupText = (raw: string, usedSet: Set<string>): string =>
      (raw || '')
        .split(',')
        .map(s => s.trim())
        .filter(s => {
          if (!s) return false;
          const clean = parseInlineVariationOptionPrice(s, this.usdTryRate).cleanValue.trim().toLowerCase();
          return usedSet.has(clean);
        })
        .join(', ');

    this.varValues1 = filterGroupText(this.varValues1, usedG1);
    this.varValues2 = filterGroupText(this.varValues2, usedG2);

    const remainingOpts1 = this.varOptions1;
    const remainingOpts2 = this.varOptions2;
    if (remainingOpts1.length === 0 && remainingOpts2.length > 0) {
      this.varType1 = this.varType2.trim() || 'Color';
      this.varValues1 = this.varValues2;
      this.enableVar2 = false;
      this.varType2 = 'Renk / Color';
      this.varValues2 = '';
      this.excludedVariationKeys = [];
      this.variationRows = this.variationRows.map(r => {
        const parts = this.splitTwoGroupKey(r.key || '');
        return { ...r, key: parts[1] || parts[0] || r.key };
      });
    } else if (remainingOpts2.length === 0) {
      this.enableVar2 = false;
      this.varValues2 = '';
      this.excludedVariationKeys = [];
      this.variationRows = this.variationRows.map(r => {
        const parts = this.splitTwoGroupKey(r.key || '');
        return { ...r, key: parts[0] || r.key };
      });
    } else {
      const opt1Set = new Set(remainingOpts1.map(o => o.toLowerCase()));
      const opt2Set = new Set(remainingOpts2.map(o => o.toLowerCase()));
      this.excludedVariationKeys = this.excludedVariationKeys.filter(k => {
        const segs = this.splitTwoGroupKey(k);
        return segs.length === 2 && opt1Set.has(segs[0]) && opt2Set.has(segs[1]);
      });
    }

    this.onVariationRowChange();
    this.saveDraftToStorage();
  }

  syncBasePriceToVariations(): void {
    let p = Number(this.priceUsd) || 0;
    if (p <= 0) {
      const firstPositive = this.variationRows.find(r => (Number(r.price) || 0) > 0);
      if (firstPositive) {
        p = Number(firstPositive.price);
      }
    }
    if (p <= 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterBasePriceFirst'));
      return;
    }
    this.variationRows.forEach(row => {
      row.price = p;
    });
    this.onVariationRowChange();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.pricesSynced', { price: p.toFixed(2) }));
  }

  getSelectedImageForRank(rank?: number): GalleryImage | undefined {
    if (!rank || rank < 1 || rank > this.galleryImages.length) return undefined;
    return this.galleryImages[rank - 1];
  }

  autoAssignVariationImages(): void {
    if (!this.variationRows || this.variationRows.length === 0) return;
    if (!this.galleryImages || this.galleryImages.length === 0) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.uploadImageFirst'));
      return;
    }

    let assigned = 0;
    this.variationRows.forEach((r, idx) => {
      if (idx < this.galleryImages.length) {
        r.imageRank = idx + 1;
        assigned++;
      }
    });

    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.imagesAutoAssigned', { count: assigned }));
  }

  clearVariationImages(): void {
    if (!this.variationRows || this.variationRows.length === 0) return;
    this.variationRows.forEach(r => {
      r.imageRank = undefined;
    });
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.variationImagesCleared'));
  }

  suggestAiVariations(): void {
    const cleanTitle = (this.title || '').trim();
    const cleanDesc = (this.description || '').trim();
    if (!cleanTitle && !cleanDesc) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterInfoForVariations'));
      return;
    }

    this.isGeneratingVariations = true;
    const s = this.aiService.settings();
    const activeApiKey = this.aiService.getActiveApiKey();

    this.etsyApi.suggestListingVariations({
      title: cleanTitle,
      description: cleanDesc,
      category: this.selectedCategory || '',
      tags: this.tags,
      materials: this.sanitizeMaterialsForPayload(this.materials),
      listingType: this.listingType,
      priceUsd: this.effectivePrice || Number(this.priceUsd) || 0,
      currentVarType1: this.enableVariations ? this.varType1 : '',
      currentVarValues1: this.enableVariations ? this.varValues1 : '',
      currentVarType2: this.enableVariations && this.enableVar2 ? this.varType2 : '',
      currentVarValues2: this.enableVariations && this.enableVar2 ? this.varValues2 : '',
      provider: s.provider,
      model: this.aiService.activeModelName(),
      apiKey: activeApiKey,
      strictNeverOffline: s.strictNeverOffline
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isGeneratingVariations = false;
        this.variationAiAnalysis = {
          provider: res.provider,
          model: res.model,
          usedAi: res.usedAi,
          summary: res.analysisSummary,
          warning: res.warningMessage
        };

        if (res.suggestedVariations && res.suggestedVariations.length > 0) {
          this.excludedVariationKeys = [];
          this.enableVariations = true;
          this.customVariationPricing = true;
          this.varType1 = res.suggestedVariations[0].name;
          this.varValues1 = res.suggestedVariations[0].values.join(', ');
          if (res.suggestedVariations.length > 1) {
            this.enableVar2 = true;
            this.varType2 = res.suggestedVariations[1].name;
            this.varValues2 = res.suggestedVariations[1].values.join(', ');
          } else {
            this.enableVar2 = false;
            this.varValues2 = '';
          }
          if (res.suggestedOfferings && res.suggestedOfferings.length > 0) {
            this.variationRows = res.suggestedOfferings.map(o => ({
              key: o.key,
              price: Number(o.price) > 0 ? Number(o.price) : (Number(this.priceUsd) || 0),
              quantity: Math.max(0, Number(o.quantity) || 0),
              active: o.active !== false
            }));
            this.selectedProfitVariationKey = '__base__';
            this.onVariationRowChange();
          } else {
            this.rebuildVariationGrid();
          }
          this.saveDraftToStorage();
          const groupLabel = res.suggestedVariations.map(v => v.name).join(' & ');
          if (res.warningMessage) {
            this.showToast(`⚠️ ${res.warningMessage}`);
          } else {
            this.showToast(this.transloco.translate('listings.fastCreator.messages.aiVariationsSuccess', { provider: res.provider, groups: groupLabel }));
          }
        } else {
          this.showToast(this.transloco.translate('listings.fastCreator.messages.noVariationsFound'));
        }
      },
      error: (err) => {
        this.isGeneratingVariations = false;
        const detail = err?.error?.message || err?.error?.detail || err?.message || this.transloco.translate('listings.fastCreator.messages.aiVariationsError');
        this.variationAiAnalysis = {
          provider: s.provider,
          model: this.aiService.activeModelName(),
          usedAi: false,
          summary: '',
          warning: detail
        };
        this.showToast(`❌ ${detail}`);
      }
    });
  }

  // --- RIGHT-SIDE SHIPPING & PRICING DRAWER ---
  openShippingDrawer(): void {
    this.isCompetitorAiDrawerOpen = false;
    this.isShippingDrawerOpen = true;
    if (this.drawerCarrierQuotes.length === 0 && !this.isLoadingCarrierQuotes) {
      this.fetchDrawerCarrierQuotes();
    }
  }

  closeShippingDrawer(): void {
    this.isCompetitorPanelOpen = false;
    this.isShippingDrawerOpen = false;
  }

  toggleShippingDrawer(): void {
    if (this.isShippingDrawerOpen) {
      this.closeShippingDrawer();
    } else {
      this.openShippingDrawer();
    }
  }

  get scannedCompetitorsCount(): number {
    const mb = this.pricingAgentResult?.marketBenchmark;
    if (!mb) return 0;
    return mb.scannedCompetitors?.length || mb.topCompetitors?.length || mb.competitorCount || 0;
  }

  openCompetitorPanel(): void {
    if (this.scannedCompetitorsCount > 0) {
      this.isShippingDrawerOpen = true;
      this.isCompetitorPanelOpen = true;
    }
  }

  closeCompetitorPanel(): void {
    this.isCompetitorPanelOpen = false;
  }

  toggleCompetitorPanel(): void {
    if (this.isCompetitorPanelOpen) {
      this.closeCompetitorPanel();
    } else {
      this.openCompetitorPanel();
    }
  }

  rescanPricingWithKeyword(keyword: string): void {
    const cleaned = (keyword || '').trim();
    if (!cleaned) return;
    this.agentCustomSearchKeyword = cleaned;
    this.runAiPricingAgent(cleaned);
  }

  get computedDesi(): number {
    const l = Math.max(1, Number(this.agentLengthCm) || 18);
    const w = Math.max(1, Number(this.agentWidthCm) || 14);
    const h = Math.max(1, Number(this.agentHeightCm) || 8);
    return Number(((l * w * h) / 5000).toFixed(2));
  }

  getCarrierLogo(carrierKey: string): string {
    const k = (carrierKey || '').toLowerCase();
    if (k.includes('aras')) return 'assets/shipping/aras_global.png';
    if (k.includes('navlungo')) return 'assets/shipping/navlungo.png';
    if (k.includes('shiptomore')) return 'assets/shipping/shiptomore.png';
    return 'assets/shipping/shipentegra.jpg';
  }

  fetchDrawerCarrierQuotes(): void {
    this.isLoadingCarrierQuotes = true;
    this.carrierQuotesError = '';
    const weightKg = Math.max(0.05, (Number(this.agentBaseWeightGrams) || 250) / 1000);

    this.etsyApi.getCarrierQuotes({
      countryCode: (this.agentTargetCountry || 'US').toUpperCase(),
      weightKg,
      lengthCm: Math.max(1, Number(this.agentLengthCm) || 18),
      widthCm: Math.max(1, Number(this.agentWidthCm) || 14),
      heightCm: Math.max(1, Number(this.agentHeightCm) || 8),
      usdTryRate: this.usdTryRate,
      declaredValueUsd: this.effectivePrice > 0 ? this.effectivePrice : 25,
      quantity: 1
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (resp) => {
        this.isLoadingCarrierQuotes = false;
        const rawQuotes = Array.isArray(resp?.quotes) ? resp.quotes : [];
        const bestByCarrier = new Map<string, AgentCarrierQuoteSummaryDto>();
        for (const q of rawQuotes) {
          const priceUsd = Number(q?.priceUsd || 0);
          if (priceUsd <= 0) continue;
          const key = String(q.carrierKey || q.carrierName || '').toLowerCase();
          const item: AgentCarrierQuoteSummaryDto = {
            carrierKey: q.carrierKey || key,
            carrierName: q.carrierName || key,
            serviceType: q.serviceType || q.serviceCode || 'Standard',
            priceUsd: Number(priceUsd.toFixed(2)),
            priceTry: Number((Number(q.priceTry) || priceUsd * this.usdTryRate).toFixed(2)),
            estimatedDays: q.estimatedDays || this.transloco.translate('listings.fastCreator.messages.defaultEstimatedDays'),
            isLive: Boolean(q.isLive)
          };
          const prev = bestByCarrier.get(key);
          if (!prev || item.priceUsd < prev.priceUsd) {
            bestByCarrier.set(key, item);
          }
        }

        this.drawerCarrierQuotes = Array.from(bestByCarrier.values()).sort((a, b) => a.priceUsd - b.priceUsd);
        if (this.drawerCarrierQuotes.length === 0) {
          this.carrierQuotesError = resp?.warningMessage || this.transloco.translate('listings.fastCreator.messages.noCarrierQuotes');
        } else if (!this.selectedCarrierKey) {
          const cheapest = this.drawerCarrierQuotes[0];
          this.selectedCarrierKey = cheapest.carrierKey;
          this.selectedCarrierName = cheapest.carrierName;
          if (!this.estimatedShippingCostUsd) {
            this.estimatedShippingCostUsd = cheapest.priceUsd;
            this.onVariationRowChange();
            this.saveDraftToStorage();
          }
        }
      },
      error: (err) => {
        this.isLoadingCarrierQuotes = false;
        this.carrierQuotesError = err?.error?.message || err?.message || this.transloco.translate('listings.fastCreator.messages.carrierQuotesError');
      }
    });
  }

  applyCarrierQuoteToListing(quote: AgentCarrierQuoteSummaryDto): void {
    this.selectedCarrierKey = quote.carrierKey;
    this.selectedCarrierName = quote.carrierName;
    this.estimatedShippingCostUsd = Number(quote.priceUsd.toFixed(2));
    this.onVariationRowChange();
    this.saveDraftToStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.messages.carrierApplied', {
      carrier: quote.carrierName,
      price: quote.priceUsd.toFixed(2)
    }));
  }

  runAiPricingAgent(customKeywordOverride?: string): void {
    const cleanTitle = (this.title || '').trim() || (this.description || '').trim();
    if (!cleanTitle) {
      this.showToast(this.transloco.translate('listings.fastCreator.messages.enterInfoForAgent'));
      return;
    }

    const customKeyword = (customKeywordOverride || '').trim() || undefined;
    const hasUserVariations = this.hasPricingVariations;
    if (hasUserVariations) {
      this.rebuildVariationGrid();
    }
    const effectiveHasVariations = this.enableVariations && this.variationRows.length > 0;

    const s = this.aiService.settings();
    const provider = s.provider;
    const apiKey = this.aiService.getActiveApiKey();

    this.isRunningPricingAgent = true;
    this.pricingAgentError = '';

    this.etsyApi.runVariationPricingAgent({
      shopId: this.etsyApi.activeShopId(),
      title: cleanTitle,
      description: this.description || '',
      category: this.selectedCategory || '',
      materials: this.sanitizeMaterialsForPayload(this.materials),
      tags: this.tags,
      customSearchKeyword: customKeyword,
      enableVariations: effectiveHasVariations,
      variationType1: effectiveHasVariations ? this.varType1 : '',
      variationValues1: effectiveHasVariations ? this.varValues1 : '',
      enableVariation2: effectiveHasVariations ? this.enableVar2 : false,
      variationType2: effectiveHasVariations ? this.varType2 : '',
      variationValues2: effectiveHasVariations ? this.varValues2 : '',
      existingVariations: effectiveHasVariations
        ? this.variationRows.map(r => ({
            key: r.key,
            currentPrice: Number(r.price) || 0,
            quantity: Number(r.quantity) || 1,
            active: r.active !== false
          }))
        : [],
      targetCountryCode: this.agentTargetCountry || 'US',
      baseWeightGrams: Math.max(50, Number(this.agentBaseWeightGrams) || 250),
      lengthCm: Math.max(1, Number(this.agentLengthCm) || 18),
      widthCm: Math.max(1, Number(this.agentWidthCm) || 14),
      heightCm: Math.max(1, Number(this.agentHeightCm) || 8),
      productionCostUsd: Math.max(0, Number(this.agentProductionCostUsd) || 0),
      targetNetMarginPercent: Math.max(5, Number(this.agentTargetMarginPct) || 30),
      includeOffsiteAds: this.includeOffsiteAdsFee,
      usdTryRate: this.usdTryRate,
      provider,
      model: this.aiService.activeModelName(),
      apiKey
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isRunningPricingAgent = false;
        this.pricingAgentResult = res;
        if (res.marketBenchmark) {
          this.competitorSnapshot = this.competitorIntelSvc.fuseFromPricingBenchmarkOnly(
            this.competitorSnapshot?.searchKeyword || res.searchKeywordUsed || customKeyword || '',
            res.marketBenchmark,
            this.competitorSnapshot?.rows || []
          );
        }
        this.agentCustomSearchKeyword = res.searchKeywordUsed || customKeyword || '';

        // 1. Kargo modülü maliyetini ve taşıyıcı tekliflerini senkronize et
        this.estimatedShippingCostUsd = Number((res.recommendedBaseShippingCostUsd || 0).toFixed(2));
        if (res.shippingBenchmark) {
          this.selectedCarrierKey = res.shippingBenchmark.selectedCarrierKey || '';
          this.selectedCarrierName = res.shippingBenchmark.selectedCarrierName || '';
          if (Array.isArray(res.shippingBenchmark.carrierQuotes) && res.shippingBenchmark.carrierQuotes.length > 0) {
            this.drawerCarrierQuotes = [...res.shippingBenchmark.carrierQuotes].sort((a, b) => a.priceUsd - b.priceUsd);
          }
        }

        // 2. Tekil ürün modu: Varyasyonlar kapalıysa ASLA varyasyon açma veya üretme
        if (!effectiveHasVariations || res.isSingleProductPricing || !res.pricedVariations || res.pricedVariations.length === 0) {
          if (res.recommendedBasePriceUsd > 0) {
            this.priceUsd = Number(res.recommendedBasePriceUsd.toFixed(2));
            this.updatePriceTry();
          }
          this.saveDraftToStorage();
          this.showToast(
            this.transloco.translate('listings.fastCreator.messages.agentSingleSuccess', {
              price: res.recommendedBasePriceUsd.toFixed(2),
              carrier: res.shippingBenchmark.selectedCarrierName,
              shipping: res.recommendedBaseShippingCostUsd.toFixed(2),
              margin: res.averageNetMarginPercent.toFixed(1)
            })
          );
          return;
        }

        // 3. Varyasyonlu mod: Yalnızca kullanıcının mevcut varyasyon satırlarını fiyatlandır
        this.customVariationPricing = true;
        const pricedMap = new Map(
          res.pricedVariations.map(p => [p.key.trim().toLowerCase(), p])
        );

        this.variationRows.forEach(row => {
          const match = pricedMap.get(row.key.trim().toLowerCase());
          if (match) {
            row.price = match.recommendedPriceUsd;
            row.agentNetProfitUsd = match.netProfitUsd;
            row.agentNetMarginPct = match.netMarginPercent;
            row.agentTierLabel = match.pricingTierLabel;
            row.agentShippingUsd = match.estimatedShippingCostUsd;
          }
        });

        this.onVariationRowChange();
        this.saveDraftToStorage();
        this.showToast(
          this.transloco.translate('listings.fastCreator.messages.agentVariationSuccess', {
            count: res.pricedVariations.length,
            carrier: res.shippingBenchmark.selectedCarrierName,
            shipping: res.recommendedBaseShippingCostUsd.toFixed(2),
            price: res.recommendedBasePriceUsd.toFixed(2)
          })
        );
      },
      error: (err) => {
        this.isRunningPricingAgent = false;
        this.pricingAgentError = err?.error?.message || err?.message || this.transloco.translate('listings.fastCreator.messages.agentError');
        this.showToast(`❌ ${this.pricingAgentError}`);
      }
    });
  }

  // --- CHECKLIST GETTERS ---
  get isTitleReady(): boolean {
    return this.title.trim().length > 0 && this.title.length <= 140;
  }
  get isPriceReady(): boolean {
    return this.effectivePrice > 0 && this.effectiveQuantity > 0;
  }
  get isImagesReady(): boolean {
    return this.galleryImages.length > 0;
  }
  get isShippingReady(): boolean {
    return this.listingType === 'digital' || !!this.selectedShippingProfileId || this.shippingProfilesList.length > 0;
  }
  get isReadinessReady(): boolean {
    return this.listingType === 'digital' || !!this.selectedReadinessStateId || this.readinessStatesList.length > 0;
  }
  get isReturnPolicyReady(): boolean {
    return this.listingType === 'digital' || !!this.selectedReturnPolicyId || this.returnPoliciesList.length > 0;
  }
  get isDescReady(): boolean {
    return this.description.trim().length > 20;
  }
  get isTagsReady(): boolean {
    return this.tags.length > 0;
  }

  onVideoChanged(video: StagedListingVideo | null): void {
    this.stagedVideo = video;
  }

  onVideoValidationError(message: string): void {
    this.showToast(message);
  }

  formatStagedVideoDuration(): string {
    return formatVideoDuration(this.stagedVideo?.durationSec ?? null);
  }

  // --- PUBLISH & PREVIEW ---
  createdListingResult: {
    listingId: number;
    url: string;
    state?: string;
    uploadedImages?: number;
    message?: string;
    title?: string;
    price?: number;
    quantity?: number;
    variationImagesCount?: number;
    attributesUpdatedCount?: number;
    attributesWarning?: string | null;
    personalizationQuestionsCount?: number;
    personalizationWarning?: string | null;
    activationWarning?: string | null;
    videoStatus?: 'none' | 'uploading' | 'uploaded' | 'error';
    videoProgress?: number;
    videoError?: string | null;
    uploadedVideo?: EtsyListingVideoDto | null;
  } | null = null;
  isPublishSuccessModalOpen = false;
  isActivatingListing = false;

  openPreviewModal(): void {
    this.isPreviewModalOpen = true;
  }

  closePreviewModal(): void {
    this.isPreviewModalOpen = false;
  }

  closeSuccessModal(): void {
    if (this.isUploadingVideo) {
      return;
    }
    this.isPublishSuccessModalOpen = false;
    this.pendingRetryVideo = null;
    this.resetForm();
  }

  activateListingNow(listingId: number | undefined): void {
    if (!listingId) return;
    this.isActivatingListing = true;
    this.etsyApi.updateListingState(listingId, 'active').pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isActivatingListing = false;
        if (this.createdListingResult) {
          this.createdListingResult.state = 'active';
        }
        this.showToast(this.transloco.translate('listings.fastCreator.messages.listingActivated', { id: listingId }));
      },
      error: (err) => {
        this.isActivatingListing = false;
        this.applyClientValidationError(err, this.transloco.translate('listings.fastCreator.messages.activateError'));
      }
    });
  }

  publishListingToEtsy(): void {
    if (this.editingListingId !== null) {
      void this.updateExistingListingOnEtsy();
      return;
    }
    this.clearValidationErrors();
    const personalizationError = this.getPersonalizationValidationError();
    if (personalizationError) {
      this.validationErrorSummary = personalizationError;
      return;
    }

    if (!this.isTitleReady) {
      this.validationErrorSummary = this.transloco.translate('listings.fastCreator.banners.validationDefault');
      this.validationFieldErrors = [
        {
          field: 'Title',
          label: this.transloco.translate('listings.fastCreator.messages.titleFieldLabel'),
          messages: [this.transloco.translate('listings.fastCreator.messages.titleRequiredMsg')]
        }
      ];
      return;
    }

    if (this.enableVariations) {
      this.rebuildVariationGrid();
    }

    this.isSavingDraft = true;
    const videoSnapshot = this.stagedVideo;
    const fallbackImageCount = this.galleryImages.length;

    // Prepare gallery images (with SEO Alt-Text)
    const imagesPayload = this.galleryImages.map((img, idx) => ({
      dataUrl: img.url.startsWith('data:') ? img.url : undefined,
      url: !img.url.startsWith('data:') ? img.url : undefined,
      rank: idx + 1,
      altText: img.altText?.trim() ? img.altText.trim().slice(0, 500) : undefined
    }));

    const effectivePrice = this.effectivePrice > 0 ? this.effectivePrice : 39.90;
    const effectiveQuantity = this.effectiveQuantity > 0 ? this.effectiveQuantity : 15;

    // Prepare variation groups (yalnızca boş olmayan gruplar gönderilir)
    const rawGroup1Vals = this.parseVariationOptionGroup(this.varValues1).map(o => o.cleanValue);
    const rawGroup2Vals = this.enableVar2 ? this.parseVariationOptionGroup(this.varValues2).map(o => o.cleanValue) : [];
    const builtGroups = this.enableVariations && this.variationRows.length > 0
      ? [
          ...(rawGroup1Vals.length > 0 ? [{ name: this.varType1, values: rawGroup1Vals }] : []),
          ...(rawGroup2Vals.length > 0 ? [{ name: this.varType2, values: rawGroup2Vals }] : [])
        ]
      : [];
    const variationGroupsPayload = builtGroups.length > 0 ? builtGroups : undefined;

    // Prepare variations (iki grupta hariç tutulan kombinasyonlar Etsy'de pasif olarak işaretlenir)
    let variationsPayload = this.enableVariations && this.variationRows.length > 0
      ? this.variationRows.map(r => ({
          key: r.key,
          price: r.price,
          quantity: r.quantity,
          active: r.active,
          imageRank: r.imageRank
        }))
      : undefined;

    if (variationsPayload && builtGroups.length === 2 && this.excludedVariationKeys.length > 0) {
      const existingLower = new Set(variationsPayload.map(v => v.key.trim().toLowerCase()));
      const excludedSet = new Set(this.excludedVariationKeys.map(k => k.trim().toLowerCase()));
      const fallbackInactiveQty = Math.max(1, Number(variationsPayload[0]?.quantity) || 1);
      for (const v1 of builtGroups[0].values) {
        for (const v2 of builtGroups[1].values) {
          const comboKey = `${v1} / ${v2}`;
          const lower = comboKey.toLowerCase();
          if (excludedSet.has(lower) && !existingLower.has(lower)) {
            variationsPayload.push({
              key: comboKey,
              price: effectivePrice,
              quantity: fallbackInactiveQty,
              active: false,
              imageRank: undefined
            });
          }
        }
      }
    }

    // Clean tags (Etsy max 13, <=20 chars)
    const validTags = this.tags
      .map(t => t.trim())
      .filter(t => t.length > 0 && t.length <= 20)
      .slice(0, 13);

    // Shipping profile ID parsing
    let shippingProfileId: number | null = this.selectedShippingProfileId;
    if (!shippingProfileId && this.shippingProfile && !isNaN(Number(this.shippingProfile))) {
      shippingProfileId = Number(this.shippingProfile);
    }
    if (!shippingProfileId && this.shippingProfilesList.length > 0) {
      shippingProfileId = this.shippingProfilesList[0].id;
    }

    // Readiness state ID parsing
    let readinessStateId: number | null = this.selectedReadinessStateId;
    if (!readinessStateId && this.readinessStatesList.length > 0) {
      readinessStateId = this.readinessStatesList[0].id;
    }

    // Return policy ID parsing
    let returnPolicyId: number | null = this.listingType === 'digital' ? null : this.selectedReturnPolicyId;
    if (this.listingType !== 'digital' && !returnPolicyId && this.returnPoliciesList.length > 0) {
      returnPolicyId = this.returnPoliciesList[0].returnPolicyId;
    }

    const payload = {
      title: this.title.trim(),
      description: this.description.trim() || 'Handmade custom design artisan product.',
      price: effectivePrice,
      quantity: effectiveQuantity,
      taxonomyId: this.selectedTaxonomyId > 0 ? this.selectedTaxonomyId : 1042,
      shippingProfileId,
      readinessStateId,
      returnPolicyId,
      isDigital: this.listingType === 'digital',
      tags: validTags,
      materials: this.sanitizeMaterialsForPayload(this.materials),
      state: (this.isLivePublish ? 'active' : 'draft') as 'draft' | 'active',
      images: imagesPayload,
      variations: variationsPayload,
      variationGroups: variationGroupsPayload,
      isPersonalizable: this.personalizationQuestions.length > 0 || (this.isPersonalizable && this.personalizationQuestions.length === 0),
      personalizationIsRequired: this.personalizationQuestions.length === 0 && this.personalizationIsRequired,
      personalizationCharCountMax: this.personalizationQuestions.length === 0 && this.isPersonalizable ? Math.min(1024, Math.max(1, Number(this.personalizationCharCountMax) || 256)) : null,
      personalizationInstructions: this.personalizationQuestions.length === 0 && this.isPersonalizable ? (this.personalizationInstructions || '').trim().slice(0, 256) : null,
      personalizationQuestions: this.personalizationQuestions.map(question => ({
        ...question,
        questionText: question.questionText.trim(),
        instructions: question.questionType === 'dropdown' ? null : question.instructions?.trim() || null,
        options: question.questionType === 'dropdown' ? question.options?.map(option => option.trim()).filter(Boolean) || [] : []
      })),
      attributes: this.buildAttributesPayload()
    };

    this.etsyApi.createListing(payload).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (res) => {
        this.isSavingDraft = false;
        if (res && res.success) {
          this.clearDraftFromStorage();
          this.hasRestoredDraft = false;
          this.createdListingResult = {
            ...res,
            title: this.title,
            price: effectivePrice,
            quantity: effectiveQuantity,
            uploadedImages: typeof res.uploadedImages === 'number' ? res.uploadedImages : fallbackImageCount,
            attributesUpdatedCount: res.attributesUpdatedCount || 0,
            attributesWarning: res.attributesWarning || null,
            personalizationQuestionsCount: res.personalizationQuestionsCount || 0,
            personalizationWarning: res.personalizationWarning || null,
            activationWarning: res.activationWarning || null,
            videoStatus: videoSnapshot ? 'uploading' : 'none',
            videoProgress: 0,
            videoError: null,
            uploadedVideo: null
          };
          this.pendingRetryVideo = videoSnapshot;
          this.isPublishSuccessModalOpen = true;
          this.resetForm();
          const varCount = res.variationsCount || 0;
          const varText = varCount > 0 ? this.transloco.translate('listings.fastCreator.messages.publishVarPart', { count: varCount }) : '';

          if (res.variationError) {
            alert(this.transloco.translate('listings.fastCreator.messages.publishVarErrorAlert', { id: res.listingId, error: res.variationError }));
          }

          const stateLabel = res.state === 'active'
            ? this.transloco.translate('listings.fastCreator.messages.publishStateLive')
            : this.transloco.translate('listings.fastCreator.messages.publishStateDraft');
          this.showToast(this.transloco.translate('listings.fastCreator.messages.publishSuccess', { state: stateLabel, id: res.listingId, varText }));

          if (videoSnapshot) {
            this.startListingVideoUpload(res.listingId, videoSnapshot);
          }
        } else {
          this.showToast(this.transloco.translate('listings.fastCreator.messages.publishUnverified'));
        }
      },
      error: (err) => {
        this.isSavingDraft = false;
        this.applyClientValidationError(err, this.transloco.translate('listings.fastCreator.messages.publishError'));
      }
    });
  }

  startListingVideoUpload(listingId: number, video: StagedListingVideo): void {
    this.isUploadingVideo = true;
    this.pendingRetryVideo = video;
    if (this.createdListingResult) {
      this.createdListingResult.videoStatus = 'uploading';
      this.createdListingResult.videoProgress = 0;
      this.createdListingResult.videoError = null;
    }

    this.etsyApi
      .uploadListingVideoWithProgress(listingId, video.file, video.fileName)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (event) => {
          if (event.type === HttpEventType.UploadProgress) {
            const total = event.total || video.sizeBytes || 1;
            const pct = Math.min(99, Math.round((100 * event.loaded) / total));
            if (this.createdListingResult) {
              this.createdListingResult.videoProgress = pct;
            }
          } else if (event.type === HttpEventType.Response) {
            this.isUploadingVideo = false;
            this.pendingRetryVideo = null;
            if (this.createdListingResult) {
              this.createdListingResult.videoStatus = 'uploaded';
              this.createdListingResult.videoProgress = 100;
              this.createdListingResult.uploadedVideo = event.body || null;
              this.createdListingResult.videoError = null;
            }
            this.showToast(this.transloco.translate('listings.fastCreator.messages.videoUploadSuccess', { id: listingId }));
          }
        },
        error: (err) => {
          this.isUploadingVideo = false;
          this.pendingRetryVideo = video;
          if (this.createdListingResult) {
            this.createdListingResult.videoStatus = 'error';
            this.createdListingResult.videoError =
              err?.error?.message || err?.message || this.transloco.translate('listings.fastCreator.messages.videoUploadError');
          }
        }
      });
  }

  retryPendingVideoUpload(): void {
    if (this.isUploadingVideo || !this.createdListingResult?.listingId || !this.pendingRetryVideo) {
      return;
    }
    this.startListingVideoUpload(this.createdListingResult.listingId, this.pendingRetryVideo);
  }

  clearValidationErrors(): void {
    this.validationErrorSummary = '';
    this.validationFieldErrors = [];
  }

  private applyClientValidationError(err: unknown, fallbackMessage: string): void {
    const parsed = extractClientValidationErrors(err, fallbackMessage);
    this.validationErrorSummary = parsed.summary;
    this.validationFieldErrors = parsed.fieldErrors;
  }

  private sanitizeMaterialsForPayload(raw: string): string[] {
    if (!raw) return [];
    return raw
      .split(/[,;\n]/)
      .map(m => m.trim())
      .filter(m => m.length > 0)
      .map(m => {
        return m
          .replace(/[&]/g, ' and ')
          .replace(/[\/\\|_+()[\]{}*•"':;.,!?\-–—]/g, ' ')
          .replace(/\s+/g, ' ')
          .trim();
      })
      .filter(m => m.length > 0)
      .slice(0, 13);
  }

  showToast(msg: string): void {
    this.successMessage = msg;
    setTimeout(() => {
      if (this.successMessage === msg) this.successMessage = '';
    }, 4500);
  }

  // =========================================================================
  // LIVE LISTING EDIT MODE (Mevcut İlanı Düzenle — GET -> PUT Core + Inventory + Images)
  // =========================================================================
  get filteredShopListingsForPicker(): ShopListingItemDto[] {
    const q = (this.editListingSearchQuery || '').trim().toLowerCase();
    if (!q) return this.shopListingsForPicker;
    return this.shopListingsForPicker.filter(
      l => l.title.toLowerCase().includes(q) || String(l.listingId).includes(q)
    );
  }

  toggleEditListingPicker(): void {
    this.isEditListingPickerOpen = !this.isEditListingPickerOpen;
    if (this.isEditListingPickerOpen && this.shopListingsForPicker.length === 0) {
      this.refreshShopListingsForPicker();
    }
  }

  refreshShopListingsForPicker(): void {
    this.isLoadingShopListingsForPicker = true;
    this.etsyApi.getShopActiveListings(undefined, 100).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (items) => {
        this.isLoadingShopListingsForPicker = false;
        this.shopListingsForPicker = items || [];
      },
      error: (err) => {
        this.isLoadingShopListingsForPicker = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('listings.fastCreator.editMode.fetchListingsFailed');
        this.validationErrorSummary = msg;
      }
    });
  }

  loadExistingListingForEdit(listingId: number, preloaded?: ShopListingItemDto): void {
    if (!listingId || this.isLoadingEditListing) return;

    this.isLoadingEditListing = true;
    this.isEditListingPickerOpen = false;
    this.clearValidationErrors();
    this.successMessage = '';

    const listingsObs = preloaded
      ? of([preloaded])
      : (this.shopListingsForPicker.length > 0
          ? of(this.shopListingsForPicker)
          : this.etsyApi.getShopActiveListings(undefined, 100).pipe(catchError(() => of([] as ShopListingItemDto[]))));

    forkJoin({
      listings: listingsObs,
      images: this.etsyApi.getListingImages(listingId).pipe(catchError(() => of([]))),
      inventory: this.etsyApi.getListingInventory(listingId).pipe(catchError(() => of(null)))
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ listings, images, inventory }) => {
        this.isLoadingEditListing = false;
        if (!preloaded && listings.length > 0 && this.shopListingsForPicker.length === 0) {
          this.shopListingsForPicker = listings;
        }
        const match = preloaded || listings.find(l => Number(l.listingId) === Number(listingId));

        this.editingListingId = listingId;
        this.editingListingOriginalTitle = match?.title || this.transloco.translate('listings.fastCreator.editMode.editingListingLabel', { id: listingId });
        this.editingInventorySnapshot = inventory;
        this.selectedTemplateId = '';
        this.clonedNotice = '';

        if (match) {
          this.title = match.title || '';
          this.description = match.description || '';
          this.tags = [...(match.tags || [])].slice(0, 13);
          this.materials = (match.materials || []).join(', ');
          this.priceUsd = match.priceAmount ?? match.price ?? inventory?.basePrice ?? 25;
          this.quantity = match.quantity ?? inventory?.totalQuantity ?? 1;
        } else if (inventory) {
          this.priceUsd = inventory.basePrice || 25;
          this.quantity = inventory.totalQuantity || 1;
        }
        this.updatePriceTry();

        // Hydrate gallery images
        this.galleryImages = (images || []).map((img, idx) => ({
          id: `etsy_img_${img.listingImageId}`,
          serverImageId: String(img.listingImageId),
          url: img.url570xN || img.urlFullxfull || img.url75x75,
          isCover: idx === 0,
          name: `etsy_${img.listingImageId}.jpg`,
          altText: img.altText || ''
        }));
        this.editingOriginalImagesSig = this.computeEditImagesSignature();
        this.editingOriginalAltTextsSig = this.computeEditAltTextsSignature();

        // Hydrate variations & inventory into shared editor
        if (inventory) {
          const seed: UpdateListingInventoryRequestDto = {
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
            basePrice: inventory.basePrice > 0 ? inventory.basePrice : (Number(this.priceUsd) || 25),
            baseQuantity: inventory.isVariationListing
              ? (inventory.products[0]?.quantity || 5)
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

          this.sharedVariationSeed = seed;
          this.latestSharedInventoryState = seed;
          this.useSharedVariationsEditor = true;
          this.onSharedVariationsChanged(seed);
        }

        this.showToast(this.transloco.translate('listings.fastCreator.editMode.loadedToast', { id: listingId }));
      },
      error: (err) => {
        this.isLoadingEditListing = false;
        const msg = err?.error?.message || err?.error?.error || err?.message || this.transloco.translate('listings.fastCreator.editMode.loadDetailsFailed');
        this.validationErrorSummary = msg;
      }
    });
  }

  exitEditMode(): void {
    this.editingListingId = null;
    this.editingListingOriginalTitle = '';
    this.editingInventorySnapshot = null;
    this.latestSharedInventoryState = null;
    this.useSharedVariationsEditor = false;
    this.sharedVariationSeed = null;
    this.clearValidationErrors();
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { editListingId: null },
      queryParamsHandling: 'merge'
    });
    this.loadDraftFromStorage();
    this.showToast(this.transloco.translate('listings.fastCreator.editMode.exitedToast'));
  }

  private computeEditImagesSignature(): string {
    return this.galleryImages
      .map((img, idx) => `${idx + 1}:${img.serverImageId || 'new:' + img.id}`)
      .join('|');
  }

  private computeEditAltTextsSignature(): string {
    return this.galleryImages
      .map(img => `${img.serverImageId || img.id}:${(img.altText || '').trim()}`)
      .join('|');
  }

  private buildCurrentInventoryPayloadForEdit(): UpdateListingInventoryRequestDto {
    if (this.latestSharedInventoryState) {
      return {
        ...this.latestSharedInventoryState,
        defaultReadinessStateId:
          this.latestSharedInventoryState.defaultReadinessStateId ??
          this.editingInventorySnapshot?.defaultReadinessStateId ??
          this.selectedReadinessStateId ??
          null
      };
    }

    const groups: Array<{ propertyId: number | null; propertyName: string; scaleId: number | null; values: string[] }> = [];
    if (this.enableVariations) {
      if (this.varOptions1.length > 0) {
        groups.push({ propertyId: null, propertyName: this.varType1 || 'Color', scaleId: null, values: [...this.varOptions1] });
      }
      if (this.enableVar2 && this.varOptions2.length > 0) {
        groups.push({ propertyId: null, propertyName: this.varType2 || 'Edition', scaleId: null, values: [...this.varOptions2] });
      }
    }

    return {
      enableVariations: this.enableVariations && groups.length > 0,
      groups,
      priceVariesByVariation: this.enableVariations && this.customVariationPricing,
      quantityVariesByVariation: this.enableVariations && this.customVariationPricing,
      skuVariesByVariation: false,
      basePrice: Number(this.priceUsd) || 25,
      baseQuantity: Math.max(1, Number(this.quantity) || 1),
      baseSku: '',
      defaultReadinessStateId: this.editingInventorySnapshot?.defaultReadinessStateId ?? this.selectedReadinessStateId ?? null,
      products: this.enableVariations && groups.length > 0
        ? this.variationRows.map(r => ({
            key: r.key,
            price: Number(r.price) || Number(this.priceUsd) || 25,
            quantity: Math.max(0, Number(r.quantity) || 0),
            isEnabled: r.active,
            sku: ''
          }))
        : [{
            key: '',
            price: Number(this.priceUsd) || 25,
            quantity: Math.max(1, Number(this.quantity) || 1),
            isEnabled: true,
            sku: ''
          }]
    };
  }

  async updateExistingListingOnEtsy(): Promise<void> {
    if (this.editingListingId === null || this.isSavingDraft) return;
    this.clearValidationErrors();

    const listingId = this.editingListingId;
    const trimmedTitle = (this.title || '').trim();
    if (!trimmedTitle || trimmedTitle.length > 140) {
      this.validationErrorSummary = this.transloco.translate('listings.fastCreator.editMode.titleLengthError');
      return;
    }

    const cleanTags = (this.tags || []).map(t => t.trim()).filter(Boolean).slice(0, 13);
    const overTag = cleanTags.find(t => t.length > 20);
    if (overTag) {
      this.validationErrorSummary = this.transloco.translate('listings.fastCreator.editMode.tagLengthError', { tag: overTag });
      return;
    }

    const cleanMaterials = (this.materials || '')
      .split(',')
      .map(m => m.trim())
      .filter(Boolean)
      .slice(0, 13);

    this.isSavingDraft = true;
    const completedParts: string[] = [];

    try {
      await firstValueFrom(
        this.etsyApi.updateEtsyListing(listingId, {
          title: trimmedTitle,
          description: (this.description || '').trim(),
          tags: cleanTags,
          materials: cleanMaterials
        })
      );
      completedParts.push(this.transloco.translate('listings.fastCreator.editMode.partCore'));

      const invPayload = this.buildCurrentInventoryPayloadForEdit();
      const invRes = await firstValueFrom(this.etsyApi.updateListingInventory(listingId, invPayload));
      if (invRes?.inventory) {
        this.editingInventorySnapshot = invRes.inventory;
        this.priceUsd = invRes.inventory.basePrice;
        this.quantity = invRes.inventory.totalQuantity;
        this.updatePriceTry();
      }
      completedParts.push(
        this.transloco.translate(
          invRes?.verifiedWithGet
            ? 'listings.fastCreator.editMode.partInventoryVerified'
            : 'listings.fastCreator.editMode.partInventory'
        )
      );

      const currentImagesSig = this.computeEditImagesSignature();
      if (this.galleryImages.length > 0 && currentImagesSig !== this.editingOriginalImagesSig) {
        const syncItems: SyncListingImageItemDto[] = this.galleryImages.slice(0, 10).map((img, idx) => ({
          listingImageId: img.serverImageId ? Number(img.serverImageId) : null,
          dataUrl: !img.serverImageId && img.url.startsWith('data:') ? img.url : null,
          fileName: img.name || `listing_${listingId}_${idx + 1}.jpg`,
          rank: idx + 1
        }));
        const syncRes = await firstValueFrom(this.etsyApi.syncListingImages(listingId, syncItems));
        if (syncRes?.images) {
          this.galleryImages = syncRes.images.map((img, idx) => ({
            id: `etsy_img_${img.listingImageId}`,
            serverImageId: String(img.listingImageId),
            url: img.url570xN || img.urlFullxfull || img.url75x75,
            isCover: idx === 0,
            name: `etsy_${img.listingImageId}.jpg`,
            altText: img.altText || ''
          }));
        }
        this.editingOriginalImagesSig = this.computeEditImagesSignature();
        completedParts.push(this.transloco.translate('listings.fastCreator.editMode.partImages'));
      }

      const currentAltSig = this.computeEditAltTextsSignature();
      if (currentAltSig !== this.editingOriginalAltTextsSig) {
        const altItems: UpdateListingImageAltTextItemDto[] = this.galleryImages
          .map((img, idx) => ({
            listingImageId: img.serverImageId ? Number(img.serverImageId) : 0,
            rank: idx + 1,
            altText: (img.altText || '').trim().slice(0, 250)
          }))
          .filter(x => x.listingImageId > 0);
        if (altItems.length > 0) {
          await firstValueFrom(this.etsyApi.updateListingImagesAltText(listingId, altItems));
          this.editingOriginalAltTextsSig = this.computeEditAltTextsSignature();
          completedParts.push('Alt-Text');
        }
      }

      this.isSavingDraft = false;
      this.editingListingOriginalTitle = trimmedTitle;
      this.successMessage = this.transloco.translate('listings.fastCreator.editMode.updateSuccess', {
        id: listingId,
        parts: completedParts.join(' + ')
      });
      this.showToast(this.successMessage);
    } catch (err: any) {
      this.isSavingDraft = false;
      const msg =
        err?.error?.message ||
        err?.error?.error ||
        err?.message ||
        this.transloco.translate('listings.fastCreator.editMode.updateFailedFallback');
      const partialNote = completedParts.length > 0
        ? this.transloco.translate('listings.fastCreator.editMode.partialCompletedNote', { parts: completedParts.join(', ') })
        : '';
      this.validationErrorSummary = this.transloco.translate('listings.fastCreator.editMode.updateErrorSummary', {
        id: listingId,
        msg,
        partial: partialNote
      });
    }
  }
}
