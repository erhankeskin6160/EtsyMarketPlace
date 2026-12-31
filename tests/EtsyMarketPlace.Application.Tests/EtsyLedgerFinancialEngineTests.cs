namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using Xunit;
using EtsyMarketPlace.Application.EtsyIntegration;

public sealed class EtsyLedgerFinancialEngineTests
{
    private static EtsyLedgerEntryDetail Entry(
        string type,
        decimal amount,
        string description = "",
        DateTimeOffset? createdAt = null,
        decimal netAmount = 0m,
        decimal rate = 48.26m,
        long referenceId = 0)
        => new(
            type,
            type,
            string.Empty,
            description,
            amount,
            netAmount,
            Math.Round(amount * rate, 2),
            "USD",
            createdAt ?? new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero),
            rate,
            referenceId,
            0);

    [Fact]
    public void ClassifyEntry_MatchesDesktopMapEntryOrder()
    {
        Assert.Equal("deposit", EtsyLedgerFinancialEngine.ClassifyEntry("deposit", "", "bank payment"));
        Assert.Equal("offsite_ads", EtsyLedgerFinancialEngine.ClassifyEntry("offsite_ads", "", "offsite ad fee"));
        Assert.Equal("ad_fee", EtsyLedgerFinancialEngine.ClassifyEntry("ad_fee", "", "etsy ads"));
        Assert.Equal("shipping", EtsyLedgerFinancialEngine.ClassifyEntry("shipping", "", "shipping label"));
        Assert.Equal("transaction_fee", EtsyLedgerFinancialEngine.ClassifyEntry("transaction_fee", "", "transaction fee"));
        Assert.Equal("payment_processing", EtsyLedgerFinancialEngine.ClassifyEntry("payment_processing_fee", "", "processing fee"));
        Assert.Equal("etsy_tax_fee", EtsyLedgerFinancialEngine.ClassifyEntry("vat_fee", "", "vat on fees"));
        Assert.Equal("refund", EtsyLedgerFinancialEngine.ClassifyEntry("refund", "", "refund for order"));
        Assert.Equal("sale", EtsyLedgerFinancialEngine.ClassifyEntry("sale", "", "order sale"));
        Assert.Equal("sale", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "", "payment received"));
    }

    [Fact]
    public void ClassifyEntry_DepositRule_ExcludesFeeRecords()
    {
        Assert.Equal("deposit", EtsyLedgerFinancialEngine.ClassifyEntry("transfer", "", "bank transfer"));
        // ucret iceren transferler depozito SAYILMAZ (masaustu kurali)
        Assert.NotEqual("deposit", EtsyLedgerFinancialEngine.ClassifyEntry("transfer_fee", "", "transfer fee"));
    }

    [Fact]
    public void ClassifyEntry_SaleFallback_FromTurkishDescription()
    {
        Assert.Equal("sale", EtsyLedgerFinancialEngine.ClassifyEntry("unknown_type", "", "sipariş #4188719047 ödemesi"));
        Assert.Equal("other", EtsyLedgerFinancialEngine.ClassifyEntry("", "", ""));
    }

    [Fact]
    public void BuildReport_ProducesDesktopParityTotals_ForReferenceDay()
    {
        // 2026-10-01 referans degerleri: brut 35,5742 | komisyon 5,9898 | dis reklam 5,4729 | maliyet 10,42 | net 13,6915
        var day = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 35.5742m, "order sale", day),
            Entry("transaction_fee", -2.31m, "transaction fee", day),
            Entry("payment_processing", -2.45m, "processing fee", day),
            Entry("etsy_tax_fee", -0.51m, "vat", day),
            Entry("listing_fee", -0.7198m, "listing", day),
            Entry("offsite_ads", -5.4729m, "offsite", day),
        };
        var costs = new Dictionary<DateTime, decimal> { [day.UtcDateTime.Date] = 10.42m };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, costs);

        Assert.Equal(35.5742m, report.GrossSales);
        Assert.Equal(-5.9898m, report.EtsyFees);
        Assert.Equal(-5.4729m, report.OffsiteAdFees);
        Assert.Equal(10.42m, report.ProductCosts);
        Assert.Equal(24.1115m, report.EtsyNetRevenue);
        Assert.Equal(13.6915m, report.RealNetProfitUsd);
        Assert.Single(report.Daily);
        Assert.Equal(13.6915m, report.Daily[0].RealNetProfitUsd);
        Assert.True(report.Daily[0].GrossSalesTry > 1700m && report.Daily[0].GrossSalesTry < 1720m);
    }

    [Fact]
    public void BuildReport_DailyGrouping_SplitsByUtcDay()
    {
        var d1 = new DateTimeOffset(2026, 9, 30, 22, 4, 0, TimeSpan.Zero);
        var d2 = new DateTimeOffset(2026, 10, 1, 14, 51, 0, TimeSpan.Zero);
        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 145.00m, "sale", d1),
            Entry("sale", 39.90m, "sale", d2),
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, new Dictionary<DateTime, decimal>());

        Assert.Equal(2, report.Daily.Count);
        Assert.Equal(new DateTime(2026, 9, 30), report.Daily[0].Date);
        Assert.Equal(145.00m, report.Daily[0].GrossSales);
        Assert.Equal(39.90m, report.Daily[1].GrossSales);
        Assert.Equal(184.90m, report.GrossSales);
    }

    [Fact]
    public void BuildReport_DefaultNegativeUnknownType_CountsAsFee()
    {
        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 100m, "sale"),
            Entry("other_charge", -1.25m, "unknown charge", netAmount: -1.25m),
            Entry("other_credit", 2.00m, "unknown credit", netAmount: 2.00m),
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, new Dictionary<DateTime, decimal>());

        Assert.Equal(-1.25m, report.EtsyFees);
        Assert.Equal(98.75m, report.EtsyNetRevenue);
    }

    [Fact]
    public void BuildReport_DepositExcludedFromNet()
    {
        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 100m, "sale"),
            Entry("deposit", -80m, "bank deposit"),
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, new Dictionary<DateTime, decimal>());

        Assert.Equal(-80m, report.Deposits);
        Assert.Equal(100m, report.EtsyNetRevenue);
        Assert.Equal(100m, report.RealNetProfitUsd);
    }

    [Fact]
    public void BuildReport_RefundsReduceNetRevenue()
    {
        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 200m, "sale"),
            Entry("refund", -38.59m, "refund", netAmount: -38.59m),
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, new Dictionary<DateTime, decimal>());

        Assert.Equal(-38.59m, report.Refunds);
        Assert.Equal(161.41m, report.EtsyNetRevenue);
    }

    [Fact]
    public void BuildMonthlySummaries_ProducesExactParityWithTotals()
    {
        var oct = new DateTimeOffset(2026, 10, 15, 10, 0, 0, TimeSpan.Zero);
        var nov = new DateTimeOffset(2026, 11, 2, 14, 0, 0, TimeSpan.Zero);

        var entries = new List<EtsyLedgerEntryDetail>
        {
            Entry("sale", 150m, "sale 1", oct, referenceId: 1001),
            Entry("sale", 80m, "sale 2", oct, referenceId: 1002),
            Entry("transaction_fee", -15m, "fee oct", oct),
            Entry("ad_fee", -20m, "ads oct", oct),

            Entry("sale", 200m, "sale 3", nov, referenceId: 1003),
            Entry("transaction_fee", -18m, "fee nov", nov),
            Entry("offsite_ads", -25m, "ads nov", nov),
            Entry("refund", -50m, "refund nov", nov)
        };

        var costs = new Dictionary<DateTime, decimal>
        {
            [oct.UtcDateTime.Date] = 30m,
            [nov.UtcDateTime.Date] = 40m
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, costs);

        Assert.NotNull(report.Monthly);
        Assert.Equal(2, report.Monthly.Count);

        // Siralama azalan: Kasim 2026 once, Ekim 2026 sonra
        var novSummary = report.Monthly[0];
        var octSummary = report.Monthly[1];

        Assert.Equal("Kasım 2026", novSummary.PeriodLabel);
        Assert.Equal(1, novSummary.OrderCount);
        Assert.Equal(200m, novSummary.GrossSalesUsd);
        Assert.Equal(18m, novSummary.EtsyFeesUsd);
        Assert.Equal(25m, novSummary.AdFeesUsd);
        Assert.Equal(50m, novSummary.RefundsUsd);
        Assert.Equal(40m, novSummary.ProductCostsUsd);

        Assert.Equal("Ekim 2026", octSummary.PeriodLabel);
        Assert.Equal(2, octSummary.OrderCount);
        Assert.Equal(230m, octSummary.GrossSalesUsd);
        Assert.Equal(15m, octSummary.EtsyFeesUsd);
        Assert.Equal(20m, octSummary.AdFeesUsd);
        Assert.Equal(30m, octSummary.ProductCostsUsd);

        // 100% Parite: Aylik toplamlar rapor genel toplamina esit olmalidir
        var sumMonthlyGrossTry = report.Monthly.Sum(m => m.GrossSalesTry);
        var sumMonthlyNetProfitTry = report.Monthly.Sum(m => m.RealNetProfitTry);

        Assert.Equal(report.GrossSalesTry, sumMonthlyGrossTry);
        Assert.Equal(report.NetProfitTry, sumMonthlyNetProfitTry);
    }

    [Fact]
    public void ClassifyEntry_SellerBillPaymentsAndSetupFeeCharges_NeverMisclassifiedAsSale()
    {
        // Saticinin kendi kredi kartindan odedigi kurulum veya aylik ekstre faturalari (EN / TR / API varyantlari)
        Assert.Equal("bill_payment", EtsyLedgerFinancialEngine.ClassifyEntry("PAYMENT", "bill_payment", "Bill payment for one-time shop set-up fee"));
        Assert.Equal("bill_payment", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "", "Bill payment for one-time shop set-up fee"));
        Assert.Equal("bill_payment", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "", "Tek seferlik dükkan kurulum ücreti için fatura ödemesi"));
        Assert.Equal("bill_payment", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "billing", "Payment for monthly statement"));
        Assert.Equal("bill_payment", EtsyLedgerFinancialEngine.ClassifyEntry("bill_payment", "", "Auto-billing payment"));

        // Negatif kurulum ucreti + KDV tahakkuklari ("set-up" tireli yazim dahil)
        Assert.Equal("etsy_tax_fee", EtsyLedgerFinancialEngine.ClassifyEntry("one-time shop set-up fee", "", "Charge added to bill for one-time shop set-up fee"));
        Assert.Equal("etsy_tax_fee", EtsyLedgerFinancialEngine.ClassifyEntry("fee", "", "Faturaya tek seferlik dükkan kurulum ücreti eklenmiştir."));
        Assert.Equal("etsy_tax_fee", EtsyLedgerFinancialEngine.ClassifyEntry("vat_seller_services", "", "VAT: One-time shop set-up fee"));

        // Normal musteri siparis tahsilatlari ("payment") kesinlikle "sale" olarak kalmalidir
        Assert.Equal("sale", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "", "payment received"));
        Assert.Equal("sale", EtsyLedgerFinancialEngine.ClassifyEntry("payment", "receipt", "Payment for Order #3541289012"));
    }

    [Fact]
    public void BuildReport_ZeroSalesNewShopWithSetupFeeAndCardBillPayment_ReportsZeroGrossSales()
    {
        // LumaStudioNestCo (69919314) gercek senaryosu: 0 siparis, -982.00 TL kurulum + -196.40 TL KDV, +982.00 TL karttan fatura odemesi
        var day = new DateTimeOffset(2026, 12, 30, 14, 0, 0, TimeSpan.Zero);
        const decimal rate = 51.71m;
        var setupFeeUsd = -982.00m / rate;
        var vatUsd = -196.40m / rate;
        var billPaymentUsd = 982.00m / rate;

        var entries = new List<EtsyLedgerEntryDetail>
        {
            new(
                EtsyLedgerFinancialEngine.ClassifyEntry("fee", "", "Charge added to bill for one-time shop set-up fee"),
                "fee", "", "charge added to bill for one-time shop set-up fee",
                setupFeeUsd, setupFeeUsd, -982.00m, "USD", day, rate, 0, 101),
            new(
                EtsyLedgerFinancialEngine.ClassifyEntry("vat_seller_services", "", "VAT: one-time shop set-up fee"),
                "vat_seller_services", "", "vat: one-time shop set-up fee",
                vatUsd, vatUsd, -196.40m, "USD", day, rate, 0, 102),
            new(
                EtsyLedgerFinancialEngine.ClassifyEntry("PAYMENT", "", "Bill payment for one-time shop set-up fee"),
                "payment", "", "bill payment for one-time shop set-up fee",
                billPaymentUsd, billPaymentUsd, 982.00m, "USD", day, rate, 0, 103)
        };

        var report = EtsyLedgerFinancialEngine.BuildReport(entries, new Dictionary<DateTime, decimal>());
        var sub = EtsyLedgerFinancialEngine.BuildSubBreakdown(entries);

        Assert.Equal(0m, report.GrossSales);
        Assert.Equal(0m, report.GrossSalesTry);
        Assert.Equal(-1178.40m, report.EtsyFeesTry);
        Assert.Equal(-1178.40m, report.NetProfitTry);
        Assert.Equal(982.00m, report.BillPaymentsTry);
        Assert.Null(report.UnclassifiedPositiveWarning);

        Assert.NotNull(report.Monthly);
        var decSummary = Assert.Single(report.Monthly!);
        Assert.Equal(0, decSummary.OrderCount);
        Assert.Equal(0m, decSummary.GrossSalesUsd);
        Assert.Equal(0m, decSummary.GrossSalesTry);
        Assert.Equal(1178.40m, decSummary.EtsyFeesTry);
        Assert.Equal(-1178.40m, decSummary.RealNetProfitTry);

        Assert.Equal(0m, sub.GrossSalesUsd);
        Assert.Equal(0m, sub.GrossSalesRawTry);
        Assert.Equal(1178.40m, sub.RegulatoryAndTaxFeeTry);
        Assert.Equal(0m, sub.OtherUnknownFeeTry);
        Assert.Equal(982.00m, sub.BillPaymentTry);
    }
}
