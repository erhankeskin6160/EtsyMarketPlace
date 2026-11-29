namespace EtsyMarketPlace.Application.Orders;

using System;
using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Domain.Orders;

/// <summary>
/// Sipariş Kargo Stüdyosu için sipariş bazlı gerçek Etsy kesinti ve net hakediş kırılımını hesaplar.
/// Öncelik: canlı Etsy ödeme defteri (ledger-entries) eşleşmesi; defterde henüz yoksa
/// EtsyLiveDashboardCalculator parite formülü (receipt_formula) kullanılır.
/// </summary>
public static class EtsyOrderFeeBreakdownPolicy
{
    public static Dictionary<long, List<EtsyLedgerEntryDetail>> IndexLedgerByReference(
        IReadOnlyList<EtsyLedgerEntryDetail>? entries)
    {
        var map = new Dictionary<long, List<EtsyLedgerEntryDetail>>();
        if (entries == null || entries.Count == 0)
        {
            return map;
        }

        foreach (var entry in entries)
        {
            if (entry.ReferenceId <= 0) continue;
            if (!map.TryGetValue(entry.ReferenceId, out var list))
            {
                list = new List<EtsyLedgerEntryDetail>();
                map[entry.ReferenceId] = list;
            }
            list.Add(entry);
        }

        return map;
    }

    public static void ApplyFeeBreakdown(
        EtsyOrderFulfillmentItem item,
        EtsyFulfillmentReceipt receipt,
        IReadOnlyDictionary<long, List<EtsyLedgerEntryDetail>>? ledgerByReference = null)
    {
        if (item == null || receipt == null) return;

        var total = item.TotalPrice > 0m ? item.TotalPrice : receipt.TotalPrice;
        var subtotal = receipt.Subtotal;
        var shippingCost = receipt.ShippingCost;
        var discountAmt = receipt.DiscountAmt;
        var tax = receipt.TaxCost;

        if (subtotal <= 0m && total > 0m)
        {
            subtotal = Math.Max(0m, total - shippingCost - tax + discountAmt);
        }

        item.SubtotalUsd = Math.Round(subtotal, 2);
        item.CustomerShippingUsd = Math.Round(shippingCost, 2);
        item.DiscountAmtUsd = Math.Round(discountAmt, 2);
        item.TaxUsd = Math.Round(tax, 2);

        if (total <= 0m)
        {
            item.EtsyTotalDeductionUsd = 0m;
            item.EtsyNetPayoutUsd = 0m;
            item.FeeSource = "receipt_formula";
            return;
        }

        var matchedEntries = CollectMatchedLedgerEntries(receipt, ledgerByReference);
        if (matchedEntries.Count > 0 && TryApplyFromLedger(item, total, tax, matchedEntries))
        {
            return;
        }

        ApplyFromReceiptFormula(item, total, subtotal, shippingCost, tax, receipt.IsFromOffsiteAds, matchedEntries);
    }

    private static List<EtsyLedgerEntryDetail> CollectMatchedLedgerEntries(
        EtsyFulfillmentReceipt receipt,
        IReadOnlyDictionary<long, List<EtsyLedgerEntryDetail>>? ledgerByReference)
    {
        var result = new List<EtsyLedgerEntryDetail>();
        if (ledgerByReference == null || ledgerByReference.Count == 0)
        {
            return result;
        }

        var seenEntryIds = new HashSet<long>();
        void AddFromRef(long refId)
        {
            if (refId <= 0 || !ledgerByReference.TryGetValue(refId, out var list)) return;
            foreach (var entry in list)
            {
                if (entry.EntryId > 0 && !seenEntryIds.Add(entry.EntryId)) continue;
                result.Add(entry);
            }
        }

        AddFromRef(receipt.ReceiptId);
        foreach (var line in receipt.Lines)
        {
            AddFromRef(line.TransactionId);
        }

        return result;
    }

    private static bool TryApplyFromLedger(
        EtsyOrderFulfillmentItem item,
        decimal total,
        decimal receiptTax,
        List<EtsyLedgerEntryDetail> entries)
    {
        decimal txFee = 0m;
        decimal payFee = 0m;
        decimal regFee = 0m;
        decimal listFee = 0m;
        decimal vatOnFees = 0m;
        decimal offsiteFee = 0m;
        decimal otherFee = 0m;
        decimal buyerTaxFromLedger = 0m;
        decimal saleCredit = 0m;
        bool hasAnyFee = false;

        foreach (var e in entries)
        {
            if (e.Type == "sale" && e.Amount > 0m)
            {
                saleCredit += e.Amount;
                continue;
            }

            if (e.Type == "deposit" || e.Type == "refund" || e.Amount >= 0m)
            {
                continue;
            }

            hasAnyFee = true;
            var absAmt = Math.Abs(e.Amount);
            var raw = (e.RawType ?? string.Empty).ToLowerInvariant();
            var desc = (e.Description ?? string.Empty).ToLowerInvariant();

            switch (e.Type)
            {
                case "transaction_fee":
                    txFee += absAmt;
                    break;
                case "shipping":
                    if (raw.Contains("transaction") || desc.Contains("shipping transaction"))
                        txFee += absAmt;
                    else
                        otherFee += absAmt;
                    break;
                case "payment_processing":
                    payFee += absAmt;
                    break;
                case "listing_fee":
                    listFee += absAmt;
                    break;
                case "offsite_ads":
                    offsiteFee += absAmt;
                    break;
                case "etsy_tax_fee":
                    if (raw.Contains("regulatory") || desc.Contains("regulatory") || desc.Contains("operating"))
                        regFee += absAmt;
                    else if (raw.Contains("sales_tax") || desc.Contains("sales tax") || desc.Contains("buyer") || desc.Contains("remitted"))
                        buyerTaxFromLedger += absAmt;
                    else
                        vatOnFees += absAmt;
                    break;
                default:
                    otherFee += absAmt;
                    break;
            }
        }

        // Etsy defterinde payment_processing_fee genellikle payment_id ile anahtarlandığından
        // yalnızca receipt_id/transaction_id eşleşmesinde payFee == 0 kalabilir.
        // Eksik/kısmi defter eşleşmesini asla "tam defter" diye sunma; USD parite formülüne (defter offsite/listing katkısıyla) düş.
        if (!hasAnyFee || payFee <= 0m)
        {
            return false;
        }

        // Alıcı tarafından ödenen satış vergisi (Tax paid by buyer) Etsy defterinde ayrı negatif satır olarak gelmeyebilir;
        // satıcı komisyon KDV'si (vatOnFees) ile karıştırılmadan her zaman doğru tutarla kesintiye eklenir.
        decimal buyerTax = 0m;
        if (buyerTaxFromLedger > 0m)
        {
            buyerTax = buyerTaxFromLedger;
        }
        else if (saleCredit > 0m && saleCredit < total && receiptTax > 0m)
        {
            var diff = total - saleCredit;
            buyerTax = (diff > 0m && diff <= receiptTax + 0.10m) ? diff : receiptTax;
        }
        else if (receiptTax > 0m)
        {
            buyerTax = receiptTax;
        }

        var roundedBuyerTax = Math.Round(buyerTax, 2);
        var roundedVatOnFees = Math.Round(vatOnFees, 2);
        var totalDeduction = Math.Round(txFee + payFee + regFee + listFee + offsiteFee + roundedVatOnFees + otherFee + roundedBuyerTax, 2);

        item.TransactionFeeUsd = Math.Round(txFee, 2);
        item.PaymentFeeUsd = Math.Round(payFee, 2);
        item.RegulatoryFeeUsd = Math.Round(regFee, 2);
        item.ListingFeeUsd = Math.Round(listFee, 2);
        item.VatOnFeesUsd = roundedVatOnFees;
        item.OffsiteAdFeeUsd = Math.Round(offsiteFee, 2);
        item.TaxUsd = roundedBuyerTax;
        item.EtsyTotalDeductionUsd = totalDeduction;
        item.EtsyNetPayoutUsd = Math.Round(Math.Max(0m, total - totalDeduction), 2);
        item.FeeSource = "ledger";
        return true;
    }

    private static void ApplyFromReceiptFormula(
        EtsyOrderFulfillmentItem item,
        decimal total,
        decimal subtotal,
        decimal shippingCost,
        decimal tax,
        bool isFromOffsiteAds,
        List<EtsyLedgerEntryDetail>? partialLedgerEntries = null)
    {
        var feeBase = subtotal > 0m
            ? (subtotal + shippingCost)
            : Math.Max(0m, total - tax);

        var transactionFee = Math.Round(feeBase * 0.065m, 2);
        var paymentFee = Math.Round(total * 0.065m, 2) + 0.14m;
        var regulatoryFee = Math.Round(feeBase * 0.0167m, 2);
        var listingFee = 0m;
        var ledgerOffsiteFee = 0m;

        if (partialLedgerEntries is { Count: > 0 })
        {
            foreach (var e in partialLedgerEntries)
            {
                if (e.Amount >= 0m) continue;
                if (e.Type == "offsite_ads") ledgerOffsiteFee += Math.Abs(e.Amount);
                else if (e.Type == "listing_fee") listingFee += Math.Abs(e.Amount);
            }
        }

        var offsiteAdFee = ledgerOffsiteFee > 0m
            ? Math.Round(ledgerOffsiteFee, 2)
            : (isFromOffsiteAds ? Math.Round(feeBase * 0.15m, 2) : 0m);
        listingFee = Math.Round(listingFee, 2);
        var totalDeduction = Math.Round(transactionFee + paymentFee + regulatoryFee + listingFee + tax + offsiteAdFee, 2);

        item.TransactionFeeUsd = transactionFee;
        item.PaymentFeeUsd = paymentFee;
        item.RegulatoryFeeUsd = regulatoryFee;
        item.ListingFeeUsd = listingFee;
        item.VatOnFeesUsd = 0m;
        item.OffsiteAdFeeUsd = offsiteAdFee;
        item.TaxUsd = Math.Round(tax, 2);
        item.EtsyTotalDeductionUsd = totalDeduction;
        item.EtsyNetPayoutUsd = Math.Round(Math.Max(0m, total - totalDeduction), 2);
        item.FeeSource = "receipt_formula";
    }
}
