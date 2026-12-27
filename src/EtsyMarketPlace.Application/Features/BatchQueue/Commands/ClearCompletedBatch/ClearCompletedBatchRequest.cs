namespace EtsyMarketPlace.Application.Features.BatchQueue.Commands.ClearCompletedBatch;

using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class ClearCompletedBatchRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
}
