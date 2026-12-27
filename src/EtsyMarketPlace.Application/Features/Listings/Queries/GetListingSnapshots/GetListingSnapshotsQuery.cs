namespace EtsyMarketPlace.Application.Features.Listings.Queries.GetListingSnapshots;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;

public sealed class GetListingSnapshotsQuery : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long ListingId { get; init; }
    public int Limit { get; init; } = 20;
}

public sealed class GetListingSnapshotsQueryHandler(
    IListingRevisionSnapshotRepository snapshotRepository
) : IRequestHandler<GetListingSnapshotsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetListingSnapshotsQuery request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0)
            return ServiceResponse.CreateError("Geçersiz mağaza veya ilan kimliği.", HttpStatusCode.BadRequest);

        var snapshots = await snapshotRepository.GetRecentAsync(request.ShopId, request.ListingId, request.Limit, cancellationToken);
        return ServiceResponse.CreateSuccess(ResponseMessage.Succeed, snapshots);
    }
}
