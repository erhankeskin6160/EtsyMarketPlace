import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { LanguageService } from '../i18n/language.service';
import { LocaleFormatService } from '../i18n/locale-format.service';
import { AiOptimizationSettings, AiSettingsService } from './ai-settings.service';
import { AuthService } from './auth.service';
import { CopilotToolRegistryService } from './copilot-tool-registry.service';
import { EtsyApiService } from './etsy-api.service';
import { StoreAiAssistantService } from './store-ai-assistant.service';

describe('StoreAiAssistantService (VDS AI Gateway SSE)', () => {
  let service: StoreAiAssistantService;
  let originalFetch: typeof window.fetch;
  let fetchSpy: jasmine.Spy;

  let settingsSignal = signal<AiOptimizationSettings>(createSettings('Gemini'));
  let authStub: { getStoredToken: jasmine.Spy; logout: jasmine.Spy };
  let toolRegistryStub: {
    getGeminiFunctionDeclarations: jasmine.Spy;
    executeTool: jasmine.Spy;
  };
  let langSignal = signal<'tr' | 'en'>('tr');

  function createSettings(
    provider: AiOptimizationSettings['provider'],
    strictNeverOffline = true
  ): AiOptimizationSettings {
    return {
      provider,
      geminiApiKey: '',
      geminiModel: 'gemini-2.5-flash',
      geminiImageModel: 'gemini-2.5-flash-image',
      openAiApiKey: '',
      openAiModel: 'gpt-4o',
      openAiImageModel: 'gpt-image-2.5-flare',
      claudeApiKey: '',
      claudeModel: 'claude-3-7-sonnet-20250219',
      deepSeekApiKey: '',
      deepSeekModel: 'deepseek-reasoner',
      evrenApiKey: '',
      evrenModel: 'deepseek-v4.1-flash',
      grokApiKey: '',
      grokModel: 'grok-3',
      photoRoomApiKey: '',
      bflApiKey: '',
      ideogramApiKey: '',
      allowSilentOfflineFallback: false,
      strictNeverOffline,
      customModel: ''
    };
  }

  function encodeSseFrame(eventType: string, payload: Record<string, unknown>): Uint8Array {
    return new TextEncoder().encode(`event: ${eventType}\ndata: ${JSON.stringify(payload)}\n\n`);
  }

  function createSseResponse(frames: Array<{ event: string; data: Record<string, unknown> }>, status = 200): Response {
    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        for (const frame of frames) {
          controller.enqueue(encodeSseFrame(frame.event, frame.data));
        }
        controller.close();
      }
    });

    return new Response(stream, {
      status,
      headers: { 'Content-Type': 'text/event-stream; charset=utf-8' }
    });
  }

  function createJsonErrorResponse(status: number, body: Record<string, unknown>): Response {
    return new Response(JSON.stringify(body), {
      status,
      statusText: status === 401 ? 'Unauthorized' : status === 429 ? 'Too Many Requests' : 'Bad Gateway',
      headers: { 'Content-Type': 'application/json' }
    });
  }

  beforeEach(() => {
    originalFetch = window.fetch;
    fetchSpy = jasmine.createSpy('fetch');
    window.fetch = fetchSpy as unknown as typeof window.fetch;

    settingsSignal = signal<AiOptimizationSettings>(createSettings('Gemini'));
    langSignal = signal<'tr' | 'en'>('tr');

    authStub = {
      getStoredToken: jasmine.createSpy('getStoredToken').and.returnValue('jwt-test-token-123'),
      logout: jasmine.createSpy('logout')
    };

    toolRegistryStub = {
      getGeminiFunctionDeclarations: jasmine.createSpy('getGeminiFunctionDeclarations').and.returnValue([
        {
          name: 'get_store_financial_summary',
          description: 'Fetch store financial summary',
          parameters: { type: 'object', properties: {} }
        }
      ]),
      executeTool: jasmine.createSpy('executeTool').and.returnValue(
        of({
          toolName: 'get_store_financial_summary',
          success: true,
          data: { grossSales: 1250, netProfit: 480 }
        })
      )
    };

    const etsyApiStub = {
      exchangeRate: () => 40.0,
      activeShopId: () => '53236321',
      getFinancialPerformance: () =>
        of({
          startDate: '2026-12-01',
          endDate: '2026-12-27',
          currency: 'USD',
          grossSales: 1000,
          platformFees: 100,
          internalAdsCost: 50,
          externalAdsCost: 0,
          productCosts: 200,
          shippingCosts: 150,
          refunds: 0,
          netProfit: 500,
          netProfitMargin: 50,
          grossSalesTRY: 40000,
          netProfitTRY: 20000,
          receiptCount: 20,
          bankPayoutsUSD: 450,
          bankPayoutsTRY: 18000
        }),
      getOrderFinancialsByDateRange: () => of({ orders: [] }),
      getShopActiveListings: () => of([]),
      searchMarket: () => of(null),
      getCarrierQuotes: () => of(null)
    };

    const languageStub = {
      activeLang: langSignal,
      locale: () => (langSignal() === 'tr' ? 'tr-TR' : 'en-US'),
      getAiResponseLanguageInstruction: () => 'Respond in Turkish.'
    };

    const localeFormatStub = {
      formatTime: () => '12:00'
    };

    const aiSettingsStub = {
      settings: settingsSignal,
      activeProvider: () => settingsSignal().provider,
      activeModelName: () => {
        const s = settingsSignal();
        switch (s.provider) {
          case 'OpenAI': return s.openAiModel;
          case 'Claude': return s.claudeModel;
          case 'DeepSeek': return s.deepSeekModel;
          case 'Grok': return s.grokModel;
          case 'Evren': return s.evrenModel;
          default: return s.geminiModel;
        }
      }
    };

    TestBed.configureTestingModule({
      providers: [
        StoreAiAssistantService,
        { provide: AiSettingsService, useValue: aiSettingsStub },
        { provide: AuthService, useValue: authStub },
        { provide: EtsyApiService, useValue: etsyApiStub },
        { provide: CopilotToolRegistryService, useValue: toolRegistryStub },
        { provide: LanguageService, useValue: languageStub },
        { provide: LocaleFormatService, useValue: localeFormatStub }
      ]
    });

    service = TestBed.inject(StoreAiAssistantService);
  });

  afterEach(() => {
    window.fetch = originalFetch;
  });

  it('routes all providers exclusively to VDS /api/ai/chat/stream with auth, language, and SSE headers', async () => {
    const providers: AiOptimizationSettings['provider'][] = [
      'Gemini',
      'OpenAI',
      'Claude',
      'Grok',
      'DeepSeek',
      'Evren'
    ];
    const forbiddenDirectHosts = [
      'generativelanguage.googleapis.com',
      'api.openai.com',
      'api.anthropic.com',
      'api.x.ai',
      'api.deepseek.com'
    ];

    langSignal.set('en');

    for (const provider of providers) {
      settingsSignal.set(createSettings(provider));
      fetchSpy.calls.reset();
      fetchSpy.and.resolveTo(
        createSseResponse([
          { event: 'meta', data: { provider, model: 'resolved-model' } },
          { event: 'delta', data: { delta: `Reply from ${provider}` } },
          { event: 'done', data: { provider, model: 'resolved-model' } }
        ])
      );

      const res = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));

      expect(res.replyHtml).toContain(`Reply from ${provider}`);
      expect(fetchSpy).toHaveBeenCalledTimes(1);

      const [calledUrl, init] = fetchSpy.calls.mostRecent().args as [string, RequestInit];
      expect(calledUrl).toBe(`${environment.apiBaseUrl}/api/ai/chat/stream`);
      for (const forbidden of forbiddenDirectHosts) {
        expect(calledUrl).not.toContain(forbidden);
      }

      const headers = init.headers as Record<string, string>;
      expect(headers['Authorization']).toBe('Bearer jwt-test-token-123');
      expect(headers['X-App-Language']).toBe('en');
      expect(headers['Accept']).toBe('text/event-stream');
      expect(init.method).toBe('POST');

      const parsedBody = JSON.parse(init.body as string) as { provider: string };
      expect(parsedBody.provider).toBe(provider);
    }
  });

  it('parses meta, fallback, session-scoped delta, and done SSE frames without bleeding across sessions', async () => {
    let releaseDoneChunk!: () => void;
    const doneGate = new Promise<void>(resolve => {
      releaseDoneChunk = resolve;
    });

    const stream = new ReadableStream<Uint8Array>({
      async start(controller) {
        controller.enqueue(encodeSseFrame('meta', { provider: 'Gemini', model: 'gemini-2.5-flash' }));
        controller.enqueue(
          encodeSseFrame('fallback', {
            fromProvider: 'Gemini',
            fromModel: 'gemini-2.5-flash',
            provider: 'DeepSeek',
            model: 'deepseek-reasoner',
            reason: 'HTTP 429'
          })
        );
        controller.enqueue(encodeSseFrame('delta', { delta: '**Net Kâr** artıyor' }));

        await doneGate;

        controller.enqueue(
          encodeSseFrame('done', {
            provider: 'DeepSeek',
            model: 'deepseek-reasoner',
            telemetry: { promptTemplateVersion: 'copilot-v1.0', latencyMs: 120, costUsd: 0.002 }
          })
        );
        controller.close();
      }
    });

    fetchSpy.and.resolveTo(
      new Response(stream, {
        status: 200,
        headers: { 'Content-Type': 'text/event-stream' }
      })
    );

    const resultPromise = firstValueFrom(
      service.generateResponse('Bu ay mağaza net kârım nasıl?', undefined, [], 'session-alpha')
    );

    // Wait until delta chunk has been processed while stream is still open
    await new Promise<void>(resolve => {
      const check = () => {
        if (service.streamingReplyHtmlBySession()['session-alpha']) {
          resolve();
        } else {
          setTimeout(check, 5);
        }
      };
      check();
    });

    // Fallback updated liveToolStatus
    expect(service.liveToolStatus()).toContain('Gemini');
    expect(service.liveToolStatus()).toContain('DeepSeek');

    // Delta updated ONLY session-alpha and did NOT bleed into session-beta
    const activeStreams = service.streamingReplyHtmlBySession();
    expect(activeStreams['session-alpha']).toContain('<strong>Net Kâr</strong>');
    expect(activeStreams['session-beta']).toBeUndefined();

    // Release done frame and verify cleanup + final formatted HTML
    releaseDoneChunk();
    const finalResult = await resultPromise;

    expect(service.streamingReplyHtmlBySession()['session-alpha']).toBeUndefined();
    expect(service.liveToolStatus()).toBe('');
    expect(finalResult.replyHtml).toContain('<strong>Net Kâr</strong> artıyor');
  });

  it('executes CopilotToolRegistryService on tool_call SSE frame and streams Turn 2 synthesis via /api/ai/chat/stream', async () => {
    fetchSpy.and.returnValues(
      Promise.resolve(
        createSseResponse([
          { event: 'meta', data: { provider: 'Gemini', model: 'gemini-2.5-flash' } },
          {
            event: 'tool_call',
            data: {
              toolCall: {
                id: 'call_1',
                name: 'get_store_financial_summary',
                arguments: { period: 'this_month' }
              }
            }
          },
          { event: 'done', data: { provider: 'Gemini', model: 'gemini-2.5-flash' } }
        ])
      ),
      Promise.resolve(
        createSseResponse([
          { event: 'meta', data: { provider: 'Gemini', model: 'gemini-2.5-flash' } },
          { event: 'delta', data: { delta: 'Canlı ciro $1,250 ve net kâr $480 olarak hesaplandı.' } },
          { event: 'done', data: { provider: 'Gemini', model: 'gemini-2.5-flash' } }
        ])
      )
    );

    const res = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?', undefined, [], 'sess-tool'));

    expect(toolRegistryStub.executeTool).toHaveBeenCalledTimes(1);
    expect(toolRegistryStub.executeTool).toHaveBeenCalledWith(
      'get_store_financial_summary',
      { period: 'this_month' },
      undefined
    );

    expect(fetchSpy).toHaveBeenCalledTimes(2);
    expect(fetchSpy.calls.argsFor(0)[0]).toBe(`${environment.apiBaseUrl}/api/ai/chat/stream`);
    expect(fetchSpy.calls.argsFor(1)[0]).toBe(`${environment.apiBaseUrl}/api/ai/chat/stream`);

    const turn2Body = JSON.parse((fetchSpy.calls.argsFor(1)[1] as RequestInit).body as string) as {
      promptTemplateVersion: string;
      messages: Array<{ content: string }>;
    };
    expect(turn2Body.promptTemplateVersion).toBe('copilot-tool-turn2-v1.0');
    expect(turn2Body.messages[turn2Body.messages.length - 1].content).toContain('get_store_financial_summary');

    expect(res.replyHtml).toContain('get_store_financial_summary');
    expect(res.replyHtml).toContain('Canlı ciro $1,250 ve net kâr $480 olarak hesaplandı.');
  });

  it('calls authService.logout(false) and surfaces session-expired message on HTTP 401', async () => {
    fetchSpy.and.resolveTo(createJsonErrorResponse(401, { message: 'Unauthorized' }));

    const res = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));

    expect(authStub.logout).toHaveBeenCalledTimes(1);
    expect(authStub.logout).toHaveBeenCalledWith(false);
    expect(res.replyHtml).toContain('Oturumunuzun süresi doldu');
  });

  it('surfaces HTTP 429 budget-exceeded error without offline fallback even if strictNeverOffline is false', async () => {
    settingsSignal.set(createSettings('Gemini', false));
    fetchSpy.and.resolveTo(
      createJsonErrorResponse(429, {
        isBudgetExceeded: true,
        errorMessage: 'Aylık AI bütçe limiti ($50) aşıldı.'
      })
    );

    const res = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));

    expect(res.replyHtml).toContain('Aylık AI Bütçe Limiti Aşıldı');
    expect(res.replyHtml).toContain('Aylık AI bütçe limiti ($50) aşıldı.');
    expect(res.replyHtml).not.toContain('Offline Kural Motoru');
  });

  it('respects strictNeverOffline on HTTP 502 and SSE error events', async () => {
    // 1. strictNeverOffline = true on HTTP 502 -> no offline fallback generated
    settingsSignal.set(createSettings('Gemini', true));
    fetchSpy.and.resolveTo(createJsonErrorResponse(502, { errorMessage: 'Upstream provider error' }));

    const strict502 = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));
    expect(strict502.replyHtml).toContain('HTTP 502');
    expect(strict502.replyHtml).toContain('Canlı AI Zorunlu modu aktif olduğu için çevrimdışı yedek yanıt üretilmedi');

    // 2. strictNeverOffline = true on SSE error event -> no offline fallback generated
    fetchSpy.and.resolveTo(
      createSseResponse([
        { event: 'error', data: { statusCode: 503, errorMessage: 'Model overloaded' } }
      ])
    );

    const strictSseErr = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));
    expect(strictSseErr.replyHtml).toContain('HTTP 503');
    expect(strictSseErr.replyHtml).toContain('Model overloaded');
    expect(strictSseErr.replyHtml).toContain('Canlı AI Zorunlu modu aktif olduğu için çevrimdışı yedek yanıt üretilmedi');

    // 3. strictNeverOffline = false on HTTP 502 -> falls back to local data reply after error banner
    settingsSignal.set(createSettings('Gemini', false));
    fetchSpy.and.resolveTo(createJsonErrorResponse(502, { errorMessage: 'Gateway down' }));

    const permissive502 = await firstValueFrom(service.generateResponse('Bu ay mağaza net kârım nasıl?'));
    expect(permissive502.replyHtml).toContain('HTTP 502');
    expect(permissive502.replyHtml).not.toContain('çevrimdışı yedek yanıt üretilmedi');
    expect(permissive502.replyHtml.length).toBeGreaterThan(220);
  });

  it('parses delta and done SSE frames cleanly when CRLF delimiter is split across chunks (\\r\\n\\r | \\n)', async () => {
    const encoder = new TextEncoder();
    const chunk1 = encoder.encode('event: delta\r\ndata: {"delta":"Split CRLF works"}\r\n\r');
    const chunk2 = encoder.encode('\nevent: done\r\ndata: {"provider":"Gemini","model":"gemini-2.5-flash"}\r\n\r\n');

    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.enqueue(chunk1);
        controller.enqueue(chunk2);
        controller.close();
      }
    });

    fetchSpy.and.resolveTo(
      new Response(stream, {
        status: 200,
        headers: { 'Content-Type': 'text/event-stream; charset=utf-8' }
      })
    );

    const res = await firstValueFrom(
      service.generateResponse('Bu ay mağaza net kârım nasıl?', undefined, [], 'sess-split-crlf')
    );

    expect(res.replyHtml).toContain('Split CRLF works');
    expect(service.streamingReplyHtmlBySession()['sess-split-crlf']).toBeUndefined();
    expect(service.liveToolStatus()).toBe('');
  });

  it('cleans up streamingReplyHtmlBySession and liveToolStatus when unsubscribed mid-stream', async () => {
    let streamController!: ReadableStreamDefaultController<Uint8Array>;
    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        streamController = controller;
        controller.enqueue(
          encodeSseFrame('fallback', {
            fromProvider: 'Gemini',
            fromModel: 'gemini-2.5-flash',
            provider: 'DeepSeek',
            model: 'deepseek-reasoner'
          })
        );
        controller.enqueue(encodeSseFrame('delta', { delta: 'Partial reply' }));
      }
    });

    fetchSpy.and.resolveTo(
      new Response(stream, {
        status: 200,
        headers: { 'Content-Type': 'text/event-stream; charset=utf-8' }
      })
    );

    const sub = service
      .generateResponse('Bu ay mağaza net kârım nasıl?', undefined, [], 'sess-abort')
      .subscribe();

    await new Promise<void>(resolve => {
      const check = () => {
        if (service.streamingReplyHtmlBySession()['sess-abort']) {
          resolve();
        } else {
          setTimeout(check, 5);
        }
      };
      check();
    });

    expect(service.streamingReplyHtmlBySession()['sess-abort']).toContain('Partial reply');
    expect(service.liveToolStatus()).toContain('DeepSeek');

    sub.unsubscribe();
    streamController.close();

    expect(service.streamingReplyHtmlBySession()['sess-abort']).toBeUndefined();
    expect(service.liveToolStatus()).toBe('');
  });
});
