namespace EtsyMarketPlace.Application.Features.Tracking.Queries.GetTrackingSnapshots;

using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class GetTrackingSnapshotsRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
    public long TrackingItemId { get; set; }
}
