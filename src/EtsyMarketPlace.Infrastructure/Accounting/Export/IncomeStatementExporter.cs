using System;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;

namespace EtsyMarketPlace.Infrastructure.Accounting.Export;

/// <summary>
/// Resmi MSUGT (600–692) Ayrıntılı Gelir Tablosu dışa aktarım servisi.
/// Excel (.xlsx formüllü), PDF (vektörel A4) ve HTML (bağımsız) çıktılarını üretir.
/// </summary>
public sealed class IncomeStatementExporter : IIncomeStatementExporter
{
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string PdfContentType = "application/pdf";
    public const string HtmlContentType = "text/html; charset=utf-8";

    public IncomeStatementExportFile Export(
        IncomeStatementResponseDto current,
        IncomeStatementExportFormat format,
        IncomeStatementExportOptions options,
        IncomeStatementDocument? previousPeriod = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(options);

        var doc = current.Statement;
        var startStr = doc.StartDate.ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd");
        var endStr = doc.EndDate.ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd");
        var safeShopId = SanitizeFileSegment(doc.ShopId);
        var baseName = $"Gelir_Tablosu_{safeShopId}_{startStr}_{endStr}";

        return format switch
        {
            IncomeStatementExportFormat.Excel => new IncomeStatementExportFile(
                IncomeStatementExcelBuilder.Build(current, options, previousPeriod),
                ExcelContentType,
                $"{baseName}.xlsx"),
            IncomeStatementExportFormat.Pdf => new IncomeStatementExportFile(
                IncomeStatementPdfBuilder.Build(current, options, previousPeriod),
                PdfContentType,
                $"{baseName}.pdf"),
            IncomeStatementExportFormat.Html => new IncomeStatementExportFile(
                IncomeStatementHtmlBuilder.Build(current, options, previousPeriod),
                HtmlContentType,
                $"{baseName}.html"),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Desteklenmeyen çıktı formatı.")
        };
    }

    private static string SanitizeFileSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "magaza";

        var chars = raw.Trim().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_')
                chars[i] = '_';
        }
        return new string(chars);
    }
}
