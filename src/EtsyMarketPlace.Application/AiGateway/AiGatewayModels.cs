namespace EtsyMarketPlace.Application.AiGateway;

using System;
using System.Collections.Generic;
using System.Text.Json;

public static class AiProviderNames
{
    public const string Gemini = "Gemini";
    public const string OpenAI = "OpenAI";
    public const string Claude = "Claude";
    public const string DeepSeek = "DeepSeek";
    public const string Grok = "Grok";
    public const string Evren = "Evren";
    public const string Offline = "Offline";

    public static readonly IReadOnlyList<string> AllLiveProviders =
    [
        Gemini,
        DeepSeek,
        OpenAI,
        Claude,
        Grok,
        Evren
    ];

    public static string NormalizeProviderName(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return string.Empty;

        var p = provider.Trim();
        if (p.Equals("Gemini", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("gemini", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("google", StringComparison.OrdinalIgnoreCase))
            return Gemini;

        if (p.Equals("OpenAI", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("openai", StringComparison.OrdinalIgnoreCase))
            return OpenAI;

        if (p.Equals("Claude", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("claude", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("anthropic", StringComparison.OrdinalIgnoreCase))
            return Claude;

        if (p.Equals("DeepSeek", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("deepseek", StringComparison.OrdinalIgnoreCase))
            return DeepSeek;

        if (p.Equals("Grok", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("grok", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("xai", StringComparison.OrdinalIgnoreCase))
            return Grok;

        if (p.Equals("Evren", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("evren", StringComparison.OrdinalIgnoreCase))
            return Evren;

        if (p.Equals("Offline", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("offline", StringComparison.OrdinalIgnoreCase))
            return Offline;

        return p;
    }
}

public enum AiTaskComplexity
{
    Simple,
    Standard,
    Complex
}

public sealed record AiRoutingSettings(
    string Provider = AiProviderNames.Gemini,
    string GeminiApiKey = "",
    string OpenAiApiKey = "",
    string ClaudeApiKey = "",
    string DeepSeekApiKey = "",
    string GrokApiKey = "",
    string EvrenApiKey = "",
    string GeminiModel = "gemini-2.5-flash",
    string OpenAiModel = "gpt-4o",
    string ClaudeModel = "claude-3-7-sonnet-20250219",
    string DeepSeekModel = "deepseek-reasoner",
    string GrokModel = "grok-3",
    string EvrenModel = "deepseek-v4.1-flash",
    string CustomModel = "",
    bool StrictNeverOffline = true,
    bool AllowSilentOfflineFallback = false)
{
    public string GetApiKeyForProvider(string? provider)
    {
        return AiProviderNames.NormalizeProviderName(provider) switch
        {
            AiProviderNames.Gemini => GeminiApiKey?.Trim() ?? string.Empty,
            AiProviderNames.OpenAI => OpenAiApiKey?.Trim() ?? string.Empty,
            AiProviderNames.Claude => ClaudeApiKey?.Trim() ?? string.Empty,
            AiProviderNames.DeepSeek => DeepSeekApiKey?.Trim() ?? string.Empty,
            AiProviderNames.Grok => GrokApiKey?.Trim() ?? string.Empty,
            AiProviderNames.Evren => EvrenApiKey?.Trim() ?? string.Empty,
            _ => string.Empty
        };
    }

    public string GetModelForProvider(string? provider)
    {
        return AiProviderNames.NormalizeProviderName(provider) switch
        {
            AiProviderNames.Gemini => string.IsNullOrWhiteSpace(GeminiModel) ? "gemini-2.5-flash" : GeminiModel.Trim(),
            AiProviderNames.OpenAI => string.IsNullOrWhiteSpace(OpenAiModel) ? "gpt-4o" : OpenAiModel.Trim(),
            AiProviderNames.Claude => string.IsNullOrWhiteSpace(ClaudeModel) ? "claude-3-7-sonnet-20250219" : ClaudeModel.Trim(),
            AiProviderNames.DeepSeek => string.IsNullOrWhiteSpace(DeepSeekModel) ? "deepseek-reasoner" : DeepSeekModel.Trim(),
            AiProviderNames.Grok => string.IsNullOrWhiteSpace(GrokModel) ? "grok-3" : GrokModel.Trim(),
            AiProviderNames.Evren => string.IsNullOrWhiteSpace(EvrenModel) ? "deepseek-v4.1-flash" : EvrenModel.Trim(),
            AiProviderNames.Offline => "local-heuristic",
            _ => string.IsNullOrWhiteSpace(CustomModel) ? "gemini-2.5-flash" : CustomModel.Trim()
        };
    }

    public static AiRoutingSettings FromJson(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
            return new AiRoutingSettings();

        try
        {
            using var doc = JsonDocument.Parse(settingsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new AiRoutingSettings();

            var root = doc.RootElement;
            return new AiRoutingSettings(
                Provider: ReadString(root, "provider", "Provider") ?? AiProviderNames.Gemini,
                GeminiApiKey: ReadString(root, "geminiApiKey", "GeminiApiKey") ?? string.Empty,
                OpenAiApiKey: ReadString(root, "openAiApiKey", "OpenAiApiKey") ?? string.Empty,
                ClaudeApiKey: ReadString(root, "claudeApiKey", "ClaudeApiKey") ?? string.Empty,
                DeepSeekApiKey: ReadString(root, "deepSeekApiKey", "DeepSeekApiKey") ?? string.Empty,
                GrokApiKey: ReadString(root, "grokApiKey", "GrokApiKey") ?? string.Empty,
                EvrenApiKey: ReadString(root, "evrenApiKey", "EvrenApiKey") ?? string.Empty,
                GeminiModel: ReadString(root, "geminiModel", "GeminiModel") ?? "gemini-2.5-flash",
                OpenAiModel: ReadString(root, "openAiModel", "OpenAiModel") ?? "gpt-4o",
                ClaudeModel: ReadString(root, "claudeModel", "ClaudeModel") ?? "claude-3-7-sonnet-20250219",
                DeepSeekModel: ReadString(root, "deepSeekModel", "DeepSeekModel") ?? "deepseek-reasoner",
                GrokModel: ReadString(root, "grokModel", "GrokModel") ?? "grok-3",
                EvrenModel: ReadString(root, "evrenModel", "EvrenModel") ?? "deepseek-v4.1-flash",
                CustomModel: ReadString(root, "customModel", "CustomModel") ?? string.Empty,
                StrictNeverOffline: ReadBool(root, "strictNeverOffline", "StrictNeverOffline") ?? true,
                AllowSilentOfflineFallback: ReadBool(root, "allowSilentOfflineFallback", "AllowSilentOfflineFallback") ?? false);
        }
        catch
        {
            return new AiRoutingSettings();
        }
    }

    private static string? ReadString(JsonElement root, string camelName, string pascalName)
    {
        if (root.TryGetProperty(camelName, out var el) && el.ValueKind == JsonValueKind.String)
            return el.GetString();
        if (root.TryGetProperty(pascalName, out var el2) && el2.ValueKind == JsonValueKind.String)
            return el2.GetString();
        return null;
    }

    private static bool? ReadBool(JsonElement root, string camelName, string pascalName)
    {
        if (root.TryGetProperty(camelName, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False))
            return el.GetBoolean();
        if (root.TryGetProperty(pascalName, out var el2) && (el2.ValueKind == JsonValueKind.True || el2.ValueKind == JsonValueKind.False))
            return el2.GetBoolean();
        return null;
    }
}

public sealed record AiRoutingDecision(
    string Provider,
    string ModelId,
    string VisionModelId,
    AiTaskComplexity Tier,
    bool SupportsVision,
    bool SupportsStructuredOutput,
    string PromptStyleHint,
    int MaxOutputTokens,
    double Temperature);

public sealed record AiCascadeCandidate(
    string Provider,
    string Model,
    string ApiKey);

public sealed record AiCascadePlan(
    bool IsOfflineMode,
    bool IsError,
    int ErrorStatusCode,
    string? ErrorMessage,
    IReadOnlyList<AiCascadeCandidate> Candidates);

public sealed record AiAttachmentDto(
    string Name,
    string Type,
    string MimeType,
    string? DataUrl = null,
    string? ExtractedText = null);

public sealed record AiChatMessageDto(
    string Role,
    string Content,
    IReadOnlyList<AiAttachmentDto>? Attachments = null);

public sealed record AiToolDefinitionDto(
    string Name,
    string Description,
    JsonElement Parameters);

public sealed record AiToolCallDto(
    string Id,
    string Name,
    JsonElement Arguments);

public sealed record AiGatewayChatRequest(
    string? Provider = null,
    string? Model = null,
    string? SystemPrompt = null,
    IReadOnlyList<AiChatMessageDto>? Messages = null,
    double? Temperature = null,
    int? MaxTokens = null,
    bool JsonMode = false,
    string ModuleName = "AI Gateway",
    string PromptTemplateVersion = "v1.0",
    int RepairIterations = 0,
    string? ShopId = null,
    string? TaskType = null,
    bool RequiresVision = false,
    IReadOnlyList<AiToolDefinitionDto>? Tools = null);

public sealed record AiGatewayTelemetry(
    string PromptTemplateVersion,
    long LatencyMs,
    int RepairIterations,
    decimal CostUsd,
    decimal CostTry,
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens,
    string Provider,
    string ResolvedModel,
    bool FallbackTriggered,
    string? FallbackReason = null,
    int StatusCode = 200,
    bool IsBudgetExceeded = false);

public sealed record AiGatewayChatResponse(
    bool Success,
    string? Content,
    string? ReasoningContent,
    string? ErrorMessage,
    int StatusCode,
    string Provider,
    string ResolvedModel,
    IReadOnlyList<AiToolCallDto>? ToolCalls,
    AiGatewayTelemetry Telemetry,
    bool IsBudgetWarning = false,
    bool IsBudgetExceeded = false);

public sealed record AiStreamPreFlightResult(
    bool Allowed,
    int StatusCode,
    string? ErrorMessage,
    bool IsBudgetWarning = false,
    bool IsBudgetExceeded = false,
    bool IsOfflineMode = false);

public sealed record AiGatewayStreamEvent(
    string EventType,
    string? Delta = null,
    string? ReasoningDelta = null,
    string? Provider = null,
    string? Model = null,
    string? FromProvider = null,
    string? FromModel = null,
    string? Reason = null,
    AiToolCallDto? ToolCall = null,
    AiGatewayTelemetry? Telemetry = null,
    bool IsBudgetWarning = false,
    string? ErrorMessage = null,
    int? StatusCode = null);

public sealed record AiProviderCompletionRequest(
    string Provider,
    string Model,
    string ApiKey,
    string? SystemPrompt,
    IReadOnlyList<AiChatMessageDto> Messages,
    double? Temperature = null,
    int? MaxTokens = null,
    bool JsonMode = false,
    IReadOnlyList<AiToolDefinitionDto>? Tools = null);

public sealed record AiProviderCompletionResult(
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
    IReadOnlyList<AiToolCallDto>? ToolCalls = null);

public sealed record AiProviderStreamChunk(
    bool Success,
    string? Delta = null,
    string? ReasoningDelta = null,
    IReadOnlyList<AiToolCallDto>? ToolCalls = null,
    bool IsCompleted = false,
    int PromptTokens = 0,
    int CompletionTokens = 0,
    int TotalTokens = 0,
    string? ErrorMessage = null,
    int StatusCode = 200);

public sealed record AiProviderTestRequest(
    string Provider,
    string? ApiKey = null,
    string? Model = null,
    string? ShopId = null);

public sealed record AiProviderTestResponse(
    bool Success,
    long LatencyMs,
    string Message,
    string Provider,
    string ResolvedModel,
    IReadOnlyList<string> AvailableModels);

public enum AiPromptChainMode
{
    Vision,
    Diagnostic
}

public sealed record AiPromptChainRequest(
    AiPromptChainMode Mode,
    string? ListingTitle = null,
    IReadOnlyList<string>? ImageUrls = null,
    string? ShopContextJson = null,
    string? Provider = null,
    string? Model = null,
    string? ShopId = null,
    string ModuleName = "Prompt Chain");

public sealed record PromptChainResult(
    string ObserveOutput,
    string ExtractOutput,
    string InterpretOutput,
    string VerifyOutput,
    string FinalDiagnostic,
    int TotalTokensUsed,
    TimeSpan TotalDuration,
    string ModelUsed,
    string PromptTemplateVersion = "chain-v1.0",
    long LatencyMs = 0,
    int RepairIterations = 0,
    decimal CostUsd = 0m,
    string Provider = "",
    decimal CostTry = 0m);
