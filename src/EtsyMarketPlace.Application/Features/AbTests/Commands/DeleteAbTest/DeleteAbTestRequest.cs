namespace EtsyMarketPlace.Application.Features.AbTests.Commands.DeleteAbTest;

using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class DeleteAbTestRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
    public long Id { get; set; }
}
