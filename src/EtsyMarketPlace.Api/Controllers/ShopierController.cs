namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Application.Features.Shopier;
using EtsyMarketPlace.Application.Shopier;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

[Authorize]
[RequireFeatureFlag("shopier_export")]
[ApiController]
[Route("api/v{version:apiVersion}/shopier")]
[Route("api/shopier")]
public sealed class ShopierController : BaseApiController
{
    private readonly IConfiguration _config;
    private readonly IMediator _mediator;

    public ShopierController(IConfiguration config, IMediator mediator)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [HttpGet("settings")]
    [EndpointSummary("Mağaza Shopier Bağlantı ve Aktarım Ayarlarını Getir (Maskeli)")]
    public async Task<IActionResult> GetSettings([FromQuery] string? shopId = null, CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(new GetShopierSettingsQuery(resolvedShopId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("settings")]
    [EndpointSummary("Mağaza Shopier Personal Access Token ve Varsayılan Ayarlarını Şifreli Kaydet")]
    public async Task<IActionResult> SaveSettings(
        [FromBody] SaveShopierSettingsCommand request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var cmd = request with { ShopId = resolvedShopId };
        var response = await _mediator.Send(new SaveShopierSettingsRequest(cmd), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("test-connection")]
    [EndpointSummary("Shopier REST API v1 Bağlantısını Test Et")]
    public async Task<IActionResult> TestConnection(
        [FromBody] TestShopierConnectionBody? body = null,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mediator.Send(
            new TestShopierConnectionCommand(resolvedShopId, body?.PersonalAccessToken),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("preview")]
    [EndpointSummary("Etsy İlanını Türkçe'ye Çevir ve Shopier TL Fiyatını Önizle")]
    public async Task<IActionResult> PreviewExport(
        [FromBody] ShopierExportPreviewRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var resolvedKey = ResolveAiApiKeyHeader(request.AiApiKey);
        var payload = request with { ShopId = resolvedShopId, AiApiKey = resolvedKey };
        var response = await _mediator.Send(new PreviewShopierExportCommand(payload), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("export/{listingId}")]
    [EndpointSummary("Etsy İlanını Tek Tıkla Türkçe Çevirip Shopier'e Aktar")]
    public async Task<IActionResult> ExportListing(
        string listingId,
        [FromBody] ShopierExportListingRequest? request = null,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request?.ShopId)
            ? request!.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var resolvedKey = ResolveAiApiKeyHeader(request?.AiApiKey);
        var payload = (request ?? new ShopierExportListingRequest(resolvedShopId, listingId)) with
        {
            ShopId = resolvedShopId,
            ListingId = listingId,
            AiApiKey = resolvedKey
        };

        var response = await _mediator.Send(new ExportListingToShopierCommand(payload), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("export-batch")]
    [EndpointSummary("Seçili Etsy İlanlarını Toplu Olarak Türkçe Çevirip Shopier'e Aktar")]
    public async Task<IActionResult> ExportBatch(
        [FromBody] ShopierBatchExportRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var resolvedKey = ResolveAiApiKeyHeader(request.AiApiKey);
        var payload = request with { ShopId = resolvedShopId, AiApiKey = resolvedKey };
        var response = await _mediator.Send(new BatchExportToShopierCommand(payload), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    private string? ResolveAiApiKeyHeader(string? bodyKey)
    {
        if (!string.IsNullOrWhiteSpace(bodyKey))
            return bodyKey.Trim();

        if (Request.Headers.TryGetValue("X-Gemini-Api-Key", out var hKey) && !string.IsNullOrWhiteSpace(hKey))
            return hKey.ToString().Trim();

        return null;
    }

    public sealed record TestShopierConnectionBody(string? PersonalAccessToken = null);
}
