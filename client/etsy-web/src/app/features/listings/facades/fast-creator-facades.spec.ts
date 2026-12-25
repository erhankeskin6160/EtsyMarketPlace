import {
  buildCurrentInventoryPayloadForEdit,
  rebuildVariationGridState,
  splitTwoGroupKey
} from './fast-creator-variations.facade';
import {
  buildShippingAiContext,
  buildSuggestedShippingProfileTitle,
  computeEditAltTextsSignature,
  computeEditImagesSignature,
  decodeServerDraftDetail,
  encodeDraftForServer,
  sanitizeMaterialsForPayload,
  serverDraftFingerprint
} from './fast-creator-draft-and-logistics.facade';
import type { FastCreatorDraft } from '../fast-creator.component';

const tr = (key: string) => key;

describe('FastCreator facades (Phase 4 Step 3)', () => {
  it('builds Cartesian two-group variation grid and respects excluded keys', () => {
    const result = rebuildVariationGridState({
      enableVariations: true,
      priceUsd: 25,
      quantity: 20,
      varValues1: 'Small, Large',
      enableVar2: true,
      varValues2: 'Black, Gold',
      customVariationPricing: false,
      excludedVariationKeys: ['large / gold'],
      existingRows: [],
      selectedProfitVariationKey: '__base__',
      usdTryRate: 40
    });

    expect(result.variationRows.length).toBe(3);
    expect(result.variationRows.map(r => r.key)).toEqual(['Small / Black', 'Small / Gold', 'Large / Black']);
    expect(result.excludedVariationKeys).toEqual(['large / gold']);
  });

  it('splits two-group variation keys with or without surrounding spaces', () => {
    expect(splitTwoGroupKey('Large / Matte Black')).toEqual(['Large', 'Matte Black']);
    expect(splitTwoGroupKey('Medium/Gold')).toEqual(['Medium', 'Gold']);
  });

  it('sanitizes listing materials for Etsy API v3 compliance', () => {
    const sanitized = sanitizeMaterialsForPayload('PLA & Resin, Wood/Steel, Acrylic*Paint');
    expect(sanitized).toEqual(['PLA and Resin', 'Wood Steel', 'Acrylic Paint']);
  });

  it('builds suggested shipping profile title and digital AI shipping context', () => {
    expect(
      buildSuggestedShippingProfileTitle({
        originCountry: 'TR',
        destinationKey: 'country:US',
        minDeliveryDays: 3,
        maxDeliveryDays: 5,
        freeShipping: true,
        primaryCost: 0
      })
    ).toBe('TR-US 3-5d Free');

    const digitalCtx = buildShippingAiContext({
      listingType: 'digital',
      shippingProfilesList: [],
      selectedShippingProfileId: null,
      readinessStatesList: [],
      selectedReadinessStateId: null,
      returnPoliciesList: [],
      selectedReturnPolicyId: null
    });
    expect(digitalCtx).toEqual({ isDigital: true });
  });

  it('computes stable image and alt-text signatures for edit diffing', () => {
    const imgs = [
      { id: '1', serverImageId: '900', url: 'https://x/1.jpg', isCover: true, name: '1.jpg', altText: 'Cover' },
      { id: '2', url: 'data:image/png;base64,AAA', isCover: false, name: '2.png', altText: ' Detail ' }
    ];
    expect(computeEditImagesSignature(imgs)).toBe('1:900|2:new:2');
    expect(computeEditAltTextsSignature(imgs)).toBe('900:Cover|2:Detail');
  });

  it('encodes and decodes server drafts with inline base64 images cleanly', () => {
    const baseDraft = {
      listingType: 'physical',
      priceUsd: 35,
      priceTry: 1400,
      quantity: 10,
      title: 'Test Statue',
      selectedCategory: '',
      selectedTaxonomyId: 130,
      selectedCategoryCombo: '',
      selectedDepartment: '',
      shippingProfile: '',
      selectedShippingProfileId: null,
      readinessState: '',
      selectedReadinessStateId: null,
      tags: ['test tag'],
      description: 'Desc',
      materials: 'PLA',
      galleryImages: [
        { id: 'img1', name: 'cover.png', url: 'data:image/png;base64,QUFB', isCover: true, altText: 'Alt' }
      ],
      enableVariations: false,
      varType1: 'Size',
      varValues1: '',
      enableVar2: false,
      varType2: 'Color',
      varValues2: '',
      customVariationPricing: false,
      variationRows: [],
      selectedTemplateId: '',
      isLivePublish: false,
      savedAt: '12:00'
    } as FastCreatorDraft;

    const encoded = encodeDraftForServer('draft-1', baseDraft, tr);
    expect(encoded.uploadedImages.length).toBe(1);
    expect(encoded.serverDraft.galleryImages[0].url).toBe('');
    expect(encoded.serverDraft.galleryImages[0].serverImageId).toBe('img1');

    const decoded = decodeServerDraftDetail(
      {
        id: 'draft-1',
        name: 'Test Statue',
        draftJson: encoded.request.draftJson,
        createdAtUtc: '2026-12-25T00:00:00Z',
        updatedAtUtc: '2026-12-25T00:00:00Z',
        images: [{ imageId: 'img1', fileName: 'cover.png', contentType: 'image/png', data: 'QUFB' }]
      },
      tr
    );
    expect(decoded.galleryImages[0].url).toBe('data:image/png;base64,QUFB');
    expect(serverDraftFingerprint(decoded)).toBe(serverDraftFingerprint(encoded.serverDraft));
  });

  it('builds fallback single-item inventory payload for edit mode', () => {
    const payload = buildCurrentInventoryPayloadForEdit({
      latestSharedInventoryState: null,
      editingInventorySnapshot: null,
      selectedReadinessStateId: 77,
      enableVariations: false,
      varType1: 'Color',
      varOptions1: [],
      enableVar2: false,
      varType2: 'Size',
      varOptions2: [],
      customVariationPricing: false,
      priceUsd: 42,
      quantity: 8,
      variationRows: []
    });
    expect(payload.enableVariations).toBeFalse();
    expect(payload.defaultReadinessStateId).toBe(77);
    expect(payload.products[0].price).toBe(42);
    expect(payload.products[0].quantity).toBe(8);
  });
});
