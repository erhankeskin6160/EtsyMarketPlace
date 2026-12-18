namespace EtsyMarketPlace.Application.Features.Admin.Commands.ResetUserPassword;

using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class ResetUserPasswordCommandRequest : IRequest<ServiceResponse>
{
    public string Id { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
    public string? AdminId { get; set; }
    public string? AdminName { get; set; }
    public string? RemoteIpAddress { get; set; }
}
