namespace EtsyMarketPlace.Application.Features.BatchQueue.Commands.EnqueueBatchItems;

using System.Collections.Generic;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class EnqueueBatchItemsRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
    public string? OwnerUserId { get; set; }
    public IReadOnlyList<SaveBatchQueueItem> Items { get; set; } = [];
}
