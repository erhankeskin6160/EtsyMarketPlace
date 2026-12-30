import { extractHttpErrorText } from '../utils/http-error.util';
import { appLogger } from '../utils/app-logger.util';
import { Injectable, computed, effect, signal, inject, untracked } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { TRANSLOCO_LOADER, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from './auth.service';

export interface AiOptimizationSettings {
  provider: 'Gemini' | 'OpenAI' | 'Claude' | 'DeepSeek' | 'Evren' | 'Grok' | 'Offline';

  // Gemini
  geminiApiKey: string;
  geminiModel: string;
  geminiImageModel: string;

  // OpenAI
  openAiApiKey: string;
  openAiModel: string;
  openAiImageModel: string;

  // Claude
  claudeApiKey: string;
  claudeModel: string;

  // DeepSeek
  deepSeekApiKey: string;
  deepSeekModel: string;

  // EVREN (T.C. SSB Milli AI Platformu)
  evrenApiKey: string;
  evrenModel: string;

  // xAI Grok
  grokApiKey: string;
  grokModel: string;

  // Vision Studio & Dekupe
  photoRoomApiKey: string;
  bflApiKey: string;
  ideogramApiKey: string;

  // System Security & Fallback
  allowSilentOfflineFallback: boolean;
  strictNeverOffline: boolean;

  // Custom Override
  customModel: string;
}

export interface AiKeyStatusDto {
  hasKey: boolean;
  maskedKey: string;
}

export interface AiSettingsSummaryDto {
  exists: boolean;
  provider: string;
  geminiModel: string;
  geminiImageModel: string;
  openAiModel: string;
  openAiImageModel: string;
  claudeModel: string;
  deepSeekModel: string;
  evrenModel: string;
  grokModel: string;
  customModel: string;
  allowSilentOfflineFallback: boolean;
  strictNeverOffline: boolean;
  keyStatus: Record<string, AiKeyStatusDto>;
}

export interface MigrateUserAiKeysResultDto {
  migrated: boolean;
  migratedProviders: string[];
  summary: AiSettingsSummaryDto;
}

interface AiProviderTestResponseDto {
  success: boolean;
  latencyMs: number;
  message: string;
  provider?: string;
  resolvedModel?: string;
  availableModels?: string[];
}

export interface ClonedVariationRow {
  key: string;
  price: number;
  quantity: number;
  active: boolean;
}

export interface ClonedMarketListing {
  id: number | string;
  title: string;
  priceUsd: number;
  tags: string[];
  description?: string;
  category?: string;
  taxonomyId?: number;
  imageUrl?: string;
  imageUrls?: string[];
  materials?: string[];
  shopName?: string;
  seoScore?: number;
  marketScore?: number;
  hasVariations?: boolean;
  varType1?: string;
  varValues1?: string;
  enableVar2?: boolean;
  varType2?: string;
  varValues2?: string;
  variationRows?: ClonedVariationRow[];
  variationWarning?: string;
  sourceListingUrl?: string;
}

const STORAGE_KEY = 'etsy_ai_optimization_settings';
const LEGACY_COPILOT_KEY = 'etsy_gemini_config';

export const AI_SECRET_KEY_FIELDS = [
  'geminiApiKey',
  'openAiApiKey',
  'claudeApiKey',
  'deepSeekApiKey',
  'evrenApiKey',
  'grokApiKey',
  'photoRoomApiKey',
  'bflApiKey',
  'ideogramApiKey',
  'openAiAdminApiKey',
  'platformToken'
] as const;

const SECRET_KEY_FIELD_SET = new Set<string>(AI_SECRET_KEY_FIELDS.map(k => k.toLowerCase()));

const DEFAULT_SETTINGS: AiOptimizationSettings = {
  provider: 'Gemini',
  geminiApiKey: '',
  geminiModel: 'gemini-2.5-flash',
  geminiImageModel: 'gemini-2.5-flash-image',
  openAiApiKey: '',
  openAiModel: 'gpt-4o',
  openAiImageModel: 'gpt-image-2.5-flare',
  claudeApiKey: '',
  claudeModel: 'claude-3-7-sonnet-20250219',
  deepSeekApiKey: '',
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
};

@Injectable({
  providedIn: 'root'
})
export class AiSettingsService {
  private http = inject(HttpClient);
  private authService = inject(AuthService, { optional: true });
  private transloco = inject(TRANSLOCO_LOADER, { optional: true }) ? inject(TranslocoService) : null;
  private readonly activeLang = signal<string>(this.transloco?.getActiveLang() || 'tr');
  private activeUserId: string | null = null;
  private readonly migratedPayloads = new Set<string>();

  readonly settings = signal<AiOptimizationSettings>({ ...DEFAULT_SETTINGS });
  readonly keyStatus = signal<Record<string, AiKeyStatusDto>>({});
  readonly migratedLegacyKeys = signal<boolean>(false);
  readonly isAiModalOpen = signal<boolean>(false);
  readonly isDbSynced = signal<boolean>(false);
  readonly clonedListing = signal<ClonedMarketListing | null>(null);

  private t(key: string, fallback: string, params?: Record<string, unknown>): string {
    const translated = this.transloco?.translate(key, params);
    return translated && translated !== key ? translated : fallback;
  }

  readonly activeModelName = computed(() => {
    this.activeLang();
    const s = this.settings();
    if (s.customModel && s.customModel.trim().length > 0) {
      return s.customModel.trim();
    }
    switch (s.provider) {
      case 'Gemini': return s.geminiModel || 'gemini-2.5-flash';
      case 'OpenAI': return s.openAiModel || 'gpt-4o';
      case 'Claude': return s.claudeModel || 'claude-3-7-sonnet';
      case 'DeepSeek': return s.deepSeekModel || 'DeepSeek-V4-Flash';
      case 'Evren': return s.evrenModel || 'deepseek-v4.1-flash';
      case 'Grok': return s.grokModel || 'grok-3';
      default: return this.t('core.aiSettings.offlineRuleEngine', 'Offline Kural Motoru');
    }
  });

  readonly activeProvider = computed(() => this.settings().provider);
  readonly activeBadgeTextClean = computed(() => {
    this.activeLang();
    const s = this.settings();
    const model = this.activeModelName();
    return s.provider === 'Offline'
      ? this.t('core.aiSettings.offlineRuleEngine', 'Offline Kural Motoru')
      : `${s.provider} (${model})`;
  });

  readonly activeBadgeText = computed(() => {
    this.activeLang();
    const s = this.settings();
    const model = this.activeModelName();
    const label = this.t('core.aiSettings.activeBadge', `Aktif: ${s.provider} (${model})`, { provider: s.provider, model });
    switch (s.provider) {
      case 'Gemini':
        return `🔵 ${label}`;
      case 'OpenAI':
        return `🟢 ${label}`;
      case 'Claude':
        return `🟣 ${label}`;
      case 'DeepSeek':
        return `🔴 ${label}`;
      case 'Evren':
        return `🇹🇷 ${label}`;
      case 'Grok':
        return `🟠 ${label}`;
      default:
        return this.t('core.aiSettings.activeOfflineBadge', '⚡ Aktif: Offline Kural Motoru');
    }
  });

  readonly activeBadgeClass = computed(() => {
    const s = this.settings();
    switch (s.provider) {
      case 'Gemini': return 'badge-gemini';
      case 'OpenAI': return 'badge-openai';
      case 'Claude': return 'badge-claude';
      case 'DeepSeek': return 'badge-deepseek';
      case 'Evren': return 'badge-evren';
      case 'Grok': return 'badge-grok';
      default: return 'badge-offline';
    }
  });

  constructor() {
    this.transloco?.langChanges$.subscribe(lang => this.activeLang.set(lang));

    if (this.authService) {
      effect(() => {
        const user = this.authService!.currentUser();
        const nextUserId = user?.id?.trim() || null;

        untracked(() => {
          if (!nextUserId) {
            this.activeUserId = null;
            this.settings.set({ ...DEFAULT_SETTINGS });
            this.keyStatus.set({});
            this.isDbSynced.set(false);
            return;
          }

          if (this.activeUserId === nextUserId) {
            return;
          }

          this.activeUserId = nextUserId;
          this.isDbSynced.set(false);
          this.settings.set(this.loadSettings(nextUserId));
          void this.runSequentialMigrationAndHydration(nextUserId);
        });
      });
    } else {
      this.settings.set(this.loadSettings(null));
      this.hydrateFromBackend(null);
    }
  }

  private getUserStorageKey(userId: string | null): string {
    return userId ? `${STORAGE_KEY}:${userId}` : STORAGE_KEY;
  }

  private getUserCopilotKey(userId: string | null): string {
    return userId ? `${LEGACY_COPILOT_KEY}:${userId}` : LEGACY_COPILOT_KEY;
  }

  private isSecretFieldName(key: string): boolean {
    const lower = key.toLowerCase();
    return SECRET_KEY_FIELD_SET.has(lower) || lower.endsWith('apikey');
  }

  private isRealNonEmptyKey(val: unknown): val is string {
    if (typeof val !== 'string') return false;
    const trimmed = val.trim();
    if (!trimmed) return false;
    if (trimmed.includes('...')) return false;
    if (/^\*+$/.test(trimmed)) return false;
    if (trimmed.toLowerCase() === 'tanımlanmadı') return false;
    return true;
  }

  private stripSecretsFromRecord(raw: Record<string, unknown>): Record<string, unknown> {
    const cleaned: Record<string, unknown> = {};
    for (const [key, value] of Object.entries(raw)) {
      if (!this.isSecretFieldName(key)) {
        cleaned[key] = value;
      }
    }
    return cleaned;
  }

  private collectLegacyPayload(userId: string): { payload: Record<string, unknown>; hasSecretKeys: boolean } {
    const sharedPayload: Record<string, unknown> = {};
    const userPayload: Record<string, unknown> = {};

    const mergeSettingsFromStorageKey = (storageKey: string, target: Record<string, unknown>): void => {
      try {
        const raw = localStorage.getItem(storageKey);
        if (!raw) return;
        const parsed = JSON.parse(raw) as Record<string, unknown>;
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return;

        for (const [key, value] of Object.entries(parsed)) {
          if (this.isSecretFieldName(key)) {
            if (this.isRealNonEmptyKey(value)) {
              target[key] = value.trim();
            }
          } else if (value !== undefined && value !== null && String(value).trim().length > 0) {
            target[key] = value;
          }
        }
      } catch {
        // Ignore malformed localStorage entries
      }
    };

    const mergeCopilotFromStorageKey = (copilotKey: string, target: Record<string, unknown>): void => {
      try {
        const raw = localStorage.getItem(copilotKey);
        if (!raw) return;
        const parsed = JSON.parse(raw) as Record<string, unknown>;
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return;

        if (this.isRealNonEmptyKey(parsed['apiKey']) && !target['geminiApiKey']) {
          target['geminiApiKey'] = parsed['apiKey'].trim();
        }
        if (typeof parsed['model'] === 'string' && parsed['model'].trim().length > 0 && !target['geminiModel']) {
          target['geminiModel'] = parsed['model'].trim();
        }
      } catch {
        // Ignore malformed localStorage entries
      }
    };

    // Scan shared keys first, then user-scoped keys (user-scoped always takes precedence)
    mergeSettingsFromStorageKey(STORAGE_KEY, sharedPayload);
    mergeCopilotFromStorageKey(LEGACY_COPILOT_KEY, sharedPayload);
    mergeSettingsFromStorageKey(this.getUserStorageKey(userId), userPayload);
    mergeCopilotFromStorageKey(this.getUserCopilotKey(userId), userPayload);

    const payload: Record<string, unknown> = { ...sharedPayload, ...userPayload };
    const hasSecretKeys = Object.entries(payload).some(
      ([key, value]) => this.isSecretFieldName(key) && this.isRealNonEmptyKey(value)
    );

    return { payload, hasSecretKeys };
  }

  private scrubLegacySecretsFromStorage(userId: string): void {
    try {
      localStorage.removeItem(LEGACY_COPILOT_KEY);
      localStorage.removeItem(this.getUserCopilotKey(userId));
    } catch {
      // Ignore storage errors
    }

    for (const storageKey of [STORAGE_KEY, this.getUserStorageKey(userId)]) {
      try {
        const raw = localStorage.getItem(storageKey);
        if (!raw) continue;
        const parsed = JSON.parse(raw) as Record<string, unknown>;
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
          localStorage.removeItem(storageKey);
          continue;
        }
        const stripped = this.stripSecretsFromRecord(parsed);
        if (storageKey === STORAGE_KEY) {
          // Shared un-namespaced storage should be removed after migration so accounts stay isolated
          localStorage.removeItem(storageKey);
        } else {
          localStorage.setItem(storageKey, JSON.stringify(stripped));
        }
      } catch {
        try {
          localStorage.removeItem(storageKey);
        } catch {
          // Ignore
        }
      }
    }
  }

  private async runSequentialMigrationAndHydration(expectedUserId: string): Promise<void> {
    const { payload, hasSecretKeys } = this.collectLegacyPayload(expectedUserId);
    let preserveLegacyOnEmpty = false;

    if (hasSecretKeys) {
      const legacySettingsJson = JSON.stringify(payload);
      const signature = `${expectedUserId}:${legacySettingsJson}`;

      if (!this.migratedPayloads.has(signature)) {
        const shopId = this.resolveCurrentShopId();
        try {
          const res = await firstValueFrom(
            this.http.post<MigrateUserAiKeysResultDto>(
              `${environment.apiBaseUrl}/api/settings/ai/migrate-keys`,
              {
                shopId,
                legacySettingsJson
              }
            )
          );

          if (this.activeUserId !== expectedUserId) {
            return;
          }

          // Only after HTTP 200 success: scrub legacy API keys from localStorage
          this.scrubLegacySecretsFromStorage(expectedUserId);
          this.migratedPayloads.add(signature);
          this.migratedLegacyKeys.set(true);

          if (res?.summary?.keyStatus) {
            this.keyStatus.set(res.summary.keyStatus);
          }
        } catch (err: unknown) {
          // Keep keys in localStorage for retry if migration fails
          preserveLegacyOnEmpty = true;
          appLogger.warn('Legacy AI key migration failed; preserving localStorage keys for retry:', err);
        }
      }
    }

    if (this.activeUserId !== expectedUserId) {
      return;
    }

    this.hydrateFromBackend(expectedUserId, preserveLegacyOnEmpty);
  }

  private resolveCurrentShopId(): string {
    const userShops = this.authService?.currentUser()?.assignedShopIds || [];
    try {
      const saved = (localStorage.getItem('etsy_active_shop_id') || '').trim();
      if (saved) {
        return saved;
      }
    } catch {}
    return (userShops[0] || '').trim();
  }

  private hydrateFromBackend(expectedUserId: string | null, preserveLegacyOnEmpty = false): void {
    const shopId = this.resolveCurrentShopId();
    this.http.get<{ exists: boolean; settingsJson: string }>(`${environment.apiBaseUrl}/api/settings/ai?shopId=${shopId}`).subscribe({
      next: (res) => {
        // Oturum değiştiyse eski isteğin yanıtını yok say (kullanıcılar arası sızıntıyı engelle)
        if (this.activeUserId !== expectedUserId) {
          return;
        }

        if (res && res.exists && res.settingsJson) {
          try {
            const parsed = JSON.parse(res.settingsJson);
            const merged: AiOptimizationSettings = {
              ...DEFAULT_SETTINGS,
              ...parsed
            };

            this.settings.set(merged);
            this.isDbSynced.set(true);
            if (!preserveLegacyOnEmpty) {
              this.persistToUserStorage(expectedUserId, merged);
            }
          } catch {
            // ignore
          }
        } else {
          // PostgreSQL tek doğruluk kaynağıdır: bu kullanıcının kaydı yoksa temiz varsayılan ayarlar kullanılır
          this.settings.set({ ...DEFAULT_SETTINGS });
          this.isDbSynced.set(true);
          if (!preserveLegacyOnEmpty) {
            try {
              localStorage.removeItem(this.getUserStorageKey(expectedUserId));
              localStorage.removeItem(this.getUserCopilotKey(expectedUserId));
            } catch {
              // ignore
            }
          }
        }
      },
      error: () => {
        // Backend offline or unreachable, user-scoped non-secret preferences remain active
      }
    });

    if (expectedUserId) {
      this.refreshSummary(expectedUserId);
    }
  }

  public refreshSummary(expectedUserId: string | null = this.activeUserId): void {
    const shopId = this.resolveCurrentShopId();
    this.http.get<AiSettingsSummaryDto>(`${environment.apiBaseUrl}/api/settings/ai/summary?shopId=${shopId}`).subscribe({
      next: (summary) => {
        if (this.activeUserId !== expectedUserId) {
          return;
        }
        if (summary?.keyStatus) {
          this.keyStatus.set(summary.keyStatus);
        }
      },
      error: () => {
        // Non-blocking summary fetch
      }
    });
  }

  private loadSettings(userId: string | null): AiOptimizationSettings {
    try {
      const stored = localStorage.getItem(this.getUserStorageKey(userId));
      const parsed = stored ? (JSON.parse(stored) as Record<string, unknown>) : {};
      const s = this.stripSecretsFromRecord(parsed) as Partial<AiOptimizationSettings>;

      if (s.geminiModel === 'gemini-2.5-pro' || !s.geminiModel) {
        s.geminiModel = 'gemini-2.5-flash';
      }

      const merged: AiOptimizationSettings = { ...DEFAULT_SETTINGS, ...s };
      return merged;
    } catch {
      // ignore
    }
    return { ...DEFAULT_SETTINGS };
  }

  private persistToUserStorage(userId: string | null, settings: AiOptimizationSettings): void {
    try {
      const safePreferences = this.stripSecretsFromRecord(settings as unknown as Record<string, unknown>);
      localStorage.setItem(this.getUserStorageKey(userId), JSON.stringify(safePreferences));
    } catch (e) {
      appLogger.warn('LocalStorage save error:', e);
    }
  }

  async saveSettings(
    newSettings: AiOptimizationSettings,
    clearKeys?: string[]
  ): Promise<{ success: boolean; message?: string }> {
    const currentUserId = this.authService?.currentUser()?.id?.trim() || this.activeUserId;
    const clearSet = new Set((clearKeys || []).map(k => k.toLowerCase()));
    const prev = this.settings();

    // Keep in-memory keys compatible with untouched Phase B services unless explicitly cleared or replaced
    const mergedInMemory: AiOptimizationSettings = { ...newSettings };
    for (const field of AI_SECRET_KEY_FIELDS) {
      if (field in mergedInMemory) {
        const keyName = field as keyof AiOptimizationSettings;
        if (clearSet.has(field.toLowerCase())) {
          (mergedInMemory as unknown as Record<string, unknown>)[keyName] = '';
        } else {
          const incomingVal = (newSettings as unknown as Record<string, unknown>)[keyName];
          if (!this.isRealNonEmptyKey(incomingVal)) {
            (mergedInMemory as unknown as Record<string, unknown>)[keyName] =
              (prev as unknown as Record<string, unknown>)[keyName] ?? '';
          }
        }
      }
    }

    this.settings.set(mergedInMemory);
    this.persistToUserStorage(currentUserId, mergedInMemory);

    const backendPayload: Record<string, unknown> = { ...newSettings };
    if (clearKeys && clearKeys.length > 0) {
      backendPayload['clearKeys'] = clearKeys;
    }

    // Persist to central VDS backend database (PostgreSQL user_ai_settings)
    const shopId = this.resolveCurrentShopId();
    try {
      const res = await firstValueFrom(
        this.http.post<{ success: boolean; message?: string }>(
          `${environment.apiBaseUrl}/api/settings/ai`,
          {
            shopId,
            settingsJson: JSON.stringify(backendPayload)
          }
        )
      );
      this.isDbSynced.set(true);

      if (currentUserId) {
        try {
          const summary = await firstValueFrom(
            this.http.get<AiSettingsSummaryDto>(`${environment.apiBaseUrl}/api/settings/ai/summary?shopId=${shopId}`)
          );
          if (summary?.keyStatus) {
            this.keyStatus.set(summary.keyStatus);
          }
        } catch {
          // Summary refresh is best-effort
        }
      }

      return {
        success: true,
        message: res?.message || this.t('core.aiSettings.saveSuccess', 'AI ayarları ve API anahtarları veritabanına başarıyla kaydedildi!')
      };
    } catch (err: unknown) {
      appLogger.error('VDS saveSettings failed:', err);
      this.isDbSynced.set(false);
      return {
        success: false,
        message: extractHttpErrorText(err) || this.t('core.aiSettings.saveError', 'Merkezi veritabanına kayıt başarısız oldu.')
      };
    }
  }

  openAiSettingsModal(): void {
    this.isAiModalOpen.set(true);
  }

  closeAiSettingsModal(): void {
    this.isAiModalOpen.set(false);
  }

  setClonedListing(listing: ClonedMarketListing | null): void {
    this.clonedListing.set(listing);
  }

  getActiveApiKey(providerOverride?: string): string {
    const s = this.settings();
    const provider = providerOverride ?? s.provider;
    switch (provider) {
      case 'Gemini':
        return (s.geminiApiKey || '').trim();
      case 'DeepSeek':
        return (s.deepSeekApiKey || '').trim();
      case 'Evren':
        return (s.evrenApiKey || '').trim();
      case 'OpenAI':
        return (s.openAiApiKey || '').trim();
      case 'Claude':
        return (s.claudeApiKey || '').trim();
      case 'Grok':
        return (s.grokApiKey || '').trim();
      default:
        return '';
    }
  }

  async testApiConnection(
    provider: string,
    key: string,
    model: string
  ): Promise<{ success: boolean; latencyMs: number; message: string }> {
    const start = performance.now();

    if (provider === 'Offline') {
      return {
        success: true,
        latencyMs: 12,
        message: this.t('core.aiSettings.offlineTestSuccess', 'Çevrimdışı Kural Motoru hazır ve yerel çalışıyor. (0ms API maliyeti)')
      };
    }

    const shopId = this.resolveCurrentShopId();
    const trimmedKey = (key || '').trim();
    const trimmedModel = (model || '').trim();

    try {
      const res = await firstValueFrom(
        this.http.post<AiProviderTestResponseDto>(
          `${environment.apiBaseUrl}/api/ai/test-connection`,
          {
            provider,
            apiKey: trimmedKey || null,
            model: trimmedModel || null,
            shopId
          }
        )
      );

      return {
        success: !!res?.success,
        latencyMs: res?.latencyMs ?? Math.round(performance.now() - start),
        message: res?.message || this.t(
          'core.aiSettings.genericTestSuccess',
          `Başarılı! ${provider} (${trimmedModel}) modeline ping atıldı.`,
          { provider, model: trimmedModel, latency: Math.round(performance.now() - start) }
        )
      };
    } catch (err: unknown) {
      const detail = extractHttpErrorText(err) || this.t('core.aiSettings.connectionError', 'Bağlantı Hatası', { message: '' });
      return {
        success: false,
        latencyMs: Math.round(performance.now() - start),
        message: this.t('core.aiSettings.testGatewayError', `AI Gateway bağlantı testi başarısız: ${detail}`, { message: detail })
      };
    }
  }
}
