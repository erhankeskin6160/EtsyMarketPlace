using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using MediatR;

namespace EtsyMarketPlace.Application.Features.Commands.Financials.GenerateAiFinancialForecast;

/// <summary>
/// <see cref="GenerateAiFinancialForecastRequest"/> komutunu <see cref="IEtsyFinancialAnalysisService"/> üzerinden işler.
/// </summary>
public sealed class GenerateAiFinancialForecastHandler(
    IEtsyFinancialAnalysisService analysisService
) : IRequestHandler<GenerateAiFinancialForecastRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(
        GenerateAiFinancialForecastRequest request,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (request.Command is null)
            return ServiceResponse.CreateError("Geçersiz tahmin isteği.", HttpStatusCode.BadRequest);

        try
        {
            var result = await analysisService.GenerateAiForecastAsync(request.Command, cancellationToken);
            return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, result);
        }
        catch (OperationCanceledException)
        {
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}
