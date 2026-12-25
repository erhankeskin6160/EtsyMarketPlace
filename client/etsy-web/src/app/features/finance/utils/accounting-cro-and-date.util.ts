export interface CouponGuardrailInput {
  itemPriceUsd: number;
  shippingChargedUsd: number;
  unitTotalCostUsd: number;
  targetMinProfitUsd: number;
  activeCouponPct: number;
  usdTryRate: number;
}

export interface CouponGuardrailMathResult {
  itemPriceUsd: number;
  shippingChargedUsd: number;
  unitTotalCostUsd: number;
  targetMinProfitUsd: number;
  activeCouponPct: number;
  maxSafeCouponStandardPct: number;
  maxSafeCouponWithOffsiteAdsPct: number;
  breakEvenCouponWithOffsiteAdsPct: number;
  customerPaidAfterCouponUsd: number;
  etsyFeesUsd: number;
  offsiteAdFeeIfTriggeredUsd: number;
  netPayoutBeforeCostUsd: number;
  netProfitStandardUsd: number;
  netProfitStandardTry: number;
  netProfitWithOffsiteAdsUsd: number;
  netProfitWithOffsiteAdsTry: number;
  recommendedFavCouponPct: number;
  recommendedCartCouponPct: number;
  recommendedVipCouponPct: number;
  riskCode: 'SAFE_GUARDRAIL' | 'WARNING_MARGIN_EROSION' | 'CRITICAL_LOSS_TRAP';
}

export function resolveHistoricalUsdTryRate(date: Date, liveRate: number): number {
  const d = date.getDate();
  const m = date.getMonth() + 1;
  const y = date.getFullYear();
  if (y === 2026 && m === 10) {
    if (d >= 16) return 49.53;
    if (d === 15) return 49.42;
    if (d === 14) return 49.39;
    if (d === 13) return 49.36;
    if (d === 12) return 49.34;
    if (d >= 9) return 49.28;
    if (d >= 7) return 49.19;
    if (d === 6) return 49.16;
    if (d === 5) return 49.14;
    if (d >= 2) return 49.15;
    if (d === 1) return 49.05;
  }
  return liveRate || 49.25;
}

export function formatDateToTr(date: Date): string {
  const d = String(date.getDate()).padStart(2, '0');
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const y = date.getFullYear();
  return `${d}.${m}.${y}`;
}

export function resolveDatePresetRange(preset: string, now: Date = new Date()): { startDate: string; endDate: string } | null {
  if (preset === 'thisMonth') {
    const start = new Date(now.getFullYear(), now.getMonth(), 1);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(now) };
  }
  if (preset === 'last30') {
    const start = new Date(now.getTime() - 30 * 24 * 60 * 60 * 1000);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(now) };
  }
  if (preset === 'last7') {
    const start = new Date(now.getTime() - 7 * 24 * 60 * 60 * 1000);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(now) };
  }
  if (preset === 'lastMonth') {
    const start = new Date(now.getFullYear(), now.getMonth() - 1, 1);
    const end = new Date(now.getFullYear(), now.getMonth(), 0);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(end) };
  }
  if (preset === 'thisYear') {
    const start = new Date(now.getFullYear(), 0, 1);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(now) };
  }
  if (preset === 'all') {
    const start = new Date(now.getFullYear() - 2, 0, 1);
    return { startDate: formatDateToTr(start), endDate: formatDateToTr(now) };
  }
  return null;
}

export function tryParseTurkishDate(str: string, endOfDay: boolean = false): Date | null {
  const match = /^\s*(\d{1,2})\.(\d{1,2})\.(\d{4})\s*$/.exec(str || '');
  if (!match) return null;

  const day = parseInt(match[1], 10);
  const monthIndex = parseInt(match[2], 10) - 1;
  const year = parseInt(match[3], 10);
  if (year < 2000 || year > 2100 || monthIndex < 0 || monthIndex > 11 || day < 1 || day > 31) {
    return null;
  }

  const check = new Date(Date.UTC(year, monthIndex, day));
  if (check.getUTCFullYear() !== year || check.getUTCMonth() !== monthIndex || check.getUTCDate() !== day) {
    return null;
  }

  if (endOfDay) {
    return new Date(Date.UTC(year, monthIndex, day, 23, 59, 59));
  }
  // 00:00:00 Turkey time (UTC+3) = previous day UTC 21:00:00
  const d = new Date(Date.UTC(year, monthIndex, day, 0, 0, 0));
  d.setUTCHours(d.getUTCHours() - 3);
  return d;
}

export function calculateCouponGuardrailMath(input: CouponGuardrailInput): CouponGuardrailMathResult {
  const safePrice = Math.max(1, Number(input.itemPriceUsd) || 45);
  const safeShip = Math.max(0, Number(input.shippingChargedUsd) || 0);
  const safeCost = Math.max(0, Number(input.unitTotalCostUsd) || 0);
  const safeTarget = Math.max(0, Number(input.targetMinProfitUsd) || 0);
  const activeCoupon = Math.min(80, Math.max(0, Number(input.activeCouponPct) || 0));
  const rate = input.usdTryRate > 10 ? input.usdTryRate : 49.5;

  const etsyFeeRatio = 0.2205;
  const offsiteRatio = 0.15;

  const keepStandard = 1 - etsyFeeRatio;
  const keepOffsite = 1 - etsyFeeRatio - offsiteRatio;

  const reqGrossStd = (safeTarget + safeCost) / keepStandard;
  const maxSafeStdPct = Number(Math.min(65, Math.max(0, ((safePrice + safeShip - reqGrossStd) / safePrice) * 100)).toFixed(1));

  const reqGrossOff = (safeTarget + safeCost) / keepOffsite;
  const maxSafeOffPct = Number(Math.min(55, Math.max(0, ((safePrice + safeShip - reqGrossOff) / safePrice) * 100)).toFixed(1));

  const breakEvenGrossOff = safeCost / keepOffsite;
  const breakEvenOffPct = Number(Math.min(75, Math.max(0, ((safePrice + safeShip - breakEvenGrossOff) / safePrice) * 100)).toFixed(1));

  const discountedSub = Number((safePrice * (1 - activeCoupon / 100)).toFixed(2));
  const customerPaid = Number((discountedSub + safeShip).toFixed(2));
  const etsyFees = Number((customerPaid * etsyFeeRatio).toFixed(2));
  const netPayoutStd = Number((customerPaid - etsyFees).toFixed(2));
  const netProfitStdUsd = Number((netPayoutStd - safeCost).toFixed(2));

  const offsiteFeeUsd = Number((customerPaid * offsiteRatio).toFixed(2));
  const netProfitOffUsd = Number((netProfitStdUsd - offsiteFeeUsd).toFixed(2));

  let riskCode: 'SAFE_GUARDRAIL' | 'WARNING_MARGIN_EROSION' | 'CRITICAL_LOSS_TRAP' = 'SAFE_GUARDRAIL';
  if (netProfitOffUsd < 0) {
    riskCode = 'CRITICAL_LOSS_TRAP';
  } else if (netProfitOffUsd < safeTarget) {
    riskCode = 'WARNING_MARGIN_EROSION';
  }

  const recFav = Math.min(15, Math.max(5, Math.round(Math.min(10, maxSafeStdPct * 0.55))));
  const recCart = Math.min(20, Math.max(5, Math.round(Math.min(15, maxSafeStdPct * 0.75))));
  const recVip = Math.min(25, Math.max(10, Math.round(Math.min(20, maxSafeStdPct))));

  return {
    itemPriceUsd: safePrice,
    shippingChargedUsd: safeShip,
    unitTotalCostUsd: safeCost,
    targetMinProfitUsd: safeTarget,
    activeCouponPct: activeCoupon,
    maxSafeCouponStandardPct: maxSafeStdPct,
    maxSafeCouponWithOffsiteAdsPct: maxSafeOffPct,
    breakEvenCouponWithOffsiteAdsPct: breakEvenOffPct,
    customerPaidAfterCouponUsd: customerPaid,
    etsyFeesUsd: etsyFees,
    offsiteAdFeeIfTriggeredUsd: offsiteFeeUsd,
    netPayoutBeforeCostUsd: netPayoutStd,
    netProfitStandardUsd: netProfitStdUsd,
    netProfitStandardTry: Number((netProfitStdUsd * rate).toFixed(2)),
    netProfitWithOffsiteAdsUsd: netProfitOffUsd,
    netProfitWithOffsiteAdsTry: Number((netProfitOffUsd * rate).toFixed(2)),
    recommendedFavCouponPct: recFav,
    recommendedCartCouponPct: recCart,
    recommendedVipCouponPct: recVip,
    riskCode
  };
}
