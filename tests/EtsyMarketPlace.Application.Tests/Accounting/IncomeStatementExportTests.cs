using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;
using EtsyMarketPlace.Domain.Accounting.Entities;
using EtsyMarketPlace.Infrastructure.Accounting.Export;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.Accounting;

public sealed class IncomeStatementExportTests
{
    private readonly IncomeStatementExporter _exporter = new();

    private static IncomeStatementResponseDto BuildSampleResponse(decimal exportSalesTry = 414_454.69m, decimal cogsTry = 120_000m)
    {
        var profile = new ShopAccountingProfile
        {
            ShopId = "53236321",
            YoungEntrepreneurModeEnabled = true,
            YoungEntrepreneurAnnualLimitTry = 400_000m,
            EExportExemptionRatePct = 0m
        };

        var start = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(3));
        var end = new DateTimeOffset(2026, 11, 30, 23, 59, 59, TimeSpan.FromHours(3));

        var input = new IncomeStatementInput
        {
            ShopId = "53236321",
            StartDate = start,
            EndDate = end,
            ExchangeRate = 49.50m,
            LedgerOk = true,
            Profile = profile,
            DomesticSales600 = new AccountBucketInput(12_500m, 252.53m, "Yurt içi", new[]
            {
                new IncomeStatementSourceItem(start.AddDays(2), "#TR-1001", "Ahmet Yılmaz <script>alert(1)</script>", "Etsy Sipariş", 12_500m, 252.53m)
            }),
            ExportSales601 = new AccountBucketInput(exportSalesTry, Math.Round(exportSalesTry / 49.50m, 2), "94 yurt dışı sipariş", new[]
            {
                new IncomeStatementSourceItem(start.AddDays(5), "#4253534565", "Jessica Bresch (EXPORT)", "Etsy Sipariş", 3_327.92m, 67.19m)
            }),
            SalesReturns610 = new AccountBucketInput(9_526.46m, 192.45m, "İade"),
            CostOfManufacturedGoods620 = new AccountBucketInput(cogsTry, Math.Round(cogsTry / 49.50m, 2), "Filament + Kutu"),
            MarketingSelling631 = new AccountBucketInput(42_100m, 850.51m, "Etsy Ads + Offsite Ads"),
            GeneralManagement632 = new AccountBucketInput(18_250m, 368.69m, "Atölye + Amortisman"),
            FxGains646 = new AccountBucketInput(1_200m, 24.24m),
            CommissionExpenses653 = new AccountBucketInput(31_400m, 634.34m, "Etsy Komisyonları"),
            FxLosses656 = new AccountBucketInput(2_745.96m, 55.47m),
            ExtraordinaryExpenses689 = new AccountBucketInput(4_500m, 90.91m, "İptal sipariş maliyeti"),
            KkegAdditions950Try = 1_500m,
            BagkurDeductionTry = 6_800m,
            EtsyContributionProfitTry = 89_174.23m,
            SeparatedCanceledCostLossTry = 4_500m,
            DepreciationExpenseTry = 9_221.92m
        };

        var doc = IncomeStatementCalculator.Calculate(input);
        return new IncomeStatementResponseDto(
            doc,
            Array.Empty<OperatingExpenseEntry>(),
            Array.Empty<FixedAssetItem>(),
            Array.Empty<InventoryPeriodAdjustment>(),
            new[] { "Test veri bütünlüğü notu: 2 siparişte ülke kodu varsayılan ihracat alındı." });
    }

    [Fact]
    public void Export_Excel_ProducesValidFormulaWorkbookMatchingCalculatedTotals()
    {
        var current = BuildSampleResponse();
        var prev = BuildSampleResponse(exportSalesTry: 310_000m, cogsTry: 95_000m).Statement;
        var options = new IncomeStatementExportOptions(
            IncludeDetails: true,
            IncludePreviousPeriod: true,
            CompanyTitle: "Örnek 3D Tasarım Ltd. Şti.",
            TaxOffice: "Kadıköy VD",
            TaxNumber: "1234567890");

        var file = _exporter.Export(current, IncomeStatementExportFormat.Excel, options, prev);

        Assert.Equal(IncomeStatementExporter.ExcelContentType, file.ContentType);
        Assert.EndsWith(".xlsx", file.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.True(file.Content.Length > 4096);
        Assert.Equal((byte)'P', file.Content[0]);
        Assert.Equal((byte)'K', file.Content[1]);

        using var ms = new MemoryStream(file.Content);
        using var wb = new XLWorkbook(ms);

        // 4 çalışma sayfası
        Assert.Equal(4, wb.Worksheets.Count);
        var wsMain = wb.Worksheet("Ayrıntılı Gelir Tablosu");
        Assert.NotNull(wb.Worksheet("Vergi Köprüsü ve Mutabakat"));
        Assert.NotNull(wb.Worksheet("Hesap Detay (Muavin)"));
        Assert.NotNull(wb.Worksheet("Kapanış Fişleri (690-692)"));

        // Cari Dönem (₺) sütunu (hasPrev=true -> 5. sütun = E)
        int FindRowByCode(string code)
        {
            for (int r = 7; r <= 60; r++)
            {
                if (string.Equals(wsMain.Cell(r, 1).GetString().Trim(), code, StringComparison.OrdinalIgnoreCase))
                    return r;
            }
            throw new Xunit.Sdk.XunitException($"Kod bulunamadı: {code}");
        }

        int rowA = FindRowByCode("A");
        int rowB = FindRowByCode("B");
        int rowC = FindRowByCode("C");
        int rowBrut = FindRowByCode("BRUT_KAR");
        int rowFaaliyet = FindRowByCode("FAALIYET_KAR");
        int rowOlagan = FindRowByCode("OLAGAN_KAR");
        int row690 = FindRowByCode("690");
        int row692 = FindRowByCode("692");

        // Gerçek Excel formülleri olmalı
        Assert.True(wsMain.Cell(rowA, 5).HasFormula);
        Assert.StartsWith("SUM(", wsMain.Cell(rowA, 5).FormulaA1, StringComparison.OrdinalIgnoreCase);
        Assert.True(wsMain.Cell(rowB, 5).HasFormula);
        Assert.True(wsMain.Cell(rowC, 5).HasFormula);
        Assert.True(wsMain.Cell(rowBrut, 5).HasFormula);
        Assert.True(wsMain.Cell(rowFaaliyet, 5).HasFormula);
        Assert.True(wsMain.Cell(rowOlagan, 5).HasFormula);
        Assert.True(wsMain.Cell(row690, 5).HasFormula);
        Assert.True(wsMain.Cell(row692, 5).HasFormula);
        Assert.True(wsMain.Cell(row692, 7).HasFormula); // Net Satış %

        // Hesaplanan formül değerleri domain motoruyla kuruşu kuruşuna eşleşmeli
        var doc = current.Statement;
        Assert.Equal((double)doc.GrossSalesTry, Math.Round(wsMain.Cell(rowA, 5).GetDouble(), 2));
        Assert.Equal((double)doc.SalesDeductionsTry, Math.Round(wsMain.Cell(rowB, 5).GetDouble(), 2));
        Assert.Equal((double)doc.NetSalesTry, Math.Round(wsMain.Cell(rowC, 5).GetDouble(), 2));
        Assert.Equal((double)doc.GrossProfitTry, Math.Round(wsMain.Cell(rowBrut, 5).GetDouble(), 2));
        Assert.Equal((double)doc.OperatingProfitTry, Math.Round(wsMain.Cell(rowFaaliyet, 5).GetDouble(), 2));
        Assert.Equal((double)doc.OrdinaryProfitTry, Math.Round(wsMain.Cell(rowOlagan, 5).GetDouble(), 2));
        Assert.Equal((double)doc.CommercialProfit690Try, Math.Round(wsMain.Cell(row690, 5).GetDouble(), 2));
        Assert.Equal((double)doc.PeriodNetProfit692Try, Math.Round(wsMain.Cell(row692, 5).GetDouble(), 2));
    }

    [Fact]
    public void Export_Pdf_ProducesValidPdfWithTurkishContent()
    {
        var current = BuildSampleResponse();
        var options = new IncomeStatementExportOptions(
            IncludeDetails: true,
            IncludePreviousPeriod: false,
            CompanyTitle: "Şahin Ölçüm & 3D Baskı A.Ş.");

        var file = _exporter.Export(current, IncomeStatementExportFormat.Pdf, options);

        Assert.Equal(IncomeStatementExporter.PdfContentType, file.ContentType);
        Assert.EndsWith(".pdf", file.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.True(file.Content.Length > 2048);

        var header = Encoding.ASCII.GetString(file.Content, 0, 5);
        Assert.Equal("%PDF-", header);
    }

    [Fact]
    public void Export_Html_ProducesStandaloneEscapedPrintReadyDocument()
    {
        var current = BuildSampleResponse();
        var options = new IncomeStatementExportOptions(
            IncludeDetails: true,
            IncludePreviousPeriod: false,
            CompanyTitle: "Test <Firma> & Ortakları");

        var file = _exporter.Export(current, IncomeStatementExportFormat.Html, options);

        Assert.Equal(IncomeStatementExporter.HtmlContentType, file.ContentType);
        Assert.EndsWith(".html", file.FileName, StringComparison.OrdinalIgnoreCase);

        var html = Encoding.UTF8.GetString(file.Content);
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("@media print", html);
        Assert.Contains("AYRINTILI GELİR TABLOSU", html);
        Assert.Contains("600", html);
        Assert.Contains("601", html);
        Assert.Contains("690", html);
        Assert.Contains("692", html);
        Assert.Contains("SERBEST MUHASEBECİ MALİ MÜŞAVİR (SMMM)", html);
        // XSS escape kontrolü
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("Test &lt;Firma&gt; &amp; Ortakları", html);
    }

    [Theory]
    [InlineData("excel", true, IncomeStatementExportFormat.Excel)]
    [InlineData("xlsx", true, IncomeStatementExportFormat.Excel)]
    [InlineData("PDF", true, IncomeStatementExportFormat.Pdf)]
    [InlineData("html", true, IncomeStatementExportFormat.Html)]
    [InlineData("csv", false, IncomeStatementExportFormat.Excel)]
    [InlineData("", false, IncomeStatementExportFormat.Excel)]
    public void TryParseFormat_ValidatesExpectedValues(string raw, bool expectedOk, IncomeStatementExportFormat expectedFormat)
    {
        var ok = ExportIncomeStatementHandler.TryParseFormat(raw, out var parsed);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
            Assert.Equal(expectedFormat, parsed);
    }

    [Fact]
    public void ComputePreviousPeriodRange_ShiftsFullMonthBackByOneMonth()
    {
        var start = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(3)).ToUniversalTime();
        var end = new DateTimeOffset(2026, 11, 30, 23, 59, 59, TimeSpan.FromHours(3)).ToUniversalTime();

        var prev = ExportIncomeStatementHandler.ComputePreviousPeriodRange(start, end);

        Assert.NotNull(prev);
        var prevStartTr = prev!.Value.Start.ToOffset(TimeSpan.FromHours(3));
        Assert.Equal(2026, prevStartTr.Year);
        Assert.Equal(10, prevStartTr.Month);
        Assert.Equal(1, prevStartTr.Day);
    }
}
