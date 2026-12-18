using System;
using EtsyMarketPlace.Application.Features.Accounting;
using EtsyMarketPlace.Domain.Accounting;

namespace EtsyMarketPlace.Application.Accounting;

public enum IncomeStatementExportFormat
{
    Excel,
    Pdf,
    Html
}

public sealed record IncomeStatementExportOptions(
    bool IncludeDetails = true,
    bool IncludePreviousPeriod = false,
    string? CompanyTitle = null,
    string? TaxOffice = null,
    string? TaxNumber = null);

public sealed record IncomeStatementExportFile(
    byte[] Content,
    string ContentType,
    string FileName);

/// <summary>
/// Resmi MSUGT (600–692) Ayrıntılı Gelir Tablosunu Logo / Zirve standardında
/// formüllü Excel (.xlsx), vektörel A4 PDF (.pdf) ve bağımsız HTML (.html) olarak dışa aktarır.
/// </summary>
public interface IIncomeStatementExporter
{
    IncomeStatementExportFile Export(
        IncomeStatementResponseDto current,
        IncomeStatementExportFormat format,
        IncomeStatementExportOptions options,
        IncomeStatementDocument? previousPeriod = null);
}
