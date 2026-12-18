using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Domain.Accounting;
using MediatR;

namespace EtsyMarketPlace.Application.Features.Accounting;

public sealed record ExportIncomeStatementQuery(
    string ShopId,
    string Format = "excel",
    string Period = "this_month",
    DateTimeOffset? StartDate = null,
    DateTimeOffset? EndDate = null,
    bool? YoungEntrepreneurModeOverride = null,
    bool IncludeDetails = true,
    bool IncludePreviousPeriod = false,
    string? CompanyTitle = null,
    string? TaxOffice = null,
    string? TaxNumber = null) : IRequest<ServiceResponse>;

public sealed class ExportIncomeStatementHandler(
    IMediator mediator,
    IIncomeStatementExporter exporter) : IRequestHandler<ExportIncomeStatementQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ExportIncomeStatementQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("ShopId zorunludur.", HttpStatusCode.BadRequest);

        if (!TryParseFormat(request.Format, out var format))
        {
            return ServiceResponse.CreateError(
                $"Geçersiz çıktı formatı: '{request.Format}'. Desteklenen değerler: excel, xlsx, pdf, html.",
                HttpStatusCode.BadRequest);
        }

        var statementResponse = await mediator.Send(
            new GetIncomeStatementQuery(
                request.ShopId,
                request.Period,
                request.StartDate,
                request.EndDate,
                request.YoungEntrepreneurModeOverride),
            cancellationToken);

        if (!statementResponse.Success || statementResponse.Data is not IncomeStatementResponseDto currentDto)
        {
            return ServiceResponse.CreateError(
                statementResponse.Message ?? "Gelir tablosu hesaplanamadı.",
                (HttpStatusCode)(statementResponse.StatusCode > 0 ? statementResponse.StatusCode : 500));
        }

        IncomeStatementDocument? previousDoc = null;
        if (request.IncludePreviousPeriod && !IsUnboundedPeriod(request.Period, request.StartDate, request.EndDate))
        {
            var prevRange = ComputePreviousPeriodRange(currentDto.Statement.StartDate, currentDto.Statement.EndDate);
            if (prevRange.HasValue)
            {
                try
                {
                    var prevResp = await mediator.Send(
                        new GetIncomeStatementQuery(
                            request.ShopId,
                            "custom",
                            prevRange.Value.Start,
                            prevRange.Value.End,
                            request.YoungEntrepreneurModeOverride),
                        cancellationToken);

                    if (prevResp.Success && prevResp.Data is IncomeStatementResponseDto prevDto)
                    {
                        previousDoc = prevDto.Statement;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Önceki dönem çekilemezse cari dönem çıktısı kesintiye uğramadan üretilir.
                    previousDoc = null;
                }
            }
        }

        var options = new IncomeStatementExportOptions(
            IncludeDetails: request.IncludeDetails,
            IncludePreviousPeriod: request.IncludePreviousPeriod,
            CompanyTitle: string.IsNullOrWhiteSpace(request.CompanyTitle) ? null : request.CompanyTitle.Trim(),
            TaxOffice: string.IsNullOrWhiteSpace(request.TaxOffice) ? null : request.TaxOffice.Trim(),
            TaxNumber: string.IsNullOrWhiteSpace(request.TaxNumber) ? null : request.TaxNumber.Trim());

        var file = exporter.Export(currentDto, format, options, previousDoc);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, file);
    }

    public static bool TryParseFormat(string? raw, out IncomeStatementExportFormat format)
    {
        switch (raw?.Trim().ToLowerInvariant())
        {
            case "excel":
            case "xlsx":
                format = IncomeStatementExportFormat.Excel;
                return true;
            case "pdf":
                format = IncomeStatementExportFormat.Pdf;
                return true;
            case "html":
            case "htm":
                format = IncomeStatementExportFormat.Html;
                return true;
            default:
                format = default;
                return false;
        }
    }

    private static bool IsUnboundedPeriod(string? period, DateTimeOffset? startDate, DateTimeOffset? endDate)
    {
        if (startDate.HasValue && endDate.HasValue)
            return false;

        return period?.Trim().ToLowerInvariant() is "all" or "all_time" or "tum_zamanlar";
    }

    public static (DateTimeOffset Start, DateTimeOffset End)? ComputePreviousPeriodRange(
        DateTimeOffset start,
        DateTimeOffset end)
    {
        var duration = end - start;
        if (duration <= TimeSpan.Zero)
            return null;

        // Tam ay / tam yıl aralıklarında takvim kaydırması (Logo/Zirve uyumu), diğerlerinde eşdeğer süre kaydırması.
        var trStart = start.ToOffset(TimeSpan.FromHours(3));
        var trEnd = end.ToOffset(TimeSpan.FromHours(3));

        if (trStart.Day == 1 && trStart.Month == 1 && trEnd.Year == trStart.Year)
        {
            return (trStart.AddYears(-1).ToUniversalTime(), trEnd.AddYears(-1).ToUniversalTime());
        }

        if (trStart.Day == 1 && trStart.TimeOfDay == TimeSpan.Zero && duration.TotalDays is >= 27 and <= 32)
        {
            var prevStart = trStart.AddMonths(-1);
            var prevEnd = trStart.AddTicks(-1);
            return (prevStart.ToUniversalTime(), prevEnd.ToUniversalTime());
        }

        var prevRangeEnd = start.AddTicks(-1);
        var prevRangeStart = prevRangeEnd - duration;
        return (prevRangeStart, prevRangeEnd);
    }
}
