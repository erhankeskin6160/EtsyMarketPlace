namespace SimilarProductsWinForms.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Infrastructure.AiGateway;
using AppAiModelRouter = EtsyMarketPlace.Application.AiGateway.AiModelRouter;
using AppAiResilienceInvoker = EtsyMarketPlace.Application.AiGateway.AiResilienceInvoker;
using AppPromptChainExecutor = EtsyMarketPlace.Application.AiGateway.PromptChainExecutor;

/// <summary>
/// AI API Çağrıları için Kurumsal Dayanıklılık ve Fallback Yöneticisi (Resilience & Failover Handler)
/// EtsyMarketPlace.Application.AiGateway.AiResilienceInvoker ve UnifiedAiProviderClient için WinForms adaptörü.
/// </summary>
internal static class AiResilienceInvoker
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    internal static readonly UnifiedAiProviderClient SharedProviderClient = new(SharedHttpClient);
    internal static readonly AppAiResilienceInvoker SharedAppInvoker = new(SharedProviderClient);
    internal static readonly AppPromptChainExecutor SharedChainExecutor = new(SharedAppInvoker);

    /// <summary>
    /// Gemini API'sine hataya dayanıklı (resilient) istek gönderir.
    /// Belirtilen model 503/429/timeout verirse otomatik olarak yedek modelleri sırayla dener.
    /// </summary>
    public static async Task<string> ExecuteGeminiWithFallbackAsync(
        string apiKey,
        string requestedModel,
        object payload,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Gemini API anahtarı girilmemiş.");
        }

        string cleanKey = apiKey.Trim();
        string normalizedPrimary = AiModelNormalizer.NormalizeGeminiTextModel(requestedModel);
        var chatRequest = TranslateGeminiPayload(payload, normalizedPrimary);
        var candidates = BuildCandidates(AiProviderNames.Gemini, normalizedPrimary, cleanKey);

        var sw = Stopwatch.StartNew();
        var result = await SharedAppInvoker.ExecuteWithCascadeAsync(chatRequest, candidates, cancellationToken);
        sw.Stop();

        RecordResilienceTelemetry("AI Resilience (Gemini)", "winforms-resilience-gemini-v1", sw.ElapsedMilliseconds, result);

        if (!result.Success)
        {
            throw new InvalidOperationException(result.ErrorMessage ?? "Gemini modellerine ulaşılamadı.");
        }

        return WrapAsGeminiRawJson(result);
    }

    /// <summary>
    /// OpenAI-uyumlu API'ye hataya dayanıklı istek gönderir.
    /// </summary>
    public static async Task<string> ExecuteOpenAiWithFallbackAsync(
        string apiKey,
        string requestedModel,
        object payload,
        string endpoint = "https://api.openai.com/v1/chat/completions",
        CancellationToken cancellationToken = default)
    {
        string provider = ResolveProviderFromEndpoint(endpoint);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException($"{provider} API anahtarı girilmemiş.");
        }

        string cleanKey = apiKey.Trim();
        var (chatRequest, resolvedModel) = TranslateOpenAiPayload(payload, provider, requestedModel);
        var candidates = BuildCandidates(provider, resolvedModel, cleanKey);

        var sw = Stopwatch.StartNew();
        var result = await SharedAppInvoker.ExecuteWithCascadeAsync(chatRequest, candidates, cancellationToken);
        sw.Stop();

        RecordResilienceTelemetry($"AI Resilience ({provider})", "winforms-resilience-openai-v1", sw.ElapsedMilliseconds, result);

        if (!result.Success)
        {
            throw new InvalidOperationException(result.ErrorMessage ?? $"{provider} servisine ulaşılamadı.");
        }

        return WrapAsOpenAiRawJson(result);
    }

    /// <summary>
    /// Ham JSON hata mesajlarını ayrıştırarak temiz ve anlaşılır Türkçe mesaja dönüştürür.
    /// </summary>
    public static string SanitizeApiErrorMessage(string rawResponse, int statusCode, string model) =>
        AppAiResilienceInvoker.SanitizeApiErrorMessage(rawResponse, statusCode, model);

    internal static IReadOnlyList<AiCascadeCandidate> BuildCandidates(
        string provider,
        string? primaryModel,
        string apiKey)
    {
        var models = AppAiModelRouter.GetModelBackupChain(provider, primaryModel);
        var candidates = new List<AiCascadeCandidate>(models.Count);
        foreach (var model in models)
        {
            candidates.Add(new AiCascadeCandidate(provider, model, apiKey));
        }
        return candidates;
    }

    private static string ResolveProviderFromEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            return AiProviderNames.OpenAI;

        if (endpoint.Contains("deepseek.com", StringComparison.OrdinalIgnoreCase))
            return AiProviderNames.DeepSeek;
        if (endpoint.Contains("x.ai", StringComparison.OrdinalIgnoreCase))
            return AiProviderNames.Grok;
        if (endpoint.Contains("evren", StringComparison.OrdinalIgnoreCase))
            return AiProviderNames.Evren;

        return AiProviderNames.OpenAI;
    }

    private static AiGatewayChatRequest TranslateGeminiPayload(object payload, string model)
    {
        if (payload is null)
        {
            return new AiGatewayChatRequest(
                Provider: AiProviderNames.Gemini,
                Model: model,
                Messages: [new AiChatMessageDto("user", string.Empty)],
                ModuleName: "AI Resilience (Gemini)",
                PromptTemplateVersion: "winforms-resilience-gemini-v1");
        }

        var root = JsonSerializer.SerializeToElement(payload);
        string? systemPrompt = null;

        if (TryGetPropertyIgnoreCase(root, out var sysEl, "system_instruction", "systemInstruction"))
        {
            systemPrompt = ExtractGeminiPartsText(sysEl);
        }

        var messages = new List<AiChatMessageDto>();
        if (TryGetPropertyIgnoreCase(root, out var contentsEl, "contents") && contentsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var contentItem in contentsEl.EnumerateArray())
            {
                if (contentItem.ValueKind != JsonValueKind.Object)
                    continue;

                var rawRole = contentItem.TryGetProperty("role", out var roleEl) && roleEl.ValueKind == JsonValueKind.String
                    ? roleEl.GetString()
                    : "user";
                var normalizedRole = string.Equals(rawRole, "model", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(rawRole, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? "assistant"
                    : "user";

                var textSb = new StringBuilder();
                var attachments = new List<AiAttachmentDto>();

                if (TryGetPropertyIgnoreCase(contentItem, out var partsEl, "parts") && partsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in partsEl.EnumerateArray())
                    {
                        if (part.ValueKind != JsonValueKind.Object)
                            continue;

                        if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                        {
                            var t = textEl.GetString();
                            if (!string.IsNullOrEmpty(t))
                            {
                                if (textSb.Length > 0) textSb.AppendLine();
                                textSb.Append(t);
                            }
                        }

                        if (TryGetPropertyIgnoreCase(part, out var inlineEl, "inlineData", "inline_data") &&
                            inlineEl.ValueKind == JsonValueKind.Object)
                        {
                            var mime = TryGetStringProperty(inlineEl, "mimeType", "mime_type") ?? "image/jpeg";
                            var data = TryGetStringProperty(inlineEl, "data");
                            if (!string.IsNullOrWhiteSpace(data))
                            {
                                var attType = string.Equals(mime, "application/pdf", StringComparison.OrdinalIgnoreCase)
                                    ? "pdf"
                                    : "image";
                                attachments.Add(new AiAttachmentDto(
                                    Name: $"inline-{attachments.Count + 1}",
                                    Type: attType,
                                    MimeType: mime,
                                    DataUrl: $"data:{mime};base64,{data}"));
                            }
                        }
                    }
                }

                messages.Add(new AiChatMessageDto(
                    Role: normalizedRole,
                    Content: textSb.ToString(),
                    Attachments: attachments.Count > 0 ? attachments : null));
            }
        }

        if (messages.Count == 0)
        {
            messages.Add(new AiChatMessageDto("user", root.GetRawText()));
        }

        double? temperature = null;
        int? maxTokens = null;
        bool jsonMode = false;

        if (TryGetPropertyIgnoreCase(root, out var genCfg, "generationConfig", "generation_config") &&
            genCfg.ValueKind == JsonValueKind.Object)
        {
            if (genCfg.TryGetProperty("temperature", out var tempEl) && tempEl.TryGetDouble(out var tVal))
                temperature = tVal;

            if (TryGetPropertyIgnoreCase(genCfg, out var maxEl, "maxOutputTokens", "max_output_tokens") &&
                maxEl.TryGetInt32(out var mVal))
                maxTokens = mVal;

            var mimeType = TryGetStringProperty(genCfg, "response_mime_type", "responseMimeType");
            if (string.Equals(mimeType, "application/json", StringComparison.OrdinalIgnoreCase))
                jsonMode = true;
        }

        return new AiGatewayChatRequest(
            Provider: AiProviderNames.Gemini,
            Model: model,
            SystemPrompt: systemPrompt,
            Messages: messages,
            Temperature: temperature,
            MaxTokens: maxTokens,
            JsonMode: jsonMode,
            ModuleName: "AI Resilience (Gemini)",
            PromptTemplateVersion: "winforms-resilience-gemini-v1");
    }

    private static (AiGatewayChatRequest Request, string Model) TranslateOpenAiPayload(
        object payload,
        string provider,
        string requestedModel)
    {
        if (payload is null)
        {
            var fallbackModel = AiModelNormalizer.NormalizeForProvider(provider, requestedModel);
            return (new AiGatewayChatRequest(
                Provider: provider,
                Model: fallbackModel,
                Messages: [new AiChatMessageDto("user", string.Empty)],
                ModuleName: $"AI Resilience ({provider})",
                PromptTemplateVersion: "winforms-resilience-openai-v1"), fallbackModel);
        }

        var root = JsonSerializer.SerializeToElement(payload);
        var payloadModel = TryGetStringProperty(root, "model");
        var effectiveModel = !string.IsNullOrWhiteSpace(requestedModel)
            ? requestedModel
            : (payloadModel ?? string.Empty);
        effectiveModel = AiModelNormalizer.NormalizeForProvider(provider, effectiveModel);

        var systemParts = new List<string>();
        var messages = new List<AiChatMessageDto>();

        if (TryGetPropertyIgnoreCase(root, out var msgsEl, "messages") && msgsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var msgEl in msgsEl.EnumerateArray())
            {
                if (msgEl.ValueKind != JsonValueKind.Object)
                    continue;

                var role = (TryGetStringProperty(msgEl, "role") ?? "user").Trim().ToLowerInvariant();
                var textSb = new StringBuilder();
                var attachments = new List<AiAttachmentDto>();

                if (msgEl.TryGetProperty("content", out var contentEl))
                {
                    if (contentEl.ValueKind == JsonValueKind.String)
                    {
                        textSb.Append(contentEl.GetString() ?? string.Empty);
                    }
                    else if (contentEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var part in contentEl.EnumerateArray())
                        {
                            if (part.ValueKind == JsonValueKind.String)
                            {
                                var str = part.GetString();
                                if (!string.IsNullOrEmpty(str))
                                {
                                    if (textSb.Length > 0) textSb.AppendLine();
                                    textSb.Append(str);
                                }
                            }
                            else if (part.ValueKind == JsonValueKind.Object)
                            {
                                var partType = TryGetStringProperty(part, "type");
                                if (string.Equals(partType, "image_url", StringComparison.OrdinalIgnoreCase) &&
                                    part.TryGetProperty("image_url", out var imgEl))
                                {
                                    var url = imgEl.ValueKind == JsonValueKind.Object
                                        ? TryGetStringProperty(imgEl, "url")
                                        : (imgEl.ValueKind == JsonValueKind.String ? imgEl.GetString() : null);

                                    if (!string.IsNullOrWhiteSpace(url))
                                    {
                                        attachments.Add(new AiAttachmentDto(
                                            Name: $"image-{attachments.Count + 1}",
                                            Type: "image",
                                            MimeType: "image/jpeg",
                                            DataUrl: url));
                                    }
                                }
                                else if (part.TryGetProperty("text", out var txtEl) && txtEl.ValueKind == JsonValueKind.String)
                                {
                                    var txt = txtEl.GetString();
                                    if (!string.IsNullOrEmpty(txt))
                                    {
                                        if (textSb.Length > 0) textSb.AppendLine();
                                        textSb.Append(txt);
                                    }
                                }
                            }
                        }
                    }
                }

                if (role == "system")
                {
                    var sysText = textSb.ToString();
                    if (!string.IsNullOrWhiteSpace(sysText))
                        systemParts.Add(sysText);
                }
                else
                {
                    messages.Add(new AiChatMessageDto(
                        Role: role == "model" ? "assistant" : role,
                        Content: textSb.ToString(),
                        Attachments: attachments.Count > 0 ? attachments : null));
                }
            }
        }

        if (messages.Count == 0)
        {
            messages.Add(new AiChatMessageDto("user", root.GetRawText()));
        }

        double? temperature = root.TryGetProperty("temperature", out var tempEl) && tempEl.TryGetDouble(out var tVal)
            ? tVal
            : null;

        int? maxTokens = null;
        if (TryGetPropertyIgnoreCase(root, out var maxEl, "max_tokens", "max_completion_tokens") &&
            maxEl.TryGetInt32(out var mVal))
        {
            maxTokens = mVal;
        }

        bool jsonMode = false;
        if (TryGetPropertyIgnoreCase(root, out var rfEl, "response_format") &&
            rfEl.ValueKind == JsonValueKind.Object)
        {
            var rfType = TryGetStringProperty(rfEl, "type");
            if (string.Equals(rfType, "json_object", StringComparison.OrdinalIgnoreCase))
                jsonMode = true;
        }

        var request = new AiGatewayChatRequest(
            Provider: provider,
            Model: effectiveModel,
            SystemPrompt: systemParts.Count > 0 ? string.Join("\n\n", systemParts) : null,
            Messages: messages,
            Temperature: temperature,
            MaxTokens: maxTokens,
            JsonMode: jsonMode,
            ModuleName: $"AI Resilience ({provider})",
            PromptTemplateVersion: "winforms-resilience-openai-v1");

        return (request, effectiveModel);
    }

    private static string? ExtractGeminiPartsText(JsonElement sysEl)
    {
        if (sysEl.ValueKind == JsonValueKind.String)
            return sysEl.GetString();

        if (sysEl.ValueKind != JsonValueKind.Object)
            return null;

        if (TryGetPropertyIgnoreCase(sysEl, out var partsEl, "parts") && partsEl.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in partsEl.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object &&
                    part.TryGetProperty("text", out var txtEl) &&
                    txtEl.ValueKind == JsonValueKind.String)
                {
                    var t = txtEl.GetString();
                    if (!string.IsNullOrEmpty(t))
                    {
                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append(t);
                    }
                }
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        return sysEl.TryGetProperty("text", out var singleText) && singleText.ValueKind == JsonValueKind.String
            ? singleText.GetString()
            : null;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, out JsonElement value, params string[] names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in names)
            {
                if (element.TryGetProperty(name, out value))
                    return true;
            }

            foreach (var prop in element.EnumerateObject())
            {
                foreach (var name in names)
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetStringProperty(JsonElement element, params string[] names)
    {
        return TryGetPropertyIgnoreCase(element, out var val, names) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;
    }

    private static void RecordResilienceTelemetry(
        string moduleName,
        string templateVersion,
        long latencyMs,
        AiCascadeExecutionResult result)
    {
        var costUsd = result.Success
            ? AiPriceCalculator.CalculateCostUsd(result.ResolvedModel, result.PromptTokens, result.CompletionTokens)
            : 0m;
        var costTry = AiPriceCalculator.CalculateCostTry(costUsd);

        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: templateVersion,
            LatencyMs: latencyMs,
            RepairIterations: 0,
            CostUsd: costUsd,
            CostTry: costTry,
            PromptTokens: result.PromptTokens,
            CompletionTokens: result.CompletionTokens,
            TotalTokens: result.TotalTokens,
            Provider: result.Provider,
            ResolvedModel: result.ResolvedModel,
            FallbackTriggered: result.FallbackTriggered,
            FallbackReason: result.FallbackReason,
            StatusCode: result.StatusCode);

        AiTokenUsageTrackerService.TrackGatewayTelemetry(
            moduleName,
            telemetry,
            result.Success,
            result.ErrorMessage);
    }

    private static string WrapAsGeminiRawJson(AiCascadeExecutionResult result)
    {
        return JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { text = result.Content ?? string.Empty }
                        }
                    }
                }
            },
            usageMetadata = new
            {
                promptTokenCount = result.PromptTokens,
                candidatesTokenCount = result.CompletionTokens,
                totalTokenCount = result.TotalTokens
            }
        });
    }

    private static string WrapAsOpenAiRawJson(AiCascadeExecutionResult result)
    {
        var text = result.Content ?? string.Empty;
        return JsonSerializer.Serialize(new
        {
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        role = "assistant",
                        content = text,
                        reasoning_content = result.ReasoningContent
                    }
                }
            },
            output_text = text,
            usage = new
            {
                prompt_tokens = result.PromptTokens,
                completion_tokens = result.CompletionTokens,
                total_tokens = result.TotalTokens
            }
        });
    }
}
