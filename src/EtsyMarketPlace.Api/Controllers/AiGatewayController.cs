namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Api.Models;
using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Application.AiGateway;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

[ApiController]
[Authorize]
[SkipShopAccessCheck]
[EnableRateLimiting(RateLimitPolicies.AiGateway)]
[Route("api/v{version:apiVersion}")]
[Route("api")]
public sealed class AiGatewayController : BaseApiController
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IEvrenAiGatewayService _evrenGateway;
    private readonly IUnifiedAiGatewayService _unifiedGateway;

    public AiGatewayController(
        IEvrenAiGatewayService evrenGateway,
        IUnifiedAiGatewayService unifiedGateway)
    {
        _evrenGateway = evrenGateway ?? throw new ArgumentNullException(nameof(evrenGateway));
        _unifiedGateway = unifiedGateway ?? throw new ArgumentNullException(nameof(unifiedGateway));
    }

    [HttpPost("ai/chat")]
    [EndpointSummary("Birleşik Çoklu Sağlayıcı AI Chat Gateway (OpenAI, Gemini, Claude, DeepSeek, Grok, Evren)")]
    public async Task<IActionResult> CompleteChat(
        [FromBody] AiGatewayChatRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _unifiedGateway.CompleteChatAsync(request, cancellationToken);
        if (!result.Success)
        {
            // Upstream 401/403 must NEVER be returned as HTTP 401/403 from VDS,
            // otherwise the Angular JWT interceptor logs out the authenticated user.
            var httpStatus = result.StatusCode switch
            {
                StatusCodes.Status400BadRequest => StatusCodes.Status400BadRequest,
                StatusCodes.Status429TooManyRequests => StatusCodes.Status429TooManyRequests,
                _ => StatusCodes.Status502BadGateway
            };

            var msg = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? "AI Gateway isteği başarısız oldu."
                : result.ErrorMessage;

            return StatusCode(httpStatus, new AiGatewayErrorResponse(
                Success: false,
                Message: msg,
                Error: msg,
                ErrorMessage: msg,
                StatusCode: httpStatus,
                UpstreamStatusCode: result.StatusCode,
                IsBudgetExceeded: result.IsBudgetExceeded,
                Provider: result.Provider,
                ResolvedModel: result.ResolvedModel,
                Telemetry: result.Telemetry));
        }

        return Ok(result);
    }

    [HttpPost("ai/chat/stream")]
    [EndpointSummary("Birleşik Çoklu Sağlayıcı AI SSE Streaming Gateway (X-Accel-Buffering: no)")]
    public async Task<IActionResult> StreamChat(
        [FromBody] AiGatewayChatRequest request,
        CancellationToken cancellationToken = default)
    {
        var preFlight = await _unifiedGateway.ValidateStreamPreFlightAsync(request, cancellationToken);
        if (!preFlight.Allowed)
        {
            var httpStatus = preFlight.StatusCode == StatusCodes.Status429TooManyRequests
                ? StatusCodes.Status429TooManyRequests
                : StatusCodes.Status400BadRequest;

            var msg = string.IsNullOrWhiteSpace(preFlight.ErrorMessage)
                ? "AI stream isteği doğrulanamadı."
                : preFlight.ErrorMessage;

            return StatusCode(httpStatus, new AiGatewayErrorResponse(
                Success: false,
                Message: msg,
                Error: msg,
                ErrorMessage: msg,
                StatusCode: httpStatus,
                UpstreamStatusCode: preFlight.StatusCode,
                IsBudgetExceeded: preFlight.IsBudgetExceeded));
        }

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        try
        {
            await foreach (var ev in _unifiedGateway.StreamChatAsync(request, cancellationToken))
            {
                var safeEvent = ev.StatusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden
                    ? ev with { StatusCode = StatusCodes.Status502BadGateway }
                    : ev;

                var payload = JsonSerializer.Serialize(safeEvent, SseJsonOptions);
                var frame = $"event: {safeEvent.EventType}\ndata: {payload}\n\n";
                await Response.WriteAsync(frame, cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Client closed SSE connection mid-stream
        }

        return new EmptyResult();
    }

    [HttpPost("ai/test-connection")]
    [EndpointSummary("Tüm AI Sağlayıcıları için Sunucu-Taraflı Bağlantı ve Anahtar Doğrulama Testi")]
    public async Task<IActionResult> TestConnection(
        [FromBody] AiProviderTestRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _unifiedGateway.TestConnectionAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("ai/chain/execute")]
    [EndpointSummary("Çok Aşamalı Görsel veya Mağaza Teşhis Prompt Zinciri Yürütme")]
    public async Task<IActionResult> ExecutePromptChain(
        [FromBody] AiPromptChainRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _unifiedGateway.ExecutePromptChainAsync(request, cancellationToken);
            return Ok(result);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return StatusCode(StatusCodes.Status400BadRequest, new AiGatewayErrorResponse(
                Success: false,
                Message: ex.Message,
                Error: ex.Message,
                ErrorMessage: ex.Message,
                StatusCode: StatusCodes.Status400BadRequest,
                UpstreamStatusCode: StatusCodes.Status400BadRequest));
        }
        catch (InvalidOperationException ex)
        {
            bool isBudget = ex.Message.Contains("bütçe", StringComparison.OrdinalIgnoreCase) ||
                            ex.Message.Contains("429", StringComparison.OrdinalIgnoreCase);
            bool isConfigOrOffline = ex.Message.Contains("Offline", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("API anahtarı", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("adayı bulunamadı", StringComparison.OrdinalIgnoreCase);

            var httpStatus = isBudget
                ? StatusCodes.Status429TooManyRequests
                : isConfigOrOffline
                    ? StatusCodes.Status400BadRequest
                    : StatusCodes.Status502BadGateway;

            return StatusCode(httpStatus, new AiGatewayErrorResponse(
                Success: false,
                Message: ex.Message,
                Error: ex.Message,
                ErrorMessage: ex.Message,
                StatusCode: httpStatus,
                UpstreamStatusCode: httpStatus,
                IsBudgetExceeded: isBudget));
        }
    }

    [HttpPost("ai/evren/test-connection")]
    [EndpointSummary("T.C. SSB EVREN Milli Yapay Zeka API bağlantı ve model doğrulama testi")]
    public async Task<IActionResult> TestEvrenConnection(
        [FromBody] EvrenTestConnectionCommand request,
        CancellationToken cancellationToken = default)
    {
        var result = await _evrenGateway.TestConnectionAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("ai/evren/chat-completions")]
    [EndpointSummary("T.C. SSB EVREN OpenAI-uyumlu Chat Completions CORS-güvenli VDS geçidi")]
    public async Task<IActionResult> CompleteEvrenChat(
        [FromBody] EvrenChatCompletionCommand request,
        CancellationToken cancellationToken = default)
    {
        var result = await _evrenGateway.CompleteChatAsync(request, cancellationToken);
        if (!result.Success)
        {
            // Upstream EVREN 401/403 must NEVER be returned as HTTP 401/403 from VDS,
            // otherwise the Angular JWT/validation interceptor misinterprets it as an expired user session.
            var httpStatus = result.StatusCode == 400 ? 400 : 502;
            var msg = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? "EVREN API isteği başarısız oldu."
                : result.ErrorMessage;

            return StatusCode(httpStatus, new
            {
                success = false,
                message = msg,
                error = msg,
                errorMessage = msg,
                upstreamStatusCode = result.StatusCode,
                resolvedModel = result.ResolvedModel
            });
        }

        return Ok(result);
    }
}
