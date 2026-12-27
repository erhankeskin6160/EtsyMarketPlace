namespace EtsyMarketPlace.Application.Features.Tracking.Commands.SaveTrackingCapture;

using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Domain.Tracking;
using MediatR;

public class SaveTrackingCaptureRequest : IRequest<ServiceResponse>
{
    public string ShopId { get; set; } = string.Empty;
    public string? OwnerUserId { get; set; }
    public TrackingCapture Capture { get; set; } = null!;
}
