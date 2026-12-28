namespace EtsyMarketPlace.Application.AiGateway;

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

public sealed record AiCascadeExecutionResult(
    bool Success,
    string? Content,
    string? ReasoningContent,
    string? ErrorMessage,
    int StatusCode,
    string Provider,
    string ResolvedModel,
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens,
    IReadOnlyList<AiToolCallDto>? ToolCalls,
    bool FallbackTriggered,
    string? FallbackReason);

public sealed partial class AiResilienceInvoker
{
    public const int MaxRetriesPerModel = 2;

    private readonly IAiProviderClient _providerClient;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly ILogger<AiResilienceInvoker>? _logger;

    public AiResilienceInvoker(
        IAiProviderClient providerClient,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        ILogger<AiResilienceInvoker>? logger = null)
    {
        _providerClient = providerClient ?? throw new ArgumentNullException(nameof(providerClient));
        _delayAsync = delayAsync ?? Task.Delay;
        _logger = logger;
    }

    public async Task<AiCascadeExecutionResult> ExecuteWithCascadeAsync(
        AiGatewayChatRequest request,
        IReadOnlyList<AiCascadeCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (candidates == null || candidates.Count == 0)
        {
            return new AiCascadeExecutionResult(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: "Çalıştırılabilir AI sağlayıcı adayı bulunamadı.",
                StatusCode: 400,
                Provider: AiProviderNames.Offline,
                ResolvedModel: "none",
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0,
                ToolCalls: null,
                FallbackTriggered: false,
                FallbackReason: null);
        }

        var initialCandidate = candidates[0];
        var messages = request.Messages ?? Array.Empty<AiChatMessageDto>();

        string? lastErrorMessage = null;
        int lastStatusCode = 502;
        AiCascadeCandidate? lastFailedCandidate = null;

        foreach (var candidate in candidates)
        {
            bool isFallbackCandidate =
                !string.Equals(candidate.Provider, initialCandidate.Provider, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(candidate.Model, initialCandidate.Model, StringComparison.OrdinalIgnoreCase);

            for (int attempt = 1; attempt <= MaxRetriesPerModel; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var providerRequest = new AiProviderCompletionRequest(
                    Provider: candidate.Provider,
                    Model: candidate.Model,
                    ApiKey: candidate.ApiKey,
                    SystemPrompt: request.SystemPrompt,
                    Messages: messages,
                    Temperature: request.Temperature,
                    MaxTokens: request.MaxTokens,
                    JsonMode: request.JsonMode,
                    Tools: request.Tools);

                try
                {
                    var result = await _providerClient.CompleteAsync(providerRequest, cancellationToken);

                    if (result.Success)
                    {
                        var resolvedModel = string.IsNullOrWhiteSpace(result.ResolvedModel) ? candidate.Model : result.ResolvedModel;
                        var resolvedProvider = string.IsNullOrWhiteSpace(result.Provider) ? candidate.Provider : result.Provider;
                        var promptTokens = Math.Max(0, result.PromptTokens);
                        var completionTokens = Math.Max(0, result.CompletionTokens);
                        var totalTokens = result.TotalTokens > 0 ? result.TotalTokens : promptTokens + completionTokens;

                        string? fallbackReason = null;
                        if (isFallbackCandidate && lastFailedCandidate is not null)
                        {
                            fallbackReason = $"{lastFailedCandidate.Provider}/{lastFailedCandidate.Model} -> {resolvedProvider}/{resolvedModel} (HTTP {lastStatusCode})";
                        }

                        return new AiCascadeExecutionResult(
                            Success: true,
                            Content: result.Content,
                            ReasoningContent: result.ReasoningContent,
                            ErrorMessage: null,
                            StatusCode: result.StatusCode > 0 ? result.StatusCode : 200,
                            Provider: resolvedProvider,
                            ResolvedModel: resolvedModel,
                            PromptTokens: promptTokens,
                            CompletionTokens: completionTokens,
                            TotalTokens: totalTokens,
                            ToolCalls: result.ToolCalls,
                            FallbackTriggered: isFallbackCandidate,
                            FallbackReason: fallbackReason);
                    }

                    int statusCode = result.StatusCode > 0 ? result.StatusCode : 502;
                    string friendlyError = SanitizeApiErrorMessage(result.ErrorMessage ?? string.Empty, statusCode, candidate.Model);

                    // Non-retryable client/auth errors (400, 401, 403): stop immediately without cascading
                    if (IsNonRetryableAuthOrClientError(statusCode))
                    {
                        return new AiCascadeExecutionResult(
                            Success: false,
                            Content: null,
                            ReasoningContent: null,
                            ErrorMessage: friendlyError,
                            StatusCode: statusCode,
                            Provider: candidate.Provider,
                            ResolvedModel: candidate.Model,
                            PromptTokens: 0,
                            CompletionTokens: 0,
                            TotalTokens: 0,
                            ToolCalls: null,
                            FallbackTriggered: isFallbackCandidate,
                            FallbackReason: lastFailedCandidate is not null
                                ? $"{lastFailedCandidate.Provider}/{lastFailedCandidate.Model} -> {candidate.Provider}/{candidate.Model} (HTTP {lastStatusCode})"
                                : null);
                    }

                    lastErrorMessage = friendlyError;
                    lastStatusCode = statusCode;
                    lastFailedCandidate = candidate;

                    // 404 model not found: immediately advance to next model without retrying the same 404 model
                    if (statusCode == 404)
                    {
                        _logger?.LogWarning("AI model {Provider}/{Model} returned 404; advancing immediately to next cascade candidate.", candidate.Provider, candidate.Model);
                        break;
                    }

                    if (IsTransientStatusCode(statusCode) && attempt < MaxRetriesPerModel)
                    {
                        await _delayAsync(TimeSpan.FromMilliseconds(1200 * attempt), cancellationToken);
                        continue;
                    }

                    _logger?.LogWarning(
                        "AI candidate {Provider}/{Model} failed with HTTP {StatusCode} after {Attempt} attempt(s); cascading to next candidate.",
                        candidate.Provider,
                        candidate.Model,
                        statusCode,
                        attempt);
                    break;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransientException(ex, cancellationToken))
                {
                    lastStatusCode = ex is TimeoutException || ex is OperationCanceledException ? 504 : 502;
                    lastErrorMessage = SanitizeApiErrorMessage(ex.Message, lastStatusCode, candidate.Model);
                    lastFailedCandidate = candidate;

                    if (attempt < MaxRetriesPerModel)
                    {
                        await _delayAsync(TimeSpan.FromMilliseconds(1000 * attempt), cancellationToken);
                        continue;
                    }

                    _logger?.LogWarning(ex, "AI candidate {Provider}/{Model} timed out or failed transiently; cascading.", candidate.Provider, candidate.Model);
                    break;
                }
            }
        }

        return new AiCascadeExecutionResult(
            Success: false,
            Content: null,
            ReasoningContent: null,
            ErrorMessage: lastErrorMessage ?? "AI sağlayıcılarına ulaşılamadı.",
            StatusCode: lastStatusCode,
            Provider: lastFailedCandidate?.Provider ?? initialCandidate.Provider,
            ResolvedModel: lastFailedCandidate?.Model ?? initialCandidate.Model,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: 0,
            ToolCalls: null,
            FallbackTriggered: candidates.Count > 1 && lastFailedCandidate is not null &&
                (!string.Equals(lastFailedCandidate.Provider, initialCandidate.Provider, StringComparison.OrdinalIgnoreCase) ||
                 !string.Equals(lastFailedCandidate.Model, initialCandidate.Model, StringComparison.OrdinalIgnoreCase)),
            FallbackReason: null);
    }

    public async IAsyncEnumerable<AiGatewayStreamEvent> StreamWithCascadeAsync(
        AiGatewayChatRequest request,
        IReadOnlyList<AiCascadeCandidate> candidates,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (candidates == null || candidates.Count == 0)
        {
            yield return new AiGatewayStreamEvent(
                EventType: "error",
                ErrorMessage: "Çalıştırılabilir AI sağlayıcı adayı bulunamadı.",
                StatusCode: 400);
            yield break;
        }

        var initialCandidate = candidates[0];
        var messages = request.Messages ?? Array.Empty<AiChatMessageDto>();

        string? lastErrorMessage = null;
        int lastStatusCode = 502;
        AiCascadeCandidate? lastFailedCandidate = null;

        foreach (var candidate in candidates)
        {
            bool isFallbackCandidate =
                !string.Equals(candidate.Provider, initialCandidate.Provider, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(candidate.Model, initialCandidate.Model, StringComparison.OrdinalIgnoreCase);

            for (int attempt = 1; attempt <= MaxRetriesPerModel; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var providerRequest = new AiProviderCompletionRequest(
                    Provider: candidate.Provider,
                    Model: candidate.Model,
                    ApiKey: candidate.ApiKey,
                    SystemPrompt: request.SystemPrompt,
                    Messages: messages,
                    Temperature: request.Temperature,
                    MaxTokens: request.MaxTokens,
                    JsonMode: request.JsonMode,
                    Tools: request.Tools);

                bool hasEmittedContent = false;
                bool shouldRetrySameModel = false;
                bool shouldCascadeNextCandidate = false;
                bool emittedHeaders = false;
                var accumulatedChars = 0;
                int promptTokens = 0;
                int completionTokens = 0;
                int totalTokens = 0;

                IAsyncEnumerator<AiProviderStreamChunk>? enumerator = null;
                try
                {
                    enumerator = _providerClient.StreamAsync(providerRequest, cancellationToken).GetAsyncEnumerator(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransientException(ex, cancellationToken))
                {
                    lastStatusCode = ex is TimeoutException || ex is OperationCanceledException ? 504 : 502;
                    lastErrorMessage = SanitizeApiErrorMessage(ex.Message, lastStatusCode, candidate.Model);
                    lastFailedCandidate = candidate;
                    if (attempt < MaxRetriesPerModel)
                        shouldRetrySameModel = true;
                    else
                        shouldCascadeNextCandidate = true;
                }

                if (enumerator is not null)
                {
                    AiGatewayStreamEvent? midStreamErrorEvent = null;
                    try
                    {
                        while (true)
                        {
                            bool movedNext;
                            try
                            {
                                movedNext = await enumerator.MoveNextAsync();
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception ex) when (IsTransientException(ex, cancellationToken))
                            {
                                int errStatus = ex is TimeoutException || ex is OperationCanceledException ? 504 : 502;
                                string sanitized = SanitizeApiErrorMessage(ex.Message, errStatus, candidate.Model);

                                if (hasEmittedContent)
                                {
                                    // Never mix partial responses from two models once content deltas have started
                                    midStreamErrorEvent = new AiGatewayStreamEvent(
                                        EventType: "error",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model,
                                        ErrorMessage: sanitized,
                                        StatusCode: errStatus);
                                    break;
                                }

                                lastStatusCode = errStatus;
                                lastErrorMessage = sanitized;
                                lastFailedCandidate = candidate;

                                if (attempt < MaxRetriesPerModel)
                                    shouldRetrySameModel = true;
                                else
                                    shouldCascadeNextCandidate = true;
                                break;
                            }

                            if (!movedNext)
                                break;

                            var chunk = enumerator.Current;

                            if (!chunk.Success)
                            {
                                int statusCode = chunk.StatusCode > 0 ? chunk.StatusCode : 502;
                                string sanitized = SanitizeApiErrorMessage(chunk.ErrorMessage ?? string.Empty, statusCode, candidate.Model);

                                if (hasEmittedContent)
                                {
                                    yield return new AiGatewayStreamEvent(
                                        EventType: "error",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model,
                                        ErrorMessage: sanitized,
                                        StatusCode: statusCode);
                                    yield break;
                                }

                                if (IsNonRetryableAuthOrClientError(statusCode))
                                {
                                    yield return new AiGatewayStreamEvent(
                                        EventType: "error",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model,
                                        ErrorMessage: sanitized,
                                        StatusCode: statusCode);
                                    yield break;
                                }

                                lastStatusCode = statusCode;
                                lastErrorMessage = sanitized;
                                lastFailedCandidate = candidate;

                                if (statusCode == 404)
                                {
                                    shouldCascadeNextCandidate = true;
                                    break;
                                }

                                if (IsTransientStatusCode(statusCode) && attempt < MaxRetriesPerModel)
                                {
                                    shouldRetrySameModel = true;
                                    break;
                                }

                                shouldCascadeNextCandidate = true;
                                break;
                            }

                            if (chunk.PromptTokens > 0) promptTokens = chunk.PromptTokens;
                            if (chunk.CompletionTokens > 0) completionTokens = chunk.CompletionTokens;
                            if (chunk.TotalTokens > 0) totalTokens = chunk.TotalTokens;

                            bool chunkHasContent =
                                !string.IsNullOrEmpty(chunk.Delta) ||
                                !string.IsNullOrEmpty(chunk.ReasoningDelta) ||
                                (chunk.ToolCalls is { Count: > 0 });

                            if (chunkHasContent && !emittedHeaders)
                            {
                                emittedHeaders = true;
                                if (isFallbackCandidate && lastFailedCandidate is not null)
                                {
                                    yield return new AiGatewayStreamEvent(
                                        EventType: "fallback",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model,
                                        FromProvider: lastFailedCandidate.Provider,
                                        FromModel: lastFailedCandidate.Model,
                                        Reason: $"HTTP {lastStatusCode}");
                                }

                                yield return new AiGatewayStreamEvent(
                                    EventType: "meta",
                                    Provider: candidate.Provider,
                                    Model: candidate.Model);
                            }

                            if (!string.IsNullOrEmpty(chunk.Delta) || !string.IsNullOrEmpty(chunk.ReasoningDelta))
                            {
                                hasEmittedContent = true;
                                accumulatedChars += (chunk.Delta?.Length ?? 0) + (chunk.ReasoningDelta?.Length ?? 0);
                                yield return new AiGatewayStreamEvent(
                                    EventType: "delta",
                                    Delta: chunk.Delta,
                                    ReasoningDelta: chunk.ReasoningDelta,
                                    Provider: candidate.Provider,
                                    Model: candidate.Model);
                            }

                            if (chunk.ToolCalls is { Count: > 0 })
                            {
                                hasEmittedContent = true;
                                foreach (var tc in chunk.ToolCalls)
                                {
                                    yield return new AiGatewayStreamEvent(
                                        EventType: "tool_call",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model,
                                        ToolCall: tc);
                                }
                            }

                            if (chunk.IsCompleted)
                            {
                                if (!emittedHeaders)
                                {
                                    emittedHeaders = true;
                                    if (isFallbackCandidate && lastFailedCandidate is not null)
                                    {
                                        yield return new AiGatewayStreamEvent(
                                            EventType: "fallback",
                                            Provider: candidate.Provider,
                                            Model: candidate.Model,
                                            FromProvider: lastFailedCandidate.Provider,
                                            FromModel: lastFailedCandidate.Model,
                                            Reason: $"HTTP {lastStatusCode}");
                                    }

                                    yield return new AiGatewayStreamEvent(
                                        EventType: "meta",
                                        Provider: candidate.Provider,
                                        Model: candidate.Model);
                                }

                                if (completionTokens == 0 && accumulatedChars > 0)
                                {
                                    completionTokens = Math.Max(1, (int)Math.Ceiling(accumulatedChars / 3.5));
                                }
                                if (promptTokens == 0)
                                {
                                    promptTokens = EstimatePromptTokens(request.SystemPrompt, messages);
                                }
                                if (totalTokens == 0)
                                {
                                    totalTokens = promptTokens + completionTokens;
                                }

                                string? fbReason = isFallbackCandidate && lastFailedCandidate is not null
                                    ? $"{lastFailedCandidate.Provider}/{lastFailedCandidate.Model} -> {candidate.Provider}/{candidate.Model} (HTTP {lastStatusCode})"
                                    : null;

                                yield return new AiGatewayStreamEvent(
                                    EventType: "done",
                                    Provider: candidate.Provider,
                                    Model: candidate.Model,
                                    Telemetry: new AiGatewayTelemetry(
                                        PromptTemplateVersion: request.PromptTemplateVersion,
                                        LatencyMs: 0,
                                        RepairIterations: request.RepairIterations,
                                        CostUsd: 0m,
                                        CostTry: 0m,
                                        PromptTokens: promptTokens,
                                        CompletionTokens: completionTokens,
                                        TotalTokens: totalTokens,
                                        Provider: candidate.Provider,
                                        ResolvedModel: candidate.Model,
                                        FallbackTriggered: isFallbackCandidate,
                                        FallbackReason: fbReason,
                                        StatusCode: 200));
                                yield break;
                            }
                        }

                        // Stream ended naturally without explicit IsCompleted chunk
                        if (midStreamErrorEvent is null && hasEmittedContent)
                        {
                            if (completionTokens == 0 && accumulatedChars > 0)
                                completionTokens = Math.Max(1, (int)Math.Ceiling(accumulatedChars / 3.5));
                            if (promptTokens == 0)
                                promptTokens = EstimatePromptTokens(request.SystemPrompt, messages);
                            if (totalTokens == 0)
                                totalTokens = promptTokens + completionTokens;

                            string? fbReason = isFallbackCandidate && lastFailedCandidate is not null
                                ? $"{lastFailedCandidate.Provider}/{lastFailedCandidate.Model} -> {candidate.Provider}/{candidate.Model} (HTTP {lastStatusCode})"
                                : null;

                            yield return new AiGatewayStreamEvent(
                                EventType: "done",
                                Provider: candidate.Provider,
                                Model: candidate.Model,
                                Telemetry: new AiGatewayTelemetry(
                                    PromptTemplateVersion: request.PromptTemplateVersion,
                                    LatencyMs: 0,
                                    RepairIterations: request.RepairIterations,
                                    CostUsd: 0m,
                                    CostTry: 0m,
                                    PromptTokens: promptTokens,
                                    CompletionTokens: completionTokens,
                                    TotalTokens: totalTokens,
                                    Provider: candidate.Provider,
                                    ResolvedModel: candidate.Model,
                                    FallbackTriggered: isFallbackCandidate,
                                    FallbackReason: fbReason,
                                    StatusCode: 200));
                            yield break;
                        }
                    }
                    finally
                    {
                        await enumerator.DisposeAsync();
                    }

                    if (midStreamErrorEvent is not null)
                    {
                        yield return midStreamErrorEvent;
                        yield break;
                    }
                }

                if (shouldRetrySameModel)
                {
                    await _delayAsync(TimeSpan.FromMilliseconds(1200 * attempt), cancellationToken);
                    continue;
                }

                if (shouldCascadeNextCandidate)
                {
                    break;
                }

                // Unexpected empty stream with no chunks -> treat as transient 502 and cascade
                lastStatusCode = 502;
                lastErrorMessage = SanitizeApiErrorMessage("Boş stream yanıtı alındı.", 502, candidate.Model);
                lastFailedCandidate = candidate;
                break;
            }
        }

        yield return new AiGatewayStreamEvent(
            EventType: "error",
            Provider: lastFailedCandidate?.Provider ?? initialCandidate.Provider,
            Model: lastFailedCandidate?.Model ?? initialCandidate.Model,
            ErrorMessage: lastErrorMessage ?? "AI sağlayıcılarına ulaşılamadı.",
            StatusCode: lastStatusCode);
    }

    public static string SanitizeApiErrorMessage(string rawResponse, int statusCode, string model)
    {
        var safeModel = string.IsNullOrWhiteSpace(model) ? "unknown" : model.Trim();
        var redacted = RedactSecrets(rawResponse ?? string.Empty);

        if (string.IsNullOrWhiteSpace(redacted))
        {
            return statusCode switch
            {
                503 => $"AI sunucularında geçici yoğunluk (HTTP 503 - High Demand). Model: {safeModel}",
                429 => "API istek kotası / hız sınırı aşıldı (HTTP 429). Lütfen biraz bekleyin.",
                404 => $"'{safeModel}' modeli bulunamadı veya bu API anahtarı için yetkili değil (HTTP 404).",
                _ => $"HTTP {statusCode} hatası alındı ({safeModel})."
            };
        }

        try
        {
            using var doc = JsonDocument.Parse(redacted);
            if (doc.RootElement.TryGetProperty("error", out var errObj))
            {
                string msg = string.Empty;
                if (errObj.ValueKind == JsonValueKind.Object &&
                    errObj.TryGetProperty("message", out var msgElem) &&
                    msgElem.ValueKind == JsonValueKind.String)
                {
                    msg = RedactSecrets(msgElem.GetString() ?? string.Empty);
                }
                else if (errObj.ValueKind == JsonValueKind.String)
                {
                    msg = RedactSecrets(errObj.GetString() ?? string.Empty);
                }

                if (statusCode == 503 ||
                    msg.Contains("high demand", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
                {
                    return $"AI sunucularında geçici yoğunluk (HTTP 503 - High Demand). Model: {safeModel}";
                }

                if (statusCode == 429 ||
                    msg.Contains("quota", StringComparison.OrdinalIgnoreCase) ||
                    msg.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase))
                {
                    return "API istek kotası / hız sınırı aşıldı (HTTP 429). Lütfen biraz bekleyin.";
                }

                if (statusCode == 404)
                {
                    return $"'{safeModel}' modeli bulunamadı veya bu API anahtarı için yetkili değil (HTTP 404).";
                }

                if (!string.IsNullOrWhiteSpace(msg))
                {
                    return $"{msg} (HTTP {statusCode})";
                }
            }
        }
        catch
        {
            // Non-JSON response body
        }

        if (statusCode == 503 ||
            redacted.Contains("high demand", StringComparison.OrdinalIgnoreCase) ||
            redacted.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
        {
            return $"AI sunucularında geçici yoğunluk (HTTP 503 - High Demand). Model: {safeModel}";
        }

        if (statusCode == 429)
        {
            return "API istek kotası / hız sınırı aşıldı (HTTP 429). Lütfen biraz bekleyin.";
        }

        if (statusCode == 404)
        {
            return $"'{safeModel}' modeli bulunamadı veya bu API anahtarı için yetkili değil (HTTP 404).";
        }

        if (redacted.Length > 140)
        {
            return $"HTTP {statusCode} ({safeModel}): {redacted[..135]}...";
        }

        return $"HTTP {statusCode} ({safeModel}): {redacted}";
    }

    public static string RedactSecrets(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = QueryKeyRegex().Replace(input, "$1[REDACTED]");
        result = BearerTokenRegex().Replace(result, "$1[REDACTED]");
        result = KnownApiKeyRegex().Replace(result, "[REDACTED]");
        return result;
    }

    private static bool IsTransientStatusCode(int statusCode) =>
        statusCode is 429 or 503 or 500 or 502 or 504;

    private static bool IsNonRetryableAuthOrClientError(int statusCode) =>
        statusCode is 400 or 401 or 403;

    private static bool IsTransientException(Exception ex, CancellationToken callerToken)
    {
        if (ex is OperationCanceledException)
            return !callerToken.IsCancellationRequested;

        return ex is TimeoutException or HttpRequestException;
    }

    private static int EstimatePromptTokens(string? systemPrompt, IReadOnlyList<AiChatMessageDto> messages)
    {
        var chars = systemPrompt?.Length ?? 0;
        foreach (var m in messages)
        {
            chars += m.Content?.Length ?? 0;
        }
        return chars <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(chars / 3.5));
    }

    [GeneratedRegex(@"([?&](?:key|api_key)=)[^&\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex QueryKeyRegex();

    [GeneratedRegex(@"(Bearer\s+)[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\b(?:AIza[0-9A-Za-z\-_]{10,}|sk-(?:proj-|admin-|ant-)?[0-9A-Za-z\-_]{10,}|evren_llm_[0-9A-Za-z\-_]{6,}|xai-[0-9A-Za-z\-_]{10,})\b")]
    private static partial Regex KnownApiKeyRegex();
}
