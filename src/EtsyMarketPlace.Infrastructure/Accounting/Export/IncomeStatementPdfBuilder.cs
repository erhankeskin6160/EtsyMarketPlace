#pragma warning disable CS0618

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;
using SkiaSharp;

namespace EtsyMarketPlace.Infrastructure.Accounting.Export;

/// <summary>
/// SkiaSharp vektörel motoru ile çok sayfalı, A4 resmi Logo/Zirve formatında
/// MSUGT (600–692) Ayrıntılı Gelir Tablosu PDF belgesi üretir.
/// Windows ve Linux VDS üzerinde ek tarayıcı/Chromium bağımlılığı olmadan çalışır.
/// </summary>
internal static class IncomeStatementPdfBuilder
{
    private const float PageWidth = 595f;  // A4 pt
    private const float PageHeight = 842f; // A4 pt
    private const float MarginX = 32f;
    private const float MarginTop = 30f;
    private const float MarginBottom = 40f;
    private const float ContentWidth = PageWidth - (MarginX * 2f);

    private static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

    private static readonly SKColor NavyDark = new(15, 23, 42);
    private static readonly SKColor NavyHeader = new(30, 58, 95);
    private static readonly SKColor AccentBlue = new(37, 99, 235);
    private static readonly SKColor SectionBg = new(232, 238, 245);
    private static readonly SKColor SubtotalBg = new(219, 234, 254);
    private static readonly SKColor FinalPosBg = new(220, 252, 231);
    private static readonly SKColor FinalNegBg = new(254, 226, 226);
    private static readonly SKColor ZebraBg = new(248, 250, 252);
    private static readonly SKColor MetaBg = new(241, 245, 249);
    private static readonly SKColor BorderGray = new(203, 213, 225);
    private static readonly SKColor TextDark = new(15, 23, 42);
    private static readonly SKColor TextMuted = new(71, 85, 105);
    private static readonly SKColor RedDed = new(185, 28, 28);
    private static readonly SKColor GreenPos = new(21, 128, 61);

    public static byte[] Build(
        IncomeStatementResponseDto data,
        IncomeStatementExportOptions options,
        IncomeStatementDocument? prev)
    {
        var doc = data.Statement;
        bool hasPrev = prev is not null;
        var prevMap = prev is not null
            ? prev.AllLines.ToDictionary(l => l.AccountCode, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, TdhpAccountLine>(StringComparer.OrdinalIgnoreCase);

        using var ms = new MemoryStream();
        var metadata = new SKDocumentPdfMetadata
        {
            Title = $"Ayrıntılı Gelir Tablosu (MSUGT 600-692) — {doc.ShopId}",
            Author = options.CompanyTitle ?? $"Etsy Mağaza #{doc.ShopId}",
            Subject = "Tekdüzen Hesap Planı Resmi Ayrıntılı Gelir Tablosu",
            Creator = "EtsyMarketPlace Muhasebe Motoru"
        };

        using var pdf = SKDocument.CreatePdf(ms, metadata);
        using var regularFace = ResolveTypeface(bold: false);
        using var boldFace = ResolveTypeface(bold: true);

        var writer = new PdfWriter(pdf, regularFace, boldFace);
        writer.StartPage();

        // ── 1. ÜST BANNER ───────────────────────────────────────────────────────
        DrawTopBanner(writer, doc, options);

        // ── 2. FİRMA & DÖNEM KÜNYESİ ────────────────────────────────────────────
        DrawMetadataBox(writer, doc, options, prev);

        // ── 3. ANA MSUGT 600–692 GELİR TABLOSU ──────────────────────────────────
        DrawStatementTableHeader(writer, hasPrev);

        foreach (var sec in doc.Sections)
        {
            bool isSingleSubtotal = sec.Lines.Count == 1 && sec.Lines[0].IsSubtotal;
            if (isSingleSubtotal)
            {
                var line = sec.Lines[0];
                float rowH = line.IsFinalResult ? 20f : 17f;
                writer.EnsureSpace(rowH + 4f, () => DrawStatementTableHeader(writer, hasPrev));

                decimal? pVal = hasPrev
                    ? (prevMap.TryGetValue(line.AccountCode, out var pl) ? pl.SignedAmountTry : 0m)
                    : null;

                DrawStatementRow(
                    writer,
                    rowH,
                    line.AccountCode,
                    line.AccountName,
                    pVal,
                    line.SignedAmountTry,
                    line.SignedAmountUsd,
                    line.ShareOfNetSalesPct,
                    hasPrev,
                    isBold: true,
                    isIndented: false,
                    isDeduction: line.SignedAmountTry < 0m,
                    bgColor: line.IsFinalResult
                        ? (line.SignedAmountTry >= 0m ? FinalPosBg : FinalNegBg)
                        : SubtotalBg,
                    isFinal: line.IsFinalResult);
                continue;
            }

            // Bölüm Başlık Satırı
            writer.EnsureSpace(16f + 15f, () => DrawStatementTableHeader(writer, hasPrev));
            decimal? pSecVal = hasPrev && prev is not null
                ? (prev.Sections.FirstOrDefault(s => s.SectionCode == sec.SectionCode)?.TotalTry ?? 0m)
                : null;
            decimal secPct = doc.NetSalesTry != 0m ? Math.Round((sec.TotalTry / Math.Abs(doc.NetSalesTry)) * 100m, 1) : 0m;

            DrawStatementRow(
                writer,
                16f,
                sec.SectionCode,
                sec.Title,
                pSecVal,
                sec.IsDeductionSection ? -sec.TotalTry : sec.TotalTry,
                sec.IsDeductionSection ? -sec.TotalUsd : sec.TotalUsd,
                secPct,
                hasPrev,
                isBold: true,
                isIndented: false,
                isDeduction: sec.IsDeductionSection && sec.TotalTry > 0m,
                bgColor: SectionBg,
                isFinal: false);

            for (int i = 0; i < sec.Lines.Count; i++)
            {
                var line = sec.Lines[i];
                writer.EnsureSpace(14.5f, () => DrawStatementTableHeader(writer, hasPrev));

                decimal? pVal = hasPrev
                    ? (prevMap.TryGetValue(line.AccountCode, out var pl) ? pl.AmountTry : 0m)
                    : null;

                DrawStatementRow(
                    writer,
                    14.5f,
                    line.AccountCode,
                    line.AccountName,
                    pVal.HasValue && line.IsDeduction ? -pVal.Value : pVal,
                    line.IsDeduction ? -line.AmountTry : line.AmountTry,
                    line.IsDeduction ? -line.AmountUsd : line.AmountUsd,
                    line.ShareOfNetSalesPct,
                    hasPrev,
                    isBold: false,
                    isIndented: true,
                    isDeduction: line.IsDeduction && line.AmountTry > 0m,
                    bgColor: i % 2 == 1 ? ZebraBg : SKColors.White,
                    isFinal: false);
            }
        }

        writer.Y += 12f;

        // ── 4. VERGİ KÖPRÜSÜ & MUTABAKAT ÖZETİ ──────────────────────────────────
        DrawTaxAndReconciliationSummary(writer, doc);

        // ── 5. KAPANIŞ FİŞLERİ ÖZETİ ────────────────────────────────────────────
        if (doc.ClosingVouchers.Count > 0)
        {
            DrawClosingVouchers(writer, doc);
        }

        // ── 6. DİPNOTLAR & İMZA BLOĞU ───────────────────────────────────────────
        if (data.DataCompletenessNotes.Count > 0)
        {
            DrawNotes(writer, data.DataCompletenessNotes);
        }

        DrawSignatureBlock(writer);

        writer.FinishCurrentPage();
        pdf.Close();
        return ms.ToArray();
    }

    private static void DrawTopBanner(PdfWriter w, IncomeStatementDocument doc, IncomeStatementExportOptions options)
    {
        float bannerH = 52f;
        var rect = new SKRect(MarginX, w.Y, PageWidth - MarginX, w.Y + bannerH);
        using var bg = new SKPaint { Color = NavyDark, Style = SKPaintStyle.Fill };
        w.Canvas.DrawRect(rect, bg);

        using var accent = new SKPaint { Color = AccentBlue, Style = SKPaintStyle.Fill };
        w.Canvas.DrawRect(MarginX, w.Y + bannerH - 3f, ContentWidth, 3f, accent);

        w.DrawText("AYRINTILI GELİR TABLOSU", MarginX + 12f, w.Y + 21f, 13.5f, SKColors.White, bold: true);
        w.DrawText("MSUGT 1 No.lu Tebliğ / Tekdüzen Hesap Planı (600–692)", MarginX + 12f, w.Y + 37f, 8.5f, new SKColor(203, 213, 225), bold: false);

        var trStart = doc.StartDate.ToOffset(TimeSpan.FromHours(3));
        var trEnd = doc.EndDate.ToOffset(TimeSpan.FromHours(3));
        var nowTr = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3));
        w.DrawTextRight($"Dönem: {trStart:dd.MM.yyyy} — {trEnd:dd.MM.yyyy}", PageWidth - MarginX - 12f, w.Y + 21f, 8.5f, SKColors.White, bold: true);
        w.DrawTextRight($"Düzenleme: {nowTr:dd.MM.yyyy HH:mm}", PageWidth - MarginX - 12f, w.Y + 36f, 8f, new SKColor(203, 213, 225), bold: false);

        w.Y += bannerH + 8f;
    }

    private static void DrawMetadataBox(PdfWriter w, IncomeStatementDocument doc, IncomeStatementExportOptions options, IncomeStatementDocument? prev)
    {
        float rowH = 15f;
        int rows = prev is not null ? 3 : 2;
        float totalH = rowH * rows;

        using var bg = new SKPaint { Color = MetaBg, Style = SKPaintStyle.Fill };
        using var border = new SKPaint { Color = BorderGray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f };
        var box = new SKRect(MarginX, w.Y, PageWidth - MarginX, w.Y + totalH);
        w.Canvas.DrawRect(box, bg);
        w.Canvas.DrawRect(box, border);

        float midX = MarginX + ContentWidth * 0.52f;
        var company = string.IsNullOrWhiteSpace(options.CompanyTitle) ? $"Etsy Mağaza #{doc.ShopId}" : options.CompanyTitle!;
        var taxId = FormatTaxIdentity(options.TaxOffice, options.TaxNumber);

        w.DrawText("İşletme / Unvan:", MarginX + 6f, w.Y + 10.5f, 7.8f, TextMuted, bold: true);
        w.DrawText(Truncate(company, 40), MarginX + 82f, w.Y + 10.5f, 7.8f, TextDark, bold: false);
        w.DrawText("Ortalama Kur:", midX, w.Y + 10.5f, 7.8f, TextMuted, bold: true);
        w.DrawText($"1 USD = {doc.AverageExchangeRate.ToString("N4", TrCulture)} ₺", midX + 68f, w.Y + 10.5f, 7.8f, TextDark, bold: false);

        w.DrawText("Vergi D. / VKN:", MarginX + 6f, w.Y + rowH + 10.5f, 7.8f, TextMuted, bold: true);
        w.DrawText(Truncate(taxId, 40), MarginX + 82f, w.Y + rowH + 10.5f, 7.8f, TextDark, bold: false);
        w.DrawText("Vergi Rejimi:", midX, w.Y + rowH + 10.5f, 7.8f, TextMuted, bold: true);
        w.DrawText(Truncate(doc.TaxBridge.TaxRegimeLabel, 34), midX + 68f, w.Y + rowH + 10.5f, 7.8f, TextDark, bold: false);

        if (prev is not null)
        {
            var pStart = prev.StartDate.ToOffset(TimeSpan.FromHours(3));
            var pEnd = prev.EndDate.ToOffset(TimeSpan.FromHours(3));
            w.DrawText("Önceki Dönem:", MarginX + 6f, w.Y + rowH * 2f + 10.5f, 7.8f, TextMuted, bold: true);
            w.DrawText($"{pStart:dd.MM.yyyy} — {pEnd:dd.MM.yyyy}", MarginX + 82f, w.Y + rowH * 2f + 10.5f, 7.8f, TextDark, bold: false);
            w.DrawText("Para Birimi:", midX, w.Y + rowH * 2f + 10.5f, 7.8f, TextMuted, bold: true);
            w.DrawText("TRY (₺) / USD ($)", midX + 68f, w.Y + rowH * 2f + 10.5f, 7.8f, TextDark, bold: false);
        }

        w.Y += totalH + 8f;
    }

    private static void DrawStatementTableHeader(PdfWriter w, bool hasPrev)
    {
        float h = 18f;
        using var bg = new SKPaint { Color = NavyHeader, Style = SKPaintStyle.Fill };
        w.Canvas.DrawRect(MarginX, w.Y, ContentWidth, h, bg);

        var cols = GetColumns(hasPrev);
        float textY = w.Y + 12f;
        w.DrawText("KOD", cols.CodeX + 4f, textY, 7.5f, SKColors.White, bold: true);
        w.DrawText("MSUGT GELİR TABLOSU KALEMLERİ", cols.NameX, textY, 7.5f, SKColors.White, bold: true);
        if (hasPrev)
            w.DrawTextRight("ÖNCEKİ (₺)", cols.PrevRightX, textY, 7.5f, SKColors.White, bold: true);
        w.DrawTextRight("CARİ DÖNEM (₺)", cols.TryRightX, textY, 7.5f, SKColors.White, bold: true);
        w.DrawTextRight("CARİ ($)", cols.UsdRightX, textY, 7.5f, SKColors.White, bold: true);
        w.DrawTextRight("PAY %", cols.PctRightX, textY, 7.5f, SKColors.White, bold: true);

        w.Y += h;
    }

    private static void DrawStatementRow(
        PdfWriter w,
        float rowH,
        string code,
        string name,
        decimal? prevTry,
        decimal amountTry,
        decimal amountUsd,
        decimal pct,
        bool hasPrev,
        bool isBold,
        bool isIndented,
        bool isDeduction,
        SKColor bgColor,
        bool isFinal)
    {
        var cols = GetColumns(hasPrev);
        using var bg = new SKPaint { Color = bgColor, Style = SKPaintStyle.Fill };
        w.Canvas.DrawRect(MarginX, w.Y, ContentWidth, rowH, bg);

        using var linePaint = new SKPaint
        {
            Color = isFinal ? NavyDark : BorderGray,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = isFinal ? 1.1f : 0.45f
        };
        w.Canvas.DrawLine(MarginX, w.Y + rowH, PageWidth - MarginX, w.Y + rowH, linePaint);
        if (isFinal)
        {
            w.Canvas.DrawLine(MarginX, w.Y + rowH - 2.2f, PageWidth - MarginX, w.Y + rowH - 2.2f, linePaint);
        }

        float fontSize = isFinal ? 8.3f : (isBold ? 7.8f : 7.5f);
        float textY = w.Y + (rowH * 0.68f);

        SKColor tryColor = isDeduction ? RedDed : (isFinal ? GreenPos : TextDark);
        int maxNameChars = hasPrev ? 44 : 56;

        w.DrawText(Truncate(code, 10), cols.CodeX + 4f, textY, fontSize, TextDark, isBold);
        w.DrawText(Truncate(name, maxNameChars), cols.NameX + (isIndented ? 10f : 0f), textY, fontSize, TextDark, isBold);

        if (hasPrev && prevTry.HasValue)
            w.DrawTextRight(FmtTry(prevTry.Value), cols.PrevRightX, textY, fontSize, prevTry.Value < 0m ? RedDed : TextMuted, isBold);

        w.DrawTextRight(FmtTry(amountTry), cols.TryRightX, textY, fontSize, tryColor, isBold);
        w.DrawTextRight(FmtUsd(amountUsd), cols.UsdRightX, textY, fontSize, TextMuted, isBold);
        w.DrawTextRight($"%{pct.ToString("N1", TrCulture)}", cols.PctRightX, textY, fontSize, TextMuted, isBold);

        w.Y += rowH;
    }

    private static void DrawTaxAndReconciliationSummary(PdfWriter w, IncomeStatementDocument doc)
    {
        float needed = 138f;
        w.EnsureSpace(needed, null);

        float colGap = 12f;
        float boxW = (ContentWidth - colGap) / 2f;
        float startY = w.Y;

        var tb = doc.TaxBridge;
        var rec = doc.Reconciliation;

        DrawMiniBox(w, MarginX, startY, boxW, "VERGİ KÖPRÜSÜ (690 → 691 → 692)", new[]
        {
            ("690 Ticari Kâr / Zarar", FmtTry(tb.CommercialProfit690Try), false),
            ("(+) 950 KKEG İlaveleri", FmtTry(tb.KkegAdditions950Try), false),
            ("(-) E-İhracat İstisnası", FmtTry(-tb.EExportExemptionDeductionTry), false),
            ("(-) 890 Bağ-Kur İndirimi", FmtTry(-tb.BagkurDeductionTry), false),
            ("(-) Genç Girişimci İstisnası", FmtTry(-tb.YoungEntrepreneurAppliedInPeriodTry), false),
            ("(=) Vergi Matrahı", FmtTry(tb.TaxableBaseTry), true),
            ("(-) 691 Vergi Karşılığı", FmtTry(-tb.EstimatedTax691Try), false),
            ("(=) 692 Dönem Net Kârı", FmtTry(tb.PeriodNetProfit692Try), true)
        });

        DrawMiniBox(w, MarginX + boxW + colGap, startY, boxW, "ETSY KARTLARI MUTABAKAT KÖPRÜSÜ", new[]
        {
            ("Etsy Sipariş Net Kârı", FmtTry(rec.EtsyContributionProfitTry), false),
            ("(-) 689 İptal/İade Ayrışması", FmtTry(-rec.SeparatedCanceledCostLossTry), false),
            ("(-) Etsy Dışı Giderler (Net)", FmtTry(-rec.NonEtsyOperatingExpensesTry), false),
            ("(-) Amortisman Payı (257)", FmtTry(-rec.DepreciationExpenseTry), false),
            ("(+/-) Kur Farkı Net (646-656)", FmtTry(rec.FxGainLossNetTry), false),
            ("(+/-) Olağandışı Net", FmtTry(rec.ExtraordinaryNetTry), false),
            ("(=) 690 Ticari Kâr", FmtTry(rec.CommercialProfit690Try), true),
            ("(=) 692 Vergi Sonrası Net", FmtTry(rec.NetProfitAfterTax692Try), true)
        });

        w.Y = startY + needed + 6f;
    }

    private static void DrawMiniBox(PdfWriter w, float x, float y, float width, string title, (string Label, string Val, bool Bold)[] rows)
    {
        float headerH = 16f;
        float rowH = 14.5f;
        float totalH = headerH + rows.Length * rowH;

        using var hdrBg = new SKPaint { Color = NavyHeader, Style = SKPaintStyle.Fill };
        w.Canvas.DrawRect(x, y, width, headerH, hdrBg);
        w.DrawText(title, x + 6f, y + 11f, 7.5f, SKColors.White, bold: true);

        using var border = new SKPaint { Color = BorderGray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f };
        w.Canvas.DrawRect(x, y, width, totalH, border);

        float cy = y + headerH;
        for (int i = 0; i < rows.Length; i++)
        {
            var item = rows[i];
            if (item.Bold)
            {
                using var sb = new SKPaint { Color = SubtotalBg, Style = SKPaintStyle.Fill };
                w.Canvas.DrawRect(x + 0.5f, cy, width - 1f, rowH, sb);
            }
            else if (i % 2 == 1)
            {
                using var zb = new SKPaint { Color = ZebraBg, Style = SKPaintStyle.Fill };
                w.Canvas.DrawRect(x + 0.5f, cy, width - 1f, rowH, zb);
            }

            w.DrawText(item.Label, x + 6f, cy + 10f, 7.3f, TextDark, item.Bold);
            w.DrawTextRight(item.Val, x + width - 6f, cy + 10f, 7.3f, item.Val.StartsWith("(") ? RedDed : TextDark, item.Bold);
            cy += rowH;
        }
    }

    private static void DrawClosingVouchers(PdfWriter w, IncomeStatementDocument doc)
    {
        w.EnsureSpace(54f, null);
        w.DrawText("YANSITMA VE DÖNEM SONU KAPANIŞ FİŞLERİ (690–692)", MarginX, w.Y + 10f, 8.5f, NavyDark, bold: true);
        w.Y += 15f;

        foreach (var v in doc.ClosingVouchers)
        {
            float blockH = 16f + (v.Lines.Count + 1) * 13.5f + 6f;
            w.EnsureSpace(Math.Min(blockH, 120f), null);

            using var hdr = new SKPaint { Color = SectionBg, Style = SKPaintStyle.Fill };
            w.Canvas.DrawRect(MarginX, w.Y, ContentWidth, 15f, hdr);
            w.DrawText($"Fiş #{v.VoucherNo}: {Truncate(v.Title, 64)}", MarginX + 5f, w.Y + 10.5f, 7.5f, NavyDark, bold: true);
            w.DrawTextRight("BORÇ (₺)", PageWidth - MarginX - 88f, w.Y + 10.5f, 7.3f, NavyDark, bold: true);
            w.DrawTextRight("ALACAK (₺)", PageWidth - MarginX - 6f, w.Y + 10.5f, 7.3f, NavyDark, bold: true);
            w.Y += 15f;

            foreach (var l in v.Lines)
            {
                w.EnsureSpace(13.5f, null);
                w.DrawText($"{l.AccountCode}  {Truncate(l.AccountName, 54)}", MarginX + 6f, w.Y + 9.5f, 7.2f, TextDark, bold: false);
                if (l.DebitTry > 0m)
                    w.DrawTextRight(FmtTry(l.DebitTry), PageWidth - MarginX - 88f, w.Y + 9.5f, 7.2f, TextDark, bold: false);
                if (l.CreditTry > 0m)
                    w.DrawTextRight(FmtTry(l.CreditTry), PageWidth - MarginX - 6f, w.Y + 9.5f, 7.2f, TextDark, bold: false);

                using var line = new SKPaint { Color = BorderGray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.4f };
                w.Canvas.DrawLine(MarginX, w.Y + 13.5f, PageWidth - MarginX, w.Y + 13.5f, line);
                w.Y += 13.5f;
            }

            using var totBg = new SKPaint { Color = SubtotalBg, Style = SKPaintStyle.Fill };
            w.Canvas.DrawRect(MarginX, w.Y, ContentWidth, 14f, totBg);
            w.DrawText($"Fiş Toplamı ({(v.IsBalanced ? "Dengeli" : "Farklı")})", MarginX + 6f, w.Y + 10f, 7.3f, NavyDark, bold: true);
            w.DrawTextRight(FmtTry(v.TotalDebitTry), PageWidth - MarginX - 88f, w.Y + 10f, 7.3f, NavyDark, bold: true);
            w.DrawTextRight(FmtTry(v.TotalCreditTry), PageWidth - MarginX - 6f, w.Y + 10f, 7.3f, NavyDark, bold: true);
            w.Y += 19f;
        }
    }

    private static void DrawNotes(PdfWriter w, IReadOnlyList<string> notes)
    {
        float h = 16f + notes.Count * 12.5f + 6f;
        w.EnsureSpace(Math.Min(h, 90f), null);

        w.DrawText("DÖNEMSEL MUHASEBE NOTLARI VE DİPNOTLAR", MarginX, w.Y + 10f, 8f, NavyDark, bold: true);
        w.Y += 14f;

        foreach (var note in notes)
        {
            w.EnsureSpace(13f, null);
            w.DrawText($"• {Truncate(note, 118)}", MarginX + 4f, w.Y + 9f, 7.2f, TextMuted, bold: false);
            w.Y += 12.5f;
        }

        w.Y += 6f;
    }

    private static void DrawSignatureBlock(PdfWriter w)
    {
        w.EnsureSpace(66f, null);
        w.Y += 10f;

        using var sep = new SKPaint { Color = BorderGray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f };
        w.Canvas.DrawLine(MarginX, w.Y, PageWidth - MarginX, w.Y, sep);
        w.Y += 14f;

        float leftCenter = MarginX + ContentWidth * 0.25f;
        float rightCenter = MarginX + ContentWidth * 0.75f;

        w.DrawTextCentered("İŞLETME SAHİBİ / YETKİLİSİ", leftCenter, w.Y, 8f, NavyDark, bold: true);
        w.DrawTextCentered("SERBEST MUHASEBECİ MALİ MÜŞAVİR (SMMM)", rightCenter, w.Y, 8f, NavyDark, bold: true);

        w.DrawTextCentered("Adı Soyadı / Kaşe / İmza", leftCenter, w.Y + 34f, 7.2f, TextMuted, bold: false);
        w.DrawTextCentered("Adı Soyadı / Oda Sicil No / Kaşe / İmza", rightCenter, w.Y + 34f, 7.2f, TextMuted, bold: false);

        w.Canvas.DrawLine(leftCenter - 85f, w.Y + 24f, leftCenter + 85f, w.Y + 24f, sep);
        w.Canvas.DrawLine(rightCenter - 95f, w.Y + 24f, rightCenter + 95f, w.Y + 24f, sep);
        w.Y += 44f;
    }

    private static (float CodeX, float NameX, float PrevRightX, float TryRightX, float UsdRightX, float PctRightX) GetColumns(bool hasPrev)
    {
        float right = PageWidth - MarginX - 4f;
        float pctRight = right;
        float usdRight = pctRight - 44f;
        float tryRight = usdRight - 72f;
        float prevRight = hasPrev ? tryRight - 88f : tryRight;
        return (MarginX, MarginX + 54f, prevRight, tryRight, usdRight, pctRight);
    }

    private static SKTypeface ResolveTypeface(bool bold)
    {
        var style = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
        string[] candidates = ["Segoe UI", "DejaVu Sans", "Liberation Sans", "Arial", "Noto Sans"];
        foreach (var family in candidates)
        {
            var tf = SKTypeface.FromFamilyName(family, style);
            if (tf is not null && !string.IsNullOrWhiteSpace(tf.FamilyName))
                return tf;
            tf?.Dispose();
        }
        return SKTypeface.Default;
    }

    private static string FmtTry(decimal val)
    {
        var abs = Math.Abs(val).ToString("N2", TrCulture);
        return val < 0m ? $"({abs})" : abs;
    }

    private static string FmtUsd(decimal val)
    {
        var abs = Math.Abs(val).ToString("N2", UsCulture);
        return val < 0m ? $"(${abs})" : $"${abs}";
    }

    private static string FormatTaxIdentity(string? taxOffice, string? taxNumber)
    {
        if (string.IsNullOrWhiteSpace(taxOffice) && string.IsNullOrWhiteSpace(taxNumber))
            return "—";
        if (string.IsNullOrWhiteSpace(taxOffice))
            return $"VKN/TCKN: {taxNumber}";
        if (string.IsNullOrWhiteSpace(taxNumber))
            return taxOffice!;
        return $"{taxOffice} / {taxNumber}";
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Length <= max ? s : string.Concat(s.AsSpan(0, max - 1), "…");
    }

    private sealed class PdfWriter(SKDocument doc, SKTypeface regular, SKTypeface bold)
    {
        private SKCanvas? _canvas;
        public int PageNumber { get; private set; }
        public float Y { get; set; }
        public SKCanvas Canvas => _canvas ?? throw new InvalidOperationException("PDF sayfası başlatılmadı.");

        public void StartPage()
        {
            PageNumber++;
            _canvas = doc.BeginPage(PageWidth, PageHeight);
            using var bg = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
            _canvas.DrawRect(0, 0, PageWidth, PageHeight, bg);
            Y = MarginTop;
        }

        public void FinishCurrentPage()
        {
            if (_canvas is null) return;
            using var sep = new SKPaint { Color = BorderGray, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f };
            _canvas.DrawLine(MarginX, PageHeight - MarginBottom + 8f, PageWidth - MarginX, PageHeight - MarginBottom + 8f, sep);
            DrawText("MSUGT 1 No.lu Tebliğ — Ayrıntılı Gelir Tablosu (EtsyMarketPlace)", MarginX, PageHeight - MarginBottom + 20f, 7f, TextMuted, bold: false);
            DrawTextRight($"Sayfa {PageNumber}", PageWidth - MarginX, PageHeight - MarginBottom + 20f, 7f, TextMuted, bold: true);
            doc.EndPage();
            _canvas = null;
        }

        public void EnsureSpace(float neededHeight, Action? onNewPage)
        {
            if (Y + neededHeight <= PageHeight - MarginBottom)
                return;

            FinishCurrentPage();
            StartPage();
            onNewPage?.Invoke();
        }

        public void DrawText(string text, float x, float y, float size, SKColor color, bool bold)
        {
            using var paint = CreatePaint(size, color, bold);
            Canvas.DrawText(text, x, y, paint);
        }

        public void DrawTextRight(string text, float rightX, float y, float size, SKColor color, bool bold)
        {
            using var paint = CreatePaint(size, color, bold);
            float w = paint.MeasureText(text);
            Canvas.DrawText(text, rightX - w, y, paint);
        }

        public void DrawTextCentered(string text, float centerX, float y, float size, SKColor color, bool bold)
        {
            using var paint = CreatePaint(size, color, bold);
            float w = paint.MeasureText(text);
            Canvas.DrawText(text, centerX - (w / 2f), y, paint);
        }

        private SKPaint CreatePaint(float size, SKColor color, bool isBold) => new()
        {
            Color = color,
            TextSize = size,
            IsAntialias = true,
            Typeface = isBold ? bold : regular
        };
    }
}
