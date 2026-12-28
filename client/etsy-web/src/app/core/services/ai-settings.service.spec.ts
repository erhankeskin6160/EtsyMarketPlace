import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AiSettingsService } from './ai-settings.service';
import { AuthService } from './auth.service';
import { User } from '../models/auth.models';

describe('AiSettingsService', () => {
  let service: AiSettingsService;
  let authService: AuthService;
  let httpTesting: HttpTestingController;
  const STORAGE_KEY = 'etsy_ai_optimization_settings';
  const LEGACY_COPILOT_KEY = 'etsy_gemini_config';

  const userA: User = {
    id: 'user-a-id',
    username: 'alice',
    email: 'alice@example.com',
    role: 'StoreOwner',
    assignedShopIds: ['53236321'],
    monthlyAiTokenQuota: 500000,
    usedAiTokens: 0,
    isActive: true,
    createdAt: new Date().toISOString()
  };

  const userB: User = {
    id: 'user-b-id',
    username: 'bob',
    email: 'bob@example.com',
    role: 'StoreOwner',
    assignedShopIds: ['53236321'],
    monthlyAiTokenQuota: 500000,
    usedAiTokens: 0,
    isActive: true,
    createdAt: new Date().toISOString()
  };

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        AiSettingsService,
        AuthService,
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    });
    authService = TestBed.inject(AuthService);
    service = TestBed.inject(AiSettingsService);
    httpTesting = TestBed.inject(HttpTestingController);
    TestBed.flushEffects();
  });

  afterEach(() => {
    localStorage.clear();
    httpTesting.verify();
  });

  it('should map active API key cleanly per provider without cross-provider leakage', () => {
    service.settings.set({
      ...service.settings(),
      provider: 'DeepSeek',
      geminiApiKey: 'gm-secret-should-not-leak',
      deepSeekApiKey: '',
      openAiApiKey: 'sk-openai-123',
      claudeApiKey: 'sk-ant-123',
      grokApiKey: 'xai-grok-123'
    });

    // Empty DeepSeek key must NOT fall back to geminiApiKey
    expect(service.getActiveApiKey()).toBe('');

    service.settings.update(s => ({ ...s, deepSeekApiKey: 'sk-deepseek-789' }));
    expect(service.getActiveApiKey()).toBe('sk-deepseek-789');

    service.settings.update(s => ({ ...s, provider: 'OpenAI' }));
    expect(service.getActiveApiKey()).toBe('sk-openai-123');

    service.settings.update(s => ({ ...s, provider: 'Gemini' }));
    expect(service.getActiveApiKey()).toBe('gm-secret-should-not-leak');

    service.settings.update(s => ({ ...s, provider: 'Claude' }));
    expect(service.getActiveApiKey()).toBe('sk-ant-123');

    service.settings.update(s => ({ ...s, provider: 'Grok' }));
    expect(service.getActiveApiKey()).toBe('xai-grok-123');

    service.settings.update(s => ({ ...s, provider: 'Offline' }));
    expect(service.getActiveApiKey()).toBe('');
  });

  it('should respect providerOverride argument when supplied', () => {
    service.settings.set({
      ...service.settings(),
      provider: 'Gemini',
      geminiApiKey: 'gm-primary',
      deepSeekApiKey: '  sk-ds-override  ',
      openAiApiKey: 'sk-oa-override'
    });

    expect(service.getActiveApiKey('DeepSeek')).toBe('sk-ds-override');
    expect(service.getActiveApiKey('OpenAI')).toBe('sk-oa-override');
    expect(service.getActiveApiKey('Offline')).toBe('');
    expect(service.getActiveApiKey()).toBe('gm-primary');
  });

  it('should isolate AI state per user, hydrate in-memory & summary, and NEVER persist API keys to localStorage', async () => {
    // 1. User A logs in -> backend returns User A's settings and summary
    authService.setSession('jwt-token-a', userA);
    TestBed.flushEffects();
    await Promise.resolve();

    const reqA = httpTesting.expectOne(r => r.url.endsWith('/api/settings/ai') || r.url.includes('/api/settings/ai?'));
    reqA.flush({
      exists: true,
      settingsJson: JSON.stringify({
        provider: 'DeepSeek',
        geminiApiKey: 'AIza-alice-key',
        deepSeekApiKey: 'sk-alice-deepseek',
        photoRoomApiKey: 'pr-alice-key'
      })
    });

    const summaryReqA = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReqA.flush({
      exists: true,
      provider: 'DeepSeek',
      keyStatus: {
        gemini: { hasKey: true, maskedKey: 'AIza...key' },
        deepSeek: { hasKey: true, maskedKey: 'sk-a...seek' }
      }
    });

    expect(service.getActiveApiKey('DeepSeek')).toBe('sk-alice-deepseek');
    expect(service.getActiveApiKey('Gemini')).toBe('AIza-alice-key');
    expect(service.keyStatus()['deepSeek']).toEqual({ hasKey: true, maskedKey: 'sk-a...seek' });

    // Non-secret preferences may be stored in user-scoped localStorage, but ZERO API keys!
    const storedA = localStorage.getItem(`${STORAGE_KEY}:${userA.id}`);
    expect(storedA).not.toBeNull();
    expect(storedA).toContain('"provider":"DeepSeek"');
    expect(storedA).not.toContain('sk-alice-deepseek');
    expect(storedA).not.toContain('AIza-alice-key');
    expect(storedA).not.toContain('pr-alice-key');
    expect(storedA).not.toContain('ApiKey');
    expect(localStorage.getItem(`${LEGACY_COPILOT_KEY}:${userA.id}`)).toBeNull();

    // 2. User A logs out -> settings immediately reset to empty defaults
    authService.logout(false);
    TestBed.flushEffects();

    expect(service.getActiveApiKey('DeepSeek')).toBe('');
    expect(service.getActiveApiKey('Gemini')).toBe('');
    expect(service.keyStatus()).toEqual({});

    // 3. User B logs in -> backend returns exists: false -> MUST NOT inherit User A's keys
    authService.setSession('jwt-token-b', userB);
    TestBed.flushEffects();
    await Promise.resolve();

    const reqB = httpTesting.expectOne(r => r.url.endsWith('/api/settings/ai') || r.url.includes('/api/settings/ai?'));
    reqB.flush({ exists: false, settingsJson: '{}' });

    const summaryReqB = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReqB.flush({ exists: false, provider: 'Gemini', keyStatus: {} });

    expect(service.getActiveApiKey('DeepSeek')).toBe('');
    expect(service.getActiveApiKey('Gemini')).toBe('');
    expect(localStorage.getItem(`${STORAGE_KEY}:${userB.id}`)).toBeNull();
  });

  it('should sequentially migrate legacy localStorage API keys BEFORE hydrating and scrub them only after HTTP 200', async () => {
    localStorage.setItem(STORAGE_KEY, JSON.stringify({
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-legacy-shared-ds',
      geminiModel: 'gemini-2.5-flash'
    }));
    localStorage.setItem(`${STORAGE_KEY}:${userA.id}`, JSON.stringify({
      openAiApiKey: 'sk-legacy-user-openai'
    }));
    localStorage.setItem(LEGACY_COPILOT_KEY, JSON.stringify({
      apiKey: 'AIza-legacy-copilot',
      model: 'gemini-2.5-flash'
    }));
    localStorage.setItem(`${LEGACY_COPILOT_KEY}:${userA.id}`, JSON.stringify({
      apiKey: 'AIza-user-copilot',
      model: 'gemini-2.5-flash'
    }));

    authService.setSession('jwt-token-a', userA);
    TestBed.flushEffects();

    // Migration MUST run BEFORE GET /api/settings/ai
    httpTesting.expectNone(r => r.url.includes('/api/settings/ai?') || r.url.endsWith('/api/settings/ai'));

    const migrateReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/migrate-keys'));
    expect(migrateReq.request.method).toBe('POST');
    const body = migrateReq.request.body as { shopId: string; legacySettingsJson: string };
    const parsedLegacy = JSON.parse(body.legacySettingsJson);
    expect(parsedLegacy.deepSeekApiKey).toBe('sk-legacy-shared-ds');
    expect(parsedLegacy.openAiApiKey).toBe('sk-legacy-user-openai');
    expect(parsedLegacy.geminiApiKey).toBe('AIza-user-copilot');

    migrateReq.flush({
      migrated: true,
      migratedProviders: ['DeepSeek', 'OpenAI', 'Gemini'],
      summary: {
        exists: true,
        provider: 'DeepSeek',
        keyStatus: {
          deepSeek: { hasKey: true, maskedKey: 'sk-l...d-ds' },
          openAi: { hasKey: true, maskedKey: 'sk-l...enai' },
          gemini: { hasKey: true, maskedKey: 'AIza...ilot' }
        }
      }
    });

    await Promise.resolve();
    await Promise.resolve();

    // Legacy keys must be scrubbed from localStorage immediately after HTTP 200
    expect(service.migratedLegacyKeys()).toBeTrue();
    expect(localStorage.getItem(LEGACY_COPILOT_KEY)).toBeNull();
    expect(localStorage.getItem(`${LEGACY_COPILOT_KEY}:${userA.id}`)).toBeNull();
    expect(localStorage.getItem(STORAGE_KEY)).toBeNull();
    const userStorageAfter = localStorage.getItem(`${STORAGE_KEY}:${userA.id}`) || '';
    expect(userStorageAfter).not.toContain('sk-legacy-user-openai');
    expect(userStorageAfter).not.toContain('ApiKey');

    // Now hydrateFromBackend runs
    const getReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai?'));
    getReq.flush({
      exists: true,
      settingsJson: JSON.stringify({
        provider: 'DeepSeek',
        deepSeekApiKey: 'sk-legacy-shared-ds',
        openAiApiKey: 'sk-legacy-user-openai',
        geminiApiKey: 'AIza-legacy-copilot'
      })
    });

    const summaryReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReq.flush({
      exists: true,
      provider: 'DeepSeek',
      keyStatus: {
        deepSeek: { hasKey: true, maskedKey: 'sk-l...d-ds' }
      }
    });

    expect(service.getActiveApiKey('DeepSeek')).toBe('sk-legacy-shared-ds');
    expect(localStorage.getItem(`${STORAGE_KEY}:${userA.id}`)).not.toContain('sk-legacy-shared-ds');
  });

  it('should preserve legacy localStorage keys for retry if migration fails', async () => {
    localStorage.setItem(LEGACY_COPILOT_KEY, JSON.stringify({
      apiKey: 'AIza-retry-key',
      model: 'gemini-2.5-flash'
    }));

    authService.setSession('jwt-token-a', userA);
    TestBed.flushEffects();

    const migrateReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/migrate-keys'));
    migrateReq.flush({ message: 'Temporary error' }, { status: 500, statusText: 'Server Error' });

    await Promise.resolve();
    await Promise.resolve();

    expect(service.migratedLegacyKeys()).toBeFalse();
    expect(localStorage.getItem(LEGACY_COPILOT_KEY)).toContain('AIza-retry-key');

    const getReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai?'));
    getReq.flush({ exists: false, settingsJson: '{}' });
    const summaryReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReq.flush({ exists: false, provider: 'Gemini', keyStatus: {} });

    // Even when server reports exists: false, legacy key is kept for retry
    expect(localStorage.getItem(LEGACY_COPILOT_KEY)).toContain('AIza-retry-key');
  });

  it('should preserve un-migrated secret keys in user-scoped storage when migrate-keys fails and GET /api/settings/ai returns exists: true', async () => {
    localStorage.setItem(`${STORAGE_KEY}:${userA.id}`, JSON.stringify({
      provider: 'OpenAI',
      openAiApiKey: 'sk-unmigrated-retry-secret'
    }));

    authService.setSession('jwt-token-a', userA);
    TestBed.flushEffects();

    const migrateReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/migrate-keys'));
    migrateReq.flush({ message: 'Temporary error' }, { status: 500, statusText: 'Server Error' });

    await Promise.resolve();
    await Promise.resolve();

    expect(service.migratedLegacyKeys()).toBeFalse();

    const getReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai?'));
    getReq.flush({
      exists: true,
      settingsJson: JSON.stringify({ provider: 'Gemini' })
    });

    const summaryReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReq.flush({ exists: true, provider: 'Gemini', keyStatus: {} });

    const storedAfter = localStorage.getItem(`${STORAGE_KEY}:${userA.id}`) || '';
    expect(storedAfter).toContain('sk-unmigrated-retry-secret');
  });

  it('should exclude API keys from localStorage on saveSettings and forward clearKeys', async () => {
    authService.setSession('jwt-token-a', userA);
    TestBed.flushEffects();
    await Promise.resolve();

    httpTesting.expectOne(r => r.url.includes('/api/settings/ai?')).flush({ exists: false, settingsJson: '{}' });
    httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary')).flush({ exists: false, provider: 'Gemini', keyStatus: {} });

    const savePromise = service.saveSettings(
      {
        ...service.settings(),
        provider: 'OpenAI',
        openAiApiKey: 'sk-brand-new-secret',
        geminiApiKey: ''
      },
      ['geminiApiKey']
    );

    const saveReq = httpTesting.expectOne(r => r.method === 'POST' && r.url.endsWith('/api/settings/ai'));
    const sentPayload = JSON.parse(saveReq.request.body.settingsJson);
    expect(sentPayload.openAiApiKey).toBe('sk-brand-new-secret');
    expect(sentPayload.clearKeys).toEqual(['geminiApiKey']);
    saveReq.flush({ success: true, message: 'Saved' });

    await Promise.resolve();
    const summaryReq = httpTesting.expectOne(r => r.url.includes('/api/settings/ai/summary'));
    summaryReq.flush({
      exists: true,
      provider: 'OpenAI',
      keyStatus: {
        openAi: { hasKey: true, maskedKey: 'sk-b...cret' },
        gemini: { hasKey: false, maskedKey: '' }
      }
    });

    const result = await savePromise;
    expect(result.success).toBeTrue();
    expect(service.keyStatus()['openAi']).toEqual({ hasKey: true, maskedKey: 'sk-b...cret' });

    const stored = localStorage.getItem(`${STORAGE_KEY}:${userA.id}`) || '';
    expect(stored).toContain('"provider":"OpenAI"');
    expect(stored).not.toContain('sk-brand-new-secret');
    expect(localStorage.getItem(`${LEGACY_COPILOT_KEY}:${userA.id}`)).toBeNull();
  });

  it('should route testApiConnection through POST /api/ai/test-connection', async () => {
    const testPromise = service.testApiConnection('DeepSeek', 'sk-test-12345678', 'deepseek-chat');

    const req = httpTesting.expectOne(r => r.method === 'POST' && r.url.endsWith('/api/ai/test-connection'));
    expect(req.request.body).toEqual(jasmine.objectContaining({
      provider: 'DeepSeek',
      apiKey: 'sk-test-12345678',
      model: 'deepseek-chat'
    }));

    req.flush({
      success: true,
      latencyMs: 42,
      message: 'Verified on server',
      provider: 'DeepSeek',
      resolvedModel: 'deepseek-chat',
      availableModels: ['deepseek-chat']
    });

    const res = await testPromise;
    expect(res.success).toBeTrue();
    expect(res.latencyMs).toBe(42);
    expect(res.message).toBe('Verified on server');
  });
});
