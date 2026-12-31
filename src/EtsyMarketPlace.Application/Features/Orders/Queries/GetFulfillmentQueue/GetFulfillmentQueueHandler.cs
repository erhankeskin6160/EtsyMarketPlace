namespace EtsyMarketPlace.Application.Features.Orders.Queries.GetFulfillmentQueue;

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Orders;
using MediatR;

public class GetFulfillmentQueueHandler(
    IEtsyOrderFulfillmentService fulfillmentService
) : IRequestHandler<GetFulfillmentQueueRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetFulfillmentQueueRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        try
        {
            var orders = await fulfillmentService.GetFulfillmentQueueAsync(
                request.ShopId,
                request.LookbackDays,
                request.WasShipped,
                cancellationToken);

            var data = new
            {
                count = orders.Count,
                results = orders
            };

            return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, data);
        }
        catch (InvalidOperationException ex)
        {
            var status = ex.Message.Contains("HTTP 401", StringComparison.OrdinalIgnoreCase) ||
                         ex.Message.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase)
                ? HttpStatusCode.Unauthorized
                : HttpStatusCode.BadGateway;
            return ServiceResponse.CreateError(ex.Message, status);
        }
        catch (HttpRequestException ex)
        {
            return ServiceResponse.CreateError($"Etsy API bağlantı hatası: {ex.Message}", HttpStatusCode.BadGateway);
        }
    }
}
