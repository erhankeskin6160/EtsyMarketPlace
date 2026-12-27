namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Mcp.Media;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/v{version:apiVersion}/etsy/mcp/media")]
[Route("api/etsy/mcp/media")]
public sealed class McpMediaController : ControllerBase
{
    private readonly IMcpMediaStagingService _mediaService;

    public McpMediaController(IMcpMediaStagingService mediaService)
    {
        _mediaService = mediaService ?? throw new ArgumentNullException(nameof(mediaService));
    }

    [HttpPost]
    [RequestSizeLimit(100_000_000)]
    [EndpointSummary("Gemini Web Chrome Uzantısı için geçici görsel yükleme (EXIF/pHash temizliği + 24s TTL)")]
    public async Task<IActionResult> UploadMedia(
        [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken = default)
    {
        if (files is null || files.Count == 0)
        {
            return BadRequest(new { error = "En az bir görsel dosyası ('files') gönderilmelidir." });
        }

        var inputs = new List<McpStagedImageInput>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, cancellationToken);
            inputs.Add(new McpStagedImageInput(
                FileName: file.FileName,
                ContentType: file.ContentType ?? string.Empty,
                Data: ms.ToArray(),
                Rank: i + 1));
        }

        var baseUrl = $"{Request.Scheme}://{Request.Host}".TrimEnd('/');
        var result = await _mediaService.StageImagesAsync(inputs, baseUrl, cancellationToken);
        if (!result.Succeeded)
        {
            return BadRequest(new
            {
                error = result.ErrorMessage ?? "Görseller yüklenemedi.",
                warnings = result.Warnings
            });
        }

        return Ok(new
        {
            count = result.Items.Count,
            items = result.Items,
            warnings = result.Warnings
        });
    }

    [HttpGet("{fileName}")]
    [AllowAnonymous]
    [EndpointSummary("Etsy v3 / MCP tarafından indirilebilir geçici görsel dosyası")]
    public async Task<IActionResult> GetMedia(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        var stored = await _mediaService.GetImageAsync(fileName, cancellationToken);
        if (stored is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=3600";
        return File(stored.Content, stored.ContentType, stored.FileName);
    }
}
