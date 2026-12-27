namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using MediatR;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Application.Features.BatchQueue.Commands.ClearCompletedBatch;
using EtsyMarketPlace.Application.Features.BatchQueue.Commands.EnqueueBatchItems;
using EtsyMarketPlace.Application.Features.BatchQueue.Commands.ProcessBatchItem;
using EtsyMarketPlace.Application.Features.BatchQueue.Commands.RunBatchQueue;
using EtsyMarketPlace.Application.Features.BatchQueue.Queries.GetBatchQueue;

[ApiController]
[Route("api/v{version:apiVersion}/etsy/batch-queue")]
[Route("api/etsy/batch-queue")]
public class EtsyBatchQueueController : BaseApiController
{
    private readonly IMediator _mediator;
    private readonly IConfiguration _config;

    public EtsyBatchQueueController(IMediator mediator, IConfiguration config)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    [HttpGet("")]
    [EndpointSummary("Batch Kuyruğundaki İlanları Getir")]
    public async Task<IActionResult> GetBatchQueue([FromQuery] string? status, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetBatchQueueRequest { ShopId = resolvedShopId, Status = status };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("enqueue")]
    [EndpointSummary("Toplu Optimizasyon Kuyruğuna İlan Ekle")]
    public async Task<IActionResult> EnqueueBatchItems([FromBody] BatchEnqueueRequest request, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var ownerId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.Identity?.Name;
        var cmd = new EnqueueBatchItemsRequest
        {
            ShopId = resolvedShopId,
            OwnerUserId = ownerId,
            Items = request?.Items ?? []
        };
        var response = await _mediator.Send(cmd, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("run")]
    [EndpointSummary("F2: Bekleyen Kuyruk Öğelerini Sunucuda Gerçek AI + Pre-Flight Hattıyla İşle")]
    public async Task<IActionResult> RunBatchQueue([FromQuery] int maxItems = 25, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new RunBatchQueueCommand { ShopId = resolvedShopId, MaxItems = maxItems }, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("{id:long}/optimize")]
    [EndpointSummary("F2: Tekil Kuyruk Öğesini Sunucuda Gerçek AI + Pre-Flight Hattıyla Optimize Et")]
    public async Task<IActionResult> OptimizeSingleBatchItem(long id, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new OptimizeSingleBatchItemCommand { ShopId = resolvedShopId, Id = id }, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("{id:long}/sync-etsy")]
    [EndpointSummary("F2: Optimize Edilmiş Kuyruk Öğesini Pre-Flight + Snapshot ile Canlı Etsy'ye Aktar")]
    public async Task<IActionResult> SyncBatchItemToEtsy(
        long id,
        [FromQuery] bool acknowledgeRiskOverride = false,
        [FromQuery] string? shopId = null,
        CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var ownerId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.Identity?.Name;
        var response = await _mediator.Send(new SyncBatchItemToEtsyCommand
        {
            ShopId = resolvedShopId,
            Id = id,
            OwnerUserId = ownerId,
            AcknowledgeRiskOverride = acknowledgeRiskOverride
        }, ct);
        return FromServiceResponse(response);
    }

    [HttpPost("{id}/process")]
    [EndpointSummary("Batch Kuyruk Öğesini İşlenmiş Olarak Güncelle")]
    public async Task<IActionResult> ProcessBatchItem(long id, [FromBody] BatchProcessRequest req, [FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var cmd = new ProcessBatchItemRequest
        {
            ShopId = resolvedShopId,
            Id = id,
            OptimizedTitle = req.OptimizedTitle,
            OptimizedDescription = req.OptimizedDescription,
            OptimizedTags = req.OptimizedTags,
            OverallScore = req.OverallScore,
            Status = req.Status
        };
        var response = await _mediator.Send(cmd, ct);
        return FromServiceResponse(response);
    }

    [HttpDelete("completed")]
    [EndpointSummary("Tamamlanan Kuyruk Öğelerini Temizle")]
    public async Task<IActionResult> ClearCompletedBatch([FromQuery] string? shopId = null, CancellationToken ct = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new ClearCompletedBatchRequest { ShopId = resolvedShopId };
        var response = await _mediator.Send(request, ct);
        return FromServiceResponse(response);
    }
}
