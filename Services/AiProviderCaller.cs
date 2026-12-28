namespace SimilarProductsWinForms.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiUsage;

/// <summary>
/// Tüm AI provider'larına (OpenAI, Gemini, Claude, DeepSeek, Grok) birleşik çağrı arayüzü.
/// EtsyMarketPlace.Application.AiGateway + UnifiedAiProviderClient üzerinden yürütülür.
/// </summary>
internal static class AiProviderCaller
{
    public static Task<string> CallOpenAiAsync(
        string system, string user, string apiKey, string model,
        int maxTokens = 4096, double temperature = 0.5,
        CancellationToken ct = default,
        string moduleName = "Genel AI") =>
        CallTextProviderAsync(
            AiProviderNames.OpenAI,
            "OpenAI",
            "OpenAI",
            system,
            user,
            apiKey,
            model,
            maxTokens,
            temperature,
            moduleName,
            ct);

    /// <summary>OpenAI Vision API çağrısı — base64 veya URL ile görsel gönderir.</summary>
    public static async Task<string> CallOpenAiVisionAsync(
        string system, string user, string apiKey, string model,
        string[] imageUrls, int maxTokens = 1000, double temperature = 0.4,
        CancellationToken ct = default)
    {
        var normalizedModel = AiModelNormalizer.NormalizeOpenAiTextModel(model);
        var attachments = new List<AiAttachmentDto>();
        if (imageUrls != null)
        {
            for (int i = 0; i < imageUrls.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(imageUrls[i])) continue;
                attachments.Add(new AiAttachmentDto(
                    Name: $"image-{i + 1}",
                    Type: "image",
                    MimeType: "image/jpeg",
                    DataUrl: imageUrls[i].Trim()));
            }
        }

        var promptText = string.IsNullOrWhiteSpace(system) ? user : $"{system}\n\n{user}";
        var request = new AiGatewayChatRequest(
            Provider: AiProviderNames.OpenAI,
            Model: normalizedModel,
            SystemPrompt: null,
            Messages: [new AiChatMessageDto("user", promptText, attachments.Count > 0 ? attachments : null)],
            Temperature: temperature,
            MaxTokens: maxTokens,
            ModuleName: "AI Vision",
            PromptTemplateVersion: "winforms-vision-v1",
            RequiresVision: true);

        var result = await ExecuteCascadeWithTelemetryAsync(
            AiProviderNames.OpenAI,
            "OpenAI",
            normalizedModel,
            apiKey,
            request,
            "AI Vision",
            ct);

        return result.Success ? (result.Content ?? string.Empty) : string.Empty;
    }

    public static async Task<string> CallGeminiAsync(
        string system, string user, string apiKey, string model,
        int maxTokens = 4096, double temperature = 0.5,
        CancellationToken ct = default,
        string moduleName = "Genel AI")
    {
        string normalizedModel = AiModelNormalizer.NormalizeGeminiTextModel(model);
        var request = new AiGatewayChatRequest(
            Provider: AiProviderNames.Gemini,
            Model: normalizedModel,
            SystemPrompt: system,
            Messages: [new AiChatMessageDto("user", user)],
            Temperature: temperature,
            MaxTokens: maxTokens,
            ModuleName: moduleName,
            PromptTemplateVersion: "winforms-caller-v1");

        var result = await ExecuteCascadeWithTelemetryAsync(
            AiProviderNames.Gemini,
            "Google Gemini",
            normalizedModel,
            apiKey,
            request,
            moduleName,
            ct);

        if (!result.Success)
        {
            return $"⚠️ Google Gemini API Hatası (HTTP {result.StatusCode}): {result.ErrorMessage}";
        }

        string answer = (result.Content ?? string.Empty).Trim();
        string thought = (result.ReasoningContent ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(answer))
        {
            answer = thought;
        }
        else if (!string.IsNullOrWhiteSpace(thought) &&
                 result.ResolvedModel.Contains("thinking", StringComparison.OrdinalIgnoreCase))
        {
            answer = $"💭 [Gemini Düşünce Akışı]:\n{thought}\n\n━━━━━━━━━━━━━━━━━━━━\n\n🎯 [Doktor Teşhis & Reçete]:\n{answer}";
        }

        return string.IsNullOrWhiteSpace(answer)
            ? "⚠️ Google Gemini yanıt üretemedi (Filtrelenmiş olabilir)."
            : answer;
    }

    public static Task<string> CallClaudeAsync(
        string system, string user, string apiKey, string model,
        int maxTokens = 4096, double temperature = 0.5,
        CancellationToken ct = default,
        string moduleName = "Genel AI") =>
        CallTextProviderAsync(
            AiProviderNames.Claude,
            "Claude",
            "Claude",
            system,
            user,
            apiKey,
            model,
            maxTokens,
            temperature,
            moduleName,
            ct);

    /// <summary>Claude Vision API — base64 görsel gönderimli multimodal çağrı.</summary>
    public static async Task<string> CallClaudeVisionAsync(
        string system, string userText, string apiKey, string model,
        byte[][] imageDataList, string[] mediaTypes,
        int maxTokens = 1200, double temperature = 0.4,
        CancellationToken ct = default)
    {
        string normalizedModel = AiModelNormalizer.NormalizeClaudeTextModel(model);
        var attachments = new List<AiAttachmentDto>();
        if (imageDataList != null)
        {
            for (int i = 0; i < imageDataList.Length && i < 10; i++)
            {
                if (imageDataList[i] == null || imageDataList[i].Length == 0) continue;
                var mimeType = mediaTypes != null && i < mediaTypes.Length && !string.IsNullOrWhiteSpace(mediaTypes[i])
                    ? mediaTypes[i]
                    : "image/jpeg";
                var dataUrl = $"data:{mimeType};base64,{Convert.ToBase64String(imageDataList[i])}";
                attachments.Add(new AiAttachmentDto(
                    Name: $"image-{i + 1}",
                    Type: "image",
                    MimeType: mimeType,
                    DataUrl: dataUrl));
            }
        }

        var request = new AiGatewayChatRequest(
            Provider: AiProviderNames.Claude,
            Model: normalizedModel,
            SystemPrompt: system,
            Messages: [new AiChatMessageDto("user", userText, attachments.Count > 0 ? attachments : null)],
            Temperature: temperature,
            MaxTokens: maxTokens,
            ModuleName: "AI Vision",
            PromptTemplateVersion: "winforms-vision-v1",
            RequiresVision: true);

        var result = await ExecuteCascadeWithTelemetryAsync(
            AiProviderNames.Claude,
            "Claude",
            normalizedModel,
            apiKey,
            request,
            "AI Vision",
            ct);

        return result.Success ? (result.Content ?? string.Empty) : string.Empty;
    }

    public static async Task<string> CallDeepSeekAsync(
        string system, string user, string apiKey, string model,
        int maxTokens = 4096, double temperature = 0.6,
        CancellationToken ct = default,
        string moduleName = "Genel AI")
    {
        string normalizedModel = AiModelNormalizer.NormalizeDeepSeekModel(model);
        var request = new AiGatewayChatRequest(
            Provider: AiProviderNames.DeepSeek,
            Model: normalizedModel,
            SystemPrompt: system,
            Messages: [new AiChatMessageDto("user", user)],
            Temperature: temperature,
            MaxTokens: maxTokens,
            ModuleName: moduleName,
            PromptTemplateVersion: "winforms-caller-v1");

        var result = await ExecuteCascadeWithTelemetryAsync(
            AiProviderNames.DeepSeek,
            "DeepSeek",
            normalizedModel,
            apiKey,
            request,
            moduleName,
            ct);

        if (!result.Success)
        {
            return $"⚠️ DeepSeek API Hatası (HTTP {result.StatusCode}): {result.ErrorMessage}";
        }

        string text = result.Content ?? string.Empty;
        string reasoning = result.ReasoningContent ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(reasoning) && !string.IsNullOrWhiteSpace(text))
        {
            return $"💭 [DeepSeek Düşünce Akışı]:\n{reasoning}\n\n━━━━━━━━━━━━━━━━━━━━\n\n🎯 [Doktor Teşhis & Reçete]:\n{text}";
        }

        if (!string.IsNullOrWhiteSpace(text)) return text;
        if (!string.IsNullOrWhiteSpace(reasoning)) return reasoning;
        return "⚠️ DeepSeek geçerli bir yanıt içeriği döndürmedi.";
    }

    public static Task<string> CallGrokAsync(
        string system, string user, string apiKey, string model,
        int maxTokens = 4096, double temperature = 0.5,
        CancellationToken ct = default,
        string moduleName = "Genel AI") =>
        CallTextProviderAsync(
            AiProviderNames.Grok,
            "xAI Grok",
            "xAI Grok",
            system,
            user,
            apiKey,
            model,
            maxTokens,
            temperature,
            moduleName,
            ct);

    private static async Task<string> CallTextProviderAsync(
        string provider,
        string telemetryProviderLabel,
        string displayProviderName,
        string system,
        string user,
        string apiKey,
        string model,
        int maxTokens,
        double temperature,
        string moduleName,
        CancellationToken ct)
    {
        string normalizedModel = AiModelNormalizer.NormalizeForProvider(provider, model);
        var request = new AiGatewayChatRequest(
            Provider: provider,
            Model: normalizedModel,
            SystemPrompt: system,
            Messages: [new AiChatMessageDto("user", user)],
            Temperature: temperature,
            MaxTokens: maxTokens,
            ModuleName: moduleName,
            PromptTemplateVersion: "winforms-caller-v1");

        var result = await ExecuteCascadeWithTelemetryAsync(
            provider,
            telemetryProviderLabel,
            normalizedModel,
            apiKey,
            request,
            moduleName,
            ct);

        if (!result.Success)
        {
            return $"⚠️ {displayProviderName} API Hatası (HTTP {result.StatusCode}): {result.ErrorMessage}";
        }

        return !string.IsNullOrEmpty(result.Content)
            ? result.Content
            : $"⚠️ {displayProviderName} geçerli bir yanıt içeriği döndürmedi.";
    }

    private static async Task<AiCascadeExecutionResult> ExecuteCascadeWithTelemetryAsync(
        string provider,
        string telemetryProviderLabel,
        string normalizedModel,
        string apiKey,
        AiGatewayChatRequest request,
        string moduleName,
        CancellationToken ct)
    {
        var candidates = AiResilienceInvoker.BuildCandidates(provider, normalizedModel, apiKey?.Trim() ?? string.Empty);
        var sw = Stopwatch.StartNew();
        var result = await AiResilienceInvoker.SharedAppInvoker.ExecuteWithCascadeAsync(request, candidates, ct);
        sw.Stop();

        var effectiveProvider = string.Equals(result.Provider, provider, StringComparison.OrdinalIgnoreCase)
            ? telemetryProviderLabel
            : result.Provider;

        var costUsd = result.Success
            ? AiPriceCalculator.CalculateCostUsd(result.ResolvedModel, result.PromptTokens, result.CompletionTokens)
            : 0m;
        var costTry = AiPriceCalculator.CalculateCostTry(costUsd);

        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: request.PromptTemplateVersion,
            LatencyMs: sw.ElapsedMilliseconds,
            RepairIterations: request.RepairIterations,
            CostUsd: costUsd,
            CostTry: costTry,
            PromptTokens: result.PromptTokens,
            CompletionTokens: result.CompletionTokens,
            TotalTokens: result.TotalTokens,
            Provider: effectiveProvider,
            ResolvedModel: result.ResolvedModel,
            FallbackTriggered: result.FallbackTriggered,
            FallbackReason: result.FallbackReason,
            StatusCode: result.StatusCode);

        AiTokenUsageTrackerService.TrackGatewayTelemetry(
            moduleName,
            telemetry,
            result.Success,
            result.ErrorMessage);

        return result;
    }
}
