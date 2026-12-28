namespace SimilarProductsWinForms.Services;

using System;
using EtsyMarketPlace.Application.AiGateway;
using SimilarProductsWinForms.Models;
using AppAiModelRouter = EtsyMarketPlace.Application.AiGateway.AiModelRouter;

/// <summary>
/// Görev karmaşıklığına göre en uygun AI modelini ve provider'ı seçen akıllı yönlendirici.
/// EtsyMarketPlace.Application.AiGateway.AiModelRouter için ince WinForms adaptörü.
/// </summary>
internal sealed class AiModelRouter
{
    /// <summary>Görev karmaşıklık seviyesi.</summary>
    public enum TaskComplexity
    {
        /// <summary>Basit sınıflandırma, metadata tarama, hızlı triage.</summary>
        Simple,
        /// <summary>Standart görsel denetim, SEO analizi, listing optimizasyonu.</summary>
        Standard,
        /// <summary>Derin kök neden analizi, stratejik rapor, What-If simülasyonu.</summary>
        Complex
    }

    /// <summary>Yönlendirme sonucu — hangi provider, hangi model, hangi prompt stratejisi.</summary>
    public sealed record RoutingDecision(
        string Provider,
        string ModelId,
        string VisionModelId,
        TaskComplexity Tier,
        bool SupportsVision,
        bool SupportsStructuredOutput,
        string PromptStyleHint,
        int MaxOutputTokens,
        double Temperature);

    public static RoutingDecision Route(TaskComplexity complexity, AiOptimizationSettings settings, bool requiresVision = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var decision = AppAiModelRouter.Route(
            ToAppComplexity(complexity),
            ToRoutingSettings(settings),
            requiresVision);

        return new RoutingDecision(
            Provider: decision.Provider,
            ModelId: decision.ModelId,
            VisionModelId: decision.VisionModelId,
            Tier: FromAppComplexity(decision.Tier),
            SupportsVision: decision.SupportsVision,
            SupportsStructuredOutput: decision.SupportsStructuredOutput,
            PromptStyleHint: decision.PromptStyleHint,
            MaxOutputTokens: decision.MaxOutputTokens,
            Temperature: decision.Temperature);
    }

    public static TaskComplexity ClassifyTask(string taskType) =>
        FromAppComplexity(AppAiModelRouter.ClassifyTask(taskType));

    internal static AiRoutingSettings ToRoutingSettings(AiOptimizationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new AiRoutingSettings(
            Provider: settings.Provider ?? AiProviderNames.Offline,
            GeminiApiKey: settings.GeminiApiKey ?? string.Empty,
            OpenAiApiKey: settings.OpenAiApiKey ?? string.Empty,
            ClaudeApiKey: settings.ClaudeApiKey ?? string.Empty,
            DeepSeekApiKey: settings.DeepSeekApiKey ?? string.Empty,
            GrokApiKey: settings.GrokApiKey ?? string.Empty,
            EvrenApiKey: string.Empty,
            GeminiModel: settings.GeminiModel ?? "gemini-2.5-flash",
            OpenAiModel: settings.OpenAiModel ?? "gpt-4o",
            ClaudeModel: settings.ClaudeModel ?? "claude-3-7-sonnet-20250219",
            DeepSeekModel: settings.DeepSeekModel ?? "deepseek-reasoner",
            GrokModel: settings.GrokModel ?? "grok-3",
            EvrenModel: "deepseek-v4.1-flash",
            CustomModel: string.Empty,
            StrictNeverOffline: settings.StrictNeverOffline,
            AllowSilentOfflineFallback: settings.AllowSilentOfflineFallback);
    }

    private static AiTaskComplexity ToAppComplexity(TaskComplexity complexity) => complexity switch
    {
        TaskComplexity.Simple => AiTaskComplexity.Simple,
        TaskComplexity.Standard => AiTaskComplexity.Standard,
        TaskComplexity.Complex => AiTaskComplexity.Complex,
        _ => AiTaskComplexity.Standard
    };

    private static TaskComplexity FromAppComplexity(AiTaskComplexity complexity) => complexity switch
    {
        AiTaskComplexity.Simple => TaskComplexity.Simple,
        AiTaskComplexity.Standard => TaskComplexity.Standard,
        AiTaskComplexity.Complex => TaskComplexity.Complex,
        _ => TaskComplexity.Standard
    };
}
