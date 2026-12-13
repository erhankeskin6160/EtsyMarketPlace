import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, of, throwError, forkJoin, from } from 'rxjs';
import { map, catchError, switchMap, timeout } from 'rxjs/operators';
import { TRANSLOCO_LOADER, TranslocoService } from '@jsverse/transloco';
import { AiSettingsService } from './ai-settings.service';
import { EtsyApiService } from './etsy-api.service';
import { TaxonomyNodeLike } from '../utils/taxonomy-shortlist';
import { environment } from '../../../environments/environment';
import { CompetitorSeoIntelligenceService, DistilledCompetitorPromptContext } from './competitor-seo-intelligence.service';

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
    const lower = (warning || '').trim().toLowerCase();
    // i18n-allow-tr-start
    return lower.startsWith('eksik müşteri bilgisi:') || lower.startsWith('missing customer info:');
    // i18n-allow-tr-end
  }

  private stripMissingInfoPrefix(warning: string): string {
    const trimmed = (warning || '').trim();
    const lower = trimmed.toLowerCase();
    // i18n-allow-tr-start
    for (const prefix of ['eksik müşteri bilgisi:', 'missing customer info:']) {
      if (lower.startsWith(prefix)) {
        return trimmed
          .slice(prefix.length)
          .trim()
          .replace(/,?\s*(?:yayınlamadan önce ekleyin|add before publishing)\.?$/i, '')
          .trim();
      }
    }
    // i18n-allow-tr-end
    return '';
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
          console.warn(`[EtsyListingAiService] Live ${provider} title API error:`, err);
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
          console.warn('[EtsyListingAiService] Live Gemini category error:', err);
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
          console.warn('[EtsyListingAiService] Live OpenAI category error:', err);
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
          console.warn('[EtsyListingAiService] Live Claude category error:', err);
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
          console.warn('[EtsyListingAiService] Live Grok category error:', err);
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
          console.warn(`[EtsyListingAiService] Live ${provider} category error:`, err);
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
          console.warn(`[EtsyListingAiService] Live ${provider} tags API error:`, err);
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
          console.warn(`[EtsyListingAiService] Live ${provider} description error:`, err);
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
            ? res.risk_warnings.map((w: any) => String(w).trim()).filter(Boolean)
            : [];
          const rawQuestions = Array.isArray(res.seller_questions)
            ? res.seller_questions.map((q: any) => String(q).trim()).filter(Boolean)
            : [];
          const sellerQuestions = rawQuestions.length > 0
            ? rawQuestions
            : this.extractQuestionsFromWarnings(rawRisk);
          const titleSuggestions = this.normalizeTitleSuggestionsArray(res.title_suggestions, res.title);
          const geoBuyerPersonas = Array.isArray(res.geo_buyer_personas)
            ? res.geo_buyer_personas.map((p: any) => String(p).trim()).filter(Boolean)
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
          console.warn(`[EtsyListingAiService] Live ${provider} complete listing error:`, err);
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
      const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
      rawObs = this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
          const userContent: any[] = imageParts.map(img => ({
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
          return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers });
        }),
        map(res => {
          if (res?.usage) {
            this.trackAiUsage('Claude', activeModel || 'claude-3-7-sonnet-20250219', 'Fast Listing (Deep Conversion Audit)', res.usage.input_tokens, res.usage.output_tokens);
          }
          return this.requireAiContent(res?.content, 'Claude', activeModel || 'claude-3-7-sonnet-20250219');
        })
      );
    } else if (provider === 'Grok') {
      const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
      rawObs = this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
          const parts: any[] = [{ text: userPrompt }];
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
          return this.http.post<any>(url, body);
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
        console.warn(`[EtsyListingAiService] Deep conversion audit error (${provider}):`, err);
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
          ? parsed.missing_photo_angles.map((x: any) => String(x).trim()).filter(Boolean).slice(0, 4)
          : [];
        const geoReadinessSummary = String(parsed.geo_readiness_summary || '').trim() || this.tr('core.listingAi.deepAuditDefaultGeoSummary', 'GEO and Etsy Gift Mode readiness analyzed.');
        const topActions = Array.isArray(parsed.top_actions)
          ? parsed.top_actions.map((x: any) => String(x).trim()).filter(Boolean).slice(0, 3)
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
      const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
      return this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
          const userContent: any[] = imageParts.map(img => ({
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
          return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers });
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
      const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
      return this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
        const parts: any[] = [{ text: userPrompt }];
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
        return this.http.post<any>(url, body);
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
        console.warn(`[EtsyListingAiService] Attributes & Personalization error (${provider}):`, err);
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
              ? item.value_ids.map((v: any) => Number(v)).filter((v: number) => Number.isFinite(v) && v > 0)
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
        console.warn(`[EtsyListingAiService] Alt-Text generation error (${provider}):`, err);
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

  private formatAiErrorMessage(provider: string, model: string, err: any): string {
    const rawDetail = err?.error?.errorMessage || err?.error?.error?.message || err?.error?.message || err?.message || this.tr('core.listingAi.modelNoResponse', 'Model did not respond');
    if (provider === 'DeepSeek') {
      const lower = String(rawDetail).toLowerCase();
      const currentKey = this.getActiveApiKey(this.aiSettings.settings());
      const keySuffix = currentKey ? this.tr('core.listingAi.deepSeekKeySuffix', `(Saved key ends with: ...${currentKey.slice(-4)})`, { suffix: currentKey.slice(-4) }) : this.tr('core.listingAi.deepSeekKeyEmpty', '(Saved key is empty)');
      if (err?.status === 401 || lower.includes('authentication') || lower.includes('invalid') || lower.includes('api key')) {
        return this.tr('core.listingAi.deepSeekAuthError', `Authentication Error (401): Invalid DeepSeek API key ${keySuffix}.`, { keySuffix });
      }
      if (err?.status === 402 || lower.includes('insufficient') || lower.includes('balance')) {
        return this.tr('core.listingAi.deepSeekBalanceError', 'Insufficient Balance (402): Please top up your DeepSeek account.');
      }
    }
    return rawDetail;
  }

  private getUnavailableAiError(provider: string, model: string, err: any): Error | null {
    const status = Number(
      err?.status ?? err?.error?.code ?? err?.error?.status ?? err?.error?.error?.code ?? err?.error?.error?.status
    );
    const details = [
      err?.name,
      err?.message,
      err?.error?.message,
      err?.error?.errorMessage,
      err?.error?.error?.message,
      err?.error?.status,
      err?.error?.error?.status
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

  private getActiveApiKey(settings: any): string {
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

  private getActiveModel(settings: any): string {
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
      return this.http.post<any>(`${environment.apiBaseUrl}/api/ai/evren/chat-completions`, {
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
    const body: any = {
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
    return this.http.post<any>('https://api.deepseek.com/chat/completions', body, { headers }).pipe(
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
    if (!raw) return this.generateRuleBasedTags(fallbackInput);
    let clean = raw.trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBracket = clean.indexOf('[');
    const lastBracket = clean.lastIndexOf(']');
    if (firstBracket >= 0 && lastBracket > firstBracket) {
      clean = clean.substring(firstBracket, lastBracket + 1);
    }

    try {
      const parsed = JSON.parse(clean);
      if (Array.isArray(parsed)) {
        return parsed.map((s: any) => String(s).toLowerCase().trim());
      }
      if (parsed && Array.isArray(parsed.tags)) {
        return parsed.tags.map((s: any) => String(s).toLowerCase().trim());
      }
    } catch {
      // ignore
    }
    return this.generateRuleBasedTags(fallbackInput);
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

  private normalizeTitleSuggestionsArray(rawSuggestions: any, fallbackTitle?: string): AiTitleSuggestionOption[] {
    const defaultAngles = this.getDefaultTitleAngles();
    const result: AiTitleSuggestionOption[] = [];

    if (Array.isArray(rawSuggestions)) {
      rawSuggestions.forEach((entry, idx) => {
        if (typeof entry === 'string' && entry.trim()) {
          result.push({
            angle: defaultAngles[idx] || this.tr('core.listingAi.strategyLabel', `Strategy ${idx + 1}`, { index: idx + 1 }),
            title: this.normalizeTitleLength(entry)
          });
        } else if (entry && typeof entry === 'object') {
          const text = String(entry.title || entry.text || '').trim();
          const angle = String(entry.angle || entry.label || defaultAngles[idx] || this.tr('core.listingAi.strategyLabel', `Strategy ${idx + 1}`, { index: idx + 1 })).trim();
          if (text) {
            result.push({ angle, title: this.normalizeTitleLength(text) });
          }
        }
      });
    }

    const seen = new Set<string>();
    const unique = result.filter(item => {
      const key = item.title.toLowerCase();
      if (!item.title || seen.has(key)) return false;
      seen.add(key);
      return true;
    });

    if (unique.length === 0 && fallbackTitle && fallbackTitle.trim()) {
      unique.push({ angle: defaultAngles[0], title: this.normalizeTitleLength(fallbackTitle) });
    }

    return unique.slice(0, 3);
  }

  private parseTitleSuggestionsPayload(raw: string, fallbackInput: string, category?: string): { title: string; titleSuggestions: AiTitleSuggestionOption[] } {
    if (!raw || !raw.trim()) {
      const fallback = this.generateRuleBasedTitle(fallbackInput, category);
      return { title: fallback, titleSuggestions: [{ angle: this.getDefaultTitleAngles()[0], title: fallback }] };
    }

    let clean = raw.trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      try {
        const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1));
        const suggestions = this.normalizeTitleSuggestionsArray(parsed.title_suggestions || parsed.titles, parsed.title);
        const primary = this.normalizeTitleLength(parsed.title || suggestions[0]?.title || '');
        if (primary) {
          return { title: primary, titleSuggestions: suggestions };
        }
      } catch {
        // Fall through to plain string handling
      }
    }

    const single = this.normalizeTitleLength(clean.replace(/^["'`]+|["'`]+$/g, '').split(/\r?\n/)[0]?.trim() || '');
    const finalTitle = single || this.generateRuleBasedTitle(fallbackInput, category);
    return {
      title: finalTitle,
      titleSuggestions: [{ angle: this.getDefaultTitleAngles()[0], title: finalTitle }]
    };
  }

  private competitorBadge(intel?: DistilledCompetitorPromptContext | null): string {
    return intel && intel.activeCompetitorCount > 0
      ? this.tr('core.listingAi.competitorBadge', ` • 📊 ${intel.activeCompetitorCount} Competitors`, { count: intel.activeCompetitorCount })
      : '';
  }

  private filterForbiddenTags(tags: any, intel?: DistilledCompetitorPromptContext | null): any[] {
    const list = Array.isArray(tags) ? tags : [];
    const forbidden = intel?.forbiddenShopNames;
    if (!forbidden?.length) return list;
    return list.filter(t => !this.competitorIntelSvc.containsForbiddenShopName(String(t ?? ''), forbidden));
  }

  private appendCompetitorBlock(userPrompt: string, intel?: DistilledCompetitorPromptContext | null): string {
    const block = intel?.promptBlock?.trim();
    return block ? `${userPrompt}\n\n${block}` : userPrompt;
  }

  private buildTitlePrompts(ctx: AiTitleContext, visionEnabled = true): { systemInstruction: string; userPrompt: string } {
    const hasAttachedImages = visionEnabled && Array.isArray(ctx.images) && ctx.images.some(img => typeof img === 'string' && img.trim().length > 0);
    const [angleSeo, angleGift, angleLifestyle] = this.getDefaultTitleAngles();
    const systemInstruction = `You are a Senior Etsy E-Commerce Strategist, SEO Specialist, and GEO (Generative Engine Optimization) Copywriter.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product notes (and attached photos if provided) into high-converting, search-dominant, native US/Global Etsy titles.

STRICT ETSY SEO & API RULES:
- Output ONLY valid JSON:
{
  "title": "<best primary English title, 130-139 chars>",
  "title_suggestions": [
    { "angle": "${angleSeo}", "title": "<High-Intent Search SEO title, 130-139 chars>" },
    { "angle": "${angleGift}", "title": "<Gift & Occasion / Etsy Gift Mode title, 130-139 chars>" },
    { "angle": "${angleLifestyle}", "title": "<Aesthetic & Room/Lifestyle Niche title, 130-139 chars>" }
  ]
}
- 100% NATIVE ENGLISH in every title (NEVER output Turkish words).
- LENGTH: Target 130–139 characters (STRICT MAX: 140 chars). Never stop short at 70-100 chars.
- MOBILE FRONT-LOAD (FIRST 40-55 CHARS): Put the exact product identity and highest-intent buyer keyword first so mobile shoppers immediately recognize what it is. Never start with generic fluff like "Unique Gift" or "Awesome Present".
- CORE PRODUCT IDENTITY ANCHOR: Preserve the exact physical product type stated in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify or convert a non-lighting product into a desk lamp, LED light, or unrelated category unless explicitly stated by the seller or clearly visible in an attached photo.
- ZERO '&' CHARACTER: NEVER use '&' anywhere in any title (Etsy API v3 rejects multiple '&'). Always use "and", commas, or hyphens.
- NATURAL HUMAN READABILITY: Never output robotic pipe-separated tag chains (e.g., NEVER "Lamp | Gift | Decor | Art | Cute").
- GEO & GIFT DISCOVERY: Anchor clear entity, material/craft, room placement, and recipient/occasion so Etsy Search, Etsy Gift Mode, ChatGPT Search, and Google AI Overviews confidently rank and recommend this product.
- TRADEMARK SAFETY: Remove copyrighted brand names (Disney, Marvel, Nike, Harry Potter, etc.) from titles.`;

    const photoStatusLine = hasAttachedImages
      ? 'YES — inspect visual form, craftsmanship, style, and function!'
      : (visionEnabled
        ? 'NO'
        : 'NO (text-only model — deduce the exact product identity strictly from the Product Title/Concept and Seller Notes; NEVER invent visual or electronic features)');

    const userPrompt = `PRODUCT CONCEPT / DRAFT TITLE: "${ctx.input || '(Infer product identity from attached photo(s) and seller notes)'}"
CATEGORY: "${ctx.category || 'Handmade'}"
MATERIALS: "${(ctx.materials || '').trim() || '(Not specified)'}"
${ctx.variationsSummary ? `VARIATIONS: "${ctx.variationsSummary}"\n` : ''}${ctx.preliminaryNotes ? `SELLER NOTES:\n"""\n${ctx.preliminaryNotes.slice(0, 1000)}\n"""\n` : ''}PRODUCT PHOTOS ATTACHED: ${photoStatusLine}

Return the JSON object with 3 strategic 130-139 char English Etsy titles (zero '&').`;

    return { systemInstruction, userPrompt: this.appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
  }

  private buildTagsPrompts(ctx: AiTagsContext): { systemInstruction: string; userPrompt: string } {
    const systemInstruction = `You are a Senior Etsy Marketplace SEO & GEO Keyword Strategist.
Generate EXACTLY 13 unique, high-search-volume, buyer-intent English Etsy tags.
CRITICAL LANGUAGE RULE: The seller's input or notes may be in Turkish. Do NOT literally translate — map the product to native US/Global Etsy buyer search queries 100% in ENGLISH.

STRICT ETSY 13-TAG ENGINEERING RULES:
- EXACTLY 13 tags. Each tag MUST be <= 20 characters (including spaces). Aim for 12–19 chars.
- Use ONLY lowercase English letters, numbers, and single spaces. No punctuation, no symbols, no hashtags.
- MULTI-WORD LONG-TAIL ONLY (2–3 words per tag). NEVER waste slots on single generic words like "gift", "decor", "art", "handmade".
- FREQUENCY CAP: Do NOT repeat the same root keyword across more than 2 tags.
- BALANCE ALL 5 ETSY & GEO DISCOVERY DIMENSIONS across the 13 tags:
  1. Core Product Type & Buyer Synonyms (what it is)
  2. Style / Aesthetic / Vibe (e.g. minimalist decor, boho wall art, gothic shelf)
  3. Target Recipient / Persona (e.g. gift for gamers, space lover gift, mom birthday gift)
  4. Occasion / Gift Mode Intent (e.g. housewarming gift, fathers day gift, anniversary gift)
  5. Material / Craft / Placement (e.g. desk centerpiece, eco friendly pla, nursery night light)
- TRADEMARK SAFETY: NEVER include copyrighted/trademarked brand names (Disney, Marvel, Nike, Star Wars, Harry Potter, etc.).
- Output ONLY a valid JSON array of 13 lowercase English strings, e.g. ["tag one", "tag two", ...].`;

    const userPrompt = `PRODUCT TITLE / CONCEPT: "${ctx.input || 'Handcrafted Gift'}"
CATEGORY: "${ctx.category || ''}"
MATERIALS: "${(ctx.materials || '').trim() || '(Not specified)'}"
${ctx.preliminaryNotes ? `SELLER NOTES: "${ctx.preliminaryNotes.slice(0, 800)}"\n` : ''}${ctx.description ? `DESCRIPTION CONTEXT: "${ctx.description.slice(0, 800)}"\n` : ''}Output ONLY the JSON array of 13 English long-tail tags (each <= 20 chars):`;

    return { systemInstruction, userPrompt: this.appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
        const userContent: any[] = imageParts.map(img => ({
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
        return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers });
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
    return this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
    return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers }).pipe(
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
    return this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
    if (!shippingInfo) return null;
    const isWeeks = (shippingInfo.processingTimeUnit || '').toLowerCase() === 'weeks';
    const singular = isWeeks ? 'week' : 'business day';
    const plural = isWeeks ? 'weeks' : 'business days';
    const minP = shippingInfo.minProcessingDays;
    const maxP = shippingInfo.maxProcessingDays;

    if (minP != null && maxP != null && (minP > 0 || maxP > 0)) {
      if (minP === maxP) return `${minP} ${minP === 1 ? singular : plural}`;
      return `${minP}-${maxP} ${plural}`;
    }
    if (minP != null && minP > 0) return `${minP} ${minP === 1 ? singular : plural}`;
    if (maxP != null && maxP > 0) return `up to ${maxP} ${maxP === 1 ? singular : plural}`;
    if (shippingInfo.processingDaysDisplay?.trim()) {
      // i18n-allow-tr-start
      return shippingInfo.processingDaysDisplay
        .replace(/iş günü/gi, 'business days')
        .replace(/hafta/gi, 'weeks')
        .trim();
      // i18n-allow-tr-end
    }
    return null;
  }

  private formatDeliveryDuration(shippingInfo?: AiShippingContext): string | null {
    if (!shippingInfo) return null;
    const minD = shippingInfo.minDeliveryDays;
    const maxD = shippingInfo.maxDeliveryDays;
    if (minD != null && maxD != null && (minD > 0 || maxD > 0)) {
      if (minD === maxD) return `${minD} ${minD === 1 ? 'business day' : 'business days'}`;
      return `${minD}-${maxD} business days`;
    }
    if (minD != null && minD > 0) return `${minD} ${minD === 1 ? 'business day' : 'business days'}`;
    if (maxD != null && maxD > 0) return `up to ${maxD} ${maxD === 1 ? 'business day' : 'business days'}`;
    return null;
  }

  private buildShippingPromptBlock(shippingInfo?: AiShippingContext): { ruleInstruction: string; contextBlock: string } {
    if (shippingInfo?.isDigital) {
      return {
        ruleInstruction: `5. DIGITAL DELIVERY (NO PHYSICAL SHIPPING):
   - This is a DIGITAL DOWNLOAD listing. State clearly that it is an instant digital download available immediately after purchase — NEVER mention physical shipping, business days, packaging, or transit times.`,
        contextBlock: `SHIPPING & FULFILLMENT PROFILE DATA:
- Product Type: Digital Download (Instant Digital Delivery — No physical shipping)`
      };
    }

    const processingText = this.formatProcessingDuration(shippingInfo);
    const deliveryText = this.formatDeliveryDuration(shippingInfo);
    const readinessRaw = (shippingInfo?.readinessState || '').toLowerCase();
    const readinessMode = readinessRaw === 'made_to_order'
      ? 'Made to Order (crafted individually upon order)'
      : (readinessRaw === 'ready_to_ship' ? 'Ready to Ship (in stock)' : null);

    const lines: string[] = [];
    if (readinessMode) lines.push(`- Production / Readiness Status: ${readinessMode}`);
    if (processingText) lines.push(`- Processing / Dispatch Time: ${processingText}`);
    if (deliveryText) lines.push(`- Estimated Shipping Transit Time: ${deliveryText}`);
    if (shippingInfo?.destinationsSummary) lines.push(`- Destination Transit Breakdown: ${shippingInfo.destinationsSummary}`);
    if (shippingInfo?.hasFreeShipping) lines.push(`- Shipping Cost Benefit: Free Shipping available`);
    if (shippingInfo?.mailClass) lines.push(`- Shipping Method / Mail Class: ${shippingInfo.mailClass}`);
    if (shippingInfo?.originCountryIso) lines.push(`- Ships From (Origin Country): ${shippingInfo.originCountryIso}`);
    if (shippingInfo?.returnPolicySummary) lines.push(`- Return & Exchange Policy: ${shippingInfo.returnPolicySummary}`);
    if (shippingInfo?.profileTitle) {
      lines.push(`- Internal Seller Profile Reference Label (DO NOT PRINT THIS NAME AS A CARRIER OR SHIPPING METHOD): "${shippingInfo.profileTitle}"`);
    }

    if (lines.length === 0) {
      return {
        ruleInstruction: `5. TRUST & SHIPPING GUARANTEE:
   - Include secure tracked shipping and 100% satisfaction / safe delivery guarantee. Do NOT fabricate specific processing day counts (such as "1-3 business days") if none are provided in the shipping data.`,
        contextBlock: ''
      };
    }

    return {
      ruleInstruction: `5. TRUST & EXACT SHIPPING PROFILE COMPLIANCE (MANDATORY):
   - You MUST write the shipping/processing section using ONLY the EXACT processing/dispatch time, production mode (Made to Order vs Ready to Ship), estimated transit days, free shipping status, and return policy provided in "SHIPPING & FULFILLMENT PROFILE DATA" below.
   - NEVER invent, guess, or default to "Ships within 1-3 business days" unless the provided shipping profile data explicitly specifies 1-3 business days!
   - If the profile specifies a different timeframe (e.g. 3-5 business days, 1-2 weeks, or destination-specific delivery windows), state those EXACT timeframes naturally in English.
   - CRITICAL PROFILE NAME RULE: NEVER output the seller's internal shipping profile reference label (e.g. an internal profile nickname) as a carrier, courier, or service name in the buyer-facing description.`,
      contextBlock: `SHIPPING & FULFILLMENT PROFILE DATA (USE THESE EXACT NUMBERS & CONDITIONS):
${lines.join('\n')}`
    };
  }

  private buildDescriptionPrompts(ctx: AiDescriptionContext, visionEnabled = true): { systemInstruction: string; userPrompt: string } {
    const tone = ctx.toneStyle || 'artisan';
    const materials = (ctx.materials || '').trim();
    const shippingPrompt = this.buildShippingPromptBlock(ctx.shippingInfo);
    const isDigital = !!ctx.shippingInfo?.isDigital;
    const sellerLang = this.sellerOutputLangLabel();
    const missingPrefix = this.tr('core.listingAi.missingInfoPrefix', 'Missing Customer Info:');

    const hasAttachedImages = visionEnabled && Array.isArray(ctx.images) && ctx.images.some(img => typeof img === 'string' && img.trim().length > 0);

    const systemInstruction = `You are a Senior Multimodal Etsy E-Commerce Strategist, Conversion Copywriter, GEO (Generative Engine Optimization) Specialist, and Buyer-Clarity Expert for the global Etsy marketplace.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product notes (and attached product photos) into a persuasive, search-dominant, trust-building global Etsy listing description that makes international buyers click "Add to Cart" with zero doubts.

Return ONLY valid JSON matching:
{
  "description_draft": "<buyer-facing plain-text English description>",
  "geo_buyer_personas": ["<3-4 concise English buyer/gift personas for AI Search & Etsy Gift Mode targeting>"],
  "marketing_angle": "<1-2 sentence ${sellerLang} summary explaining the marketing hook, GEO angle, and target buyer positioning>",
  "seller_questions": ["<Direct ${sellerLang} question asking the seller for a missing detail spotted in the photo/title/notes>"],
  "risk_warnings": ["<${sellerLang} warning strings for missing critical customer specs ('${missingPrefix} ...') or trademark/IP risks>"]
}

CRITICAL LANGUAGE & MARKETING MINDSET:
- The seller's input or notes may be in Turkish or rough shorthand (e.g. '20x15cm, LED, oak base'). NEVER do a literal word-for-word translation.
- Understand every physical detail accurately, then sell the TRANSFORMATION, EMOTION, ROOM ATMOSPHERE, and GIFTABILITY in 100% NATURAL, FLUENT, HIGH-CONVERTING AMERICAN ENGLISH. NEVER output non-English sentences in "description_draft" or "geo_buyer_personas".
- "marketing_angle", "seller_questions", and "risk_warnings" MUST be in ${sellerLang} for the seller.

GEO (GENERATIVE ENGINE OPTIMIZATION) & AI DISCOVERY MANDATE:
- Optimize "description_draft" so AI shopping assistants (ChatGPT Search, Perplexity, Google AI Overviews, and Etsy Gift Mode) confidently recommend and quote this listing:
  • Anchor the exact ENTITY and INTENT naturally: clearly state WHAT the item is, WHO it is best suited for, WHERE it fits best (room/desk/shelf/occasion), and WHY it solves a gifting or decor need.
  • Include clear semantic sections such as WHO IT IS PERFECT FOR and STYLING AND PLACEMENT IDEAS using natural, concrete, non-fluffy phrasing.
  • Start with a compelling 2-sentence ABOVE-THE-FOLD emotional & sensory hook before the "Read More" fold that validates the buyer's taste and introduces the core search keywords within the first 160 characters.

MULTIMODAL VISUAL + TEXT INSPECTION MANDATE:
- When product photo(s) are attached, CAREFULLY INSPECT THE VISUAL DETAILS alongside the title and seller notes:
  • Check if a display stand, base, cable, box, or extra accessory is visible in the photo.
  • Check if glowing LEDs, light effects, switches, rotating dials, hinged lids, or articulated joints are visible — or if the item appears to be a static mechanical/decorative sculpture.
  • Check if the item is wearable/fittable (bracelet, watch/prop device, crown/tiara, mask/helmet, ring).
  • Observe surface craftsmanship (3D-printed layer texture, smooth resin, hand-painted brushwork, wood grain, metal, leather).
- Cross-check what is VISIBLE in the photo against what is CONFIRMED in the seller's notes!

ANTICIPATORY BUYER Q&A & PRE-PURCHASE CLARITY MANDATE (MANDATORY FOR "description_draft"):
${isDigital
  ? `- This is a DIGITAL DOWNLOAD listing. Anticipate every buyer question about file formats, resolution/compatibility, usage terms, and instant download access, and answer confirmed details clearly.`
  : `- Before writing "description_draft", put yourself in the shoes of a skeptical international Etsy buyer paying $30-$160+ for this item. By inspecting the title, seller notes, and attached photo(s), anticipate the 4-6 most critical questions a buyer will have in their mind before clicking "Add to Cart", and answer EVERY CONFIRMED question clearly and honestly inside "description_draft" (include a concise plain-text FREQUENTLY ASKED QUESTIONS block when multiple buyer questions are confirmed by the seller's notes/photos):
  1. Exact Sizing & How to Measure:
     • Explicitly clarify what any given dimensions represent (e.g. total height including base, cube diameter, wrist circumference, head circumference). For every metric value, include approximate inches/lbs in parentheses.
     • For wearable/fittable items (bracelets, watches, crowns/tiaras, masks/helmets, rings): explain HOW the customer should take their measurement (e.g. wrapping a flexible measuring tape around the wrist or forehead in cm/inches) and how to use the sizing options or Etsy Personalization box (when applicable).
  2. Mechanism, Electronics & Power (Expectation Management):
     • Clarify whether the item is static or has moving/articulated parts (e.g. rotating dial, hinged lid, articulated joints).
     • If it includes LED/lighting: state the power source (built-in battery vs. USB cable), how it switches on/off (e.g. hidden button, switch, touch control), and light color/mode if provided.
     • If the item is purely mechanical/decorative with NO battery, NO light, and NO sound effects, state this explicitly so buyers do not assume electronic effects and leave low reviews.
  3. What Is in the Box (Package Contents):
     • Clearly state whether a display stand/base is included in the price, whether the piece detaches from its base to be held in hand, and whether extra accessories/cables are included.
  4. Material, Surface Craftsmanship & Handmade Reality:
     • State the real material(s) (e.g. PLA/PLA Plus, Resin, Wood, Acrylic Paint) and set realistic expectations regarding hand-painted finishes and/or 3D-printed layer texture so there are zero surprises upon delivery.
  5. Protective Packaging, Assembly & Dispatch Readiness:
     • Explain protective packaging for fragile or protruding parts (including any magnetic/disassembled parts shipped detached to prevent transit damage, if applicable) and realistic production/shipping readiness.`}

STRICT ANTI-HALLUCINATION & INTERACTIVE SELLER QUESTION RULE:
- NEVER invent technical data that the seller did not enter (never guess cm/inch measurements, battery type, USB cable type, shipping carrier company, processing day counts, or whether a stand shown in the photo is included if the seller did not confirm it!).
- CORE PRODUCT IDENTITY ANCHOR: Always preserve the exact physical product type named in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify the item as a desk lamp, LED light, electronic device, or stand-mounted decor unless explicitly stated by the seller or clearly visible in an attached photo.
 - Treat each "question -> answer" entry in seller notes as confirmed; do not ask for that detail again in "seller_questions" or "risk_warnings".
 - YOU decide semantically whether a proposed seller question repeats an answered question. Do not repeat or rephrase the same request, but do ask a genuinely new, unanswered follow-up that the answer makes relevant. Example: if notes say "Material -> PLA", do not ask about the material again; if exact dimensions are still unknown, ask for cm/inch measurements. Knowing the material does NOT answer the sizing question.
 - A follow-up may concern the same product feature but must request a distinct missing fact. Ask only for details not already stated in the notes; do not guess the answer from a related fact or image.
 - "seller_questions" and "risk_warnings" are seller-only metadata; NEVER copy them into the buyer-facing description.
 - If a detail is unanswered, omit its question and answer from the description entirely. Never include bracketed placeholders, "Seller to provide", "TBD", or an unanswered FAQ entry.
 - Whenever a buyer would naturally ask a critical question based on the title, notes, or photo and the answer is NOT confirmed in the seller's notes:
  1. DO NOT guess or fabricate it in "description_draft".
  2. Add a direct, specific ${sellerLang} question to "seller_questions" asking the seller so they can type the answer in the Notes box (e.g. exact cm/inch dimensions and what they measure, material/finish details, wearable fit/sizing if applicable, or package contents).
  3. Also add a summary warning in "risk_warnings" prefixed with "${missingPrefix} ".
- TRADEMARK SAFETY: Flag any copyrighted/trademarked brand/character names in "risk_warnings" (${sellerLang}) and keep buyer-facing copy policy-safe.

ETSY PLAIN-TEXT FORMAT RULE (ZERO MARKDOWN):
- Etsy descriptions do NOT support Markdown. NEVER use "**", "__", or "#" anywhere in "description_draft".
- Use ONLY UPPERCASE section headers, clean blank lines (\\n\\n) between sections/paragraphs, and simple bullet points ("• ").
- First 160 characters must naturally introduce the primary product identity and search keywords.
${shippingPrompt.ruleInstruction}
- Tone: ${tone === 'specs' ? 'Specs-First & Clear Bullet Points' : (tone === 'gift' ? 'Gift & Keepsake Focus with Clear Specs' : 'Artisan Craftsmanship, Emotional Storytelling & Pre-Purchase Clarity')}.`;

    const descPhotoStatusLine = hasAttachedImages
      ? 'YES — Inspect attached product image(s) carefully for stand/base, LED/light glow, moving parts, wearable structure, and material/surface finish!'
      : (visionEnabled
        ? 'NO'
        : 'NO (text-only model — derive all details strictly from the Product Title, Category, and Seller Notes. NEVER claim "as shown in the photo" or invent lighting, LEDs, electronics, or stands not explicitly written by the seller.)');
    const emptyNotesFallback = hasAttachedImages
      ? '(No seller notes entered yet. Inspect the attached photo(s) and title, write an honest SEO & GEO optimized plain-text description without inventing specs, and ask the seller in seller_questions for every missing buyer detail!)'
      : '(No seller notes entered yet. Rely strictly on the Product Title and Category, write an honest SEO & GEO optimized plain-text description without inventing specs or visual claims, and ask the seller in seller_questions for missing buyer details!)';

    const userPrompt = `PRODUCT TITLE: "${ctx.productTitle || '(Title not entered yet — infer product identity from attached product photo(s) and seller notes)'}"
CATEGORY: "${ctx.category || 'Handmade Crafts'}"
PRODUCT PHOTOS ATTACHED: ${descPhotoStatusLine}
MATERIALS PROVIDED BY SELLER: "${materials || '(Not specified by seller)'}"
${ctx.variationsSummary ? `AVAILABLE OPTIONS & VARIATIONS: "${ctx.variationsSummary}"\n` : ''}${ctx.tags && ctx.tags.length > 0 ? `SEO KEYWORDS: "${ctx.tags.join(', ')}"\n` : ''}${shippingPrompt.contextBlock ? `${shippingPrompt.contextBlock}\n` : ''}
SELLER NOTES & ANSWERS TO QUESTIONS:
"""
${ctx.preliminaryNotes || emptyNotesFallback}
"""`;

    return { systemInstruction, userPrompt: this.appendCompetitorBlock(userPrompt, ctx.competitorIntel) };
  }

  private buildCompleteListingPrompts(
    input: string,
    materials?: string,
    options?: CompleteListingOptions,
    visionEnabled = true
  ): { systemInstruction: string; userPrompt: string } {
    const shippingPrompt = this.buildShippingPromptBlock(options?.shippingInfo);
    const isDigital = !!options?.shippingInfo?.isDigital;
    const sellerLang = this.sellerOutputLangLabel();
    const missingPrefix = this.tr('core.listingAi.missingInfoPrefix', 'Missing Customer Info:');
    const [angleSeo, angleGift, angleLifestyle] = this.getDefaultTitleAngles();
    const hasAttachedImages = visionEnabled && Array.isArray(options?.images) && options!.images!.some(img => typeof img === 'string' && img.trim().length > 0);

    const systemInstruction = `You are a Senior Multimodal Etsy E-Commerce Strategist, SEO & GEO (Generative Engine Optimization) Architect, and Conversion Copywriter.
Your mission is NOT to literally translate the seller's input — transform raw Turkish or English product ideas, seller notes, and attached photos into a complete, search-dominant, high-converting global Etsy listing package.
Return ONLY a valid JSON object.

CRITICAL LANGUAGE & MARKETING RULE:
- The seller's input or preliminary notes may be in Turkish or rough shorthand. NEVER do a literal word-for-word translation.
- Understand all details accurately and market the product's emotional appeal, craftsmanship, room atmosphere, and giftability in 100% NATURAL, FLUENT AMERICAN ENGLISH across all buyer-facing fields ("title", "title_suggestions", "category", "tags", "description_draft", "materials", "geo_buyer_personas").
- ONLY "marketing_angle", "seller_questions", and "risk_warnings" MUST be in ${sellerLang}.

ETSY SEO & API ENGINEERING RULES:
- TITLE ("title" & "title_suggestions" — 3 strategic angles):
  • Length: 130–139 characters (STRICT MAX: 140 chars).
  • First 40–55 chars: Front-load the exact product name and highest-intent buyer keyword for mobile visibility.
  • ZERO '&' CHARACTER: NEVER use '&' anywhere in any title (use "and", commas, or hyphens).
  • Natural human readability — NEVER output robotic pipe-separated tag chains.
  • Provide 3 distinct angles in "title_suggestions": 1) ${angleSeo}, 2) ${angleGift}, 3) ${angleLifestyle}.
- TAGS ("tags" — EXACTLY 13 tags):
  • Every tag MUST be <= 20 characters, lowercase English, 2–3 word long-tail phrases (NEVER single generic words like "gift" or "decor").
  • Balance across 5 Etsy & GEO dimensions: Core Product/Synonyms, Style/Aesthetic, Target Recipient/Persona, Occasion/Gift Mode, Material/Craft/Placement. No root word repeated >2 times.
- TRADEMARK SAFETY: Remove copyrighted brand names (Disney, Marvel, Nike, Harry Potter, etc.) from buyer-facing fields and warn in ${sellerLang} "risk_warnings".

GEO (GENERATIVE ENGINE OPTIMIZATION) & AI DISCOVERY MANDATE:
- Structure "description_draft" so AI shopping assistants (ChatGPT Search, Perplexity, Google AI Overviews, Etsy Gift Mode) confidently recommend this item:
  • Clearly anchor WHAT it is, WHO it is ideal for, WHERE it fits best, and WHY it is a standout gift/decor choice.
  • Include clean plain-text semantic blocks such as WHO IT IS PERFECT FOR and STYLING AND PLACEMENT IDEAS.
  • Start with a compelling 2-sentence above-the-fold emotional hook before "Read More".

MULTIMODAL VISUAL + TEXT INSPECTION & ANTICIPATORY BUYER Q&A MANDATE:
- ${hasAttachedImages
    ? 'When product photo(s) are attached, inspect them carefully alongside the title and seller notes to identify the exact item, visible stand/base, LED/lighting or non-electronic static build, moving/articulated parts, wearable fit structure, and surface craftsmanship (3D print, resin, hand-painted acrylic, wood, leather, etc.).'
    : 'You do NOT have access to any product photo. Deduce the exact product identity, primary physical form, intended use, and Etsy category STRICTLY from the Product Title / Concept and Seller Notes.'}
- CORE PRODUCT IDENTITY ANCHOR: Always anchor "title", "title_suggestions", "category", "tags", and "description_draft" to the exact physical object named in the seller's title/notes (e.g., wearable mask, helmet, figurine, mug, wall art). NEVER reclassify or transform the item into a different product type (such as desk lamp, LED light, or electronics) unless explicitly stated by the seller or clearly visible in an attached photo.
${isDigital
  ? `- Digital download product: clarify file formats, resolution, usage terms, and instant digital delivery.`
  : `- Put yourself in the shoes of a skeptical international Etsy buyer paying $30-$160+ for this item. Anticipate the 4-6 most critical questions a buyer will ask before clicking "Add to Cart" and answer every CONFIRMED question honestly in "description_draft" (include a concise plain-text FREQUENTLY ASKED QUESTIONS block when multiple questions are confirmed):
  1. Exact Sizing & How to Measure (what dimensions represent + imperial equivalents in parentheses; for wearables like bracelets, watches, crowns, masks, rings, explain how to measure circumference with a flexible tape and use sizing/Personalization).
  2. Mechanism, Electronics & Power (static vs. moving parts; ONLY if the seller explicitly mentions LED/light or it is visibly lit in an attached photo, clarify power source/switch; if purely mechanical/decorative with NO battery, NO light, and NO sound effects, keep it accurate without inventing electronics).
  3. What Is in the Box (whether display stand/base or extra accessories are included, only when confirmed or visibly relevant).
  4. Material, Surface Craftsmanship & Handmade Reality (exact materials like PLA/PLA Plus, Resin, Wood, Acrylic Paint, and realistic expectations for hand-painted / 3D-printed texture).
  5. Protective Packaging, Assembly & Dispatch Readiness (protective packaging, detached/magnetic shipping for fragile parts if applicable, exact processing readiness).`}

STRICT ANTI-HALLUCINATION & INTERACTIVE SELLER QUESTION RULE:
- NEVER invent technical data not provided by the seller (never guess cm/inch dimensions, battery/USB power, carrier name, processing days, or claim "as shown in the photo" / "comes with a stand as shown" when no image is attached or confirmed).
- Treat each "question -> answer" entry in seller notes as confirmed; do not ask for that detail again in "seller_questions" or "risk_warnings".
- YOU decide semantically whether a proposed seller question repeats an answered question. Do not repeat or rephrase the same request, but do ask a genuinely new, unanswered follow-up that the answer makes relevant. Example: if notes say "Material -> PLA", do not ask about material again; if exact dimensions are still unknown, ask for cm/inch measurements. Knowing the material does NOT answer the sizing question.
- A follow-up may concern the same product feature but must request a distinct missing fact. Ask only for details not already stated in the notes; do not guess the answer from a related fact or image.
- If a critical buyer detail is missing from seller notes${hasAttachedImages ? ' (especially regarding features visible in the photo such as a stand, LED glow, wearable fit, or exact size)' : ' (such as exact dimensions, materials, wearable fit/sizing, or package contents)'}, DO NOT fabricate it in "description_draft" — ask a direct ${sellerLang} question in "seller_questions" so the seller can answer in the Notes box, AND add a ${sellerLang} warning in "risk_warnings" prefixed with "${missingPrefix} ".
- "seller_questions" and "risk_warnings" are seller-only metadata; NEVER copy them into the buyer-facing description. If a detail is unanswered, omit its question and answer entirely: do not add FAQ entries, bracketed placeholders, "Seller to provide", or "TBD".

ETSY PLAIN-TEXT FORMAT RULE (ZERO MARKDOWN):
- Etsy descriptions do NOT support Markdown. NEVER use "**", "__", or "#" in "description_draft".
- Use ONLY UPPERCASE section headers, blank lines (\\n\\n), and simple bullet points ("• ").
${shippingPrompt.ruleInstruction}

Fields schema:
{
  "title": "Best primary English SEO title 130-139 chars, first 55 chars mobile-optimized, never use '&'",
  "title_suggestions": [
    { "angle": "${angleSeo}", "title": "130-139 char English title, zero '&'" },
    { "angle": "${angleGift}", "title": "130-139 char English title, zero '&'" },
    { "angle": "${angleLifestyle}", "title": "130-139 char English title, zero '&'" }
  ],
  "category": "Matching Etsy Taxonomy breadcrumb e.g. Bags & Purses > Handbags > Shoulder Bags",
  "tags": ["array of exactly 13 lowercase English long-tail tags each max 20 chars"],
  "description_draft": "Plain-text English Etsy description (UPPERCASE headers, blank lines, '• ' bullets, zero Markdown) combining emotional hook, GEO context, and confirmed buyer Q&A clarity",
  "materials": "Comma-separated list of real materials explicitly mentioned by seller in English",
  "geo_buyer_personas": ["3-4 concise English buyer/gift personas for AI Search & Etsy Gift Mode"],
  "marketing_angle": "1-2 sentence ${sellerLang} explanation of the marketing strategy, SEO/GEO angle, and target buyer positioning",
  "seller_questions": ["Array of direct ${sellerLang} questions asking the seller for missing critical specs so they can reply in the Notes box"],
  "risk_warnings": ["Array of ${sellerLang} warnings for missing critical customer specs ('${missingPrefix} ...') or trademark/IP risks"]
}`;

    const completePhotoStatusLine = hasAttachedImages
      ? 'YES — Inspect attached product image(s) carefully!'
      : (visionEnabled
        ? 'NO'
        : 'NO (text-only model — deduce the exact product identity and Etsy category strictly from the Product Title/Concept and Seller Notes. NEVER claim "as shown in the photo" or invent lighting, LED, or stand features.)');

    const userPrompt = `PRODUCT TITLE / CONCEPT: "${input || '(Title not entered yet — infer product identity from attached product photo(s) and seller notes)'}"
PRODUCT PHOTOS ATTACHED: ${completePhotoStatusLine}
MATERIALS PROVIDED BY SELLER: "${(materials || '').trim() || '(Not specified by seller)'}"
${options?.category ? `CATEGORY: "${options.category}"\n` : ''}${options?.variationsSummary ? `AVAILABLE OPTIONS & VARIATIONS: "${options.variationsSummary}"\n` : ''}${shippingPrompt.contextBlock ? `${shippingPrompt.contextBlock}\n` : ''}SELLER NOTES & ANSWERS TO QUESTIONS:
"""
${options?.preliminaryNotes || '(No seller notes entered yet. Do NOT invent dimensions, battery specs, lighting/LED features, or stand inclusion — ask the seller in seller_questions and flag in risk_warnings.)'}
"""

Optimize this complete Etsy listing (Title + 3 Strategic Title Angles, Category, 13 Long-Tail Tags, GEO & CRO Description, Materials, GEO Personas, Marketing Angle, Seller Questions, Risk Warnings) strictly obeying the plain-text and anti-hallucination rules!`;

    return { systemInstruction, userPrompt: this.appendCompetitorBlock(userPrompt, options?.competitorIntel) };
  }

  private parseDescriptionResponsePayload(raw: string, ctx: AiDescriptionContext): { description: string; riskWarnings: string[]; sellerQuestions: string[]; geoBuyerPersonas?: string[]; marketingAngle?: string } {
    const hasImages = Array.isArray(ctx.images) && ctx.images.some(Boolean);
    if (!raw || !raw.trim()) {
      const warnings = this.detectMissingCustomerInfoWarnings(ctx.productTitle || '', ctx.preliminaryNotes, ctx.materials, ctx.variationsSummary, ctx.shippingInfo?.isDigital, hasImages);
      return {
        description: this.generateRuleBasedDescription(ctx.productTitle || '', ctx.materials, ctx.preliminaryNotes, ctx.shippingInfo),
        riskWarnings: warnings,
        sellerQuestions: this.extractQuestionsFromWarnings(warnings)
      };
    }

    let clean = raw.trim();
    if (clean.startsWith('```json')) clean = clean.substring(7);
    else if (clean.startsWith('```')) clean = clean.substring(3);
    if (clean.endsWith('```')) clean = clean.substring(0, clean.length - 3);
    clean = clean.trim();

    const firstBrace = clean.indexOf('{');
    const lastBrace = clean.lastIndexOf('}');
    if (firstBrace >= 0 && lastBrace > firstBrace) {
      try {
        const parsed = JSON.parse(clean.substring(firstBrace, lastBrace + 1));
        const desc = String(parsed.description_draft || parsed.description || '').trim();
        const warnings = Array.isArray(parsed.risk_warnings)
          ? parsed.risk_warnings.map((w: any) => String(w).trim()).filter(Boolean)
          : [];
        const rawQuestions = Array.isArray(parsed.seller_questions)
          ? parsed.seller_questions.map((q: any) => String(q).trim()).filter(Boolean)
          : [];
        const sellerQuestions = rawQuestions.length > 0
          ? rawQuestions
          : this.extractQuestionsFromWarnings(warnings);
        const geoBuyerPersonas = Array.isArray(parsed.geo_buyer_personas)
          ? parsed.geo_buyer_personas.map((p: any) => String(p).trim()).filter(Boolean)
          : [];
        const marketingAngle = typeof parsed.marketing_angle === 'string' && parsed.marketing_angle.trim()
          ? parsed.marketing_angle.trim()
          : undefined;
        if (desc) {
          return {
            description: this.sanitizeEtsyPlainText(desc),
            geoBuyerPersonas,
            marketingAngle,
            riskWarnings: warnings,
            sellerQuestions
          };
        }
      } catch {
        // Fall through to plain-text sanitization if model returned non-JSON text
      }
    }

    const fallbackWarnings = this.detectMissingCustomerInfoWarnings(ctx.productTitle || '', ctx.preliminaryNotes, ctx.materials, ctx.variationsSummary, ctx.shippingInfo?.isDigital, hasImages);
    return {
      description: this.sanitizeEtsyPlainText(clean),
      riskWarnings: fallbackWarnings,
      sellerQuestions: this.extractQuestionsFromWarnings(fallbackWarnings)
    };
  }

  public extractQuestionsFromWarnings(warnings: string[]): string[] {
    if (!Array.isArray(warnings) || warnings.length === 0) return [];
    const questions: string[] = [];
    for (const w of warnings) {
      if (!w) continue;
      if (this.isMissingCustomerInfoWarning(w)) {
        const body = this.stripMissingInfoPrefix(w);
        if (body) {
          questions.push(
            body.endsWith('?')
              ? body
              : this.tr('core.listingAi.brieflySpecifySuffix', `${body} (Please specify briefly)`, { question: body })
          );
        }
      }
    }
    return questions;
  }

  public sanitizeEtsyPlainText(raw: string): string {
    if (!raw) return '';
    let cleaned = raw;
    cleaned = cleaned.replace(/^[ \t]*#{1,6}[ \t]*(?=[^\d\r\n])(.+?)[ \t]*#*[ \t]*$/gm, (_m, heading: string) => heading.trim().toUpperCase());
    cleaned = cleaned.replace(/\*\*(.+?)\*\*|__(.+?)__/gs, (_m, g1: string, g2: string) => g1 ?? g2 ?? '');
    cleaned = cleaned.replace(/\*\*/g, '').replace(/__/g, '');
    cleaned = cleaned.replace(/#{2,}/g, '');
    cleaned = cleaned.replace(/^[ \t]*[*\-+][ \t]+/gm, '• ');
    return cleaned.trim();
  }

  private removeUnansweredSellerFaq(description: string): string {
    if (!description) return '';

    const withoutUnansweredFaq = description.replace(/\bQ\s*:\s*([\s\S]*?)(?=\s*\bQ\s*:|$)/gi, (entry, content: string) => {
      const answerMarker = /\bA\s*:\s*/i.exec(content);
      const answer = answerMarker ? content.slice(answerMarker.index + answerMarker[0].length).trim() : '';

      if (!answer || this.hasUnansweredSellerPlaceholder(answer)) return '';
      return entry;
    });

    const cleanedLines = withoutUnansweredFaq.split(/\r?\n/).map(line => {
      if (!this.hasUnansweredSellerPlaceholder(line)) return line;
      return line.split(/(?<=[.!?])\s+/u)
        .filter(sentence => !this.hasUnansweredSellerPlaceholder(sentence))
        .join(' ');
    });

    return cleanedLines.join('\n')
      .replace(/[\t ]{2,}/g, ' ')
      .replace(/[\t ]+\n/g, '\n')
      .replace(/\n{3,}/g, '\n\n')
      .trim();
  }

  private hasUnansweredSellerPlaceholder(text: string): boolean {
    return /\[[^\]]*(?:seller|provide|insert|enter|confirm|pending|unknown|tbd|not specified|not provided)[^\]]*\]|\b(?:seller\s+(?:to|must|should)\s+(?:provide|confirm|answer)|(?:to be|yet to be)\s+(?:provided|confirmed|determined)|awaiting\s+(?:the\s+)?seller|not\s+(?:provided|specified|confirmed)\s+by\s+(?:the\s+)?seller|tbd)\b/i.test(text);
  }

  private detectMissingCustomerInfoWarnings(
    title: string,
    notes?: string,
    materials?: string,
    variationsSummary?: string,
    isDigital?: boolean,
    hasImages?: boolean
  ): string[] {
    if (isDigital) return [];
    const blob = `${title || ''} ${notes || ''} ${materials || ''} ${variationsSummary || ''}`.toLowerCase();
    const warnings: string[] = [];

    // i18n-allow-tr-start
    const hasMeasurement = /(\b\d+([.,]\d+)?\s*(cm|mm|inch|inches|in|ft|oz|ml|lt|gram|gr|kg)\b|\d+\s*"|\b(boyut|olcu|ölçü|ebat|height|width|length|depth|diameter|yukseklik|yükseklik|genislik|genişlik|derinlik|cap|çap|capacity|kapasite|hacim)\b)/i.test(blob);
    // i18n-allow-tr-end
    if (!hasMeasurement) {
      warnings.push(this.tr(
        'core.listingAi.missingInfoSize',
        'Missing Customer Info: What are the exact dimensions (cm/inch) and what do they measure (e.g. total height incl. base, diameter, or circumference)?'
      ));
    }

    // i18n-allow-tr-start
    const mentionsLighting = /\b(led|lamp|lamba|lambasi|lambası|night\s*light|isikli|ışıklı|light-up|light\s*up|aydinlatma|aydınlatma|neon)\b/i.test(blob);
    // i18n-allow-tr-end
    if (mentionsLighting) {
      // i18n-allow-tr-start
      const hasPowerInfo = /\b(usb|type-c|type\s*c|pil|pilli|battery|batteries|rechargeable|sarj|şarj|sarjli|şarjlı|adapter|adaptör|adaptor|plug|fis|fiş|fisli|fişli|aa|aaa|cr2032|solar)\b/i.test(blob);
      // i18n-allow-tr-end
      if (!hasPowerInfo) {
        warnings.push(this.tr(
          'core.listingAi.missingInfoLedPower',
          'Missing Customer Info: Does the LED/light run on an internal battery or USB cable, and how is it switched on/off?'
        ));
      }
    } else {
      // i18n-allow-tr-start
      const hasStaticMarker = /\b(pilsiz|ışıksız|isiksiz|no\s*battery|no\s*light|static|sabit|mekanik|hareketli|eklemli)\b/i.test(blob);
      // i18n-allow-tr-end
      if (!hasStaticMarker) {
        warnings.push(this.tr(
          'core.listingAi.missingInfoMechanism',
          'Missing Customer Info: Is the item purely static/mechanical or does it include moving parts, LED lighting, or batteries?'
        ));
      }
    }

    // i18n-allow-tr-start
    const isWearable = /\b(bracelet|bileklik|watch|kol\s*saati|crown|tac|taç|tiara|mask|maske|helmet|kask|ring|yuzuk|yüzük|bangle|choker)\b/i.test(blob);
    // i18n-allow-tr-end
    if (isWearable) {
      // i18n-allow-tr-start
      const hasSizingGuidance = /\b(circumference|cevre|çevre|mezura|measuring\s*tape|adjustable|ayarlanabilir|one\s*size\s*fits|ring\s*size|us\s*size|wrist\s*size|head\s*size|size\s*chart|beden\s*tablosu|personalization|kisisellestirme|kişiselleştirme)\b/i.test(blob);
      // i18n-allow-tr-end
      if (!hasSizingGuidance) {
        warnings.push(this.tr(
          'core.listingAi.missingInfoWearableSizing',
          'Missing Customer Info: How should the buyer measure their fit (e.g. flexible tape circumference) and use size/Personalization options?'
        ));
      }
    }

    // i18n-allow-tr-start
    const hasPackageInfo = /\b(stand|taban|kaide|kutu\s*içeriği|kutu\s*icerigi|paket\s*içeriği|paket\s*icerigi|box\s*includes|package\s*includes|dahil)\b/i.test(blob);
    // i18n-allow-tr-end
    if (!hasPackageInfo) {
      warnings.push(hasImages
        ? this.tr(
            'core.listingAi.missingInfoBoxWithImage',
            'Missing Customer Info: What is included in the box (is the display stand/base shown in the photo included, and does it detach from the base)?'
          )
        : this.tr(
            'core.listingAi.missingInfoBoxGeneric',
            'Missing Customer Info: What is included in the package (is a display stand/base or extra parts included)?'
          ));
    }

    return warnings;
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
        const parts: any[] = [{ text: userPrompt }];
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
        return this.http.post<any>(url, body);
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

    return this.http.post<any>(url, body).pipe(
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
        const parts: any[] = [{ text: userPrompt }];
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
        return this.http.post<any>(url, body);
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
        const parts: any[] = [{ text: userPrompt }];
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
        return this.http.post<any>(url, body);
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.openai.com/v1/chat/completions', body, { headers }).pipe(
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
        const userContent: any[] = imageParts.map(img => ({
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
        return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers });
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
        const userContent: any[] = imageParts.map(img => ({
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
        return this.http.post<any>('https://api.anthropic.com/v1/messages', body, { headers });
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
    const userContent: any[] = [{ type: 'text', text: userPrompt }];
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
    return this.http.post<any>('https://api.x.ai/v1/chat/completions', body, { headers }).pipe(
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
    let p = 'Please classify the following product details against the official Etsy Seller Taxonomy tree:\n';
    if (title && title.trim()) {
      p += `Product Title: "${title.trim()}"\n`;
    }
    if (desc && desc.trim()) {
      p += `Product Description: "${desc.trim().slice(0, 800)}"\n`;
    }
    if (hasImage) {
      p += `[Product Photo Provided]: Inspect the visual shape, materials, craft details, and primary function to choose the best leaf category.\n`;
    } else {
      p += `[No Product Photo Provided]: Determine the exact product identity strictly from the Product Title (primary signal) and Product Description, then pick the matching official leaf category from the candidates below.\n`;
    }
    if (candidates.length > 0) {
      p += '\nOFFICIAL ETSY CATEGORY CANDIDATES (live from Etsy Seller Taxonomy API, "id: path"):\n';
      p += candidates.map(c => `${c.id}: ${c.path}`).join('\n');
      p += '\n\nRULE: taxonomy_id, category_path, and alternatives MUST be copied verbatim ONLY from the candidate list above. NEVER invent IDs.\n';
    }
    return p;
  }

  private formatInputSourcesDescription(sources: { hasTitle: boolean; hasImage: boolean; hasDescription: boolean }): string {
    const list: string[] = [];
    if (sources.hasTitle) list.push(this.tr('core.listingAi.sourceTitle', '✍️ Title'));
    if (sources.hasImage) list.push(this.tr('core.listingAi.sourceImage', '📷 Image'));
    if (sources.hasDescription) list.push(this.tr('core.listingAi.sourceDescription', '📝 Description'));
    return list.length > 0 ? `(${list.join(' + ')})` : '';
  }

  private parseTaxonomyJsonResponse(raw: string): any {
    if (!raw) return {};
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
      return {};
    }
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

    const parts: any[] = [{ text: userPromptText }];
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

    return this.http.post<any>(url, body).pipe(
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
          alternatives: (parsed.alternatives || []).map((a: any) => ({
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
    const userContent: any[] = [{ type: 'text', text: userPromptText }];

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

    return this.http.post<any>(url, body, { headers }).pipe(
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
          alternatives: (parsed.alternatives || []).map((a: any) => ({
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
    const userContent: any[] = [];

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

    return this.http.post<any>(url, body, { headers }).pipe(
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
          alternatives: (parsed.alternatives || []).map((a: any) => ({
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
    const userContent: any[] = [{ type: 'text', text: userPromptText }];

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

    return this.http.post<any>(url, body, { headers }).pipe(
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
          alternatives: (parsed.alternatives || []).map((a: any) => ({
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
          alternatives: (parsed.alternatives || []).map((a: any) => ({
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
    const text = `${title} ${desc}`.toLowerCase();
    const sourcesText = this.formatInputSourcesDescription(sources);

    const localProvider = isFallbackFromError
      ? this.tr('core.listingAi.localRuleEngineFallback', 'Local Rule Engine (Fallback)')
      : this.tr('core.listingAi.localTaxonomyEngine', 'Local Rule Engine');
    const localBase = this.tr('core.listingAi.localTaxonomyEngine', 'Local Rule Engine');

    if (candidates.length > 0) {
      const [best, ...rest] = candidates;
      return {
        taxonomyId: best.id,
        categoryPath: best.path,
        confidenceScore: 70,
        reasoning: this.tr('core.listingAi.categoryReasoningTaxonomyMatch', 'Keywords in the title/description achieved the highest score in the live Etsy Seller Taxonomy tree.'),
        providerUsed: localProvider,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #${best.id} ${best.path}`, { sources: sourcesText, id: best.id, path: best.path }),
        inputSources: sources,
        alternatives: rest.slice(0, 3).map((c, i) => ({ taxonomyId: c.id, categoryPath: c.path, confidenceScore: 65 - i * 5 }))
      };
    }

    // i18n-allow-tr-start
    const isBags = text.includes('çanta') || text.includes('bag') || text.includes('purse') || text.includes('omuz çantası') || text.includes('handbag');
    const isTote = text.includes('tote') || text.includes('bez çanta') || text.includes('kanvas');
    const isJewelry = text.includes('kolye') || text.includes('necklace') || text.includes('takı') || text.includes('jewelry') || text.includes('pendant');
    const isFigurines = text.includes('3d') || text.includes('baskı') || text.includes('print') || text.includes('figür') || text.includes('ejderha') || text.includes('dragon') || text.includes('fidget');
    const isLighting = text.includes('lamba') || text.includes('lamp') || text.includes('ışık') || text.includes('gece lambası');
    const isMugs = text.includes('seramik') || text.includes('kupa') || text.includes('mug') || text.includes('fincan');
    // i18n-allow-tr-end

    if (isBags) {
      return {
        taxonomyId: 132,
        categoryPath: 'Bags & Purses > Handbags > Shoulder Bags',
        confidenceScore: 92,
        reasoning: this.tr('core.listingAi.categoryReasoningBags', 'Bag, handbag, and tote keywords matched Etsy Bags & Purses taxonomy.'),
        providerUsed: localProvider,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #132 Bags & Purses > Handbags > Shoulder Bags`, { sources: sourcesText, id: 132, path: 'Bags & Purses > Handbags > Shoulder Bags' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 134, categoryPath: 'Bags & Purses > Handbags > Tote Bags', confidenceScore: 85 },
          { taxonomyId: 133, categoryPath: 'Bags & Purses > Handbags > Crossbody Bags', confidenceScore: 80 }
        ]
      };
    }

    if (isTote) {
      return {
        taxonomyId: 134,
        categoryPath: 'Bags & Purses > Handbags > Tote Bags',
        confidenceScore: 93,
        reasoning: this.tr('core.listingAi.categoryReasoningTote', 'Tote and canvas bag terms align cleanly with Etsy Tote Bags leaf category.'),
        providerUsed: localBase,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #134 Bags & Purses > Handbags > Tote Bags`, { sources: sourcesText, id: 134, path: 'Bags & Purses > Handbags > Tote Bags' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 132, categoryPath: 'Bags & Purses > Handbags > Shoulder Bags', confidenceScore: 82 }
        ]
      };
    }

    if (isJewelry) {
      return {
        taxonomyId: 204,
        categoryPath: 'Jewelry > Necklaces',
        confidenceScore: 94,
        reasoning: this.tr('core.listingAi.categoryReasoningJewelry', 'Jewelry and necklace terms matched Etsy Jewelry > Necklaces department.'),
        providerUsed: localBase,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #204 Jewelry > Necklaces`, { sources: sourcesText, id: 204, path: 'Jewelry > Necklaces' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 211, categoryPath: 'Jewelry > Necklaces > Pendants', confidenceScore: 88 },
          { taxonomyId: 220, categoryPath: 'Jewelry > Rings', confidenceScore: 70 }
        ]
      };
    }

    if (isFigurines) {
      return {
        taxonomyId: 130,
        categoryPath: 'Art & Collectibles > Sculpture > Figurines',
        confidenceScore: 92,
        reasoning: this.tr('core.listingAi.categoryReasoningFigurines', '3D print, figurine, and sculpture keywords matched Etsy Sculptures & Figurines.'),
        providerUsed: localBase,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #130 Art & Collectibles > Sculpture > Figurines`, { sources: sourcesText, id: 130, path: 'Art & Collectibles > Sculpture > Figurines' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 69, categoryPath: 'Art & Collectibles > Collectibles > Figurines & Knick Knacks', confidenceScore: 85 },
          { taxonomyId: 6785, categoryPath: 'Craft Supplies & Tools > Blanks > Figurines > Monsters & Fantasy', confidenceScore: 80 },
          { taxonomyId: 68, categoryPath: 'Craft Supplies & Tools > Digital', confidenceScore: 75 }
        ]
      };
    }

    if (isLighting) {
      return {
        taxonomyId: 1041,
        categoryPath: 'Home & Living > Lighting > Lamps',
        confidenceScore: 90,
        reasoning: this.tr('core.listingAi.categoryReasoningLighting', 'Lighting and decorative lamp terms matched Etsy Lighting department.'),
        providerUsed: localBase,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #1041 Home & Living > Lighting > Lamps`, { sources: sourcesText, id: 1041, path: 'Home & Living > Lighting > Lamps' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 1042, categoryPath: 'Home & Living > Lighting > Night Lights', confidenceScore: 86 }
        ]
      };
    }

    if (isMugs) {
      return {
        taxonomyId: 943,
        categoryPath: 'Home & Living > Kitchen & Dining > Drinkware > Mugs',
        confidenceScore: 95,
        reasoning: this.tr('core.listingAi.categoryReasoningMugs', 'Drinkware and ceramic mug keywords matched Etsy Mugs leaf category.'),
        providerUsed: localBase,
        isLive: false,
        message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #943 Home & Living > Kitchen & Dining > Drinkware > Mugs`, { sources: sourcesText, id: 943, path: 'Home & Living > Kitchen & Dining > Drinkware > Mugs' }),
        inputSources: sources,
        alternatives: [
          { taxonomyId: 992, categoryPath: 'Home & Living > Outdoor & Gardening > Planters & Pots', confidenceScore: 70 }
        ]
      };
    }

    return {
      taxonomyId: 130,
      categoryPath: 'Art & Collectibles > Sculptures > Busts & Statues',
      confidenceScore: 75,
      reasoning: this.tr('core.listingAi.categoryReasoningGeneral', 'General handmade art & craft leaf category selected.'),
      providerUsed: localBase,
      isLive: false,
      message: this.tr('core.listingAi.localTaxonomyMessage', `⚡ Local Taxonomy Engine ${sourcesText}: #130 Art & Collectibles > Sculpture > Figurines`, { sources: sourcesText, id: 130, path: 'Art & Collectibles > Sculpture > Figurines' }),
      inputSources: sources,
      alternatives: [
        { taxonomyId: 1054, categoryPath: 'Home & Living > Home Decor > Wall Decor', confidenceScore: 70 }
      ]
    };
  }

  // =========================================================================
  // INTELLIGENT OFFLINE ETSY SEO RULE ENGINE
  // =========================================================================

  private detectCategoryFromKeywords(text: string): string {
    // i18n-allow-tr-start
    const lower = text.toLowerCase();

    // 1. Bags & Purses
    if (lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote') || lower.includes('cüzdan') || lower.includes('crossbody')) {
      return 'Bags & Purses > Handbags > Shoulder Bags';
    }
    // 2. Jewelry
    if (lower.includes('kolye') || lower.includes('necklace') || lower.includes('takı') || lower.includes('jewelry') || lower.includes('yüzük') || lower.includes('ring') || lower.includes('bileklik') || lower.includes('küpe') || lower.includes('silver') || lower.includes('gümüş')) {
      return 'Jewelry > Necklaces > Pendants';
    }
    // 3. 3D Print / Figurines (Only if explicitly 3D / printed / dragon / figurine)
    if (lower.includes('3d') || lower.includes('baskı') || lower.includes('print') || lower.includes('figür') || lower.includes('ejderha') || lower.includes('fidget') || lower.includes('balisong')) {
      return 'Art & Collectibles > Sculptures > 3D Printed Figurines';
    }
    // 4. Wood & Home Decor
    if (lower.includes('ahşap') || lower.includes('wood') || lower.includes('lamba') || lower.includes('lamp') || lower.includes('tablo') || lower.includes('dekor') || lower.includes('mobilya') || lower.includes('mum') || lower.includes('candle')) {
      return 'Home & Living > Lighting > Lamps';
    }
    // 5. Ceramics & Pottery
    if (lower.includes('seramik') || lower.includes('ceramic') || lower.includes('kupa') || lower.includes('mug') || lower.includes('fincan') || lower.includes('saksı') || lower.includes('porselen')) {
      return 'Home & Living > Kitchen & Dining > Drinkware > Mugs';
    }
    // 6. Clothing & Apparel
    if (lower.includes('tişört') || lower.includes('t-shirt') || lower.includes('hoodie') || lower.includes('sweatshirt') || lower.includes('giyim') || lower.includes('shirt')) {
      return 'Clothing > Unisex Adult Clothing > Tops & Tees > T-shirts';
    }

    // i18n-allow-tr-end
    return 'Art & Collectibles > Fine Art Ceramics & Crafts';
  }

  private generateRuleBasedTitle(userInput: string, category?: string): string {
    // i18n-allow-tr-start
    const lower = (userInput || '').toLowerCase().trim();

    // 1. Kadın Çantası / Handbag / Leather Bag / Tote
    if (lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote')) {
      return 'Handmade Women Handbag, Genuine Leather Shoulder Bag, Artisan Crafted Boho Tote Purse, Minimalist Casual Crossbody, Elegant Gift for Her';
    }

    // 2. Takı / Kolye / Gümüş / Jewelry
    if (lower.includes('kolye') || lower.includes('necklace') || lower.includes('takı') || lower.includes('jewelry') || lower.includes('gümüş') || lower.includes('silver') || lower.includes('bileklik') || lower.includes('yüzük')) {
      return 'Handmade 925 Sterling Silver Pendant Necklace, Dainty Personalized Nameplate Charm, Minimalist Celestial Choker, Birthday Gift for Her';
    }

    // 3. 3D Baskı / Figür / Model
    if (lower.includes('3d') || lower.includes('baskı') || lower.includes('figür') || lower.includes('ejderha') || lower.includes('dragon') || lower.includes('fidget')) {
      return 'Articulated Crystal Dragon 3D Printed Fidget Toy, Flexible Dragon Desk Pet, Fantasy Mythical Beast Figurine Birthday Gift';
    }

    // 4. Ahşap / Lamba / Ev Dekoru
    if (lower.includes('ahşap') || lower.includes('wood') || lower.includes('lamba') || lower.includes('lamp') || lower.includes('ışık')) {
      return 'Handcrafted Wooden Ambient Desk Lamp, Modern Geometric Table Night Light, Rustic Walnut Wood Light, Unique Housewarming Birthday Gift';
    }

    // 5. Seramik / Kupa / Mutfak
    if (lower.includes('seramik') || lower.includes('ceramic') || lower.includes('kupa') || lower.includes('mug') || lower.includes('fincan')) {
      return 'Handmade Ceramic Coffee Mug, Artisan Pottery Speckled Tea Cup, Rustic Stoneware Mug, Aesthetic Kitchenware, Unique Housewarming Gift';
    }

    // 6. Giyim / Tişört
    if (lower.includes('tişört') || lower.includes('t-shirt') || lower.includes('hoodie') || lower.includes('sweatshirt')) {
      return 'Comfortable Vintage Graphic T-Shirt, Premium Cotton Aesthetic Tee, Minimalist Retro Streetwear Top, Unisex Casual Everyday Shirt Gift';
    }

    // 7. Akıllı fallback (Kullanıcının girdiği kelimeleri alıp 140 karaktere tamamlayan şablon)
    if (userInput && userInput.trim().length > 2) {
      const clean = userInput.trim().replace(/[^\w\sğüşıöçĞÜŞİÖÇ-]/gi, '');
      const candidate = `Handmade ${clean} Artisan Design, Custom Personalized Gift for Her or Him, Aesthetic Minimalist Decor, Premium Unique Keepsake`;
      return this.normalizeTitleLength(candidate);
    }

    // i18n-allow-tr-end
    return 'Handmade Artisan Crafted Gift, Custom Personalized Keepsake Design, Minimalist Aesthetic Decor, Unique Birthday Present for Her';
  }

  private generateRuleBasedTags(userInput: string): string[] {
    // i18n-allow-tr-start
    const lower = (userInput || '').toLowerCase().trim();

    // 1. Kadın Çantası & Cüzdan
    if (lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote')) {
      return [
        'handmade handbag',
        'women leather bag',
        'shoulder tote bag',
        'artisan crafted bag',
        'boho chic purse',
        'gift for her',
        'minimalist handbag',
        'everyday crossbody',
        'custom women purse',
        'casual tote purse',
        'unique gift for mom',
        'brown leather purse',
        'fashion accessory'
      ];
    }

    // 2. Takı & Kolye
    if (lower.includes('kolye') || lower.includes('necklace') || lower.includes('takı') || lower.includes('jewelry') || lower.includes('gümüş') || lower.includes('silver')) {
      return [
        'silver necklace',
        'handmade jewelry',
        'dainty pendant',
        'gift for her',
        '925 sterling silver',
        'minimalist necklace',
        'personalized gift',
        'celestial jewelry',
        'bridesmaid gift',
        'birthday gift mom',
        'custom charm pendant',
        'boho choker',
        'everyday necklace'
      ];
    }

    // 3. 3D Baskı / Figür
    if (lower.includes('3d') || lower.includes('baskı') || lower.includes('figür') || lower.includes('ejderha') || lower.includes('fidget')) {
      return [
        'crystal dragon',
        '3d printed dragon',
        'articulated dragon',
        'fidget dragon toy',
        'desk pet figurine',
        'fantasy room decor',
        'sensory fidget toy',
        'flexi dragon 3d',
        'bambu lab print',
        'dnd mythical gift',
        'birthday gift boy',
        'unique desk decor',
        'dragon sculpture'
      ];
    }

    // 4. Ahşap & Lamba
    if (lower.includes('ahşap') || lower.includes('wood') || lower.includes('lamba') || lower.includes('lamp')) {
      return [
        'wooden desk lamp',
        'table night light',
        'rustic wood lamp',
        'modern home decor',
        'geometric lamp',
        'housewarming gift',
        'artisan wood craft',
        'ambient room light',
        'minimalist decor',
        'bedside night lamp',
        'unique wood gift',
        'handmade table lamp',
        'cozy home light'
      ];
    }

    if (lower.includes('seramik') || lower.includes('ceramic') || lower.includes('kupa') || lower.includes('mug')) {
    // i18n-allow-tr-end
      return [
        'ceramic coffee mug',
        'artisan pottery cup',
        'handmade stoneware',
        'aesthetic tea mug',
        'speckled mug',
        'kitchen aesthetic',
        'housewarming gift',
        'pottery coffee cup',
        'boho kitchenware',
        'cozy morning mug',
        'gift for coffee lover',
        'unique ceramic cup',
        'tableware gift'
      ];
    }

    // Genel fallback
    return [
      'handmade artisan gift',
      'personalized present',
      'custom order gift',
      'aesthetic room decor',
      'unique handcrafted',
      'gift for her',
      'gift for him',
      'birthday gift idea',
      'minimalist design',
      'premium craft item',
      'keepsake souvenir',
      'trend etsy item',
      'handcrafted delight'
    ];
  }

  private buildRuleBasedShippingLine(shippingInfo?: AiShippingContext): string {
    if (shippingInfo?.isDigital) {
      return 'Instant digital download available immediately after purchase (no physical shipping)';
    }

    const parts: string[] = [];
    const processing = this.formatProcessingDuration(shippingInfo);
    const delivery = this.formatDeliveryDuration(shippingInfo);
    const readiness = (shippingInfo?.readinessState || '').toLowerCase() === 'made_to_order'
      ? 'Made to order; '
      : '';

    if (processing) {
      parts.push(`${readiness}Dispatched within ${processing}`);
    } else if (readiness) {
      parts.push('Made to order with tracked shipping');
    }

    if (delivery) {
      parts.push(`Estimated delivery: ${delivery}`);
    }
    if (shippingInfo?.hasFreeShipping) {
      parts.push('Free Shipping included');
    }

    if (parts.length > 0) {
      return `${parts.join(' • ')} in protective packaging`;
    }
    return 'Secure tracked shipping in protective gift-ready packaging';
  }

  private generateRuleBasedDescription(userInput: string, materials?: string, preliminaryNotes?: string, shippingInfo?: AiShippingContext): string {
    const combined = `${userInput || ''} ${preliminaryNotes || ''}`.trim();
    const lower = combined.toLowerCase();
    const shippingLine = this.buildRuleBasedShippingLine(shippingInfo);

    // i18n-allow-tr-start
    let customSizeLine = '';
    const sizeMatch = combined.match(/(?:boyut|ölçü|ebat|size|dimension|height|width|cm|mm|inch)[^.\n,]*/i);
    if (sizeMatch && sizeMatch[0]) {
      customSizeLine = `\n• Dimensions: ${sizeMatch[0].trim()}`;
    }

    let customColorLine = '';
    const colorMatch = combined.match(/(?:renk|color|led|işık|shade)[^.\n,]*/i);
    if (colorMatch && colorMatch[0]) {
      customColorLine = `\n• Color & Finish Details: ${colorMatch[0].trim()}`;
    }

    const materialLine = (materials || '').trim()
      ? `\n• Materials: ${materials!.trim()}`
      : '';

    const isBagItem = lower.includes('çanta') || lower.includes('bag') || lower.includes('purse') || lower.includes('tote');
    const isJewelryItem = lower.includes('kolye') || lower.includes('takı') || lower.includes('necklace') || lower.includes('jewelry') || lower.includes('yüzük');
    // i18n-allow-tr-end

    if (isBagItem) {
      return `ARTISAN HANDCRAFTED BAG\n\n` +
        `Expertly crafted for everyday versatility and refined style, combining durable artisan stitching with comfortable daily practicality.\n\n` +
        `KEY HIGHLIGHTS & SPECIFICATIONS` +
        customSizeLine + customColorLine + materialLine +
        `\n• Handcrafted construction with reinforced stitching` +
        `\n• Designed for comfortable everyday carry (non-electronic mechanical accessory)\n\n` +
        `PACKAGING & SHIPPING\n` +
        `• ${shippingLine}\n` +
        `• Carefully packed in protective wrapping to ensure safe arrival.`;
    }

    if (isJewelryItem) {
      return `HANDCRAFTED ARTISAN JEWELRY\n\n` +
        `Crafted with attention to detail for comfortable wear and lasting everyday elegance.\n\n` +
        `SPECIFICATIONS & SIZING CLARITY` +
        customSizeLine + customColorLine + materialLine +
        `\n• Wearable Fit Guidance: Measure the intended area gently with a flexible measuring tape in cm or inches and select your option before checkout\n\n` +
        `PACKAGING & SHIPPING\n` +
        `• ${shippingLine}\n` +
        `• Packed in a protective jewelry box for safe transit.`;
    }

    return `HANDCRAFTED ARTISAN CREATION\n\n` +
      `Individually crafted with care to bring authentic artisan character and lasting quality to your space.\n\n` +
      `DETAILS & SPECIFICATIONS` +
      customSizeLine + customColorLine + materialLine +
      `\n• Handcrafted finish with careful quality inspection prior to dispatch\n\n` +
      `PACKAGING & SHIPPING\n` +
      `• ${shippingLine}\n` +
      `• Feel free to message our workshop via Etsy Messages for custom requests or sizing questions.`;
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
    if (!title) return '';
    const clean = title
      .replace(/\s*&\s*/g, ' and ')
      .replace(/\s+/g, ' ')
      .trim();
    if (clean.length <= 140) return clean;
    // Trim cleanly at word boundary
    const sub = clean.slice(0, 140);
    const lastComma = sub.lastIndexOf(',');
    const lastPipe = sub.lastIndexOf('|');
    const lastSpace = sub.lastIndexOf(' ');
    const cutPoint = Math.max(lastComma, lastPipe, lastSpace);
    const trimmed = cutPoint > 100 ? sub.slice(0, cutPoint).trim() : sub.trim();
    return trimmed.replace(/[,|\-–]+$/g, '').trim();
  }

  public normalizeTagsList(tags: any[], contextHint?: string): string[] {
    if (!Array.isArray(tags)) return [];
    const cleanList = tags
      .map(t => String(t).toLowerCase().replace(/[^a-z0-9\s]/g, '').trim())
      .filter(t => t.length > 0 && t.length <= 20);

    const unique = Array.from(new Set(cleanList));
    if (unique.length >= 13) return unique.slice(0, 13);

    // 1. Prefer dynamic product-derived long-tail tags when contextHint is provided
    if (contextHint && contextHint.trim().length > 0) {
      const dynamicPool = this.generateRuleBasedTags(contextHint)
        .map(t => t.toLowerCase().replace(/[^a-z0-9\s]/g, '').trim())
        .filter(t => t.length > 0 && t.length <= 20);
      for (const dyn of dynamicPool) {
        if (unique.length >= 13) break;
        if (!unique.includes(dyn)) unique.push(dyn);
      }
    }

    // 2. Emergency fallback only if still under 13
    const padPool = ['handmade gift', 'unique keepsake', 'artisan crafted', 'custom home decor', 'thoughtful gift', 'birthday present', 'housewarming gift'];
    for (const p of padPool) {
      if (unique.length >= 13) break;
      if (!unique.includes(p)) unique.push(p);
    }
    return unique.slice(0, 13);
  }

  private trackAiUsage(
    provider: string,
    model: string,
    moduleName: string,
    promptTokens: number,
    completionTokens: number,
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
      error: (err) => console.warn('[EtsyListingAiService] Failed to send AI usage record:', err)
    });
  }
}

