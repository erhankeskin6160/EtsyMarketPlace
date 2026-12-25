import {
  calculateCouponGuardrailMath,
  formatDateToTr,
  resolveDatePresetRange,
  resolveHistoricalUsdTryRate,
  tryParseTurkishDate
} from './accounting-cro-and-date.util';

describe('accounting-cro-and-date.util', () => {
  it('parses valid Turkish DD.MM.YYYY start and end dates with UTC+3 boundary', () => {
    const start = tryParseTurkishDate('15.10.2026', false);
    const end = tryParseTurkishDate('15.10.2026', true);
    expect(start?.toISOString()).toBe('2026-10-14T21:00:00.000Z');
    expect(end?.toISOString()).toBe('2026-10-15T23:59:59.000Z');
  });

  it('rejects malformed or impossible calendar dates like 31.02.2026', () => {
    expect(tryParseTurkishDate('31.02.2026')).toBeNull();
    expect(tryParseTurkishDate('2026-10-15')).toBeNull();
    expect(tryParseTurkishDate('')).toBeNull();
  });

  it('resolves date presets and formats dates in DD.MM.YYYY', () => {
    const fixedNow = new Date(2026, 9, 20); // 20 Oct 2026
    expect(formatDateToTr(fixedNow)).toBe('20.10.2026');
    expect(resolveDatePresetRange('thisMonth', fixedNow)).toEqual({
      startDate: '01.10.2026',
      endDate: '20.10.2026'
    });
    expect(resolveDatePresetRange('lastMonth', fixedNow)).toEqual({
      startDate: '01.09.2026',
      endDate: '30.09.2026'
    });
    expect(resolveDatePresetRange('unknown', fixedNow)).toBeNull();
  });

  it('resolves historical October 2026 USD/TRY rates and falls back to liveRate', () => {
    expect(resolveHistoricalUsdTryRate(new Date(2026, 9, 16), 48)).toBe(49.53);
    expect(resolveHistoricalUsdTryRate(new Date(2026, 11, 25), 50.1)).toBe(50.1);
  });

  it('flags CRITICAL_LOSS_TRAP when active coupon + Offsite Ads turns profit negative', () => {
    const result = calculateCouponGuardrailMath({
      itemPriceUsd: 50,
      shippingChargedUsd: 0,
      unitTotalCostUsd: 26,
      targetMinProfitUsd: 10,
      activeCouponPct: 35,
      usdTryRate: 49.5
    });

    expect(result.riskCode).toBe('CRITICAL_LOSS_TRAP');
    expect(result.netProfitWithOffsiteAdsUsd).toBeLessThan(0);
    expect(result.maxSafeCouponWithOffsiteAdsPct).toBeLessThan(35);
  });

  it('flags SAFE_GUARDRAIL when profit exceeds target even with Offsite Ads', () => {
    const result = calculateCouponGuardrailMath({
      itemPriceUsd: 100,
      shippingChargedUsd: 10,
      unitTotalCostUsd: 20,
      targetMinProfitUsd: 15,
      activeCouponPct: 10,
      usdTryRate: 50
    });

    expect(result.riskCode).toBe('SAFE_GUARDRAIL');
    expect(result.netProfitWithOffsiteAdsUsd).toBeGreaterThanOrEqual(15);
    expect(result.netProfitStandardTry).toBeCloseTo(result.netProfitStandardUsd * 50, 2);
  });
});
