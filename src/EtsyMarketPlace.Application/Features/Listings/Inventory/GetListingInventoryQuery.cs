namespace EtsyMarketPlace.Application.Features.Listings.Inventory;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using MediatR;

public sealed class GetListingInventoryQuery : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long ListingId { get; init; }
}

public sealed class GetListingInventoryQueryHandler(
    IEtsyListingApiClient apiClient
) : IRequestHandler<GetListingInventoryQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetListingInventoryQuery request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (request.ListingId <= 0 || string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("Geçersiz mağaza veya ilan kimliği.", HttpStatusCode.BadRequest);

        var (success, statusCode, rawJson, errorMessage) = await apiClient.GetListingInventoryAsync(
            request.ShopId.Trim(),
            request.ListingId,
            cancellationToken);

        if (!success)
        {
            var readable = EtsyListingInventoryMapper.ExtractReadableEtsyError(statusCode, errorMessage ?? rawJson);
            var httpStatus = statusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity
                ? statusCode
                : HttpStatusCode.BadGateway;
            return ServiceResponse.CreateError(readable, httpStatus);
        }

        var normalized = EtsyListingInventoryMapper.ParseInventoryJson(request.ListingId, request.ShopId.Trim(), rawJson);
        return ServiceResponse.CreateSuccess("İlan envanteri getirildi.", normalized);
    }
}
