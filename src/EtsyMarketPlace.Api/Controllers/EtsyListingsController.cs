using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Application.Common.Localization;
using EtsyMarketPlace.Application.Features.Listings.Commands.AiOptimizeListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.CreateListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.EvaluatePreFlight;
using EtsyMarketPlace.Application.Features.Listings.Commands.RollbackListingSnapshot;
using EtsyMarketPlace.Application.Features.Listings.Commands.RunVariationPricingAgent;
using EtsyMarketPlace.Application.Features.Listings.Commands.SuggestListingVariations;
using EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListingState;
using EtsyMarketPlace.Application.Features.Listings.Images;
using EtsyMarketPlace.Application.Features.Listings.Inventory;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetListingAudits;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetListingSnapshots;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetShopListings;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetTaxonomyProperties;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;

namespace EtsyMarketPlace.Api.Controllers;

[ApiController]
[Route("api/v{version:apiVersion}/etsy")]
[Route("api/etsy")]
public class EtsyListingsController(
    IConfiguration config,
    IMediator mediator) : BaseApiController
{
    [HttpGet("shop/listings")]
    [EndpointSummary("Mağazanın Aktif Listinglerini ve Yapısal SEO Analizini Getir")]
    public async Task<IActionResult> GetShopListings(
        [FromQuery] string shopId = "53236321",
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetShopListingsRequest { ShopId = ResolveShopId(shopId, config), Limit = limit },
            cancellationToken));

    [HttpPost("listings/{listingId}/ai-optimize")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Listing İçin Yapay Zeka SEO ve Başlık/Tag Optimizasyonu")]
    public async Task<IActionResult> AiOptimizeListing(
        string listingId,
        [FromQuery] string? shopId,
        [FromBody] OptimizeListingApiRequest request,
        CancellationToken cancellationToken)
    {
        var resolvedShopId = ResolveShopId(request?.ShopId, shopId, config);
        var resolvedApiKey = ResolveAiApiKey(request?.Provider, request?.ApiKey);

        var req = new AiOptimizeListingRequest
        {
            ListingId = listingId,
            ShopId = resolvedShopId,
            Command = request.ToOptimizeCommand(resolvedShopId, resolvedApiKey)
        };
        return FromServiceResponse(await mediator.Send(req, cancellationToken));
    }

    [HttpPut("listings/{listingId}")]
    [EndpointSummary("İlanı Başlık, Etiket ve Açıklama ile Doğrudan Etsy'de Güncelle")]
    public async Task<IActionResult> UpdateListing(
        string listingId,
        [FromBody] UpdateListingApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(request.ShopId, shopId, config);
        var req = new UpdateListingCommandRequest
        {
            ListingId = listingId,
            ShopId = resolvedShopId,
            Dto = new UpdateListingRequestDto(resolvedShopId, request.Title, request.Description, request.Tags, request.Materials)
        };
        return FromServiceResponse(await mediator.Send(req, cancellationToken));
    }

    [HttpPost("listings")]
    [RequestSizeLimit(120_000_000)]
    [EndpointSummary("Hızlı Ürün Ekleme (Fast Creator) ile Etsy'de ilan, varyasyon ve personalization soruları oluştur")]
    public async Task<IActionResult> CreateListing(
        [FromBody] CreateListingApiRequest request,
        CancellationToken cancellationToken)
    {
        var resolvedShopId = ResolveShopId(request.ShopId, config);
        var req = new CreateListingCommandRequest { Command = request.ToPublishCommand(resolvedShopId) };
        return FromServiceResponse(await mediator.Send(req, cancellationToken));
    }

    [HttpGet("taxonomy/{taxonomyId:long}/properties")]
    [EndpointSummary("Seçili Etsy Yaprak Kategorisinin Resmi Özellik (Attributes) Listesini Getir")]
    public async Task<IActionResult> GetTaxonomyProperties(
        long taxonomyId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetTaxonomyPropertiesQuery(taxonomyId, ResolveShopId(shopId, config)),
            cancellationToken));

    [HttpPatch("listings/{listingId:long}/state")]
    [EndpointSummary("Etsy İlan Durumunu Güncelle (draft / active / inactive)")]
    public async Task<IActionResult> UpdateListingState(
        long listingId,
        [FromBody] UpdateListingStateApiRequest request,
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new UpdateListingStateCommandRequest { ListingId = listingId, ShopId = ResolveShopId(shopId, config), State = request.State },
            cancellationToken));

    [HttpGet("listings/audits")]
    [EndpointSummary("Daha Önce Yapılan Listing AI Denetim Geçmişini Getir")]
    public async Task<IActionResult> GetListingAudits(
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetListingAuditsRequest { ShopId = ResolveShopId(shopId, config) },
            cancellationToken));

    [HttpGet("listings/{listingId:long}/images")]
    [EndpointSummary("Etsy İlanına Ait Tüm Görselleri Sıralı Olarak Getir")]
    public async Task<IActionResult> GetListingImages(
        long listingId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetListingImagesQuery { ShopId = ResolveShopId(shopId, config), ListingId = listingId },
            cancellationToken));

    [HttpPut("listings/{listingId:long}/images/sync")]
    [RequestSizeLimit(104_857_600)]
    [EndpointSummary("Etsy İlan Görsellerini Senkronize Et (Yükleme, Sıralama, Silme + Anti-Ban EXIF/pHash)")]
    public async Task<IActionResult> SyncListingImages(
        long listingId,
        [FromBody] SyncListingImagesApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new SyncListingImagesCommand
            {
                ShopId = ResolveShopId(request?.ShopId, shopId, config),
                ListingId = listingId,
                Items = request.ToSyncItems()
            },
            cancellationToken));

    [HttpPost("listings/{listingId:long}/images/ai-audit")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Görsel Alt-Text (SEO) Önerileri ve Kapak CTR Görsel Kalite Skoru Üret")]
    public async Task<IActionResult> AnalyzeListingImages(
        long listingId,
        [FromBody] AnalyzeListingImagesApiRequest? request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new AnalyzeListingImagesCommand
            {
                ShopId = ResolveShopId(request?.ShopId, shopId, config),
                ListingId = listingId,
                Title = request?.Title ?? string.Empty,
                Provider = request?.Provider,
                Model = request?.Model,
                ApiKey = request?.ApiKey
            },
            cancellationToken));

    [HttpPut("listings/{listingId:long}/images/alt-text")]
    [EndpointSummary("Etsy İlan Görsellerinin Alt-Text (SEO) Alanlarını Güncelle")]
    public async Task<IActionResult> UpdateListingImagesAltText(
        long listingId,
        [FromBody] UpdateListingImagesAltTextApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new UpdateListingImagesAltTextCommand
            {
                ShopId = ResolveShopId(request?.ShopId, shopId, config),
                ListingId = listingId,
                Items = request.ToAltTextItems()
            },
            cancellationToken));

    [HttpGet("listings/{listingId:long}/inventory")]
    [EndpointSummary("Etsy İlanının Mevcut Varyasyon & Stok (Inventory) Matrisini Getir")]
    public async Task<IActionResult> GetListingInventory(
        long listingId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new GetListingInventoryQuery { ShopId = ResolveShopId(shopId, config), ListingId = listingId },
            cancellationToken));

    [HttpPut("listings/{listingId:long}/inventory")]
    [EndpointSummary("Etsy İlanının Varyasyon & Stok (Inventory) Matrisini Güncelle ve Doğrula")]
    public async Task<IActionResult> UpdateListingInventory(
        long listingId,
        [FromBody] UpdateListingInventoryRequestDto request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
        => FromServiceResponse(await mediator.Send(
            new UpdateListingInventoryCommand
            {
                ShopId = ResolveShopId(request?.ShopId, shopId, config),
                ListingId = listingId,
                Request = request!
            },
            cancellationToken));

    [HttpPost("listings/ai-pricing-agent")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Etsy Rakip Analizi, Kargo Modülü ve LLM ile Varyasyon Fiyatlandırma Ajanı")]
    public async Task<IActionResult> RunVariationPricingAgent(
        [FromBody] VariationPricingAgentRequestDto request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Title))
        {
            return BadRequest(new
            {
                success = false,
                message = ValidationMessageLocalizer.Pick(
                    "Fiyatlandırma ajanı için ürün başlığı gereklidir.",
                    "Product title is required for the pricing agent.")
            });
        }

        var enrichedRequest = request with
        {
            ShopId = ResolveShopId(request.ShopId, shopId, config),
            ApiKey = ResolveAiApiKey(request.Provider, request.ApiKey)
        };
        return FromServiceResponse(await mediator.Send(new RunVariationPricingAgentCommand(enrichedRequest), cancellationToken));
    }

    [HttpPost("listings/ai-suggest-variations")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Başlık, Açıklama, Etiket, Malzeme ve Kategori Analizi ile Ürüne Özel AI Varyasyon Önerisi")]
    public async Task<IActionResult> SuggestListingVariations(
        [FromBody] SuggestListingVariationsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || (string.IsNullOrWhiteSpace(request.Title) && string.IsNullOrWhiteSpace(request.Description)))
        {
            return BadRequest(new
            {
                success = false,
                message = ValidationMessageLocalizer.Pick(
                    "AI varyasyon önerisi için en az ürün başlığı veya açıklaması gereklidir.",
                    "At least a product title or description is required for AI variation suggestions.")
            });
        }

        var enrichedRequest = request with { ApiKey = ResolveAiApiKey(request.Provider, request.ApiKey) };
        return FromServiceResponse(await mediator.Send(new SuggestListingVariationsCommand(enrichedRequest), cancellationToken));
    }

    [HttpPost("listings/pre-flight")]
    [EndpointSummary("F1: Birleşik Pre-Flight Kalite, IP/Marka ve En Kötü Senaryo Marj (C_max) Değerlendirmesi")]
    public async Task<IActionResult> EvaluatePreFlight(
        [FromBody] PreFlightListingInput input,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        return FromServiceResponse(await mediator.Send(
            new EvaluatePreFlightCommand { ShopId = resolvedShopId, Input = input },
            cancellationToken));
    }

    [HttpGet("listings/{listingId:long}/snapshots")]
    [EndpointSummary("F1: İlanın Otomatik Alınmış Geri Alma Anlık Görüntülerini (Snapshots) Listele")]
    public async Task<IActionResult> GetListingSnapshots(
        long listingId,
        [FromQuery] string? shopId = null,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        return FromServiceResponse(await mediator.Send(
            new GetListingSnapshotsQuery { ShopId = resolvedShopId, ListingId = listingId, Limit = limit },
            cancellationToken));
    }

    [HttpPost("listings/{listingId:long}/snapshots/{snapshotId:long}/rollback")]
    [EndpointSummary("F1: İlanı Seçilen Snapshot Sürümüne Geri Döndür")]
    public async Task<IActionResult> RollbackListingSnapshot(
        long listingId,
        long snapshotId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, config);
        var ownerId = User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? User?.Identity?.Name;
        return FromServiceResponse(await mediator.Send(
            new RollbackListingSnapshotCommand
            {
                ShopId = resolvedShopId,
                ListingId = listingId,
                SnapshotId = snapshotId,
                OwnerUserId = ownerId
            },
            cancellationToken));
    }

    private string ResolveAiApiKey(string? provider, string? requestApiKey)
    {
        var geminiHeader = Request.Headers.TryGetValue("X-Gemini-Api-Key", out var headerVal)
            ? headerVal.ToString()
            : null;
        return AiProviderApiKeyResolver.Resolve(provider, requestApiKey, geminiHeader, config["Gemini:ApiKey"]);
    }
}
