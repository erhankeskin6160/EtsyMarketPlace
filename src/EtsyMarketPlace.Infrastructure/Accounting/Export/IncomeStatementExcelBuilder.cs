using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;

namespace EtsyMarketPlace.Infrastructure.Accounting.Export;

/// <summary>
/// MSUGT 1 No.lu Tebliğ / Logo &amp; Zirve "Formüllü Ayrıntılı Gelir Tablosu" standardında
/// 4 sekmeli, canlı Excel formüllü (.xlsx) çalışma kitabı üretir.
/// </summary>
internal static class IncomeStatementExcelBuilder
{
    private const string TryFormat = "#,##0.00;(#,##0.00);\"-\"";
    private const string UsdFormat = "$#,##0.00;($#,##0.00);\"-\"";
    private const string PctFormat = "0.0%";

    private static readonly XLColor NavyDark = XLColor.FromHtml("#0F172A");
    private static readonly XLColor NavyHeader = XLColor.FromHtml("#1E3A5F");
    private static readonly XLColor SectionBg = XLColor.FromHtml("#E8EEF5");
    private static readonly XLColor SubtotalBg = XLColor.FromHtml("#DBEAFE");
    private static readonly XLColor FinalBg = XLColor.FromHtml("#DCFCE7");
    private static readonly XLColor FinalLossBg = XLColor.FromHtml("#FEE2E2");
    private static readonly XLColor ZebraBg = XLColor.FromHtml("#F8FAFC");
    private static readonly XLColor MetaBg = XLColor.FromHtml("#F1F5F9");
    private static readonly XLColor BorderGray = XLColor.FromHtml("#CBD5E1");
    private static readonly XLColor TextMuted = XLColor.FromHtml("#475569");
    private static readonly XLColor DeductionRed = XLColor.FromHtml("#B91C1C");

    public static byte[] Build(
        IncomeStatementResponseDto data,
        IncomeStatementExportOptions options,
        IncomeStatementDocument? previousPeriod)
    {
        using var wb = new XLWorkbook();
        wb.Properties.Title = "MSUGT Ayrıntılı Gelir Tablosu (600-692)";
        wb.Properties.Author = options.CompanyTitle ?? $"EtsyMarketPlace Mağaza #{data.Statement.ShopId}";
        wb.Properties.Subject = "Tekdüzen Hesap Planı Resmi Ayrıntılı Gelir Tablosu";

        // 1. Ana Sayfa: Formüllü Ayrıntılı Gelir Tablosu (Logo / Zirve Standardı)
        var wsMain = wb.Worksheets.Add("Ayrıntılı Gelir Tablosu");
        BuildMainStatementSheet(wsMain, data, options, previousPeriod);

        // 2. Vergi Köprüsü & Mutabakat
        var wsTax = wb.Worksheets.Add("Vergi Köprüsü ve Mutabakat");
        BuildTaxAndReconciliationSheet(wsTax, data.Statement);

        // 3. Hesap Detay (Muavin)
        if (options.IncludeDetails)
        {
            var wsDetails = wb.Worksheets.Add("Hesap Detay (Muavin)");
            BuildMuavinDetailsSheet(wsDetails, data.Statement);
        }

        // 4. Yansıtma ve Kapanış Fişleri (690-692)
        var wsVouchers = wb.Worksheets.Add("Kapanış Fişleri (690-692)");
        BuildClosingVouchersSheet(wsVouchers, data.Statement);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void BuildMainStatementSheet(
        IXLWorksheet ws,
        IncomeStatementResponseDto data,
        IncomeStatementExportOptions options,
        IncomeStatementDocument? prev)
    {
        var doc = data.Statement;
        bool hasPrev = prev is not null;

        int colCode = 1;
        int colName = 2;
        int colNoteRef = 3;
        int colPrevTry = hasPrev ? 4 : -1;
        int colTry = hasPrev ? 5 : 4;
        int colUsd = hasPrev ? 6 : 5;
        int colPct = hasPrev ? 7 : 6;
        int colNote = hasPrev ? 8 : 7;
        int totalCols = colNote;

        string tryColLetter = XLHelper.GetColumnLetterFromNumber(colTry);
        string usdColLetter = XLHelper.GetColumnLetterFromNumber(colUsd);
        string? prevColLetter = hasPrev ? XLHelper.GetColumnLetterFromNumber(colPrevTry) : null;

        var prevLineMap = prev is not null
            ? prev.AllLines.ToDictionary(l => l.AccountCode, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, TdhpAccountLine>(StringComparer.OrdinalIgnoreCase);

        // ── ÜST BİLGİ BLOĞU (Logo / Zirve Resmi Başlık) ────────────────────────
        ws.Range(1, 1, 1, totalCols).Merge();
        ws.Cell(1, 1).Value = "AYRINTILI GELİR TABLOSU (MSUGT 1 NO.LU TEBLİĞ / TDHP 600–692)";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(1, 1).Style.Font.FontColor = XLColor.White;
        ws.Cell(1, 1).Style.Fill.BackgroundColor = NavyDark;
        ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Cell(1, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 28;

        var trStart = doc.StartDate.ToOffset(TimeSpan.FromHours(3));
        var trEnd = doc.EndDate.ToOffset(TimeSpan.FromHours(3));
        var companyDisplay = string.IsNullOrWhiteSpace(options.CompanyTitle)
            ? $"Etsy Mağaza #{doc.ShopId}"
            : options.CompanyTitle;

        WriteMetaRow(ws, 2, "İşletme / Unvan:", companyDisplay, "Cari Dönem:", $"{trStart:dd.MM.yyyy} — {trEnd:dd.MM.yyyy}", totalCols);
        WriteMetaRow(ws, 3, "Vergi Dairesi / VKN:",
            FormatTaxIdentity(options.TaxOffice, options.TaxNumber),
            "Ortalama USD/TRY Kuru:",
            $"1 USD = {doc.AverageExchangeRate.ToString("N4", CultureInfo.GetCultureInfo("tr-TR"))} ₺",
            totalCols);

        string prevLabel = prev is not null
            ? $"{prev.StartDate.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy} — {prev.EndDate.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy}"
            : "—";
        WriteMetaRow(ws, 4, "Vergi Rejimi:", doc.TaxBridge.TaxRegimeLabel,
            hasPrev ? "Önceki Dönem:" : "Düzenleme Tarihi:",
            hasPrev ? prevLabel : DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).ToString("dd.MM.yyyy HH:mm"),
            totalCols);

        // Boş ayırıcı satır
        ws.Row(5).Height = 8;

        // ── TABLO BAŞLIK SATIRI ─────────────────────────────────────────────────
        int headerRow = 6;
        ws.Cell(headerRow, colCode).Value = "HESAP KODU";
        ws.Cell(headerRow, colName).Value = "MSUGT GELİR TABLOSU KALEMLERİ";
        ws.Cell(headerRow, colNoteRef).Value = "DİPNOT";
        if (hasPrev)
            ws.Cell(headerRow, colPrevTry).Value = "ÖNCEKİ DÖNEM (₺)";
        ws.Cell(headerRow, colTry).Value = "CARİ DÖNEM (₺)";
        ws.Cell(headerRow, colUsd).Value = "CARİ DÖNEM ($)";
        ws.Cell(headerRow, colPct).Value = "NET SATIŞ %";
        ws.Cell(headerRow, colNote).Value = "DAYANAK / AÇIKLAMA";

        var headerRange = ws.Range(headerRow, 1, headerRow, totalCols);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Font.FontColor = XLColor.White;
        headerRange.Style.Font.FontSize = 10;
        headerRange.Style.Fill.BackgroundColor = NavyHeader;
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Cell(headerRow, colName).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        ws.Cell(headerRow, colNote).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        ws.Row(headerRow).Height = 24;

        // ── MSUGT SATIRLARI & CANLI FORMÜLLER ───────────────────────────────────
        int r = headerRow + 1;
        var sectionRowMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pctFormulaRows = new List<int>();
        int dipnotCounter = 0;

        foreach (var sec in doc.Sections)
        {
            bool isSingleSubtotal = sec.Lines.Count == 1 && sec.Lines[0].IsSubtotal;

            if (isSingleSubtotal)
            {
                var line = sec.Lines[0];
                sectionRowMap[sec.SectionCode] = r;
                pctFormulaRows.Add(r);

                ws.Cell(r, colCode).Value = line.AccountCode;
                ws.Cell(r, colName).Value = line.AccountName;
                ws.Cell(r, colNoteRef).Value = "";

                ApplySubtotalFormula(ws, r, colTry, tryColLetter, sec.SectionCode, sectionRowMap);
                ApplySubtotalFormula(ws, r, colUsd, usdColLetter, sec.SectionCode, sectionRowMap);
                if (hasPrev && prevColLetter is not null)
                    ApplySubtotalFormula(ws, r, colPrevTry, prevColLetter, sec.SectionCode, sectionRowMap);

                ws.Cell(r, colNote).Value = line.Note ?? "";

                var rowRange = ws.Range(r, 1, r, totalCols);
                rowRange.Style.Font.Bold = true;
                if (line.IsFinalResult)
                {
                    rowRange.Style.Fill.BackgroundColor = doc.PeriodNetProfit692Try >= 0 ? FinalBg : FinalLossBg;
                    rowRange.Style.Font.FontSize = 11;
                    rowRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                    rowRange.Style.Border.BottomBorder = XLBorderStyleValues.Double;
                    ws.Row(r).Height = 24;
                }
                else
                {
                    rowRange.Style.Fill.BackgroundColor = SubtotalBg;
                    rowRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                    rowRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                    ws.Row(r).Height = 21;
                }

                FormatMoneyCells(ws, r, colPrevTry, colTry, colUsd, colPct);
                r++;
                continue;
            }

            // Bölüm Başlık Satırı (A, B, D, E, F, G, H, I, J, K) — toplamı alt satırların =SUM(...) formülü
            int secRow = r;
            sectionRowMap[sec.SectionCode] = secRow;
            pctFormulaRows.Add(secRow);

            ws.Cell(secRow, colCode).Value = sec.SectionCode;
            ws.Cell(secRow, colName).Value = sec.Title;
            ws.Cell(secRow, colNoteRef).Value = "";
            ws.Cell(secRow, colNote).Value = sec.IsDeductionSection ? "İndirim / Gider Grubu (-)" : "Gelir Grubu (+)";

            int firstLeafRow = secRow + 1;
            int lastLeafRow = secRow + sec.Lines.Count;

            ws.Cell(secRow, colTry).FormulaA1 = $"SUM({tryColLetter}{firstLeafRow}:{tryColLetter}{lastLeafRow})";
            ws.Cell(secRow, colUsd).FormulaA1 = $"SUM({usdColLetter}{firstLeafRow}:{usdColLetter}{lastLeafRow})";
            if (hasPrev && prevColLetter is not null)
                ws.Cell(secRow, colPrevTry).FormulaA1 = $"SUM({prevColLetter}{firstLeafRow}:{prevColLetter}{lastLeafRow})";

            var secRange = ws.Range(secRow, 1, secRow, totalCols);
            secRange.Style.Font.Bold = true;
            secRange.Style.Fill.BackgroundColor = SectionBg;
            secRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            secRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            secRange.Style.Border.TopBorderColor = BorderGray;
            secRange.Style.Border.BottomBorderColor = BorderGray;
            if (sec.IsDeductionSection)
                ws.Cell(secRow, colTry).Style.Font.FontColor = DeductionRed;

            FormatMoneyCells(ws, secRow, colPrevTry, colTry, colUsd, colPct);
            ws.Row(secRow).Height = 20;
            r++;

            // Alt Hesap Satırları (600, 601, ..., 691)
            for (int i = 0; i < sec.Lines.Count; i++)
            {
                var line = sec.Lines[i];
                pctFormulaRows.Add(r);

                string dipnotStr = "";
                if (line.Sources.Count > 0)
                {
                    dipnotCounter++;
                    dipnotStr = $"D-{dipnotCounter}";
                }

                ws.Cell(r, colCode).Value = line.AccountCode;
                ws.Cell(r, colName).Value = $"    {line.AccountName}";
                ws.Cell(r, colNoteRef).Value = dipnotStr;

                if (hasPrev)
                {
                    decimal prevVal = prevLineMap.TryGetValue(line.AccountCode, out var pl) ? pl.AmountTry : 0m;
                    ws.Cell(r, colPrevTry).Value = (double)prevVal;
                }

                ws.Cell(r, colTry).Value = (double)line.AmountTry;
                ws.Cell(r, colUsd).Value = (double)line.AmountUsd;

                string noteText = line.Note ?? (line.Sources.Count > 0 ? $"{line.Sources.Count} kayıt (Muavin sekmesinde)" : "");
                ws.Cell(r, colNote).Value = noteText;

                var leafRange = ws.Range(r, 1, r, totalCols);
                if (i % 2 == 1)
                    leafRange.Style.Fill.BackgroundColor = ZebraBg;
                leafRange.Style.Border.BottomBorder = XLBorderStyleValues.Hair;
                leafRange.Style.Border.BottomBorderColor = BorderGray;
                if (line.IsDeduction && line.AmountTry > 0m)
                    ws.Cell(r, colTry).Style.Font.FontColor = DeductionRed;

                FormatMoneyCells(ws, r, colPrevTry, colTry, colUsd, colPct);
                ws.Row(r).Height = 19;
                r++;
            }
        }

        // Net Satış % formüllerini tüm satırlara yaz (C - NET SATIŞLAR satırına referansla)
        if (sectionRowMap.TryGetValue("C", out int netSalesRow))
        {
            foreach (int rowIdx in pctFormulaRows)
            {
                ws.Cell(rowIdx, colPct).FormulaA1 = $"IF(${tryColLetter}${netSalesRow}=0,0,{tryColLetter}{rowIdx}/${tryColLetter}${netSalesRow})";
                ws.Cell(rowIdx, colPct).Style.NumberFormat.Format = PctFormat;
                ws.Cell(rowIdx, colPct).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
        }

        // Tablo dış çerçevesi
        var tableRange = ws.Range(headerRow, 1, r - 1, totalCols);
        tableRange.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        tableRange.Style.Border.OutsideBorderColor = NavyHeader;

        // ── DİPNOTLAR / VERİ BÜTÜNLÜĞÜ NOTLARI ─────────────────────────────────
        r++;
        if (data.DataCompletenessNotes.Count > 0)
        {
            ws.Range(r, 1, r, totalCols).Merge();
            ws.Cell(r, 1).Value = "DÖNEMSEL MUHASEBE NOTLARI VE DİPNOTLAR";
            ws.Cell(r, 1).Style.Font.Bold = true;
            ws.Cell(r, 1).Style.Fill.BackgroundColor = MetaBg;
            r++;

            foreach (var note in data.DataCompletenessNotes)
            {
                ws.Range(r, 1, r, totalCols).Merge();
                ws.Cell(r, 1).Value = $"• {note}";
                ws.Cell(r, 1).Style.Font.FontSize = 9;
                ws.Cell(r, 1).Style.Font.FontColor = TextMuted;
                ws.Cell(r, 1).Style.Alignment.WrapText = true;
                r++;
            }
        }

        // ── RESMİ İMZA VE TASDİK BLOĞU (Logo / Zirve Standardı) ────────────────
        r += 2;
        int sigMid = Math.Max(3, totalCols / 2);

        ws.Range(r, 1, r, sigMid).Merge();
        ws.Cell(r, 1).Value = "İŞLETME SAHİBİ / YETKİLİSİ";
        ws.Cell(r, 1).Style.Font.Bold = true;
        ws.Cell(r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Range(r, sigMid + 1, r, totalCols).Merge();
        ws.Cell(r, sigMid + 1).Value = "SERBEST MUHASEBECİ MALİ MÜŞAVİR (SMMM)";
        ws.Cell(r, sigMid + 1).Style.Font.Bold = true;
        ws.Cell(r, sigMid + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        r++;
        ws.Range(r, 1, r, sigMid).Merge();
        ws.Cell(r, 1).Value = "Adı Soyadı / Kaşe / İmza";
        ws.Cell(r, 1).Style.Font.FontSize = 9;
        ws.Cell(r, 1).Style.Font.FontColor = TextMuted;
        ws.Cell(r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Range(r, sigMid + 1, r, totalCols).Merge();
        ws.Cell(r, sigMid + 1).Value = "Adı Soyadı / Oda Sicil No / Kaşe / İmza";
        ws.Cell(r, sigMid + 1).Style.Font.FontSize = 9;
        ws.Cell(r, sigMid + 1).Style.Font.FontColor = TextMuted;
        ws.Cell(r, sigMid + 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        // Kolon genişlikleri & Sayfa yazdırma ayarı (A4 Dikey, 1 sayfa genişliğinde)
        ws.Column(colCode).Width = 14;
        ws.Column(colName).Width = 46;
        ws.Column(colNoteRef).Width = 9;
        if (hasPrev)
            ws.Column(colPrevTry).Width = 18;
        ws.Column(colTry).Width = 18;
        ws.Column(colUsd).Width = 16;
        ws.Column(colPct).Width = 13;
        ws.Column(colNote).Width = 34;

        ws.Column(colCode).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(colNoteRef).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.SheetView.FreezeRows(headerRow);
        ConfigureA4Print(ws, landscape: false);
    }

    private static void ApplySubtotalFormula(
        IXLWorksheet ws,
        int row,
        int col,
        string c,
        string sectionCode,
        Dictionary<string, int> map)
    {
        string? formula = sectionCode switch
        {
            "C" when map.TryGetValue("A", out var a) && map.TryGetValue("B", out var b)
                => $"{c}{a}-{c}{b}",
            "S1" when map.TryGetValue("C", out var sc) && map.TryGetValue("D", out var d)
                => $"{c}{sc}-{c}{d}",
            "S2" when map.TryGetValue("S1", out var s1) && map.TryGetValue("E", out var e)
                => $"{c}{s1}-{c}{e}",
            "S3" when map.TryGetValue("S2", out var s2) && map.TryGetValue("F", out var f) && map.TryGetValue("G", out var g) && map.TryGetValue("H", out var h)
                => $"{c}{s2}+{c}{f}-{c}{g}-{c}{h}",
            "S4" when map.TryGetValue("S3", out var s3) && map.TryGetValue("I", out var i) && map.TryGetValue("J", out var j)
                => $"{c}{s3}+{c}{i}-{c}{j}",
            "S5" when map.TryGetValue("S4", out var s4) && map.TryGetValue("K", out var k)
                => $"{c}{s4}-{c}{k}",
            _ => null
        };

        if (formula is not null)
            ws.Cell(row, col).FormulaA1 = formula;
    }

    private static void BuildTaxAndReconciliationSheet(IXLWorksheet ws, IncomeStatementDocument doc)
    {
        var tb = doc.TaxBridge;
        var rec = doc.Reconciliation;

        ws.Range("A1:D1").Merge();
        ws.Cell("A1").Value = "VERGİ KÖPRÜSÜ (690 → 691 → 692) VE ETSY MUTABAKAT KÖPRÜSÜ";
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A1").Style.Font.FontSize = 13;
        ws.Cell("A1").Style.Font.FontColor = XLColor.White;
        ws.Cell("A1").Style.Fill.BackgroundColor = NavyDark;
        ws.Row(1).Height = 26;

        // ── 1. VERGİ KÖPRÜSÜ ────────────────────────────────────────────────────
        int r = 3;
        ws.Range(r, 1, r, 3).Merge();
        ws.Cell(r, 1).Value = $"1. TİCARİ KÂRDAN MALİ KÂRA GEÇİŞ ({tb.TaxRegimeLabel})";
        ws.Cell(r, 1).Style.Font.Bold = true;
        ws.Cell(r, 1).Style.Fill.BackgroundColor = SectionBg;
        r++;

        ws.Cell(r, 1).Value = "KALEM";
        ws.Cell(r, 2).Value = "TUTAR (₺)";
        ws.Cell(r, 3).Value = "AÇIKLAMA";
        StyleSubHeader(ws.Range(r, 1, r, 3));
        r++;

        int row690 = r;
        WriteTaxRow(ws, r++, "690 Dönem Kârı / Zararı (Ticari Kâr)", tb.CommercialProfit690Try, "Gelir tablosu vergi öncesi ticari kâr");
        int rowKkeg = r;
        WriteTaxRow(ws, r++, "(+) 950 Kanunen Kabul Edilmeyen Giderler (KKEG)", tb.KkegAdditions950Try, "Vergi matrahına ilave edilen giderler");
        int rowExport = r;
        WriteTaxRow(ws, r++, "(-) E-İhracat Kazanç İstisnası", tb.EExportExemptionDeductionTry, $"İhracat payı %{tb.ExportSalesSharePct:N1} × İstisna %{tb.EExportExemptionRatePct:N1}");
        int rowBagkur = r;
        WriteTaxRow(ws, r++, "(-) 890 Bağ-Kur Prim İndirimi", tb.BagkurDeductionTry, "Ödenen Bağ-Kur primleri");
        int rowYoung = r;
        WriteTaxRow(ws, r++, "(-) Genç Girişimci Kazanç İstisnası (GVK Mük. Md. 20)", tb.YoungEntrepreneurAppliedInPeriodTry,
            tb.YoungEntrepreneurModeEnabled
                ? $"Yıllık limit ₺{tb.YoungEntrepreneurAnnualLimitTry:N2} | Kalan ₺{tb.YoungEntrepreneurRemainingTry:N2}"
                : "Devre dışı");

        int rowBase = r;
        ws.Cell(r, 1).Value = "(=) Vergi Matrahı (Mali Kâr)";
        ws.Cell(r, 2).FormulaA1 = $"MAX(0, B{row690}+B{rowKkeg}-B{rowExport}-B{rowBagkur}-B{rowYoung})";
        ws.Cell(r, 2).Style.NumberFormat.Format = TryFormat;
        ws.Cell(r, 3).Value = "Formüllü matrah hesabı";
        ws.Range(r, 1, r, 3).Style.Font.Bold = true;
        ws.Range(r, 1, r, 3).Style.Fill.BackgroundColor = SubtotalBg;
        r++;

        int row691 = r;
        WriteTaxRow(ws, r++, "(-) 691 Dönem Kârı Vergi Karşılığı", tb.EstimatedTax691Try, $"Efektif vergi oranı: %{tb.EffectiveTaxRatePct:N2}");

        ws.Cell(r, 1).Value = "(=) 692 DÖNEM NET KÂRI / ZARARI";
        ws.Cell(r, 2).FormulaA1 = $"B{row690}-B{row691}";
        ws.Cell(r, 2).Style.NumberFormat.Format = TryFormat;
        ws.Cell(r, 3).Value = $"Genç Girişimci vergi tasarrufu: ₺{tb.YoungEntrepreneurTaxSavingsTry:N2}";
        ws.Range(r, 1, r, 3).Style.Font.Bold = true;
        ws.Range(r, 1, r, 3).Style.Fill.BackgroundColor = doc.PeriodNetProfit692Try >= 0 ? FinalBg : FinalLossBg;
        ws.Range(r, 1, r, 3).Style.Border.BottomBorder = XLBorderStyleValues.Double;
        r += 2;

        // ── 2. GVK VERGİ DİLİMLERİ ──────────────────────────────────────────────
        if (tb.BracketBreakdown.Count > 0)
        {
            ws.Range(r, 1, r, 4).Merge();
            ws.Cell(r, 1).Value = "2. GELİR VERGİSİ DİLİM DAĞILIMI";
            ws.Cell(r, 1).Style.Font.Bold = true;
            ws.Cell(r, 1).Style.Fill.BackgroundColor = SectionBg;
            r++;

            ws.Cell(r, 1).Value = "DİLİM";
            ws.Cell(r, 2).Value = "MATRAH DİLİMİ (₺)";
            ws.Cell(r, 3).Value = "ORAN (%)";
            ws.Cell(r, 4).Value = "HESAPLANAN VERGİ (₺)";
            StyleSubHeader(ws.Range(r, 1, r, 4));
            r++;

            int firstB = r;
            foreach (var b in tb.BracketBreakdown)
            {
                ws.Cell(r, 1).Value = b.BracketLabel;
                ws.Cell(r, 2).Value = (double)b.TaxableSliceTry;
                ws.Cell(r, 2).Style.NumberFormat.Format = TryFormat;
                ws.Cell(r, 3).Value = (double)(b.RatePct / 100m);
                ws.Cell(r, 3).Style.NumberFormat.Format = PctFormat;
                ws.Cell(r, 4).FormulaA1 = $"ROUND(B{r}*C{r},2)";
                ws.Cell(r, 4).Style.NumberFormat.Format = TryFormat;
                r++;
            }
            int lastB = r - 1;
            ws.Cell(r, 1).Value = "TOPLAM";
            ws.Cell(r, 2).FormulaA1 = $"SUM(B{firstB}:B{lastB})";
            ws.Cell(r, 2).Style.NumberFormat.Format = TryFormat;
            ws.Cell(r, 4).FormulaA1 = $"SUM(D{firstB}:D{lastB})";
            ws.Cell(r, 4).Style.NumberFormat.Format = TryFormat;
            ws.Range(r, 1, r, 4).Style.Font.Bold = true;
            ws.Range(r, 1, r, 4).Style.Fill.BackgroundColor = SubtotalBg;
            r += 2;
        }

        // ── 3. CANLI ETSY KARTLARI MUTABAKAT KÖPRÜSÜ ───────────────────────────
        ws.Range(r, 1, r, 3).Merge();
        ws.Cell(r, 1).Value = "3. CANLI ETSY KARTLARI İLE RESMİ GELİR TABLOSU MUTABAKATI";
        ws.Cell(r, 1).Style.Font.Bold = true;
        ws.Cell(r, 1).Style.Fill.BackgroundColor = SectionBg;
        r++;

        ws.Cell(r, 1).Value = "MUTABAKAT ADIMI";
        ws.Cell(r, 2).Value = "TUTAR (₺)";
        ws.Cell(r, 3).Value = "NOT";
        StyleSubHeader(ws.Range(r, 1, r, 3));
        r++;

        int recStart = r;
        WriteTaxRow(ws, r++, "Etsy Sipariş Net Kârı (Katkı Kârı)", rec.EtsyContributionProfitTry, "Canlı Etsy defteri + sipariş maliyeti");
        WriteTaxRow(ws, r++, "(-) 689 İptal/İade Maliyet Ayrışması", -rec.SeparatedCanceledCostLossTry, "İptal sipariş maliyet etkisi");
        WriteTaxRow(ws, r++, "(-) Etsy Dışı İşletme Giderleri (Net)", -rec.NonEtsyOperatingExpensesTry, "Manuel gider/gelir fişleri");
        WriteTaxRow(ws, r++, "(-) Duran Varlık Amortisman Payı (257)", -rec.DepreciationExpenseTry, "3D yazıcı & demirbaş amortismanı");
        WriteTaxRow(ws, r++, "(+/-) Net Kur Farkı (646 - 656)", rec.FxGainLossNetTry, "Döviz çevrim ve ödeme kur farkı");
        WriteTaxRow(ws, r++, "(+/-) Olağandışı Net (671/679 - 680/681/689)", rec.ExtraordinaryNetTry, "Olağandışı gelir/gider neti");
        int recEnd = r - 1;

        ws.Cell(r, 1).Value = "(=) 690 TİCARİ KÂR (MUTABAKAT)";
        ws.Cell(r, 2).FormulaA1 = $"SUM(B{recStart}:B{recEnd})";
        ws.Cell(r, 2).Style.NumberFormat.Format = TryFormat;
        ws.Cell(r, 3).Value = $"Resmi 690: ₺{rec.CommercialProfit690Try:N2}";
        ws.Range(r, 1, r, 3).Style.Font.Bold = true;
        ws.Range(r, 1, r, 3).Style.Fill.BackgroundColor = SubtotalBg;

        ws.Column(1).Width = 44;
        ws.Column(2).Width = 20;
        ws.Column(3).Width = 44;
        ws.Column(4).Width = 22;
        ConfigureA4Print(ws, landscape: false);
    }

    private static void BuildMuavinDetailsSheet(IXLWorksheet ws, IncomeStatementDocument doc)
    {
        ws.Range("A1:H1").Merge();
        ws.Cell("A1").Value = "HESAP DETAY DÖKÜMÜ (MUAVİN KAYNAK KAYITLARI)";
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A1").Style.Font.FontSize = 13;
        ws.Cell("A1").Style.Font.FontColor = XLColor.White;
        ws.Cell("A1").Style.Fill.BackgroundColor = NavyDark;
        ws.Row(1).Height = 26;

        int headerRow = 3;
        ws.Cell(headerRow, 1).Value = "HESAP KODU";
        ws.Cell(headerRow, 2).Value = "HESAP ADI";
        ws.Cell(headerRow, 3).Value = "TARİH";
        ws.Cell(headerRow, 4).Value = "BELGE / SİPARİŞ NO";
        ws.Cell(headerRow, 5).Value = "KAYNAK TÜRÜ";
        ws.Cell(headerRow, 6).Value = "AÇIKLAMA";
        ws.Cell(headerRow, 7).Value = "TUTAR (₺)";
        ws.Cell(headerRow, 8).Value = "TUTAR ($)";
        StyleSubHeader(ws.Range(headerRow, 1, headerRow, 8));

        int r = headerRow + 1;
        int firstDataRow = r;

        foreach (var line in doc.AllLines.Where(l => !l.IsSubtotal && l.Sources.Count > 0))
        {
            foreach (var src in line.Sources)
            {
                ws.Cell(r, 1).Value = line.AccountCode;
                ws.Cell(r, 2).Value = line.AccountName;
                ws.Cell(r, 3).Value = src.Date.ToOffset(TimeSpan.FromHours(3)).ToString("dd.MM.yyyy");
                ws.Cell(r, 4).Value = src.Reference;
                ws.Cell(r, 5).Value = src.SourceKind;
                ws.Cell(r, 6).Value = src.Description;
                ws.Cell(r, 7).Value = (double)src.AmountTry;
                ws.Cell(r, 7).Style.NumberFormat.Format = TryFormat;
                ws.Cell(r, 8).Value = (double)src.AmountUsd;
                ws.Cell(r, 8).Style.NumberFormat.Format = UsdFormat;

                if ((r - firstDataRow) % 2 == 1)
                    ws.Range(r, 1, r, 8).Style.Fill.BackgroundColor = ZebraBg;
                r++;
            }
        }

        if (r > firstDataRow)
        {
            int lastDataRow = r - 1;
            ws.Cell(r, 1).Value = "TOPLAM";
            ws.Cell(r, 6).Value = $"{lastDataRow - firstDataRow + 1} kaynak kayıt";
            ws.Cell(r, 7).FormulaA1 = $"SUM(G{firstDataRow}:G{lastDataRow})";
            ws.Cell(r, 7).Style.NumberFormat.Format = TryFormat;
            ws.Cell(r, 8).FormulaA1 = $"SUM(H{firstDataRow}:H{lastDataRow})";
            ws.Cell(r, 8).Style.NumberFormat.Format = UsdFormat;
            ws.Range(r, 1, r, 8).Style.Font.Bold = true;
            ws.Range(r, 1, r, 8).Style.Fill.BackgroundColor = SubtotalBg;
        }
        else
        {
            ws.Range(r, 1, r, 8).Merge();
            ws.Cell(r, 1).Value = "Bu dönemde muavin kaynak kaydı bulunmamaktadır.";
            ws.Cell(r, 1).Style.Font.Italic = true;
        }

        ws.Column(1).Width = 12;
        ws.Column(2).Width = 30;
        ws.Column(3).Width = 13;
        ws.Column(4).Width = 18;
        ws.Column(5).Width = 22;
        ws.Column(6).Width = 38;
        ws.Column(7).Width = 16;
        ws.Column(8).Width = 15;
        ws.SheetView.FreezeRows(headerRow);
        ConfigureA4Print(ws, landscape: true);
    }

    private static void BuildClosingVouchersSheet(IXLWorksheet ws, IncomeStatementDocument doc)
    {
        ws.Range("A1:F1").Merge();
        ws.Cell("A1").Value = "YANSITMA VE DÖNEM SONU KAPANIŞ YEVMİYE FİŞLERİ (690–692)";
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A1").Style.Font.FontSize = 13;
        ws.Cell("A1").Style.Font.FontColor = XLColor.White;
        ws.Cell("A1").Style.Fill.BackgroundColor = NavyDark;
        ws.Row(1).Height = 26;

        int r = 3;
        if (doc.ClosingVouchers.Count == 0)
        {
            ws.Range(r, 1, r, 6).Merge();
            ws.Cell(r, 1).Value = "Bu dönem için kapanış yevmiye fişi oluşmamıştır.";
            ws.Cell(r, 1).Style.Font.Italic = true;
        }
        else
        {
            foreach (var v in doc.ClosingVouchers)
            {
                ws.Range(r, 1, r, 6).Merge();
                ws.Cell(r, 1).Value = $"FİŞ #{v.VoucherNo} — {v.Title} ({v.Explanation})";
                ws.Cell(r, 1).Style.Font.Bold = true;
                ws.Cell(r, 1).Style.Fill.BackgroundColor = SectionBg;
                r++;

                ws.Cell(r, 1).Value = "HESAP KODU";
                ws.Cell(r, 2).Value = "HESAP ADI";
                ws.Cell(r, 3).Value = "AÇIKLAMA";
                ws.Cell(r, 4).Value = "BORÇ (₺)";
                ws.Cell(r, 5).Value = "ALACAK (₺)";
                ws.Cell(r, 6).Value = "DURUM";
                StyleSubHeader(ws.Range(r, 1, r, 6));
                r++;

                int firstLine = r;
                foreach (var l in v.Lines)
                {
                    ws.Cell(r, 1).Value = l.AccountCode;
                    ws.Cell(r, 2).Value = l.AccountName;
                    ws.Cell(r, 3).Value = l.Description;
                    ws.Cell(r, 4).Value = (double)l.DebitTry;
                    ws.Cell(r, 4).Style.NumberFormat.Format = TryFormat;
                    ws.Cell(r, 5).Value = (double)l.CreditTry;
                    ws.Cell(r, 5).Style.NumberFormat.Format = TryFormat;
                    r++;
                }
                int lastLine = r - 1;

                ws.Cell(r, 1).Value = "FİŞ TOPLAMI";
                ws.Cell(r, 4).FormulaA1 = $"SUM(D{firstLine}:D{lastLine})";
                ws.Cell(r, 4).Style.NumberFormat.Format = TryFormat;
                ws.Cell(r, 5).FormulaA1 = $"SUM(E{firstLine}:E{lastLine})";
                ws.Cell(r, 5).Style.NumberFormat.Format = TryFormat;
                ws.Cell(r, 6).FormulaA1 = $"IF(ABS(D{r}-E{r})<0.01,\"DENGELİ\",\"FARKLI\")";
                ws.Range(r, 1, r, 6).Style.Font.Bold = true;
                ws.Range(r, 1, r, 6).Style.Fill.BackgroundColor = SubtotalBg;
                r += 2;
            }
        }

        ws.Column(1).Width = 14;
        ws.Column(2).Width = 34;
        ws.Column(3).Width = 36;
        ws.Column(4).Width = 17;
        ws.Column(5).Width = 17;
        ws.Column(6).Width = 13;
        ConfigureA4Print(ws, landscape: false);
    }

    private static void WriteMetaRow(IXLWorksheet ws, int row, string leftLabel, string leftVal, string rightLabel, string rightVal, int totalCols)
    {
        int mid = Math.Max(4, totalCols - 3);
        ws.Cell(row, 1).Value = leftLabel;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Range(row, 2, row, mid - 1).Merge();
        ws.Cell(row, 2).Value = leftVal;

        ws.Cell(row, mid).Value = rightLabel;
        ws.Cell(row, mid).Style.Font.Bold = true;
        ws.Range(row, mid + 1, row, totalCols).Merge();
        ws.Cell(row, mid + 1).Value = rightVal;

        var range = ws.Range(row, 1, row, totalCols);
        range.Style.Fill.BackgroundColor = MetaBg;
        range.Style.Font.FontSize = 9.5;
        range.Style.Border.BottomBorder = XLBorderStyleValues.Hair;
        range.Style.Border.BottomBorderColor = BorderGray;
        ws.Row(row).Height = 19;
    }

    private static void WriteTaxRow(IXLWorksheet ws, int row, string label, decimal amount, string note)
    {
        ws.Cell(row, 1).Value = label;
        ws.Cell(row, 2).Value = (double)amount;
        ws.Cell(row, 2).Style.NumberFormat.Format = TryFormat;
        ws.Cell(row, 3).Value = note;
        ws.Range(row, 1, row, 3).Style.Border.BottomBorder = XLBorderStyleValues.Hair;
        ws.Range(row, 1, row, 3).Style.Border.BottomBorderColor = BorderGray;
    }

    private static void FormatMoneyCells(IXLWorksheet ws, int row, int colPrevTry, int colTry, int colUsd, int colPct)
    {
        if (colPrevTry > 0)
        {
            ws.Cell(row, colPrevTry).Style.NumberFormat.Format = TryFormat;
            ws.Cell(row, colPrevTry).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }
        ws.Cell(row, colTry).Style.NumberFormat.Format = TryFormat;
        ws.Cell(row, colTry).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        ws.Cell(row, colUsd).Style.NumberFormat.Format = UsdFormat;
        ws.Cell(row, colUsd).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        ws.Cell(row, colPct).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
    }

    private static void StyleSubHeader(IXLRange range)
    {
        range.Style.Font.Bold = true;
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Fill.BackgroundColor = NavyHeader;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
    }

    private static void ConfigureA4Print(IXLWorksheet ws, bool landscape)
    {
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.PageOrientation = landscape ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.Margins.Left = 0.4;
        ws.PageSetup.Margins.Right = 0.4;
        ws.PageSetup.Margins.Top = 0.5;
        ws.PageSetup.Margins.Bottom = 0.5;
    }

    private static string FormatTaxIdentity(string? taxOffice, string? taxNumber)
    {
        if (string.IsNullOrWhiteSpace(taxOffice) && string.IsNullOrWhiteSpace(taxNumber))
            return "................................................";
        if (string.IsNullOrWhiteSpace(taxOffice))
            return $"VKN/TCKN: {taxNumber}";
        if (string.IsNullOrWhiteSpace(taxNumber))
            return taxOffice;
        return $"{taxOffice} / {taxNumber}";
    }
}
