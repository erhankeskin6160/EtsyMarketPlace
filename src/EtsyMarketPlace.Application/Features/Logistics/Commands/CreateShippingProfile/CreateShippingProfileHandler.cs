namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateShippingProfile;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using MediatR;

public class CreateShippingProfileHandler(
    IEtsyLogisticsService logisticsService
) : IRequestHandler<CreateShippingProfileRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(CreateShippingProfileRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        try
        {
            var result = await logisticsService.CreateShippingProfileAsync(request.Command, cancellationToken);
            if (!result.Success || result.Profile == null)
            {
                return ServiceResponse.CreateError(result.ErrorMessage ?? "Etsy kargo profili oluşturulamadı.", HttpStatusCode.BadRequest);
            }

            return ServiceResponse<EtsyShippingProfileDto>.CreateSuccess(ResponseMessage.Succeed, result.Profile);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError($"Etsy kargo profili oluşturulurken hata oluştu: {ex.Message}", HttpStatusCode.BadRequest);
        }
    }
}
