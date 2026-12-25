import {
  AiErrorEnvelope,
  AnthropicMessageResponseWire,
  AnthropicRequestContentPartWire,
  GeminiGenerateContentResponseWire,
  GeminiPartWire,
  JsonRecord,
  OpenAiChatRequestWire,
  OpenAiChatResponseWire,
  OpenAiContentPartWire
} from '../models/ai-provider-wire.model';
import { appLogger } from '../utils/app-logger.util';
import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, of, throwError, forkJoin, from } from 'rxjs';
import { map, catchError, switchMap, timeout } from 'rxjs/operators';
import { TRANSLOCO_LOADER, TranslocoService } from '@jsverse/transloco';
import { AiOptimizationSettings, AiSettingsService } from './ai-settings.service';
import { EtsyApiService } from './etsy-api.service';
import { TaxonomyNodeLike } from '../utils/taxonomy-shortlist';
import { environment } from '../../../environments/environment';
import { CompetitorSeoIntelligenceService, DistilledCompetitorPromptContext } from './competitor-seo-intelligence.service';
import {
  buildRuleBasedShippingLine as buildRuleBasedShippingLineHelper,
  buildShippingPromptBlock as buildShippingPromptBlockHelper,
  detectCategoryFromKeywords as detectCategoryFromKeywordsHelper,
  detectMissingCustomerInfoWarnings as detectMissingCustomerInfoWarningsHelper,
  extractQuestionsFromWarnings as extractQuestionsFromWarningsHelper,
  formatDeliveryDuration as formatDeliveryDurationHelper,
  formatInputSourcesDescription as formatInputSourcesDescriptionHelper,
  formatProcessingDuration as formatProcessingDurationHelper,
  generateRuleBasedDescription as generateRuleBasedDescriptionHelper,
  generateRuleBasedTags as generateRuleBasedTagsHelper,
  generateRuleBasedTitle as generateRuleBasedTitleHelper,
  hasUnansweredSellerPlaceholder as hasUnansweredSellerPlaceholderHelper,
  isMissingCustomerInfoWarning as isMissingCustomerInfoWarningHelper,
  normalizeTagsList as normalizeTagsListHelper,
  normalizeTitleLength as normalizeTitleLengthHelper,
  parseTaxonomyJsonResponse as parseTaxonomyJsonResponseHelper,
  removeUnansweredSellerFaq as removeUnansweredSellerFaqHelper,
  sanitizeEtsyPlainText as sanitizeEtsyPlainTextHelper,
  stripMissingInfoPrefix as stripMissingInfoPrefixHelper,
  suggestOfflineCategoryDetailed as suggestOfflineCategoryDetailedHelper
} from './listing-ai/listing-ai-rules-and-offline.helper';
import {
  appendCompetitorBlock as appendCompetitorBlockHelper,
  buildCompleteListingPrompts as buildCompleteListingPromptsHelper,
  buildDescriptionPrompts as buildDescriptionPromptsHelper,
  buildTagsPrompts as buildTagsPromptsHelper,
  buildTaxonomyUserPrompt as buildTaxonomyUserPromptHelper,
  buildTitlePrompts as buildTitlePromptsHelper,
  normalizeTitleSuggestionsArray as normalizeTitleSuggestionsArrayHelper,
  parseDescriptionResponsePayload as parseDescriptionResponsePayloadHelper,
  parseTagsJsonResponse as parseTagsJsonResponseHelper,
  parseTitleSuggestionsPayload as parseTitleSuggestionsPayloadHelper
} from './listing-ai/listing-ai-prompts.helper';

export interface AiShippingContext {
  isDigital?: boolean;
  profileId?: number | null;
  profileTitle?: string;
  minProcessingDays?: number | null;
  maxProcessingDays?: number | null;
  processingDaysDisplay?: string;
  readinessState?: string;
  readinessTitle?: string;
  minDeliveryDays?: number | null;
  maxDeliveryDays?: number | null;
  processingTimeUnit?: string;
  hasFreeShipping?: boolean;
  originCountryIso?: string;
  mailClass?: string;
  destinationsSummary?: string;
  returnPolicySummary?: string;
}

export interface AiSuggestedPersonalizationQuestion {
  questionText: string;
  questionType: 'text_input' | 'dropdown';
  required: boolean;
  instructions: string | null;
  maxAllowedCharacters: number | null;
  options: string[];
  addOnPrice: number | null;
  reasoning: string;
  addOnPriceReason?: string | null;
}

export interface AiDescriptionContext {
  productTitle?: string;
  preliminaryNotes?: string;
  materials?: string;
  category?: string;
  tags?: string[];
  variationsSummary?: string;
  images?: string[];
  toneStyle?: 'artisan' | 'specs' | 'gift';
  emojiStyle?: 'vibrant' | 'minimal';
  shippingInfo?: AiShippingContext;
  competitorIntel?: DistilledCompetitorPromptContext | null;
}

export interface DescriptionVariantsResult {
  variantA: string;
  variantB: string;
  isLive: boolean;
  provider: string;
  message: string;
}

export interface AiTitleSuggestionOption {
  angle: string;
  title: string;
}

export interface AiTitleContext {
  input: string;
  category?: string;
  preliminaryNotes?: string;
  materials?: string;
  variationsSummary?: string;
  images?: string[];
  competitorIntel?: DistilledCompetitorPromptContext | null;
}

export interface AiTagsContext {
  input: string;
  category?: string;
  preliminaryNotes?: string;
  materials?: string;
  description?: string;
  competitorIntel?: DistilledCompetitorPromptContext | null;
}

export interface CompleteListingOptions {
  preliminaryNotes?: string;
  variationsSummary?: string;
  category?: string;
  images?: string[];
  shippingInfo?: AiShippingContext;
  competitorIntel?: DistilledCompetitorPromptContext | null;
}

export interface CompleteListingAiResult {
  title: string;
  titleSuggestions?: AiTitleSuggestionOption[];
  category: string;
  tags: string[];
  description: string;
  materials?: string;
  geoBuyerPersonas?: string[];
  marketingAngle?: string;
  riskWarnings?: string[];
  sellerQuestions?: string[];
  isLive: boolean;
  provider: string;
  summaryMessage: string;
}

export interface TaxonomyCandidateItem {
  taxonomyId: number;
  categoryPath: string;
  confidenceScore: number;
}

export interface CategoryAiSuggestion {
  taxonomyId: number;
  categoryPath: string;
  confidenceScore: number;
  reasoning: string;
  providerUsed: string;
  isLive: boolean;
  message: string;
  inputSources: {
    hasTitle: boolean;
    hasImage: boolean;
    hasDescription: boolean;
  };
  alternatives: TaxonomyCandidateItem[];
}

export interface AiFieldResult<T> {
  value: T;
  titleSuggestions?: AiTitleSuggestionOption[];
  geoBuyerPersonas?: string[];
  marketingAngle?: string;
  riskWarnings?: string[];
  sellerQuestions?: string[];
  isLive: boolean;
  provider: string;
  message: string;
}

export interface PrePublishAiAuditContext {
  title: string;
  tags: string[];
  description: string;
  sellerNotes?: string;
  materials?: string;
  category?: string;
  priceUsd?: number | null;
  listingType: 'physical' | 'digital';
  images?: string[];
  deterministicScore: number;
  topGaps?: string[];
}

export interface PrePublishAiAuditResult {
  aiConversionScore: number;
  coverPhotoVerdict: string;
  missingPhotoAngles: string[];
  geoReadinessSummary: string;
  topActions: string[];
  isLive: boolean;
  provider: string;
  message: string;
}

export interface AiSuggestedAttributeSelection {
  propertyId: number;
  valueIds: number[];
  values: string[];
  scaleId?: number | null;
}

export interface AiAttributesPersonalizationContext {
  title: string;
  description?: string;
  sellerNotes?: string;
  materials?: string;
  category?: string;
  images?: string[];
  properties: {
    propertyId: number;
    name: string;
    displayName: string;
    isMultivalued: boolean;
    maxValuesAllowed?: number | null;
    possibleValues: { valueId: number; name: string; scaleId?: number | null }[];
  }[];
}

export interface AiAttributesPersonalizationResult {
  attributes: AiSuggestedAttributeSelection[];
  personalizationQuestions: AiSuggestedPersonalizationQuestion[];
  isPersonalizable: boolean;
  personalizationIsRequired: boolean;
  personalizationCharCountMax: number;
  personalizationInstructions: string;
  reasoning?: string;
  isLive: boolean;
  provider: string;
  message: string;
}

export interface AiGalleryAltTextContext {
  title: string;
  description?: string;
  sellerNotes?: string;
  materials?: string;
  tags?: string[];
  category?: string;
  images: { id: string; url: string; name?: string; isCover?: boolean }[];
}

export interface AiGalleryAltTextResult {
  altTexts: string[];
  isLive: boolean;
  provider: string;
  message: string;
}

@Injectable({
  providedIn: 'root'
})
export class EtsyListingAiService {
  private readonly aiRequestTimeoutMs = 60_000;
  private http = inject(HttpClient);
  private aiSettings = inject(AiSettingsService);
  private etsyApi = inject(EtsyApiService);
  private competitorIntelSvc = inject(CompetitorSeoIntelligenceService);
  private transloco = inject(TRANSLOCO_LOADER, { optional: true }) ? inject(TranslocoService) : null;

  private tr(key: string, fallback: string, params?: Record<string, unknown>): string {
    if (!this.transloco) return fallback;
    const translated = this.transloco.translate(key, params);
    return translated && translated !== key ? translated : fallback;
  }

  private isTurkishSellerUi(): boolean {
    const lang = (this.transloco?.getActiveLang?.() || '').toLowerCase();
    return lang.startsWith('tr');
  }

  private sellerOutputLangLabel(): 'TURKISH' | 'ENGLISH' {
    return this.isTurkishSellerUi() ? 'TURKISH' : 'ENGLISH';
  }

  private getDefaultTitleAngles(): [string, string, string] {
    return [
      this.tr('core.listingAi.titleAngleSeo', 'High-Intent SEO'),
      this.tr('core.listingAi.titleAngleGift', 'Gift & Occasion'),
      this.tr('core.listingAi.titleAngleLifestyle', 'Aesthetic & Lifestyle')
    ];
  }

  private getOfflineProviderName(provider: string): string {
    return provider === 'Offline'
      ? this.tr('core.listingAi.offlineProvider', 'Offline Rule Engine')
      : `${provider} (${this.tr('core.listingAi.offlineRuleSuffix', 'Offline Rule')})`;
  }

  private isMissingCustomerInfoWarning(warning: string): boolean {
    return isMissingCustomerInfoWarningHelper(warning);
  }

  private stripMissingInfoPrefix(warning: string): string {
    return stripMissingInfoPrefixHelper(warning);
  }

  /**
   * Generates Etsy SEO + GEO optimized English titles (3 strategic angles, max 140 chars, zero '&').
   */
  public suggestTitle(userInputOrContext: string | AiTitleContext, currentCategory?: string): Observable<AiFieldResult<string>> {
    const ctx: AiTitleContext = typeof userInputOrContext === 'string'
      ? { input: (userInputOrContext || '').trim(), category: currentCategory }
      : {
          ...userInputOrContext,
          input: (userInputOrContext.input || '').trim(),
          category: userInputOrContext.category ?? currentCategory
        };
    const cleanInput = ctx.input;
    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const isSilentFallback = settings.allowSilentOfflineFallback;

    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingTitle', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (hasLiveKey) {
      const activeModel = this.getActiveModel(settings);
      const validImages = (ctx.images || []).filter(img => typeof img === 'string' && img.trim().length > 0).slice(0, 3);
      const hasImages = validImages.length > 0;
      let callObs: Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }>;

      if (provider === 'DeepSeek' || provider === 'Evren') {
        callObs = this.callDeepSeekForTitle(ctx, activeApiKey, activeModel);
      } else if (provider === 'OpenAI') {
        callObs = this.callOpenAiForTitle(ctx, validImages, activeApiKey, activeModel);
      } else if (provider === 'Claude') {
        callObs = this.callClaudeForTitle(ctx, validImages, activeApiKey, activeModel);
      } else if (provider === 'Grok') {
        callObs = this.callGrokForTitle(ctx, validImages, activeApiKey, activeModel);
      } else {
        callObs = this.callGeminiForTitle(ctx, validImages, activeApiKey, activeModel);
      }

      return callObs.pipe(
        map(res => {
          const normalizedSuggestions = (res.titleSuggestions || [])
            .map(item => ({ angle: item.angle, title: this.normalizeTitleLength(this.competitorIntelSvc.stripForbiddenShopNames(item.title, ctx.competitorIntel?.forbiddenShopNames)) }))
            .filter(item => item.title.length > 0);
          const primaryTitle = this.normalizeTitleLength(this.competitorIntelSvc.stripForbiddenShopNames(res.title || normalizedSuggestions[0]?.title || '', ctx.competitorIntel?.forbiddenShopNames));
          return {
            value: primaryTitle,
            titleSuggestions: normalizedSuggestions,
            isLive: true,
            provider: `${provider} (${activeModel})${hasImages && provider !== 'DeepSeek' && provider !== 'Evren' ? ' • 📷 Vision' : ''}${this.competitorBadge(ctx.competitorIntel)}`,
            message: this.tr('core.listingAi.titleLiveSuccess', `✨ ${provider} optimized a live 140-character SEO & GEO title!`, { provider, product: cleanInput || this.tr('core.listingAi.defaultProduct', 'Product') })
          };
        }),
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn(`[EtsyListingAiService] Live ${provider} title API error:`, err);
          const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = this.formatAiErrorMessage(provider, activeModel, err);
            return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
          }
          const fallback = this.generateRuleBasedTitle(cleanInput, ctx.category);
          const msg = isSilentFallback
            ? this.tr('core.listingAi.titleOfflineFallback', '⚡ Smart Rule Engine (offline fallback).')
            : this.tr('core.listingAi.titleOfflineSuccess', '⚡ Smart Rule Engine generated SEO title.', { product: cleanInput || this.tr('core.listingAi.defaultProduct', 'Product') });
          return of({
            value: fallback,
            isLive: false,
            provider: this.tr('core.listingAi.offlineProvider', 'Offline Rule Engine'),
            message: msg
          });
        })
      );
    }

    // Offline / Fallback
    const title = this.generateRuleBasedTitle(cleanInput, ctx.category);
    const productName = cleanInput || this.tr('core.listingAi.defaultProduct', 'Product');
    return of({
      value: title,
      isLive: false,
      provider: this.getOfflineProviderName(provider),
      message: this.tr('core.listingAi.titleOfflineSuccess', `⚡ Smart Rule Engine generated a 140-character SEO title for '${productName}'.`, { product: productName })
    });
  }

  /**
   * Multimodal Etsy Taxonomy Category determination grounded in official Etsy API documentation:
   * https://developers.etsy.com/documentation/reference#operation/getSellerTaxonomyNodes
   * Analyzes:
   * - Product Title
   * - Product Images (Base64 inlineData or URL)
   * - Product Description
   * Or any combination / all 3 simultaneously.
   *
   * candidates: Canlı Etsy Seller Taxonomy API listesinden ürüne göre seçilmiş gerçek kategori adayları.
   * Verilirse AI'dan YALNIZCA bu listeden seçim yapması istenir (uydurma taxonomy_id önlenir).
   */
  public suggestCategoryMultimodal(
    title?: string,
    description?: string,
    images?: string[],
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const cleanTitle = (title || '').trim();
    const cleanDesc = (description || '').trim();
    const validImages = (images || []).filter(img => typeof img === 'string' && img.trim().length > 0);
    const coverImage = validImages.length > 0 ? validImages[0] : null;

    const inputSources = {
      hasTitle: cleanTitle.length > 0,
      hasImage: !!coverImage,
      hasDescription: cleanDesc.length > 0
    };

    if (!inputSources.hasTitle && !inputSources.hasImage && !inputSources.hasDescription) {
      return throwError(() => new Error(this.tr('core.listingAi.categoryNeedInput', '⚠️ Please enter at least a product title, image, or description to detect a category.')));
    }

    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const isSilentFallback = settings.allowSilentOfflineFallback;

    // 1. Google Gemini Live Vision & Text
    if (provider === 'Gemini' && settings.geminiApiKey && settings.geminiApiKey.trim().length > 10) {
      const activeModel = this.resolveGeminiModel(this.getActiveModel(settings));
      return this.callGeminiForCategoryMultimodal(cleanTitle, cleanDesc, coverImage, settings.geminiApiKey.trim(), activeModel, inputSources, candidates).pipe(
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn('[EtsyListingAiService] Live Gemini category error:', err);
          const unavailableError = this.getUnavailableAiError('Gemini', activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = err?.error?.error?.message || err?.message || this.tr('core.listingAi.providerNoResponse', 'Gemini did not respond', { provider: 'Gemini' });
            return throwError(() => new Error(this.tr('core.listingAi.strictCategoryError', `❌ Live Gemini Category Error: ${detail}.`, { provider: 'Gemini', detail })));
          }
          return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, isSilentFallback, candidates));
        })
      );
    }

    // 2. OpenAI GPT-4o / GPT-4o-mini Vision & Text
    if (provider === 'OpenAI' && settings.openAiApiKey && settings.openAiApiKey.trim().length > 10) {
      const activeModel = settings.openAiModel || 'gpt-4o';
      return this.callOpenAiForCategoryMultimodal(cleanTitle, cleanDesc, coverImage, settings.openAiApiKey.trim(), activeModel, inputSources, candidates).pipe(
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn('[EtsyListingAiService] Live OpenAI category error:', err);
          const unavailableError = this.getUnavailableAiError('OpenAI', activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = err?.error?.error?.message || err?.message || this.tr('core.listingAi.providerNoResponse', 'OpenAI did not respond', { provider: 'OpenAI' });
            return throwError(() => new Error(this.tr('core.listingAi.strictCategoryError', `❌ Live OpenAI Category Error: ${detail}.`, { provider: 'OpenAI', detail })));
          }
          return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, isSilentFallback, candidates));
        })
      );
    }

    // 3. Anthropic Claude 3.5 / 3.7 Vision & Text
    if (provider === 'Claude' && settings.claudeApiKey && settings.claudeApiKey.trim().length > 10) {
      const activeModel = settings.claudeModel || 'claude-3-7-sonnet';
      return this.callClaudeForCategoryMultimodal(cleanTitle, cleanDesc, coverImage, settings.claudeApiKey.trim(), activeModel, inputSources, candidates).pipe(
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn('[EtsyListingAiService] Live Claude category error:', err);
          const unavailableError = this.getUnavailableAiError('Claude', activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = err?.error?.error?.message || err?.message || this.tr('core.listingAi.providerNoResponse', 'Claude did not respond', { provider: 'Claude' });
            return throwError(() => new Error(this.tr('core.listingAi.strictCategoryError', `❌ Live Claude Category Error: ${detail}.`, { provider: 'Claude', detail })));
          }
          return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, isSilentFallback, candidates));
        })
      );
    }

    // 4. xAI Grok Vision & Text
    if (provider === 'Grok' && settings.grokApiKey && settings.grokApiKey.trim().length > 10) {
      const activeModel = settings.grokModel || 'grok-3';
      return this.callGrokForCategoryMultimodal(cleanTitle, cleanDesc, coverImage, settings.grokApiKey.trim(), activeModel, inputSources, candidates).pipe(
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn('[EtsyListingAiService] Live Grok category error:', err);
          const unavailableError = this.getUnavailableAiError('Grok', activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = err?.error?.error?.message || err?.message || this.tr('core.listingAi.providerNoResponse', 'Grok did not respond', { provider: 'Grok' });
            return throwError(() => new Error(this.tr('core.listingAi.strictCategoryError', `❌ Live Grok Category Error: ${detail}.`, { provider: 'Grok', detail })));
          }
          return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, isSilentFallback, candidates));
        })
      );
    }

    // 5. DeepSeek & EVREN (T.C. SSB Milli AI)
    if ((provider === 'DeepSeek' || provider === 'Evren') && this.getActiveApiKey(settings).length > 10) {
      const activeKey = this.getActiveApiKey(settings);
      const activeModel = this.getActiveModel(settings);
      return this.callDeepSeekForCategory(cleanTitle, cleanDesc, activeKey, activeModel, inputSources, candidates).pipe(
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn(`[EtsyListingAiService] Live ${provider} category error:`, err);
          const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = this.formatAiErrorMessage(provider, activeModel, err);
            return throwError(() => new Error(this.tr('core.listingAi.strictCategoryError', `❌ Live ${provider} Category Error: ${detail}.`, { provider, detail })));
          }
          return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, isSilentFallback, candidates));
        })
      );
    }

    if (isStrict && provider !== 'Offline') {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingCategory', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    // Offline Fallback
    return of(this.suggestOfflineCategoryDetailed(cleanTitle, cleanDesc, inputSources, false, candidates));
  }

  /**
   * Backwards-compatible legacy method.
   */
  public suggestCategory(userInput: string): Observable<AiFieldResult<string>> {
    return this.suggestCategoryMultimodal(userInput).pipe(
      map(res => ({
        value: `${res.taxonomyId} - ${res.categoryPath}`,
        isLive: res.isLive,
        provider: res.providerUsed,
        message: res.message
      }))
    );
  }

  /**
   * Generates 13 high-converting Etsy SEO & GEO long-tail search tags (max 20 chars each).
   */
  public suggestTags(userInputOrContext: string | AiTagsContext, currentCategory?: string): Observable<AiFieldResult<string[]>> {
    const ctx: AiTagsContext = typeof userInputOrContext === 'string'
      ? { input: (userInputOrContext || '').trim(), category: currentCategory }
      : {
          ...userInputOrContext,
          input: (userInputOrContext.input || '').trim(),
          category: userInputOrContext.category ?? currentCategory
        };
    const cleanInput = ctx.input;
    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const isSilentFallback = settings.allowSilentOfflineFallback;

    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingTags', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (hasLiveKey) {
      const activeModel = this.getActiveModel(settings);
      let callObs: Observable<string[]>;
      if (provider === 'DeepSeek' || provider === 'Evren') {
        callObs = this.callDeepSeekForTags(ctx, activeApiKey, activeModel);
      } else if (provider === 'OpenAI') {
        callObs = this.callOpenAiForTags(ctx, activeApiKey, activeModel);
      } else if (provider === 'Claude') {
        callObs = this.callClaudeForTags(ctx, activeApiKey, activeModel);
      } else if (provider === 'Grok') {
        callObs = this.callGrokForTags(ctx, activeApiKey, activeModel);
      } else {
        callObs = this.callGeminiForTags(ctx, activeApiKey, activeModel);
      }

      return callObs.pipe(
        map(tags => ({
          value: this.normalizeTagsList(this.filterForbiddenTags(tags, ctx.competitorIntel), cleanInput),
          isLive: true,
          provider: `${provider} (${activeModel})${this.competitorBadge(ctx.competitorIntel)}`,
          message: this.tr('core.listingAi.tagsLiveSuccess', `✨ ${provider} populated 13 search tags live!`, { provider })
        })),
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn(`[EtsyListingAiService] Live ${provider} tags API error:`, err);
          const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = this.formatAiErrorMessage(provider, activeModel, err);
            return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
          }
          const tags = this.generateRuleBasedTags(cleanInput);
          const msg = isSilentFallback
            ? this.tr('core.listingAi.tagsOfflineFallback', '⚡ Smart Rule Engine (offline tags).')
            : this.tr('core.listingAi.tagsOfflineSuccess', '⚡ Smart Rule Engine generated 13 tags.');
          return of({
            value: tags,
            isLive: false,
            provider: this.tr('core.listingAi.offlineProvider', 'Offline Rule Engine'),
            message: msg
          });
        })
      );
    }

    const tags = this.generateRuleBasedTags(cleanInput);
    return of({
      value: tags,
      isLive: false,
      provider: this.getOfflineProviderName(provider),
      message: this.tr('core.listingAi.tagsOfflineSuccess', '⚡ Smart Rule Engine generated 13 search tags.')
    });
  }

  /**
   * Generates a persuasive, structured product description.
   */
  /**
   * Generates a persuasive, structured product description honoring seller specs, dual units, and tone.
   */
  public suggestDescription(inputOrContext: string | AiDescriptionContext, materials?: string): Observable<AiFieldResult<string>> {
    const ctx: AiDescriptionContext = typeof inputOrContext === 'string'
      ? { productTitle: inputOrContext, preliminaryNotes: inputOrContext, materials }
      : { ...inputOrContext, materials: inputOrContext.materials || materials };

    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const isSilentFallback = settings.allowSilentOfflineFallback;

    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingDesc', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (hasLiveKey) {
      const activeModel = this.getActiveModel(settings);
      const validImages = (ctx.images || []).filter(img => typeof img === 'string' && img.trim().length > 0).slice(0, 3);
      const hasImages = validImages.length > 0;
      let callObs: Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }>;

      if (provider === 'DeepSeek' || provider === 'Evren') {
        callObs = this.callDeepSeekForDescription(ctx, activeApiKey, activeModel);
      } else if (provider === 'OpenAI') {
        callObs = this.callOpenAiForDescriptionMultimodal(ctx, validImages, activeApiKey, activeModel);
      } else if (provider === 'Claude') {
        callObs = this.callClaudeForDescriptionMultimodal(ctx, validImages, activeApiKey, activeModel);
      } else if (provider === 'Grok') {
        callObs = this.callGrokForDescriptionMultimodal(ctx, validImages, activeApiKey, activeModel);
      } else {
        callObs = this.callGeminiForDescription(ctx, validImages, activeApiKey, activeModel);
      }

      return callObs.pipe(
        map(payload => {
          const description = this.removeUnansweredSellerFaq(this.sanitizeEtsyPlainText(payload.description));
          const usedVision = hasImages && this.providerSupportsVision(provider);
          return {
            value: this.competitorIntelSvc.stripForbiddenShopNames(description, ctx.competitorIntel?.forbiddenShopNames),
            geoBuyerPersonas: payload.geoBuyerPersonas,
            marketingAngle: payload.marketingAngle,
            riskWarnings: payload.riskWarnings,
            sellerQuestions: payload.sellerQuestions,
            isLive: true,
            provider: `${provider} (${activeModel})${usedVision ? ' • 📷 Vision' : ''}${this.competitorBadge(ctx.competitorIntel)}`,
            message: usedVision
              ? this.tr('core.listingAi.descVisionSuccess', `✨ ${provider} inspected your product photos, title, and notes to craft an SEO & GEO optimized description!`, { provider })
              : this.tr('core.listingAi.descLiveSuccess', `✨ ${provider} generated a live description!`, { provider })
          };
        }),
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn(`[EtsyListingAiService] Live ${provider} description error:`, err);
          const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = this.formatAiErrorMessage(provider, activeModel, err);
            return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
          }
          const desc = this.generateRuleBasedDescription(ctx.productTitle || '', ctx.materials, ctx.preliminaryNotes, ctx.shippingInfo);
          const warnings = this.detectMissingCustomerInfoWarnings(ctx.productTitle || '', ctx.preliminaryNotes, ctx.materials, ctx.variationsSummary, ctx.shippingInfo?.isDigital, hasImages);
          const msg = isSilentFallback
            ? this.tr('core.listingAi.descOfflineFallback', '⚡ Smart Rule Engine (offline description).')
            : this.tr('core.listingAi.descOfflineSuccess', '⚡ Smart Rule Engine generated description.');
          return of({
            value: this.removeUnansweredSellerFaq(desc),
            riskWarnings: warnings,
            sellerQuestions: this.extractQuestionsFromWarnings(warnings),
            isLive: false,
            provider: this.tr('core.listingAi.offlineProvider', 'Offline Rule Engine'),
            message: msg
          });
        })
      );
    }

    const hasOfflineImages = Array.isArray(ctx.images) && ctx.images.some(Boolean);
    const desc = this.generateRuleBasedDescription(ctx.productTitle || '', ctx.materials, ctx.preliminaryNotes, ctx.shippingInfo);
    const offlineWarnings = this.detectMissingCustomerInfoWarnings(ctx.productTitle || '', ctx.preliminaryNotes, ctx.materials, ctx.variationsSummary, ctx.shippingInfo?.isDigital, hasOfflineImages);
    return of({
      value: this.removeUnansweredSellerFaq(desc),
      riskWarnings: offlineWarnings,
      sellerQuestions: this.extractQuestionsFromWarnings(offlineWarnings),
      isLive: false,
      provider: this.getOfflineProviderName(provider),
      message: this.tr('core.listingAi.descOfflineSuccess', '⚡ Smart Rule Engine prepared a rich product description preserving your notes.')
    });
  }

  /**
   * Generates both Variant A (Artisan Story) and Variant B (Specs Heavy) for A/B comparison.
   */
  public suggestDescriptionVariants(inputOrContext: string | AiDescriptionContext, materials?: string): Observable<DescriptionVariantsResult> {
    const ctx: AiDescriptionContext = typeof inputOrContext === 'string'
      ? { productTitle: inputOrContext, preliminaryNotes: inputOrContext, materials }
      : { ...inputOrContext, materials: inputOrContext.materials || materials };

    const ctxA: AiDescriptionContext = { ...ctx, toneStyle: 'artisan' };
    const ctxB: AiDescriptionContext = { ...ctx, toneStyle: 'specs' };

    return forkJoin({
      a: this.suggestDescription(ctxA),
      b: this.suggestDescription(ctxB)
    }).pipe(
      map(({ a, b }) => ({
        variantA: a.value,
        variantB: b.value,
        isLive: a.isLive || b.isLive,
        provider: a.provider,
        message: this.tr('core.listingAi.descVariantsSuccess', '✨ Both Story (A) and Specs Bullet (B) description variants prepared successfully!')
      }))
    );
  }

  /**
   * Generates all listing fields (Title, Category, Tags, Description) in a single unified execution.
   */
  public generateCompleteListing(
    userInput: string,
    materials?: string,
    options?: CompleteListingOptions
  ): Observable<CompleteListingAiResult> {
    const cleanInput = (userInput || '').trim();
    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const isSilentFallback = settings.allowSilentOfflineFallback;

    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingComplete', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (hasLiveKey) {
      const activeModel = this.getActiveModel(settings);
      const validImages = (options?.images || []).filter(img => typeof img === 'string' && img.trim().length > 0).slice(0, 3);
      const hasImages = validImages.length > 0;
      let callObs: Observable<any>;
      if (provider === 'DeepSeek' || provider === 'Evren') {
        callObs = this.callDeepSeekForComplete(cleanInput, activeApiKey, activeModel, materials, options);
      } else if (provider === 'OpenAI') {
        callObs = this.callOpenAiForCompleteMultimodal(cleanInput, validImages, activeApiKey, activeModel, materials, options);
      } else if (provider === 'Claude') {
        callObs = this.callClaudeForCompleteMultimodal(cleanInput, validImages, activeApiKey, activeModel, materials, options);
      } else if (provider === 'Grok') {
        callObs = this.callGrokForCompleteMultimodal(cleanInput, validImages, activeApiKey, activeModel, materials, options);
      } else {
        callObs = this.callGeminiForComplete(cleanInput, validImages, activeApiKey, activeModel, materials, options);
      }

      return callObs.pipe(
        map(res => {
          const rawRisk = Array.isArray(res.risk_warnings)
            ? res.risk_warnings.map((w: unknown) => String(w).trim()).filter(Boolean)
            : [];
          const rawQuestions = Array.isArray(res.seller_questions)
            ? res.seller_questions.map((q: unknown) => String(q).trim()).filter(Boolean)
            : [];
          const sellerQuestions = rawQuestions.length > 0
            ? rawQuestions
            : this.extractQuestionsFromWarnings(rawRisk);
          const titleSuggestions = this.normalizeTitleSuggestionsArray(res.title_suggestions, res.title);
          const geoBuyerPersonas = Array.isArray(res.geo_buyer_personas)
            ? res.geo_buyer_personas.map((p: unknown) => String(p).trim()).filter(Boolean)
            : [];
          const marketingAngle = typeof res.marketing_angle === 'string' && res.marketing_angle.trim()
            ? res.marketing_angle.trim()
            : undefined;
          const forbidden = options?.competitorIntel?.forbiddenShopNames;
          const strip = (t: string) => this.competitorIntelSvc.stripForbiddenShopNames(t, forbidden);
          const primaryTitle = this.normalizeTitleLength(strip(res.title || titleSuggestions[0]?.title || ''));
          const safeSuggestions = titleSuggestions
            .map(t => ({ ...t, title: this.normalizeTitleLength(strip(t.title)) }))
            .filter(t => t.title.length > 0);
          const usedVision = hasImages && this.providerSupportsVision(provider);
          return {
            title: primaryTitle,
            titleSuggestions: safeSuggestions,
            category: res.category || options?.category || this.detectCategoryFromKeywords(cleanInput),
            tags: this.normalizeTagsList(this.filterForbiddenTags(res.tags, options?.competitorIntel), primaryTitle || cleanInput),
            description: this.removeUnansweredSellerFaq(strip(this.sanitizeEtsyPlainText(res.description_draft || res.description || ''))),
            materials: res.materials || materials || '',
            geoBuyerPersonas,
            marketingAngle,
            riskWarnings: rawRisk,
            sellerQuestions,
            isLive: true,
            provider: `${provider} (${activeModel})${usedVision ? ' • 📷 Vision' : ''}${this.competitorBadge(options?.competitorIntel)}`,
            summaryMessage: usedVision
              ? this.tr('core.listingAi.completeVisionSuccess', `🎉 ${provider} inspected your product photos, title, and notes to craft the complete SEO & GEO Etsy listing!`, { provider })
              : this.tr('core.listingAi.completeLiveSuccess', `🎉 ${provider} prepared the full Etsy listing!`, { provider, product: cleanInput || this.tr('core.listingAi.defaultProduct', 'Product') })
          };
        }),
        timeout(this.aiRequestTimeoutMs),
        catchError(err => {
          appLogger.warn(`[EtsyListingAiService] Live ${provider} complete listing error:`, err);
          const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
          if (unavailableError) return throwError(() => unavailableError);
          if (isStrict) {
            const detail = this.formatAiErrorMessage(provider, activeModel, err);
            return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
          }
          const ruleRes = this.generateRuleBasedComplete(cleanInput, materials, options);
          ruleRes.description = this.removeUnansweredSellerFaq(ruleRes.description);
          if (isSilentFallback) {
            ruleRes.summaryMessage = this.tr('core.listingAi.completeOfflineFallback', '⚡ Smart Rule Engine (offline template listing).');
          }
          return of(ruleRes);
        })
      );
    }

    const ruleRes = this.generateRuleBasedComplete(cleanInput, materials, options);
    ruleRes.description = this.removeUnansweredSellerFaq(ruleRes.description);
    return of(ruleRes);
  }

  /**
   * Runs an on-demand Deep AI / Vision Conversion Audit (CTR, missing photo angles, GEO readiness, top 3 actions).
   */
  public auditPrePublishConversion(ctx: PrePublishAiAuditContext): Observable<PrePublishAiAuditResult> {
    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingComplete', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (!hasLiveKey) {
      return of(this.buildOfflinePrePublishAudit(ctx, provider));
    }

    const activeModel = this.getActiveModel(settings);
    const validImages = (ctx.images || []).filter(img => typeof img === 'string' && img.trim().length > 0).slice(0, 3);
    const hasImages = validImages.length > 0;
    const { systemInstruction, userPrompt } = this.buildPrePublishAuditPrompts(ctx, hasImages);

    let rawObs: Observable<string>;
    if (provider === 'DeepSeek' || provider === 'Evren') {
      rawObs = this.postDeepSeekOrEvren$(activeApiKey, activeModel, [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userPrompt }
      ], {
        maxTokens: 1200,
        temperature: 0.3,
        jsonMode: true,
        moduleName: 'Fast Listing (Deep Conversion Audit)'
      });
    } else if (provider === 'OpenAI') {
      const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
      for (const img of validImages) {
        userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
      }
      const body = {
        model: activeModel || 'gpt-4o',
        messages: [
          { role: 'system', content: systemInstruction },
          { role: 'user', content: hasImages ? userContent : userPrompt }
        ],
        temperature: 0.3,
        max_tokens: 1200,
        response_format: { type: 'json_object' }
      };
      const headers = { 'Authorization': `Bearer ${activeApiKey}`, 'Content-Type': 'application/json' };
      rawObs = this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('OpenAI', activeModel || 'gpt-4o', 'Fast Listing (Deep Conversion Audit)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
          }
          return this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', activeModel || 'gpt-4o');
        })
      );
    } else if (provider === 'Claude') {
      rawObs = this.prepareInlineImageParts$(validImages).pipe(
        switchMap(imageParts => {
          const userContent: AnthropicRequestContentPartWire[] = imageParts.map(img => ({
            type: 'image',
            source: { type: 'base64', media_type: img.mimeType, data: img.data }
          }));
          userContent.push({ type: 'text', text: userPrompt });
          const body = {
            model: activeModel || 'claude-3-7-sonnet-20250219',
            max_tokens: 1200,
            temperature: 0.3,
            system: systemInstruction,
            messages: [{ role: 'user', content: userContent }]
          };
          const headers = {
            'x-api-key': activeApiKey,
            'anthropic-version': '2023-06-01',
            'Content-Type': 'application/json',
            'anthropic-dangerous-direct-browser-access': 'true'
          };
          return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers });
        }),
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('Claude', activeModel || 'claude-3-7-sonnet-20250219', 'Fast Listing (Deep Conversion Audit)', res.usage.input_tokens, res.usage.output_tokens);
          }
          return this.requireAiContent(res?.content, 'Claude', activeModel || 'claude-3-7-sonnet-20250219');
        })
      );
    } else if (provider === 'Grok') {
      const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
      for (const img of validImages) {
        userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
      }
      const body = {
        model: activeModel || 'grok-3',
        messages: [
          { role: 'system', content: systemInstruction },
          { role: 'user', content: hasImages ? userContent : userPrompt }
        ],
        temperature: 0.3,
        max_tokens: 1200
      };
      const headers = { 'Authorization': `Bearer ${activeApiKey}`, 'Content-Type': 'application/json' };
      rawObs = this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('Grok', activeModel || 'grok-3', 'Fast Listing (Deep Conversion Audit)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
          }
          return this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', activeModel || 'grok-3');
        })
      );
    } else {
      const geminiModel = this.resolveGeminiModel(activeModel);
      const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(geminiModel)}:generateContent?key=${encodeURIComponent(activeApiKey)}`;
      rawObs = this.prepareInlineImageParts$(validImages).pipe(
        switchMap(imageParts => {
          const parts: GeminiPartWire[] = [{ text: userPrompt }];
          for (const img of imageParts) {
            parts.push({ inlineData: { mimeType: img.mimeType, data: img.data } });
          }
          const body = {
            systemInstruction: { parts: [{ text: systemInstruction }] },
            contents: [{ role: 'user', parts }],
            generationConfig: {
              temperature: 0.3,
              maxOutputTokens: 1200,
              responseMimeType: 'application/json'
            }
          };
          return this.http.post<GeminiGenerateContentResponseWire>(url, body);
        }),
        map(res => {
          if (res?.usageMetadata) {
            this.trackAiUsage('Google Gemini', geminiModel, 'Fast Listing (Deep Conversion Audit)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
          }
          return this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', geminiModel);
        })
      );
    }

    return rawObs.pipe(
      map(raw => this.parsePrePublishAuditPayload(raw, ctx, `${provider} (${activeModel})${hasImages && provider !== 'DeepSeek' && provider !== 'Evren' ? ' • 📷 Vision' : ''}`)),
      timeout(this.aiRequestTimeoutMs),
      catchError(err => {
        appLogger.warn(`[EtsyListingAiService] Deep conversion audit error (${provider}):`, err);
        const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
        if (unavailableError) return throwError(() => unavailableError);
        if (isStrict) {
          const detail = this.formatAiErrorMessage(provider, activeModel, err);
          return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
        }
        return of(this.buildOfflinePrePublishAudit(ctx, provider));
      })
    );
  }

  private buildPrePublishAuditPrompts(ctx: PrePublishAiAuditContext, hasImages: boolean): { systemInstruction: string; userPrompt: string } {
    const sellerLang = this.sellerOutputLangLabel();
    const systemInstruction = `You are a Senior Etsy Conversion Rate Optimization (CRO) Auditor trained on Etsy Seller Handbook and Baymard Institute product page UX research.
Evaluate this draft listing BEFORE publishing and output ONLY valid JSON in ${sellerLang} for the seller:
{
  "ai_conversion_score": <integer 0-100>,
  "cover_photo_verdict": "<1-2 concise ${sellerLang} sentences evaluating cover photo CTR, lighting, background clarity, and visual trust>",
  "missing_photo_angles": ["<2-3 specific ${sellerLang} photo shot recommendations that increase conversion, e.g. in-hand scale shot, close-up texture detail, gift-ready packaging>"],
  "geo_readiness_summary": "<1-2 concise ${sellerLang} sentences evaluating how well Etsy Gift Mode, ChatGPT Search, and Perplexity can recommend this listing>",
  "top_actions": ["<Exactly 3 highest-impact, concrete ${sellerLang} action items to raise conversion before publishing>"]
}
RULES:
- Be brutally honest, specific, and actionable (no generic praise).
- Respect the seller's trademark preference: focus 99% on CTR, buyer clarity, GEO intent, and conversion — do NOT heavily penalize the score for fan-art/trademark words.`;

    const userPrompt = `DRAFT LISTING TO AUDIT:
- Type: ${ctx.listingType}
- Title (${(ctx.title || '').length} chars): "${ctx.title || '(empty)'}"
- Category: "${ctx.category || '(not selected)'}"
- Price USD: ${ctx.priceUsd ?? '(not set)'}
- Materials: "${ctx.materials || '(empty)'}"
- Tags (${(ctx.tags || []).length}/13): ${JSON.stringify(ctx.tags || [])}
- Photos Attached: ${hasImages ? `YES (${ctx.images?.length || 0} photo(s) — inspect cover CTR & missing angles!)` : 'NO (0 photos)'}
- Deterministic Baseline Score: ${ctx.deterministicScore}/100
- Current Rule Gaps: ${(ctx.topGaps || []).join(' | ') || 'None'}
- Description:
"""
${(ctx.description || '(empty)').slice(0, 1500)}
"""
- Seller Notes: "${(ctx.sellerNotes || '').slice(0, 600)}"

Return ONLY the ${sellerLang} JSON audit object.`;

    return { systemInstruction, userPrompt };
  }

  private parsePrePublishAuditPayload(raw: string, ctx: PrePublishAiAuditContext, providerLabel: string): PrePublishAiAuditResult {
    let clean = (raw || '').trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      try {
        const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1));
        const score = Math.max(0, Math.min(100, Math.round(Number(parsed.ai_conversion_score) || ctx.deterministicScore)));
        const coverPhotoVerdict = String(parsed.cover_photo_verdict || '').trim() || this.tr('core.listingAi.deepAuditDefaultVerdict', 'Visual CTR evaluation complete.');
        const missingPhotoAngles = Array.isArray(parsed.missing_photo_angles)
          ? parsed.missing_photo_angles.map((x: unknown) => String(x).trim()).filter(Boolean).slice(0, 4)
          : [];
        const geoReadinessSummary = String(parsed.geo_readiness_summary || '').trim() || this.tr('core.listingAi.deepAuditDefaultGeoSummary', 'GEO and Etsy Gift Mode readiness analyzed.');
        const topActions = Array.isArray(parsed.top_actions)
          ? parsed.top_actions.map((x: unknown) => String(x).trim()).filter(Boolean).slice(0, 3)
          : (ctx.topGaps || []).slice(0, 3);

        return {
          aiConversionScore: score,
          coverPhotoVerdict,
          missingPhotoAngles,
          geoReadinessSummary,
          topActions,
          isLive: true,
          provider: providerLabel,
          message: this.tr('core.listingAi.deepAuditLiveSuccess', `🔍 Deep AI Conversion Audit complete (${score}/100)!`, { score })
        };
      } catch {
        // fall through
      }
    }

    return this.buildOfflinePrePublishAudit(ctx, providerLabel);
  }

  private buildOfflinePrePublishAudit(ctx: PrePublishAiAuditContext, provider: string): PrePublishAiAuditResult {
    const imgCount = (ctx.images || []).length;
    const ruleSuffix = this.tr('core.listingAi.ruleEngineSuffix', 'Rule Engine');
    return {
      aiConversionScore: ctx.deterministicScore,
      coverPhotoVerdict: imgCount === 0
        ? this.tr('core.listingAi.deepAuditNoCover', 'No cover photo uploaded yet; add a bright main image with a clean background.')
        : (imgCount < 5
            ? this.tr('core.listingAi.deepAuditFewPhotos', `${imgCount} photo(s) uploaded; add scale and close-up detail angles to boost CTR and conversion.`, { count: imgCount })
            : this.tr('core.listingAi.deepAuditStrongPhotos', `${imgCount} photos look strong; verify cover contrast and visual focus.`, { count: imgCount })),
      missingPhotoAngles: imgCount < 5
        ? [
            this.tr('core.listingAi.deepAuditAngleScale', 'In-hand hold or ruler/object scale photo'),
            this.tr('core.listingAi.deepAuditAngleTexture', 'Close-up material and surface texture detail shot'),
            this.tr('core.listingAi.deepAuditAnglePackaging', 'Protective packaging / gift-ready presentation shot')
          ]
        : [],
      geoReadinessSummary: (ctx.description || '').length >= 300
        ? this.tr('core.listingAi.deepAuditGeoAdequate', 'Description length is solid for GEO; ensure gift recipient and room/use context appear in the first 2 paragraphs.')
        : this.tr('core.listingAi.deepAuditGeoShort', 'Description is brief; add usage setting and gift persona context for Etsy Gift Mode and AI Search recommendations.'),
      topActions: (ctx.topGaps || []).length > 0
        ? (ctx.topGaps || []).slice(0, 3)
        : [
            this.tr('core.listingAi.deepAuditFallbackAction1', 'Front-load core buyer search keywords in the first 55 chars of the title and target 130–139 chars.'),
            this.tr('core.listingAi.deepAuditFallbackAction2', 'Answer exact size (cm/inch), power/mechanism, and box contents directly inside the description.'),
            this.tr('core.listingAi.deepAuditFallbackAction3', 'Use 13 unique multi-word long-tail tags across buyer persona, style, gift occasion, and material.')
          ],
      isLive: false,
      provider: `${provider} (${ruleSuffix})`,
      message: this.tr('core.listingAi.deepAuditRuleSuccess', '⚡ Rule engine conversion audit complete.')
    };
  }

  /**
   * Shared 6-provider JSON/Multimodal dispatcher (DeepSeek, Evren, Gemini, OpenAI, Claude, Grok) with full usage tracking.
   */
  private dispatchJsonPrompt$(
    provider: string,
    activeApiKey: string,
    activeModel: string,
    systemInstruction: string,
    userPrompt: string,
    validImages: string[],
    opts: { maxTokens: number; temperature: number; moduleName: string }
  ): Observable<string> {
    const hasImages = validImages.length > 0;

    if (provider === 'DeepSeek' || provider === 'Evren') {
      return this.postDeepSeekOrEvren$(activeApiKey, activeModel, [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userPrompt }
      ], {
        maxTokens: opts.maxTokens,
        temperature: opts.temperature,
        jsonMode: true,
        moduleName: opts.moduleName
      });
    }

    if (provider === 'OpenAI') {
      const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
      for (const img of validImages) {
        userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
      }
      const body = {
        model: activeModel || 'gpt-4o',
        messages: [
          { role: 'system', content: systemInstruction },
          { role: 'user', content: hasImages ? userContent : userPrompt }
        ],
        temperature: opts.temperature,
        max_tokens: opts.maxTokens,
        response_format: { type: 'json_object' }
      };
      const headers = { 'Authorization': `Bearer ${activeApiKey}`, 'Content-Type': 'application/json' };
      return this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('OpenAI', activeModel || 'gpt-4o', opts.moduleName, res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
          }
          return this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', activeModel || 'gpt-4o');
        })
      );
    }

    if (provider === 'Claude') {
      return this.prepareInlineImageParts$(validImages).pipe(
        switchMap(imageParts => {
          const userContent: AnthropicRequestContentPartWire[] = imageParts.map(img => ({
            type: 'image',
            source: { type: 'base64', media_type: img.mimeType, data: img.data }
          }));
          userContent.push({ type: 'text', text: userPrompt });
          const body = {
            model: activeModel || 'claude-3-7-sonnet-20250219',
            max_tokens: opts.maxTokens,
            temperature: opts.temperature,
            system: systemInstruction,
            messages: [{ role: 'user', content: userContent }]
          };
          const headers = {
            'x-api-key': activeApiKey,
            'anthropic-version': '2023-06-01',
            'Content-Type': 'application/json',
            'anthropic-dangerous-direct-browser-access': 'true'
          };
          return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers });
        }),
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('Claude', activeModel || 'claude-3-7-sonnet-20250219', opts.moduleName, res.usage.input_tokens, res.usage.output_tokens);
          }
          return this.requireAiContent(res?.content, 'Claude', activeModel || 'claude-3-7-sonnet-20250219');
        })
      );
    }

    if (provider === 'Grok') {
      const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
      for (const img of validImages) {
        userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
      }
      const body = {
        model: activeModel || 'grok-3',
        messages: [
          { role: 'system', content: systemInstruction },
          { role: 'user', content: hasImages ? userContent : userPrompt }
        ],
        temperature: opts.temperature,
        max_tokens: opts.maxTokens
      };
      const headers = { 'Authorization': `Bearer ${activeApiKey}`, 'Content-Type': 'application/json' };
      return this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('Grok', activeModel || 'grok-3', opts.moduleName, res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
          }
          return this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', activeModel || 'grok-3');
        })
      );
    }

    const geminiModel = this.resolveGeminiModel(activeModel);
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(geminiModel)}:generateContent?key=${encodeURIComponent(activeApiKey)}`;
    return this.prepareInlineImageParts$(validImages).pipe(
      switchMap(imageParts => {
        const parts: GeminiPartWire[] = [{ text: userPrompt }];
        for (const img of imageParts) {
          parts.push({ inlineData: { mimeType: img.mimeType, data: img.data } });
        }
        const body = {
          systemInstruction: { parts: [{ text: systemInstruction }] },
          contents: [{ role: 'user', parts }],
          generationConfig: {
            temperature: opts.temperature,
            maxOutputTokens: opts.maxTokens,
            responseMimeType: 'application/json'
          }
        };
        return this.http.post<GeminiGenerateContentResponseWire>(url, body);
      }),
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', geminiModel, opts.moduleName, res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        return this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', geminiModel);
      })
    );
  }

  /**
   * Aggressively matches official Etsy Taxonomy Attributes (grounded strictly to possibleValues)
   * AND smartly detects Etsy Personalization settings & English buyer instructions.
   */
  public suggestAttributesAndPersonalization(ctx: AiAttributesPersonalizationContext): Observable<AiAttributesPersonalizationResult> {
    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingComplete', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (!hasLiveKey) {
      return of(this.buildOfflineAttributesAndPersonalization(ctx, provider));
    }

    const activeModel = this.getActiveModel(settings);
    const validImages = (ctx.images || []).filter(img => typeof img === 'string' && img.trim().length > 0).slice(0, 3);
    const hasImages = validImages.length > 0;

    const propertiesSpec = (ctx.properties || []).slice(0, 20).map(p => ({
      property_id: p.propertyId,
      name: p.displayName || p.name,
      max_values: p.isMultivalued ? Math.min(p.maxValuesAllowed || 3, 5) : 1,
      options: p.possibleValues.slice(0, 60).map(o => `${o.valueId}:${o.name}`)
    }));

    const sellerLang = this.sellerOutputLangLabel();
    const systemInstruction = `You are a Senior Etsy Taxonomy Attributes & Personalization Specialist.
Return ONLY valid JSON matching:
{
  "attributes": [
    { "property_id": <number>, "value_ids": [<number>, ...] }
  ],
  "is_personalizable": <boolean>,
  "personalization_is_required": <boolean>,
  "personalization_char_count_max": <integer 50-500>,
  "personalization_instructions": "<Natural English buyer instructions, max 256 chars, or empty string if is_personalizable is false>",
  "personalization_questions": [
    {
      "question_text": "<buyer-facing question, maximum 45 characters>",
      "question_type": "text_input" or "dropdown",
      "required": <boolean>,
      "instructions": "<maximum 120 characters for text_input; null for dropdown>",
      "max_allowed_characters": <integer 1-1024 for text_input; null for dropdown>,
      "options": ["<dropdown option>", "<dropdown option>"],
      "add_on_price": <number 0.20-500.00 USD or null>,
      "reasoning": "<one concise ${sellerLang} sentence explaining why this question helps this product>",
      "add_on_price_reason": "<short ${sellerLang} reason for the optional text-input surcharge, or null>"
    }
  ],
  "reasoning": "<1 concise ${sellerLang} sentence explaining the attribute & personalization choices>"
}

STRICT RULES:
1. AGGRESSIVE OFFICIAL ATTRIBUTE MATCHING:
   - For EVERY property listed in "OFFICIAL ETSY TAXONOMY PROPERTIES", select the closest matching official value_id(s) from its "options" array ("valueId:Name") so the listing appears in maximum Etsy search filters!
   - NEVER invent a property_id or value_id that is NOT present in the provided options list.
   - Respect max_values for each property (1 for single-select, up to max_values for multi-select).
2. SMART PERSONALIZATION DETECTION:
   - Decide whether personalization is genuinely useful for this product. Return at most 5 "personalization_questions"; return an empty array when it is not useful. Do not invent customization capabilities unsupported by the seller's notes or images.
   - "question_text" must be non-empty and <=45 characters. "question_type" is exactly "text_input" or "dropdown". "required" is true only when fulfilment depends on the answer.
   - For "text_input", include max_allowed_characters from 1 to 1024, instructions of at most 120 characters (or null), and options as an empty array. For "dropdown", provide at least two concrete options, set instructions and max_allowed_characters to null, and set add_on_price to null.
   - Suggest add_on_price only for optional text_input questions when the custom work clearly adds labor/material cost. Estimate a reasonable USD amount from the product price and seller-provided workload; if workload/pricing is not clear or no surcharge is justified, use null. Never add a surcharge to required questions or dropdowns. Valid range is $0.20-$500.00.
   - Include one short ${sellerLang} "reasoning" per question. If add_on_price is non-null, also explain its basis in "add_on_price_reason"; do not claim exact labor costs the seller did not provide.
   - Keep legacy is_personalizable, personalization_is_required, personalization_char_count_max, and personalization_instructions fields consistent for older clients. These legacy fields do not replace the new questions array.`;

    const userPrompt = `PRODUCT TITLE: "${ctx.title || '(Untitled)'}"
CATEGORY: "${ctx.category || ''}"
MATERIALS: "${ctx.materials || ''}"
SELLER NOTES: "${(ctx.sellerNotes || '').slice(0, 800)}"
DESCRIPTION EXCERPT: "${(ctx.description || '').slice(0, 800)}"
PHOTOS ATTACHED: ${hasImages ? 'YES — inspect colors, style, aesthetic, and wearable/customizable cues!' : 'NO'}

OFFICIAL ETSY TAXONOMY PROPERTIES (use ONLY these property_id and value_id numbers):
${JSON.stringify(propertiesSpec)}

Return ONLY the JSON object.`;

    const providerLabel = `${provider} (${activeModel})${hasImages && provider !== 'DeepSeek' && provider !== 'Evren' ? ' • 📷 Vision' : ''}`;
    return this.dispatchJsonPrompt$(provider, activeApiKey, activeModel, systemInstruction, userPrompt, validImages, {
      maxTokens: 1500,
      temperature: 0.25,
      moduleName: 'Fast Listing (Attributes & Personalization)'
    }).pipe(
      map(raw => this.parseAttributesPersonalizationPayload(raw, ctx, providerLabel)),
      timeout(this.aiRequestTimeoutMs),
      catchError(err => {
        appLogger.warn(`[EtsyListingAiService] Attributes & Personalization error (${provider}):`, err);
        const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
        if (unavailableError) return throwError(() => unavailableError);
        if (isStrict) {
          const detail = this.formatAiErrorMessage(provider, activeModel, err);
          return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
        }
        return of(this.buildOfflineAttributesAndPersonalization(ctx, provider));
      })
    );
  }

  private parseAttributesPersonalizationPayload(
    raw: string,
    ctx: AiAttributesPersonalizationContext,
    providerLabel: string
  ): AiAttributesPersonalizationResult {
    let clean = (raw || '').trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      try {
        const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1));
        const propMap = new Map(ctx.properties.map(p => [p.propertyId, p]));
        const grounded: AiSuggestedAttributeSelection[] = [];

        if (Array.isArray(parsed.attributes)) {
          for (const item of parsed.attributes) {
            const propId = Number(item?.property_id ?? item?.propertyId);
            const propDef = propMap.get(propId);
            if (!propDef) continue;

            const rawIds: number[] = Array.isArray(item?.value_ids)
              ? item.value_ids.map((v: unknown) => Number(v)).filter((v: number) => Number.isFinite(v) && v > 0)
              : (Number(item?.value_id) > 0 ? [Number(item.value_id)] : []);

            const maxAllowed = propDef.isMultivalued ? Math.max(1, propDef.maxValuesAllowed || 3) : 1;
            const validOptions = rawIds
              .map(id => propDef.possibleValues.find(o => o.valueId === id))
              .filter((o): o is { valueId: number; name: string; scaleId?: number | null } => !!o)
              .slice(0, maxAllowed);

            if (validOptions.length > 0) {
              grounded.push({
                propertyId: propId,
                valueIds: validOptions.map(o => o.valueId),
                values: validOptions.map(o => o.name),
                scaleId: validOptions[0].scaleId ?? null
              });
            }
          }
        }

        const personalizationQuestions = this.parsePersonalizationQuestions(parsed.personalization_questions);
        const isPersonalizable = !!parsed.is_personalizable || personalizationQuestions.length > 0;
        const personalizationIsRequired = isPersonalizable && !!parsed.personalization_is_required;
        const charMaxRaw = Number(parsed.personalization_char_count_max);
        const personalizationCharCountMax = Number.isFinite(charMaxRaw) && charMaxRaw >= 1
          ? Math.min(1024, Math.max(1, Math.round(charMaxRaw)))
          : 256;
        const rawInst = isPersonalizable ? String(parsed.personalization_instructions || '').trim() : '';
        const personalizationInstructions = rawInst.length > 256 ? rawInst.slice(0, 256).trim() : rawInst;

        return {
          attributes: grounded,
          personalizationQuestions,
          isPersonalizable,
          personalizationIsRequired,
          personalizationCharCountMax,
          personalizationInstructions,
          reasoning: typeof parsed.reasoning === 'string' ? parsed.reasoning.trim() : undefined,
          isLive: true,
          provider: providerLabel,
          message: isPersonalizable
            ? this.tr('core.listingAi.attributesLiveSuccessWithPers', `✨ Mapped ${grounded.length} official Etsy attributes and enabled Buyer Personalization!`, { count: grounded.length })
            : this.tr('core.listingAi.attributesLiveSuccess', `✨ Mapped ${grounded.length} official Etsy attributes!`, { count: grounded.length })
        };
      } catch {
        // fall through
      }
    }

    return this.buildOfflineAttributesAndPersonalization(ctx, providerLabel);
  }

  private parsePersonalizationQuestions(rawQuestions: unknown): AiSuggestedPersonalizationQuestion[] {
    if (!Array.isArray(rawQuestions)) return [];

    const parsed: AiSuggestedPersonalizationQuestion[] = [];
    for (const raw of rawQuestions.slice(0, 5)) {
      if (!raw || typeof raw !== 'object') continue;
      const item = raw as Record<string, unknown>;
      const questionText = String(item['question_text'] ?? item['questionText'] ?? '').trim();
      const questionType = item['question_type'] ?? item['questionType'];
      const required = item['required'] === true;
      const reasoning = typeof item['reasoning'] === 'string' ? item['reasoning'].trim() : '';
      if (!questionText || questionText.length > 45 || !reasoning) continue;
      if (questionType !== 'text_input' && questionType !== 'dropdown') continue;

      if (questionType === 'dropdown') {
        const options = Array.isArray(item['options'])
          ? [...new Set(item['options'].map(option => String(option).trim()).filter(Boolean))]
          : [];
        if (options.length < 2) continue;
        parsed.push({
          questionText,
          questionType,
          required,
          instructions: null,
          maxAllowedCharacters: null,
          options,
          addOnPrice: null,
          reasoning,
          addOnPriceReason: null
        });
        continue;
      }

      const maxAllowedCharacters = Number(item['max_allowed_characters'] ?? item['maxAllowedCharacters']);
      if (!Number.isInteger(maxAllowedCharacters) || maxAllowedCharacters < 1 || maxAllowedCharacters > 1024) continue;
      const rawInstructions = item['instructions'];
      const instructions = typeof rawInstructions === 'string' && rawInstructions.trim()
        ? rawInstructions.trim()
        : null;
      if (instructions && instructions.length > 120) continue;

      const rawAddOnPrice = item['add_on_price'] ?? item['addOnPrice'];
      const parsedAddOnPrice = rawAddOnPrice == null || rawAddOnPrice === '' ? null : Number(rawAddOnPrice);
      const addOnPriceCents = parsedAddOnPrice == null ? null : Math.round(parsedAddOnPrice * 100);
      const hasWholeCentAmount = parsedAddOnPrice != null && addOnPriceCents != null &&
        Math.abs(parsedAddOnPrice * 100 - addOnPriceCents) < 1e-8;
      const addOnPrice = !required && parsedAddOnPrice != null && Number.isFinite(parsedAddOnPrice) &&
        parsedAddOnPrice >= 0.2 && parsedAddOnPrice <= 500 && hasWholeCentAmount
        ? addOnPriceCents! / 100
        : null;

      parsed.push({
        questionText,
        questionType,
        required,
        instructions,
        maxAllowedCharacters,
        options: [],
        addOnPrice,
        reasoning,
        addOnPriceReason: addOnPrice == null || typeof item['add_on_price_reason'] !== 'string'
          ? null
          : item['add_on_price_reason'].trim()
      });
    }
    return parsed;
  }

  private buildOfflineAttributesAndPersonalization(
    ctx: AiAttributesPersonalizationContext,
    provider: string
  ): AiAttributesPersonalizationResult {
    const blob = `${ctx.title || ''} ${ctx.sellerNotes || ''} ${ctx.description || ''} ${ctx.materials || ''}`.toLowerCase();
    const grounded: AiSuggestedAttributeSelection[] = [];

    for (const prop of (ctx.properties || [])) {
      const matched = prop.possibleValues.find(opt => blob.includes(opt.name.toLowerCase()));
      if (matched) {
        grounded.push({
          propertyId: prop.propertyId,
          valueIds: [matched.valueId],
          values: [matched.name],
          scaleId: matched.scaleId ?? null
        });
      }
    }

    // i18n-allow-tr-start
    const isWearableOrCustom = /\b(bracelet|bileklik|ring|yuzuk|yüzük|crown|taç|mask|helmet|custom|personalized|kişiselleştir|isimli|özel\s*isim)\b/i.test(blob);
    // i18n-allow-tr-end
    const ruleSuffix = this.tr('core.listingAi.ruleEngineSuffix', 'Rule Engine');
    return {
      attributes: grounded,
      personalizationQuestions: [],
      isPersonalizable: isWearableOrCustom,
      personalizationIsRequired: false,
      personalizationCharCountMax: 256,
      personalizationInstructions: isWearableOrCustom
        ? 'Please enter your exact measurement (in cm or inches) or custom name/color preference here.'
        : '',
      isLive: false,
      provider: `${provider} (${ruleSuffix})`,
      message: this.tr('core.listingAi.attributesRuleSuccess', `⚡ Rule engine mapped ${grounded.length} official Etsy attributes.`, { count: grounded.length })
    };
  }

  /**
   * Generates unique, SEO-rich English Etsy Image Alt-Texts (125-240 chars, max 500 chars) for all gallery images in ONE batch call.
   */
  public generateGalleryAltTexts(ctx: AiGalleryAltTextContext): Observable<AiGalleryAltTextResult> {
    const images = Array.isArray(ctx.images) ? ctx.images : [];
    if (images.length === 0) {
      return of({
        altTexts: [],
        isLive: false,
        provider: 'Offline',
        message: this.tr('core.listingAi.altTextNeedImages', 'Upload at least 1 product photo to generate Alt-Text.')
      });
    }

    const settings = this.aiSettings.settings();
    const provider = settings.provider;
    const isStrict = settings.strictNeverOffline;
    const activeApiKey = this.getActiveApiKey(settings);
    const hasLiveKey = provider !== 'Offline' && !!activeApiKey && activeApiKey.length > 10;

    if (isStrict && !hasLiveKey) {
      return throwError(() => new Error(this.tr('core.listingAi.strictKeyMissingComplete', `⚠️ Strict Live AI is enabled, but no ${provider} API key is configured.`, { provider })));
    }

    if (!hasLiveKey) {
      return of(this.buildOfflineGalleryAltTexts(ctx, provider));
    }

    const activeModel = this.getActiveModel(settings);
    const validImages = images.map(i => i.url).filter(u => typeof u === 'string' && u.trim().length > 0).slice(0, 3);
    const hasImages = validImages.length > 0;

    const systemInstruction = `You are an Etsy SEO & Visual Accessibility Specialist.
Generate unique, natural, descriptive English Image Alt-Texts for EVERY photo slot in this Etsy listing (both Etsy Search and Google Images index alt_text).
Return ONLY valid JSON:
{
  "alt_texts": ["<Photo 1 Alt-Text>", "<Photo 2 Alt-Text>", ...]
}

STRICT RULES:
- Return EXACTLY ${images.length} strings in "alt_texts" matching the exact order of the photos.
- 100% NATIVE ENGLISH (zero Turkish words).
- Length per alt-text: target 125–240 characters (STRICT MAX: 500 characters).
- Photo 1 (Cover): Describe the primary hero product clearly with core SEO keyword, material/finish, and setting.
- Subsequent photos: Vary the visual focus naturally (close-up craftsmanship detail, side/back angle, scale/room placement, gift presentation) — NEVER repeat identical alt-text across photos!
- NEVER start with "Image of" or "Photo of" — describe the product and scene directly.
- NEVER invent unconfirmed dimensions or electronic features.`;

    const slotList = images.map((img, i) => `Slot ${i + 1}${img.isCover ? ' (COVER)' : ''}: ${img.name || `image_${i + 1}.jpg`}`).join('\n');
    const userPrompt = `PRODUCT TITLE: "${ctx.title || '(Infer from attached photos)'}"
CATEGORY: "${ctx.category || ''}"
MATERIALS: "${ctx.materials || ''}"
SEO TAGS: "${(ctx.tags || []).slice(0, 10).join(', ')}"
SELLER NOTES: "${(ctx.sellerNotes || '').slice(0, 600)}"
TOTAL PHOTO SLOTS (${images.length}):
${slotList}

Return ONLY the JSON object with exactly ${images.length} unique English SEO alt_texts.`;

    const providerLabel = `${provider} (${activeModel})${hasImages && provider !== 'DeepSeek' && provider !== 'Evren' ? ' • 📷 Vision' : ''}`;
    return this.dispatchJsonPrompt$(provider, activeApiKey, activeModel, systemInstruction, userPrompt, validImages, {
      maxTokens: 1500,
      temperature: 0.4,
      moduleName: 'Fast Listing (Image Alt-Text SEO)'
    }).pipe(
      map(raw => this.parseGalleryAltTextsPayload(raw, ctx, providerLabel)),
      timeout(this.aiRequestTimeoutMs),
      catchError(err => {
        appLogger.warn(`[EtsyListingAiService] Alt-Text generation error (${provider}):`, err);
        const unavailableError = this.getUnavailableAiError(provider, activeModel, err);
        if (unavailableError) return throwError(() => unavailableError);
        if (isStrict) {
          const detail = this.formatAiErrorMessage(provider, activeModel, err);
          return throwError(() => new Error(this.tr('core.listingAi.strictLiveApiError', `❌ Live AI API Error (${provider} - ${activeModel}): ${detail}.`, { provider, model: activeModel, detail })));
        }
        return of(this.buildOfflineGalleryAltTexts(ctx, provider));
      })
    );
  }

  private parseGalleryAltTextsPayload(raw: string, ctx: AiGalleryAltTextContext, providerLabel: string): AiGalleryAltTextResult {
    let clean = (raw || '').trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      try {
        const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1));
        const list = Array.isArray(parsed.alt_texts) ? parsed.alt_texts : (Array.isArray(parsed.altTexts) ? parsed.altTexts : []);
        const fallback = this.buildOfflineGalleryAltTexts(ctx, providerLabel).altTexts;
        const normalized = ctx.images.map((_, idx) => {
          const candidate = String(list[idx] || '').replace(/\s+/g, ' ').trim();
          const chosen = candidate || fallback[idx] || '';
          return chosen.length > 500 ? chosen.slice(0, 500).trim() : chosen;
        });

        if (normalized.some(Boolean)) {
          return {
            altTexts: normalized,
            isLive: true,
            provider: providerLabel,
            message: this.tr('core.listingAi.altTextLiveSuccess', `🖼️ Generated SEO-compliant English Alt-Text for ${normalized.length} photo(s)!`, { count: normalized.length })
          };
        }
      } catch {
        // fall through
      }
    }

    return this.buildOfflineGalleryAltTexts(ctx, providerLabel);
  }

  private buildOfflineGalleryAltTexts(ctx: AiGalleryAltTextContext, provider: string): AiGalleryAltTextResult {
    const baseName = (ctx.title || 'Handcrafted Artisan Item').replace(/\s+/g, ' ').trim().slice(0, 90);
    const mat = (ctx.materials || '').trim();
    const angles = [
      'Front hero view showcasing full design and finish',
      'Close-up craftsmanship detail highlighting surface texture',
      'Side angle view showing sculptural depth and proportions',
      'Lifestyle room placement and desk display perspective',
      'Alternate angle highlighting fine handmade details',
      'Detail shot showing clean build quality and finish',
      'Display presentation ideal for gifting and decor',
      'Full studio view highlighting balanced silhouette',
      'Artisan workshop detail view',
      'Final showcase view ready for gift giving'
    ];
    const altTexts = ctx.images.map((_, idx) => {
      const angle = angles[idx % angles.length];
      const text = mat ? `${baseName} crafted from ${mat} — ${angle}.` : `${baseName} — ${angle}.`;
      return text.slice(0, 500);
    });
    return {
      altTexts,
      isLive: false,
      provider: `${provider} (${this.tr('core.listingAi.ruleEngineSuffix', 'Rule Engine')})`,
      message: this.tr('core.listingAi.altTextRuleSuccess', `⚡ Generated baseline SEO Alt-Text for ${altTexts.length} photo(s).`, { count: altTexts.length })
    };
  }

  private formatAiErrorMessage(provider: string, model: string, err: unknown): string {
    const e = (err ?? {}) as AiErrorEnvelope;
    const rawDetail = e?.error?.errorMessage || e?.error?.error?.message || e?.error?.message || e?.message || this.tr('core.listingAi.modelNoResponse', 'Model did not respond');
    if (provider === 'DeepSeek') {
      const lower = String(rawDetail).toLowerCase();
      const currentKey = this.getActiveApiKey(this.aiSettings.settings());
      const keySuffix = currentKey ? this.tr('core.listingAi.deepSeekKeySuffix', `(Saved key ends with: ...${currentKey.slice(-4)})`, { suffix: currentKey.slice(-4) }) : this.tr('core.listingAi.deepSeekKeyEmpty', '(Saved key is empty)');
      if (e?.status === 401 || lower.includes('authentication') || lower.includes('invalid') || lower.includes('api key')) {
        return this.tr('core.listingAi.deepSeekAuthError', `Authentication Error (401): Invalid DeepSeek API key ${keySuffix}.`, { keySuffix });
      }
      if (e?.status === 402 || lower.includes('insufficient') || lower.includes('balance')) {
        return this.tr('core.listingAi.deepSeekBalanceError', 'Insufficient Balance (402): Please top up your DeepSeek account.');
      }
    }
    return rawDetail;
  }

  private getUnavailableAiError(provider: string, model: string, err: unknown): Error | null {
    const e = (err ?? {}) as AiErrorEnvelope;
    const status = Number(
      e?.status ?? e?.error?.code ?? e?.error?.status ?? e?.error?.error?.code ?? e?.error?.error?.status
    );
    const details = [
      e?.name,
      e?.message,
      e?.error?.message,
      e?.error?.errorMessage,
      e?.error?.error?.message,
      e?.error?.status,
      e?.error?.error?.status
    ].filter(Boolean).join(' ').toLowerCase();
    const isEmptyContent = /ai_empty_content|empty (?:model )?response|empty content|no user-visible content|content.{0,20}empty|bo\u015f\s+(?:yan\u0131t|cevap|i\u00e7erik)|i\u00e7eri\u011fi\s+bo\u015f/.test(details);
    const isUnavailable = isEmptyContent || [0, 408, 429, 502, 503, 504].includes(status) ||
      /timeout|timed out|deadline exceeded|unavailable|high demand|overloaded|temporarily unavailable|zaman \u0061\u015f\u0131m\u0131|yan\u0131t al\u0131namad\u0131|yan\u0131t vermedi|y\u00fcksek talep|capacity/.test(details);

    if (!isUnavailable) return null;

    const message = isEmptyContent
      ? this.tr(
        'core.listingAi.modelEmptyContent',
        '⚠️ {{provider}} ({{model}}) returned an empty response. This operation was not completed and no model result was received. Please try again or choose another model.',
        { provider, model }
      )
      : this.tr(
        'core.listingAi.modelUnavailable',
        '⚠️ {{provider}} ({{model}}) did not respond or timed out. This operation was not completed and no model result was received. Please try again shortly or choose another model.',
        { provider, model }
      );
    return new Error(message.replace(/\{\{provider\}\}/g, provider).replace(/\{\{model\}\}/g, model));
  }

  private requireAiContent(content: unknown, provider: string, model: string): string {
    const textParts: string[] = [];
    const appendText = (part: unknown): void => {
      if (typeof part === 'string') {
        textParts.push(part);
      } else if (typeof part === 'object' && part !== null && 'text' in part && typeof part.text === 'string') {
        textParts.push(part.text);
      }
    };

    if (Array.isArray(content)) {
      content.forEach(appendText);
    } else {
      appendText(content);
    }

    const text = textParts.join('\n').trim();
    if (!text) {
      throw new Error(`AI_EMPTY_CONTENT:${provider}:${model}`);
    }
    return text;
  }

  private getActiveApiKey(settings: Partial<AiOptimizationSettings> | null | undefined): string {
    switch (settings?.provider) {
      case 'DeepSeek':
        return (settings?.deepSeekApiKey || '').trim();
      case 'Evren':
        return (settings?.evrenApiKey || '').trim();
      case 'OpenAI':
        return (settings?.openAiApiKey || '').trim();
      case 'Claude':
        return (settings?.claudeApiKey || '').trim();
      case 'Grok':
        return (settings?.grokApiKey || '').trim();
      case 'Gemini':
      default:
        return (settings?.geminiApiKey || '').trim();
    }
  }

  private getActiveModel(settings: Partial<AiOptimizationSettings> | null | undefined): string {
    const customModel = (settings?.customModel || '').trim();
    if (customModel) {
      return customModel;
    }

    switch (settings?.provider) {
      case 'DeepSeek':
        return (settings?.deepSeekModel || 'DeepSeek-V4-Flash').trim();
      case 'Evren':
        return (settings?.evrenModel || 'deepseek-v4.1-flash').trim();
      case 'OpenAI':
        return (settings?.openAiModel || 'gpt-4o').trim();
      case 'Claude':
        return (settings?.claudeModel || 'claude-3-7-sonnet').trim();
      case 'Grok':
        return (settings?.grokModel || 'grok-3').trim();
      case 'Gemini':
      default:
        return (settings?.geminiModel || 'gemini-2.5-flash').trim();
    }
  }

  private providerSupportsVision(provider: string): boolean {
    return provider !== 'DeepSeek' && provider !== 'Evren' && provider !== 'Offline';
  }

  private isEvrenActive(apiKey: string): boolean {
    return this.aiSettings.settings().provider === 'Evren' ||
      (apiKey || '').trim().toLowerCase().startsWith('evren_llm_');
  }

  private postDeepSeekOrEvren$(
    apiKey: string,
    model: string,
    messages: { role: string; content: string }[],
    opts: { maxTokens: number; temperature: number; jsonMode?: boolean; moduleName: string }
  ): Observable<string> {
    if (this.isEvrenActive(apiKey)) {
      const evrenModel = (model || 'deepseek-v4.1-flash').trim();
      return this.http.post<OpenAiChatResponseWire>(`${environment.apiBaseUrl}/api/ai/evren/chat-completions`, {
        apiKey: apiKey.trim(),
        model: evrenModel,
        messages,
        maxTokens: opts.maxTokens,
        temperature: opts.temperature,
        jsonMode: !!opts.jsonMode,
        moduleName: opts.moduleName
      }).pipe(
        map(res => {
          if (res?.success === false) {
            throw new Error(res?.message || this.tr('core.listingAi.providerNoResponse', 'EVREN did not respond', { provider: 'EVREN' }));
          }

          return this.requireAiContent(res?.content ?? res?.choices?.[0]?.message?.content, 'EVREN', evrenModel);
        })
      );
    }

    const normalizedModel = this.normalizeDeepSeekModelName(model);
    const body: OpenAiChatRequestWire = {
      model: normalizedModel,
      messages,
      max_tokens: opts.maxTokens
    };
    if (normalizedModel !== 'deepseek-reasoner') {
      body.temperature = opts.temperature;
      if (opts.jsonMode) {
        body.response_format = { type: 'json_object' };
      }
    }
    const headers = {
      'Authorization': `Bearer ${apiKey}`,
      'Content-Type': 'application/json'
    };
    return this.http.post<OpenAiChatResponseWire>('https://api.deepseek.com/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('DeepSeek', normalizedModel, opts.moduleName, res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        return this.requireAiContent(res?.choices?.[0]?.message?.content, 'DeepSeek', normalizedModel);
      })
    );
  }

  private normalizeDeepSeekModelName(model?: string): string {
    const m = (model || '').toLowerCase().trim();
    if (m.includes('reasoner') || m.includes('r1') || m.includes('pro')) {
      return 'deepseek-reasoner';
    }
    return 'deepseek-chat';
  }

  private parseTagsJsonResponse(raw: string, fallbackInput: string): string[] {
    return parseTagsJsonResponseHelper(raw, fallbackInput);
  }

  private parseCompleteListingJsonResponse(raw: string, fallbackInput: string, materials?: string, options?: CompleteListingOptions): any {
    if (!raw) return this.generateRuleBasedComplete(fallbackInput, materials, options);
    let clean = raw.trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      clean = clean.substring(firstBrace, lastBrace + 1);
    }

    try {
      return JSON.parse(clean);
    } catch {
      return this.generateRuleBasedComplete(fallbackInput, materials, options);
    }
  }

  private normalizeTitleSuggestionsArray(rawSuggestions: unknown, fallbackTitle?: string): AiTitleSuggestionOption[] {
    return normalizeTitleSuggestionsArrayHelper(
      rawSuggestions,
      this.getDefaultTitleAngles(),
      this.tr.bind(this),
      fallbackTitle
    );
  }

  private parseTitleSuggestionsPayload(raw: string, fallbackInput: string, _category?: string): { title: string; titleSuggestions: AiTitleSuggestionOption[] } {
    return parseTitleSuggestionsPayloadHelper(
      raw,
      fallbackInput,
      this.getDefaultTitleAngles(),
      this.tr.bind(this)
    );
  }

  private competitorBadge(intel?: DistilledCompetitorPromptContext | null): string {
    return intel && intel.activeCompetitorCount > 0
      ? this.tr('core.listingAi.competitorBadge', ` • 📊 ${intel.activeCompetitorCount} Competitors`, { count: intel.activeCompetitorCount })
      : '';
  }

  private filterForbiddenTags(tags: unknown, intel?: DistilledCompetitorPromptContext | null): string[] {
    const list = Array.isArray(tags) ? tags : [];
    const forbidden = intel?.forbiddenShopNames;
    if (!forbidden?.length) return list;
    return list.filter(t => !this.competitorIntelSvc.containsForbiddenShopName(String(t ?? ''), forbidden));
  }

  private appendCompetitorBlock(userPrompt: string, intel?: DistilledCompetitorPromptContext | null): string {
    return appendCompetitorBlockHelper(userPrompt, intel);
  }

  private buildTitlePrompts(ctx: AiTitleContext, visionEnabled = true): { systemInstruction: string; userPrompt: string } {
    return buildTitlePromptsHelper(ctx, this.getDefaultTitleAngles(), visionEnabled);
  }

  private buildTagsPrompts(ctx: AiTagsContext): { systemInstruction: string; userPrompt: string } {
    return buildTagsPromptsHelper(ctx);
  }

  private callDeepSeekForTitle(ctx: AiTitleContext, apiKey: string, model: string): Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }> {
    const { systemInstruction, userPrompt } = this.buildTitlePrompts(ctx, false);

    return this.postDeepSeekOrEvren$(apiKey, model, [
      { role: 'system', content: systemInstruction },
      { role: 'user', content: userPrompt }
    ], {
      maxTokens: 900,
      temperature: 0.35,
      jsonMode: true,
      moduleName: 'Fast Listing (Title Generation)'
    }).pipe(
      map(raw => this.parseTitleSuggestionsPayload(raw, ctx.input, ctx.category))
    );
  }

  private callOpenAiForTitle(ctx: AiTitleContext, images: string[], apiKey: string, model: string): Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }> {
    const { systemInstruction, userPrompt } = this.buildTitlePrompts(ctx);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'gpt-4o',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: images.length > 0 ? userContent : userPrompt }
      ],
      temperature: 0.35,
      max_tokens: 900,
      response_format: { type: 'json_object' }
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('OpenAI', model || 'gpt-4o', 'Fast Listing (Title Generation)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', model || 'gpt-4o');
        return this.parseTitleSuggestionsPayload(raw, ctx.input, ctx.category);
      })
    );
  }

  private callClaudeForTitle(ctx: AiTitleContext, images: string[], apiKey: string, model: string): Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }> {
    const { systemInstruction, userPrompt } = this.buildTitlePrompts(ctx);
    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const userContent: AnthropicRequestContentPartWire[] = imageParts.map(img => ({
          type: 'image',
          source: { type: 'base64', media_type: img.mimeType, data: img.data }
        }));
        userContent.push({ type: 'text', text: userPrompt });
        const body = {
          model: model || 'claude-3-7-sonnet-20250219',
          max_tokens: 900,
          temperature: 0.35,
          system: systemInstruction,
          messages: [{ role: 'user', content: userContent }]
        };
        const headers = {
          'x-api-key': apiKey,
          'anthropic-version': '2023-06-01',
          'Content-Type': 'application/json',
          'anthropic-dangerous-direct-browser-access': 'true'
        };
        return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers });
      }),
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Claude', model || 'claude-3-7-sonnet-20250219', 'Fast Listing (Title Generation)', res.usage.input_tokens, res.usage.output_tokens);
        }
        const raw = this.requireAiContent(res?.content, 'Claude', model || 'claude-3-7-sonnet-20250219');
        return this.parseTitleSuggestionsPayload(raw, ctx.input, ctx.category);
      })
    );
  }

  private callGrokForTitle(ctx: AiTitleContext, images: string[], apiKey: string, model: string): Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }> {
    const { systemInstruction, userPrompt } = this.buildTitlePrompts(ctx);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'grok-3',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: images.length > 0 ? userContent : userPrompt }
      ],
      temperature: 0.35,
      max_tokens: 900
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Grok', model || 'grok-3', 'Fast Listing (Title Generation)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', model || 'grok-3');
        return this.parseTitleSuggestionsPayload(raw, ctx.input, ctx.category);
      })
    );
  }

  private callDeepSeekForTags(ctx: AiTagsContext, apiKey: string, model: string): Observable<string[]> {
    const { systemInstruction, userPrompt } = this.buildTagsPrompts(ctx);

    return this.postDeepSeekOrEvren$(apiKey, model, [
      { role: 'system', content: systemInstruction },
      { role: 'user', content: userPrompt }
    ], {
      maxTokens: 1000,
      temperature: 0.3,
      moduleName: 'Fast Listing (13 Tags Generation)'
    }).pipe(
      map(raw => this.parseTagsJsonResponse(raw || '[]', ctx.input))
    );
  }

  private callOpenAiForTags(ctx: AiTagsContext, apiKey: string, model: string): Observable<string[]> {
    const { systemInstruction, userPrompt } = this.buildTagsPrompts(ctx);
    const body = {
      model: model || 'gpt-4o',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userPrompt }
      ],
      temperature: 0.3,
      max_tokens: 1000
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('OpenAI', model || 'gpt-4o', 'Fast Listing (13 Tags Generation)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', model || 'gpt-4o');
        return this.parseTagsJsonResponse(raw, ctx.input);
      })
    );
  }

  private callClaudeForTags(ctx: AiTagsContext, apiKey: string, model: string): Observable<string[]> {
    const { systemInstruction, userPrompt } = this.buildTagsPrompts(ctx);
    const body = {
      model: model || 'claude-3-7-sonnet-20250219',
      max_tokens: 1000,
      temperature: 0.3,
      system: systemInstruction,
      messages: [{ role: 'user', content: userPrompt }]
    };
    const headers = {
      'x-api-key': apiKey,
      'anthropic-version': '2023-06-01',
      'Content-Type': 'application/json',
      'anthropic-dangerous-direct-browser-access': 'true'
    };
    return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Claude', model || 'claude-3-7-sonnet-20250219', 'Fast Listing (13 Tags Generation)', res.usage.input_tokens, res.usage.output_tokens);
        }
        const raw = this.requireAiContent(res?.content, 'Claude', model || 'claude-3-7-sonnet-20250219');
        return this.parseTagsJsonResponse(raw, ctx.input);
      })
    );
  }

  private callGrokForTags(ctx: AiTagsContext, apiKey: string, model: string): Observable<string[]> {
    const { systemInstruction, userPrompt } = this.buildTagsPrompts(ctx);
    const body = {
      model: model || 'grok-3',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userPrompt }
      ],
      temperature: 0.3,
      max_tokens: 1000
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Grok', model || 'grok-3', 'Fast Listing (13 Tags Generation)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', model || 'grok-3');
        return this.parseTagsJsonResponse(raw, ctx.input);
      })
    );
  }

  private formatProcessingDuration(shippingInfo?: AiShippingContext): string | null {
    return formatProcessingDurationHelper(shippingInfo);
  }

  private formatDeliveryDuration(shippingInfo?: AiShippingContext): string | null {
    return formatDeliveryDurationHelper(shippingInfo);
  }

  private buildShippingPromptBlock(shippingInfo?: AiShippingContext): { ruleInstruction: string; contextBlock: string } {
    return buildShippingPromptBlockHelper(shippingInfo);
  }

  private buildDescriptionPrompts(ctx: AiDescriptionContext, visionEnabled = true): { systemInstruction: string; userPrompt: string } {
    return buildDescriptionPromptsHelper(ctx, this.sellerOutputLangLabel(), this.tr.bind(this), visionEnabled);
  }

  private buildCompleteListingPrompts(
    input: string,
    materials?: string,
    options?: CompleteListingOptions,
    visionEnabled = true
  ): { systemInstruction: string; userPrompt: string } {
    return buildCompleteListingPromptsHelper(
      input,
      this.sellerOutputLangLabel(),
      this.getDefaultTitleAngles(),
      this.tr.bind(this),
      materials,
      options,
      visionEnabled
    );
  }

  private parseDescriptionResponsePayload(raw: string, ctx: AiDescriptionContext): { description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string } {
    return parseDescriptionResponsePayloadHelper(raw, ctx, this.tr.bind(this));
  }

  public extractQuestionsFromWarnings(warnings: string[]): string[] {
    return extractQuestionsFromWarningsHelper(warnings, this.tr.bind(this));
  }

  public sanitizeEtsyPlainText(raw: string): string {
    return sanitizeEtsyPlainTextHelper(raw);
  }

  private removeUnansweredSellerFaq(description: string): string {
    return removeUnansweredSellerFaqHelper(description);
  }

  private hasUnansweredSellerPlaceholder(text: string): boolean {
    return hasUnansweredSellerPlaceholderHelper(text);
  }

  private detectMissingCustomerInfoWarnings(
    title: string,
    notes?: string,
    materials?: string,
    variationsSummary?: string,
    isDigital?: boolean,
    hasImages?: boolean
  ): string[] {
    return detectMissingCustomerInfoWarningsHelper(
      this.tr.bind(this),
      title,
      notes,
      materials,
      variationsSummary,
      isDigital,
      hasImages
    );
  }

  private prepareInlineImageParts$(images: string[]): Observable<{ mimeType: string; data: string }[]> {
    const selected = (images || []).filter(Boolean).slice(0, 3);
    if (selected.length === 0) return of([]);

    const convertSingle = async (img: string): Promise<{ mimeType: string; data: string } | null> => {
      if (img.startsWith('data:')) {
        const match = img.match(/^data:(image\/[a-zA-Z0-9.+-]+);base64,(.+)$/);
        return match ? { mimeType: match[1], data: match[2] } : null;
      }
      if (img.startsWith('http://') || img.startsWith('https://')) {
        const controller = new AbortController();
        const timer = setTimeout(() => controller.abort(), 3500);
        try {
          const resp = await fetch(img, { signal: controller.signal });
          if (!resp.ok) return null;
          const blob = await resp.blob();
          const dataUrl = await new Promise<string>((resolve, reject) => {
            const reader = new FileReader();
            reader.onloadend = () => resolve(String(reader.result || ''));
            reader.onerror = () => reject(reader.error);
            reader.readAsDataURL(blob);
          });
          const match = dataUrl.match(/^data:(image\/[a-zA-Z0-9.+-]+);base64,(.+)$/);
          return match ? { mimeType: match[1], data: match[2] } : null;
        } catch {
          return null;
        } finally {
          clearTimeout(timer);
        }
      }
      return null;
    };

    return from(Promise.all(selected.map(convertSingle))).pipe(
      map(items => items.filter((x): x is { mimeType: string; data: string } => x !== null))
    );
  }

  private callDeepSeekForDescription(ctx: AiDescriptionContext, apiKey: string, model: string): Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }> {
    const { systemInstruction, userPrompt } = this.buildDescriptionPrompts(ctx, false);

    return this.postDeepSeekOrEvren$(apiKey, model, [
      { role: 'system', content: systemInstruction },
      { role: 'user', content: userPrompt }
    ], {
      maxTokens: 2500,
      temperature: 0.45,
      jsonMode: true,
      moduleName: 'Fast Listing (Description Generation)'
    }).pipe(
      map(text => this.parseDescriptionResponsePayload(text, ctx))
    );
  }

  private callDeepSeekForComplete(input: string, apiKey: string, model: string, materials?: string, options?: CompleteListingOptions): Observable<any> {
    const { systemInstruction, userPrompt } = this.buildCompleteListingPrompts(input, materials, options, false);

    return this.postDeepSeekOrEvren$(apiKey, model, [
      { role: 'system', content: systemInstruction },
      { role: 'user', content: userPrompt }
    ], {
      maxTokens: 3500,
      temperature: 0.4,
      jsonMode: true,
      moduleName: 'Fast Listing (Complete Listing)'
    }).pipe(
      map(raw => this.parseCompleteListingJsonResponse(raw || '{}', input, materials, options))
    );
  }

  private resolveGeminiModel(model: string): string {
    const m = (model || '').trim();
    if (m === 'gemini-2.5-pro' || !m) {
      return 'gemini-2.5-flash';
    }
    return m;
  }

  private callGeminiForTitle(ctx: AiTitleContext, images: string[], apiKey: string, model: string): Observable<{ title: string; titleSuggestions: AiTitleSuggestionOption[] }> {
    const activeModel = this.resolveGeminiModel(model);
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(activeModel)}:generateContent?key=${encodeURIComponent(apiKey)}`;
    const { systemInstruction, userPrompt } = this.buildTitlePrompts(ctx);

    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const parts: GeminiPartWire[] = [{ text: userPrompt }];
        for (const img of imageParts) {
          parts.push({ inlineData: { mimeType: img.mimeType, data: img.data } });
        }
        const body = {
          systemInstruction: { parts: [{ text: systemInstruction }] },
          contents: [{ role: 'user', parts }],
          generationConfig: {
            temperature: 0.35,
            maxOutputTokens: 1000,
            responseMimeType: 'application/json'
          }
        };
        return this.http.post<GeminiGenerateContentResponseWire>(url, body);
      }),
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', activeModel, 'Fast Listing (Title Generation)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        const raw = this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', activeModel);
        return this.parseTitleSuggestionsPayload(raw, ctx.input, ctx.category);
      })
    );
  }

  private callGeminiForTags(ctx: AiTagsContext, apiKey: string, model: string): Observable<string[]> {
    const activeModel = this.resolveGeminiModel(model);
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(activeModel)}:generateContent?key=${encodeURIComponent(apiKey)}`;
    const { systemInstruction, userPrompt } = this.buildTagsPrompts(ctx);

    const body = {
      systemInstruction: { parts: [{ text: systemInstruction }] },
      contents: [{ role: 'user', parts: [{ text: userPrompt }] }],
      generationConfig: {
        temperature: 0.3,
        maxOutputTokens: 1500,
        responseMimeType: 'application/json'
      }
    };

    return this.http.post<GeminiGenerateContentResponseWire>(url, body).pipe(
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', activeModel, 'Fast Listing (13 Tags Generation)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        const raw = this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', activeModel);
        return this.parseTagsJsonResponse(raw, ctx.input);
      })
    );
  }

  private callGeminiForDescription(
    ctx: AiDescriptionContext,
    images: string[],
    apiKey: string,
    model: string
  ): Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }> {
    const activeModel = this.resolveGeminiModel(model);
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(activeModel)}:generateContent?key=${encodeURIComponent(apiKey)}`;
    const { systemInstruction, userPrompt } = this.buildDescriptionPrompts(ctx);

    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const parts: GeminiPartWire[] = [{ text: userPrompt }];
        for (const img of imageParts) {
          parts.push({ inlineData: { mimeType: img.mimeType, data: img.data } });
        }
        const body = {
          systemInstruction: { parts: [{ text: systemInstruction }] },
          contents: [{ role: 'user', parts }],
          generationConfig: {
            temperature: 0.45,
            maxOutputTokens: 2500,
            responseMimeType: 'application/json'
          }
        };
        return this.http.post<GeminiGenerateContentResponseWire>(url, body);
      }),
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', activeModel, 'Fast Listing (Description Vision)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        const raw = this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', activeModel);
        return this.parseDescriptionResponsePayload(raw, ctx);
      })
    );
  }

  private callGeminiForComplete(
    input: string,
    images: string[],
    apiKey: string,
    model: string,
    materials?: string,
    options?: CompleteListingOptions
  ): Observable<any> {
    const activeModel = this.resolveGeminiModel(model);
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(activeModel)}:generateContent?key=${encodeURIComponent(apiKey)}`;
    const { systemInstruction, userPrompt } = this.buildCompleteListingPrompts(input, materials, options);

    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const parts: GeminiPartWire[] = [{ text: userPrompt }];
        for (const img of imageParts) {
          parts.push({ inlineData: { mimeType: img.mimeType, data: img.data } });
        }
        const body = {
          systemInstruction: { parts: [{ text: systemInstruction }] },
          contents: [{ role: 'user', parts }],
          generationConfig: {
            temperature: 0.4,
            maxOutputTokens: 3500,
            responseMimeType: 'application/json'
          }
        };
        return this.http.post<GeminiGenerateContentResponseWire>(url, body);
      }),
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', activeModel, 'Fast Listing (Complete Listing Vision)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        const raw = this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', activeModel);
        return this.parseCompleteListingJsonResponse(raw, input, materials, options);
      })
    );
  }

  private callOpenAiForDescriptionMultimodal(
    ctx: AiDescriptionContext,
    images: string[],
    apiKey: string,
    model: string
  ): Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }> {
    const { systemInstruction, userPrompt } = this.buildDescriptionPrompts(ctx);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'gpt-4o',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userContent }
      ],
      temperature: 0.45,
      max_tokens: 2500,
      response_format: { type: 'json_object' }
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('OpenAI', model || 'gpt-4o', 'Fast Listing (Description Vision)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', model || 'gpt-4o');
        return this.parseDescriptionResponsePayload(raw, ctx);
      })
    );
  }

  private callOpenAiForCompleteMultimodal(
    input: string,
    images: string[],
    apiKey: string,
    model: string,
    materials?: string,
    options?: CompleteListingOptions
  ): Observable<any> {
    const { systemInstruction, userPrompt } = this.buildCompleteListingPrompts(input, materials, options);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'gpt-4o',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userContent }
      ],
      temperature: 0.4,
      max_tokens: 3500,
      response_format: { type: 'json_object' }
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('OpenAI', model || 'gpt-4o', 'Fast Listing (Complete Listing Vision)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', model || 'gpt-4o');
        return this.parseCompleteListingJsonResponse(raw, input, materials, options);
      })
    );
  }

  private callClaudeForDescriptionMultimodal(
    ctx: AiDescriptionContext,
    images: string[],
    apiKey: string,
    model: string
  ): Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }> {
    const { systemInstruction, userPrompt } = this.buildDescriptionPrompts(ctx);
    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const userContent: AnthropicRequestContentPartWire[] = imageParts.map(img => ({
          type: 'image',
          source: { type: 'base64', media_type: img.mimeType, data: img.data }
        }));
        userContent.push({ type: 'text', text: userPrompt });
        const body = {
          model: model || 'claude-3-7-sonnet-20250219',
          max_tokens: 2500,
          temperature: 0.45,
          system: systemInstruction,
          messages: [{ role: 'user', content: userContent }]
        };
        const headers = {
          'x-api-key': apiKey,
          'anthropic-version': '2023-06-01',
          'Content-Type': 'application/json',
          'anthropic-dangerous-direct-browser-access': 'true'
        };
        return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers });
      }),
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Claude', model || 'claude-3-7-sonnet-20250219', 'Fast Listing (Description Vision)', res.usage.input_tokens, res.usage.output_tokens);
        }
        const raw = this.requireAiContent(res?.content, 'Claude', model || 'claude-3-7-sonnet-20250219');
        return this.parseDescriptionResponsePayload(raw, ctx);
      })
    );
  }

  private callClaudeForCompleteMultimodal(
    input: string,
    images: string[],
    apiKey: string,
    model: string,
    materials?: string,
    options?: CompleteListingOptions
  ): Observable<any> {
    const { systemInstruction, userPrompt } = this.buildCompleteListingPrompts(input, materials, options);
    return this.prepareInlineImageParts$(images).pipe(
      switchMap(imageParts => {
        const userContent: AnthropicRequestContentPartWire[] = imageParts.map(img => ({
          type: 'image',
          source: { type: 'base64', media_type: img.mimeType, data: img.data }
        }));
        userContent.push({ type: 'text', text: userPrompt });
        const body = {
          model: model || 'claude-3-7-sonnet-20250219',
          max_tokens: 3500,
          temperature: 0.4,
          system: systemInstruction,
          messages: [{ role: 'user', content: userContent }]
        };
        const headers = {
          'x-api-key': apiKey,
          'anthropic-version': '2023-06-01',
          'Content-Type': 'application/json',
          'anthropic-dangerous-direct-browser-access': 'true'
        };
        return this.http.post<AnthropicMessageResponseWire>('https://api.anthropic.com/v1/messages', body, { headers });
      }),
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Claude', model || 'claude-3-7-sonnet-20250219', 'Fast Listing (Complete Listing Vision)', res.usage.input_tokens, res.usage.output_tokens);
        }
        const raw = this.requireAiContent(res?.content, 'Claude', model || 'claude-3-7-sonnet-20250219');
        return this.parseCompleteListingJsonResponse(raw, input, materials, options);
      })
    );
  }

  private callGrokForDescriptionMultimodal(
    ctx: AiDescriptionContext,
    images: string[],
    apiKey: string,
    model: string
  ): Observable<{ description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string }> {
    const { systemInstruction, userPrompt } = this.buildDescriptionPrompts(ctx);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'grok-3',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userContent }
      ],
      temperature: 0.45,
      max_tokens: 2500
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Grok', model || 'grok-3', 'Fast Listing (Description Vision)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', model || 'grok-3');
        return this.parseDescriptionResponsePayload(raw, ctx);
      })
    );
  }

  private callGrokForCompleteMultimodal(
    input: string,
    images: string[],
    apiKey: string,
    model: string,
    materials?: string,
    options?: CompleteListingOptions
  ): Observable<any> {
    const { systemInstruction, userPrompt } = this.buildCompleteListingPrompts(input, materials, options);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPrompt }];
    for (const img of images.slice(0, 3)) {
      userContent.push({ type: 'image_url', image_url: { url: img, detail: 'auto' } });
    }
    const body = {
      model: model || 'grok-3',
      messages: [
        { role: 'system', content: systemInstruction },
        { role: 'user', content: userContent }
      ],
      temperature: 0.4,
      max_tokens: 3500
    };
    const headers = { 'Authorization': `Bearer ${apiKey}`, 'Content-Type': 'application/json' };
    return this.http.post<OpenAiChatResponseWire>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
      map(res => {
        if (res?.usage) {
          this.trackAiUsage('Grok', model || 'grok-3', 'Fast Listing (Complete Listing Vision)', res.usage.prompt_tokens, res.usage.completion_tokens, res.usage.total_tokens);
        }
        const raw = this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', model || 'grok-3');
        return this.parseCompleteListingJsonResponse(raw, input, materials, options);
      })
    );
  }

  private readonly ETSY_TAXONOMY_SYSTEM_PROMPT = `You are an expert official Etsy Taxonomy and Category Specialist with deep mastery of the Etsy Seller Taxonomy Tree (https://developers.etsy.com/documentation/reference#operation/getSellerTaxonomyNodes).

Your task is to accurately determine the single best official Etsy taxonomy category for a product, by analyzing whatever product data the seller provides:
1. Product Title (SEO keywords, physical item type)
2. Product Image (visual shape, materials, aesthetics, functional purpose)
3. Product Description (features, materials, size, intended use)

OFFICIAL ETSY TAXONOMY RULES:
- Etsy taxonomy requires selecting an official leaf category node from one of the 15 official Etsy root departments:
  1. Accessories
  2. Art & Collectibles
  3. Bags & Purses
  4. Bath & Beauty
  5. Books, Movies & Music
  6. Clothing
  7. Craft Supplies & Tools
  8. Electronics & Accessories
  9. Home & Living
  10. Jewelry
  11. Paper & Party Supplies
  12. Pet Supplies
  13. Shoes
  14. Toys & Games
  15. Weddings

CRITICAL INSTRUCTIONS:
1. The user message contains "OFFICIAL ETSY CATEGORY CANDIDATES" — real nodes fetched live from the Etsy Seller Taxonomy API (format "id: path").
   When this list is present, taxonomy_id and every alternative MUST be copied EXACTLY (id and path) from that list. NEVER invent or recall IDs from memory.
2. If no candidate list is present, return the best official category_path you know; set taxonomy_id to 0 if you are not certain of the exact official ID.
3. Examine the actual physical item and its primary function (e.g. a headphone stand with LED lights is a headphone stand, not a lamp).
4. If an image is provided, carefully inspect the visual shape, form, textures, and function. If NO image is provided (or you are a text-only model), determine the product strictly from the Product Title (primary signal) and Product Description, and choose the closest matching official leaf category for the named item — NEVER invent an unrelated category (such as Lamps or Lighting) that is not explicitly supported by the title.
5. Provide a clear 'reasoning' explaining why this Etsy taxonomy was selected (always consistent with the chosen taxonomy_id).
6. Suggest 2-3 realistic alternatives in 'alternatives' array (from the candidate list when present).`;

  private getTaxonomySystemPrompt(): string {
    const sellerLang = this.sellerOutputLangLabel();
    return `${this.ETSY_TAXONOMY_SYSTEM_PROMPT}

You MUST respond ONLY with a single valid JSON object matching this schema:
{
  "taxonomy_id": <number>,
  "category_path": "<Department > Subcategory > Specific Leaf>",
  "confidence_score": <number between 1 and 100>,
  "reasoning": "<Concise explanation in ${sellerLang} citing title/image/description clues>",
  "alternatives": [
    {"taxonomy_id": <number>, "category_path": "<Path>", "confidence_score": <number>}
  ]
}`;
  }

  private buildTaxonomyUserPrompt(title?: string, desc?: string, hasImage?: boolean, candidates: TaxonomyNodeLike[] = []): string {
    return buildTaxonomyUserPromptHelper(title, desc, hasImage, candidates);
  }

  private formatInputSourcesDescription(sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean }): string {
    return formatInputSourcesDescriptionHelper(sources, this.tr.bind(this));
  }

  private parseTaxonomyJsonResponse(raw: string): { taxonomy_id?: number; category_path?: string; confidence_score?: number; reasoning?: string; alternatives?: Array<{ id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }> } {
    return parseTaxonomyJsonResponseHelper(raw);
  }

  private callGeminiForCategoryMultimodal(
    title: string,
    desc: string,
    coverImage: string | null,
    apiKey: string,
    model: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const url = `https://generativelanguage.googleapis.com/v1beta/models/${encodeURIComponent(model)}:generateContent?key=${encodeURIComponent(apiKey)}`;
    const userPromptText = this.buildTaxonomyUserPrompt(title, desc, sources.hasImage, candidates);

    const parts: GeminiPartWire[] = [{ text: userPromptText }];
    if (coverImage && coverImage.startsWith('data:')) {
      const match = coverImage.match(/^data:(image\/[a-zA-Z+]+);base64,(.+)$/);
      if (match) {
        parts.push({
          inlineData: {
            mimeType: match[1],
            data: match[2]
          }
        });
      }
    }

    const body = {
      systemInstruction: { parts: [{ text: this.getTaxonomySystemPrompt() }] },
      contents: [{ role: 'user', parts }],
      generationConfig: {
        temperature: 0.2,
        maxOutputTokens: 1200,
        responseMimeType: 'application/json'
      }
    };

    return this.http.post<GeminiGenerateContentResponseWire>(url, body).pipe(
      map(res => {
        if (res?.usageMetadata) {
          this.trackAiUsage('Google Gemini', model, 'Fast Listing (Taxonomy Detection)', res.usageMetadata.promptTokenCount, res.usageMetadata.candidatesTokenCount, res.usageMetadata.totalTokenCount);
        }
        const rawText = this.requireAiContent(res?.candidates?.[0]?.content?.parts, 'Gemini', model);
        const parsed = this.parseTaxonomyJsonResponse(rawText);
        const sourcesText = this.formatInputSourcesDescription(sources);
        return {
          taxonomyId: Number(parsed.taxonomy_id) || 0,
          categoryPath: String(parsed.category_path || ''),
          confidenceScore: parsed.confidence_score || 95,
          reasoning: parsed.reasoning || this.tr('core.listingAi.categoryReasoningDefault', 'Determined by analyzing product title and attached visuals.'),
          providerUsed: `Google Gemini (${model})`,
          isLive: true,
          message: this.tr('core.listingAi.categoryLiveSuccess', `✨ Google Gemini (${model}) inspected ${sourcesText} and selected Etsy category: #${parsed.taxonomy_id} ${parsed.category_path}`, { provider: `Google Gemini (${model})`, sources: sourcesText, id: parsed.taxonomy_id, path: parsed.category_path }),
          inputSources: sources,
          alternatives: (parsed.alternatives || []).map((a: { id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }) => ({
            taxonomyId: Number(a.taxonomy_id) || 0,
            categoryPath: String(a.category_path || ''),
            confidenceScore: Number(a.confidence_score) || 80
          }))
        };
      })
    );
  }

  private callOpenAiForCategoryMultimodal(
    title: string,
    desc: string,
    coverImage: string | null,
    apiKey: string,
    model: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const url = 'https://api.openai.com/v1/chat/completions';
    const userPromptText = this.buildTaxonomyUserPrompt(title, desc, sources.hasImage, candidates);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPromptText }];

    if (coverImage) {
      userContent.push({
        type: 'image_url',
        image_url: { url: coverImage, detail: 'auto' }
      });
    }

    const body = {
      model: model || 'gpt-4o',
      messages: [
        { role: 'system', content: this.getTaxonomySystemPrompt() },
        { role: 'user', content: userContent }
      ],
      temperature: 0.2,
      max_tokens: 1000,
      response_format: { type: 'json_object' }
    };

    const headers = {
      'Authorization': `Bearer ${apiKey}`,
      'Content-Type': 'application/json'
    };

    return this.http.post<OpenAiChatResponseWire & AnthropicMessageResponseWire>(url, body, { headers }).pipe(
      map(res => {
        const rawText = this.requireAiContent(res?.choices?.[0]?.message?.content, 'OpenAI', model || 'gpt-4o');
        const parsed = this.parseTaxonomyJsonResponse(rawText);
        const sourcesText = this.formatInputSourcesDescription(sources);
        return {
          taxonomyId: Number(parsed.taxonomy_id) || 0,
          categoryPath: String(parsed.category_path || ''),
          confidenceScore: parsed.confidence_score || 95,
          reasoning: parsed.reasoning || this.tr('core.listingAi.categoryReasoningOpenAi', 'Determined by OpenAI vision & taxonomy analysis.'),
          providerUsed: `OpenAI (${model})`,
          isLive: true,
          message: this.tr('core.listingAi.categoryLiveSuccess', `✨ OpenAI (${model}) inspected ${sourcesText} and selected Etsy category: #${parsed.taxonomy_id} ${parsed.category_path}`, { provider: `OpenAI (${model})`, sources: sourcesText, id: parsed.taxonomy_id, path: parsed.category_path }),
          inputSources: sources,
          alternatives: (parsed.alternatives || []).map((a: { id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }) => ({
            taxonomyId: Number(a.taxonomy_id) || 0,
            categoryPath: String(a.category_path || ''),
            confidenceScore: Number(a.confidence_score) || 80
          }))
        };
      })
    );
  }

  private callClaudeForCategoryMultimodal(
    title: string,
    desc: string,
    coverImage: string | null,
    apiKey: string,
    model: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const url = 'https://api.anthropic.com/v1/messages';
    const userPromptText = this.buildTaxonomyUserPrompt(title, desc, sources.hasImage, candidates);
    const userContent: AnthropicRequestContentPartWire[] = [];

    if (coverImage && coverImage.startsWith('data:')) {
      const match = coverImage.match(/^data:(image\/[a-zA-Z+]+);base64,(.+)$/);
      if (match) {
        userContent.push({
          type: 'image',
          source: {
            type: 'base64',
            media_type: match[1],
            data: match[2]
          }
        });
      }
    }
    userContent.push({ type: 'text', text: userPromptText });

    const body = {
      model: model || 'claude-3-7-sonnet-20250219',
      max_tokens: 1000,
      temperature: 0.2,
      system: this.getTaxonomySystemPrompt(),
      messages: [{ role: 'user', content: userContent }]
    };

    const headers = {
      'x-api-key': apiKey,
      'anthropic-version': '2023-06-01',
      'Content-Type': 'application/json',
      'anthropic-dangerous-direct-browser-access': 'true'
    };

    return this.http.post<OpenAiChatResponseWire & AnthropicMessageResponseWire>(url, body, { headers }).pipe(
      map(res => {
        const rawText = this.requireAiContent(res?.content, 'Claude', model || 'claude-3-7-sonnet-20250219');
        const parsed = this.parseTaxonomyJsonResponse(rawText);
        const sourcesText = this.formatInputSourcesDescription(sources);
        return {
          taxonomyId: Number(parsed.taxonomy_id) || 0,
          categoryPath: String(parsed.category_path || ''),
          confidenceScore: parsed.confidence_score || 95,
          reasoning: parsed.reasoning || this.tr('core.listingAi.categoryReasoningClaude', 'Determined by Claude Vision taxonomy analysis.'),
          providerUsed: `Claude (${model})`,
          isLive: true,
          message: this.tr('core.listingAi.categoryLiveSuccess', `✨ Anthropic Claude (${model}) inspected ${sourcesText} and selected Etsy category: #${parsed.taxonomy_id} ${parsed.category_path}`, { provider: `Anthropic Claude (${model})`, sources: sourcesText, id: parsed.taxonomy_id, path: parsed.category_path }),
          inputSources: sources,
          alternatives: (parsed.alternatives || []).map((a: { id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }) => ({
            taxonomyId: Number(a.taxonomy_id) || 0,
            categoryPath: String(a.category_path || ''),
            confidenceScore: Number(a.confidence_score) || 80
          }))
        };
      })
    );
  }

  private callGrokForCategoryMultimodal(
    title: string,
    desc: string,
    coverImage: string | null,
    apiKey: string,
    model: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const url = 'https://api.x.ai/v1/chat/completions';
    const userPromptText = this.buildTaxonomyUserPrompt(title, desc, sources.hasImage, candidates);
    const userContent: OpenAiContentPartWire[] = [{ type: 'text', text: userPromptText }];

    if (coverImage) {
      userContent.push({
        type: 'image_url',
        image_url: { url: coverImage, detail: 'auto' }
      });
    }

    const body = {
      model: model || 'grok-3',
      messages: [
        { role: 'system', content: this.getTaxonomySystemPrompt() },
        { role: 'user', content: userContent }
      ],
      temperature: 0.2,
      max_tokens: 1000
    };

    const headers = {
      'Authorization': `Bearer ${apiKey}`,
      'Content-Type': 'application/json'
    };

    return this.http.post<OpenAiChatResponseWire & AnthropicMessageResponseWire>(url, body, { headers }).pipe(
      map(res => {
        const rawText = this.requireAiContent(res?.choices?.[0]?.message?.content, 'Grok', model || 'grok-3');
        const parsed = this.parseTaxonomyJsonResponse(rawText);
        const sourcesText = this.formatInputSourcesDescription(sources);
        return {
          taxonomyId: Number(parsed.taxonomy_id) || 0,
          categoryPath: String(parsed.category_path || ''),
          confidenceScore: parsed.confidence_score || 95,
          reasoning: parsed.reasoning || this.tr('core.listingAi.categoryReasoningGrok', 'Determined by xAI Grok taxonomy analysis.'),
          providerUsed: `xAI Grok (${model})`,
          isLive: true,
          message: this.tr('core.listingAi.categoryLiveSuccess', `✨ xAI Grok (${model}) inspected ${sourcesText} and selected Etsy category: #${parsed.taxonomy_id} ${parsed.category_path}`, { provider: `xAI Grok (${model})`, sources: sourcesText, id: parsed.taxonomy_id, path: parsed.category_path }),
          inputSources: sources,
          alternatives: (parsed.alternatives || []).map((a: { id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }) => ({
            taxonomyId: Number(a.taxonomy_id) || 0,
            categoryPath: String(a.category_path || ''),
            confidenceScore: Number(a.confidence_score) || 80
          }))
        };
      })
    );
  }

  private callDeepSeekForCategory(
    title: string,
    desc: string,
    apiKey: string,
    model: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    candidates: TaxonomyNodeLike[] = []
  ): Observable<CategoryAiSuggestion> {
    const isEvren = this.isEvrenActive(apiKey);
    const providerLabel = isEvren ? 'Evren' : 'DeepSeek';
    const userPromptText = this.buildTaxonomyUserPrompt(title, desc, false, candidates);

    return this.postDeepSeekOrEvren$(apiKey, model, [
      { role: 'system', content: this.getTaxonomySystemPrompt() },
      { role: 'user', content: userPromptText }
    ], {
      maxTokens: 1000,
      temperature: 0.2,
      jsonMode: true,
      moduleName: 'Fast Listing (Taxonomy Detection)'
    }).pipe(
      map(rawText => {
        const parsed = this.parseTaxonomyJsonResponse(rawText || '{}');
        const effectiveSources = { ...sources, hasImage: false };
        const sourcesText = this.formatInputSourcesDescription(effectiveSources);
        return {
          taxonomyId: Number(parsed.taxonomy_id) || 0,
          categoryPath: String(parsed.category_path || ''),
          confidenceScore: parsed.confidence_score || 95,
          reasoning: parsed.reasoning || this.tr('core.listingAi.categoryReasoningDeep', `Determined by ${providerLabel} deep reasoning analysis.`, { provider: providerLabel }),
          providerUsed: `${providerLabel} (${model})`,
          isLive: true,
          message: this.tr('core.listingAi.categoryLiveSuccess', `✨ ${providerLabel} (${model}) inspected ${sourcesText} and selected Etsy category: #${parsed.taxonomy_id} ${parsed.category_path}`, { provider: `${providerLabel} (${model})`, sources: sourcesText, id: parsed.taxonomy_id, path: parsed.category_path }),
          inputSources: effectiveSources,
          alternatives: (parsed.alternatives || []).map((a: { id?: number; taxonomy_id?: number; path?: string; category_path?: string; name?: string; confidence?: number; confidence_score?: number }) => ({
            taxonomyId: Number(a.taxonomy_id) || 0,
            categoryPath: String(a.category_path || ''),
            confidenceScore: Number(a.confidence_score) || 80
          }))
        };
      })
    );
  }

  private suggestOfflineCategoryDetailed(
    title: string,
    desc: string,
    sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean },
    isFallbackFromError: boolean,
    candidates: TaxonomyNodeLike[] = []
  ): CategoryAiSuggestion {
    return suggestOfflineCategoryDetailedHelper(
      this.tr.bind(this),
      title,
      desc,
      sources,
      isFallbackFromError,
      candidates
    );
  }

  // =========================================================================
  // INTELLIGENT OFFLINE ETSY SEO RULE ENGINE (delegated to pure helpers)
  // =========================================================================

  private detectCategoryFromKeywords(text: string): string {
    return detectCategoryFromKeywordsHelper(text);
  }

  private generateRuleBasedTitle(userInput: string, _category?: string): string {
    return generateRuleBasedTitleHelper(userInput);
  }

  private generateRuleBasedTags(userInput: string): string[] {
    return generateRuleBasedTagsHelper(userInput);
  }

  private buildRuleBasedShippingLine(shippingInfo?: AiShippingContext): string {
    return buildRuleBasedShippingLineHelper(shippingInfo);
  }

  private generateRuleBasedDescription(userInput: string, materials?: string, preliminaryNotes?: string, shippingInfo?: AiShippingContext): string {
    return generateRuleBasedDescriptionHelper(userInput, materials, preliminaryNotes, shippingInfo);
  }

  private generateRuleBasedComplete(userInput: string, materials?: string, options?: CompleteListingOptions): CompleteListingAiResult {
    const cleanInput = (userInput || '').trim();
    const title = this.generateRuleBasedTitle(cleanInput);
    const category = options?.category || this.detectCategoryFromKeywords(cleanInput);
    const tags = this.generateRuleBasedTags(cleanInput);
    const description = this.generateRuleBasedDescription(cleanInput, materials, options?.preliminaryNotes, options?.shippingInfo);
    const hasOfflineImages = Array.isArray(options?.images) && options!.images!.some(Boolean);
    const riskWarnings = this.detectMissingCustomerInfoWarnings(cleanInput, options?.preliminaryNotes, materials, options?.variationsSummary, options?.shippingInfo?.isDigital, hasOfflineImages);

    return {
      title,
      category,
      tags,
      description,
      materials: (materials || '').trim() || undefined,
      riskWarnings,
      sellerQuestions: this.extractQuestionsFromWarnings(riskWarnings),
      isLive: false,
      provider: this.tr('core.listingAi.offlineProvider', 'Offline Rule Engine'),
      summaryMessage: this.tr(
        'core.listingAi.completeOfflineSuccess',
        `⚡ Smart Rule Engine prepared the full Etsy listing (Title, Category, 13 Tags, Description) for '${cleanInput || this.tr('core.listingAi.defaultProduct', 'Product')}'!`,
        { product: cleanInput || this.tr('core.listingAi.defaultProduct', 'Product') }
      )
    };
  }

  public normalizeTitleLength(title: string): string {
    return normalizeTitleLengthHelper(title);
  }

  public normalizeTagsList(tags: unknown[], contextHint?: string): string[] {
    return normalizeTagsListHelper(tags, contextHint);
  }

  private trackAiUsage(
    provider: string,
    model: string,
    moduleName: string,
    promptTokens?: number,
    completionTokens?: number,
    totalTokens?: number,
    // i18n-allow-tr-start
    status: string = 'Başarılı'
    // i18n-allow-tr-end
  ): void {
    const prompt = Number(promptTokens) || 0;
    const comp = Number(completionTokens) || 0;
    const total = Number(totalTokens) || (prompt + comp);

    if (total <= 0 && prompt <= 0 && comp <= 0) return;

    let costUsd = 0;
    const pLower = (provider || '').toLowerCase();
    const mLower = (model || '').toLowerCase();

    if (pLower.includes('deepseek')) {
      const isReasoner = mLower.includes('reasoner') || mLower.includes('r1');
      const inRate = isReasoner ? 0.55 : 0.14;
      const outRate = isReasoner ? 2.19 : 0.28;
      costUsd = ((prompt * inRate) + (comp * outRate)) / 1_000_000;
    } else if (pLower.includes('gemini') || pLower.includes('google')) {
      costUsd = ((prompt * 0.15) + (comp * 0.60)) / 1_000_000;
    } else if (pLower.includes('openai')) {
      costUsd = ((prompt * 2.50) + (comp * 10.00)) / 1_000_000;
    } else if (pLower.includes('claude') || pLower.includes('anthropic')) {
      costUsd = ((prompt * 3.00) + (comp * 15.00)) / 1_000_000;
    } else if (pLower.includes('grok') || pLower.includes('xai')) {
      costUsd = ((prompt * 3.00) + (comp * 15.00)) / 1_000_000;
    }

    const payload = {
      timestamp: new Date().toISOString(),
      moduleName: moduleName || 'Fast Listing',
      provider: provider,
      modelName: model,
      promptTokens: prompt,
      completionTokens: comp,
      totalTokens: total,
      estimatedCostUsd: Number(costUsd.toFixed(6)),
      estimatedCostTry: Number((costUsd * 40.0).toFixed(4)),
      status: status,
      note: 'Web Studio Live AI Execution'
    };

    this.etsyApi.recordAiUsage(payload).subscribe({
      next: () => {},
      error: (err) => appLogger.warn('[EtsyListingAiService] Failed to send AI usage record:', err)
    });
  }
}

