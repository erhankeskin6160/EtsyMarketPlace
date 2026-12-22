export interface OrderItem {
  id: string;
  title: string;
  quantity: number;
  price: number;
  imageUrl?: string;
  sku?: string;
  variations?: string[];
}

export interface PackageSpecs {
  widthCm: number;
  lengthCm: number;
  heightCm: number;
  weightKg: number;
  desi: number;
}

export interface CarrierQuote {
  quoteId?: string;
  carrierKey: 'aras' | 'shipentegra' | 'navlungo' | 'shiptomore';
  carrierName: string;
  serviceType: string;
  serviceCode?: string;
  subCarrier?: string;
  logoUrl?: string;
  estimatedDays: string;
  priceUsd: number;
  priceTry: number;
  isRecommended: boolean;
  isLowestPrice?: boolean;
  isLive?: boolean;
  quoteSourceBadge?: 'Tahmini tarife' | 'Canlı teklif' | '🟢 Canlı API Teklifi' | string;
  notes?: string;

  // ── Taşıyıcıya Özgü Gerçek API Alanları ──
  hasDetailedBreakdown?: boolean;
  billableWeightKg?: number;
  unDiscountedPriceUsd?: number;
  discountRatePercent?: number;

  // ── Navlun Kırılımı (Freight Breakdown — ShipEntegra) ──
  baseCargoPriceUsd?: number;
  fuelCostUsd?: number;
  fuelMultiplierPercent?: number;
  additionalFeeUsd?: number;
  additionalFeeDescription?: string;
  discountedFreightUsd?: number;
  pricingTemplate?: string;
  returnPolicyNote?: string;
  insuranceNote?: string;

  // ── Hızlı Gümrük Ödemesi (DDP Customs Breakdown) ──
  hasCustomsBreakdown?: boolean;
  customsSourceBadge?: string;
  carrierProcessingFeeLabel?: string;
  carrierProcessingFeeListUsd?: number;
  declaredValueUsd?: number;
  hsCode?: string;
  generalDutyUsd?: number;
  generalDutyRatePercent?: number;
  additionalDutyUsd?: number;
  additionalDutyRatePercent?: number;
  additionalDutyHtsCode?: string;
  taxAndDutySubtotalUsd?: number;
  carrierProcessingFeeUsd?: number;
  fastCustomsPaymentUsd?: number;
  fastCustomsPaymentTry?: number;

  // ── Genel Toplamlar (Freight + Fast Customs DDP) ──
  grandTotalUsd?: number;
  grandTotalTry?: number;
  discountedGrandTotalUsd?: number;
}

export interface CarrierAccountSession {
  id: 'aras' | 'shipentegra' | 'navlungo' | 'shiptomore';
  name: string;
  logoUrl: string;
  isConnected: boolean;
  statusLabel: string;
  autoLabel: string;
  portalUrl: string;
  tokenOrKey?: string;
  clientSecret?: string;
  apiKey?: string;
  apiSecret?: string;
  email?: string;
  password?: string;
  lastUpdated?: string;
  expiresAtUtc?: string;
  notes?: string;
}

export interface GtipCodeItem {
  code: string;
  description: string;
  category?: string;
}

export interface OrderFulfillmentItem {
  orderId: string;
  orderNumber: string;
  buyerName: string;
  buyerEmail?: string;
  phone?: string;
  streetAddress?: string;
  secondAddress?: string;
  city?: string;
  state?: string;
  postalCode?: string;
  country: string;
  countryCode: string;
  rawAddressText?: string;
  formattedAddress?: string;
  addressSnippet?: string;
  hasAddress?: boolean;
  isAddressMissing?: boolean;
  addressWarning?: string;
  iossNumber?: string;
  isVatCollected?: boolean;
  exportType?: string;
  orderDate: string;
  status: 'unfulfilled' | 'shipped' | 'delivered' | 'canceled';
  currency: string;
  totalAmount: number;
  productCost: number;
  shippingCost: number;
  packagingCost?: number;
  isCostMissing: boolean;
  netProfit: number;
  profitMarginPercent: number;
  subtotalUsd?: number;
  customerShippingUsd?: number;
  discountAmtUsd?: number;
  taxUsd?: number;
  transactionFeeUsd?: number;
  paymentFeeUsd?: number;
  regulatoryFeeUsd?: number;
  listingFeeUsd?: number;
  vatOnFeesUsd?: number;
  offsiteAdFeeUsd?: number;
  etsyTotalDeductionUsd?: number;
  etsyNetPayoutUsd?: number;
  feeSource?: 'ledger' | 'receipt_formula' | string;
  packageSpecs: PackageSpecs;
  gtipCode?: string;
  gtipDescription?: string;
  invoicedWeightKg?: number;
  items: OrderItem[];
  selectedCarrier?: string;
  carrierServiceName?: string;
  carrier?: string;
  trackingCode?: string;
  trackingNumber?: string;
  barcodeNumber?: string;
  countryName?: string;
  labelUrl?: string;
  labelBase64?: string;
  shippedAt?: string;
}
