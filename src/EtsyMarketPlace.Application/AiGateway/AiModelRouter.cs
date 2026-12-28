namespace EtsyMarketPlace.Application.AiGateway;

using System;
using System.Collections.Generic;
using EtsyMarketPlace.Application.AdminOperations;

/// <summary>
/// Görev karmaşıklığına göre en uygun AI modelini ve sağlayıcıyı seçen merkezi yönlendirici.
/// Ayrıca AiGovernancePolicy kurallarına göre çoklu sağlayıcı kaskad zincirini oluşturur.
/// </summary>
public static class AiModelRouter
{
    public static AiTaskComplexity ClassifyTask(string? taskType)
    {
        return (taskType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "metadata_scan" or "tag_check" or "price_check" or "triage" => AiTaskComplexity.Simple,
            "vision_audit" or "seo_analysis" or "listing_optimize" or "funnel_analysis" => AiTaskComplexity.Standard,
            "root_cause" or "diagnostic_report" or "strategic_plan" or "what_if" or "store_doctor_chat" => AiTaskComplexity.Complex,
            _ => AiTaskComplexity.Standard
        };
    }

    public static AiRoutingDecision Route(
        AiTaskComplexity complexity,
        AiRoutingSettings settings,
        bool requiresVision = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        bool hasClaude = !string.IsNullOrWhiteSpace(settings.ClaudeApiKey);
        bool hasOpenAi = !string.IsNullOrWhiteSpace(settings.OpenAiApiKey);
        bool hasGemini = !string.IsNullOrWhiteSpace(settings.GeminiApiKey);
        bool hasDeepSeek = !string.IsNullOrWhiteSpace(settings.DeepSeekApiKey);
        bool hasGrok = !string.IsNullOrWhiteSpace(settings.GrokApiKey);
        bool hasEvren = !string.IsNullOrWhiteSpace(settings.EvrenApiKey);

        return complexity switch
        {
            AiTaskComplexity.Simple => RouteSimple(settings, hasClaude, hasOpenAi, hasGemini, hasDeepSeek, hasGrok, hasEvren),
            AiTaskComplexity.Standard => RouteStandard(settings, hasClaude, hasOpenAi, hasGemini, hasDeepSeek, hasGrok, hasEvren, requiresVision),
            AiTaskComplexity.Complex => RouteComplex(settings, hasClaude, hasOpenAi, hasGemini, hasDeepSeek, hasGrok, hasEvren, requiresVision),
            _ => RouteStandard(settings, hasClaude, hasOpenAi, hasGemini, hasDeepSeek, hasGrok, hasEvren, requiresVision)
        };
    }

    public static AiCascadePlan BuildCascadeChain(
        string? requestedProvider,
        string? requestedModel,
        AiGovernancePolicyDto? policy,
        AiRoutingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string initialProvider = ResolveInitialProvider(requestedProvider, settings, policy);

        if (string.Equals(initialProvider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            if (settings.StrictNeverOffline)
            {
                return new AiCascadePlan(
                    IsOfflineMode: false,
                    IsError: true,
                    ErrorStatusCode: 400,
                    ErrorMessage: "Canlı AI zorunlu modu aktif olduğu için Offline mod kullanılamaz.",
                    Candidates: Array.Empty<AiCascadeCandidate>());
            }

            return new AiCascadePlan(
                IsOfflineMode: true,
                IsError: false,
                ErrorStatusCode: 200,
                ErrorMessage: null,
                Candidates: Array.Empty<AiCascadeCandidate>());
        }

        var candidates = new List<AiCascadeCandidate>();
        var addedProviders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Primary provider + its model-level backup chain
        string primaryRequestedModel = !string.IsNullOrWhiteSpace(requestedModel)
            ? requestedModel.Trim()
            : (!string.IsNullOrWhiteSpace(settings.CustomModel)
                ? settings.CustomModel.Trim()
                : settings.GetModelForProvider(initialProvider));

        AppendProviderCandidates(candidates, addedProviders, initialProvider, primaryRequestedModel, settings);

        // 2. Cross-provider fallback chain when AutoFallbackOn429 is enabled (default true)
        bool autoFallback = policy?.AutoFallbackOn429 ?? true;
        if (autoFallback)
        {
            var policyFallback = AiProviderNames.NormalizeProviderName(policy?.FallbackProvider ?? AiProviderNames.DeepSeek);
            if (!string.IsNullOrWhiteSpace(policyFallback) &&
                !string.Equals(policyFallback, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase) &&
                !addedProviders.Contains(policyFallback))
            {
                AppendProviderCandidates(candidates, addedProviders, policyFallback, settings.GetModelForProvider(policyFallback), settings);
            }

            foreach (var provider in AiProviderNames.AllLiveProviders)
            {
                if (!addedProviders.Contains(provider))
                {
                    AppendProviderCandidates(candidates, addedProviders, provider, settings.GetModelForProvider(provider), settings);
                }
            }
        }

        if (candidates.Count == 0)
        {
            if (!settings.StrictNeverOffline && settings.AllowSilentOfflineFallback)
            {
                return new AiCascadePlan(
                    IsOfflineMode: true,
                    IsError: false,
                    ErrorStatusCode: 200,
                    ErrorMessage: null,
                    Candidates: Array.Empty<AiCascadeCandidate>());
            }

            return new AiCascadePlan(
                IsOfflineMode: false,
                IsError: true,
                ErrorStatusCode: 400,
                ErrorMessage: $"{initialProvider} için geçerli bir API anahtarı yapılandırılmamış. Lütfen AI Ayarları üzerinden anahtar ekleyin.",
                Candidates: Array.Empty<AiCascadeCandidate>());
        }

        return new AiCascadePlan(
            IsOfflineMode: false,
            IsError: false,
            ErrorStatusCode: 200,
            ErrorMessage: null,
            Candidates: candidates);
    }

    public static IReadOnlyList<string> GetModelBackupChain(string provider, string? primaryModel)
    {
        var normalizedProvider = AiProviderNames.NormalizeProviderName(provider);
        var normalizedPrimary = AiModelNormalizer.NormalizeForProvider(normalizedProvider, primaryModel);

        string[] backups = normalizedProvider switch
        {
            AiProviderNames.Gemini => ["gemini-2.5-flash", "gemini-2.0-flash", "gemini-1.5-flash", "gemini-1.5-pro"],
            AiProviderNames.OpenAI => ["gpt-4o-mini", "gpt-4o"],
            AiProviderNames.Claude => ["claude-3-5-haiku-20241022", "claude-3-5-sonnet-20241022"],
            AiProviderNames.DeepSeek => ["deepseek-chat"],
            AiProviderNames.Grok => ["grok-2-latest"],
            AiProviderNames.Evren => [],
            _ => []
        };

        var chain = new List<string> { normalizedPrimary };
        foreach (var backup in backups)
        {
            if (!chain.Contains(backup, StringComparer.OrdinalIgnoreCase))
            {
                chain.Add(backup);
            }
        }

        return chain;
    }

    private static string ResolveInitialProvider(
        string? requestedProvider,
        AiRoutingSettings settings,
        AiGovernancePolicyDto? policy)
    {
        if (!string.IsNullOrWhiteSpace(requestedProvider) &&
            !requestedProvider.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return AiProviderNames.NormalizeProviderName(requestedProvider);
        }

        if (!string.IsNullOrWhiteSpace(settings.Provider) &&
            !settings.Provider.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return AiProviderNames.NormalizeProviderName(settings.Provider);
        }

        var policyPrimary = AiProviderNames.NormalizeProviderName(policy?.PrimaryProvider);
        return string.IsNullOrWhiteSpace(policyPrimary) ? AiProviderNames.Gemini : policyPrimary;
    }

    private static void AppendProviderCandidates(
        List<AiCascadeCandidate> candidates,
        HashSet<string> addedProviders,
        string provider,
        string? primaryModel,
        AiRoutingSettings settings)
    {
        var normalizedProvider = AiProviderNames.NormalizeProviderName(provider);
        if (string.IsNullOrWhiteSpace(normalizedProvider) ||
            string.Equals(normalizedProvider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Strict per-provider key isolation: never reuse another provider's API key
        var apiKey = settings.GetApiKeyForProvider(normalizedProvider);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return;
        }

        addedProviders.Add(normalizedProvider);
        foreach (var model in GetModelBackupChain(normalizedProvider, primaryModel))
        {
            candidates.Add(new AiCascadeCandidate(normalizedProvider, model, apiKey));
        }
    }

    private static AiRoutingDecision RouteSimple(
        AiRoutingSettings s,
        bool hasClaude,
        bool hasOpenAi,
        bool hasGemini,
        bool hasDeepSeek,
        bool hasGrok,
        bool hasEvren)
    {
        if (hasGemini)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.Gemini,
                ModelId: "gemini-2.5-flash",
                VisionModelId: "gemini-2.5-flash",
                Tier: AiTaskComplexity.Simple,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        if (hasOpenAi)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.OpenAI,
                ModelId: "gpt-4o-mini",
                VisionModelId: "gpt-4o-mini",
                Tier: AiTaskComplexity.Simple,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        if (hasClaude)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.Claude,
                ModelId: "claude-3-5-haiku-20241022",
                VisionModelId: "claude-3-5-haiku-20241022",
                Tier: AiTaskComplexity.Simple,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "xml_tags",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        if (hasDeepSeek)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.DeepSeek,
                ModelId: "deepseek-chat",
                VisionModelId: "deepseek-chat",
                Tier: AiTaskComplexity.Simple,
                SupportsVision: false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        if (hasEvren)
        {
            var evrenModel = AiModelNormalizer.NormalizeEvrenModel(s.EvrenModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Evren,
                ModelId: evrenModel,
                VisionModelId: evrenModel,
                Tier: AiTaskComplexity.Simple,
                SupportsVision: false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        if (hasGrok)
        {
            var grokModel = AiModelNormalizer.NormalizeGrokModel(s.GrokModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Grok,
                ModelId: grokModel,
                VisionModelId: grokModel,
                Tier: AiTaskComplexity.Simple,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 400,
                Temperature: 0.3);
        }

        return BuildOfflineDecision(AiTaskComplexity.Simple);
    }

    private static AiRoutingDecision RouteStandard(
        AiRoutingSettings s,
        bool hasClaude,
        bool hasOpenAi,
        bool hasGemini,
        bool hasDeepSeek,
        bool hasGrok,
        bool hasEvren,
        bool requiresVision)
    {
        if (hasOpenAi)
        {
            string model = AiModelNormalizer.NormalizeOpenAiTextModel(s.OpenAiModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.OpenAI,
                ModelId: model.Contains("mini", StringComparison.OrdinalIgnoreCase) ? model : "gpt-4o-mini",
                VisionModelId: "gpt-4o",
                Tier: AiTaskComplexity.Standard,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        if (hasGemini)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.Gemini,
                ModelId: "gemini-2.5-flash",
                VisionModelId: "gemini-2.5-flash",
                Tier: AiTaskComplexity.Standard,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        if (hasClaude)
        {
            var claudeModel = AiModelNormalizer.NormalizeClaudeTextModel(s.ClaudeModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Claude,
                ModelId: claudeModel,
                VisionModelId: claudeModel,
                Tier: AiTaskComplexity.Standard,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "xml_tags",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        if (hasDeepSeek)
        {
            var dsModel = AiModelNormalizer.NormalizeDeepSeekModel(s.DeepSeekModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.DeepSeek,
                ModelId: dsModel,
                VisionModelId: dsModel,
                Tier: AiTaskComplexity.Standard,
                SupportsVision: !requiresVision && false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        if (hasGrok)
        {
            var grokModel = AiModelNormalizer.NormalizeGrokModel(s.GrokModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Grok,
                ModelId: grokModel,
                VisionModelId: grokModel,
                Tier: AiTaskComplexity.Standard,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        if (hasEvren)
        {
            var evrenModel = AiModelNormalizer.NormalizeEvrenModel(s.EvrenModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Evren,
                ModelId: evrenModel,
                VisionModelId: evrenModel,
                Tier: AiTaskComplexity.Standard,
                SupportsVision: false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 800,
                Temperature: 0.5);
        }

        return BuildOfflineDecision(AiTaskComplexity.Standard);
    }

    private static AiRoutingDecision RouteComplex(
        AiRoutingSettings s,
        bool hasClaude,
        bool hasOpenAi,
        bool hasGemini,
        bool hasDeepSeek,
        bool hasGrok,
        bool hasEvren,
        bool requiresVision)
    {
        if (hasClaude)
        {
            string model = AiModelNormalizer.NormalizeClaudeTextModel(s.ClaudeModel);
            if (model.Contains("haiku", StringComparison.OrdinalIgnoreCase))
            {
                model = "claude-3-7-sonnet-20250219";
            }

            return new AiRoutingDecision(
                Provider: AiProviderNames.Claude,
                ModelId: model,
                VisionModelId: model,
                Tier: AiTaskComplexity.Complex,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "xml_tags",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        if (hasOpenAi)
        {
            string model = AiModelNormalizer.NormalizeOpenAiTextModel(s.OpenAiModel);
            if (model.Contains("mini", StringComparison.OrdinalIgnoreCase))
            {
                model = "gpt-4o";
            }

            return new AiRoutingDecision(
                Provider: AiProviderNames.OpenAI,
                ModelId: model,
                VisionModelId: "gpt-4o",
                Tier: AiTaskComplexity.Complex,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        if (hasGemini)
        {
            return new AiRoutingDecision(
                Provider: AiProviderNames.Gemini,
                ModelId: "gemini-2.5-pro",
                VisionModelId: "gemini-2.5-pro",
                Tier: AiTaskComplexity.Complex,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        if (hasDeepSeek)
        {
            var dsModel = AiModelNormalizer.NormalizeDeepSeekModel(s.DeepSeekModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.DeepSeek,
                ModelId: dsModel,
                VisionModelId: dsModel,
                Tier: AiTaskComplexity.Complex,
                SupportsVision: false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        if (hasGrok)
        {
            var grokModel = AiModelNormalizer.NormalizeGrokModel(s.GrokModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Grok,
                ModelId: grokModel,
                VisionModelId: grokModel,
                Tier: AiTaskComplexity.Complex,
                SupportsVision: true,
                SupportsStructuredOutput: true,
                PromptStyleHint: "conversational",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        if (hasEvren)
        {
            var evrenModel = AiModelNormalizer.NormalizeEvrenModel(s.EvrenModel);
            return new AiRoutingDecision(
                Provider: AiProviderNames.Evren,
                ModelId: evrenModel,
                VisionModelId: evrenModel,
                Tier: AiTaskComplexity.Complex,
                SupportsVision: false,
                SupportsStructuredOutput: true,
                PromptStyleHint: "structured_markdown",
                MaxOutputTokens: 2000,
                Temperature: 0.6);
        }

        return BuildOfflineDecision(AiTaskComplexity.Complex);
    }

    private static AiRoutingDecision BuildOfflineDecision(AiTaskComplexity tier) => new(
        Provider: AiProviderNames.Offline,
        ModelId: "local-heuristic",
        VisionModelId: "local-heuristic",
        Tier: tier,
        SupportsVision: false,
        SupportsStructuredOutput: false,
        PromptStyleHint: "none",
        MaxOutputTokens: 0,
        Temperature: 0.0);
}
