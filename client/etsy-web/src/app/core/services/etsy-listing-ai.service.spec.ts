import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EtsyListingAiService } from './etsy-listing-ai.service';
import { AiSettingsService } from './ai-settings.service';
import { EtsyApiService } from './etsy-api.service';
import { of } from 'rxjs';

describe('EtsyListingAiService (SEO + GEO + Multi-Provider)', () => {
  let service: EtsyListingAiService;
  let httpMock: HttpTestingController;
  let aiSettings: AiSettingsService;

  beforeEach(() => {
    const etsyApiStub = {
      recordAiUsage: () => of({ ok: true })
    };

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        EtsyListingAiService,
        AiSettingsService,
        { provide: EtsyApiService, useValue: etsyApiStub }
      ]
    });

    service = TestBed.inject(EtsyListingAiService);
    httpMock = TestBed.inject(HttpTestingController);
    aiSettings = TestBed.inject(AiSettingsService);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('normalizeTitleLength replaces ampersands with "and" and enforces 140 char limit', () => {
    const raw = 'Astronaut Night Light & Desk Lamp, Handcrafted 3D Printed Space Decor & Kids Room Gift for Astronomy Lovers, Cozy Warm Ambient Lighting Extra Long Overflow Words';
    const normalized = service.normalizeTitleLength(raw);

    expect(normalized).not.toContain('&');
    expect(normalized).toContain('and');
    expect(normalized.length).toBeLessThanOrEqual(140);
  });

  it('routes suggestTitle to OpenAI (ChatGPT) with SEO + GEO prompts and returns 3 strategic angles', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: true
    });

    service.suggestTitle({
      input: 'Astronot LED gece lambası',
      category: 'Home & Living > Lighting',
      preliminaryNotes: '20 cm boy, USB kablolu, sıcak sarı ışık'
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.provider).toContain('OpenAI');
      expect(res.value).not.toContain('&');
      expect(res.titleSuggestions?.length).toBe(3);
      expect(res.titleSuggestions?.[1].angle).toBe('Hediye & Özel Gün');
      done();
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    expect(req.request.method).toBe('POST');
    expect(req.request.body.messages[0].content).toContain('GEO (Generative Engine Optimization)');
    expect(req.request.body.messages[1].content).toContain('20 cm boy, USB kablolu');

    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            title: 'Astronaut LED Night Light 20cm, Handcrafted Cosmic Desk Lamp and Space Room Decor for Astronomy Lovers',
            title_suggestions: [
              { angle: 'Yüksek Niyetli SEO', title: 'Astronaut LED Night Light 20cm, Handcrafted Cosmic Desk Lamp and Space Room Decor for Astronomy Lovers' },
              { angle: 'Hediye & Özel Gün', title: 'Astronaut Space Lamp 20cm, Unique Birthday Gift for Space Lovers, Kids Nursery and Gamer Desk Decor' },
              { angle: 'Estetik & Yaşam Tarzı', title: 'Warm Ambient Astronaut Night Light, Cozy Minimalist Space Sculpture Lamp for Bedroom and Office Shelf' }
            ]
          })
        }
      }]
    });
  });

  it('surfaces OpenAI unavailability instead of returning a successful offline title', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: false
    });

    service.suggestTitle({ input: 'Astronaut night light' }).subscribe({
      next: () => fail('A timeout must not be presented as a successful AI result.'),
      error: err => {
        expect(err.message).toContain('OpenAI (gpt-4o)');
        expect(err.message).toMatch(/operation was not completed|işlem tamamlanmadı/i);
        done();
      }
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    req.flush({ error: { message: 'Temporary server overload' } }, { status: 503, statusText: 'Service Unavailable' });
  });

  ([
    {
      provider: 'Gemini',
      model: 'gemini-2.5-flash',
      settings: { provider: 'Gemini', geminiApiKey: 'test-gemini-api-key-123456', geminiModel: 'gemini-2.5-flash' },
      url: (request: any) => request.url.includes('/models/gemini-2.5-flash:generateContent'),
      response: { candidates: [{ content: { parts: [{ text: '   ' }] } }] }
    },
    {
      provider: 'OpenAI',
      model: 'gpt-4o',
      settings: { provider: 'OpenAI', openAiApiKey: 'sk-test-openai-key-123456', openAiModel: 'gpt-4o' },
      url: (request: any) => request.url === 'https://api.openai.com/v1/chat/completions',
      response: { choices: [{ message: { content: '' } }] }
    },
    {
      provider: 'Claude',
      model: 'claude-3-7-sonnet',
      settings: { provider: 'Claude', claudeApiKey: 'test-claude-api-key-123456', claudeModel: 'claude-3-7-sonnet' },
      url: (request: any) => request.url === 'https://api.anthropic.com/v1/messages',
      response: { content: [{ type: 'text', text: '  ' }] }
    },
    {
      provider: 'Grok',
      model: 'grok-3',
      settings: { provider: 'Grok', grokApiKey: 'test-grok-api-key-123456', grokModel: 'grok-3' },
      url: (request: any) => request.url === 'https://api.x.ai/v1/chat/completions',
      response: { choices: [{ message: { content: null } }] }
    },
    {
      provider: 'DeepSeek',
      model: 'deepseek-chat',
      settings: { provider: 'DeepSeek', deepSeekApiKey: 'sk-test-deepseek-key-123456', deepSeekModel: 'deepseek-chat' },
      url: (request: any) => request.url === 'https://api.deepseek.com/chat/completions',
      response: { choices: [{ message: { content: '   ' } }] }
    },
    {
      provider: 'Evren',
      model: 'deepseek-v4.1-flash',
      settings: { provider: 'Evren', evrenApiKey: 'evren_llm_test_key_123456', evrenModel: 'deepseek-v4.1-flash' },
      url: (request: any) => request.url.includes('/api/ai/evren/chat-completions'),
      response: { success: true, content: '  ' }
    }
  ] as const).forEach(scenario => {
    it(`surfaces empty live content from ${scenario.provider} instead of returning a successful offline title`, (done) => {
      aiSettings.settings.set({
        ...aiSettings.settings(),
        ...scenario.settings,
        strictNeverOffline: false
      });

      service.suggestTitle({ input: 'Astronaut night light' }).subscribe({
        next: () => fail('An empty model response must not be presented as a successful AI result.'),
        error: err => {
          expect(err.message).toContain(`${scenario.provider} (${scenario.model})`);
          expect(err.message).toMatch(/empty response|boş yanıt/i);
          expect(err.message).toMatch(/operation was not completed|işlem tamamlanmadı/i);
          done();
        }
      });

      const req = httpMock.expectOne(scenario.url);
      req.flush(scenario.response);
    });
  });

  it('surfaces Gemini model timeout even when offline fallback is allowed', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'Gemini',
      geminiApiKey: 'test-gemini-api-key-123456',
      geminiModel: 'gemini-2.5-flash',
      customModel: 'gemini-4-hydrogen',
      strictNeverOffline: false
    });

    service.suggestTitle({ input: 'Astronaut night light' }).subscribe({
      next: () => fail('A timeout must not be presented as a successful AI result.'),
      error: err => {
        expect(err.message).toContain('Gemini (gemini-4-hydrogen)');
        expect(err.message).toMatch(/timed out|zaman aşımına uğradı/i);
        done();
      }
    });

    const req = httpMock.expectOne(request => request.url.includes('/models/gemini-4-hydrogen:generateContent'));
    req.flush({ error: { message: 'Request deadline exceeded' } }, { status: 504, statusText: 'Gateway Timeout' });
  });

  it('ends a provider request that never responds and warns the user', fakeAsync(() => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: false
    });
    (service as any).aiRequestTimeoutMs = 100;

    const timeoutErrors: Error[] = [];
    service.suggestTitle({ input: 'Astronaut night light' }).subscribe({
      error: err => { timeoutErrors.push(err); }
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    tick(101);

    expect(req.cancelled).toBeTrue();
    expect(timeoutErrors[0]?.message).toContain('OpenAI (gpt-4o)');
    expect(timeoutErrors[0]?.message).toMatch(/timed out|zaman aşımına uğradı/i);
  }));

  it('routes suggestTags to OpenAI with 5-dimension long-tail prompt', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: true
    });

    service.suggestTags({
      input: 'Astronot gece lambası',
      preliminaryNotes: 'PLA+ malzeme, USB kablolu'
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.value.length).toBe(13);
      expect(res.value.every(t => t.length <= 20)).toBeTrue();
      done();
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    expect(req.request.body.messages[0].content).toContain('5 ETSY & GEO DISCOVERY DIMENSIONS');
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify([
            'astronaut lamp',
            'space night light',
            'cosmic desk decor',
            'astronomy lover gift',
            'nursery night light',
            'usb desk lamp',
            '3d printed lamp',
            'gamer room lighting',
            'housewarming gift',
            'kids bedroom decor',
            'warm ambient light',
            'space shelf decor',
            'eco friendly pla'
          ])
        }
      }]
    });
  });

  it('generateCompleteListing parses titleSuggestions, geoBuyerPersonas, marketingAngle, sellerQuestions, and strips Markdown', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-test-deepseek-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.generateCompleteListing('Ejderha kitap desteği', 'PLA Plus', {
      preliminaryNotes: 'Siyah mat kaplama'
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.title).not.toContain('&');
      expect(res.titleSuggestions?.length).toBe(2);
      expect(res.geoBuyerPersonas).toEqual(['Fantasy book lovers', 'Dark academia desk owners']);
      expect(res.marketingAngle).toContain('Dark Academia');
      expect(res.sellerQuestions?.length).toBe(2);
      expect(res.description).not.toContain('**');
      expect(res.description).toContain('WHO IT IS PERFECT FOR');
      expect(res.description).not.toContain('What are the exact dimensions?');
      expect(res.description).not.toContain('Seller to provide');
      expect(res.description).not.toContain('What is the product weight?');
      expect(res.description).toContain('Q: Is it battery-operated? A: No, this is a purely mechanical model.');
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    expect(req.request.body.messages[0].content).toContain('GEO (GENERATIVE ENGINE OPTIMIZATION)');
    expect(req.request.body.messages[0].content).toContain('ANTICIPATORY BUYER Q&A');
    expect(req.request.body.messages[0].content).toContain('seller-only metadata');

    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            title: 'Dragon Bookend Set & Fantasy Bookshelf Decor, Matte Black Gothic Library Sculpture for Book Lovers',
            title_suggestions: [
              { angle: 'Yüksek Niyetli SEO', title: 'Dragon Bookend Set and Fantasy Bookshelf Decor, Matte Black Gothic Library Sculpture for Book Lovers' },
              { angle: 'Hediye & Özel Gün', title: 'Fantasy Dragon Bookends Gift for Readers, Dark Academia Bookshelf Decor and Bookworm Birthday Present' }
            ],
            category: 'Home & Living > Home Decor > Bookends',
            tags: [
              'dragon bookends', 'fantasy bookshelf', 'gothic book decor', 'gift for readers',
              'dark academia gift', 'matte black dragon', '3d printed bookend', 'bookworm birthday',
              'library shelf art', 'fantasy home decor', 'desk book holder', 'housewarming gift',
              'eco friendly pla'
            ],
            description_draft: '**WHO IT IS PERFECT FOR**\n• Fantasy readers who want dramatic shelf presence.\n\nFREQUENTLY ASKED QUESTIONS\nQ: What are the exact dimensions? A: [Seller to provide dimensions in cm and inches]\nQ: What is the product weight?\nQ: Is it battery-operated? A: No, this is a purely mechanical model.',
            materials: 'PLA Plus',
            geo_buyer_personas: ['Fantasy book lovers', 'Dark academia desk owners'],
            marketing_angle: 'Dark Academia ve fantastik kitap okurlarına yönelik hediye konumlandırması.',
            seller_questions: ['Ürünün tam ölçüleri (yükseklik x genişlik cm) nedir?', 'Ürün kaç gram ağırlığındadır?'],
            risk_warnings: ['Eksik Müşteri Bilgisi: Ürünün net ölçüleri ve tek/çift adet bilgisi notlarda yer almıyor.']
          })
        }
      }]
    });
  });

  it('omits unanswered seller questions from a generated description while keeping confirmed FAQ answers', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-test-deepseek-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.suggestDescription({
      productTitle: '3D printed excavator toy',
      preliminaryNotes: 'Moving tracks and a manually operated bucket arm.'
    }).subscribe(res => {
      expect(res.value).not.toContain('What are the dimensions?');
      expect(res.value).not.toContain('Seller to provide');
      expect(res.value).toContain('Q: Is it battery-operated? A: No, this is a purely mechanical toy.');
      expect(res.sellerQuestions).toContain('What are the exact dimensions?');
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    expect(req.request.body.messages[0].content).toContain('seller-only metadata');
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            description_draft: 'A moving excavator toy.\n\nFREQUENTLY ASKED QUESTIONS\nQ: What are the dimensions? A: [Seller to provide dimensions in cm and inches]\nQ: Is it battery-operated? A: No, this is a purely mechanical toy.',
            seller_questions: ['What are the exact dimensions?']
          })
        }
      }]
    });
  });

  it('auditPrePublishConversion runs Deep AI CRO audit via OpenAI and parses structured Turkish report', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: true
    });

    service.auditPrePublishConversion({
      title: 'Astronaut LED Night Light 20cm',
      tags: ['astronaut lamp'],
      description: 'Warm ambient night light.',
      listingType: 'physical',
      deterministicScore: 62,
      topGaps: ['Sadece 2 fotoğraf var']
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.aiConversionScore).toBe(78);
      expect(res.coverPhotoVerdict).toContain('Kapak');
      expect(res.missingPhotoAngles.length).toBe(2);
      expect(res.topActions.length).toBe(3);
      done();
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    expect(req.request.body.messages[0].content).toContain('Baymard Institute');
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            ai_conversion_score: 78,
            cover_photo_verdict: 'Kapak fotoğrafı temiz ancak karanlıkta yanık hali daha yüksek CTR getirir.',
            missing_photo_angles: ['Elde tutuş ölçek fotoğrafı', 'USB kablo ve düğme yakın çekimi'],
            geo_readiness_summary: 'Hediye ve oda bağlamı eklenirse Etsy Gift Mode görünürlüğü artar.',
            top_actions: [
              'Başlığı 130+ karaktere tamamlayın.',
              '13 uzun kuyruk etiketin tamamını doldurun.',
              'Karanlık ortamda ışık yayan kapak görseli ekleyin.'
            ]
          })
        }
      }]
    });
  });

  it('sends response_format json_object for DeepSeek chat calls and pads short tag lists dynamically', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-test-deepseek-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    const padded = service.normalizeTagsList(['dragon bookend', 'fantasy decor'], 'Dragon Bookend PLA Statue');
    expect(padded.length).toBe(13);
    expect(padded.every(t => t.length <= 20)).toBeTrue();

    service.suggestTitle({ input: 'Dragon Bookend' }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    expect(req.request.body.response_format).toEqual({ type: 'json_object' });
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            title: 'Dragon Bookend Set, Handcrafted Gothic Fantasy Bookshelf Decor Sculpture for Book Lovers',
            title_suggestions: []
          })
        }
      }]
    });
  });

  it('suggestAttributesAndPersonalization grounds only official value_ids and configures personalization', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: true
    });

    service.suggestAttributesAndPersonalization({
      title: 'Custom Engraved Silver Bracelet',
      category: 'Jewelry > Bracelets',
      properties: [
        {
          propertyId: 200,
          name: 'primary_color',
          displayName: 'Primary color',
          isMultivalued: false,
          possibleValues: [{ valueId: 10, name: 'Silver' }, { valueId: 11, name: 'Gold' }]
        }
      ]
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.attributes.length).toBe(1);
      expect(res.attributes[0].propertyId).toBe(200);
      expect(res.attributes[0].valueIds).toEqual([10]);
      expect(res.isPersonalizable).toBeTrue();
      expect(res.personalizationIsRequired).toBeTrue();
      expect(res.personalizationInstructions).toContain('wrist');
      expect(res.personalizationQuestions.length).toBe(2);
      expect(res.personalizationQuestions[0]).toEqual(jasmine.objectContaining({
        questionText: 'Add an engraved name?',
        questionType: 'text_input',
        required: false,
        addOnPrice: 0.29,
        addOnPriceReason: 'Extra engraving work.'
      }));
      expect(res.personalizationQuestions[1]).toEqual(jasmine.objectContaining({
        questionText: 'Choose a color',
        questionType: 'dropdown',
        instructions: null,
        maxAllowedCharacters: null,
        options: ['Silver', 'Gold'],
        addOnPrice: null
      }));
      done();
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            attributes: [
              { property_id: 200, value_ids: [10, 999999] },
              { property_id: 88888, value_ids: [1] }
            ],
            is_personalizable: true,
            personalization_is_required: true,
            personalization_char_count_max: 150,
            personalization_instructions: 'Please enter your wrist circumference in cm or inches and custom engraving text.',
            personalization_questions: [
              {
                question_text: 'Add an engraved name?',
                question_type: 'text_input',
                required: false,
                instructions: 'Enter the name',
                max_allowed_characters: 32,
                options: [],
                add_on_price: 0.29,
                reasoning: 'Engraving personalizes the bracelet.',
                add_on_price_reason: 'Extra engraving work.'
              },
              {
                question_text: 'Choose a color',
                question_type: 'dropdown',
                required: true,
                instructions: 'This will be discarded.',
                max_allowed_characters: 40,
                options: ['Silver', 'Gold'],
                add_on_price: 12,
                reasoning: 'The buyer can select a finish.'
              }
            ],
            reasoning: 'Gümüş renk eşleştirildi ve bileklik olduğu için kişiselleştirme açıldı.'
          })
        }
      }]
    });
  });

  it('generateGalleryAltTexts generates unique English SEO alt-texts in a single batch call and clamps at 500 chars', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-test-deepseek-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.generateGalleryAltTexts({
      title: 'Astronaut LED Night Light 20cm',
      materials: 'PLA Plus',
      images: [
        { id: '1', url: 'https://example.com/1.jpg', name: 'hero.jpg', isCover: true },
        { id: '2', url: 'https://example.com/2.jpg', name: 'detail.jpg', isCover: false }
      ]
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.altTexts.length).toBe(2);
      expect(res.altTexts[0]).toContain('Astronaut LED night light');
      expect(res.altTexts[1].length).toBeLessThanOrEqual(500);
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            alt_texts: [
              'Astronaut LED night light handcrafted in PLA Plus glowing warmly on a modern desk for space lovers',
              'X'.repeat(550)
            ]
          })
        }
      }]
    });
  });

  it('injects competitor intel prompt block and strips competitor shop names from tags (Anti-Copy Guard)', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'OpenAI',
      openAiApiKey: 'sk-test-openai-key-123456',
      openAiModel: 'gpt-4o',
      strictNeverOffline: true
    });

    service.suggestTags({
      input: 'Astronot gece lambası',
      competitorIntel: {
        searchKeyword: 'astronaut lamp', activeCompetitorCount: 4, pinnedCount: 0, medianPriceUsd: 30,
        freeShippingRatioPct: 50, winningFrontHooks: [], provenLeaderTags: [], opportunityGapHints: [],
        commonMaterials: [], forbiddenShopNames: ['SpaceShopOne'], promptBlock: 'LIVE ETSY COMPETITOR MARKET INTELLIGENCE TEST BLOCK'
      }
    }).subscribe(res => {
      expect(res.value.some(t => t.includes('spaceshopone'))).toBeFalse();
      expect(res.provider).toContain('4 Competitors');
      done();
    });

    const req = httpMock.expectOne('https://api.openai.com/v1/chat/completions');
    expect(req.request.body.messages[1].content).toContain('LIVE ETSY COMPETITOR MARKET INTELLIGENCE TEST BLOCK');
    req.flush({
      choices: [{ message: { content: JSON.stringify(['spaceshopone lamp', 'astronaut night light', 'space lover gift', 'kids room decor', 'nursery night light', 'desk lamp gift', 'gamer room decor', 'cosmic lamp decor', 'galaxy night light', 'moon lamp alternative', 'bedroom mood light', 'birthday gift idea', 'planetarium lamp']) } }]
    });
  });

  it('appends the competitor prompt block to all 4 shared prompt builders (used by all 6 providers) and omits it when absent', () => {
    const intel: any = { promptBlock: 'COMPETITOR-BLOCK-XYZ' };
    const svc = service as any;
    const withBlock = [
      svc.buildTitlePrompts({ input: 'lamp', competitorIntel: intel }),
      svc.buildTagsPrompts({ input: 'lamp', competitorIntel: intel }),
      svc.buildDescriptionPrompts({ productTitle: 'lamp', competitorIntel: intel }),
      svc.buildCompleteListingPrompts('lamp', '', { competitorIntel: intel })
    ];
    withBlock.forEach(p => expect(p.userPrompt).toContain('COMPETITOR-BLOCK-XYZ'));
    const without = [
      svc.buildTitlePrompts({ input: 'lamp' }),
      svc.buildTagsPrompts({ input: 'lamp' }),
      svc.buildDescriptionPrompts({ productTitle: 'lamp' }),
      svc.buildCompleteListingPrompts('lamp', '', {})
    ];
    without.forEach(p => expect(p.userPrompt).not.toContain('COMPETITOR-BLOCK-XYZ'));
  });

  it('strips forbidden competitor shop names from title and description in the complete listing flow', (done) => {
    aiSettings.settings.set({ ...aiSettings.settings(), provider: 'OpenAI', openAiApiKey: 'sk-test-openai-key-123456', openAiModel: 'gpt-4o', strictNeverOffline: true });
    const intel: any = { activeCompetitorCount: 3, forbiddenShopNames: ['SpaceShopOne'], promptBlock: 'B' };
    service.generateCompleteListing('lamp', '', { competitorIntel: intel }).subscribe(res => {
      expect(res.title).not.toContain('SpaceShopOne');
      expect(res.description).not.toContain('SpaceShopOne');
      expect(res.provider).toContain('3 Competitors');
      done();
    });
    httpMock.expectOne('https://api.openai.com/v1/chat/completions').flush({
      choices: [{ message: { content: JSON.stringify({
        title: 'SpaceShopOne Astronaut Night Light Handcrafted Desk Lamp for Kids Room and Space Lovers Gift',
        tags: ['astronaut lamp'], description_draft: 'Great lamp by SpaceShopOne for your room.', materials: 'PLA'
      }) } }]
    });
  });

  const providerCases: Array<{
    provider: 'OpenAI' | 'DeepSeek' | 'Evren' | 'Gemini' | 'Claude' | 'Grok';
    settingsPatch: Record<string, any>;
    urlMatcher: (url: string) => boolean;
    flushBody: any;
  }> = [
    {
      provider: 'OpenAI',
      settingsPatch: { openAiApiKey: 'sk-test-openai-key-123456', openAiModel: 'gpt-4o' },
      urlMatcher: url => url === 'https://api.openai.com/v1/chat/completions',
      flushBody: { choices: [{ message: { content: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) } }] }
    },
    {
      provider: 'DeepSeek',
      settingsPatch: { deepSeekApiKey: 'sk-test-deepseek-key-123456', deepSeekModel: 'deepseek-chat' },
      urlMatcher: url => url === 'https://api.deepseek.com/chat/completions',
      flushBody: { choices: [{ message: { content: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) } }] }
    },
    {
      provider: 'Evren',
      settingsPatch: { evrenApiKey: 'evren_llm_test_key_123456', evrenModel: 'deepseek-v4.1-flash' },
      urlMatcher: url => url.includes('/api/ai/evren/chat-completions'),
      flushBody: { choices: [{ message: { content: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) } }] }
    },
    {
      provider: 'Gemini',
      settingsPatch: { geminiApiKey: 'AIzaSyTestGeminiKey123456789', geminiModel: 'gemini-2.5-flash' },
      urlMatcher: url => url.includes('generativelanguage.googleapis.com'),
      flushBody: { candidates: [{ content: { parts: [{ text: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) }] } }] }
    },
    {
      provider: 'Claude',
      settingsPatch: { claudeApiKey: 'sk-ant-test-claude-key-123456', claudeModel: 'claude-3-5-sonnet-20241022' },
      urlMatcher: url => url === 'https://api.anthropic.com/v1/messages',
      flushBody: { content: [{ type: 'text', text: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) }] }
    },
    {
      provider: 'Grok',
      settingsPatch: { grokApiKey: 'xai-test-grok-key-123456789', grokModel: 'grok-2-latest' },
      urlMatcher: url => url === 'https://api.x.ai/v1/chat/completions',
      flushBody: { choices: [{ message: { content: JSON.stringify({ title: 'SpaceShopOne Astronaut Night Light Desk Lamp for Kids Room Decor and Astronomy Gift', title_suggestions: [] }) } }] }
    }
  ];

  providerCases.forEach(tc => {
    it(`injects competitor prompt block and enforces Anti-Copy Guard for ${tc.provider}`, (done) => {
      aiSettings.settings.set({
        ...aiSettings.settings(),
        provider: tc.provider,
        strictNeverOffline: true,
        ...tc.settingsPatch
      });

      const intel: any = {
        searchKeyword: 'astronaut lamp',
        activeCompetitorCount: 5,
        pinnedCount: 1,
        medianPriceUsd: 35,
        freeShippingRatioPct: 60,
        winningFrontHooks: [],
        provenLeaderTags: [],
        opportunityGapHints: [],
        commonMaterials: [],
        forbiddenShopNames: ['SpaceShopOne'],
        promptBlock: `COMPETITOR-GROUNDING-SIGNAL-${tc.provider}`
      };

      service.suggestTitle({ input: 'Astronot gece lambası', competitorIntel: intel }).subscribe(res => {
        expect(res.isLive).toBeTrue();
        expect(res.value).not.toContain('SpaceShopOne');
        expect(res.provider).toContain('5 Competitors');
        done();
      });

      const req = httpMock.expectOne(r => tc.urlMatcher(r.url));
      expect(JSON.stringify(req.request.body)).toContain(`COMPETITOR-GROUNDING-SIGNAL-${tc.provider}`);
      req.flush(tc.flushBody);
    });
  });

  it('requests ENGLISH seller coaching when active UI language is not Turkish and extracts both EN & TR missing info warnings', () => {
    const svc = service as any;
    const descPromptsEn = svc.buildDescriptionPrompts({ productTitle: 'Astronaut Lamp' });
    const completePromptsEn = svc.buildCompleteListingPrompts('Astronaut Lamp', 'PLA', {});
    const auditPromptsEn = svc.buildPrePublishAuditPrompts({
      listingType: 'physical', title: 'Astronaut Lamp', tags: [], description: 'Lamp', deterministicScore: 50, topGaps: []
    }, false);

    expect(descPromptsEn.systemInstruction).toContain('MUST be in ENGLISH');
    expect(descPromptsEn.systemInstruction).toContain('Missing Customer Info:');
    expect(descPromptsEn.systemInstruction).toContain('YOU decide semantically');
    expect(descPromptsEn.systemInstruction).toContain('Knowing the material does NOT answer the sizing question');
    expect(completePromptsEn.systemInstruction).toContain('MUST be in ENGLISH.');
    expect(completePromptsEn.systemInstruction).toContain('Knowing the material does NOT answer the sizing question');
    expect(auditPromptsEn.systemInstruction).toContain('output ONLY valid JSON in ENGLISH');

    // Simulate active UI switched to Turkish
    spyOn(svc, 'isTurkishSellerUi').and.returnValue(true);
    const descPromptsTr = svc.buildDescriptionPrompts({ productTitle: 'Astronaut Lamp' });
    const auditPromptsTr = svc.buildPrePublishAuditPrompts({
      listingType: 'physical', title: 'Astronaut Lamp', tags: [], description: 'Lamp', deterministicScore: 50, topGaps: []
    }, false);
    expect(descPromptsTr.systemInstruction).toContain('MUST be in TURKISH');
    expect(auditPromptsTr.systemInstruction).toContain('output ONLY valid JSON in TURKISH');

    // Both bilingual prefixes are handled cleanly in extractQuestionsFromWarnings
    const questions = service.extractQuestionsFromWarnings([
      'Missing Customer Info: Exact height in cm',
      'Eksik Müşteri Bilgisi: Kablo uzunluğu nedir?'
    ]);
    expect(questions.length).toBe(2);
    expect(questions[0]).toContain('Exact height in cm');
    expect(questions[1]).toBe('Kablo uzunluğu nedir?');
  });

  it('tells text-only DeepSeek that no photos are attached, anchors identity to the title, and omits the Vision badge', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-ds-test-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.generateCompleteListing('Sub Zero yüz maskesi', '', {
      images: ['data:image/jpeg;base64,/9j/4AAQSkZJRg==']
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.provider).not.toContain('📷 Vision');
      expect(res.summaryMessage).not.toContain('inspected your product photos');
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    const systemContent = req.request.body.messages[0].content as string;
    const userContent = req.request.body.messages[1].content as string;

    expect(systemContent).toContain('CORE PRODUCT IDENTITY ANCHOR');
    expect(systemContent).toContain('You do NOT have access to any product photo');
    expect(systemContent).not.toContain('Is the light source LED? -> Yes');
    expect(userContent).toContain('PRODUCT PHOTOS ATTACHED: NO (text-only model');
    expect(userContent).not.toContain('PRODUCT PHOTOS ATTACHED: YES');

    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            title: 'Sub Zero Costume Face Mask, 3D Printed Cosplay Prop Mask for Gamers, Handcrafted Martial Arts Mask',
            category: 'Clothing > Costumes > Costume Accessories > Costume Masks',
            tags: ['sub zero mask', 'cosplay face mask', '3d printed mask', 'gaming cosplay prop', 'costume mask gift', 'ninja mask prop', 'martial arts mask', 'halloween costume', 'gamer gift for him', 'collectible mask', 'custom cosplay mask', 'blue ninja mask', 'fan art costume'],
            description_draft: 'Wearable Sub Zero inspired costume face mask crafted for cosplay and display.'
          })
        }
      }]
    });
  });

  it('sends PRODUCT PHOTOS ATTACHED: NO and omits Vision badge for DeepSeek suggestDescription', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-ds-test-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.suggestDescription({
      productTitle: 'El Yapımı Ahşap Duvar Saati',
      images: ['data:image/jpeg;base64,/9j/4AAQSkZJRg==']
    }).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.provider).not.toContain('📷 Vision');
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    const userContent = req.request.body.messages[1].content as string;
    expect(userContent).toContain('PRODUCT PHOTOS ATTACHED: NO (text-only model');
    expect(userContent).not.toContain('PRODUCT PHOTOS ATTACHED: YES');

    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            description_draft: 'Handcrafted wooden wall clock designed for modern living spaces.',
            risk_warnings: [],
            seller_questions: []
          })
        }
      }]
    });
  });

  it('marks inputSources.hasImage false and instructs title-first taxonomy selection for DeepSeek category detection', (done) => {
    aiSettings.settings.set({
      ...aiSettings.settings(),
      provider: 'DeepSeek',
      deepSeekApiKey: 'sk-ds-test-key-123456',
      deepSeekModel: 'deepseek-chat',
      strictNeverOffline: true
    });

    service.suggestCategoryMultimodal(
      'Sub Zero Yüz Maskesi',
      'Cosplay ve koleksiyon için yüz maskesi',
      ['data:image/jpeg;base64,/9j/4AAQSkZJRg=='],
      [
        { id: 101, name: 'Costume Masks', path: 'Clothing > Costumes > Costume Accessories > Costume Masks' },
        { id: 2012, name: 'Desk Lamps', path: 'Home & Living > Lighting > Lamps, Shades & Bases > Lamps > Desk Lamps' }
      ]
    ).subscribe(res => {
      expect(res.isLive).toBeTrue();
      expect(res.taxonomyId).toBe(101);
      expect(res.inputSources.hasImage).toBeFalse();
      expect(res.inputSources.hasTitle).toBeTrue();
      expect(res.message).not.toContain('📷');
      done();
    });

    const req = httpMock.expectOne('https://api.deepseek.com/chat/completions');
    const userContent = req.request.body.messages[1].content as string;
    expect(userContent).toContain('[No Product Photo Provided]: Determine the exact product identity strictly from the Product Title');
    expect(userContent).not.toContain('[Product Photo Provided]');

    req.flush({
      choices: [{
        message: {
          content: JSON.stringify({
            taxonomy_id: 101,
            category_path: 'Clothing > Costumes > Costume Accessories > Costume Masks',
            confidence_score: 96,
            reasoning: 'Başlık açıkça bir yüz maskesini ifade etmektedir.',
            alternatives: []
          })
        }
      }]
    });
  });
});
