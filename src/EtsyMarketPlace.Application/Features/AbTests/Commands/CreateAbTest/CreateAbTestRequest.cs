namespace EtsyMarketPlace.Application.Features.AbTests.Commands.CreateAbTest;

using EtsyMarketPlace.Application.AbTesting;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class CreateAbTestRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
    public string? OwnerUserId { get; set; }
    public SaveAbTestExperiment Experiment { get; set; } = null!;
}
