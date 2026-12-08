import { calculatePrePublishConversionScore, PrePublishScoreInput } from './pre-publish-conversion-scorer.util';

describe('calculatePrePublishConversionScore', () => {
  const fullListing: PrePublishScoreInput = {
    listingType: 'physical',
    title: 'Astronaut LED Night Light 20cm, Handcrafted Cosmic Desk Lamp and Space Room Decor Gift for Astronomy Lovers and Kids',
    tags: [
      'astronaut lamp', 'space night light', 'cosmic desk decor', 'astronomy lover gift',
      'nursery night light', 'usb desk lamp', '3d printed lamp', 'gamer room lighting',
      'housewarming gift', 'kids bedroom decor', 'warm ambient light', 'space shelf decor',
      'eco friendly pla'
    ],
    description: `Bring warm cosmic ambiance to your desk or nursery with this handcrafted astronaut night light.\n\nWHO IT IS PERFECT FOR\n• Ideal for astronomy lovers, gamers, and kids room decor as a memorable birthday or housewarming gift.\n\nSPECIFICATIONS\n• Height: 20 cm (7.9 inches) including base.\n• Power: USB cable with inline switch and warm LED glow.\n• What is in the box: Astronaut lamp with attached display base and USB cable.`,
    materials: 'PLA Plus, LED',
    selectedTaxonomyId: 1054,
    selectedCategory: 'Home & Living > Lighting > Night Lights',
    priceUsd: 49.9,
    quantity: 10,
    selectedShippingProfileId: 123,
    selectedReadinessStateId: 456,
    selectedReturnPolicyId: 789,
    galleryImagesCount: 7,
    hasCoverImage: true,
    unansweredQuestionsCount: 0,
    trademarkRiskWarningsCount: 0,
    geoBuyerPersonasCount: 3
  };

  it('scores a fully optimized listing at 100/100 (A+) with exact 25+25+20+15+14+1 pillar sum', () => {
    const result = calculatePrePublishConversionScore(fullListing);

    expect(result.totalScore).toBe(100);
    expect(result.grade).toBe('A+');
    expect(result.pillars.reduce((acc, p) => acc + p.maxScore, 0)).toBe(100);
    expect(result.lowScoringTargets.needsTitle).toBeFalse();
    expect(result.lowScoringTargets.needsTags).toBeFalse();
    expect(result.lowScoringTargets.needsDescription).toBeFalse();
  });

  it('deducts exactly 1 point (1% weight) when trademark risk warnings exist without tanking total score', () => {
    const result = calculatePrePublishConversionScore({
      ...fullListing,
      trademarkRiskWarningsCount: 2
    });

    expect(result.totalScore).toBe(99);
    expect(result.hasTrademarkWarning).toBeTrue();
    const ipPillar = result.pillars.find(p => p.key === 'ipSafety');
    expect(ipPillar?.maxScore).toBe(1);
    expect(ipPillar?.score).toBe(0);
  });

  it('flags weak title, missing tags, unanswered buyer questions, and Markdown in description', () => {
    const result = calculatePrePublishConversionScore({
      listingType: 'physical',
      title: 'Unique Gift & Lamp',
      tags: ['lamp', 'gift'],
      description: '**Türkçe açıklama** çok kısa.',
      materials: '',
      selectedTaxonomyId: 0,
      priceUsd: null,
      quantity: null,
      galleryImagesCount: 1,
      hasCoverImage: true,
      unansweredQuestionsCount: 2,
      trademarkRiskWarningsCount: 0
    });

    expect(result.totalScore).toBeLessThan(35);
    expect(result.grade).toBe('D');
    expect(result.lowScoringTargets.needsTitle).toBeTrue();
    expect(result.lowScoringTargets.needsTags).toBeTrue();
    expect(result.lowScoringTargets.needsDescription).toBeTrue();
    expect(result.topGaps.length).toBeGreaterThan(0);
  });

  it('gives full logistics & clarity credit for well-described digital downloads without physical shipping', () => {
    const result = calculatePrePublishConversionScore({
      ...fullListing,
      listingType: 'digital',
      description: `Elevate your minimalist living room, home office, or gallery wall with this instant digital download printable art bundle.\n\nWHO IT IS PERFECT FOR\n• Ideal for housewarming gifts, modern apartment decor, and creative studio spaces.\n\nFILE FORMAT AND DOWNLOAD DETAILS\n• High-resolution 300 DPI PNG, PDF, and SVG files included immediately after purchase.\n• Digital download only — no physical item will be shipped.`,
      selectedShippingProfileId: null,
      selectedReadinessStateId: null,
      selectedReturnPolicyId: null
    });

    expect(result.totalScore).toBe(100);
  });

  it('uses provided translator callback for localized labels and gaps while keeping exact 0-100 math', () => {
    const trDict: Record<string, string> = {
      'listings.fastCreator.scorecard.tiers.needsWork': 'Yayın Öncesi Geliştirilmeli',
      'listings.fastCreator.scorecard.pillars.visuals': 'Görsel & CTR',
      'listings.fastCreator.scorecard.gaps.noPhotos': 'Fotoğraf yüklenmemiş'
    };

    const result = calculatePrePublishConversionScore(
      {
        listingType: 'physical',
        title: 'Lamp',
        tags: ['lamp'],
        description: 'short',
        galleryImagesCount: 0,
        hasCoverImage: false,
        unansweredQuestionsCount: 0,
        trademarkRiskWarningsCount: 0
      },
      key => trDict[key] || key
    );

    expect(result.totalScore).toBeLessThan(30);
    expect(result.tierLabel).toBe('Yayın Öncesi Geliştirilmeli');
    expect(result.pillars.find(p => p.key === 'visuals')?.label).toBe('Görsel & CTR');
    expect(result.topGaps).toContain('Fotoğraf yüklenmemiş');
  });

  it('shows video readiness hint when 5+ images are present without changing 25+25+20+15+14+1 weights', () => {
    const withVideo = calculatePrePublishConversionScore({
      ...fullListing,
      hasListingVideo: true
    });
    const withoutVideo = calculatePrePublishConversionScore({
      ...fullListing,
      hasListingVideo: false
    });

    expect(withVideo.totalScore).toBe(100);
    expect(withoutVideo.totalScore).toBe(100);
    expect(withVideo.pillars.find(p => p.key === 'visuals')?.hint).toContain('Product video ready');
    expect(withoutVideo.pillars.find(p => p.key === 'visuals')?.hint).toContain('3–15s product video');
  });
});
