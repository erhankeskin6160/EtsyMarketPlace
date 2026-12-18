using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Listings.ConversionIntelligence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace EtsyMarketPlace.Api.Controllers;

/// <summary>
/// Etsy API v3 Reviews API &amp; Listing Videos API tabanlı İade/Yorum Zekâsı ve
/// Video Dönüşüm Stüdyosu uçları (Thin Controller — tüm iş mantığı MediatR işleyicilerindedir).
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/etsy/conversion")]
[Route("api/etsy/conversion")]
public sealed class EtsyConversionController(
    IMediator mediator,
    IConfiguration config,
    IHttpClientFactory httpClientFactory) : BaseApiController
{
    [HttpGet("review-refund-intelligence")]
    [EndpointSummary("Etsy Reviews API + İade Geçmişi İle İlan Sağlık ve İade Riski Analizi")]
    public async Task<IActionResult> GetReviewRefundIntelligence(
        [FromQuery] string shopId = "53236321",
        [FromQuery] int lookbackDays = 180,
        [FromQuery] int limit = 60,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        var response = await mediator.Send(
            new GetReviewRefundIntelligenceQuery(resolvedShopId, lookbackDays, limit),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/{listingId:long}/suggest-protection-fix")]
    [EndpointSummary("Riskli İlan İçin AI Alıcı Koruma Bloğu & Profil Önerisi (Önizleme/Diff)")]
    public async Task<IActionResult> SuggestProtectionFix(
        long listingId,
        [FromBody] SuggestProtectionFixApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, config);

        var apiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
            ? request.ApiKey.Trim()
            : Request.Headers.TryGetValue("X-Gemini-Api-Key", out var hKey) && !string.IsNullOrWhiteSpace(hKey)
                ? hKey.ToString().Trim()
                : config["Gemini:ApiKey"];

        var response = await mediator.Send(
            new SuggestListingProtectionFixCommand(
                resolvedShopId,
                listingId,
                request.Title ?? string.Empty,
                request.CurrentDescription ?? string.Empty,
                request.DetectedRootCauses ?? Array.Empty<string>(),
                request.LowRatingReviewSamples ?? Array.Empty<string>(),
                request.CurrentShippingProfileId,
                request.CurrentReadinessStateId,
                apiKey,
                request.Model),
            cancellationToken);

        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/{listingId:long}/apply-protection-fix")]
    [EndpointSummary("Onaylanan Alıcı Koruma Açıklaması ve Kargo/Hazırlık Profilini Canlı Etsy'ye Uygula")]
    public async Task<IActionResult> ApplyProtectionFix(
        long listingId,
        [FromBody] ApplyProtectionFixApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, config);

        var response = await mediator.Send(
            new ApplyListingProtectionFixCommand(
                resolvedShopId,
                listingId,
                request.NewDescription,
                request.ShippingProfileId,
                request.ReadinessStateId),
            cancellationToken);

        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("video-audit")]
    [EndpointSummary("Aktif İlanlarda Etsy Listing Videos API Taraması (Videosu Eksik İlanları Önceliklendir)")]
    public async Task<IActionResult> GetVideoAudit(
        [FromQuery] string shopId = "53236321",
        [FromQuery] int limit = 40,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        var response = await mediator.Send(new GetListingVideoAuditQuery(resolvedShopId, limit), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/{listingId:long}/videos")]
    [RequestSizeLimit(105_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 105_000_000)]
    [EndpointSummary("İlana Canlı Etsy Videosu Yükle (MP4/MOV/WEBM, Max 100 MB)")]
    public async Task<IActionResult> UploadListingVideo(
        long listingId,
        IFormFile video,
        [FromQuery] string shopId = "53236321",
        [FromForm] string? name = null,
        CancellationToken cancellationToken = default)
    {
        if (video is null || video.Length == 0)
            return BadRequest(new { message = "Video dosyası zorunludur." });

        if (video.Length > UploadListingVideoHandler.MaxVideoSizeBytes)
            return BadRequest(new { message = "Video dosyası 100 MB sınırını aşıyor." });

        using var ms = new MemoryStream((int)Math.Min(video.Length, int.MaxValue));
        await video.CopyToAsync(ms, cancellationToken);

        var resolvedShopId = ResolveShopId(shopId, config);
        var fileName = string.IsNullOrWhiteSpace(name) ? video.FileName : name.Trim();
        var response = await mediator.Send(
            new UploadListingVideoCommand(resolvedShopId, listingId, ms.ToArray(), fileName, video.ContentType),
            cancellationToken);

        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpDelete("listings/{listingId:long}/videos/{videoId:long}")]
    [EndpointSummary("İlandaki Mevcut Etsy Videosunu Sil")]
    public async Task<IActionResult> DeleteListingVideo(
        long listingId,
        long videoId,
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        var response = await mediator.Send(new DeleteListingVideoCommand(resolvedShopId, listingId, videoId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("image-proxy")]
    [EndpointSummary("Tarayıcı Canvas Video Üreteci İçin SSRF Korumalı Etsy CDN Görsel Proxy")]
    public async Task<IActionResult> ProxyEtsyImage(
        [FromQuery] string url,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "i.etsystatic.com", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Yalnızca https://i.etsystatic.com/ görsellerine izin verilir." });
        }

        var client = httpClientFactory.CreateClient();
        using var res = await client.GetAsync(uri, cancellationToken);
        if (!res.IsSuccessStatusCode)
            return StatusCode((int)res.StatusCode);

        var contentType = res.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { message = "Geçersiz görsel içeriği." });

        var bytes = await res.Content.ReadAsByteArrayAsync(cancellationToken);
        return File(bytes, contentType);
    }
}

public sealed record SuggestProtectionFixApiRequest(
    string? ShopId,
    string? Title,
    string? CurrentDescription,
    IReadOnlyList<string>? DetectedRootCauses,
    IReadOnlyList<string>? LowRatingReviewSamples,
    long? CurrentShippingProfileId,
    long? CurrentReadinessStateId,
    string? ApiKey,
    string? Model);

public sealed record ApplyProtectionFixApiRequest(
    string? ShopId,
    string? NewDescription,
    long? ShippingProfileId,
    long? ReadinessStateId);
