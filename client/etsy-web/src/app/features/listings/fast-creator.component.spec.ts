import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse, HttpEvent, HttpEventType, HttpResponse } from '@angular/common/http';
import { Injectable, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { provideTransloco, Translation, TranslocoLoader } from '@jsverse/transloco';
import { Observable, Subject, of, throwError } from 'rxjs';
import { FastCreatorComponent } from './fast-creator.component';
import { StagedListingVideo } from '../../core/utils/listing-video-media.util';
import { buildTaxonomyShortlist } from '../../core/utils/taxonomy-shortlist';

@Injectable()
class StubTranslocoLoader implements TranslocoLoader {
  getTranslation(): Observable<Translation> {
    return of({});
  }
}
import {
  CreateListingPayload,
  EtsyApiService,
  FastCreatorDraftDetailDto,
  FastCreatorDraftSummaryDto,
  MarketListingItemDto,
  MarketSearchResponseDto,
  SaveFastCreatorDraftRequestDto,
  SuggestListingVariationsRequestDto,
  SuggestListingVariationsResultDto,
  VariationPricingAgentRequestDto,
  VariationPricingAgentResultDto
} from '../../core/services/etsy-api.service';
import { AiOptimizationSettings, AiSettingsService, ClonedMarketListing } from '../../core/services/ai-settings.service';
import { ExtensionBridgeService } from '../../core/services/extension-bridge.service';
import { EtsyListingAiService } from '../../core/services/etsy-listing-ai.service';
import { CompetitorIntelRow, CompetitorMarketSnapshot, CompetitorSeoIntelligenceService } from '../../core/services/competitor-seo-intelligence.service';

describe('FastCreatorComponent (Pricing Agent, AI Variations & Removal Regressions)', () => {
  let fixture: ComponentFixture<FastCreatorComponent>;
  let component: FastCreatorComponent;

  let settingsSignal = signal<AiOptimizationSettings>({
    provider: 'DeepSeek',
    geminiApiKey: 'gm-should-not-be-used',
    geminiModel: 'gemini-2.5-flash',
    geminiImageModel: 'gemini-2.5-flash-image',
    openAiApiKey: '',
    openAiModel: 'gpt-4o',
    openAiImageModel: 'gpt-image-2.5-flare',
    claudeApiKey: '',
    claudeModel: 'claude-3-7-sonnet-20250219',
    deepSeekApiKey: 'sk-ds-test-key',
    deepSeekModel: 'DeepSeek-V4-Flash',
    evrenApiKey: '',
    evrenModel: 'deepseek-v4.1-flash',
    grokApiKey: '',
    grokModel: 'grok-3',
    photoRoomApiKey: '',
    bflApiKey: '',
    ideogramApiKey: '',
    allowSilentOfflineFallback: false,
    strictNeverOffline: true,
    customModel: ''
  });

  let runVariationPricingAgentSpy: jasmine.Spy;
  let suggestListingVariationsSpy: jasmine.Spy;
  let createListingSpy: jasmine.Spy;
  let uploadListingVideoWithProgressSpy: jasmine.Spy;
  let searchMarketSpy: jasmine.Spy;
  let suggestTitleSpy: jasmine.Spy;
  let suggestDescriptionSpy: jasmine.Spy;
  let generateCompleteListingSpy: jasmine.Spy;
  let getFastCreatorDraftsSpy: jasmine.Spy;
  let getFastCreatorDraftSpy: jasmine.Spy;
  let saveFastCreatorDraftSpy: jasmine.Spy;
  let deleteFastCreatorDraftSpy: jasmine.Spy;
  let createShippingProfileSpy: jasmine.Spy;
  let createReadinessStateSpy: jasmine.Spy;
  let serverDraftDetails: Map<string, FastCreatorDraftDetailDto>;

  function buildSingleProductPricingResult(priceUsd = 29.9): VariationPricingAgentResultDto {
    return {
      isSingleProductPricing: true,
      usedAi: true,
      providerUsed: 'DeepSeek (DeepSeek-V4-Flash)',
      searchKeywordUsed: 'wooden candle holder',
      marketBenchmark: {
        competitorCount: 12,
        minPriceUsd: 18,
        medianPriceUsd: 28,
        averagePriceUsd: 29,
        p75PriceUsd: 35,
        maxPriceUsd: 48,
        freeShippingRatioPct: 50,
        usedLiveMarketData: true,
        topCompetitors: []
      },
      shippingBenchmark: {
        targetCountryCode: 'US',
        selectedCarrierKey: 'shipentegra',
        selectedCarrierName: 'ShipEntegra',
        selectedServiceName: 'Eco Express',
        baseShippingCostUsd: 9.5,
        baseShippingCostTry: 475,
        calculatedDesi: 0.4,
        billableWeightKg: 0.4,
        estimatedDays: '3-6 İş Günü',
        hsCodeUsed: '4420909900',
        carrierQuotes: []
      },
      recommendedBasePriceUsd: priceUsd,
      recommendedBaseShippingCostUsd: 9.5,
      averageNetMarginPercent: 31.2,
      recommendedBreakEvenPriceUsd: 14.2,
      recommendedEtsyFeesUsd: 5.37,
      recommendedNetProfitUsd: 9.33,
      recommendedPricingTierLabel: 'Hedef Net Marj',
      recommendedPricingReasoning: 'Tekil ürün için zararsız hedef marj.',
      strategySummary: 'Tekil ürün fiyatı kargo ve kesintilere göre optimize edildi.',
      suggestedVarType1: '',
      suggestedVarValues1: '',
      suggestedEnableVar2: false,
      suggestedVarType2: '',
      suggestedVarValues2: '',
      agentSteps: [],
      pricedVariations: []
    };
  }

  beforeEach(async () => {
    localStorage.clear();
    settingsSignal = signal<AiOptimizationSettings>({
      provider: 'DeepSeek',
      geminiApiKey: 'gm-should-not-be-used',
      geminiModel: 'gemini-2.5-flash',
      geminiImageModel: 'gemini-2.5-flash-image',
      openAiApiKey: '',
      openAiModel: 'gpt-4o',
      openAiImageModel: 'gpt-image-2.5-flare',
      claudeApiKey: '',
      claudeModel: 'claude-3-7-sonnet-20250219',
      deepSeekApiKey: 'sk-ds-test-key',
      deepSeekModel: 'DeepSeek-V4-Flash',
      evrenApiKey: '',
      evrenModel: 'deepseek-v4.1-flash',
      grokApiKey: '',
      grokModel: 'grok-3',
      photoRoomApiKey: '',
      bflApiKey: '',
      ideogramApiKey: '',
      allowSilentOfflineFallback: false,
      strictNeverOffline: true,
      customModel: ''
    });

    runVariationPricingAgentSpy = jasmine.createSpy('runVariationPricingAgent');
    suggestListingVariationsSpy = jasmine.createSpy('suggestListingVariations');
    createListingSpy = jasmine.createSpy('createListing').and.returnValue(of({
      success: true,
      listingId: 999111,
      url: 'https://www.etsy.com/listing/999111',
      state: 'draft',
      uploadedImages: 0,
      message: 'ok'
    }));
    uploadListingVideoWithProgressSpy = jasmine.createSpy('uploadListingVideoWithProgress').and.returnValue(of());
    searchMarketSpy = jasmine.createSpy('searchMarket').and.returnValue(of({
      total: 0,
      listings: [],
      kpis: { medianPrice: 0, freeShippingRatioPct: 0, opportunityScore: 0, topTags: [] }
    }));
    getFastCreatorDraftsSpy = jasmine.createSpy('getFastCreatorDrafts').and.returnValue(of([]));
    serverDraftDetails = new Map<string, FastCreatorDraftDetailDto>();
    getFastCreatorDraftsSpy.and.callFake(() => of(Array.from(serverDraftDetails.values()).map(({ draftJson: _draftJson, images: _images, ...summary }) => summary)));
    getFastCreatorDraftSpy = jasmine.createSpy('getFastCreatorDraft').and.returnValue(of({
      id: 'draft-test', name: 'Test listing', createdAtUtc: '', updatedAtUtc: '', draftJson: '{}', images: []
    }));
    getFastCreatorDraftSpy.and.callFake((id: string) => of(serverDraftDetails.get(id) || {
      id: 'draft-test', name: 'Test listing', createdAtUtc: '', updatedAtUtc: '', draftJson: '{}', images: []
    }));
    saveFastCreatorDraftSpy = jasmine.createSpy('saveFastCreatorDraft').and.callFake((id: string, request: SaveFastCreatorDraftRequestDto) => {
      const now = new Date().toISOString();
      const summary: FastCreatorDraftSummaryDto = { id, name: request.name, createdAtUtc: now, updatedAtUtc: now };
      serverDraftDetails.set(id, {
        ...summary,
        draftJson: request.draftJson,
        images: request.images.map(image => ({
          imageId: image.imageId,
          fileName: image.fileName,
          contentType: image.contentType,
          data: image.base64Data
        }))
      });
      return of(summary);
    });
    deleteFastCreatorDraftSpy = jasmine.createSpy('deleteFastCreatorDraft').and.callFake((id: string) => {
      serverDraftDetails.delete(id);
      return of(undefined);
    });

    const etsyApiStub = {
      activeShopId: signal('53236321'),
      exchangeRate: signal(50),
      getSellerTaxonomy: () => of({ results: [] }),
      getShippingProfiles: () => of({ results: [] }),
      getReadinessStates: () => of({ results: [] }),
      getReturnPolicies: () => of({ results: [] }),
      createReturnPolicy: jasmine.createSpy('createReturnPolicy').and.returnValue(of({})),
      createShippingProfile: createShippingProfileSpy = jasmine.createSpy('createShippingProfile').and.returnValue(of({
        shippingProfileId: 998877,
        title: 'TR-US 3-7d Free',
        minDeliveryDays: 3,
        maxDeliveryDays: 7,
        deliveryDaysDisplay: '3-7 iş günü teslimat',
        hasFreeShipping: true,
        originCountryIso: 'TR',
        primaryCostDisplay: 'Ücretsiz'
      })),
      createReadinessState: createReadinessStateSpy = jasmine.createSpy('createReadinessState').and.returnValue(of({
        readinessStateId: 776655,
        title: '2-4 iş günü · Siparişe Özel',
        readinessState: 'made_to_order',
        minProcessingTime: 2,
        maxProcessingTime: 4,
        processingTimeUnit: 'days'
      })),
      getCarrierQuotes: jasmine.createSpy('getCarrierQuotes').and.returnValue(of({ quotes: [] })),
      runVariationPricingAgent: runVariationPricingAgentSpy,
      suggestListingVariations: suggestListingVariationsSpy,
      createListing: createListingSpy,
      getShopActiveListings: jasmine.createSpy('getShopActiveListings').and.returnValue(of([])),
      uploadListingVideoWithProgress: uploadListingVideoWithProgressSpy,
      updateListingState: jasmine.createSpy('updateListingState').and.returnValue(of({})),
      searchMarket: searchMarketSpy,
      getFastCreatorDrafts: getFastCreatorDraftsSpy,
      getFastCreatorDraft: getFastCreatorDraftSpy,
      saveFastCreatorDraft: saveFastCreatorDraftSpy,
      deleteFastCreatorDraft: deleteFastCreatorDraftSpy
    };

    const aiServiceStub = {
      settings: settingsSignal,
      activeModelName: () => {
        const s = settingsSignal();
        return s.provider === 'DeepSeek' ? s.deepSeekModel : s.geminiModel;
      },
      activeProvider: () => settingsSignal().provider,
      activeBadgeTextClean: () => `${settingsSignal().provider} (${settingsSignal().deepSeekModel})`,
      activeBadgeText: () => settingsSignal().provider,
      activeBadgeClass: () => 'badge-deepseek',
      clonedListing: signal<ClonedMarketListing | null>(null),
      openAiSettingsModal: jasmine.createSpy('openAiSettingsModal'),
      getActiveApiKey: (override?: string) => {
        const s = settingsSignal();
        const p = override ?? s.provider;
        if (p === 'DeepSeek') return (s.deepSeekApiKey || '').trim();
        if (p === 'OpenAI') return (s.openAiApiKey || '').trim();
        if (p === 'Gemini') return (s.geminiApiKey || '').trim();
        if (p === 'Claude') return (s.claudeApiKey || '').trim();
        if (p === 'Grok') return (s.grokApiKey || '').trim();
        return '';
      }
    };

    const extensionBridgeStub = {
      isBridgeDetected: () => false,
      checkBridgeAvailable: async () => false,
      fetchListingVariationsViaExtension: async () => null
    };

    suggestTitleSpy = jasmine.createSpy('suggestTitle').and.returnValue(of({ value: '', isLive: false, provider: '', message: '' }));
    suggestDescriptionSpy = jasmine.createSpy('suggestDescription').and.returnValue(of({ value: {}, isLive: false, provider: '', message: '' }));
    generateCompleteListingSpy = jasmine.createSpy('generateCompleteListing').and.returnValue(of({
      title: 'Generated Listing Title',
      titleSuggestions: [],
      category: 'Home & Living > Lighting',
      tags: ['custom night light'],
      description: 'Generated description.',
      materials: 'PLA',
      summaryMessage: 'ok'
    }));

    const listingAiServiceStub = {
      suggestTitle: suggestTitleSpy,
      suggestCategoryMultimodal: jasmine.createSpy('suggestCategoryMultimodal').and.returnValue(of({})),
      suggestTags: jasmine.createSpy('suggestTags').and.returnValue(of({ value: [], isLive: false, provider: '', message: '' })),
      suggestAttributesAndPersonalization: jasmine.createSpy('suggestAttributesAndPersonalization').and.returnValue(of({
        attributes: [],
        personalizationQuestions: [],
        isPersonalizable: false,
        personalizationIsRequired: false,
        personalizationCharCountMax: 256,
        personalizationInstructions: '',
        reasoning: '',
        isLive: true,
        provider: 'DeepSeek',
        message: 'ok'
      })),
      suggestDescription: suggestDescriptionSpy,
      generateCompleteListing: generateCompleteListingSpy
    };

    await TestBed.configureTestingModule({
      imports: [FastCreatorComponent],
      providers: [
        provideTransloco({
          config: {
            availableLangs: ['en', 'tr'],
            defaultLang: 'en',
            reRenderOnLangChange: true,
            missingHandler: { logMissingKey: false }
          },
          loader: StubTranslocoLoader
        }),
        { provide: EtsyApiService, useValue: etsyApiStub },
        { provide: AiSettingsService, useValue: aiServiceStub },
        { provide: ExtensionBridgeService, useValue: extensionBridgeStub },
        { provide: EtsyListingAiService, useValue: listingAiServiceStub },
        { provide: Router, useValue: { navigate: jasmine.createSpy('navigate') } },
        { provide: ActivatedRoute, useValue: { queryParams: of({}), snapshot: { queryParams: {} } } }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(FastCreatorComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('only publishes accepted personalization suggestions and clears surcharge when required', () => {
    component.title = 'Custom engraved lamp';
    component.aiSuggestedPersonalizationQuestions = [{
      questionText: 'Add a custom name?',
      questionType: 'text_input',
      required: false,
      instructions: 'Enter a short name',
      maxAllowedCharacters: 40,
      options: [],
      addOnPrice: 0.29,
      reasoning: 'Names make each lamp personal.',
      addOnPriceReason: 'Additional engraving work.'
    }];

    component.publishListingToEtsy();

    expect(createListingSpy).toHaveBeenCalled();
    const submittedBeforeAcceptance = createListingSpy.calls.mostRecent().args[0] as CreateListingPayload;
    expect(submittedBeforeAcceptance.personalizationQuestions).toEqual([]);

    createListingSpy.calls.reset();
    component.title = 'Custom engraved lamp';
    component.aiSuggestedPersonalizationQuestions = [{
      questionText: 'Add a custom name?',
      questionType: 'text_input',
      required: false,
      instructions: 'Enter a short name',
      maxAllowedCharacters: 40,
      options: [],
      addOnPrice: 0.29,
      reasoning: 'Names make each lamp personal.',
      addOnPriceReason: 'Additional engraving work.'
    }];
    component.acceptAiPersonalizationSuggestion(0);
    component.personalizationQuestions[0].required = true;
    component.personalizationQuestions[0].addOnPrice = 0.29;
    component.onPersonalizationRequiredChanged(component.personalizationQuestions[0]);
    expect(component.personalizationQuestions[0].addOnPrice).toBeNull();

    component.publishListingToEtsy();

    const submittedAfterAcceptance = createListingSpy.calls.mostRecent().args[0] as CreateListingPayload;
    expect(submittedAfterAcceptance.personalizationQuestions).toEqual([jasmine.objectContaining({
      questionText: 'Add a custom name?',
      required: true,
      addOnPrice: null
    })]);
  });

  it('rejects invalid personalization and enforces the five-question maximum', () => {
    component.personalizationQuestions = Array.from({ length: 5 }, (_, index) => ({
      questionText: `Question ${index + 1}`,
      questionType: 'text_input' as const,
      required: false,
      instructions: null,
      maxAllowedCharacters: 128,
      options: [],
      addOnPrice: null
    }));
    component.addManualPersonalizationQuestion();
    expect(component.personalizationQuestions.length).toBe(5);
    expect(component.getPersonalizationValidationError()).toBeNull();

    component.personalizationQuestions[0].questionText = 'x'.repeat(46);
    expect(component.getPersonalizationValidationError()).toBeTruthy();
    component.personalizationQuestions[0].questionText = 'Question 1';
    component.personalizationQuestions[0].addOnPrice = 0.201;
    expect(component.getPersonalizationValidationError()).toBeTruthy();
    component.personalizationQuestions[0].addOnPrice = null;
    component.personalizationQuestions[0].questionText = 'x'.repeat(46);
    component.title = 'A valid title';
    component.publishListingToEtsy();
    expect(createListingSpy).not.toHaveBeenCalled();
  });

  afterEach(() => {
    fixture?.destroy();
    localStorage.clear();
  });

  it('saves listing fields and images to the account, starts a new one, and restores without publishing', async () => {
    component.title = 'Custom RC Dump Truck';
    component.description = 'A detailed remote-control construction truck listing.';
    component.galleryImages = [{
      id: 'local-image-1',
      url: 'data:image/png;base64,ZmFrZQ==',
      isCover: true,
      name: 'Truck photo'
    }];

    await component.saveDraftAndStartNew();

    const savedAfterNew = JSON.parse(localStorage.getItem('etsy_fast_creator_saved_drafts_v1') || '[]');
    expect(savedAfterNew.length).toBe(1);
    expect(savedAfterNew[0].draft.title).toBe('Custom RC Dump Truck');
    expect(savedAfterNew[0].draft.galleryImages[0].url).toBe('');
    expect(savedAfterNew[0].draft.galleryImages[0].serverImageId).toBe('local-image-1');
    expect(saveFastCreatorDraftSpy.calls.mostRecent().args[1].images[0].base64Data).toBe('ZmFrZQ==');
    expect(component.title).toBe('');
    expect(localStorage.getItem('etsy_fast_creator_draft_v1')).toBeNull();
    expect(createListingSpy).not.toHaveBeenCalled();

    component.title = 'Another listing';
    component.description = 'A second product listing to keep working on.';
    component.saveDraftToStorage();
    await component.loadSavedDraft(savedAfterNew[0].id);

    expect(component.title).toBe('Custom RC Dump Truck');
    expect(component.galleryImages[0].name).toBe('Truck photo');
    expect(component.galleryImages[0].url).toBe('data:image/png;base64,ZmFrZQ==');
    expect(component.savedDrafts.length).toBe(2);
    expect(createListingSpy).not.toHaveBeenCalled();

    component.title = 'Corrected RC Dump Truck';
    component.saveDraftToStorage();
    const savedAfterEdit = JSON.parse(localStorage.getItem('etsy_fast_creator_saved_drafts_v1') || '[]');
    expect(savedAfterEdit.find((draft: { id: string }) => draft.id === savedAfterNew[0].id).draft.title).toBe('Corrected RC Dump Truck');
    const activeDraftPointer = localStorage.getItem('etsy_fast_creator_draft_v1');
    expect(JSON.parse(activeDraftPointer || '{}').savedDraftId).toBe(savedAfterNew[0].id);

    component.resetForm();
    localStorage.setItem('etsy_fast_creator_draft_v1', activeDraftPointer || '');
    expect(component.loadDraftFromStorage()).toBeTrue();
    expect(component.title).toBe('Corrected RC Dump Truck');
  });

  it('loads a saved listing with a compact pointer when its full snapshot exceeds autosave quota', async () => {
    component.title = 'Large-image listing';
    component.galleryImages = [{
      id: 'large-local-image',
      url: `data:image/png;base64,${'a'.repeat(2048)}`,
      isCover: true,
      name: 'Large photo'
    }];
    await component.saveDraftAndStartNew();
    const savedDrafts = JSON.parse(localStorage.getItem('etsy_fast_creator_saved_drafts_v1') || '[]');

    component.title = 'Current unsaved listing';
    component.saveDraftToStorage();

    const originalSetItem = localStorage.setItem.bind(localStorage);
    spyOn(localStorage, 'setItem').and.callFake((key: string, value: string) => {
      if (key === 'etsy_fast_creator_draft_v1' && value.length > 1024) {
        throw new DOMException('Quota exceeded', 'QuotaExceededError');
      }
      originalSetItem(key, value);
    });

    await component.loadSavedDraft(savedDrafts[0].id);

    expect(component.title).toBe('Large-image listing');
    expect(component.galleryImages[0].name).toBe('Large photo');
    expect(JSON.parse(localStorage.getItem('etsy_fast_creator_draft_v1') || '{}').savedDraftId).toBe(savedDrafts[0].id);
    expect(component.draftStorageError).toBe('');
  });

  it('migrates a legacy browser draft and its image bytes after the account list loads', async () => {
    component.title = 'Legacy local listing';
    component.galleryImages = [{
      id: 'legacy-image-1',
      url: 'data:image/png;base64,ZmFrZQ==',
      isCover: true,
      name: 'Legacy photo'
    }];
    component.saveDraftToStorage();
    const legacyDraft = JSON.parse(localStorage.getItem('etsy_fast_creator_draft_v1') || '{}');
    legacyDraft.savedDraftId = 'legacy-draft-1';
    localStorage.setItem('etsy_fast_creator_saved_drafts_v1', JSON.stringify([{
      id: 'legacy-draft-1',
      name: 'Legacy local listing',
      savedAt: legacyDraft.savedAt,
      draft: legacyDraft
    }]));

    component.toggleSavedDraftsPanel();
    await new Promise(resolve => setTimeout(resolve, 0));

    expect(saveFastCreatorDraftSpy).toHaveBeenCalled();
    expect(saveFastCreatorDraftSpy.calls.mostRecent().args[1].images[0].base64Data).toBe('ZmFrZQ==');
    const migratedDrafts = JSON.parse(localStorage.getItem('etsy_fast_creator_saved_drafts_v1') || '[]');
    expect(migratedDrafts[0].draft.galleryImages[0].url).toBe('');
    expect(component.savedDrafts[0].id).toBe('legacy-draft-1');
  });

  it('keeps the form intact when a database draft save fails', async () => {
    component.title = 'Unsaved listing';
    component.galleryImages = [{
      id: 'offline-image',
      url: 'data:image/png;base64,ZmFrZQ==',
      isCover: true,
      name: 'Photo'
    }];
    saveFastCreatorDraftSpy.and.returnValue(throwError(() => new Error('offline')));

    await component.saveDraftAndStartNew();

    expect(component.title).toBe('Unsaved listing');
    expect(component.galleryImages[0].url).toBe('data:image/png;base64,ZmFrZQ==');
    expect(component.draftStorageError).toContain('offline');
  });

  it('formats the existing description without losing details and keeps an original backup', () => {
    const original = 'Handmade from cedar. Measures 18 cm. Includes a 2.5 cm stand. Ships in 2–3 days.';
    component.description = original;

    component.applyDescriptionTemplate();

    expect(component.description).toBe('Handmade from cedar. Measures 18 cm.\n\nIncludes a 2.5 cm stand. Ships in 2–3 days.');
    expect(component.originalNotesBackup).toBe(original);
    expect(component.hasBackupNotes).toBeTrue();
  });

  it('does not generate a generic description when there is no existing content to format', () => {
    component.description = '';
    component.title = 'Cedar Desk Organizer';

    component.applyDescriptionTemplate();

    expect(component.description).toBe('');
    expect(component.originalNotesBackup).toBeFalsy();
  });

  it('keeps an AI-selected follow-up while suppressing only an exact previously answered question', () => {
    const answeredQuestion = 'Is the light source LED?';
    const followUpQuestion = 'Is the LED powered by USB or a battery?';
    component.title = 'LED Night Lamp';
    component.sellerNotes = `• ${answeredQuestion} -> Yes`;
    suggestDescriptionSpy.and.returnValues(
      of({
        value: 'The 18 cm LED lamp has manually operated lighting and includes a display stand.',
        isLive: true,
        provider: 'DeepSeek',
        message: 'ok',
        sellerQuestions: [answeredQuestion, followUpQuestion],
        riskWarnings: [`Missing Customer Info: ${answeredQuestion}`, `Missing Customer Info: ${followUpQuestion}`]
      }),
      of({
        value: 'The 18 cm LED lamp is powered by a USB cable and includes a display stand.',
        isLive: true,
        provider: 'DeepSeek',
        message: 'ok',
        sellerQuestions: [],
        riskWarnings: []
      })
    );

    component.suggestAiDescription();

    expect(component.aiQuestionItems).toEqual([{ question: followUpQuestion, answer: '' }]);
    expect(component.prePublishScore.pillars.find(pillar => pillar.key === 'clarity')?.score).toBe(17);

    component.aiQuestionItems[0].answer = 'USB cable';
    component.applyQuestionAnswersAndRegenerate();

    expect(component.sellerNotes).toContain(`• ${followUpQuestion} -> USB cable`);
    expect(component.aiQuestionItems).toEqual([]);
    expect(component.prePublishScore.pillars.find(pillar => pillar.key === 'clarity')?.score).toBe(20);
  });

  it('runAiPricingAgent keeps single-product mode and never adds variations when enableVariations is false', () => {
    runVariationPricingAgentSpy.and.returnValue(of(buildSingleProductPricingResult(29.9)));

    component.title = 'Minimalist Wooden Candle Holder';
    component.enableVariations = false;
    component.varValues1 = 'Old Value Should Be Ignored';
    component.enableVar2 = true;
    component.varValues2 = 'Red, Blue';

    component.runAiPricingAgent();

    expect(runVariationPricingAgentSpy).toHaveBeenCalledTimes(1);
    const reqArg = runVariationPricingAgentSpy.calls.mostRecent().args[0] as VariationPricingAgentRequestDto;
    expect(reqArg.enableVariations).toBeFalse();
    expect(reqArg.variationValues1).toBe('');
    expect(reqArg.existingVariations).toEqual([]);

    expect(component.enableVariations).toBeFalse();
    expect(component.variationRows.length).toBe(0);
    expect(component.priceUsd).toBe(29.9);
  });

  it('hasPricingVariations ignores whitespace/comma-only input and detects Group 2-only variations', () => {
    component.enableVariations = true;
    component.variationRows = [];
    component.varValues1 = ' , , ';
    component.enableVar2 = false;
    component.varValues2 = '';
    expect(component.hasPricingVariations).toBeFalse();

    component.enableVar2 = true;
    component.varValues2 = 'Black, White';
    expect(component.hasPricingVariations).toBeTrue();
  });

  it('suggestAiVariations sends product metadata + active DeepSeek key and renders Turkish AI summary', () => {
    const mockResult: SuggestListingVariationsResultDto = {
      usedAi: true,
      provider: 'DeepSeek',
      model: 'DeepSeek-V4-Flash',
      analysisSummary: 'Başlıktaki seramik kupa kapasitesi (11oz/15oz) ve açıklamadaki renkler analiz edildi.',
      warningMessage: null,
      suggestedVariations: [
        { name: 'Capacity', values: ['11 oz', '15 oz'], reason: 'Kupa hacim seçeneği' },
        { name: 'Glaze Color', values: ['Sage Green', 'Warm Cream'], reason: 'Sır rengi' }
      ],
      suggestedOfferings: [
        { key: '11 oz / Sage Green', price: 24.9, quantity: 5, active: true },
        { key: '11 oz / Warm Cream', price: 24.9, quantity: 5, active: true },
        { key: '15 oz / Sage Green', price: 28.9, quantity: 5, active: true },
        { key: '15 oz / Warm Cream', price: 28.9, quantity: 5, active: true }
      ]
    };
    suggestListingVariationsSpy.and.returnValue(of(mockResult));

    component.title = 'Botanical Handmade Ceramic Coffee Mug';
    component.description = '11oz and 15oz stoneware tea cup in sage green and warm cream.';
    component.selectedCategory = 'Home & Living > Drinkware > Mugs';
    component.tags = ['ceramic mug', 'handmade mug'];
    component.materials = 'Stoneware Clay, Lead-Free Glaze';
    component.priceUsd = 24.9;

    component.suggestAiVariations();

    expect(suggestListingVariationsSpy).toHaveBeenCalledTimes(1);
    const reqArg = suggestListingVariationsSpy.calls.mostRecent().args[0] as SuggestListingVariationsRequestDto;
    expect(reqArg.title).toContain('Ceramic Coffee Mug');
    expect(reqArg.description).toContain('11oz and 15oz');
    expect(reqArg.category).toContain('Mugs');
    expect(reqArg.tags).toEqual(['ceramic mug', 'handmade mug']);
    expect(reqArg.materials).toEqual(['Stoneware Clay', 'Lead Free Glaze']);
    expect(reqArg.provider).toBe('DeepSeek');
    expect(reqArg.apiKey).toBe('sk-ds-test-key');

    expect(component.enableVariations).toBeTrue();
    expect(component.enableVar2).toBeTrue();
    expect(component.varType1).toBe('Capacity');
    expect(component.varValues1).toBe('11 oz, 15 oz');
    expect(component.varType2).toBe('Glaze Color');
    expect(component.variationRows.length).toBe(4);
    expect(component.variationAiAnalysis?.usedAi).toBeTrue();
    expect(component.variationAiAnalysis?.summary).toContain('11oz/15oz');
  });

  it('removeVariationGroup(1) promotes Group 2 to Group 1 when Group 2 has options', () => {
    component.enableVariations = true;
    component.varType1 = 'Size';
    component.varValues1 = 'Small, Large';
    component.enableVar2 = true;
    component.varType2 = 'Finish';
    component.varValues2 = 'Matte Black, Warm White';
    component.rebuildVariationGrid();

    component.removeVariationGroup(1);

    expect(component.enableVariations).toBeTrue();
    expect(component.varType1).toBe('Finish');
    expect(component.varValues1).toBe('Matte Black, Warm White');
    expect(component.enableVar2).toBeFalse();
    expect(component.varValues2).toBe('');
    expect(component.variationRows.map(r => r.key)).toEqual(['Matte Black', 'Warm White']);
  });

  it('removeVariationGroup(1) regression: does NOT promote empty Group 2 even with default varType2', () => {
    component.enableVariations = true;
    component.varType1 = 'Boyut / Size';
    component.varValues1 = 'Small, Large';
    component.enableVar2 = true;
    component.varType2 = 'Renk / Color';
    component.varValues2 = '';
    component.priceUsd = 27.5;
    component.rebuildVariationGrid();

    component.removeVariationGroup(1);

    expect(component.enableVariations).toBeFalse();
    expect(component.enableVar2).toBeFalse();
    expect(component.varValues1).toBe('');
    expect(component.variationRows.length).toBe(0);
    expect(component.priceUsd).toBe(27.5);
  });

  it('removeVariationOption regression: removes target option cleanly when raw input has duplicates', () => {
    component.enableVariations = true;
    component.varType1 = 'Size';
    component.varValues1 = 'Small, small, Large';
    component.rebuildVariationGrid();

    // varOptions1 deduplicates to ['Small', 'Large']; index 1 is 'Large'
    expect(component.varOptions1).toEqual(['Small', 'Large']);
    component.removeVariationOption(1, 1);

    expect(component.varOptions1).toEqual(['Small']);
    expect(component.variationRows.map(r => r.key)).toEqual(['Small']);

    // Removing the last remaining option removes Group 1 cleanly
    component.removeVariationOption(1, 0);
    expect(component.enableVariations).toBeFalse();
    expect(component.variationRows.length).toBe(0);
  });

  it('removeVariationRow handles 1-group & 2-group exclusions and marks excluded 2-group rows active: false on publish', () => {
    // 1-group removal
    component.enableVariations = true;
    component.varType1 = 'Size';
    component.varValues1 = 'Small, Medium, Large';
    component.enableVar2 = false;
    component.rebuildVariationGrid();
    expect(component.variationRows.map(r => r.key)).toEqual(['Small', 'Medium', 'Large']);

    component.removeVariationRow(0);
    expect(component.varOptions1).toEqual(['Medium', 'Large']);
    expect(component.variationRows.map(r => r.key)).toEqual(['Medium', 'Large']);

    // 2-group removal + persistence across rebuildVariationGrid + publish payload
    component.title = 'Handcrafted Oak Lamp';
    component.description = 'Minimalist oak table lamp in two sizes and finishes.';
    component.priceUsd = 45;
    component.varType1 = 'Size';
    component.varValues1 = 'Small, Large';
    component.enableVar2 = true;
    component.varType2 = 'Color';
    component.varValues2 = 'Black, White';
    component.excludedVariationKeys = [];
    component.rebuildVariationGrid();
    expect(component.variationRows.length).toBe(4);

    // Remove first row ('Small / Black')
    component.removeVariationRow(0);
    expect(component.variationRows.map(r => r.key)).toEqual([
      'Small / White',
      'Large / Black',
      'Large / White'
    ]);
    expect(component.excludedVariationKeys).toEqual(['small / black']);

    // Exclusion survives rebuildVariationGrid()
    component.rebuildVariationGrid();
    expect(component.variationRows.length).toBe(3);

    // Publish syncs excluded 2-group combination as active: false for Etsy compliance
    component.publishListingToEtsy();
    expect(createListingSpy).toHaveBeenCalledTimes(1);
    const payload = createListingSpy.calls.mostRecent().args[0] as CreateListingPayload;
    const inactiveExcluded = payload.variations?.find(v => v.key === 'Small / Black');
    const activeRemaining = payload.variations?.filter(v => v.active !== false) ?? [];

    expect(inactiveExcluded).toBeDefined();
    expect(inactiveExcluded?.active).toBeFalse();
    expect(activeRemaining.length).toBe(3);
  });

  it('onVariationsToggled clears stale non-warning AI analysis when unchecked while keeping error warnings', () => {
    component.enableVariations = true;
    component.variationAiAnalysis = {
      provider: 'DeepSeek',
      model: 'DeepSeek-V4-Flash',
      usedAi: true,
      summary: 'Ürüne özel öneri',
      warning: null
    };

    component.enableVariations = false;
    component.onVariationsToggled();
    expect(component.variationAiAnalysis).toBeNull();

    component.enableVariations = true;
    component.variationAiAnalysis = {
      provider: 'DeepSeek',
      model: 'DeepSeek-V4-Flash',
      usedAi: false,
      summary: '',
      warning: 'API anahtarı bulunamadı'
    };

    component.enableVariations = false;
    component.onVariationsToggled();
    expect(component.variationAiAnalysis?.warning).toBe('API anahtarı bulunamadı');
  });

  it('publishListingToEtsy matches active row quantity on excluded 2-group inactive rows', () => {
    component.title = 'Handcrafted Oak Lamp';
    component.description = 'Minimalist oak table lamp in two sizes and finishes.';
    component.priceUsd = 45;
    component.enableVariations = true;
    component.varType1 = 'Size';
    component.varValues1 = 'Small, Large';
    component.enableVar2 = true;
    component.varType2 = 'Color';
    component.varValues2 = 'Black, White';
    component.excludedVariationKeys = [];
    component.rebuildVariationGrid();

    component.variationRows.forEach(r => (r.quantity = 5));
    component.removeVariationRow(0); // Exclude 'Small / Black'

    component.publishListingToEtsy();
    expect(createListingSpy).toHaveBeenCalled();
    const payload = createListingSpy.calls.mostRecent().args[0] as CreateListingPayload;
    const inactiveExcluded = payload.variations?.find(v => v.key === 'Small / Black');

    expect(inactiveExcluded?.active).toBeFalse();
    expect(inactiveExcluded?.quantity).toBe(5);
  });

  it('manages side competitor flyout panel state and Escape close order cleanly', () => {
    component.isShippingDrawerOpen = true;
    component.pricingAgentResult = {
      ...buildSingleProductPricingResult(29.9),
      searchKeywordUsed: 'thinking alien',
      marketBenchmark: {
        sourceModule: 'Pazar Araştırması Modülü (Etsy API v3)',
        competitorCount: 2,
        minPriceUsd: 18,
        medianPriceUsd: 24,
        averagePriceUsd: 24,
        p75PriceUsd: 29,
        maxPriceUsd: 30,
        freeShippingRatioPct: 50,
        usedLiveMarketData: true,
        topCompetitors: [],
        scannedCompetitors: [
          {
            listingId: 1,
            title: 'Thinking Alien Resin Figurine',
            priceUsd: 24.9,
            shopName: 'AlienShop',
            shopSales: 300,
            hasFreeShipping: true,
            estimatedMonthlySales: 20
          }
        ]
      }
    };

    expect(component.scannedCompetitorsCount).toBe(1);
    component.toggleCompetitorPanel();
    expect(component.isCompetitorPanelOpen).toBeTrue();

    // First Escape closes only the competitor flyout panel
    component.onEscapeKey();
    expect(component.isCompetitorPanelOpen).toBeFalse();
    expect(component.isShippingDrawerOpen).toBeTrue();

    // Second Escape closes the main shipping drawer
    component.onEscapeKey();
    expect(component.isShippingDrawerOpen).toBeFalse();

    // Closing the main shipping drawer also closes an open competitor panel
    component.isShippingDrawerOpen = true;
    component.isCompetitorPanelOpen = true;
    component.closeShippingDrawer();
    expect(component.isShippingDrawerOpen).toBeFalse();
    expect(component.isCompetitorPanelOpen).toBeFalse();
  });

  it('rescanPricingWithKeyword forwards customSearchKeyword to pricing agent request', () => {
    runVariationPricingAgentSpy.and.returnValue(of({
      ...buildSingleProductPricingResult(32.9),
      searchKeywordUsed: 'thinking alien figurine'
    }));

    component.title = 'Thinking Alien Desk Statue';
    component.enableVariations = false;

    component.rescanPricingWithKeyword('  thinking alien figurine  ');

    expect(runVariationPricingAgentSpy).toHaveBeenCalledTimes(1);
    const reqArg = runVariationPricingAgentSpy.calls.mostRecent().args[0] as VariationPricingAgentRequestDto;
    expect(reqArg.customSearchKeyword).toBe('thinking alien figurine');
    expect(component.agentCustomSearchKeyword).toBe('thinking alien figurine');
  });

  it('publishes listing then streams stagedVideo in step 2 with live progress and clears pendingRetryVideo on success', () => {
    const progress$ = new Subject<HttpEvent<any>>();
    uploadListingVideoWithProgressSpy.and.returnValue(progress$.asObservable());
    createListingSpy.and.returnValue(of({
      success: true,
      listingId: 777001,
      url: 'https://www.etsy.com/listing/777001',
      state: 'active',
      uploadedImages: 2,
      message: 'ok',
      attributesUpdatedCount: 4
    }));

    const staged: StagedListingVideo = {
      file: new Blob(['1234567890'], { type: 'video/mp4' }),
      fileName: 'showcase.mp4',
      sizeBytes: 1000,
      durationSec: 9.5,
      width: 1080,
      height: 1080,
      mimeType: 'video/mp4',
      isTrimmed: false
    };

    component.title = 'Custom Cosmic Astronaut Night Light';
    component.isLivePublish = true;
    component.stagedVideo = staged;
    component.galleryImages = [
      { id: '1', url: 'https://i.etsystatic.com/a.jpg', isCover: true, name: 'a.jpg' },
      { id: '2', url: 'https://i.etsystatic.com/b.jpg', isCover: false, name: 'b.jpg' },
      { id: '3', url: 'https://i.etsystatic.com/c.jpg', isCover: false, name: 'c.jpg' }
    ];

    component.publishListingToEtsy();

    expect(createListingSpy).toHaveBeenCalledTimes(1);
    expect(uploadListingVideoWithProgressSpy).toHaveBeenCalledWith(777001, staged.file, 'showcase.mp4');
    // resetForm cleared form video while modal retains retry reference until completed
    expect(component.stagedVideo).toBeNull();
    expect(component.isUploadingVideo).toBeTrue();
    expect(component.createdListingResult?.uploadedImages).toBe(2);
    expect(component.createdListingResult?.attributesUpdatedCount).toBe(4);
    expect(component.createdListingResult?.videoStatus).toBe('uploading');

    progress$.next({ type: HttpEventType.UploadProgress, loaded: 500, total: 1000 } as HttpEvent<any>);
    expect(component.createdListingResult?.videoProgress).toBe(50);

    progress$.next(new HttpResponse({
      body: { videoId: 888999, listingId: 777001, width: 1080, height: 1080, thumbnailUrl: '', videoUrl: '', videoState: 'active' }
    }));
    progress$.complete();

    expect(component.isUploadingVideo).toBeFalse();
    expect(component.pendingRetryVideo).toBeNull();
    expect(component.createdListingResult?.videoStatus).toBe('uploaded');
    expect(component.createdListingResult?.videoProgress).toBe(100);
    expect(component.createdListingResult?.uploadedVideo?.videoId).toBe(888999);
  });

  it('preserves pendingRetryVideo on upload failure and recovers cleanly via retryPendingVideoUpload', () => {
    uploadListingVideoWithProgressSpy.and.returnValue(
      throwError(() => ({ error: { message: 'Temporary 502 Gateway Error' } }))
    );
    createListingSpy.and.returnValue(of({
      success: true,
      listingId: 777002,
      url: 'https://www.etsy.com/listing/777002',
      state: 'draft',
      uploadedImages: 1,
      message: 'ok',
      attributesWarning: 'Property #513 rejected by Etsy'
    }));

    const staged: StagedListingVideo = {
      file: new Blob(['video-bytes'], { type: 'video/mp4' }),
      fileName: 'retry-clip.mp4',
      sizeBytes: 1024,
      durationSec: 12.0,
      width: 1080,
      height: 1080,
      mimeType: 'video/mp4',
      isTrimmed: true,
      trimRange: { startSec: 2, endSec: 14 }
    };

    component.title = 'Artisan Lamp With Video';
    component.stagedVideo = staged;
    component.publishListingToEtsy();

    expect(component.isUploadingVideo).toBeFalse();
    expect(component.createdListingResult?.videoStatus).toBe('error');
    expect(component.createdListingResult?.videoError).toContain('Temporary 502 Gateway Error');
    expect(component.createdListingResult?.attributesWarning).toBe('Property #513 rejected by Etsy');
    expect(component.pendingRetryVideo).toBe(staged);

    // Retry succeeds on second attempt
    const retry$ = new Subject<HttpEvent<any>>();
    uploadListingVideoWithProgressSpy.and.returnValue(retry$.asObservable());
    component.retryPendingVideoUpload();
    expect(component.isUploadingVideo).toBeTrue();
    expect(component.createdListingResult?.videoStatus).toBe('uploading');

    retry$.next(new HttpResponse({
      body: { videoId: 334455, listingId: 777002, width: 1080, height: 1080, thumbnailUrl: '', videoUrl: '', videoState: 'active' }
    }));
    retry$.complete();

    expect(component.isUploadingVideo).toBeFalse();
    expect(component.createdListingResult?.videoStatus).toBe('uploaded');
    expect(component.createdListingResult?.uploadedVideo?.videoId).toBe(334455);
    expect(component.pendingRetryVideo).toBeNull();
  });

  function buildMarketItem(overrides: Partial<MarketListingItemDto> & { id: number; title: string }): MarketListingItemDto {
    return {
      listingRank: 1,
      priceUsd: 25,
      currency: 'USD',
      shopName: 'MockShopOne',
      shopSales: 250,
      shopUrl: 'https://www.etsy.com/shop/MockShopOne',
      listingUrl: `https://www.etsy.com/listing/${overrides.id}`,
      favorites: 40,
      views: 300,
      seoScore: 90,
      marketScore: 85,
      estimatedMonthlySales: 18,
      estimatedMonthlyRevenue: 450,
      salesVelocity: 'fast',
      conversionRateEst: 3.2,
      isBestseller: false,
      hasFreeShipping: true,
      tags: ['astronaut lamp', 'space night light'],
      materials: ['PLA'],
      imageUrl: 'https://i.etsystatic.com/full.jpg',
      thumbnailUrl: 'https://i.etsystatic.com/thumb.jpg',
      imageUrls: ['https://i.etsystatic.com/full.jpg'],
      description: 'Size 18 cm with USB stand included, great birthday gift for kids.',
      reviewCount: 45,
      reviewAverage: 4.9,
      quantity: 10,
      isDigital: false,
      listingType: 'physical',
      ...overrides
    };
  }

  function buildMarketSearchResponse(keyword: string, listings: MarketListingItemDto[]): MarketSearchResponseDto {
    const first = listings[0];
    return {
      keyword,
      total: listings.length,
      kpis: {
        totalListings: listings.length,
        averagePrice: first?.priceUsd ?? 0,
        medianPrice: first?.priceUsd ?? 0,
        minPrice: first?.priceUsd ?? 0,
        maxPrice: listings[listings.length - 1]?.priceUsd ?? 0,
        currency: 'USD',
        averageFavorites: first?.favorites ?? 0,
        averageViews: first?.views ?? 0,
        topShopName: first?.shopName ?? '',
        topShopSales: first?.shopSales ?? 0,
        freeShippingRatioPct: 100,
        opportunityScore: 76,
        totalEstimatedMarketRevenue: 900,
        averageEstimatedMonthlySales: 18,
        topSellerMonthlyRevenue: 450,
        topTags: []
      },
      listings
    };
  }

  it('refreshes stale competitor snapshot when product title changes from Astronaut Lamp to Dragon Bookend', () => {
    searchMarketSpy.and.callFake((keyword: string) => {
      if (keyword.includes('dragon')) {
        return of(buildMarketSearchResponse(keyword, [
          buildMarketItem({
            id: 201,
            title: 'Dragon Bookend Gothic Fantasy Bookshelf Decor',
            shopName: 'DragonForge',
            priceUsd: 42,
            tags: ['dragon bookend', 'fantasy bookshelf']
          })
        ]));
      }
      return of(buildMarketSearchResponse(keyword, [
        buildMarketItem({
          id: 101,
          title: 'Astronaut Lamp Custom Space Night Light',
          shopName: 'AstroStudio',
          priceUsd: 28,
          tags: ['astronaut lamp', 'space night light']
        })
      ]));
    });

    suggestTitleSpy.and.callFake((ctx: any) => of({
      value: ctx.input,
      isLive: true,
      provider: 'DeepSeek',
      message: 'ok'
    }));

    component.title = 'Astronaut Lamp';
    component.suggestAiTitle();

    expect(searchMarketSpy).toHaveBeenCalledTimes(1);
    expect(searchMarketSpy.calls.mostRecent().args[0]).toBe('astronaut lamp');
    expect(component.competitorSnapshot?.searchKeyword).toBe('astronaut lamp');
    expect(suggestTitleSpy.calls.mostRecent().args[0].competitorIntel.searchKeyword).toBe('astronaut lamp');

    // Same title reuses cached non-stale snapshot without another searchMarket call
    component.suggestAiTitle();
    expect(searchMarketSpy).toHaveBeenCalledTimes(1);

    // Changing title invalidates the stale Astronaut Lamp snapshot and fetches Dragon Bookend
    component.title = 'Dragon Bookend';
    component.suggestAiTitle();

    expect(searchMarketSpy).toHaveBeenCalledTimes(2);
    expect(searchMarketSpy.calls.mostRecent().args[0]).toBe('dragon bookend');
    expect(component.competitorSnapshot?.searchKeyword).toBe('dragon bookend');
    const secondIntel = suggestTitleSpy.calls.mostRecent().args[0].competitorIntel;
    expect(secondIntel.searchKeyword).toBe('dragon bookend');
    expect(secondIntel.provenLeaderTags.some((t: { tag: string }) => t.tag === 'dragon bookend')).toBeTrue();
    expect(secondIntel.provenLeaderTags.some((t: { tag: string }) => t.tag === 'astronaut lamp')).toBeFalse();
  });

  it('onToggleExcludeCompetitor and onTogglePinCompetitor immediately recalculate medianPriceUsd and topTags', () => {
    const intelSvc = TestBed.inject(CompetitorSeoIntelligenceService);
    const baseRow = (partial: Partial<CompetitorIntelRow> & { listingId: number; title: string }): CompetitorIntelRow => ({
      shopName: 'ShopA',
      priceUsd: 20,
      estimatedMonthlySales: 10,
      estimatedMonthlyRevenue: 200,
      favorites: 15,
      views: 100,
      isBestseller: false,
      hasFreeShipping: true,
      tags: [],
      materials: ['PLA'],
      descriptionSnippet: '',
      imageUrl: 'https://i.etsystatic.com/a.jpg',
      thumbnailUrl: 'https://i.etsystatic.com/a.jpg',
      listingUrl: `https://www.etsy.com/listing/${partial.listingId}`,
      seoScore: 85,
      marketScore: 80,
      pinned: false,
      excluded: false,
      isDigital: false,
      isPriceOutlier: false,
      source: 'market_search',
      ...partial
    });

    const initial: CompetitorMarketSnapshot = intelSvc.recalculateSnapshot({
      searchKeyword: 'desk lamp',
      rows: [
        baseRow({ listingId: 1, title: 'Mini Desk Lamp', priceUsd: 20, estimatedMonthlySales: 12, tags: ['mini desk lamp', 'wood light'] }),
        baseRow({ listingId: 2, title: 'Warm Desk Lamp', priceUsd: 30, estimatedMonthlySales: 15, tags: ['mini desk lamp', 'warm bedside light'] }),
        baseRow({ listingId: 3, title: 'Luxury Dragon Statue Lamp', priceUsd: 90, estimatedMonthlySales: 80, tags: ['dragon statue', 'luxury lamp'] })
      ],
      kpis: null,
      topTags: [],
      leaderTags: [],
      opportunityTags: [],
      minPriceUsd: 0,
      p25PriceUsd: 0,
      medianPriceUsd: 0,
      p75PriceUsd: 0,
      maxPriceUsd: 0,
      averageMonthlySales: 0,
      freeShippingRatioPct: 100,
      opportunityScore: 70,
      promptPreviewBlock: '',
      fetchedAtIso: new Date().toISOString()
    });

    component.competitorSnapshot = initial;
    expect(component.competitorSnapshot.medianPriceUsd).toBe(30);
    expect(component.competitorSnapshot.topTags.some(t => t.tag === 'dragon statue')).toBeTrue();

    // Excluding listing #3 immediately drops its price and tags from recalculated KPIs
    component.onToggleExcludeCompetitor(3);
    expect(component.competitorSnapshot.medianPriceUsd).toBe(25);
    expect(component.competitorSnapshot.topTags.some(t => t.tag === 'dragon statue')).toBeFalse();
    expect(component.competitorSnapshot.promptPreviewBlock).not.toContain('Luxury Dragon Statue Lamp');

    // Pinning listing #2 moves it first and boosts its tags & promptPreviewBlock
    const weightBeforePin = component.competitorSnapshot.topTags.find(t => t.tag === 'warm bedside light')?.weightedScore ?? 0;
    component.onTogglePinCompetitor(2);
    expect(component.competitorSnapshot.rows[0].listingId).toBe(2);
    expect(component.competitorSnapshot.rows[0].pinned).toBeTrue();
    const weightAfterPin = component.competitorSnapshot.topTags.find(t => t.tag === 'warm bedside light')?.weightedScore ?? 0;
    expect(weightAfterPin).toBeGreaterThan(weightBeforePin);
    expect(component.competitorSnapshot.promptPreviewBlock).toContain('[PINNED BENCHMARK]');
  });

  it('onBulkFillCompetitorTags respects 13-tag Etsy cap and deduplicates existing tags', () => {
    component.tags = Array.from({ length: 10 }, (_, idx) => `existing tag ${idx + 1}`);

    component.onBulkFillCompetitorTags([
      'Existing Tag 1',
      '  astronaut lamp  ',
      'ASTRONAUT LAMP',
      'this tag exceeds twenty characters limit',
      'space night light',
      'kids room lamp',
      'extra overflow tag'
    ]);

    expect(component.tags.length).toBe(13);
    expect(component.tags).toEqual([
      ...Array.from({ length: 10 }, (_, idx) => `existing tag ${idx + 1}`),
      'astronaut lamp',
      'space night light',
      'kids room lamp'
    ]);
    expect(localStorage.getItem('etsy_fast_creator_draft_v1')).toBeTruthy();

    // Calling again when at 13 tags does not exceed 13
    component.onBulkFillCompetitorTags(['one more tag']);
    expect(component.tags.length).toBe(13);
  });

  it('auto-prefetches live competitors via cached fetch when opening competitor drawer with an existing title', () => {
    searchMarketSpy.and.returnValue(of(buildMarketSearchResponse('astronaut night light', [
      buildMarketItem({
        id: 501,
        title: 'Astronaut Night Light Custom Space Gift',
        priceUsd: 34,
        tags: ['astronaut night', 'space gift']
      })
    ])));

    component.title = 'Astronaut Night Light';
    component.competitorSnapshot = null;
    component.competitorSearchKeyword = '';
    component.isShippingDrawerOpen = true;

    component.onCompetitorAiDrawerToggle(true);

    expect(component.isCompetitorAiDrawerOpen).toBeTrue();
    expect(component.isShippingDrawerOpen).toBeFalse();
    expect(component.competitorSearchKeyword).toBe('astronaut night light');
    expect(searchMarketSpy).toHaveBeenCalledTimes(1);
    expect(searchMarketSpy).toHaveBeenCalledWith('astronaut night light', 25, 'market_score');
    const fetchedSnap = component.competitorSnapshot as CompetitorMarketSnapshot | null;
    expect(fetchedSnap?.rows.length).toBe(1);
    expect(component.recentCompetitorQueries).toContain('astronaut night light');

    // Re-opening or changing options reuses cache when forceRefresh=false with same options, and fetches new limit when changed
    component.onCompetitorScanOptionsChange({ limit: 50, sortBy: 'estimated_sales', excludeDigital: false });
    expect(component.competitorScanLimit).toBe(50);
    expect(component.competitorScanSortBy).toBe('estimated_sales');
    expect(component.competitorExcludeDigital).toBeFalse();
    expect(searchMarketSpy).toHaveBeenCalledWith('astronaut night light', 50, 'estimated_sales');

    component.onClearRecentCompetitorQueries();
    expect(component.recentCompetitorQueries).toEqual([]);
  });

  it('wires manual search flag reset, suggested queries, and Generate with These Competitors CTA cleanly', () => {
    component.title = 'Astronaut Night Light';
    expect(component.competitorSuggestedQueries.length).toBeGreaterThan(0);

    component.onCompetitorSearchKeywordChange('custom galaxy lamp');
    expect(component.competitorSearchManuallyEdited).toBeTrue();

    component.isCompetitorAiDrawerOpen = true;
    component.onGenerateWithCompetitors();
    expect(component.isCompetitorAiDrawerOpen).toBeFalse();
    expect(generateCompleteListingSpy).toHaveBeenCalledTimes(1);

    component.resetForm();
    expect(component.competitorSearchManuallyEdited).toBeFalse();
    expect(component.competitorSearchKeyword).toBe('');
    expect(component.competitorSnapshot).toBeNull();
  });

  it('maps Turkish titles like maske, kask, and saat to matching Etsy taxonomy shortlist candidates', () => {
    const trMap = (component as any).TR_TO_EN_TAXONOMY_MAP as Record<string, string[]>;
    const taxonomy = [
      { id: 2012, name: 'Desk Lamps', path: 'Home & Living > Lighting > Lamps, Shades & Bases > Lamps > Desk Lamps' },
      { id: 101, name: 'Costume Masks', path: 'Clothing > Costumes > Costume Accessories > Costume Masks' },
      { id: 102, name: 'Face Masks', path: 'Accessories > Costume Accessories > Masks > Face Masks' },
      { id: 103, name: 'Wall Clocks', path: 'Home & Living > Home Decor > Clocks > Wall Clocks' },
      { id: 104, name: 'Costume Hats & Headpieces', path: 'Clothing > Costumes > Costume Hats & Headpieces' }
    ];

    const maskCandidates = buildTaxonomyShortlist(taxonomy, 'Sub Zero yüz maskesi', '', trMap, 10);
    expect(maskCandidates.length).toBeGreaterThan(0);
    expect([101, 102]).toContain(maskCandidates[0].id);
    expect(maskCandidates[0].id).not.toBe(2012);

    const clockCandidates = buildTaxonomyShortlist(taxonomy, 'El yapımı ahşap saat', '', trMap, 10);
    expect(clockCandidates[0].id).toBe(103);
  });

  it('formats shipping profiles and readiness states duration-first and prefers localized free label', () => {
    const spLabel = component.formatShippingProfileOption({
      id: 262018203692,
      title: 'Among Us',
      minDeliveryDays: 3,
      maxDeliveryDays: 7,
      deliveryDaysDisplay: '3-7 iş günü teslimat',
      hasFreeShipping: true,
      primaryCostDisplay: 'Ücretsiz'
    });
    expect(spLabel).toContain('3-7');
    expect(spLabel.indexOf('3-7')).toBeLessThan(spLabel.indexOf('Among Us'));

    const rsLabel = component.formatReadinessStateOption({
      id: 999,
      title: 'Siparişe Özel (Made to order) (1-3 iş günü)',
      minDays: 1,
      maxDays: 3,
      state: 'made_to_order',
      unit: 'days'
    });
    expect(rsLabel.startsWith('1-3')).toBeTrue();
  });

  it('creates and auto-selects new shipping profile and readiness state from inline modals', () => {
    component.openShippingProfileModal();
    component.newSpMinDeliveryDays = 10;
    component.newSpMaxDeliveryDays = 7;
    component.onNewSpMinDeliveryDaysChange();
    expect(component.newSpMaxDeliveryDays).toBe(10);

    component.newSpMinDeliveryDays = 3;
    component.newSpMaxDeliveryDays = 7;
    component.newSpTitle = 'TR-US 3-7d Free';
    component.newSpDestinationKey = 'country:US';
    component.submitCreateShippingProfile();

    expect(createShippingProfileSpy).toHaveBeenCalledTimes(1);
    expect(component.selectedShippingProfileId).toBe(998877);
    expect(component.shippingProfilesList.some(p => p.id === 998877)).toBeTrue();
    expect(component.isShippingProfileModalOpen).toBeFalse();

    component.openReadinessStateModal();
    component.newRsType = 'made_to_order';
    component.newRsMinTime = 2;
    component.newRsMaxTime = 4;
    component.newRsUnit = 'days';
    component.submitCreateReadinessState();

    expect(createReadinessStateSpy).toHaveBeenCalledTimes(1);
    expect(component.selectedReadinessStateId).toBe(776655);
    expect(component.readinessStatesList.some(r => r.id === 776655)).toBeTrue();
    expect(component.isReadinessStateModalOpen).toBeFalse();
  });

  it('supports up to 20 gallery images, renders empty upload slot while under limit, and hides it at 20', () => {
    expect(component.MAX_GALLERY_IMAGES).toBe(20);
    component.galleryImages = [];
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.empty-image-tile')).toBeTruthy();
    expect(component.remainingImageSlots).toBe(20);

    for (let i = 1; i <= 20; i++) {
      component.pickFromStudio(`https://cdn.example.com/photo-${i}.jpg`);
    }
    fixture.detectChanges();

    expect(component.galleryImages.length).toBe(20);
    expect(component.remainingImageSlots).toBe(0);
    expect(fixture.nativeElement.querySelector('.empty-image-tile')).toBeFalsy();

    component.pickFromStudio('https://cdn.example.com/photo-21.jpg');
    expect(component.galleryImages.length).toBe(20);
    expect(component.galleryNoticeMessage).toBeTruthy();
  });

  it('reorders gallery images via drag-and-drop and updates cover status', () => {
    component.galleryImages = [
      { id: 'img-1', url: 'https://cdn.example.com/1.jpg', isCover: true, name: '1.jpg' },
      { id: 'img-2', url: 'https://cdn.example.com/2.jpg', isCover: false, name: '2.jpg' },
      { id: 'img-3', url: 'https://cdn.example.com/3.jpg', isCover: false, name: '3.jpg' }
    ];

    const dragEvent = {
      preventDefault: jasmine.createSpy('preventDefault'),
      stopPropagation: jasmine.createSpy('stopPropagation'),
      dataTransfer: {
        effectAllowed: '',
        dropEffect: '',
        setData: jasmine.createSpy('setData')
      }
    } as unknown as DragEvent;

    component.onImageDragStart(dragEvent, 2);
    component.onImageDragOver(dragEvent, 0);
    expect(component.dragOverImageIndex).toBe(0);

    component.onImageDrop(dragEvent, 0);
    expect(component.galleryImages.map(i => i.id)).toEqual(['img-3', 'img-1', 'img-2']);
    expect(component.galleryImages[0].isCover).toBeTrue();
    expect(component.galleryImages[1].isCover).toBeFalse();
    expect(component.draggedImageIndex).toBeNull();
    expect(component.dragOverImageIndex).toBeNull();
  });

  it('clears isSavingDraft and recovers published listing on Etsy when connection drops (status 0)', () => {
    const etsyApiMock = TestBed.inject(EtsyApiService) as unknown as {
      getShopActiveListings: jasmine.Spy;
    };
    createListingSpy.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0, statusText: 'Unknown Error' })));
    etsyApiMock.getShopActiveListings.and.returnValue(of([
      {
        listingId: 889911,
        title: 'Rotating 3-Tier Modular Wall Storage Organizer',
        state: 'active',
        url: 'https://www.etsy.com/listing/889911',
        priceAmount: 57,
        quantity: 10,
        tags: []
      }
    ]));

    component.title = 'Rotating 3-Tier Modular Wall Storage Organizer';
    component.priceUsd = 57;
    component.quantity = 10;
    component.isLivePublish = true;

    component.publishListingToEtsy();

    expect(component.isSavingDraft).toBeFalse();
    expect(component.isCheckingPublishOnEtsy).toBeFalse();
    expect(etsyApiMock.getShopActiveListings).toHaveBeenCalledTimes(1);
    expect(component.isPublishSuccessModalOpen).toBeTrue();
    expect(component.createdListingResult?.listingId).toBe(889911);
  });

  it('clears isSavingDraft and shows validation error when publish disconnects and listing is not on Etsy', () => {
    const etsyApiMock = TestBed.inject(EtsyApiService) as unknown as {
      getShopActiveListings: jasmine.Spy;
    };
    createListingSpy.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0, statusText: 'Unknown Error' })));
    etsyApiMock.getShopActiveListings.and.returnValue(of([]));

    component.title = 'Unpublished Modular Desk Lamp';
    component.priceUsd = 39;
    component.quantity = 5;

    component.publishListingToEtsy();

    expect(component.isSavingDraft).toBeFalse();
    expect(component.isPublishSuccessModalOpen).toBeFalse();
    expect(component.validationErrorSummary).toBeTruthy();
  });
});

