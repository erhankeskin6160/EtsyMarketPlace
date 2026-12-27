namespace EtsyMarketPlace.Application.Features.Tracking.Queries.GetTrackingItems;

using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class GetTrackingItemsRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
}
