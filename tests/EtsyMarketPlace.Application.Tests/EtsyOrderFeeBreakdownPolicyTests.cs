namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Domain.Orders;
using Xunit;

public sealed class EtsyOrderFeeBreakdownPolicyTests
{
    private static EtsyFulfillmentReceipt CreateSampleReceipt(bool isOffsiteAds = false)
    {
        return new EtsyFulfillmentReceipt(
            ReceiptId: 4252081777L,
            BuyerName: "Heidi McCarthy",
            BuyerEmail: "heidi@example.com",
            Phone: "+15551234567",
            StreetAddress: "123 Main St",
            SecondAddress: "",
            City: "Austin",
            State: "TX",
            PostalCode: "78701",
            CountryCode: "US",
            CountryName: "United States",
            IossNumber: "",
            TotalPrice: 84.53m,
            Currency: "USD",
            CreatedAt: DateTimeOffset.UtcNow,
            WasShipped: false,
            TrackingCodes: Array.Empty<string>(),
            Lines: new[]
            {
                new EtsyFulfillmentLine(1001L, "Lucky Christmas Reindeer", 1, 80.00m, TransactionId: 9001L)
            },
            Subtotal: 64.00m,
            ShippingCost: 15.00m,
            DiscountAmt: 16.00m,
            TaxCost: 5.53m,
            IsFromOffsiteAds: isOffsiteAds);
    }

    [Fact]
    public void ApplyFeeBreakdown_UsesReceiptParityFormula_WhenLedgerIsEmpty()
    {
        var receipt = CreateSampleReceipt();
        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);

        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, ledgerByReference: null);

        Assert.Equal("receipt_formula", item.FeeSource);
        Assert.Equal(5.14m, item.TransactionFeeUsd); // (64 + 15) * 0.065 = 5.135 -> 5.14
        Assert.Equal(5.63m, item.PaymentFeeUsd);     // 84.53 * 0.065 + 0.14 = 5.63
        Assert.Equal(1.32m, item.RegulatoryFeeUsd);  // 79 * 0.0167 = 1.32
        Assert.Equal(5.53m, item.TaxUsd);
        Assert.Equal(17.62m, item.EtsyTotalDeductionUsd);
        Assert.Equal(66.91m, item.EtsyNetPayoutUsd);
    }

    [Fact]
    public void ApplyFeeBreakdown_UsesExactLedgerEntries_WhenMatchedByReceiptOrTransaction()
    {
        var receipt = CreateSampleReceipt();
        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);

        var entries = new List<EtsyLedgerEntryDetail>
        {
            new("sale", "sale", "receipt", "Order #4252081777", 79.00m, 79.00m, 3850m, "USD", DateTimeOffset.UtcNow, 48.7m, 4252081777L, 1L),
            new("transaction_fee", "transaction", "transaction", "Transaction fee", -5.14m, -5.14m, -250m, "USD", DateTimeOffset.UtcNow, 48.7m, 9001L, 2L),
            new("payment_processing", "payment_processing_fee", "receipt", "Payment processing", -5.48m, -5.48m, -267m, "USD", DateTimeOffset.UtcNow, 48.7m, 4252081777L, 3L),
            new("etsy_tax_fee", "regulatory_operating_fee", "receipt", "Regulatory Operating fee", -1.32m, -1.32m, -64m, "USD", DateTimeOffset.UtcNow, 48.7m, 4252081777L, 4L)
        };

        var index = EtsyOrderFeeBreakdownPolicy.IndexLedgerByReference(entries);
        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, index);

        Assert.Equal("ledger", item.FeeSource);
        Assert.Equal(5.14m, item.TransactionFeeUsd);
        Assert.Equal(5.48m, item.PaymentFeeUsd);
        Assert.Equal(1.32m, item.RegulatoryFeeUsd);
        Assert.Equal(5.53m, item.TaxUsd);
        Assert.Equal(17.47m, item.EtsyTotalDeductionUsd);
        Assert.Equal(67.06m, item.EtsyNetPayoutUsd);
    }

    [Fact]
    public void ApplyFeeBreakdown_IncludesOffsiteAds_WhenFlaggedOnReceipt()
    {
        var receipt = CreateSampleReceipt(isOffsiteAds: true);
        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);

        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, ledgerByReference: null);

        Assert.Equal(11.85m, item.OffsiteAdFeeUsd); // 79 * 0.15 = 11.85
        Assert.Equal(29.47m, item.EtsyTotalDeductionUsd);
        Assert.Equal(55.06m, item.EtsyNetPayoutUsd);
    }

    [Fact]
    public void ApplyFeeBreakdown_DoesNotSkipBuyerTax_WhenTurkeyVatOnSellerFeesExistsInLedger()
    {
        var receipt = CreateSampleReceipt();
        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);

        // Gerçek VDS regresyonu: sale kaydı payment_id ile geldiği için receiptId ile eşleşmemiş,
        // ancak satıcı komisyon KDV'si (vat_seller_services) etsy_tax_fee olarak eşleşmiş.
        // Alıcı satış vergisi ($5.53) yine de kesintiye dahil edilmelidir!
        var entries = new List<EtsyLedgerEntryDetail>
        {
            new("transaction_fee", "transaction", "transaction", "Transaction fee", -5.13m, -5.13m, -254m, "USD", DateTimeOffset.UtcNow, 49.53m, 9001L, 10L),
            new("payment_processing", "payment_processing_fee", "receipt", "Payment processing", -5.63m, -5.63m, -279m, "USD", DateTimeOffset.UtcNow, 49.53m, 4252081777L, 11L),
            new("etsy_tax_fee", "regulatory_operating_fee", "receipt", "Regulatory Operating fee", -1.32m, -1.32m, -65m, "USD", DateTimeOffset.UtcNow, 49.53m, 4252081777L, 12L),
            new("etsy_tax_fee", "vat_seller_services", "receipt", "VAT: seller services", -0.05m, -0.05m, -2.48m, "USD", DateTimeOffset.UtcNow, 49.53m, 4252081777L, 13L)
        };

        var index = EtsyOrderFeeBreakdownPolicy.IndexLedgerByReference(entries);
        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, index);

        Assert.Equal("ledger", item.FeeSource);
        Assert.Equal(0.05m, item.VatOnFeesUsd);
        Assert.Equal(5.53m, item.TaxUsd);
        Assert.Equal(17.66m, item.EtsyTotalDeductionUsd); // 5.13 + 5.63 + 1.32 + 0.05 + 5.53 (asla 12.13 değil!)
        Assert.Equal(66.87m, item.EtsyNetPayoutUsd);
    }

    [Fact]
    public void ApplyFeeBreakdown_FallsBackToParityFormula_WhenPaymentProcessingFeeMissingFromLedger()
    {
        var receipt = CreateSampleReceipt();
        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);

        // Gerçek Etsy durumu: payment_processing_fee payment_id ile geldiği için receipt_id ile eşleşmiyor.
        // Bu durumda Ödeme İşleme asla $0.00 kalmamalı, Finansal Raporlama ile %100 parite ($17.62 / $66.91) sağlanmalı!
        var entries = new List<EtsyLedgerEntryDetail>
        {
            new("transaction_fee", "transaction", "transaction", "Transaction fee", -4.26m, -4.26m, -205m, "USD", DateTimeOffset.UtcNow, 48.25m, 9001L, 20L),
            new("shipping", "shipping_transaction", "receipt", "Shipping transaction fee", -0.99m, -0.99m, -48m, "USD", DateTimeOffset.UtcNow, 48.25m, 4252081777L, 21L),
            new("etsy_tax_fee", "regulatory_operating_fee", "receipt", "Regulatory Operating fee", -1.35m, -1.35m, -65m, "USD", DateTimeOffset.UtcNow, 48.25m, 4252081777L, 22L)
        };

        var index = EtsyOrderFeeBreakdownPolicy.IndexLedgerByReference(entries);
        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, index);

        Assert.Equal("receipt_formula", item.FeeSource);
        Assert.Equal(5.14m, item.TransactionFeeUsd);
        Assert.Equal(5.63m, item.PaymentFeeUsd);
        Assert.Equal(1.32m, item.RegulatoryFeeUsd);
        Assert.Equal(5.53m, item.TaxUsd);
        Assert.Equal(17.62m, item.EtsyTotalDeductionUsd);
        Assert.Equal(66.91m, item.EtsyNetPayoutUsd);
    }
}
