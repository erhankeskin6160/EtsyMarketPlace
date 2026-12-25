import type {
  AiCouponGuardrailDto,
  AiEventUrgencyHookDto,
  AiForecastHorizonItemDto,
  AiForecastScenarioItemDto,
  AiOfferLadderTierDto,
  AiPriceElasticityScenarioDto,
  AiProductForecastItemDto,
  AiTrafficFunnelSnapshotDto,
  OrderFinancialRow
} from '../../../core/models/accounting.models';
import type { ShopListingItemDto } from '../../../core/services/etsy-api.service';
import { calculateCouponGuardrailMath } from '../utils/accounting-cro-and-date.util';

export type AccountingTranslateFn = (key: string, params?: Record<string, unknown>) => string;

export function buildLiveCouponGuardrail(input: {
  itemPriceUsd: number;
  shippingChargedUsd: number;
  unitTotalCostUsd: number;
  targetMinProfitUsd: number;
  activeCouponPct: number;
  usdTryRate: number;
  translate: AccountingTranslateFn;
  formatNumber: (val: number) => string;
}): AiCouponGuardrailDto {
  const { translate, formatNumber, usdTryRate: rate } = input;
  const math = calculateCouponGuardrailMath({
    itemPriceUsd: input.itemPriceUsd,
    shippingChargedUsd: input.shippingChargedUsd,
    unitTotalCostUsd: input.unitTotalCostUsd,
    targetMinProfitUsd: input.targetMinProfitUsd,
    activeCouponPct: input.activeCouponPct,
    usdTryRate: rate
  });

  let riskBadge = translate('finance.accounting.runtime.croRiskSafe');
  let diagnosis = translate('finance.accounting.runtime.croDiagSafe', {
    coupon: math.activeCouponPct,
    std: math.netProfitStandardUsd.toFixed(2),
    off: math.netProfitWithOffsiteAdsUsd.toFixed(2)
  });

  if (math.riskCode === 'CRITICAL_LOSS_TRAP') {
    riskBadge = translate('finance.accounting.runtime.croRiskTrap');
    diagnosis = translate('finance.accounting.runtime.croDiagTrap', {
      coupon: math.activeCouponPct,
      paid: math.customerPaidAfterCouponUsd.toFixed(2),
      fees: math.etsyFeesUsd.toFixed(2),
      payout: math.netPayoutBeforeCostUsd.toFixed(2),
      std: math.netProfitStandardUsd.toFixed(2),
      offFee: math.offsiteAdFeeIfTriggeredUsd.toFixed(2),
      lossUsd: Math.abs(math.netProfitWithOffsiteAdsUsd).toFixed(2),
      lossTry: formatNumber(Math.abs(math.netProfitWithOffsiteAdsUsd * rate)),
      maxOff: math.maxSafeCouponWithOffsiteAdsPct.toFixed(1),
      maxStd: math.maxSafeCouponStandardPct.toFixed(1)
    });
  } else if (math.riskCode === 'WARNING_MARGIN_EROSION') {
    riskBadge = translate('finance.accounting.runtime.croRiskWarn');
    diagnosis = translate('finance.accounting.runtime.croDiagWarn', {
      coupon: math.activeCouponPct,
      std: math.netProfitStandardUsd.toFixed(2),
      stdTry: formatNumber(math.netProfitStandardUsd * rate),
      offFee: math.offsiteAdFeeIfTriggeredUsd.toFixed(2),
      off: math.netProfitWithOffsiteAdsUsd.toFixed(2),
      target: math.targetMinProfitUsd.toFixed(2),
      minRec: Math.min(15, Math.round(math.maxSafeCouponStandardPct)),
      maxStd: math.maxSafeCouponStandardPct.toFixed(1)
    });
  }

  return {
    ...math,
    riskBadge,
    guardrailDiagnosis: diagnosis
  };
}

export function buildPriceElasticityScenarios(input: {
  croItemPriceUsd: number;
  croShippingChargedUsd: number;
  croUnitTotalCostUsd: number;
  croActiveCouponPct: number;
  croTargetMinProfitUsd: number;
  usdTryRate: number;
  projectedNext30dVisits?: number;
  overallConversionRatePct?: number;
  translate: AccountingTranslateFn;
}): AiPriceElasticityScenarioDto[] {
  const { translate } = input;
  const p = Math.max(5, Number(input.croItemPriceUsd) || 45);
  const s = Math.max(0, Number(input.croShippingChargedUsd) || 0);
  const cost = Math.max(0, Number(input.croUnitTotalCostUsd) || 0);
  const activeCoupon = Math.min(80, Math.max(5, Number(input.croActiveCouponPct) || 30));
  const rate = input.usdTryRate;
  const feeRatio = 0.2205;

  const visits = Math.max(140, input.projectedNext30dVisits || 280);
  const baseCr = Math.min(10, Math.max(0.6, input.overallConversionRatePct || 2.1));

  const s1Total = Number((p + s).toFixed(2));
  const s1Fees = Number((s1Total * feeRatio).toFixed(2));
  const s1UnitProfit = Number((s1Total - s1Fees - cost).toFixed(2));
  const s1Orders = Math.max(1, Math.round(visits * (baseCr / 100)));
  const s1MonthlyUsd = Number((s1Orders * s1UnitProfit).toFixed(2));

  const computeBreakEvenCr = (
    baseProfitVal: number,
    scenarioProfitVal: number,
    fallbackUnprofitable: number
  ): number => {
    if (scenarioProfitVal <= 0) return fallbackUnprofitable;
    if (baseProfitVal <= 0) return 0;
    return Number((baseCr * (baseProfitVal / scenarioProfitVal)).toFixed(2));
  };

  const s2List = Number((p * 1.08).toFixed(2));
  const s2Disc = Number((s2List * 0.85).toFixed(2));
  const s2Total = Number((s2Disc + s).toFixed(2));
  const s2Fees = Number((s2Total * feeRatio).toFixed(2));
  const s2UnitProfit = Number((s2Total - s2Fees - cost).toFixed(2));
  const s2Cr = Number((baseCr * 1.24).toFixed(2));
  const s2Orders = Math.max(1, Math.round(visits * (s2Cr / 100)));
  const s2MonthlyUsd = Number((s2Orders * s2UnitProfit).toFixed(2));
  const s2BreakEvenCr = computeBreakEvenCr(s1UnitProfit, s2UnitProfit, 99.9);

  const s3List = Number((p + s).toFixed(2));
  const s3Total = s3List;
  const s3Fees = Number((s3Total * feeRatio).toFixed(2));
  const s3UnitProfit = Number((s3Total - s3Fees - cost).toFixed(2));
  const s3Cr = Number((baseCr * 1.28).toFixed(2));
  const s3Orders = Math.max(1, Math.round(visits * (s3Cr / 100)));
  const s3MonthlyUsd = Number((s3Orders * s3UnitProfit).toFixed(2));
  const s3BreakEvenCr = computeBreakEvenCr(s1UnitProfit, s3UnitProfit, baseCr);

  const s4Disc = Number((p * (1 - activeCoupon / 100)).toFixed(2));
  const s4Total = Number((s4Disc + s).toFixed(2));
  const s4Fees = Number((s4Total * feeRatio).toFixed(2));
  const s4UnitProfit = Number((s4Total - s4Fees - cost).toFixed(2));
  const s4Cr = Number((baseCr * (1 + Math.min(0.55, activeCoupon * 0.0125))).toFixed(2));
  const s4Orders = Math.max(1, Math.round(visits * (s4Cr / 100)));
  const s4MonthlyUsd = Number((s4Orders * s4UnitProfit).toFixed(2));
  const s4BreakEvenCr = computeBreakEvenCr(s1UnitProfit, s4UnitProfit, 99.9);

  return [
    {
      scenarioCode: 'PAID_SHIPPING_BASE',
      scenarioTitle: translate('finance.accounting.runtime.escBaseTitle', { p: p.toFixed(0), s: s.toFixed(0) }),
      badgeText: translate('finance.accounting.runtime.escBaseBadge'),
      itemListPriceUsd: p,
      shippingChargedUsd: s,
      couponDiscountPct: 0,
      customerPaysTotalUsd: s1Total,
      etsyFeesUsd: s1Fees,
      unitCostUsd: cost,
      unitNetProfitUsd: s1UnitProfit,
      unitNetProfitTry: Number((s1UnitProfit * rate).toFixed(2)),
      estimatedConversionRatePct: baseCr,
      breakEvenConversionRatePct: baseCr,
      estimatedMonthlyOrders: s1Orders,
      expectedMonthlyNetProfitUsd: s1MonthlyUsd,
      expectedMonthlyNetProfitTry: Number((s1MonthlyUsd * rate).toFixed(2)),
      isRecommended: false,
      strategyNote: translate('finance.accounting.runtime.escBaseNote', { s: s.toFixed(2) })
    },
    {
      scenarioCode: 'SMART_ANCHOR_COUPON_15',
      scenarioTitle: translate('finance.accounting.runtime.escAnchorTitle', { list: s2List.toFixed(2) }),
      badgeText: translate('finance.accounting.runtime.escAnchorBadge'),
      itemListPriceUsd: s2List,
      shippingChargedUsd: s,
      couponDiscountPct: 15,
      customerPaysTotalUsd: s2Total,
      etsyFeesUsd: s2Fees,
      unitCostUsd: cost,
      unitNetProfitUsd: s2UnitProfit,
      unitNetProfitTry: Number((s2UnitProfit * rate).toFixed(2)),
      estimatedConversionRatePct: s2Cr,
      breakEvenConversionRatePct: s2BreakEvenCr,
      estimatedMonthlyOrders: s2Orders,
      expectedMonthlyNetProfitUsd: s2MonthlyUsd,
      expectedMonthlyNetProfitTry: Number((s2MonthlyUsd * rate).toFixed(2)),
      isRecommended: s2MonthlyUsd > s3MonthlyUsd && s2MonthlyUsd > s4MonthlyUsd,
      strategyNote: translate('finance.accounting.runtime.escAnchorNote', { profit: s2UnitProfit.toFixed(2) })
    },
    {
      scenarioCode: 'FREE_SHIPPING_PSYCHOLOGY',
      scenarioTitle: translate('finance.accounting.runtime.escFreeShipTitle', { list: s3List.toFixed(0) }),
      badgeText: translate('finance.accounting.runtime.escFreeShipBadge'),
      itemListPriceUsd: s3List,
      shippingChargedUsd: 0,
      couponDiscountPct: 0,
      customerPaysTotalUsd: s3Total,
      etsyFeesUsd: s3Fees,
      unitCostUsd: cost,
      unitNetProfitUsd: s3UnitProfit,
      unitNetProfitTry: Number((s3UnitProfit * rate).toFixed(2)),
      estimatedConversionRatePct: s3Cr,
      breakEvenConversionRatePct: s3BreakEvenCr,
      estimatedMonthlyOrders: s3Orders,
      expectedMonthlyNetProfitUsd: s3MonthlyUsd,
      expectedMonthlyNetProfitTry: Number((s3MonthlyUsd * rate).toFixed(2)),
      isRecommended: s3MonthlyUsd >= s2MonthlyUsd && s3MonthlyUsd >= s4MonthlyUsd,
      strategyNote: translate('finance.accounting.runtime.escFreeShipNote', { list: s3List.toFixed(2) })
    },
    {
      scenarioCode: 'ACTIVE_COUPON_TEST',
      scenarioTitle: translate('finance.accounting.runtime.escActiveTitle', { coupon: activeCoupon }),
      badgeText:
        s4UnitProfit < input.croTargetMinProfitUsd
          ? translate('finance.accounting.runtime.escActiveBadgeLow')
          : translate('finance.accounting.runtime.escActiveBadgeTest'),
      itemListPriceUsd: p,
      shippingChargedUsd: s,
      couponDiscountPct: activeCoupon,
      customerPaysTotalUsd: s4Total,
      etsyFeesUsd: s4Fees,
      unitCostUsd: cost,
      unitNetProfitUsd: s4UnitProfit,
      unitNetProfitTry: Number((s4UnitProfit * rate).toFixed(2)),
      estimatedConversionRatePct: s4Cr,
      breakEvenConversionRatePct: s4BreakEvenCr,
      estimatedMonthlyOrders: s4Orders,
      expectedMonthlyNetProfitUsd: s4MonthlyUsd,
      expectedMonthlyNetProfitTry: Number((s4MonthlyUsd * rate).toFixed(2)),
      isRecommended: s4MonthlyUsd > s3MonthlyUsd && s4UnitProfit >= input.croTargetMinProfitUsd,
      strategyNote: translate('finance.accounting.runtime.escActiveNote', {
        total: s4Total.toFixed(2),
        fees: s4Fees.toFixed(2),
        preCost: (s4Total - s4Fees).toFixed(2),
        profit: s4UnitProfit.toFixed(2),
        beCr: s4BreakEvenCr.toFixed(2)
      })
    }
  ];
}

export function buildOfferLadderTiers(
  guardrail: AiCouponGuardrailDto,
  trafficFunnel: AiTrafficFunnelSnapshotDto | undefined,
  translate: AccountingTranslateFn
): AiOfferLadderTierDto[] {
  const favCount = Math.max(12, trafficFunnel?.totalFavorites || 24);
  const cartCount = Math.max(6, trafficFunnel?.estimatedAddToCarts || 12);
  const feeRatio = 0.2205;

  const calcUnitNet = (discPct: number, multPrice = 1, multCost = 1) => {
    const rev = guardrail.itemPriceUsd * multPrice * (1 - discPct / 100) + guardrail.shippingChargedUsd;
    return Number((rev * (1 - feeRatio) - guardrail.unitTotalCostUsd * multCost).toFixed(2));
  };

  return [
    {
      tierOrder: 1,
      tierName: translate('finance.accounting.runtime.ladder1Name'),
      targetSegment: translate('finance.accounting.runtime.ladder1Seg', { count: favCount }),
      triggerTiming: translate('finance.accounting.runtime.ladder1Time'),
      couponCode: `FAV${guardrail.recommendedFavCouponPct}`,
      discountSpec: translate('finance.accounting.runtime.ladder1Spec', { pct: guardrail.recommendedFavCouponPct }),
      expectedConversionLiftPct: 14.5,
      unitNetProfitAfterOfferUsd: calcUnitNet(guardrail.recommendedFavCouponPct),
      psychologicalPrinciple: translate('finance.accounting.runtime.ladder1Psych')
    },
    {
      tierOrder: 2,
      tierName: translate('finance.accounting.runtime.ladder2Name'),
      targetSegment: translate('finance.accounting.runtime.ladder2Seg', { count: cartCount }),
      triggerTiming: translate('finance.accounting.runtime.ladder2Time'),
      couponCode: `CART${guardrail.recommendedCartCouponPct}`,
      discountSpec: translate('finance.accounting.runtime.ladder2Spec', { pct: guardrail.recommendedCartCouponPct }),
      expectedConversionLiftPct: 26.8,
      unitNetProfitAfterOfferUsd: calcUnitNet(guardrail.recommendedCartCouponPct),
      psychologicalPrinciple: translate('finance.accounting.runtime.ladder2Psych')
    },
    {
      tierOrder: 3,
      tierName: translate('finance.accounting.runtime.ladder3Name'),
      targetSegment: translate('finance.accounting.runtime.ladder3Seg'),
      triggerTiming: translate('finance.accounting.runtime.ladder3Time'),
      couponCode: `VIP${guardrail.recommendedVipCouponPct}`,
      discountSpec: translate('finance.accounting.runtime.ladder3Spec', { pct: guardrail.recommendedVipCouponPct }),
      expectedConversionLiftPct: 34.0,
      unitNetProfitAfterOfferUsd: calcUnitNet(guardrail.recommendedVipCouponPct, 1.65, 1.35),
      psychologicalPrinciple: translate('finance.accounting.runtime.ladder3Psych')
    }
  ];
}

export function buildEventUrgencyHooks(translate: AccountingTranslateFn): AiEventUrgencyHookDto[] {
  return [
    {
      eventCode: 'Q4_HOLIDAY_RUSH',
      eventTitle: translate('finance.accounting.runtime.hook1Title'),
      targetAudience: translate('finance.accounting.runtime.hook1Audience'),
      urgencyHookText: translate('finance.accounting.runtime.hook1Text'),
      recommendedAction: translate('finance.accounting.runtime.hook1Action')
    },
    {
      eventCode: 'COSPLAY_CONVENTION_SLOT',
      eventTitle: translate('finance.accounting.runtime.hook2Title'),
      targetAudience: translate('finance.accounting.runtime.hook2Audience'),
      urgencyHookText: translate('finance.accounting.runtime.hook2Text'),
      recommendedAction: translate('finance.accounting.runtime.hook2Action')
    }
  ];
}

export function resolveListingEngagementForTitle(
  shopListings: ShopListingItemDto[],
  productTitle: string,
  currentOrders: number
): { views: number; visits: number; favorites: number; carts: number; conversionPct: number } {
  const needle = (productTitle || '').trim().toLowerCase();
  let matchedViews = 0;
  let matchedFavs = 0;

  if (needle && shopListings.length > 0) {
    for (const l of shopListings) {
      const lt = (l.title || '').trim().toLowerCase();
      if (!lt) continue;
      if (
        lt === needle ||
        lt.includes(needle.slice(0, Math.min(22, needle.length))) ||
        needle.includes(lt.slice(0, Math.min(22, lt.length)))
      ) {
        matchedViews = Math.max(matchedViews, l.views || 0);
        matchedFavs = Math.max(matchedFavs, l.numFavorers || l.favorites || 0);
      }
    }
  }

  const views = matchedViews > 0 ? matchedViews : Math.max(45, currentOrders * 52);
  const visits = Math.max(currentOrders, Math.round(views * 0.62));
  const favorites = matchedFavs > 0 ? matchedFavs : Math.max(currentOrders * 2, Math.round(views * 0.085));
  const carts = Math.max(currentOrders, Math.round(favorites * 0.42 + currentOrders * 1.65));
  const conversionPct = visits > 0 ? Number(((currentOrders / visits) * 100).toFixed(2)) : 0;

  return { views, visits, favorites, carts, conversionPct };
}

export function buildLocalTrafficFunnel(input: {
  periodDays: number;
  estimatedOrders: number;
  activeOrders: number;
  orders: OrderFinancialRow[];
  shopListings: ShopListingItemDto[];
  innerAdsUsd: number;
  offsiteAdsUsd: number;
  currentLocale: string;
  translate: AccountingTranslateFn;
}): AiTrafficFunnelSnapshotDto {
  const { activeOrders, shopListings, orders, innerAdsUsd, offsiteAdsUsd, currentLocale, translate, periodDays, estimatedOrders } =
    input;
  const listingViewsSum = shopListings.reduce((s, l) => s + (l.views || 0), 0);
  const listingFavsSum = shopListings.reduce((s, l) => s + (l.numFavorers || l.favorites || 0), 0);
  const activeListingCount =
    shopListings.length > 0
      ? shopListings.length
      : Math.max(1, new Set(orders.map(o => (o.productTitle || '').trim()).filter(Boolean)).size);

  const adEstimatedClicks =
    innerAdsUsd + offsiteAdsUsd > 0 ? Math.round(innerAdsUsd / 0.28 + offsiteAdsUsd / 0.45) : 0;

  const totalViews =
    listingViewsSum > 0
      ? listingViewsSum
      : Math.max(180, activeOrders * 58 + adEstimatedClicks * 2 + activeListingCount * 34);
  const estimatedVisits = Math.max(activeOrders > 0 ? activeOrders : 25, Math.round(totalViews * 0.62));
  const totalFavorites =
    listingFavsSum > 0 ? listingFavsSum : Math.max(activeOrders * 2, Math.round(totalViews * 0.082));
  const estimatedCarts = Math.max(activeOrders, Math.round(totalFavorites * 0.44 + activeOrders * 1.75));

  const viewToVisitPct = totalViews > 0 ? Number(((estimatedVisits / totalViews) * 100).toFixed(1)) : 62.0;
  const favToViewPct = totalViews > 0 ? Number(((totalFavorites / totalViews) * 100).toFixed(2)) : 0;
  const cartToVisitPct = estimatedVisits > 0 ? Number(((estimatedCarts / estimatedVisits) * 100).toFixed(2)) : 0;
  const cartToOrderPct = estimatedCarts > 0 ? Number(((activeOrders / estimatedCarts) * 100).toFixed(1)) : 0;
  const overallCrPct = estimatedVisits > 0 ? Number(((activeOrders / estimatedVisits) * 100).toFixed(2)) : 0;

  const scale30 = (30 / Math.min(365, Math.max(7, periodDays))) * 1.12;
  const projViews = Math.max(
    totalViews > 0 ? Math.round(totalViews * Math.min(1.35, scale30)) : 250,
    estimatedOrders * 54
  );
  const projVisits = Math.max(estimatedOrders, Math.round(projViews * 0.62));
  const projFavs = Math.max(estimatedOrders * 2, Math.round(projViews * Math.max(0.065, favToViewPct / 100)));
  const projCarts = Math.max(estimatedOrders, Math.round(projFavs * 0.45 + estimatedOrders * 1.6));

  let bottleneckStage = translate('finance.accounting.runtime.bnCheckout');
  let diagnosis = '';
  if (favToViewPct < 5.0) {
    bottleneckStage = translate('finance.accounting.runtime.bnFav');
    diagnosis = translate('finance.accounting.runtime.bnFavDiag', {
      views: totalViews.toLocaleString(currentLocale),
      favs: totalFavorites.toLocaleString(currentLocale),
      pct: favToViewPct.toFixed(1)
    });
  } else if (cartToOrderPct < 38.0) {
    bottleneckStage = translate('finance.accounting.runtime.bnCart');
    diagnosis = translate('finance.accounting.runtime.bnCartDiag', {
      favs: totalFavorites.toLocaleString(currentLocale),
      carts: estimatedCarts.toLocaleString(currentLocale),
      pct: cartToOrderPct.toFixed(1),
      extra: Math.max(2, Math.round((estimatedCarts - activeOrders) * 0.18))
    });
  } else {
    bottleneckStage = translate('finance.accounting.runtime.bnTop');
    diagnosis = translate('finance.accounting.runtime.bnTopDiag', {
      cr: overallCrPct.toFixed(2),
      cartCr: cartToOrderPct.toFixed(1),
      views: projViews.toLocaleString(currentLocale),
      carts: projCarts.toLocaleString(currentLocale),
      orders: estimatedOrders
    });
  }

  return {
    activeListingCount,
    totalViews,
    estimatedUniqueVisits: estimatedVisits,
    totalFavorites,
    estimatedAddToCarts: estimatedCarts,
    realizedOrders: activeOrders,
    viewToVisitRatePct: viewToVisitPct,
    favoriteToViewRatePct: favToViewPct,
    addToCartRatePct: cartToVisitPct,
    cartToOrderConversionPct: cartToOrderPct,
    overallConversionRatePct: overallCrPct,
    projectedNext30dViews: projViews,
    projectedNext30dVisits: projVisits,
    projectedNext30dFavorites: projFavs,
    projectedNext30dCarts: projCarts,
    funnelBottleneckStage: bottleneckStage,
    funnelAiDiagnosis: diagnosis
  };
}

export function buildLocalProductForecasts(input: {
  periodDays: number;
  orders: OrderFinancialRow[];
  shopListings: ShopListingItemDto[];
  translate: AccountingTranslateFn;
}): AiProductForecastItemDto[] {
  const { periodDays, orders, shopListings, translate } = input;
  const active = orders.filter(
    o => o.orderStatus !== 'canceled' && o.orderStatus !== 'refunded' && o.costNotes !== 'cross_period_refund'
  );
  const map = new Map<string, { title: string; count: number; revenueUsd: number; profitUsd: number }>();

  for (const o of active) {
    const key = (o.productTitle || '').trim();
    if (!key) continue;
    const cur = map.get(key) || { title: key, count: 0, revenueUsd: 0, profitUsd: 0 };
    cur.count += o.quantity || 1;
    cur.revenueUsd += o.grandTotalUsd || 0;
    cur.profitUsd += o.netProfitUsd || 0;
    map.set(key, cur);
  }

  if (map.size === 0 && shopListings.length > 0) {
    for (const l of [...shopListings]
      .sort((a, b) => (b.views || 0) + (b.numFavorers || 0) * 5 - ((a.views || 0) + (a.numFavorers || 0) * 5))
      .slice(0, 5)) {
      const title = (l.title || '').trim();
      if (!title) continue;
      map.set(title, { title, count: 0, revenueUsd: 0, profitUsd: 0 });
    }
  }

  const scale30 = (30 / Math.min(365, Math.max(7, periodDays))) * 1.12;
  return Array.from(map.values())
    .sort((a, b) => b.profitUsd - a.profitUsd || b.revenueUsd - a.revenueUsd)
    .slice(0, 5)
    .map(item => {
      const rev = Number(item.revenueUsd.toFixed(2));
      const prof = Number(item.profitUsd.toFixed(2));
      const mrg = rev > 0 ? Number(((prof / rev) * 100).toFixed(1)) : 32.0;
      const eng = resolveListingEngagementForTitle(shopListings, item.title, item.count);
      const favDrivenOrders = eng.favorites >= 8 ? Math.max(1, Math.round(eng.favorites * 0.08)) : 1;
      const projOrders = item.count > 0 ? Math.max(1, Math.round(item.count * scale30)) : favDrivenOrders;
      const estUnitPrice = item.count > 0 && rev > 0 ? rev / item.count : 42.0;
      const projRev = item.count > 0 ? Number((rev * scale30).toFixed(2)) : Number((projOrders * estUnitPrice).toFixed(2));
      const projProf = item.count > 0 ? Number((prof * scale30).toFixed(2)) : Number((projRev * 0.32).toFixed(2));
      const tag =
        mrg >= 35
          ? translate('finance.accounting.runtime.tagStar')
          : eng.favorites >= 15 && item.count <= 1
            ? translate('finance.accounting.runtime.tagHighFav')
            : mrg >= 15
              ? translate('finance.accounting.runtime.tagBalanced')
              : translate('finance.accounting.runtime.tagOptimize');
      const rec =
        eng.favorites >= 12 && eng.conversionPct < 2.5
          ? translate('finance.accounting.runtime.recFav', {
              views: eng.views,
              favs: eng.favorites,
              cr: eng.conversionPct.toFixed(1),
              carts: eng.carts
            })
          : mrg >= 35
            ? translate('finance.accounting.runtime.recStar', { views: eng.views, favs: eng.favorites })
            : mrg >= 15
              ? translate('finance.accounting.runtime.recBalanced', { favs: eng.favorites, carts: eng.carts })
              : translate('finance.accounting.runtime.recLowMargin');
      const visitsSafe = Math.max(1, eng.visits);
      const favRate = eng.favorites / visitsSafe;
      const cartRate = eng.carts / visitsSafe;
      const convRate = item.count / visitsSafe;
      const rawIntent = favRate * 100 * 3.0 + cartRate * 100 * 5.0 + convRate * 100 * 6.0;
      const intentScore = Math.min(98, Math.max(15, Math.round(rawIntent)));

      const unitPrice = Math.max(12, estUnitPrice);
      const shipCharge = 10.0;
      const estCost = Number(Math.max(8, unitPrice * 0.3).toFixed(2));
      const targetMinProfit = Number(Math.max(4, unitPrice * 0.14).toFixed(2));
      const maxDiscStd = unitPrice * 0.7795 + shipCharge * 0.7795 - estCost - targetMinProfit;
      const maxDiscOffsite = unitPrice * 0.6295 + shipCharge * 0.6295 - estCost - targetMinProfit;
      const cMaxStd = Math.max(0, Math.min(50, Number(((maxDiscStd / unitPrice) * 100).toFixed(1))));
      const cMaxOffsite = Math.max(0, Math.min(40, Number(((maxDiscOffsite / unitPrice) * 100).toFixed(1))));
      const recFav = Math.min(10, Math.max(5, Math.round(cMaxOffsite * 0.45)));
      const recCart = Math.min(15, Math.max(recFav + 3, Math.round(cMaxOffsite * 0.7)));

      const funnelLeakStage =
        eng.favorites >= 10 && item.count === 0
          ? translate('finance.accounting.runtime.leakShipping')
          : eng.carts >= 3 && item.count <= 1
            ? translate('finance.accounting.runtime.leakCheckout')
            : eng.views < 80
              ? translate('finance.accounting.runtime.leakSeo')
              : translate('finance.accounting.runtime.leakBalanced');

      return {
        productTitle: item.title,
        currentOrders: item.count,
        currentRevenueUsd: rev,
        currentProfitUsd: prof,
        currentMarginPct: mrg,
        projectedNext30dOrders: projOrders,
        projectedNext30dRevenueUsd: projRev,
        projectedNext30dProfitUsd: projProf,
        views: eng.views,
        visits: eng.visits,
        favorites: eng.favorites,
        estimatedCarts: eng.carts,
        conversionRatePct: eng.conversionPct,
        intentScore,
        funnelLeakStage,
        maxSafeCouponPct: cMaxStd,
        maxSafeCouponWithOffsiteAdsPct: cMaxOffsite,
        recommendedFavCouponPct: recFav,
        recommendedCartCouponPct: recCart,
        offerLadderSummary: translate('finance.accounting.runtime.offerLadderFmt', { fav: recFav, cart: recCart }),
        upsellBundleSuggestion: translate('finance.accounting.runtime.upsellFmt', {
          price: Math.round(unitPrice * 1.45)
        }),
        aiStrategyTag: tag,
        aiRecommendation: rec
      };
    });
}

export function buildLocalHorizons(input: {
  expectedGrossUsd: number;
  estimatedOrders: number;
  rate: number;
  grossSalesUsd: number;
  etsyFeesUsd: number;
  innerAdsUsd: number;
  offsiteAdsUsd: number;
  productCostsUsd: number;
  funnel?: AiTrafficFunnelSnapshotDto;
  translate: AccountingTranslateFn;
}): AiForecastHorizonItemDto[] {
  const { expectedGrossUsd, estimatedOrders, rate, grossSalesUsd, etsyFeesUsd, innerAdsUsd, offsiteAdsUsd, productCostsUsd, funnel, translate } =
    input;
  const specs = [
    { code: '30d', title: translate('finance.accounting.runtime.hz30d'), days: 30, mult: 1.0, growth: 12.0 },
    { code: '60d', title: translate('finance.accounting.runtime.hz60d'), days: 60, mult: 2.08, growth: 16.5 },
    { code: '90d', title: translate('finance.accounting.runtime.hz90d'), days: 90, mult: 3.24, growth: 21.8 },
    { code: '180d', title: translate('finance.accounting.runtime.hz180d'), days: 180, mult: 6.85, growth: 34.0 }
  ];
  const feeRatio =
    grossSalesUsd > 0 ? Math.min(0.4, Math.max(0.14, (etsyFeesUsd + innerAdsUsd + offsiteAdsUsd) / grossSalesUsd)) : 0.22;
  const costRatio =
    grossSalesUsd > 0 && productCostsUsd > 0 ? Math.min(0.55, Math.max(0.15, productCostsUsd / grossSalesUsd)) : 0.32;

  const base30Views = funnel?.projectedNext30dViews || Math.max(240, estimatedOrders * 55);
  const base30Visits = funnel?.projectedNext30dVisits || Math.max(150, Math.round(base30Views * 0.62));
  const base30Favs = funnel?.projectedNext30dFavorites || Math.max(20, Math.round(base30Views * 0.082));
  const base30Carts = funnel?.projectedNext30dCarts || Math.max(estimatedOrders * 2, Math.round(base30Favs * 0.45));

  return specs.map(s => {
    const grossUsd = Number((expectedGrossUsd * s.mult).toFixed(2));
    const grossTry = Number((grossUsd * rate).toFixed(2));
    const feesAdsUsd = Number((grossUsd * feeRatio).toFixed(2));
    const costsUsd = Number((grossUsd * costRatio).toFixed(2));
    const netProfitUsd = Number((grossUsd - feesAdsUsd - costsUsd).toFixed(2));
    const netProfitTry = Number((netProfitUsd * rate).toFixed(2));
    const rowMarginPct = grossUsd > 0 ? Number(((netProfitUsd / grossUsd) * 100).toFixed(1)) : 0;
    const orders = estimatedOrders > 0 ? Math.max(1, Math.round(estimatedOrders * s.mult)) : 0;
    const netEtsyPayoutTry = Number(((grossUsd - feesAdsUsd) * rate).toFixed(2));
    const reserveHoldRatio = s.days <= 30 ? 0.25 : s.days <= 60 ? 0.1 : 0.0;
    const estReserveReleaseTry = s.days >= 60 ? Number((netEtsyPayoutTry * 0.22).toFixed(2)) : 0;
    const estBankPayoutTry = Number((netEtsyPayoutTry * (1 - reserveHoldRatio)).toFixed(2));

    return {
      horizonCode: s.code,
      horizonTitle: s.title,
      days: s.days,
      expectedGrossUsd: grossUsd,
      expectedGrossTry: grossTry,
      expectedFeesAndAdsUsd: feesAdsUsd,
      expectedCostsUsd: costsUsd,
      expectedNetProfitUsd: netProfitUsd,
      expectedNetProfitTry: netProfitTry,
      expectedMarginPct: rowMarginPct,
      estimatedOrders: orders,
      growthRatePct: grossUsd > 0 ? s.growth : 0,
      estimatedBankPayoutTry: estBankPayoutTry,
      estimatedReserveReleaseTry: estReserveReleaseTry,
      projectedViews: Math.round(base30Views * s.mult),
      projectedVisits: Math.round(base30Visits * s.mult),
      projectedFavorites: Math.round(base30Favs * s.mult),
      projectedAddToCarts: Math.round(base30Carts * s.mult)
    };
  });
}

export function buildLocalScenarios(input: {
  expectedGrossUsd: number;
  expectedNetProfitUsd: number;
  expectedMarginPct: number;
  estimatedOrders: number;
  rate: number;
  translate: AccountingTranslateFn;
}): AiForecastScenarioItemDto[] {
  const { expectedGrossUsd, expectedNetProfitUsd, expectedMarginPct, estimatedOrders, rate, translate } = input;
  const marginRatio = Math.max(-0.5, Math.min(0.85, expectedMarginPct / 100));
  const pessGrossUsd = Number((expectedGrossUsd * 0.82).toFixed(2));
  const pessMargin = expectedGrossUsd > 0 ? Number(((marginRatio - 0.06) * 100).toFixed(1)) : 0;
  const pessProfitUsd = Number((pessGrossUsd * (pessMargin / 100)).toFixed(2));

  const baseGrossUsd = expectedGrossUsd;
  const baseMargin = expectedGrossUsd > 0 ? Number(expectedMarginPct.toFixed(1)) : 0;
  const baseProfitUsd = expectedGrossUsd > 0 ? Number(expectedNetProfitUsd.toFixed(2)) : 0;

  const optGrossUsd = Number((expectedGrossUsd * 1.28).toFixed(2));
  const optMargin = expectedGrossUsd > 0 ? Math.min(75, Number(((marginRatio + 0.05) * 100).toFixed(1))) : 0;
  const optProfitUsd = Number((optGrossUsd * (optMargin / 100)).toFixed(2));

  return [
    {
      scenarioCode: 'pessimistic',
      scenarioTitle: translate('finance.accounting.runtime.scPessTitle'),
      badgeText: translate('finance.accounting.runtime.scPessBadge'),
      expectedGrossUsd: pessGrossUsd,
      expectedGrossTry: Number((pessGrossUsd * rate).toFixed(2)),
      expectedNetProfitUsd: pessProfitUsd,
      expectedNetProfitTry: Number((pessProfitUsd * rate).toFixed(2)),
      expectedMarginPct: pessMargin,
      estimatedOrders: estimatedOrders > 0 ? Math.max(1, Math.round(estimatedOrders * 0.82)) : 0,
      keyDriverSummary: translate('finance.accounting.runtime.scPessDesc')
    },
    {
      scenarioCode: 'baseline',
      scenarioTitle: translate('finance.accounting.runtime.scBaseTitle'),
      badgeText: translate('finance.accounting.runtime.scBaseBadge'),
      expectedGrossUsd: baseGrossUsd,
      expectedGrossTry: Number((baseGrossUsd * rate).toFixed(2)),
      expectedNetProfitUsd: baseProfitUsd,
      expectedNetProfitTry: Number((baseProfitUsd * rate).toFixed(2)),
      expectedMarginPct: baseMargin,
      estimatedOrders,
      keyDriverSummary: translate('finance.accounting.runtime.scBaseDesc')
    },
    {
      scenarioCode: 'optimistic',
      scenarioTitle: translate('finance.accounting.runtime.scOptTitle'),
      badgeText: translate('finance.accounting.runtime.scOptBadge'),
      expectedGrossUsd: optGrossUsd,
      expectedGrossTry: Number((optGrossUsd * rate).toFixed(2)),
      expectedNetProfitUsd: optProfitUsd,
      expectedNetProfitTry: Number((optProfitUsd * rate).toFixed(2)),
      expectedMarginPct: optMargin,
      estimatedOrders: estimatedOrders > 0 ? Math.max(1, Math.round(estimatedOrders * 1.25)) : 0,
      keyDriverSummary: translate('finance.accounting.runtime.scOptDesc')
    }
  ];
}
