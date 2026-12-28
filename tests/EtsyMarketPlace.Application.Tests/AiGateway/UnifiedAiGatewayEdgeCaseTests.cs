namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using Xunit;

public sealed class UnifiedAiGatewayEdgeCaseTests
{
    private sealed class StubSettingsResolver(string json) : IUserAiSettingsResolver
    {
        public Task<string?> GetEffectiveAiSettingsJsonAsync(string? shopId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(json);
    }

    private sealed class StubPolicyStore(AiGovernancePolicyDto policy) : IAiGovernancePolicyStore
    {
        public Task<AiGovernancePolicyDto> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(policy);

        public Task<AiGovernancePolicyDto> SaveAsync(SaveAiGovernancePolicyDto payload, string updatedBy, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingUsageRepository : IAiUsageRepository
    {
        public List<AiUsageRecord> Records { get; } = new();
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AiUsageRecord> SaveUsageAsync(AiUsageRecord record, CancellationToken cancellationToken = default)
        {
            Records.Add(record);
            return Task.FromResult(record);
        }
        public Task<IReadOnlyList<AiUsageRecord>> GetHistoryAsync(string? providerFilter = null, DateTimeOffset? since = null, int limit = 300, DateTimeOffset? until = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AiUsageRecord>>(Records);
        public Task<AiUsageSummaryStats> GetSummaryStatsAsync(string? providerFilter = null, DateTimeOffset? since = null, DateTimeOffset? until = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiUsageSummaryStats());
        public Task<string?> GetCachedPayloadAsync(string provider, string cacheKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
        public Task SaveCachedPayloadAsync(string provider, string cacheKey, string category, string payloadJson, bool isFinalized, DateTimeOffset? expiresAt = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task<IReadOnlyDictionary<string, string>> GetFinalizedDailyItemsAsync(string provider, string category, DateTimeOffset since, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
        public Task InvalidateCacheAsync(string? provider = null, string? cacheKey = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingProviderClient : IAiProviderClient
    {
        public List<AiProviderCompletionRequest> CompleteRequests { get; } = new();
        public List<AiProviderCompletionRequest> StreamRequests { get; } = new();
        public Func<AiProviderCompletionRequest, AiProviderCompletionResult>? CompleteHandler { get; set; }
        public Func<AiProviderCompletionRequest, IAsyncEnumerable<AiProviderStreamChunk>>? StreamHandler { get; set; }

        public Task<AiProviderCompletionResult> CompleteAsync(AiProviderCompletionRequest request, CancellationToken cancellationToken = default)
        {
            CompleteRequests.Add(request);
            return Task.FromResult(CompleteHandler!(request));
        }

        public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
            AiProviderCompletionRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            StreamRequests.Add(request);
            await foreach (var c in StreamHandler!(request).WithCancellation(cancellationToken))
            {
                yield return c;
            }
        }

        public Task<AiProviderTestResponse> TestConnectionAsync(string provider, string apiKey, string? model = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static async IAsyncEnumerable<AiProviderStreamChunk> Chunks(params AiProviderStreamChunk[] items)
    {
        foreach (var item in items)
        {
            yield return item;
            await Task.Yield();
        }
    }

    private static UnifiedAiGatewayService CreateService(
        RecordingProviderClient providerClient,
        RecordingUsageRepository usageRepo,
        AiGovernancePolicyDto policy,
        string settingsJson)
    {
        var invoker = new AiResilienceInvoker(providerClient, (_, _) => Task.CompletedTask);
        var recorder = new AiUsageRecorderService(usageRepo);
        return new UnifiedAiGatewayService(
            providerClient,
            new StubSettingsResolver(settingsJson),
            new StubPolicyStore(policy),
            usageRepo,
            recorder,
            invoker);
    }

    [Fact]
    public async Task AutoFallbackOn429False_DoesNotCascadeToFallbackProvider_InCompleteOrStream()
    {
        var settingsJson = """
            {"provider":"Gemini","geminiApiKey":"AIza-primary-1234","deepSeekApiKey":"sk-fallback-5678","strictNeverOffline":true}
            """;
        var policy = new AiGovernancePolicyDto(
            PrimaryProvider: AiProviderNames.Gemini,
            FallbackProvider: AiProviderNames.DeepSeek,
            AutoFallbackOn429: false,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "admin",
            UpdatedAt: DateTimeOffset.UtcNow);

        var providerClient = new RecordingProviderClient
        {
            CompleteHandler = req => new AiProviderCompletionResult(false, null, null, "Rate limited", 429, req.Provider, req.Model, 0, 0, 0),
            StreamHandler = _ => Chunks(new AiProviderStreamChunk(false, ErrorMessage: "Overloaded", StatusCode: 503))
        };
        var usageRepo = new RecordingUsageRepository();
        var sut = CreateService(providerClient, usageRepo, policy, settingsJson);

        var req = new AiGatewayChatRequest(
            Provider: AiProviderNames.Gemini,
            Model: "gemini-2.5-flash",
            Messages: [new AiChatMessageDto("user", "Test")]);

        var chatRes = await sut.CompleteChatAsync(req);
        Assert.False(chatRes.Success);
        Assert.Equal(429, chatRes.StatusCode);
        Assert.All(providerClient.CompleteRequests, r => Assert.Equal(AiProviderNames.Gemini, r.Provider));
        Assert.DoesNotContain(providerClient.CompleteRequests, r => r.Provider == AiProviderNames.DeepSeek);

        var streamEvents = new List<AiGatewayStreamEvent>();
        await foreach (var ev in sut.StreamChatAsync(req))
        {
            streamEvents.Add(ev);
        }

        var errEv = Assert.Single(streamEvents);
        Assert.Equal("error", errEv.EventType);
        Assert.Equal(503, errEv.StatusCode);
        Assert.All(providerClient.StreamRequests, r => Assert.Equal(AiProviderNames.Gemini, r.Provider));
        Assert.DoesNotContain(providerClient.StreamRequests, r => r.Provider == AiProviderNames.DeepSeek);
    }

    [Fact]
    public async Task FallbackProviderWithoutKey_SkipsUnconfiguredFallbackAndCascadesToNextConfiguredProviderWithIsolatedKey()
    {
        var settingsJson = """
            {"provider":"Gemini","geminiApiKey":"AIza-gemini-only-1111","deepSeekApiKey":"","openAiApiKey":"sk-proj-openai-only-2222","strictNeverOffline":true}
            """;
        var policy = new AiGovernancePolicyDto(
            PrimaryProvider: AiProviderNames.Gemini,
            FallbackProvider: AiProviderNames.DeepSeek,
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "admin",
            UpdatedAt: DateTimeOffset.UtcNow);

        var providerClient = new RecordingProviderClient
        {
            StreamHandler = req =>
            {
                if (req.Provider == AiProviderNames.Gemini)
                {
                    return Chunks(new AiProviderStreamChunk(false, ErrorMessage: "High demand", StatusCode: 503));
                }

                return Chunks(
                    new AiProviderStreamChunk(true, Delta: "OpenAI fallback OK"),
                    new AiProviderStreamChunk(true, IsCompleted: true, PromptTokens: 100, CompletionTokens: 40, TotalTokens: 140));
            }
        };
        var usageRepo = new RecordingUsageRepository();
        var sut = CreateService(providerClient, usageRepo, policy, settingsJson);

        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in sut.StreamChatAsync(new AiGatewayChatRequest(
            Provider: AiProviderNames.Gemini,
            Messages: [new AiChatMessageDto("user", "Fallback test")])))
        {
            events.Add(ev);
        }

        Assert.DoesNotContain(providerClient.StreamRequests, r => r.Provider == AiProviderNames.DeepSeek);
        var openAiReq = Assert.Single(providerClient.StreamRequests, r => r.Provider == AiProviderNames.OpenAI);
        Assert.Equal("sk-proj-openai-only-2222", openAiReq.ApiKey);
        Assert.Equal(["fallback", "meta", "delta", "done"], events.Select(e => e.EventType).ToArray());
        Assert.Equal(AiProviderNames.OpenAI, events[^1].Telemetry!.Provider);
    }

    [Fact]
    public async Task StreamChatAsync_MidStreamFailureAfterDelta_RecordsErrorTelemetryAndDoesNotCascade()
    {
        var settingsJson = """
            {"provider":"Gemini","geminiApiKey":"AIza-gemini-1111","deepSeekApiKey":"sk-ds-2222","strictNeverOffline":true}
            """;
        var policy = new AiGovernancePolicyDto(
            PrimaryProvider: AiProviderNames.Gemini,
            FallbackProvider: AiProviderNames.DeepSeek,
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "admin",
            UpdatedAt: DateTimeOffset.UtcNow);

        var providerClient = new RecordingProviderClient
        {
            StreamHandler = _ => Chunks(
                new AiProviderStreamChunk(true, Delta: "Partial "),
                new AiProviderStreamChunk(false, ErrorMessage: "Mid-stream 503", StatusCode: 503))
        };
        var usageRepo = new RecordingUsageRepository();
        var sut = CreateService(providerClient, usageRepo, policy, settingsJson);

        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in sut.StreamChatAsync(new AiGatewayChatRequest(
            Provider: AiProviderNames.Gemini,
            PromptTemplateVersion: "copilot-v2",
            Messages: [new AiChatMessageDto("user", "Stream mid-fail test")])))
        {
            events.Add(ev);
        }

        Assert.Equal(["meta", "delta", "error"], events.Select(e => e.EventType).ToArray());
        Assert.DoesNotContain(providerClient.StreamRequests, r => r.Provider == AiProviderNames.DeepSeek);
        var saved = Assert.Single(usageRepo.Records);
        Assert.Equal("Hata (503)", saved.Status);
        Assert.Equal("copilot-v2", saved.PromptTemplateVersion);
    }
}
