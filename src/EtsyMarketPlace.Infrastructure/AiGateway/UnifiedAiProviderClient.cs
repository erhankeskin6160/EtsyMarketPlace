namespace EtsyMarketPlace.Infrastructure.AiGateway;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using Microsoft.Extensions.Logging;

public sealed class UnifiedAiProviderClient : IAiProviderClient
{
    private const string OpenAiChatUrl = "https://api.openai.com/v1/chat/completions";
    private const string OpenAiModelsUrl = "https://api.openai.com/v1/models";
    private const string DeepSeekChatUrl = "https://api.deepseek.com/chat/completions";
    private const string DeepSeekModelsUrl = "https://api.deepseek.com/models";
    private const string GrokChatUrl = "https://api.x.ai/v1/chat/completions";
    private const string GrokModelsUrl = "https://api.x.ai/v1/models";
    private const string EvrenChatUrl = "https://evren-llmapi.ssyz.org.tr/v1/chat/completions";
    private const string EvrenModelsUrl = "https://evren-llmapi.ssyz.org.tr/v1/models";
    private const string ClaudeMessagesUrl = "https://api.anthropic.com/v1/messages";
    private const string ClaudeModelsUrl = "https://api.anthropic.com/v1/models";
    private const string AnthropicVersion = "2023-06-01";

    private readonly HttpClient _httpClient;
    private readonly ILogger<UnifiedAiProviderClient>? _logger;

    public UnifiedAiProviderClient(HttpClient httpClient, ILogger<UnifiedAiProviderClient>? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
    }

    public Task<AiProviderCompletionResult> CompleteAsync(
        AiProviderCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var provider = AiProviderNames.NormalizeProviderName(request.Provider);
        var resolvedModel = AiModelNormalizer.NormalizeForProvider(provider, request.Model);

        if (string.Equals(provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new AiProviderCompletionResult(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: "Offline modu HTTP sağlayıcı istemcisi üzerinden çalıştırılamaz.",
                StatusCode: 400,
                Provider: AiProviderNames.Offline,
                ResolvedModel: "local-heuristic",
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0));
        }

        var apiKey = request.ApiKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Task.FromResult(new AiProviderCompletionResult(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: $"{provider} için geçerli bir API anahtarı tanımlı değil.",
                StatusCode: 400,
                Provider: provider,
                ResolvedModel: resolvedModel,
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0));
        }

        return provider switch
        {
            AiProviderNames.Gemini => CompleteGeminiAsync(request, resolvedModel, apiKey, cancellationToken),
            AiProviderNames.Claude => CompleteClaudeAsync(request, resolvedModel, apiKey, cancellationToken),
            AiProviderNames.OpenAI or AiProviderNames.DeepSeek or AiProviderNames.Grok or AiProviderNames.Evren =>
                CompleteOpenAiCompatibleAsync(provider, request, resolvedModel, apiKey, cancellationToken),
            _ => Task.FromResult(new AiProviderCompletionResult(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: $"Desteklenmeyen AI sağlayıcısı: {provider}",
                StatusCode: 400,
                Provider: provider,
                ResolvedModel: resolvedModel,
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0))
        };
    }

    public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
        AiProviderCompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var provider = AiProviderNames.NormalizeProviderName(request.Provider);
        var resolvedModel = AiModelNormalizer.NormalizeForProvider(provider, request.Model);

        if (string.Equals(provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            yield return new AiProviderStreamChunk(
                Success: false,
                ErrorMessage: "Offline modu HTTP stream üzerinden çalıştırılamaz.",
                StatusCode: 400);
            yield break;
        }

        var apiKey = request.ApiKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            yield return new AiProviderStreamChunk(
                Success: false,
                ErrorMessage: $"{provider} için geçerli bir API anahtarı tanımlı değil.",
                StatusCode: 400);
            yield break;
        }

        IAsyncEnumerable<AiProviderStreamChunk>? innerStream = provider switch
        {
            AiProviderNames.Gemini => StreamGeminiAsync(request, resolvedModel, apiKey, cancellationToken),
            AiProviderNames.Claude => StreamClaudeAsync(request, resolvedModel, apiKey, cancellationToken),
            AiProviderNames.OpenAI or AiProviderNames.DeepSeek or AiProviderNames.Grok or AiProviderNames.Evren =>
                StreamOpenAiCompatibleAsync(provider, request, resolvedModel, apiKey, cancellationToken),
            _ => null
        };

        if (innerStream is null)
        {
            yield return new AiProviderStreamChunk(
                Success: false,
                ErrorMessage: $"Desteklenmeyen AI sağlayıcısı: {provider}",
                StatusCode: 400);
            yield break;
        }

        await foreach (var chunk in innerStream.WithCancellation(cancellationToken))
        {
            yield return chunk;
        }
    }

    public async Task<AiProviderTestResponse> TestConnectionAsync(
        string provider,
        string apiKey,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedProvider = AiProviderNames.NormalizeProviderName(provider);
        var resolvedModel = AiModelNormalizer.NormalizeForProvider(normalizedProvider, model);

        if (string.Equals(normalizedProvider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            return new AiProviderTestResponse(
                Success: true,
                LatencyMs: 0,
                Message: "Çevrimdışı Kural Motoru hazır ve yerel çalışıyor.",
                Provider: AiProviderNames.Offline,
                ResolvedModel: "local-heuristic",
                AvailableModels: ["local-heuristic"]);
        }

        var trimmedKey = apiKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedKey) || trimmedKey.Length < 8)
        {
            return new AiProviderTestResponse(
                Success: false,
                LatencyMs: 0,
                Message: $"{normalizedProvider} için geçerli bir API anahtarı girilmedi.",
                Provider: normalizedProvider,
                ResolvedModel: resolvedModel,
                AvailableModels: Array.Empty<string>());
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var req = BuildTestRequest(normalizedProvider, resolvedModel, trimmedKey);
            if (req is null)
            {
                sw.Stop();
                return new AiProviderTestResponse(
                    Success: false,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: $"Desteklenmeyen AI sağlayıcısı: {normalizedProvider}",
                    Provider: normalizedProvider,
                    ResolvedModel: resolvedModel,
                    AvailableModels: Array.Empty<string>());
            }

            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            sw.Stop();

            if (!resp.IsSuccessStatusCode)
            {
                var statusCode = (int)resp.StatusCode;
                var friendly = AiResilienceInvoker.SanitizeApiErrorMessage(body, statusCode, resolvedModel);
                return new AiProviderTestResponse(
                    Success: false,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: $"{normalizedProvider} bağlantı hatası: {friendly}",
                    Provider: normalizedProvider,
                    ResolvedModel: resolvedModel,
                    AvailableModels: Array.Empty<string>());
            }

            var availableModels = ExtractTestModels(normalizedProvider, resolvedModel, body);
            var modelStatusNote = availableModels.Count > 0 &&
                                  !availableModels.Any(m => string.Equals(m, resolvedModel, StringComparison.OrdinalIgnoreCase))
                ? $" ({availableModels.Count} model bulundu; seçili model: {resolvedModel})"
                : $" ({resolvedModel} doğrulandı)";

            return new AiProviderTestResponse(
                Success: true,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"Başarılı! {normalizedProvider} bağlantısı {sw.ElapsedMilliseconds}ms içinde doğrulandı.{modelStatusNote}",
                Provider: normalizedProvider,
                ResolvedModel: resolvedModel,
                AvailableModels: availableModels);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new AiProviderTestResponse(
                Success: false,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"{normalizedProvider} bağlantı testi zaman aşımına uğradı.",
                Provider: normalizedProvider,
                ResolvedModel: resolvedModel,
                AvailableModels: Array.Empty<string>());
        }
        catch (Exception ex)
        {
            sw.Stop();
            var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
            _logger?.LogWarning("AI provider test connection failed for {Provider}: {Message}", normalizedProvider, safeErr);
            return new AiProviderTestResponse(
                Success: false,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"{normalizedProvider} sunucusuna erişilemedi: {safeErr}",
                Provider: normalizedProvider,
                ResolvedModel: resolvedModel,
                AvailableModels: Array.Empty<string>());
        }
    }

    // =========================================================================
    // OpenAI / DeepSeek / Grok / Evren (OpenAI-Compatible)
    // =========================================================================

    private async Task<AiProviderCompletionResult> CompleteOpenAiCompatibleAsync(
        string provider,
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var payload = BuildOpenAiPayload(provider, request, resolvedModel, stream: false);
        try
        {
            using var req = CreateOpenAiHttpRequest(provider, apiKey, payload);
            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var statusCode = (int)resp.StatusCode;
                return FailedCompletion(
                    provider,
                    resolvedModel,
                    statusCode,
                    AiResilienceInvoker.SanitizeApiErrorMessage(body, statusCode, resolvedModel));
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            string? content = null;
            string? reasoning = null;
            List<AiToolCallDto>? toolCalls = null;

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object)
                {
                    if (msg.TryGetProperty("content", out var contentEl))
                    {
                        content = ReadOpenAiTextContent(contentEl);
                    }

                    if (msg.TryGetProperty("reasoning_content", out var reasoningEl) &&
                        reasoningEl.ValueKind == JsonValueKind.String)
                    {
                        reasoning = reasoningEl.GetString();
                    }

                    if (msg.TryGetProperty("tool_calls", out var tcArr) &&
                        tcArr.ValueKind == JsonValueKind.Array &&
                        tcArr.GetArrayLength() > 0)
                    {
                        toolCalls = ParseOpenAiCompletedToolCalls(tcArr);
                    }
                }
            }

            if (request.JsonMode && !string.IsNullOrWhiteSpace(content))
            {
                content = StripMarkdownJsonFences(content);
            }

            var (promptTokens, completionTokens, totalTokens) = ExtractOpenAiUsage(
                root,
                request.SystemPrompt,
                request.Messages,
                content,
                reasoning);

            if (string.IsNullOrWhiteSpace(content) && (toolCalls is null || toolCalls.Count == 0))
            {
                if (!string.IsNullOrWhiteSpace(reasoning))
                {
                    content = reasoning;
                    reasoning = null;
                }
                else
                {
                    return FailedCompletion(
                        provider,
                        resolvedModel,
                        502,
                        $"{provider} ({resolvedModel}) geçerli bir yanıt içeriği döndürmedi.");
                }
            }

            return new AiProviderCompletionResult(
                Success: true,
                Content: content ?? string.Empty,
                ReasoningContent: reasoning,
                ErrorMessage: null,
                StatusCode: (int)resp.StatusCode,
                Provider: provider,
                ResolvedModel: resolvedModel,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens,
                ToolCalls: toolCalls);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return FailedCompletion(provider, resolvedModel, 504, $"{provider} API isteği zaman aşımına uğradı.");
        }
        catch (Exception ex)
        {
            var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
            _logger?.LogWarning("OpenAI-compatible completion error for {Provider}/{Model}: {Error}", provider, resolvedModel, safeErr);
            return FailedCompletion(provider, resolvedModel, 502, $"{provider} bağlantı hatası: {safeErr}");
        }
    }

    private async IAsyncEnumerable<AiProviderStreamChunk> StreamOpenAiCompatibleAsync(
        string provider,
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var payload = BuildOpenAiPayload(provider, request, resolvedModel, stream: true);
        using var req = CreateOpenAiHttpRequest(provider, apiKey, payload);

        var (resp, failureChunk) = await SendStreamRequestAsync(req, provider, resolvedModel, cancellationToken);
        if (failureChunk is not null)
        {
            yield return failureChunk;
            yield break;
        }

        using (resp)
        await using (var stream = await resp!.Content.ReadAsStreamAsync(cancellationToken))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            var toolBuffers = new Dictionary<int, ToolCallAccumulator>();
            int promptTokens = 0;
            int completionTokens = 0;
            int totalTokens = 0;
            int emittedChars = 0;
            bool streamFailed = false;

            while (!cancellationToken.IsCancellationRequested)
            {
                string? line = null;
                AiProviderStreamChunk? readErrorChunk = null;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
                    readErrorChunk = new AiProviderStreamChunk(
                        Success: false,
                        ErrorMessage: $"{provider} stream okuma hatası: {safeErr}",
                        StatusCode: ex is OperationCanceledException or TimeoutException ? 504 : 502);
                }

                if (readErrorChunk is not null)
                {
                    yield return readErrorChunk;
                    streamFailed = true;
                    break;
                }

                if (line is null)
                    break;

                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var data = line[5..].Trim();
                if (string.IsNullOrEmpty(data))
                    continue;

                if (string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
                    break;

                JsonDocument? doc = null;
                try
                {
                    doc = JsonDocument.Parse(data);
                }
                catch
                {
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;

                    if (root.TryGetProperty("error", out var errEl))
                    {
                        var errText = AiResilienceInvoker.SanitizeApiErrorMessage(data, 502, resolvedModel);
                        yield return new AiProviderStreamChunk(
                            Success: false,
                            ErrorMessage: errText,
                            StatusCode: 502);
                        streamFailed = true;
                        break;
                    }

                    if (root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
                    {
                        if (usageEl.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var pv))
                            promptTokens = pv;
                        if (usageEl.TryGetProperty("completion_tokens", out var ct) && ct.TryGetInt32(out var cv))
                            completionTokens = cv;
                        if (usageEl.TryGetProperty("total_tokens", out var tt) && tt.TryGetInt32(out var tv))
                            totalTokens = tv;
                    }

                    if (root.TryGetProperty("choices", out var choices) &&
                        choices.ValueKind == JsonValueKind.Array &&
                        choices.GetArrayLength() > 0)
                    {
                        var choice = choices[0];
                        if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                        {
                            string? textDelta = null;
                            string? reasoningDelta = null;

                            if (delta.TryGetProperty("content", out var contentEl) &&
                                contentEl.ValueKind == JsonValueKind.String)
                            {
                                textDelta = contentEl.GetString();
                            }

                            if (delta.TryGetProperty("reasoning_content", out var reasonEl) &&
                                reasonEl.ValueKind == JsonValueKind.String)
                            {
                                reasoningDelta = reasonEl.GetString();
                            }

                            if (!string.IsNullOrEmpty(textDelta) || !string.IsNullOrEmpty(reasoningDelta))
                            {
                                emittedChars += (textDelta?.Length ?? 0) + (reasoningDelta?.Length ?? 0);
                                yield return new AiProviderStreamChunk(
                                    Success: true,
                                    Delta: textDelta,
                                    ReasoningDelta: reasoningDelta);
                            }

                            if (delta.TryGetProperty("tool_calls", out var tcArray) &&
                                tcArray.ValueKind == JsonValueKind.Array)
                            {
                                AccumulateOpenAiToolCallDeltas(tcArray, toolBuffers);
                            }
                        }
                    }
                }
            }

            if (streamFailed)
                yield break;

            var completedToolCalls = MaterializeBufferedToolCalls(toolBuffers);

            if (completionTokens == 0 && (emittedChars > 0 || completedToolCalls is { Count: > 0 }))
            {
                completionTokens = emittedChars > 0
                    ? Math.Max(1, (int)Math.Ceiling(emittedChars / 3.5))
                    : Math.Max(1, completedToolCalls!.Count * 16);
            }

            if (promptTokens == 0 && (completionTokens > 0 || emittedChars > 0 || completedToolCalls is { Count: > 0 }))
            {
                promptTokens = EstimatePromptTokens(request.SystemPrompt, request.Messages);
            }

            if (totalTokens == 0)
            {
                totalTokens = promptTokens + completionTokens;
            }

            yield return new AiProviderStreamChunk(
                Success: true,
                ToolCalls: completedToolCalls,
                IsCompleted: true,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens);
        }
    }

    private static Dictionary<string, object> BuildOpenAiPayload(
        string provider,
        AiProviderCompletionRequest request,
        string resolvedModel,
        bool stream)
    {
        bool supportsVisionImageUrl =
            string.Equals(provider, AiProviderNames.OpenAI, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(provider, AiProviderNames.Grok, StringComparison.OrdinalIgnoreCase);

        bool isDeepSeekReasoner =
            string.Equals(provider, AiProviderNames.DeepSeek, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(resolvedModel, "deepseek-reasoner", StringComparison.OrdinalIgnoreCase);

        bool isOpenAiReasoningModel =
            string.Equals(provider, AiProviderNames.OpenAI, StringComparison.OrdinalIgnoreCase) &&
            (resolvedModel.StartsWith("o1", StringComparison.OrdinalIgnoreCase) ||
             resolvedModel.StartsWith("o3", StringComparison.OrdinalIgnoreCase));

        var messages = new List<Dictionary<string, object>>();

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new Dictionary<string, object>
            {
                ["role"] = "system",
                ["content"] = request.SystemPrompt.Trim()
            });
        }

        foreach (var msg in request.Messages)
        {
            var role = NormalizeOpenAiRole(msg.Role);
            var textWithExtracted = AppendAttachmentText(msg.Content, msg.Attachments, includeDataUrlHint: !supportsVisionImageUrl);

            if (supportsVisionImageUrl && role == "user" && msg.Attachments is { Count: > 0 })
            {
                var imageUrls = msg.Attachments
                    .Where(a => !string.IsNullOrWhiteSpace(a.DataUrl) &&
                                (string.Equals(a.Type, "image", StringComparison.OrdinalIgnoreCase) ||
                                 (a.MimeType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ?? false) ||
                                 a.DataUrl!.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)))
                    .Select(a => a.DataUrl!)
                    .ToList();

                if (imageUrls.Count > 0)
                {
                    var parts = new List<object>
                    {
                        new { type = "text", text = textWithExtracted }
                    };

                    foreach (var imgUrl in imageUrls)
                    {
                        parts.Add(new
                        {
                            type = "image_url",
                            image_url = new { url = imgUrl, detail = "auto" }
                        });
                    }

                    messages.Add(new Dictionary<string, object>
                    {
                        ["role"] = role,
                        ["content"] = parts
                    });
                    continue;
                }
            }

            messages.Add(new Dictionary<string, object>
            {
                ["role"] = role,
                ["content"] = textWithExtracted
            });
        }

        var payload = new Dictionary<string, object>
        {
            ["model"] = resolvedModel,
            ["messages"] = messages
        };

        if (request.Temperature.HasValue && !isDeepSeekReasoner && !isOpenAiReasoningModel)
        {
            payload["temperature"] = Math.Clamp(request.Temperature.Value, 0.0, 2.0);
        }

        if (request.MaxTokens.HasValue && request.MaxTokens.Value > 0)
        {
            var clamped = Math.Clamp(request.MaxTokens.Value, 64, 16384);
            payload[isOpenAiReasoningModel ? "max_completion_tokens" : "max_tokens"] = clamped;
        }

        if (request.JsonMode && !isDeepSeekReasoner)
        {
            payload["response_format"] = new { type = "json_object" };
        }

        if (request.Tools is { Count: > 0 } && !isDeepSeekReasoner)
        {
            payload["tools"] = request.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = NormalizeToolParameters(t.Parameters)
                }
            }).ToList();
            payload["tool_choice"] = "auto";
        }

        if (stream)
        {
            payload["stream"] = true;
            payload["stream_options"] = new { include_usage = true };
        }

        return payload;
    }

    private static HttpRequestMessage CreateOpenAiHttpRequest(
        string provider,
        string apiKey,
        Dictionary<string, object> payload)
    {
        var url = provider switch
        {
            AiProviderNames.OpenAI => OpenAiChatUrl,
            AiProviderNames.DeepSeek => DeepSeekChatUrl,
            AiProviderNames.Grok => GrokChatUrl,
            AiProviderNames.Evren => EvrenChatUrl,
            _ => throw new ArgumentOutOfRangeException(nameof(provider), $"Desteklenmeyen OpenAI-uyumlu sağlayıcı: {provider}")
        };

        var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        if (string.Equals(provider, AiProviderNames.Evren, StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
        }

        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return req;
    }

    private static void AccumulateOpenAiToolCallDeltas(
        JsonElement toolCallsArray,
        Dictionary<int, ToolCallAccumulator> buffers)
    {
        foreach (var tc in toolCallsArray.EnumerateArray())
        {
            int index = tc.TryGetProperty("index", out var idxEl) && idxEl.TryGetInt32(out var idx)
                ? idx
                : 0;

            if (!buffers.TryGetValue(index, out var acc))
            {
                acc = new ToolCallAccumulator();
                buffers[index] = acc;
            }

            if (tc.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                var id = idEl.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                    acc.Id = id;
            }

            if (tc.TryGetProperty("function", out var fnEl) && fnEl.ValueKind == JsonValueKind.Object)
            {
                if (fnEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                {
                    var name = nameEl.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                        acc.Name += name;
                }

                if (fnEl.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.String)
                {
                    var fragment = argsEl.GetString();
                    if (!string.IsNullOrEmpty(fragment))
                        acc.ArgumentsJson.Append(fragment);
                }
            }
        }
    }

    private static List<AiToolCallDto>? ParseOpenAiCompletedToolCalls(JsonElement toolCallsArray)
    {
        var result = new List<AiToolCallDto>();
        int idx = 0;
        foreach (var tc in toolCallsArray.EnumerateArray())
        {
            idx++;
            string id = tc.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? (idEl.GetString() ?? $"call_{idx}")
                : $"call_{idx}";

            if (!tc.TryGetProperty("function", out var fnEl) || fnEl.ValueKind != JsonValueKind.Object)
                continue;

            string name = fnEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? (nameEl.GetString() ?? string.Empty)
                : string.Empty;

            if (string.IsNullOrWhiteSpace(name))
                continue;

            string rawArgs = fnEl.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.String
                ? (argsEl.GetString() ?? "{}")
                : "{}";

            result.Add(new AiToolCallDto(id, name, ParseJsonElementOrEmptyObject(rawArgs)));
        }

        return result.Count > 0 ? result : null;
    }

    // =========================================================================
    // Anthropic Claude (/v1/messages)
    // =========================================================================

    private async Task<AiProviderCompletionResult> CompleteClaudeAsync(
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var payload = BuildClaudePayload(request, resolvedModel, stream: false);
        try
        {
            using var req = CreateClaudeHttpRequest(apiKey, payload);
            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var statusCode = (int)resp.StatusCode;
                return FailedCompletion(
                    AiProviderNames.Claude,
                    resolvedModel,
                    statusCode,
                    AiResilienceInvoker.SanitizeApiErrorMessage(body, statusCode, resolvedModel));
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var textParts = new List<string>();
            var thinkingParts = new List<string>();
            var toolCalls = new List<AiToolCallDto>();

            if (root.TryGetProperty("content", out var contentArr) && contentArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.ValueKind != JsonValueKind.Object)
                        continue;

                    var blockType = block.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                        ? typeEl.GetString()
                        : null;

                    if (string.Equals(blockType, "text", StringComparison.OrdinalIgnoreCase) &&
                        block.TryGetProperty("text", out var txtEl) &&
                        txtEl.ValueKind == JsonValueKind.String)
                    {
                        var t = txtEl.GetString();
                        if (!string.IsNullOrEmpty(t))
                            textParts.Add(t);
                    }
                    else if (string.Equals(blockType, "thinking", StringComparison.OrdinalIgnoreCase) &&
                             block.TryGetProperty("thinking", out var thinkEl) &&
                             thinkEl.ValueKind == JsonValueKind.String)
                    {
                        var th = thinkEl.GetString();
                        if (!string.IsNullOrEmpty(th))
                            thinkingParts.Add(th);
                    }
                    else if (string.Equals(blockType, "tool_use", StringComparison.OrdinalIgnoreCase))
                    {
                        var id = block.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                            ? (idEl.GetString() ?? $"tool_{toolCalls.Count + 1}")
                            : $"tool_{toolCalls.Count + 1}";
                        var name = block.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                            ? (nameEl.GetString() ?? string.Empty)
                            : string.Empty;

                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            var inputEl = block.TryGetProperty("input", out var inp) && inp.ValueKind != JsonValueKind.Undefined
                                ? inp.Clone()
                                : EmptyObjectJsonElement();
                            toolCalls.Add(new AiToolCallDto(id, name, inputEl));
                        }
                    }
                }
            }

            var content = string.Join(Environment.NewLine, textParts).Trim();
            var reasoning = thinkingParts.Count > 0 ? string.Join(Environment.NewLine, thinkingParts).Trim() : null;

            if (request.JsonMode && !string.IsNullOrWhiteSpace(content))
            {
                content = StripMarkdownJsonFences(content);
            }

            int promptTokens = 0;
            int completionTokens = 0;
            if (root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
            {
                if (usageEl.TryGetProperty("input_tokens", out var inEl) && inEl.TryGetInt32(out var inVal))
                    promptTokens = inVal;
                if (usageEl.TryGetProperty("output_tokens", out var outEl) && outEl.TryGetInt32(out var outVal))
                    completionTokens = outVal;
            }

            if (promptTokens == 0 && (!string.IsNullOrWhiteSpace(content) || toolCalls.Count > 0))
                promptTokens = EstimatePromptTokens(request.SystemPrompt, request.Messages);
            if (completionTokens == 0 && !string.IsNullOrWhiteSpace(content))
                completionTokens = Math.Max(1, (int)Math.Ceiling(content.Length / 3.5));

            int totalTokens = promptTokens + completionTokens;

            if (string.IsNullOrWhiteSpace(content) && toolCalls.Count == 0)
            {
                return FailedCompletion(
                    AiProviderNames.Claude,
                    resolvedModel,
                    502,
                    $"Claude ({resolvedModel}) geçerli bir yanıt içeriği döndürmedi.");
            }

            return new AiProviderCompletionResult(
                Success: true,
                Content: content,
                ReasoningContent: reasoning,
                ErrorMessage: null,
                StatusCode: (int)resp.StatusCode,
                Provider: AiProviderNames.Claude,
                ResolvedModel: resolvedModel,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens,
                ToolCalls: toolCalls.Count > 0 ? toolCalls : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return FailedCompletion(AiProviderNames.Claude, resolvedModel, 504, "Claude API isteği zaman aşımına uğradı.");
        }
        catch (Exception ex)
        {
            var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
            _logger?.LogWarning("Claude completion error for {Model}: {Error}", resolvedModel, safeErr);
            return FailedCompletion(AiProviderNames.Claude, resolvedModel, 502, $"Claude bağlantı hatası: {safeErr}");
        }
    }

    private async IAsyncEnumerable<AiProviderStreamChunk> StreamClaudeAsync(
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var payload = BuildClaudePayload(request, resolvedModel, stream: true);
        using var req = CreateClaudeHttpRequest(apiKey, payload);

        var (resp, failureChunk) = await SendStreamRequestAsync(req, AiProviderNames.Claude, resolvedModel, cancellationToken);
        if (failureChunk is not null)
        {
            yield return failureChunk;
            yield break;
        }

        using (resp)
        await using (var stream = await resp!.Content.ReadAsStreamAsync(cancellationToken))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            var toolBuffers = new Dictionary<int, ToolCallAccumulator>();
            int inputTokens = 0;
            int outputTokens = 0;
            int emittedChars = 0;
            string currentEvent = string.Empty;
            bool streamFailed = false;

            while (!cancellationToken.IsCancellationRequested)
            {
                string? line = null;
                AiProviderStreamChunk? readErrorChunk = null;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
                    readErrorChunk = new AiProviderStreamChunk(
                        Success: false,
                        ErrorMessage: $"Claude stream okuma hatası: {safeErr}",
                        StatusCode: ex is OperationCanceledException or TimeoutException ? 504 : 502);
                }

                if (readErrorChunk is not null)
                {
                    yield return readErrorChunk;
                    streamFailed = true;
                    break;
                }

                if (line is null)
                    break;

                if (string.IsNullOrWhiteSpace(line))
                {
                    currentEvent = string.Empty;
                    continue;
                }

                if (line.StartsWith("event:", StringComparison.OrdinalIgnoreCase))
                {
                    currentEvent = line[6..].Trim();
                    continue;
                }

                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var data = line[5..].Trim();
                if (string.IsNullOrEmpty(data))
                    continue;

                JsonDocument? doc = null;
                try
                {
                    doc = JsonDocument.Parse(data);
                }
                catch
                {
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;
                    var eventType = root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                        ? (typeEl.GetString() ?? currentEvent)
                        : currentEvent;

                    if (string.Equals(eventType, "error", StringComparison.OrdinalIgnoreCase))
                    {
                        var friendly = AiResilienceInvoker.SanitizeApiErrorMessage(data, 502, resolvedModel);
                        yield return new AiProviderStreamChunk(
                            Success: false,
                            ErrorMessage: friendly,
                            StatusCode: 502);
                        streamFailed = true;
                        break;
                    }

                    if (string.Equals(eventType, "message_start", StringComparison.OrdinalIgnoreCase))
                    {
                        if (root.TryGetProperty("message", out var msgEl) &&
                            msgEl.ValueKind == JsonValueKind.Object &&
                            msgEl.TryGetProperty("usage", out var usageEl) &&
                            usageEl.ValueKind == JsonValueKind.Object &&
                            usageEl.TryGetProperty("input_tokens", out var inTok) &&
                            inTok.TryGetInt32(out var inVal))
                        {
                            inputTokens = inVal;
                        }
                        continue;
                    }

                    if (string.Equals(eventType, "content_block_start", StringComparison.OrdinalIgnoreCase))
                    {
                        int index = root.TryGetProperty("index", out var idxEl) && idxEl.TryGetInt32(out var idxVal) ? idxVal : 0;
                        if (root.TryGetProperty("content_block", out var cb) &&
                            cb.ValueKind == JsonValueKind.Object &&
                            cb.TryGetProperty("type", out var cbTypeEl) &&
                            string.Equals(cbTypeEl.GetString(), "tool_use", StringComparison.OrdinalIgnoreCase))
                        {
                            var acc = new ToolCallAccumulator
                            {
                                Id = cb.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                                    ? (idEl.GetString() ?? $"tool_{index}")
                                    : $"tool_{index}",
                                Name = cb.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                                    ? (nameEl.GetString() ?? string.Empty)
                                    : string.Empty
                            };

                            if (cb.TryGetProperty("input", out var inputEl) &&
                                inputEl.ValueKind == JsonValueKind.Object &&
                                inputEl.EnumerateObject().Any())
                            {
                                acc.ArgumentsJson.Append(inputEl.GetRawText());
                            }

                            toolBuffers[index] = acc;
                        }
                        continue;
                    }

                    if (string.Equals(eventType, "content_block_delta", StringComparison.OrdinalIgnoreCase))
                    {
                        int index = root.TryGetProperty("index", out var idxEl) && idxEl.TryGetInt32(out var idxVal) ? idxVal : 0;
                        if (root.TryGetProperty("delta", out var deltaEl) && deltaEl.ValueKind == JsonValueKind.Object)
                        {
                            var deltaType = deltaEl.TryGetProperty("type", out var dtEl) && dtEl.ValueKind == JsonValueKind.String
                                ? dtEl.GetString()
                                : null;

                            if (string.Equals(deltaType, "text_delta", StringComparison.OrdinalIgnoreCase) &&
                                deltaEl.TryGetProperty("text", out var textEl) &&
                                textEl.ValueKind == JsonValueKind.String)
                            {
                                var textDelta = textEl.GetString();
                                if (!string.IsNullOrEmpty(textDelta))
                                {
                                    emittedChars += textDelta.Length;
                                    yield return new AiProviderStreamChunk(Success: true, Delta: textDelta);
                                }
                            }
                            else if (string.Equals(deltaType, "thinking_delta", StringComparison.OrdinalIgnoreCase) &&
                                     deltaEl.TryGetProperty("thinking", out var thinkEl) &&
                                     thinkEl.ValueKind == JsonValueKind.String)
                            {
                                var thinkDelta = thinkEl.GetString();
                                if (!string.IsNullOrEmpty(thinkDelta))
                                {
                                    emittedChars += thinkDelta.Length;
                                    yield return new AiProviderStreamChunk(Success: true, ReasoningDelta: thinkDelta);
                                }
                            }
                            else if (string.Equals(deltaType, "input_json_delta", StringComparison.OrdinalIgnoreCase) &&
                                     deltaEl.TryGetProperty("partial_json", out var partialEl) &&
                                     partialEl.ValueKind == JsonValueKind.String)
                            {
                                var partial = partialEl.GetString();
                                if (!string.IsNullOrEmpty(partial))
                                {
                                    if (!toolBuffers.TryGetValue(index, out var acc))
                                    {
                                        acc = new ToolCallAccumulator { Id = $"tool_{index}" };
                                        toolBuffers[index] = acc;
                                    }
                                    acc.ArgumentsJson.Append(partial);
                                }
                            }
                        }
                        continue;
                    }

                    if (string.Equals(eventType, "message_delta", StringComparison.OrdinalIgnoreCase))
                    {
                        if (root.TryGetProperty("usage", out var usageEl) &&
                            usageEl.ValueKind == JsonValueKind.Object &&
                            usageEl.TryGetProperty("output_tokens", out var outTok) &&
                            outTok.TryGetInt32(out var outVal))
                        {
                            outputTokens = outVal;
                        }
                        continue;
                    }

                    if (string.Equals(eventType, "message_stop", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
            }

            if (streamFailed)
                yield break;

            var completedToolCalls = MaterializeBufferedToolCalls(toolBuffers);

            if (outputTokens == 0 && (emittedChars > 0 || completedToolCalls is { Count: > 0 }))
            {
                outputTokens = emittedChars > 0
                    ? Math.Max(1, (int)Math.Ceiling(emittedChars / 3.5))
                    : Math.Max(1, completedToolCalls!.Count * 16);
            }

            if (inputTokens == 0 && (outputTokens > 0 || emittedChars > 0 || completedToolCalls is { Count: > 0 }))
            {
                inputTokens = EstimatePromptTokens(request.SystemPrompt, request.Messages);
            }

            yield return new AiProviderStreamChunk(
                Success: true,
                ToolCalls: completedToolCalls,
                IsCompleted: true,
                PromptTokens: inputTokens,
                CompletionTokens: outputTokens,
                TotalTokens: inputTokens + outputTokens);
        }
    }

    private static Dictionary<string, object> BuildClaudePayload(
        AiProviderCompletionRequest request,
        string resolvedModel,
        bool stream)
    {
        var systemParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            systemParts.Add(request.SystemPrompt.Trim());
        }

        var messages = new List<Dictionary<string, object>>();

        foreach (var msg in request.Messages)
        {
            if (string.Equals(msg.Role, "system", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(msg.Content))
                    systemParts.Add(msg.Content.Trim());
                continue;
            }

            var role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";

            var textWithExtracted = AppendAttachmentText(msg.Content, msg.Attachments, includeDataUrlHint: false);

            if (role == "user" && msg.Attachments is { Count: > 0 })
            {
                var contentParts = new List<object>();
                var extraHints = new List<string>();

                foreach (var att in msg.Attachments)
                {
                    if (string.IsNullOrWhiteSpace(att.DataUrl))
                        continue;

                    if (TryParseBase64DataUrl(att.DataUrl, att.MimeType, out var mimeType, out var base64Data))
                    {
                        bool isPdf = string.Equals(att.Type, "pdf", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(mimeType, "application/pdf", StringComparison.OrdinalIgnoreCase);
                        bool isImage = string.Equals(att.Type, "image", StringComparison.OrdinalIgnoreCase) ||
                                       mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

                        if (isPdf)
                        {
                            contentParts.Add(new
                            {
                                type = "document",
                                source = new
                                {
                                    type = "base64",
                                    media_type = "application/pdf",
                                    data = base64Data
                                }
                            });
                        }
                        else if (isImage)
                        {
                            contentParts.Add(new
                            {
                                type = "image",
                                source = new
                                {
                                    type = "base64",
                                    media_type = mimeType,
                                    data = base64Data
                                }
                            });
                        }
                    }
                    else
                    {
                        extraHints.Add($"[Ek Görsel/Belge: {att.Name} ({att.DataUrl})]");
                    }
                }

                if (extraHints.Count > 0)
                {
                    textWithExtracted = string.IsNullOrWhiteSpace(textWithExtracted)
                        ? string.Join(Environment.NewLine, extraHints)
                        : $"{textWithExtracted}\n{string.Join(Environment.NewLine, extraHints)}";
                }

                if (contentParts.Count > 0)
                {
                    contentParts.Insert(0, new { type = "text", text = string.IsNullOrWhiteSpace(textWithExtracted) ? "Ekli görsel/belgeyi analiz et." : textWithExtracted });
                    messages.Add(new Dictionary<string, object>
                    {
                        ["role"] = role,
                        ["content"] = contentParts
                    });
                    continue;
                }
            }

            messages.Add(new Dictionary<string, object>
            {
                ["role"] = role,
                ["content"] = textWithExtracted
            });
        }

        if (messages.Count == 0)
        {
            messages.Add(new Dictionary<string, object>
            {
                ["role"] = "user",
                ["content"] = "Merhaba"
            });
        }

        var payload = new Dictionary<string, object>
        {
            ["model"] = resolvedModel,
            ["max_tokens"] = request.MaxTokens.HasValue && request.MaxTokens.Value > 0
                ? Math.Clamp(request.MaxTokens.Value, 64, 8192)
                : 4096,
            ["messages"] = messages
        };

        if (systemParts.Count > 0)
        {
            payload["system"] = string.Join("\n\n", systemParts);
        }

        if (request.Temperature.HasValue)
        {
            payload["temperature"] = Math.Clamp(request.Temperature.Value, 0.0, 1.0);
        }

        if (request.Tools is { Count: > 0 })
        {
            payload["tools"] = request.Tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                input_schema = NormalizeToolParameters(t.Parameters)
            }).ToList();
        }

        if (stream)
        {
            payload["stream"] = true;
        }

        return payload;
    }

    private static HttpRequestMessage CreateClaudeHttpRequest(string apiKey, Dictionary<string, object> payload)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, ClaudeMessagesUrl);
        req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return req;
    }

    // =========================================================================
    // Google Gemini (:generateContent & :streamGenerateContent?alt=sse)
    // =========================================================================

    private async Task<AiProviderCompletionResult> CompleteGeminiAsync(
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(resolvedModel)}:generateContent?key={Uri.EscapeDataString(apiKey)}";
        var payload = BuildGeminiPayload(request);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var statusCode = (int)resp.StatusCode;
                return FailedCompletion(
                    AiProviderNames.Gemini,
                    resolvedModel,
                    statusCode,
                    AiResilienceInvoker.SanitizeApiErrorMessage(body, statusCode, resolvedModel));
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var textSb = new StringBuilder();
            var thoughtSb = new StringBuilder();
            var toolCalls = new List<AiToolCallDto>();

            if (root.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0)
            {
                ExtractGeminiCandidateParts(candidates[0], textSb, thoughtSb, toolCalls);
            }

            var content = textSb.ToString().Trim();
            var reasoning = thoughtSb.Length > 0 ? thoughtSb.ToString().Trim() : null;

            if (request.JsonMode && !string.IsNullOrWhiteSpace(content))
            {
                content = StripMarkdownJsonFences(content);
            }

            var (promptTokens, completionTokens, totalTokens) = ExtractGeminiUsage(
                root,
                request.SystemPrompt,
                request.Messages,
                content,
                reasoning);

            if (string.IsNullOrWhiteSpace(content) && toolCalls.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(reasoning))
                {
                    content = reasoning;
                    reasoning = null;
                }
                else
                {
                    return FailedCompletion(
                        AiProviderNames.Gemini,
                        resolvedModel,
                        502,
                        $"Gemini ({resolvedModel}) yanıt üretemedi.");
                }
            }

            return new AiProviderCompletionResult(
                Success: true,
                Content: content,
                ReasoningContent: reasoning,
                ErrorMessage: null,
                StatusCode: (int)resp.StatusCode,
                Provider: AiProviderNames.Gemini,
                ResolvedModel: resolvedModel,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens,
                ToolCalls: toolCalls.Count > 0 ? toolCalls : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return FailedCompletion(AiProviderNames.Gemini, resolvedModel, 504, "Google Gemini API isteği zaman aşımına uğradı.");
        }
        catch (Exception ex)
        {
            var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
            _logger?.LogWarning("Gemini completion error for {Model}: {Error}", resolvedModel, safeErr);
            return FailedCompletion(AiProviderNames.Gemini, resolvedModel, 502, $"Google Gemini bağlantı hatası: {safeErr}");
        }
    }

    private async IAsyncEnumerable<AiProviderStreamChunk> StreamGeminiAsync(
        AiProviderCompletionRequest request,
        string resolvedModel,
        string apiKey,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(resolvedModel)}:streamGenerateContent?alt=sse&key={Uri.EscapeDataString(apiKey)}";
        var payload = BuildGeminiPayload(request);

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var (resp, failureChunk) = await SendStreamRequestAsync(req, AiProviderNames.Gemini, resolvedModel, cancellationToken);
        if (failureChunk is not null)
        {
            yield return failureChunk;
            yield break;
        }

        using (resp)
        await using (var stream = await resp!.Content.ReadAsStreamAsync(cancellationToken))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            var toolCalls = new List<AiToolCallDto>();
            int promptTokens = 0;
            int completionTokens = 0;
            int totalTokens = 0;
            int emittedChars = 0;
            bool streamFailed = false;

            while (!cancellationToken.IsCancellationRequested)
            {
                string? line = null;
                AiProviderStreamChunk? readErrorChunk = null;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
                    readErrorChunk = new AiProviderStreamChunk(
                        Success: false,
                        ErrorMessage: $"Gemini stream okuma hatası: {safeErr}",
                        StatusCode: ex is OperationCanceledException or TimeoutException ? 504 : 502);
                }

                if (readErrorChunk is not null)
                {
                    yield return readErrorChunk;
                    streamFailed = true;
                    break;
                }

                if (line is null)
                    break;

                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var data = line[5..].Trim();
                if (string.IsNullOrEmpty(data) || string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
                    continue;

                JsonDocument? doc = null;
                try
                {
                    doc = JsonDocument.Parse(data);
                }
                catch
                {
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;

                    if (root.TryGetProperty("error", out var errEl))
                    {
                        var errStatus = errEl.ValueKind == JsonValueKind.Object &&
                                        errEl.TryGetProperty("code", out var codeEl) &&
                                        codeEl.TryGetInt32(out var c)
                            ? c
                            : 502;
                        var friendly = AiResilienceInvoker.SanitizeApiErrorMessage(data, errStatus, resolvedModel);
                        yield return new AiProviderStreamChunk(
                            Success: false,
                            ErrorMessage: friendly,
                            StatusCode: errStatus);
                        streamFailed = true;
                        break;
                    }

                    if (root.TryGetProperty("usageMetadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                    {
                        if (meta.TryGetProperty("promptTokenCount", out var pt) && pt.TryGetInt32(out var pv))
                            promptTokens = pv;
                        if (meta.TryGetProperty("candidatesTokenCount", out var ct) && ct.TryGetInt32(out var cv))
                            completionTokens = cv;
                        if (meta.TryGetProperty("totalTokenCount", out var tt) && tt.TryGetInt32(out var tv))
                            totalTokens = tv;
                    }

                    if (root.TryGetProperty("candidates", out var candidates) &&
                        candidates.ValueKind == JsonValueKind.Array &&
                        candidates.GetArrayLength() > 0)
                    {
                        var textSb = new StringBuilder();
                        var thoughtSb = new StringBuilder();
                        ExtractGeminiCandidateParts(candidates[0], textSb, thoughtSb, toolCalls);

                        var textChunk = textSb.ToString();
                        var thoughtChunk = thoughtSb.ToString();
                        if (!string.IsNullOrEmpty(textChunk) || !string.IsNullOrEmpty(thoughtChunk))
                        {
                            emittedChars += textChunk.Length + thoughtChunk.Length;
                            yield return new AiProviderStreamChunk(
                                Success: true,
                                Delta: string.IsNullOrEmpty(textChunk) ? null : textChunk,
                                ReasoningDelta: string.IsNullOrEmpty(thoughtChunk) ? null : thoughtChunk);
                        }
                    }
                }
            }

            if (streamFailed)
                yield break;

            if (completionTokens == 0 && (emittedChars > 0 || toolCalls.Count > 0))
            {
                completionTokens = emittedChars > 0
                    ? Math.Max(1, (int)Math.Ceiling(emittedChars / 3.5))
                    : Math.Max(1, toolCalls.Count * 16);
            }

            if (promptTokens == 0 && (completionTokens > 0 || emittedChars > 0 || toolCalls.Count > 0))
            {
                promptTokens = EstimatePromptTokens(request.SystemPrompt, request.Messages);
            }

            if (totalTokens == 0)
            {
                totalTokens = promptTokens + completionTokens;
            }

            yield return new AiProviderStreamChunk(
                Success: true,
                ToolCalls: toolCalls.Count > 0 ? toolCalls : null,
                IsCompleted: true,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: totalTokens);
        }
    }

    private static Dictionary<string, object> BuildGeminiPayload(AiProviderCompletionRequest request)
    {
        var systemParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            systemParts.Add(request.SystemPrompt.Trim());
        }

        var contents = new List<Dictionary<string, object>>();
        foreach (var msg in request.Messages)
        {
            if (string.Equals(msg.Role, "system", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(msg.Content))
                    systemParts.Add(msg.Content.Trim());
                continue;
            }

            var role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? "model"
                : "user";

            var parts = new List<object>();
            var textWithExtracted = AppendAttachmentText(msg.Content, msg.Attachments, includeDataUrlHint: false);
            var urlHints = new List<string>();

            if (role == "user" && msg.Attachments is { Count: > 0 })
            {
                foreach (var att in msg.Attachments)
                {
                    if (string.IsNullOrWhiteSpace(att.DataUrl))
                        continue;

                    if (TryParseBase64DataUrl(att.DataUrl, att.MimeType, out var mimeType, out var base64Data))
                    {
                        bool isSupportedBinary =
                            string.Equals(att.Type, "image", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(att.Type, "pdf", StringComparison.OrdinalIgnoreCase) ||
                            mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(mimeType, "application/pdf", StringComparison.OrdinalIgnoreCase);

                        if (isSupportedBinary)
                        {
                            parts.Add(new
                            {
                                inlineData = new
                                {
                                    mimeType,
                                    data = base64Data
                                }
                            });
                        }
                    }
                    else
                    {
                        urlHints.Add($"[Ek Görsel/Belge: {att.Name} ({att.DataUrl})]");
                    }
                }
            }

            if (urlHints.Count > 0)
            {
                textWithExtracted = string.IsNullOrWhiteSpace(textWithExtracted)
                    ? string.Join(Environment.NewLine, urlHints)
                    : $"{textWithExtracted}\n{string.Join(Environment.NewLine, urlHints)}";
            }

            if (!string.IsNullOrWhiteSpace(textWithExtracted) || parts.Count == 0)
            {
                parts.Insert(0, new { text = textWithExtracted });
            }

            contents.Add(new Dictionary<string, object>
            {
                ["role"] = role,
                ["parts"] = parts
            });
        }

        if (contents.Count == 0)
        {
            contents.Add(new Dictionary<string, object>
            {
                ["role"] = "user",
                ["parts"] = new object[] { new { text = "Merhaba" } }
            });
        }

        var generationConfig = new Dictionary<string, object>();
        if (request.Temperature.HasValue)
        {
            generationConfig["temperature"] = Math.Clamp(request.Temperature.Value, 0.0, 2.0);
        }

        if (request.MaxTokens.HasValue && request.MaxTokens.Value > 0)
        {
            generationConfig["maxOutputTokens"] = Math.Clamp(request.MaxTokens.Value, 64, 16384);
        }

        if (request.JsonMode)
        {
            generationConfig["responseMimeType"] = "application/json";
        }

        var payload = new Dictionary<string, object>
        {
            ["contents"] = contents
        };

        if (systemParts.Count > 0)
        {
            payload["systemInstruction"] = new
            {
                parts = new[] { new { text = string.Join("\n\n", systemParts) } }
            };
        }

        if (generationConfig.Count > 0)
        {
            payload["generationConfig"] = generationConfig;
        }

        if (request.Tools is { Count: > 0 })
        {
            payload["tools"] = new[]
            {
                new
                {
                    functionDeclarations = request.Tools.Select(t => new
                    {
                        name = t.Name,
                        description = t.Description,
                        parameters = NormalizeToolParameters(t.Parameters)
                    }).ToList()
                }
            };
        }

        return payload;
    }

    private static void ExtractGeminiCandidateParts(
        JsonElement candidate,
        StringBuilder textSb,
        StringBuilder thoughtSb,
        List<AiToolCallDto> toolCalls)
    {
        if (!candidate.TryGetProperty("content", out var contentEl) ||
            contentEl.ValueKind != JsonValueKind.Object ||
            !contentEl.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object)
                continue;

            bool isThought = part.TryGetProperty("thought", out var thoughtProp) &&
                             thoughtProp.ValueKind == JsonValueKind.True;

            if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            {
                var t = textProp.GetString();
                if (!string.IsNullOrEmpty(t))
                {
                    if (isThought)
                        thoughtSb.Append(t);
                    else
                        textSb.Append(t);
                }
            }

            if (part.TryGetProperty("functionCall", out var fcEl) && fcEl.ValueKind == JsonValueKind.Object)
            {
                var fnName = fcEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? (nameEl.GetString() ?? string.Empty)
                    : string.Empty;

                if (!string.IsNullOrWhiteSpace(fnName))
                {
                    var args = fcEl.TryGetProperty("args", out var argsEl) && argsEl.ValueKind != JsonValueKind.Undefined
                        ? argsEl.Clone()
                        : EmptyObjectJsonElement();

                    toolCalls.Add(new AiToolCallDto(
                        Id: $"gemini_call_{toolCalls.Count + 1}",
                        Name: fnName,
                        Arguments: args));
                }
            }
        }
    }

    // =========================================================================
    // Test Connection Helpers
    // =========================================================================

    private static HttpRequestMessage? BuildTestRequest(string provider, string resolvedModel, string apiKey)
    {
        switch (provider)
        {
            case AiProviderNames.Gemini:
            {
                var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(resolvedModel)}?key={Uri.EscapeDataString(apiKey)}";
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return req;
            }
            case AiProviderNames.Claude:
            {
                var req = new HttpRequestMessage(HttpMethod.Get, ClaudeModelsUrl);
                req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return req;
            }
            case AiProviderNames.OpenAI:
            case AiProviderNames.DeepSeek:
            case AiProviderNames.Grok:
            case AiProviderNames.Evren:
            {
                var url = provider switch
                {
                    AiProviderNames.OpenAI => OpenAiModelsUrl,
                    AiProviderNames.DeepSeek => DeepSeekModelsUrl,
                    AiProviderNames.Grok => GrokModelsUrl,
                    AiProviderNames.Evren => EvrenModelsUrl,
                    _ => OpenAiModelsUrl
                };
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                if (string.Equals(provider, AiProviderNames.Evren, StringComparison.OrdinalIgnoreCase))
                {
                    req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
                }
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return req;
            }
            default:
                return null;
        }
    }

    private static IReadOnlyList<string> ExtractTestModels(string provider, string resolvedModel, string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return [resolvedModel];

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (string.Equals(provider, AiProviderNames.Gemini, StringComparison.OrdinalIgnoreCase))
            {
                if (root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                {
                    var rawName = nameEl.GetString() ?? resolvedModel;
                    var cleanName = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? rawName["models/".Length..]
                        : rawName;
                    return [cleanName];
                }
                return [resolvedModel];
            }

            if (root.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
            {
                var models = new List<string>();
                foreach (var item in dataArr.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(id))
                            models.Add(id);
                    }
                }

                if (models.Count > 0)
                    return models;
            }
        }
        catch
        {
            // Ignore parse errors and return resolvedModel
        }

        return [resolvedModel];
    }

    // =========================================================================
    // Shared Stream / Wire Helpers
    // =========================================================================

    private async Task<(HttpResponseMessage? Response, AiProviderStreamChunk? Failure)> SendStreamRequestAsync(
        HttpRequestMessage req,
        string provider,
        string resolvedModel,
        CancellationToken cancellationToken)
    {
        try
        {
            var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var statusCode = (int)resp.StatusCode;
                string body;
                try
                {
                    body = await resp.Content.ReadAsStringAsync(cancellationToken);
                }
                catch
                {
                    body = resp.ReasonPhrase ?? string.Empty;
                }
                finally
                {
                    resp.Dispose();
                }

                var friendly = AiResilienceInvoker.SanitizeApiErrorMessage(body, statusCode, resolvedModel);
                return (null, new AiProviderStreamChunk(Success: false, ErrorMessage: friendly, StatusCode: statusCode));
            }

            return (resp, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (null, new AiProviderStreamChunk(
                Success: false,
                ErrorMessage: $"{provider} stream isteği zaman aşımına uğradı.",
                StatusCode: 504));
        }
        catch (Exception ex)
        {
            var safeErr = AiResilienceInvoker.RedactSecrets(ex.Message);
            _logger?.LogWarning("Stream connection error for {Provider}/{Model}: {Error}", provider, resolvedModel, safeErr);
            return (null, new AiProviderStreamChunk(
                Success: false,
                ErrorMessage: $"{provider} bağlantı hatası: {safeErr}",
                StatusCode: 502));
        }
    }

    private static string AppendAttachmentText(
        string? content,
        IReadOnlyList<AiAttachmentDto>? attachments,
        bool includeDataUrlHint)
    {
        var baseText = content ?? string.Empty;
        if (attachments is null || attachments.Count == 0)
            return baseText;

        var extraParts = new List<string>();
        foreach (var att in attachments)
        {
            if (!string.IsNullOrWhiteSpace(att.ExtractedText))
            {
                extraParts.Add($"[Ek Dosya: {att.Name}]\n{att.ExtractedText.Trim()}");
            }
            else if (includeDataUrlHint && !string.IsNullOrWhiteSpace(att.DataUrl) &&
                     att.DataUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                extraParts.Add($"[Ek Görsel: {att.Name} ({att.DataUrl})]");
            }
        }

        if (extraParts.Count == 0)
            return baseText;

        return string.IsNullOrWhiteSpace(baseText)
            ? string.Join("\n\n", extraParts)
            : $"{baseText}\n\n{string.Join("\n\n", extraParts)}";
    }

    private static bool TryParseBase64DataUrl(
        string dataUrl,
        string? fallbackMimeType,
        out string mimeType,
        out string base64Data)
    {
        mimeType = string.IsNullOrWhiteSpace(fallbackMimeType) ? "image/jpeg" : fallbackMimeType.Trim();
        base64Data = string.Empty;

        if (string.IsNullOrWhiteSpace(dataUrl) ||
            !dataUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var commaIdx = dataUrl.IndexOf(',');
        if (commaIdx <= 5 || commaIdx >= dataUrl.Length - 1)
            return false;

        var header = dataUrl[5..commaIdx];
        if (!header.Contains(";base64", StringComparison.OrdinalIgnoreCase))
            return false;

        var semiIdx = header.IndexOf(';');
        var parsedMime = semiIdx > 0 ? header[..semiIdx].Trim() : header.Trim();
        if (!string.IsNullOrWhiteSpace(parsedMime))
            mimeType = parsedMime;

        base64Data = dataUrl[(commaIdx + 1)..].Trim();
        return !string.IsNullOrWhiteSpace(base64Data);
    }

    private static string NormalizeOpenAiRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
            return "user";

        var r = role.Trim().ToLowerInvariant();
        return r switch
        {
            "assistant" or "model" => "assistant",
            "system" => "system",
            _ => "user"
        };
    }

    private static string? ReadOpenAiTextContent(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String)
            return content.GetString();

        if (content.ValueKind != JsonValueKind.Array)
            return null;

        var textParts = new List<string>();
        foreach (var part in content.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.String)
            {
                var t = part.GetString();
                if (!string.IsNullOrWhiteSpace(t))
                    textParts.Add(t);
            }
            else if (part.ValueKind == JsonValueKind.Object &&
                     part.TryGetProperty("text", out var textEl) &&
                     textEl.ValueKind == JsonValueKind.String)
            {
                var t = textEl.GetString();
                if (!string.IsNullOrWhiteSpace(t))
                    textParts.Add(t);
            }
        }

        return textParts.Count > 0 ? string.Join(Environment.NewLine, textParts) : null;
    }

    private static (int PromptTokens, int CompletionTokens, int TotalTokens) ExtractOpenAiUsage(
        JsonElement root,
        string? systemPrompt,
        IReadOnlyList<AiChatMessageDto> messages,
        string? content,
        string? reasoning)
    {
        int promptTokens = 0;
        int completionTokens = 0;
        int totalTokens = 0;

        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var pv)) promptTokens = pv;
            if (usage.TryGetProperty("completion_tokens", out var ct) && ct.TryGetInt32(out var cv)) completionTokens = cv;
            if (usage.TryGetProperty("total_tokens", out var tt) && tt.TryGetInt32(out var tv)) totalTokens = tv;
        }

        int outputChars = (content?.Length ?? 0) + (reasoning?.Length ?? 0);
        if (completionTokens == 0 && outputChars > 0)
            completionTokens = Math.Max(1, (int)Math.Ceiling(outputChars / 3.5));
        if (promptTokens == 0 && (completionTokens > 0 || outputChars > 0))
            promptTokens = EstimatePromptTokens(systemPrompt, messages);
        if (totalTokens == 0)
            totalTokens = promptTokens + completionTokens;

        return (promptTokens, completionTokens, totalTokens);
    }

    private static (int PromptTokens, int CompletionTokens, int TotalTokens) ExtractGeminiUsage(
        JsonElement root,
        string? systemPrompt,
        IReadOnlyList<AiChatMessageDto> messages,
        string? content,
        string? reasoning)
    {
        int promptTokens = 0;
        int completionTokens = 0;
        int totalTokens = 0;

        if (root.TryGetProperty("usageMetadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("promptTokenCount", out var pt) && pt.TryGetInt32(out var pv)) promptTokens = pv;
            if (meta.TryGetProperty("candidatesTokenCount", out var ct) && ct.TryGetInt32(out var cv)) completionTokens = cv;
            if (meta.TryGetProperty("totalTokenCount", out var tt) && tt.TryGetInt32(out var tv)) totalTokens = tv;
        }

        int outputChars = (content?.Length ?? 0) + (reasoning?.Length ?? 0);
        if (completionTokens == 0 && outputChars > 0)
            completionTokens = Math.Max(1, (int)Math.Ceiling(outputChars / 3.5));
        if (promptTokens == 0 && (completionTokens > 0 || outputChars > 0))
            promptTokens = EstimatePromptTokens(systemPrompt, messages);
        if (totalTokens == 0)
            totalTokens = promptTokens + completionTokens;

        return (promptTokens, completionTokens, totalTokens);
    }

    private static int EstimatePromptTokens(string? systemPrompt, IReadOnlyList<AiChatMessageDto> messages)
    {
        var chars = systemPrompt?.Length ?? 0;
        foreach (var msg in messages)
        {
            chars += msg.Content?.Length ?? 0;
            if (msg.Attachments is { Count: > 0 })
            {
                foreach (var att in msg.Attachments)
                {
                    chars += att.ExtractedText?.Length ?? 0;
                }
            }
        }

        return chars <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(chars / 3.5));
    }

    private static List<AiToolCallDto>? MaterializeBufferedToolCalls(Dictionary<int, ToolCallAccumulator> buffers)
    {
        if (buffers.Count == 0)
            return null;

        var result = new List<AiToolCallDto>(buffers.Count);
        foreach (var kvp in buffers.OrderBy(k => k.Key))
        {
            var acc = kvp.Value;
            if (string.IsNullOrWhiteSpace(acc.Name))
                continue;

            var id = string.IsNullOrWhiteSpace(acc.Id) ? $"call_{kvp.Key + 1}" : acc.Id;
            var args = ParseJsonElementOrEmptyObject(acc.ArgumentsJson.ToString());
            result.Add(new AiToolCallDto(id, acc.Name.Trim(), args));
        }

        return result.Count > 0 ? result : null;
    }

    private static JsonElement NormalizeToolParameters(JsonElement parameters)
    {
        if (parameters.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            using var doc = JsonDocument.Parse("{\"type\":\"object\",\"properties\":{}}");
            return doc.RootElement.Clone();
        }

        return parameters;
    }

    private static JsonElement ParseJsonElementOrEmptyObject(string rawJson)
    {
        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                return doc.RootElement.Clone();
            }
            catch
            {
                // Fall back to empty JSON object
            }
        }

        return EmptyObjectJsonElement();
    }

    private static JsonElement EmptyObjectJsonElement()
    {
        using var doc = JsonDocument.Parse("{}");
        return doc.RootElement.Clone();
    }

    private static string StripMarkdownJsonFences(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }

            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }

        return trimmed.Trim();
    }

    private static AiProviderCompletionResult FailedCompletion(
        string provider,
        string resolvedModel,
        int statusCode,
        string errorMessage)
    {
        return new AiProviderCompletionResult(
            Success: false,
            Content: null,
            ReasoningContent: null,
            ErrorMessage: AiResilienceInvoker.RedactSecrets(errorMessage),
            StatusCode: statusCode,
            Provider: provider,
            ResolvedModel: resolvedModel,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: 0);
    }

    private sealed class ToolCallAccumulator
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public StringBuilder ArgumentsJson { get; } = new();
    }
}
