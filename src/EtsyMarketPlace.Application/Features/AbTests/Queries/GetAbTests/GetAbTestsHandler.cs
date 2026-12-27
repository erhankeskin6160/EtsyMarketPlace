namespace EtsyMarketPlace.Application.Features.AbTests.Queries.GetAbTests;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AbTesting;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class GetAbTestsHandler(
    IAbTestRepository repository
) : IRequestHandler<GetAbTestsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetAbTestsRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        var hasShop = !string.IsNullOrWhiteSpace(request.ShopId);
        var tests = string.IsNullOrWhiteSpace(request.ListingId)
            ? (hasShop ? await repository.GetRecentForShopAsync(request.ShopId, request.Limit, cancellationToken) : await repository.GetRecentAsync(request.Limit, cancellationToken))
            : (hasShop ? await repository.GetByListingIdForShopAsync(request.ShopId, request.ListingId, cancellationToken) : await repository.GetByListingIdAsync(request.ListingId, cancellationToken));

        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, tests);
    }
}
