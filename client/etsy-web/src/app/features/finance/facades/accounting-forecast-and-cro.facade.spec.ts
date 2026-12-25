import {
  buildLiveCouponGuardrail,
  buildLocalHorizons,
  buildLocalScenarios,
  buildLocalTrafficFunnel,
  buildOfferLadderTiers,
  buildPriceElasticityScenarios
} from './accounting-forecast-and-cro.facade';

const tr = (key: string) => key;
const fmt = (val: number) => val.toFixed(2);

describe('accounting-forecast-and-cro.facade (Phase 4 Step 4)', () => {
  it('flags critical loss trap when coupon wipes out margin under offsite ads', () => {
    const guardrail = buildLiveCouponGuardrail({
      itemPriceUsd: 50,
      shippingChargedUsd: 10,
      unitTotalCostUsd: 26,
      targetMinProfitUsd: 6,
      activeCouponPct: 45,
      usdTryRate: 40,
      translate: tr,
      formatNumber: fmt
    });
    expect(guardrail.riskCode).toBe('CRITICAL_LOSS_TRAP');
    expect(guardrail.netProfitWithOffsiteAdsUsd).toBeLessThan(0);
  });

  it('produces 4 elasticity scenarios and recommends the highest-profit strategy', () => {
    const scenarios = buildPriceElasticityScenarios({
      croItemPriceUsd: 60,
      croShippingChargedUsd: 12,
      croUnitTotalCostUsd: 18,
      croActiveCouponPct: 20,
      croTargetMinProfitUsd: 8,
      usdTryRate: 40,
      projectedNext30dVisits: 300,
      overallConversionRatePct: 2.5,
      translate: tr
    });
    expect(scenarios.length).toBe(4);
    expect(scenarios.filter(s => s.isRecommended).length).toBe(1);
    expect(scenarios[2].scenarioCode).toBe('FREE_SHIPPING_PSYCHOLOGY');
    expect(scenarios[2].shippingChargedUsd).toBe(0);
  });

  it('generates 3 offer ladder tiers with increasing conversion lift', () => {
    const guardrail = buildLiveCouponGuardrail({
      itemPriceUsd: 60,
      shippingChargedUsd: 10,
      unitTotalCostUsd: 15,
      targetMinProfitUsd: 8,
      activeCouponPct: 10,
      usdTryRate: 40,
      translate: tr,
      formatNumber: fmt
    });
    const tiers = buildOfferLadderTiers(guardrail, undefined, tr);
    expect(tiers.length).toBe(3);
    expect(tiers[0].expectedConversionLiftPct).toBeLessThan(tiers[1].expectedConversionLiftPct);
    expect(tiers[1].expectedConversionLiftPct).toBeLessThan(tiers[2].expectedConversionLiftPct);
  });

  it('builds 4 forecast horizons (30d/60d/90d/180d) and 3 scenarios (pess/base/opt)', () => {
    const funnel = buildLocalTrafficFunnel({
      periodDays: 30,
      estimatedOrders: 12,
      activeOrders: 10,
      orders: [],
      shopListings: [],
      innerAdsUsd: 20,
      offsiteAdsUsd: 10,
      currentLocale: 'en-US',
      translate: tr
    });
    expect(funnel.totalViews).toBeGreaterThan(0);

    const horizons = buildLocalHorizons({
      expectedGrossUsd: 1000,
      estimatedOrders: 20,
      rate: 40,
      grossSalesUsd: 1000,
      etsyFeesUsd: 180,
      innerAdsUsd: 40,
      offsiteAdsUsd: 20,
      productCostsUsd: 300,
      funnel,
      translate: tr
    });
    expect(horizons.map(h => h.horizonCode)).toEqual(['30d', '60d', '90d', '180d']);
    expect(horizons[3].expectedGrossUsd).toBeGreaterThan(horizons[0].expectedGrossUsd);

    const scenarios = buildLocalScenarios({
      expectedGrossUsd: 1000,
      expectedNetProfitUsd: 320,
      expectedMarginPct: 32,
      estimatedOrders: 20,
      rate: 40,
      translate: tr
    });
    expect(scenarios.map(s => s.scenarioCode)).toEqual(['pessimistic', 'baseline', 'optimistic']);
    expect(scenarios[0].expectedGrossUsd).toBeLessThan(scenarios[1].expectedGrossUsd);
    expect(scenarios[2].expectedGrossUsd).toBeGreaterThan(scenarios[1].expectedGrossUsd);
  });
});
