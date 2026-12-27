namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MediatR;
using EtsyMarketPlace.Application.Tracking;
using EtsyMarketPlace.Domain.Tracking;
using EtsyMarketPlace.Application.Features.Tracking.Commands.DeleteTrackingItem;
using EtsyMarketPlace.Application.Features.Tracking.Commands.SaveTrackingCapture;
using EtsyMarketPlace.Application.Features.Tracking.Queries.GetTrackingItems;
using EtsyMarketPlace.Application.Features.Tracking.Queries.GetTrackingSnapshots;

[ApiController]
[Route("api/v{version:apiVersion}/etsy/tracking")]
[Route("api/etsy/tracking")]
public class EtsyTrackingController : BaseApiController
{
    private readonly IMediator _mediator;
    private readonly IConfiguration _config;

    public EtsyTrackingController(IMediator mediator, IConfiguration config)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    [HttpGet("")]
    [EndpointSummary("Takip Edilen Varlıkları Getir")]
    public async Task<IActionResult> GetTrackingItems([FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetTrackingItemsRequest { ShopId = resolvedShopId };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpGet("{id}/snapshots")]
    [EndpointSummary("Takip Öğesinin Geçmiş Anlık Görüntüleri")]
    public async Task<IActionResult> GetTrackingSnapshots(long id, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetTrackingSnapshotsRequest { ShopId = resolvedShopId, TrackingItemId = id };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("capture")]
    [EndpointSummary("Yeni Takip Görüntüsü Kaydet")]
    public async Task<IActionResult> SaveTrackingCapture([FromBody] TrackingCapture capture, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var ownerId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.Identity?.Name;
        var request = new SaveTrackingCaptureRequest { ShopId = resolvedShopId, OwnerUserId = ownerId, Capture = capture };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpDelete("{id}")]
    [EndpointSummary("Takip Öğesini Sil")]
    public async Task<IActionResult> DeleteTrackingItem(long id, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new DeleteTrackingItemRequest { ShopId = resolvedShopId, Id = id };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }
}
