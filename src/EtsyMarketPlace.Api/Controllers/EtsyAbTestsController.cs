namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MediatR;
using EtsyMarketPlace.Application.AbTesting;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Application.Features.AbTests.Commands.CreateAbTest;
using EtsyMarketPlace.Application.Features.AbTests.Commands.DeleteAbTest;
using EtsyMarketPlace.Application.Features.AbTests.Commands.UpdateAbTestStatus;
using EtsyMarketPlace.Application.Features.AbTests.Queries.GetAbTests;

[ApiController]
[Route("api/v{version:apiVersion}/etsy/ab-tests")]
[Route("api/etsy/ab-tests")]
public class EtsyAbTestsController : BaseApiController
{
    private readonly IMediator _mediator;
    private readonly IConfiguration _config;

    public EtsyAbTestsController(IMediator mediator, IConfiguration config)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    [HttpGet("")]
    [EndpointSummary("A/B Test Deneylerini Listele")]
    public async Task<IActionResult> GetAbTests([FromQuery] string? listingId, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetAbTestsRequest { ShopId = resolvedShopId, ListingId = listingId, Limit = 50 };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("")]
    [EndpointSummary("Yeni A/B Test Başlat")]
    public async Task<IActionResult> CreateAbTest([FromBody] SaveAbTestExperiment experiment, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var ownerId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.Identity?.Name;
        var request = new CreateAbTestRequest { ShopId = resolvedShopId, OwnerUserId = ownerId, Experiment = experiment };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpPut("{id}/status")]
    [EndpointSummary("A/B Test Durumunu Güncelle")]
    public async Task<IActionResult> UpdateAbTestStatus(long id, [FromBody] EtsyMarketPlace.Api.Models.UpdateAbTestStatusRequest request, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var cmd = new EtsyMarketPlace.Application.Features.AbTests.Commands.UpdateAbTestStatus.UpdateAbTestStatusRequest
        {
            ShopId = resolvedShopId,
            Id = id,
            Status = request.Status
        };
        var response = await _mediator.Send(cmd, ct);
        return FromServiceResponse(response);
    }

    [HttpDelete("{id}")]
    [EndpointSummary("A/B Test Deneyini Sil")]
    public async Task<IActionResult> DeleteAbTest(long id, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new DeleteAbTestRequest { ShopId = resolvedShopId, Id = id };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }
}
