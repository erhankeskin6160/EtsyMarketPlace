using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;

namespace EtsyMarketPlace.Infrastructure.Accounting.Export;

/// <summary>
/// Logo / Zirve resmi döküm estetiğinde, harici bağımlılığı olmayan,
/// A4 yazdırılabilir (@media print) ve etkileşimli muavin detay destekli tek dosya HTML5 raporu üretir.
/// </summary>
internal static class IncomeStatementHtmlBuilder
{
    private static readonly CultureInfo TrCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly CultureInfo UsCulture = CultureInfo.GetCultureInfo("en-US");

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

        var trStart = doc.StartDate.ToOffset(TimeSpan.FromHours(3));
        var trEnd = doc.EndDate.ToOffset(TimeSpan.FromHours(3));
        var nowTr = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3));
        var companyDisplay = string.IsNullOrWhiteSpace(options.CompanyTitle)
            ? $"Etsy Mağaza #{doc.ShopId}"
            : options.CompanyTitle;

        var sb = new StringBuilder(32_768);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"tr\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\" />");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
        sb.AppendLine($"  <title>Ayrıntılı Gelir Tablosu — {E(companyDisplay)} ({trStart:dd.MM.yyyy} - {trEnd:dd.MM.yyyy})</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine(@"
    @page { size: A4 portrait; margin: 12mm; }
    * { box-sizing: border-box; }
    body {
      margin: 0; padding: 24px; background: #e2e8f0; color: #0f172a;
      font-family: 'Segoe UI', -apple-system, BlinkMacSystemFont, 'Liberation Sans', Arial, sans-serif;
      font-size: 12px; line-height: 1.45;
    }
    .toolbar {
      max-width: 960px; margin: 0 auto 14px auto; display: flex; gap: 10px;
      justify-content: flex-end; align-items: center;
    }
    .toolbar button {
      background: #1e3a5f; color: #fff; border: none; padding: 8px 14px;
      border-radius: 6px; font-weight: 600; font-size: 12px; cursor: pointer;
    }
    .toolbar button.secondary { background: #334155; }
    .toolbar button:hover { opacity: 0.92; }
    .sheet {
      max-width: 960px; margin: 0 auto; background: #ffffff;
      border: 1px solid #cbd5e1; box-shadow: 0 8px 28px rgba(15, 23, 42, 0.12);
      padding: 28px 32px;
    }
    .header-banner {
      background: #0f172a; color: #ffffff; padding: 16px 20px;
      border-bottom: 4px solid #2563eb; margin-bottom: 14px;
      display: flex; justify-content: space-between; align-items: center; gap: 16px;
    }
    .header-banner h1 { margin: 0; font-size: 17px; letter-spacing: 0.4px; }
    .header-banner .sub { font-size: 11px; color: #cbd5e1; margin-top: 3px; }
    .header-badge {
      background: #1e293b; border: 1px solid #475569; padding: 6px 10px;
      border-radius: 4px; text-align: right; font-size: 11px; white-space: nowrap;
    }
    .meta-grid {
      width: 100%; border-collapse: collapse; margin-bottom: 16px; font-size: 11.5px;
      border: 1px solid #cbd5e1;
    }
    .meta-grid td { padding: 6px 10px; border: 1px solid #e2e8f0; }
    .meta-grid td.lbl { background: #f1f5f9; font-weight: 700; width: 18%; color: #334155; }
    .meta-grid td.val { width: 32%; }
    table.ledger {
      width: 100%; border-collapse: collapse; margin-bottom: 18px;
      border: 1.5px solid #1e3a5f; font-size: 11.5px;
    }
    table.ledger th {
      background: #1e3a5f; color: #ffffff; padding: 8px 8px;
      text-align: left; font-weight: 700; font-size: 10.5px; letter-spacing: 0.3px;
    }
    table.ledger th.num, table.ledger td.num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
    table.ledger th.ctr, table.ledger td.ctr { text-align: center; white-space: nowrap; }
    table.ledger td { padding: 5px 8px; border-bottom: 1px solid #e2e8f0; vertical-align: top; }
    tr.sec-row { background: #e8eef5; font-weight: 700; }
    tr.sec-row td { border-top: 1px solid #94a3b8; border-bottom: 1px solid #94a3b8; }
    tr.leaf-row:nth-child(even) { background: #f8fafc; }
    tr.leaf-row td.acc-name { padding-left: 22px; }
    tr.sub-row { background: #dbeafe; font-weight: 700; }
    tr.sub-row td { border-top: 1.2px solid #1e3a5f; border-bottom: 1.2px solid #1e3a5f; }
    tr.final-pos { background: #dcfce7; font-weight: 800; font-size: 12.5px; }
    tr.final-neg { background: #fee2e2; font-weight: 800; font-size: 12.5px; }
    tr.final-pos td, tr.final-neg td { border-top: 1.5px solid #0f172a; border-bottom: 3px double #0f172a; }
    .ded { color: #b91c1c; }
    .pos { color: #15803d; }
    .muted { color: #64748b; font-size: 10.5px; }
    .section-title {
      font-size: 13px; font-weight: 700; color: #0f172a;
      border-left: 4px solid #1e3a5f; padding-left: 8px; margin: 18px 0 8px 0;
    }
    .two-col { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; margin-bottom: 14px; }
    table.mini { width: 100%; border-collapse: collapse; border: 1px solid #cbd5e1; font-size: 11px; }
    table.mini th { background: #334155; color: #fff; padding: 6px 8px; text-align: left; }
    table.mini th.num, table.mini td.num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
    table.mini td { padding: 5px 8px; border-bottom: 1px solid #e2e8f0; }
    table.mini tr.total { background: #dbeafe; font-weight: 700; }
    details.muavin { margin-bottom: 8px; border: 1px solid #cbd5e1; border-radius: 4px; }
    details.muavin summary {
      padding: 6px 10px; background: #f1f5f9; font-weight: 600; cursor: pointer;
      display: flex; justify-content: space-between;
    }
    .notes-box {
      background: #fffbeb; border: 1px solid #fcd34d; padding: 10px 14px;
      border-radius: 4px; margin: 14px 0; font-size: 11px;
    }
    .notes-box ul { margin: 4px 0 0 18px; padding: 0; }
    .sig-grid {
      display: grid; grid-template-columns: 1fr 1fr; gap: 28px;
      margin-top: 28px; padding-top: 14px; border-top: 1px solid #cbd5e1;
      page-break-inside: avoid;
    }
    .sig-box { text-align: center; padding: 8px 12px; }
    .sig-title { font-weight: 700; font-size: 11.5px; margin-bottom: 4px; color: #0f172a; }
    .sig-sub { font-size: 10px; color: #64748b; margin-bottom: 34px; }
    .sig-line { border-top: 1px dashed #64748b; padding-top: 4px; font-size: 10px; color: #475569; }
    @media print {
      body { background: #fff; padding: 0; }
      .no-print { display: none !important; }
      .sheet { box-shadow: none; border: none; padding: 0; max-width: 100%; }
      .two-col { grid-template-columns: 1fr 1fr; }
    }");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");

        // Yazdır & Muavin kontrol çubuğu
        sb.AppendLine("  <div class=\"toolbar no-print\">");
        if (options.IncludeDetails)
        {
            sb.AppendLine("    <button type=\"button\" class=\"secondary\" onclick=\"toggleAllDetails(true)\">Tüm Muavin Detayları Aç</button>");
            sb.AppendLine("    <button type=\"button\" class=\"secondary\" onclick=\"toggleAllDetails(false)\">Detayları Kapat</button>");
        }
        sb.AppendLine("    <button type=\"button\" onclick=\"window.print()\">🖨️ Yazdır / PDF Kaydet</button>");
        sb.AppendLine("  </div>");

        sb.AppendLine("  <div class=\"sheet\">");

        // Üst Banner
        sb.AppendLine("    <div class=\"header-banner\">");
        sb.AppendLine("      <div>");
        sb.AppendLine("        <h1>AYRINTILI GELİR TABLOSU</h1>");
        sb.AppendLine("        <div class=\"sub\">MSUGT 1 No.lu Tebliğ / Tekdüzen Hesap Planı (600–692)</div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("      <div class=\"header-badge\">");
        sb.AppendLine($"        <div><strong>Dönem:</strong> {trStart:dd.MM.yyyy} — {trEnd:dd.MM.yyyy}</div>");
        sb.AppendLine($"        <div><strong>Düzenleme:</strong> {nowTr:dd.MM.yyyy HH:mm}</div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("    </div>");

        // Firma & Dönem Künyesi
        var taxIdText = FormatTaxIdentity(options.TaxOffice, options.TaxNumber);
        sb.AppendLine("    <table class=\"meta-grid\">");
        sb.AppendLine("      <tr>");
        sb.AppendLine($"        <td class=\"lbl\">İşletme / Unvan</td><td class=\"val\">{E(companyDisplay)}</td>");
        sb.AppendLine($"        <td class=\"lbl\">Ortalama Kur</td><td class=\"val\">1 USD = {doc.AverageExchangeRate.ToString("N4", TrCulture)} ₺</td>");
        sb.AppendLine("      </tr>");
        sb.AppendLine("      <tr>");
        sb.AppendLine($"        <td class=\"lbl\">Vergi Dairesi / VKN</td><td class=\"val\">{E(taxIdText)}</td>");
        sb.AppendLine($"        <td class=\"lbl\">Vergi Rejimi</td><td class=\"val\">{E(doc.TaxBridge.TaxRegimeLabel)}</td>");
        sb.AppendLine("      </tr>");
        if (hasPrev && prev is not null)
        {
            var pStart = prev.StartDate.ToOffset(TimeSpan.FromHours(3));
            var pEnd = prev.EndDate.ToOffset(TimeSpan.FromHours(3));
            sb.AppendLine("      <tr>");
            sb.AppendLine($"        <td class=\"lbl\">Karşılaştırma</td><td class=\"val\">Önceki Dönem ({pStart:dd.MM.yyyy} — {pEnd:dd.MM.yyyy})</td>");
            sb.AppendLine($"        <td class=\"lbl\">Para Birimi</td><td class=\"val\">TRY (₺) / USD ($)</td>");
            sb.AppendLine("      </tr>");
        }
        sb.AppendLine("    </table>");

        // Ana MSUGT 600–692 Tablosu
        sb.AppendLine("    <table class=\"ledger\">");
        sb.AppendLine("      <thead>");
        sb.AppendLine("        <tr>");
        sb.AppendLine("          <th class=\"ctr\" style=\"width:72px\">KOD</th>");
        sb.AppendLine("          <th>MSUGT GELİR TABLOSU KALEMLERİ</th>");
        if (hasPrev)
            sb.AppendLine("          <th class=\"num\" style=\"width:118px\">ÖNCEKİ DÖNEM (₺)</th>");
        sb.AppendLine("          <th class=\"num\" style=\"width:124px\">CARİ DÖNEM (₺)</th>");
        sb.AppendLine("          <th class=\"num\" style=\"width:104px\">CARİ DÖNEM ($)</th>");
        sb.AppendLine("          <th class=\"num\" style=\"width:72px\">PAY %</th>");
        sb.AppendLine("          <th style=\"width:170px\">AÇIKLAMA</th>");
        sb.AppendLine("        </tr>");
        sb.AppendLine("      </thead>");
        sb.AppendLine("      <tbody>");

        foreach (var sec in doc.Sections)
        {
            bool isSingleSubtotal = sec.Lines.Count == 1 && sec.Lines[0].IsSubtotal;
            if (isSingleSubtotal)
            {
                var line = sec.Lines[0];
                string rowClass = line.IsFinalResult
                    ? (line.SignedAmountTry >= 0 ? "final-pos" : "final-neg")
                    : "sub-row";
                string amtClass = line.SignedAmountTry < 0 ? "ded" : (line.IsFinalResult ? "pos" : "");

                sb.AppendLine($"        <tr class=\"{rowClass}\">");
                sb.AppendLine($"          <td class=\"ctr\">{E(line.AccountCode)}</td>");
                sb.AppendLine($"          <td>{E(line.AccountName)}</td>");
                if (hasPrev)
                {
                    decimal pVal = prevMap.TryGetValue(line.AccountCode, out var pl) ? pl.SignedAmountTry : 0m;
                    sb.AppendLine($"          <td class=\"num\">{FmtTry(pVal)}</td>");
                }
                sb.AppendLine($"          <td class=\"num {amtClass}\">{FmtTry(line.SignedAmountTry)}</td>");
                sb.AppendLine($"          <td class=\"num {amtClass}\">{FmtUsd(line.SignedAmountUsd)}</td>");
                sb.AppendLine($"          <td class=\"num\">%{line.ShareOfNetSalesPct.ToString("N1", TrCulture)}</td>");
                sb.AppendLine($"          <td class=\"muted\">{E(line.Note ?? "")}</td>");
                sb.AppendLine("        </tr>");
                continue;
            }

            // Bölüm Başlık Satırı
            decimal prevSecTotal = 0m;
            if (hasPrev && prev is not null)
            {
                var pSec = prev.Sections.FirstOrDefault(s => s.SectionCode == sec.SectionCode);
                prevSecTotal = pSec?.TotalTry ?? 0m;
            }

            sb.AppendLine("        <tr class=\"sec-row\">");
            sb.AppendLine($"          <td class=\"ctr\">{E(sec.SectionCode)}</td>");
            sb.AppendLine($"          <td>{E(sec.Title)}</td>");
            if (hasPrev)
                sb.AppendLine($"          <td class=\"num {(sec.IsDeductionSection && prevSecTotal > 0 ? "ded" : "")}\">{FmtSection(prevSecTotal, sec.IsDeductionSection)}</td>");
            sb.AppendLine($"          <td class=\"num {(sec.IsDeductionSection && sec.TotalTry > 0 ? "ded" : "")}\">{FmtSection(sec.TotalTry, sec.IsDeductionSection)}</td>");
            sb.AppendLine($"          <td class=\"num\">{FmtUsd(sec.IsDeductionSection ? -sec.TotalUsd : sec.TotalUsd)}</td>");
            decimal secPct = doc.NetSalesTry != 0m ? Math.Round((sec.TotalTry / Math.Abs(doc.NetSalesTry)) * 100m, 1) : 0m;
            sb.AppendLine($"          <td class=\"num\">%{secPct.ToString("N1", TrCulture)}</td>");
            sb.AppendLine($"          <td class=\"muted\">{(sec.IsDeductionSection ? "İndirim / Gider (-)" : "Gelir Grubu (+)")}</td>");
            sb.AppendLine("        </tr>");

            foreach (var line in sec.Lines)
            {
                sb.AppendLine("        <tr class=\"leaf-row\">");
                sb.AppendLine($"          <td class=\"ctr\">{E(line.AccountCode)}</td>");
                sb.AppendLine($"          <td class=\"acc-name\">{E(line.AccountName)}</td>");
                if (hasPrev)
                {
                    decimal pVal = prevMap.TryGetValue(line.AccountCode, out var pl) ? pl.AmountTry : 0m;
                    sb.AppendLine($"          <td class=\"num {(line.IsDeduction && pVal > 0 ? "ded" : "")}\">{FmtSection(pVal, line.IsDeduction)}</td>");
                }
                sb.AppendLine($"          <td class=\"num {(line.IsDeduction && line.AmountTry > 0 ? "ded" : "")}\">{FmtSection(line.AmountTry, line.IsDeduction)}</td>");
                sb.AppendLine($"          <td class=\"num\">{FmtUsd(line.IsDeduction ? -line.AmountUsd : line.AmountUsd)}</td>");
                sb.AppendLine($"          <td class=\"num\">%{line.ShareOfNetSalesPct.ToString("N1", TrCulture)}</td>");
                string noteText = !string.IsNullOrWhiteSpace(line.Note)
                    ? line.Note!
                    : (line.Sources.Count > 0 ? $"{line.Sources.Count} kayıt" : "—");
                sb.AppendLine($"          <td class=\"muted\">{E(noteText)}</td>");
                sb.AppendLine("        </tr>");
            }
        }

        sb.AppendLine("      </tbody>");
        sb.AppendLine("    </table>");

        // Vergi Köprüsü & Mutabakat Yan Yana
        var tb = doc.TaxBridge;
        var rec = doc.Reconciliation;
        sb.AppendLine("    <div class=\"two-col\">");

        sb.AppendLine("      <div>");
        sb.AppendLine("        <div class=\"section-title\">Vergi Köprüsü (690 → 691 → 692)</div>");
        sb.AppendLine("        <table class=\"mini\">");
        sb.AppendLine("          <thead><tr><th>Kalem</th><th class=\"num\">Tutar (₺)</th></tr></thead>");
        sb.AppendLine("          <tbody>");
        sb.AppendLine($"            <tr><td>690 Ticari Kâr / Zarar</td><td class=\"num\">{FmtTry(tb.CommercialProfit690Try)}</td></tr>");
        sb.AppendLine($"            <tr><td>(+) 950 KKEG İlaveleri</td><td class=\"num\">{FmtTry(tb.KkegAdditions950Try)}</td></tr>");
        sb.AppendLine($"            <tr><td>(-) E-İhracat İstisnası (%{tb.EExportExemptionRatePct:N0})</td><td class=\"num ded\">-{FmtTry(tb.EExportExemptionDeductionTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>(-) 890 Bağ-Kur İndirimi</td><td class=\"num ded\">-{FmtTry(tb.BagkurDeductionTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>(-) Genç Girişimci İstisnası</td><td class=\"num ded\">-{FmtTry(tb.YoungEntrepreneurAppliedInPeriodTry)}</td></tr>");
        sb.AppendLine($"            <tr class=\"total\"><td>Vergi Matrahı (Mali Kâr)</td><td class=\"num\">{FmtTry(tb.TaxableBaseTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>(-) 691 Tahmini Vergi (%{tb.EffectiveTaxRatePct:N1})</td><td class=\"num ded\">-{FmtTry(tb.EstimatedTax691Try)}</td></tr>");
        sb.AppendLine($"            <tr class=\"total\"><td>692 Dönem Net Kârı / Zararı</td><td class=\"num\">{FmtTry(tb.PeriodNetProfit692Try)}</td></tr>");
        sb.AppendLine("          </tbody>");
        sb.AppendLine("        </table>");
        sb.AppendLine("      </div>");

        sb.AppendLine("      <div>");
        sb.AppendLine("        <div class=\"section-title\">Canlı Etsy Kartları Mutabakat Köprüsü</div>");
        sb.AppendLine("        <table class=\"mini\">");
        sb.AppendLine("          <thead><tr><th>Adım</th><th class=\"num\">Tutar (₺)</th></tr></thead>");
        sb.AppendLine("          <tbody>");
        sb.AppendLine($"            <tr><td>Etsy Sipariş Net Kârı</td><td class=\"num\">{FmtTry(rec.EtsyContributionProfitTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>689 İptal/İade Maliyet Ayrışması</td><td class=\"num ded\">-{FmtTry(rec.SeparatedCanceledCostLossTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>Etsy Dışı İşletme Giderleri (Net)</td><td class=\"num ded\">-{FmtTry(rec.NonEtsyOperatingExpensesTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>Amortisman Payı (257)</td><td class=\"num ded\">-{FmtTry(rec.DepreciationExpenseTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>Kur Farkı Net (646 - 656)</td><td class=\"num\">{FmtTry(rec.FxGainLossNetTry)}</td></tr>");
        sb.AppendLine($"            <tr><td>Olağandışı Net (671/679 - 680/681/689)</td><td class=\"num\">{FmtTry(rec.ExtraordinaryNetTry)}</td></tr>");
        sb.AppendLine($"            <tr class=\"total\"><td>690 Ticari Kâr</td><td class=\"num\">{FmtTry(rec.CommercialProfit690Try)}</td></tr>");
        sb.AppendLine($"            <tr class=\"total\"><td>692 Vergi Sonrası Net</td><td class=\"num\">{FmtTry(rec.NetProfitAfterTax692Try)}</td></tr>");
        sb.AppendLine("          </tbody>");
        sb.AppendLine("        </table>");
        sb.AppendLine("      </div>");

        sb.AppendLine("    </div>");

        // Kapanış Fişleri (690-692)
        if (doc.ClosingVouchers.Count > 0)
        {
            sb.AppendLine("    <div class=\"section-title\">Yansıtma ve Dönem Sonu Kapanış Fişleri (690–692)</div>");
            foreach (var v in doc.ClosingVouchers)
            {
                sb.AppendLine("    <table class=\"mini\" style=\"margin-bottom:10px\">");
                sb.AppendLine($"      <thead><tr><th colspan=\"2\">Fiş #{v.VoucherNo}: {E(v.Title)}</th><th class=\"num\">Borç (₺)</th><th class=\"num\">Alacak (₺)</th></tr></thead>");
                sb.AppendLine("      <tbody>");
                foreach (var l in v.Lines)
                {
                    sb.AppendLine($"        <tr><td style=\"width:68px\">{E(l.AccountCode)}</td><td>{E(l.AccountName)} <span class=\"muted\">({E(l.Description)})</span></td><td class=\"num\">{(l.DebitTry > 0 ? FmtTry(l.DebitTry) : "")}</td><td class=\"num\">{(l.CreditTry > 0 ? FmtTry(l.CreditTry) : "")}</td></tr>");
                }
                sb.AppendLine($"        <tr class=\"total\"><td colspan=\"2\">Fiş Toplamı ({(v.IsBalanced ? "Dengeli" : "Farklı")})</td><td class=\"num\">{FmtTry(v.TotalDebitTry)}</td><td class=\"num\">{FmtTry(v.TotalCreditTry)}</td></tr>");
                sb.AppendLine("      </tbody>");
                sb.AppendLine("    </table>");
            }
        }

        // Hesap Detay (Muavin)
        if (options.IncludeDetails)
        {
            var detailedLines = doc.AllLines.Where(l => !l.IsSubtotal && l.Sources.Count > 0).ToList();
            if (detailedLines.Count > 0)
            {
                sb.AppendLine("    <div class=\"section-title\">Hesap Detayları (Muavin Kaynak Dökümü)</div>");
                foreach (var line in detailedLines)
                {
                    sb.AppendLine("    <details class=\"muavin\">");
                    sb.AppendLine($"      <summary><span>{E(line.AccountCode)} — {E(line.AccountName)} ({line.Sources.Count} kayıt)</span><span>{FmtTry(line.AmountTry)}</span></summary>");
                    sb.AppendLine("      <table class=\"mini\">");
                    sb.AppendLine("        <thead><tr><th>Tarih</th><th>Belge / Sipariş</th><th>Kaynak</th><th>Açıklama</th><th class=\"num\">Tutar (₺)</th><th class=\"num\">Tutar ($)</th></tr></thead>");
                    sb.AppendLine("        <tbody>");
                    foreach (var s in line.Sources)
                    {
                        sb.AppendLine($"          <tr><td>{s.Date.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy}</td><td>{E(s.Reference)}</td><td>{E(s.SourceKind)}</td><td>{E(s.Description)}</td><td class=\"num\">{FmtTry(s.AmountTry)}</td><td class=\"num\">{FmtUsd(s.AmountUsd)}</td></tr>");
                    }
                    sb.AppendLine("        </tbody>");
                    sb.AppendLine("      </table>");
                    sb.AppendLine("    </details>");
                }
            }
        }

        // Dönemsel Muhasebe Notları
        if (data.DataCompletenessNotes.Count > 0)
        {
            sb.AppendLine("    <div class=\"notes-box\">");
            sb.AppendLine("      <strong>Dönemsel Muhasebe Notları ve Dipnotlar:</strong>");
            sb.AppendLine("      <ul>");
            foreach (var n in data.DataCompletenessNotes)
                sb.AppendLine($"        <li>{E(n)}</li>");
            sb.AppendLine("      </ul>");
            sb.AppendLine("    </div>");
        }

        // Resmi İmza Bloğu
        sb.AppendLine("    <div class=\"sig-grid\">");
        sb.AppendLine("      <div class=\"sig-box\">");
        sb.AppendLine("        <div class=\"sig-title\">İŞLETME SAHİBİ / YETKİLİSİ</div>");
        sb.AppendLine("        <div class=\"sig-sub\">Onay / Kaşe</div>");
        sb.AppendLine("        <div class=\"sig-line\">Adı Soyadı &amp; İmza</div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("      <div class=\"sig-box\">");
        sb.AppendLine("        <div class=\"sig-title\">SERBEST MUHASEBECİ MALİ MÜŞAVİR (SMMM)</div>");
        sb.AppendLine("        <div class=\"sig-sub\">Tasdik / Oda Sicil No / Kaşe</div>");
        sb.AppendLine("        <div class=\"sig-line\">Adı Soyadı &amp; İmza</div>");
        sb.AppendLine("      </div>");
        sb.AppendLine("    </div>");

        sb.AppendLine("  </div>");

        if (options.IncludeDetails)
        {
            sb.AppendLine("  <script>");
            sb.AppendLine("    function toggleAllDetails(open) { document.querySelectorAll('details.muavin').forEach(d => d.open = open); }");
            sb.AppendLine("  </script>");
        }

        sb.AppendLine("</body>");
        sb.AppendLine("</html>");

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    private static string FmtTry(decimal val)
    {
        var abs = Math.Abs(val).ToString("N2", TrCulture);
        return val < 0m ? $"({abs}) ₺" : $"{abs} ₺";
    }

    private static string FmtSection(decimal val, bool isDeduction)
    {
        if (val == 0m) return "0,00 ₺";
        var abs = Math.Abs(val).ToString("N2", TrCulture);
        return isDeduction ? $"({abs}) ₺" : $"{abs} ₺";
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
}
