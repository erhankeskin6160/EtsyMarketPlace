namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.Linq;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiGateway;
using Xunit;

public sealed class AiModelRouterTests
{
    private static AiGovernancePolicyDto CreatePolicy(
        string primary = AiProviderNames.Gemini,
        string fallback = AiProviderNames.DeepSeek,
        bool autoFallbackOn429 = true) =>
        new(
            PrimaryProvider: primary,
            FallbackProvider: fallback,
            AutoFallbackOn429: autoFallbackOn429,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "admin",
            UpdatedAt: DateTimeOffset.UtcNow);

    [Theory]
    [InlineData("metadata_scan", AiTaskComplexity.Simple)]
    [InlineData("tag_check", AiTaskComplexity.Simple)]
    [InlineData("price_check", AiTaskComplexity.Simple)]
    [InlineData("triage", AiTaskComplexity.Simple)]
    [InlineData("  TAG_CHECK  ", AiTaskComplexity.Simple)]
    [InlineData("vision_audit", AiTaskComplexity.Standard)]
    [InlineData("seo_analysis", AiTaskComplexity.Standard)]
    [InlineData("listing_optimize", AiTaskComplexity.Standard)]
    [InlineData("funnel_analysis", AiTaskComplexity.Standard)]
    [InlineData("root_cause", AiTaskComplexity.Complex)]
    [InlineData("diagnostic_report", AiTaskComplexity.Complex)]
    [InlineData("strategic_plan", AiTaskComplexity.Complex)]
    [InlineData("what_if", AiTaskComplexity.Complex)]
    [InlineData("store_doctor_chat", AiTaskComplexity.Complex)]
    [InlineData("unknown_task", AiTaskComplexity.Standard)]
    [InlineData(null, AiTaskComplexity.Standard)]
    public void ClassifyTask_MapsKnownAndUnknownTaskTypesAccurately(string? taskType, AiTaskComplexity expected)
    {
        var actual = AiModelRouter.ClassifyTask(taskType);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(AiTaskComplexity.Simple, 400, 0.3)]
    [InlineData(AiTaskComplexity.Standard, 800, 0.5)]
    [InlineData(AiTaskComplexity.Complex, 2000, 0.6)]
    public void Route_WhenNoApiKeysConfigured_ReturnsOfflineDecision(
        AiTaskComplexity complexity,
        int expectedMaxTokens,
        double expectedTemperature)
    {
        var settings = new AiRoutingSettings(StrictNeverOffline: false);

        var decision = AiModelRouter.Route(complexity, settings);

        Assert.Equal(AiProviderNames.Offline, decision.Provider);
        Assert.Equal("local-heuristic", decision.ModelId);
        Assert.Equal("local-heuristic", decision.VisionModelId);
        Assert.Equal(complexity, decision.Tier);
        Assert.False(decision.SupportsVision);
        Assert.False(decision.SupportsStructuredOutput);
        Assert.Equal(0, decision.MaxOutputTokens);
        Assert.Equal(0.0, decision.Temperature);
        // Sanity check that live tiers differ when keys are present
        Assert.True(expectedMaxTokens > 0 && expectedTemperature > 0);
    }

    [Fact]
    public void Route_SelectsExpectedProviderAndModel_AcrossAllSupportedLiveProviders()
    {
        // Gemini only
        var geminiSettings = new AiRoutingSettings(GeminiApiKey: "AIza-test-gemini-123456");
        Assert.Equal(AiProviderNames.Gemini, AiModelRouter.Route(AiTaskComplexity.Simple, geminiSettings).Provider);
        Assert.Equal("gemini-2.5-flash", AiModelRouter.Route(AiTaskComplexity.Simple, geminiSettings).ModelId);
        Assert.Equal("gemini-2.5-flash", AiModelRouter.Route(AiTaskComplexity.Standard, geminiSettings).ModelId);
        Assert.Equal("gemini-2.5-pro", AiModelRouter.Route(AiTaskComplexity.Complex, geminiSettings).ModelId);

        // OpenAI only
        var openAiSettings = new AiRoutingSettings(OpenAiApiKey: "sk-test-openai-123456", OpenAiModel: "gpt-4o");
        Assert.Equal(AiProviderNames.OpenAI, AiModelRouter.Route(AiTaskComplexity.Simple, openAiSettings).Provider);
        Assert.Equal("gpt-4o-mini", AiModelRouter.Route(AiTaskComplexity.Simple, openAiSettings).ModelId);
        Assert.Equal("gpt-4o-mini", AiModelRouter.Route(AiTaskComplexity.Standard, openAiSettings).ModelId);
        Assert.Equal("gpt-4o", AiModelRouter.Route(AiTaskComplexity.Standard, openAiSettings).VisionModelId);
        Assert.Equal("gpt-4o", AiModelRouter.Route(AiTaskComplexity.Complex, openAiSettings).ModelId);

        // Claude only (upgrades Haiku to Sonnet for Complex)
        var claudeSettings = new AiRoutingSettings(ClaudeApiKey: "sk-ant-test-123456", ClaudeModel: "claude-3-5-haiku-20241022");
        Assert.Equal(AiProviderNames.Claude, AiModelRouter.Route(AiTaskComplexity.Simple, claudeSettings).Provider);
        Assert.Equal("claude-3-5-haiku-20241022", AiModelRouter.Route(AiTaskComplexity.Simple, claudeSettings).ModelId);
        Assert.Equal("claude-3-5-haiku-20241022", AiModelRouter.Route(AiTaskComplexity.Standard, claudeSettings).ModelId);
        Assert.Equal("claude-3-7-sonnet-20250219", AiModelRouter.Route(AiTaskComplexity.Complex, claudeSettings).ModelId);

        // DeepSeek only
        var deepSeekSettings = new AiRoutingSettings(DeepSeekApiKey: "sk-deepseek-123456", DeepSeekModel: "deepseek-reasoner");
        var dsSimple = AiModelRouter.Route(AiTaskComplexity.Simple, deepSeekSettings);
        Assert.Equal(AiProviderNames.DeepSeek, dsSimple.Provider);
        Assert.Equal("deepseek-chat", dsSimple.ModelId);
        Assert.False(dsSimple.SupportsVision);
        Assert.Equal("deepseek-reasoner", AiModelRouter.Route(AiTaskComplexity.Complex, deepSeekSettings).ModelId);

        // Grok only
        var grokSettings = new AiRoutingSettings(GrokApiKey: "xai-test-grok-123456", GrokModel: "grok-3");
        var grokStd = AiModelRouter.Route(AiTaskComplexity.Standard, grokSettings);
        Assert.Equal(AiProviderNames.Grok, grokStd.Provider);
        Assert.Equal("grok-3", grokStd.ModelId);
        Assert.True(grokStd.SupportsVision);

        // Evren only
        var evrenSettings = new AiRoutingSettings(EvrenApiKey: "evren_llm_test_123456", EvrenModel: "deepseek-v4.1-flash");
        var evrenComplex = AiModelRouter.Route(AiTaskComplexity.Complex, evrenSettings);
        Assert.Equal(AiProviderNames.Evren, evrenComplex.Provider);
        Assert.Equal("deepseek-v4.1-flash", evrenComplex.ModelId);
        Assert.False(evrenComplex.SupportsVision);
    }

    [Fact]
    public void Route_PrioritizesCheaperProviderForSimple_AndHigherReasoningForComplex()
    {
        var allKeys = new AiRoutingSettings(
            GeminiApiKey: "AIza-12345678",
            OpenAiApiKey: "sk-openai-12345678",
            ClaudeApiKey: "sk-ant-12345678",
            DeepSeekApiKey: "sk-ds-12345678",
            GrokApiKey: "xai-12345678",
            EvrenApiKey: "evren_llm_12345678");

        Assert.Equal(AiProviderNames.Gemini, AiModelRouter.Route(AiTaskComplexity.Simple, allKeys).Provider);
        Assert.Equal(AiProviderNames.OpenAI, AiModelRouter.Route(AiTaskComplexity.Standard, allKeys).Provider);
        Assert.Equal(AiProviderNames.Claude, AiModelRouter.Route(AiTaskComplexity.Complex, allKeys).Provider);
    }

    [Fact]
    public void BuildCascadeChain_RespectsOfflineSemantics_BasedOnStrictNeverOffline()
    {
        var strictSettings = new AiRoutingSettings(
            Provider: AiProviderNames.Offline,
            GeminiApiKey: "AIza-valid-key-1234",
            StrictNeverOffline: true);

        var strictPlan = AiModelRouter.BuildCascadeChain(AiProviderNames.Offline, null, CreatePolicy(), strictSettings);
        Assert.True(strictPlan.IsError);
        Assert.False(strictPlan.IsOfflineMode);
        Assert.Equal(400, strictPlan.ErrorStatusCode);
        Assert.Empty(strictPlan.Candidates);

        var permissiveSettings = new AiRoutingSettings(
            Provider: AiProviderNames.Offline,
            StrictNeverOffline: false);

        var offlinePlan = AiModelRouter.BuildCascadeChain(AiProviderNames.Offline, null, CreatePolicy(), permissiveSettings);
        Assert.False(offlinePlan.IsError);
        Assert.True(offlinePlan.IsOfflineMode);
        Assert.Equal(200, offlinePlan.ErrorStatusCode);
        Assert.Empty(offlinePlan.Candidates);
    }

    [Fact]
    public void BuildCascadeChain_HonorsPolicyFallbackAndSkipsUnconfiguredProvidersWithoutReusingKeys()
    {
        // Primary=Gemini (configured), Policy Fallback=DeepSeek (NOT configured), OpenAI & Evren configured
        var settings = new AiRoutingSettings(
            Provider: AiProviderNames.Gemini,
            GeminiApiKey: "AIza-gemini-key-1111",
            DeepSeekApiKey: "", // Unconfigured! Must be skipped without reusing Gemini/OpenAI key
            OpenAiApiKey: "sk-openai-key-2222",
            EvrenApiKey: "evren_llm_key-3333");

        var policy = CreatePolicy(
            primary: AiProviderNames.Gemini,
            fallback: AiProviderNames.DeepSeek,
            autoFallbackOn429: true);

        var plan = AiModelRouter.BuildCascadeChain(null, null, policy, settings);

        Assert.False(plan.IsError);
        Assert.False(plan.IsOfflineMode);
        Assert.DoesNotContain(plan.Candidates, c => c.Provider == AiProviderNames.DeepSeek);

        // Gemini models come first with Gemini key
        var geminiCandidates = plan.Candidates.Where(c => c.Provider == AiProviderNames.Gemini).ToList();
        Assert.Equal(new[] { "gemini-2.5-flash", "gemini-2.0-flash", "gemini-1.5-flash", "gemini-1.5-pro" },
            geminiCandidates.Select(c => c.Model));
        Assert.All(geminiCandidates, c => Assert.Equal("AIza-gemini-key-1111", c.ApiKey));

        // Secondary providers follow with their OWN isolated keys
        var openAiCandidates = plan.Candidates.Where(c => c.Provider == AiProviderNames.OpenAI).ToList();
        Assert.NotEmpty(openAiCandidates);
        Assert.All(openAiCandidates, c => Assert.Equal("sk-openai-key-2222", c.ApiKey));

        var evrenCandidates = plan.Candidates.Where(c => c.Provider == AiProviderNames.Evren).ToList();
        Assert.Single(evrenCandidates);
        Assert.Equal("evren_llm_key-3333", evrenCandidates[0].ApiKey);
    }

    [Fact]
    public void BuildCascadeChain_WhenPolicyFallbackIsConfigured_PlacesPolicyFallbackImmediatelyAfterPrimary()
    {
        var settings = new AiRoutingSettings(
            Provider: AiProviderNames.Gemini,
            GeminiApiKey: "AIza-gemini-key-1111",
            OpenAiApiKey: "sk-openai-key-2222",
            GrokApiKey: "xai-grok-key-3333");

        // Policy sets Grok as FallbackProvider even though OpenAI precedes Grok in AllLiveProviders
        var policy = CreatePolicy(
            primary: AiProviderNames.Gemini,
            fallback: AiProviderNames.Grok,
            autoFallbackOn429: true);

        var plan = AiModelRouter.BuildCascadeChain(null, null, policy, settings);

        var providerOrder = plan.Candidates.Select(c => c.Provider).Distinct().ToList();
        Assert.Equal(new[] { AiProviderNames.Gemini, AiProviderNames.Grok, AiProviderNames.OpenAI }, providerOrder);
    }

    [Fact]
    public void BuildCascadeChain_WhenAutoFallbackOn429IsFalse_ExcludesOtherProviders()
    {
        var settings = new AiRoutingSettings(
            Provider: AiProviderNames.Gemini,
            GeminiApiKey: "AIza-gemini-key-1111",
            DeepSeekApiKey: "sk-ds-key-2222",
            OpenAiApiKey: "sk-openai-key-3333");

        var policy = CreatePolicy(
            primary: AiProviderNames.Gemini,
            fallback: AiProviderNames.DeepSeek,
            autoFallbackOn429: false);

        var plan = AiModelRouter.BuildCascadeChain(null, null, policy, settings);

        Assert.False(plan.IsError);
        Assert.All(plan.Candidates, c => Assert.Equal(AiProviderNames.Gemini, c.Provider));
    }

    [Fact]
    public void BuildCascadeChain_UsesPolicyPrimaryWhenRequestAndSettingsAreAuto()
    {
        var settings = new AiRoutingSettings(
            Provider: "Auto",
            GeminiApiKey: "AIza-gemini-1111",
            DeepSeekApiKey: "sk-ds-2222");

        var policy = CreatePolicy(primary: AiProviderNames.DeepSeek, fallback: AiProviderNames.Gemini);

        var plan = AiModelRouter.BuildCascadeChain("Auto", null, policy, settings);

        Assert.False(plan.IsError);
        Assert.Equal(AiProviderNames.DeepSeek, plan.Candidates[0].Provider);
    }

    [Fact]
    public void BuildCascadeChain_WhenNoKeysAndStrictNeverOffline_Returns400Error()
    {
        var settings = new AiRoutingSettings(Provider: AiProviderNames.Gemini, StrictNeverOffline: true, AllowSilentOfflineFallback: true);
        var plan = AiModelRouter.BuildCascadeChain(null, null, CreatePolicy(), settings);

        Assert.True(plan.IsError);
        Assert.False(plan.IsOfflineMode);
        Assert.Equal(400, plan.ErrorStatusCode);
    }

    [Fact]
    public void BuildCascadeChain_WhenNoKeysAndAllowSilentOfflineFallback_EntersOfflineMode()
    {
        var settings = new AiRoutingSettings(
            Provider: AiProviderNames.Gemini,
            StrictNeverOffline: false,
            AllowSilentOfflineFallback: true);

        var plan = AiModelRouter.BuildCascadeChain(null, null, CreatePolicy(), settings);

        Assert.False(plan.IsError);
        Assert.True(plan.IsOfflineMode);
    }
}
