namespace EtsyMarketPlace.Application.AiUsage;

using System;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.ListingOptimization;

public interface IAiUsageRecorder
{
    Task RecordAsync(
        string moduleName,
        LlmJsonResult result,
        string? note = null,
        CancellationToken cancellationToken = default);

    Task RecordGatewayTelemetryAsync(
        string moduleName,
        AiGatewayTelemetry telemetry,
        bool success,
        string? errorMessage = null,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        var llmResult = new LlmJsonResult(
            Success: success,
            Content: null,
            ErrorMessage: errorMessage,
            PromptTokens: telemetry.PromptTokens,
            CompletionTokens: telemetry.CompletionTokens,
            TotalTokens: telemetry.TotalTokens,
            Provider: telemetry.Provider,
            ResolvedModel: telemetry.ResolvedModel);

        return RecordAsync(moduleName, llmResult, note, cancellationToken);
    }
}

public sealed class AiUsageRecorderService : IAiUsageRecorder
{
    private readonly IAiUsageRepository _repository;

    public AiUsageRecorderService(IAiUsageRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task RecordAsync(
        string moduleName,
        LlmJsonResult result,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (result == null) return;

        var totalTokens = result.TotalTokens > 0
            ? result.TotalTokens
            : result.PromptTokens + result.CompletionTokens;

        var modelName = string.IsNullOrWhiteSpace(result.ResolvedModel) ? "unknown" : result.ResolvedModel;
        var provider = ResolveProviderLabel(result.Provider, modelName);
        var costUsd = AiPriceCalculator.CalculateCostUsd(modelName, result.PromptTokens, result.CompletionTokens);
        var costTry = Math.Round(costUsd * AiPriceCalculator.DefaultExchangeRateUsdTry, 4);

        var record = new AiUsageRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            ModuleName = string.IsNullOrWhiteSpace(moduleName) ? "AI Modülü" : moduleName.Trim(),
            Provider = provider,
            ModelName = modelName,
            PromptTokens = Math.Max(0, result.PromptTokens),
            CompletionTokens = Math.Max(0, result.CompletionTokens),
            TotalTokens = Math.Max(0, totalTokens),
            EstimatedCostUsd = costUsd,
            EstimatedCostTry = costTry,
            Status = result.Success ? "Başarılı" : "Hata",
            Note = string.IsNullOrWhiteSpace(note)
                ? (result.Success ? null : result.ErrorMessage)
                : note
        };

        try
        {
            await _repository.SaveUsageAsync(record, cancellationToken);
        }
        catch
        {
            // Best-effort telemetry: never fail the primary business workflow
        }
    }

    public async Task RecordGatewayTelemetryAsync(
        string moduleName,
        AiGatewayTelemetry telemetry,
        bool success,
        string? errorMessage = null,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (telemetry == null) return;

        var totalTokens = telemetry.TotalTokens > 0
            ? telemetry.TotalTokens
            : telemetry.PromptTokens + telemetry.CompletionTokens;

        var modelName = string.IsNullOrWhiteSpace(telemetry.ResolvedModel) ? "unknown" : telemetry.ResolvedModel;
        var provider = ResolveProviderLabel(telemetry.Provider, modelName);
        var costUsd = telemetry.CostUsd > 0m
            ? telemetry.CostUsd
            : AiPriceCalculator.CalculateCostUsd(modelName, telemetry.PromptTokens, telemetry.CompletionTokens);
        var costTry = telemetry.CostTry > 0m
            ? telemetry.CostTry
            : AiPriceCalculator.CalculateCostTry(costUsd);

        var status = ResolveGatewayStatus(telemetry, success, errorMessage);
        var safeNote = !string.IsNullOrWhiteSpace(note)
            ? AiResilienceInvoker.RedactSecrets(note)
            : (!success
                ? AiResilienceInvoker.RedactSecrets(errorMessage ?? string.Empty)
                : (telemetry.FallbackTriggered && !string.IsNullOrWhiteSpace(telemetry.FallbackReason)
                    ? $"Fallback: {AiResilienceInvoker.RedactSecrets(telemetry.FallbackReason)}"
                    : null));

        var record = new AiUsageRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            ModuleName = string.IsNullOrWhiteSpace(moduleName) ? "AI Gateway" : moduleName.Trim(),
            Provider = provider,
            ModelName = modelName,
            PromptTokens = Math.Max(0, telemetry.PromptTokens),
            CompletionTokens = Math.Max(0, telemetry.CompletionTokens),
            TotalTokens = Math.Max(0, totalTokens),
            EstimatedCostUsd = costUsd,
            EstimatedCostTry = costTry,
            Status = status,
            Note = string.IsNullOrWhiteSpace(safeNote) ? null : safeNote,
            PromptTemplateVersion = telemetry.PromptTemplateVersion ?? string.Empty,
            LatencyMs = Math.Max(0, telemetry.LatencyMs),
            RepairIterations = Math.Max(0, telemetry.RepairIterations)
        };

        try
        {
            await _repository.SaveUsageAsync(record, cancellationToken);
        }
        catch
        {
            // Best-effort telemetry: never fail the primary business workflow
        }
    }

    private static string ResolveGatewayStatus(AiGatewayTelemetry telemetry, bool success, string? errorMessage)
    {
        if (success)
            return "Başarılı";

        if (telemetry.IsBudgetExceeded ||
            (!string.IsNullOrWhiteSpace(errorMessage) &&
             errorMessage.Contains("bütçe", StringComparison.OrdinalIgnoreCase)))
        {
            return "429 Bütçe Limiti";
        }

        if (telemetry.StatusCode == 429)
            return "Hata (429)";

        if (telemetry.StatusCode > 0 && telemetry.StatusCode != 200)
            return $"Hata ({telemetry.StatusCode})";

        return "Hata (502)";
    }

    private static string ResolveProviderLabel(string? provider, string modelName)
    {
        if (!string.IsNullOrWhiteSpace(provider))
            return provider.Trim();

        var m = (modelName ?? string.Empty).ToLowerInvariant();
        if (m.Contains("evren") || m == "deepseek-v4.1-flash" || m.StartsWith("qwen3") || m.StartsWith("glm-5") || m.StartsWith("gemma-4")) return "Evren";
        if (m.Contains("deepseek")) return "DeepSeek";
        if (m.Contains("claude")) return "Claude";
        if (m.Contains("grok")) return "Grok";
        if (m.StartsWith("gpt-") || m.StartsWith("o1") || m.StartsWith("o3") || m.StartsWith("o4")) return "OpenAI";
        return "Google Gemini";
    }
}
