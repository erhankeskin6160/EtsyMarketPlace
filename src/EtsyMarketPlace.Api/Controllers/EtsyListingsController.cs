namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using MediatR;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.Common.Localization;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Features.Listings.Commands.AiOptimizeListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.CreateListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.RunVariationPricingAgent;
using EtsyMarketPlace.Application.Features.Listings.Commands.SuggestListingVariations;
using EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListing;
using EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListingState;
using EtsyMarketPlace.Application.Features.Listings.Images;
using EtsyMarketPlace.Application.Features.Listings.Inventory;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetListingAudits;
using EtsyMarketPlace.Application.Features.Listings.Queries.GetShopListings;

[ApiController]
[Route("api/v{version:apiVersion}/etsy")]
[Route("api/etsy")]
public class EtsyListingsController : BaseApiController
{
    private readonly IConfiguration _config;
    private readonly IMediator _mediator;

    public EtsyListingsController(
        IConfiguration config,
        IMediator mediator)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [HttpGet("shop/listings")]
    [EndpointSummary("Mağazanın Aktif Listinglerini ve Yapısal SEO Analizini Getir")]
    public async Task<IActionResult> GetShopListings([FromQuery] string shopId = "53236321", [FromQuery] int limit = 50, CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetShopListingsRequest { ShopId = resolvedShopId, Limit = limit };
        var response = await _mediator.Send(request, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/{listingId}/ai-optimize")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Listing İçin Yapay Zeka SEO ve Başlık/Tag Optimizasyonu")]
    public async Task<IActionResult> AiOptimizeListing(
        string listingId,
        [FromQuery] string? shopId,
        [FromBody] OptimizeListingApiRequest request,
        CancellationToken cancellationToken)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var isGeminiOrDefault = string.IsNullOrWhiteSpace(request?.Provider)
            || request.Provider.Contains("Gemini", StringComparison.OrdinalIgnoreCase);

        var apiKey = !string.IsNullOrWhiteSpace(request?.ApiKey)
            ? request.ApiKey.Trim()
            : isGeminiOrDefault && Request.Headers.TryGetValue("X-Gemini-Api-Key", out var hKey) && !string.IsNullOrWhiteSpace(hKey)
                ? hKey.ToString().Trim()
                : isGeminiOrDefault
                    ? _config["Gemini:ApiKey"] ?? string.Empty
                    : string.Empty;

        var command = new OptimizeListingCommandDto(
            resolvedShopId,
            request?.Title,
            request?.Description,
            request?.Tags,
            request?.TargetKeyword,
            request?.DescriptionStyle,
            request?.FocusKeywords,
            request?.TargetBuyerPersona,
            request?.Tone,
            request?.Model,
            apiKey,
            request?.Provider);

        var req = new AiOptimizeListingRequest
        {
            ListingId = listingId,
            ShopId = resolvedShopId,
            Command = command
        };

        var response = await _mediator.Send(req, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("listings/{listingId}")]
    [EndpointSummary("İlanı Başlık, Etiket ve Açıklama ile Doğrudan Etsy'de Güncelle")]
    public async Task<IActionResult> UpdateListing(
        string listingId,
        [FromBody] UpdateListingApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);
        var reqDto = new UpdateListingRequestDto(
            resolvedShopId,
            request.Title,
            request.Description,
            request.Tags,
            request.Materials);

        var req = new UpdateListingCommandRequest
        {
            ListingId = listingId,
            ShopId = resolvedShopId,
            Dto = reqDto
        };

        var response = await _mediator.Send(req, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings")]
    [EndpointSummary("Hızlı Ürün Ekleme (Fast Creator) ile Etsy'de ilan, varyasyon ve personalization soruları oluştur")]
    public async Task<IActionResult> CreateListing(
        [FromBody] CreateListingApiRequest request,
        CancellationToken cancellationToken)
    {
        var resolvedShopId = ResolveShopId(request.ShopId, _config);
        var command = new FastListingPublishCommand(
            ShopId: resolvedShopId,
            Title: request.Title,
            Description: request.Description,
            Price: request.Price,
            Quantity: request.Quantity,
            TaxonomyId: request.TaxonomyId,
            ShippingProfileId: request.ShippingProfileId,
            ReadinessStateId: request.ReadinessStateId,
            IsDigital: request.IsDigital,
            Tags: request.Tags,
            Materials: request.Materials,
            State: request.State,
            WhoMade: request.WhoMade,
            WhenMade: request.WhenMade,
            Images: request.Images?.Select(i => new ListingImageInput(i.DataUrl, i.Url, i.Rank, i.AltText)).ToList(),
            Variations: request.Variations?.Select(v => new ListingVariationInput(v.Key, v.Price, v.Quantity, v.Active, v.ImageRank)).ToList(),
            VariationGroups: request.VariationGroups?.Select(g => new ListingVariationGroupInput(g.Name, g.Values)).ToList(),
            ReturnPolicyId: request.ReturnPolicyId,
            IsPersonalizable: request.IsPersonalizable,
            PersonalizationIsRequired: request.PersonalizationIsRequired,
            PersonalizationCharCountMax: request.PersonalizationCharCountMax,
            PersonalizationInstructions: request.PersonalizationInstructions,
            Attributes: request.Attributes?.Select(a => new ListingAttributeInput(
                a.PropertyId,
                a.ValueIds ?? Array.Empty<long>(),
                a.Values ?? Array.Empty<string>(),
                a.ScaleId)).ToList(),
            PersonalizationQuestions: request.PersonalizationQuestions?.Select(q => new ListingPersonalizationQuestionInput(
                q.QuestionText,
                q.QuestionType,
                q.Required,
                q.Instructions,
                q.MaxAllowedCharacters,
                q.Options,
                q.AddOnPrice)).ToList()
        );

        var req = new CreateListingCommandRequest { Command = command };
        var response = await _mediator.Send(req, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("taxonomy/{taxonomyId:long}/properties")]
    [EndpointSummary("Seçili Etsy Yaprak Kategorisinin Resmi Özellik (Attributes) Listesini Getir")]
    public async Task<IActionResult> GetTaxonomyProperties(
        long taxonomyId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var query = new EtsyMarketPlace.Application.Features.Listings.Queries.GetTaxonomyProperties.GetTaxonomyPropertiesQuery(taxonomyId, resolvedShopId);
        var response = await _mediator.Send(query, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPatch("listings/{listingId:long}/state")]
    [EndpointSummary("Etsy İlan Durumunu Güncelle (draft / active / inactive)")]
    public async Task<IActionResult> UpdateListingState(
        long listingId,
        [FromBody] UpdateListingStateApiRequest request,
        [FromQuery] string shopId = "53236321",
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var req = new UpdateListingStateCommandRequest
        {
            ListingId = listingId,
            ShopId = resolvedShopId,
            State = request.State
        };

        var response = await _mediator.Send(req, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("listings/audits")]
    [EndpointSummary("Daha Önce Yapılan Listing AI Denetim Geçmişini Getir")]
    public async Task<IActionResult> GetListingAudits([FromQuery] string shopId = "53236321", CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var request = new GetListingAuditsRequest { ShopId = resolvedShopId };
        var response = await _mediator.Send(request, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("listings/{listingId:long}/images")]
    [EndpointSummary("Etsy İlanına Ait Tüm Görselleri Sıralı Olarak Getir")]
    public async Task<IActionResult> GetListingImages(
        long listingId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var query = new GetListingImagesQuery { ShopId = resolvedShopId, ListingId = listingId };
        var response = await _mediator.Send(query, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("listings/{listingId:long}/images/sync")]
    [RequestSizeLimit(104_857_600)]
    [EndpointSummary("Etsy İlan Görsellerini Senkronize Et (Yükleme, Sıralama, Silme + Anti-Ban EXIF/pHash)")]
    public async Task<IActionResult> SyncListingImages(
        long listingId,
        [FromBody] SyncListingImagesApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var command = new SyncListingImagesCommand
        {
            ShopId = resolvedShopId,
            ListingId = listingId,
            Items = (request?.Items ?? Array.Empty<SyncListingImageItemApiRequest>())
                .Select(i => new SyncListingImageItem(i.ListingImageId, i.DataUrl, i.FileName, i.Rank))
                .ToList()
        };

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/{listingId:long}/images/ai-audit")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Görsel Alt-Text (SEO) Önerileri ve Kapak CTR Görsel Kalite Skoru Üret")]
    public async Task<IActionResult> AnalyzeListingImages(
        long listingId,
        [FromBody] AnalyzeListingImagesApiRequest? request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request?.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var command = new AnalyzeListingImagesCommand
        {
            ShopId = resolvedShopId,
            ListingId = listingId,
            Title = request?.Title ?? string.Empty,
            Provider = request?.Provider,
            Model = request?.Model,
            ApiKey = request?.ApiKey
        };

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("listings/{listingId:long}/images/alt-text")]
    [EndpointSummary("Etsy İlan Görsellerinin Alt-Text (SEO) Alanlarını Güncelle")]
    public async Task<IActionResult> UpdateListingImagesAltText(
        long listingId,
        [FromBody] UpdateListingImagesAltTextApiRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request?.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var command = new UpdateListingImagesAltTextCommand
        {
            ShopId = resolvedShopId,
            ListingId = listingId,
            Items = (request?.Items ?? Array.Empty<UpdateImageAltTextApiItem>())
                .Select(i => new UpdateImageAltTextItem(i.ListingImageId, i.Rank, i.AltText ?? string.Empty))
                .ToList()
        };

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("listings/{listingId:long}/inventory")]
    [EndpointSummary("Etsy İlanının Mevcut Varyasyon & Stok (Inventory) Matrisini Getir")]
    public async Task<IActionResult> GetListingInventory(
        long listingId,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(shopId, _config);
        var query = new GetListingInventoryQuery { ShopId = resolvedShopId, ListingId = listingId };
        var response = await _mediator.Send(query, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("listings/{listingId:long}/inventory")]
    [EndpointSummary("Etsy İlanının Varyasyon & Stok (Inventory) Matrisini Güncelle ve Doğrula")]
    public async Task<IActionResult> UpdateListingInventory(
        long listingId,
        [FromBody] UpdateListingInventoryRequestDto request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = !string.IsNullOrWhiteSpace(request?.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var command = new UpdateListingInventoryCommand
        {
            ShopId = resolvedShopId,
            ListingId = listingId,
            Request = request!
        };

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/ai-pricing-agent")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Etsy Rakip Analizi, Kargo Modülü ve LLM ile Varyasyon Fiyatlandırma Ajanı")]
    public async Task<IActionResult> RunVariationPricingAgent(
        [FromBody] VariationPricingAgentRequestDto request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.Title))
        {
            return BadRequest(new
        {
            success = false,
            message = ValidationMessageLocalizer.Pick(
                "Fiyatlandırma ajanı için ürün başlığı gereklidir.",
                "Product title is required for the pricing agent.")
        });
        }

        var resolvedShopId = !string.IsNullOrWhiteSpace(request.ShopId)
            ? request.ShopId.Trim()
            : ResolveShopId(shopId, _config);

        var isGeminiOrDefault = string.IsNullOrWhiteSpace(request.Provider)
            || request.Provider.Contains("Gemini", StringComparison.OrdinalIgnoreCase);

        var resolvedApiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
            ? request.ApiKey.Trim()
            : isGeminiOrDefault && Request.Headers.TryGetValue("X-Gemini-Api-Key", out var hKey) && !string.IsNullOrWhiteSpace(hKey)
                ? hKey.ToString().Trim()
                : isGeminiOrDefault
                    ? _config["Gemini:ApiKey"] ?? string.Empty
                    : string.Empty;

        var enrichedRequest = request with
        {
            ShopId = resolvedShopId,
            ApiKey = resolvedApiKey
        };

        var response = await _mediator.Send(new RunVariationPricingAgentCommand(enrichedRequest), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("listings/ai-suggest-variations")]
    [EnableRateLimiting(RateLimitPolicies.AiGateway)]
    [EndpointSummary("Başlık, Açıklama, Etiket, Malzeme ve Kategori Analizi ile Ürüne Özel AI Varyasyon Önerisi")]
    public async Task<IActionResult> SuggestListingVariations(
        [FromBody] SuggestListingVariationsRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (request == null || (string.IsNullOrWhiteSpace(request.Title) && string.IsNullOrWhiteSpace(request.Description)))
        {
            return BadRequest(new
        {
            success = false,
            message = ValidationMessageLocalizer.Pick(
                "AI varyasyon önerisi için en az ürün başlığı veya açıklaması gereklidir.",
                "At least a product title or description is required for AI variation suggestions.")
        });
        }

        var isGeminiOrDefault = string.IsNullOrWhiteSpace(request.Provider)
            || request.Provider.Contains("Gemini", StringComparison.OrdinalIgnoreCase);

        var resolvedApiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
            ? request.ApiKey.Trim()
            : isGeminiOrDefault && Request.Headers.TryGetValue("X-Gemini-Api-Key", out var hKey) && !string.IsNullOrWhiteSpace(hKey)
                ? hKey.ToString().Trim()
                : isGeminiOrDefault
                    ? _config["Gemini:ApiKey"] ?? string.Empty
                    : string.Empty;

        var enrichedRequest = request with
        {
            ApiKey = resolvedApiKey
        };

        var response = await _mediator.Send(new SuggestListingVariationsCommand(enrichedRequest), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }
}

public sealed record AnalyzeListingImagesApiRequest(
    string? ShopId,
    string? Title,
    string? Provider,
    string? Model,
    string? ApiKey
);

public sealed record UpdateImageAltTextApiItem(
    long ListingImageId,
    int Rank,
    string? AltText
);

public sealed record UpdateListingImagesAltTextApiRequest(
    string? ShopId,
    System.Collections.Generic.IReadOnlyList<UpdateImageAltTextApiItem>? Items
);

public sealed record SyncListingImageItemApiRequest(
    long? ListingImageId,
    string? DataUrl,
    string? FileName,
    int Rank
);

public sealed record SyncListingImagesApiRequest(
    string? ShopId,
    System.Collections.Generic.IReadOnlyList<SyncListingImageItemApiRequest>? Items
);
