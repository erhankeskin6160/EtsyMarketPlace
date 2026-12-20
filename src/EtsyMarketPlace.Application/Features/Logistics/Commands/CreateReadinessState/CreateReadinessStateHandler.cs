namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateReadinessState;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using MediatR;

public class CreateReadinessStateHandler(
    IEtsyLogisticsService logisticsService
) : IRequestHandler<CreateReadinessStateRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(CreateReadinessStateRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        try
        {
            var result = await logisticsService.CreateReadinessStateAsync(request.Command, cancellationToken);
            if (!result.Success || result.ReadinessState == null)
            {
                return ServiceResponse.CreateError(result.ErrorMessage ?? "Etsy hazırlık süresi profili oluşturulamadı.", HttpStatusCode.BadRequest);
            }

            return ServiceResponse<EtsyReadinessStateDto>.CreateSuccess(ResponseMessage.Succeed, result.ReadinessState);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError($"Etsy hazırlık süresi profili oluşturulurken hata oluştu: {ex.Message}", HttpStatusCode.BadRequest);
        }
    }
}
