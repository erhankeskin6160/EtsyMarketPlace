namespace EtsyMarketPlace.Application.Features.Logistics.Commands.CreateReadinessState;

using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using MediatR;

public class CreateReadinessStateRequest : IRequest<ServiceResponse>
{
    public CreateEtsyReadinessStateCommand Command { get; set; } = new(
        ShopId: null,
        ReadinessState: "made_to_order",
        MinProcessingTime: 1,
        MaxProcessingTime: 3,
        ProcessingTimeUnit: "days");
}
