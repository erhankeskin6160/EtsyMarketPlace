namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using Xunit;

public sealed class UnifiedAiGatewayServiceTests
{
    private sealed class StubSettingsResolver(string? json) : IUserAiSettingsResolver
    {
        public Task<string?> GetEffectiveAiSettingsJsonAsync(string? shopId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(json);
    }

    private sealed class StubPolicyStore(AiGovernancePolicyDto policy) : IAiGovernancePolicyStore
    {
        public Task<AiGovernancePolicyDto> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(policy);

        public Task<AiGovernancePolicyDto> SaveAsync(SaveAiGovernancePolicyDto payload, string updatedBy, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryUsageRepository : IAiUsageRepository
    {
        public List<AiUsageRecord> Records { get; } = new();
        public decimal PresetSummaryCostUsd { get; set; }
        public Exception? ThrowOnSummary { get; set; }

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<AiUsageRecord> SaveUsageAsync(AiUsageRecord record, CancellationToken cancellationToken = default)
        {
            record.Id = Records.Count + 1;
            Records.Add(record);
            return Task.FromResult(record);
        }

        public Task<IReadOnlyList<AiUsageRecord>> GetHistoryAsync(string? providerFilter = null, DateTimeOffset? since = null, int limit = 300, DateTimeOffset? until = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AiUsageRecord>>(Records);

        public Task<AiUsageSummaryStats> GetSummaryStatsAsync(string? providerFilter = null, DateTimeOffset? since = null, DateTimeOffset? until = null, CancellationToken cancellationToken = default)
        {
            if (ThrowOnSummary is not null)
                throw ThrowOnSummary;

            return Task.FromResult(new AiUsageSummaryStats
            {
                TotalCostUsd = PresetSummaryCostUsd,
                TotalRequests = Records.Count
            });
        }

        public Task<string?> GetCachedPayloadAsync(string provider, string cacheKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task SaveCachedPayloadAsync(string provider, string cacheKey, string category, string payloadJson, bool isFinalized, DateTimeOffset? expiresAt = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyDictionary<string, string>> GetFinalizedDailyItemsAsync(string provider, string category, DateTimeOffset since, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task InvalidateCacheAsync(string? provider = null, string? cacheKey = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeProviderClient : IAiProviderClient
    {
        public Func<AiProviderCompletionRequest, AiProviderCompletionResult>? CompleteHandler { get; set; }
        public Func<AiProviderCompletionRequest, IAsyncEnumerable<AiProviderStreamChunk>>? StreamHandler { get; set; }
        public (string Provider, string ApiKey, string? Model)? LastTestCall { get; private set; }
        public AiProviderTestResponse TestResponse { get; set; } =
            new(true, 12, "Bağlantı başarılı", AiProviderNames.Gemini, "gemini-2.5-flash", ["gemini-2.5-flash"]);

        public Task<AiProviderCompletionResult> CompleteAsync(AiProviderCompletionRequest request, CancellationToken cancellationToken = default)
        {
            if (CompleteHandler is null)
                throw new InvalidOperationException("CompleteHandler not set.");
            return Task.FromResult(CompleteHandler(request));
        }

        public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
            AiProviderCompletionRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (StreamHandler is null)
                yield break;

            await foreach (var chunk in StreamHandler(request).WithCancellation(cancellationToken))
            {
                yield return chunk;
            }
        }

        public Task<AiProviderTestResponse> TestConnectionAsync(string provider, string apiKey, string? model = null, CancellationToken cancellationToken = default)
        {
            LastTestCall = (provider, apiKey, model);
            return Task.FromResult(TestResponse);
        }
    }

    private static string DefaultSettingsJson() =>
        """{"provider":"Gemini","geminiApiKey":"AIza-saved-user-key-9999","deepSeekApiKey":"sk-deepseek-saved-8888","geminiModel":"gemini-2.5-flash","strictNeverOffline":true}""";

    private static AiGovernancePolicyDto DefaultPolicy(decimal monthlyBudgetUsd = 50m, int warningPercent = 80) =>
        new(AiProviderNames.Gemini, AiProviderNames.DeepSeek, true, monthlyBudgetUsd, warningPercent, "admin", DateTimeOffset.UtcNow);

    private static UnifiedAiGatewayService CreateSut(
        FakeProviderClient providerClient,
        InMemoryUsageRepository usageRepo,
        AiGovernancePolicyDto? policy = null,
        string? settingsJson = null)
    {
        var invoker = new AiResilienceInvoker(providerClient, (_, _) => Task.CompletedTask);
        var recorder = new AiUsageRecorderService(usageRepo);
        return new UnifiedAiGatewayService(
            providerClient,
            new StubSettingsResolver(settingsJson ?? DefaultSettingsJson()),
            new StubPolicyStore(policy ?? DefaultPolicy()),
            usageRepo,
            recorder,
            invoker);
    }

    private static AiGatewayChatRequest CreateRequest(
        string promptVersion = "seo-v2.1",
        int repairIterations = 1,
        string? provider = null) =>
        new(
            Provider: provider,
            Model: "gemini-2.5-flash",
            Messages: [new AiChatMessageDto("user", "Generate 13 Etsy tags")],
            ModuleName: "Hızlı Ürün Listeleme",
            PromptTemplateVersion: promptVersion,
            RepairIterations: repairIterations);

    [Fact]
    public async Task CompleteChatAsync_RecordsFullTelemetryAndBasariliStatus_OnSuccess()
    {
        var usageRepo = new InMemoryUsageRepository { PresetSummaryCostUsd = 10m };
        var client = new FakeProviderClient
        {
            CompleteHandler = req => new AiProviderCompletionResult(
                Success: true,
                Content: "{\"ok\":true}",
                ReasoningContent: null,
                ErrorMessage: null,
                StatusCode: 200,
                Provider: req.Provider,
                ResolvedModel: "gemini-2.5-flash",
                PromptTokens: 1000,
                CompletionTokens: 500,
                TotalTokens: 1500)
        };
        var sut = CreateSut(client, usageRepo);

        var response = await sut.CompleteChatAsync(CreateRequest("seo-v2.3", repairIterations: 2));

        Assert.True(response.Success);
        Assert.Equal(200, response.StatusCode);
        Assert.False(response.IsBudgetWarning);
        Assert.False(response.IsBudgetExceeded);

        Assert.Equal("seo-v2.3", response.Telemetry.PromptTemplateVersion);
        Assert.True(response.Telemetry.LatencyMs >= 0);
        Assert.Equal(2, response.Telemetry.RepairIterations);
        Assert.True(response.Telemetry.CostUsd > 0m);
        Assert.Equal(AiPriceCalculator.CalculateCostTry(response.Telemetry.CostUsd), response.Telemetry.CostTry);

        var saved = Assert.Single(usageRepo.Records);
        Assert.Equal("Başarılı", saved.Status);
        Assert.Equal("seo-v2.3", saved.PromptTemplateVersion);
        Assert.True(saved.LatencyMs >= 0);
        Assert.Equal(2, saved.RepairIterations);
        Assert.Equal(response.Telemetry.CostUsd, saved.EstimatedCostUsd);
        Assert.Equal(response.Telemetry.CostTry, saved.EstimatedCostTry);
    }

    [Theory]
    [InlineData(429, "Hata (429)")]
    [InlineData(503, "Hata (503)")]
    [InlineData(401, "Hata (401)")]
    public async Task CompleteChatAsync_RecordsExactErrorStatusString_WhenProviderFails(int statusCode, string expectedStatus)
    {
        var usageRepo = new InMemoryUsageRepository();
        var client = new FakeProviderClient
        {
            CompleteHandler = req => new AiProviderCompletionResult(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: $"Upstream failure {statusCode}",
                StatusCode: statusCode,
                Provider: req.Provider,
                ResolvedModel: req.Model,
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0)
        };
        var sut = CreateSut(client, usageRepo, DefaultPolicy(monthlyBudgetUsd: 50m));

        var response = await sut.CompleteChatAsync(CreateRequest());

        Assert.False(response.Success);
        Assert.Equal(statusCode, response.StatusCode);

        var saved = Assert.Single(usageRepo.Records);
        Assert.Equal(expectedStatus, saved.Status);
    }

    [Fact]
    public async Task CompleteChatAsync_AndValidateStreamPreFlightAsync_EnforceBudgetExceededWith429()
    {
        var usageRepo = new InMemoryUsageRepository { PresetSummaryCostUsd = 50.5m }; // >= 50m
        var client = new FakeProviderClient
        {
            CompleteHandler = _ => throw new InvalidOperationException("Provider must not be called when budget exceeded")
        };
        var sut = CreateSut(client, usageRepo, DefaultPolicy(monthlyBudgetUsd: 50m));

        var chatResponse = await sut.CompleteChatAsync(CreateRequest());
        Assert.False(chatResponse.Success);
        Assert.Equal(429, chatResponse.StatusCode);
        Assert.True(chatResponse.IsBudgetExceeded);
        Assert.Contains("bütçe", chatResponse.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        var preFlight = await sut.ValidateStreamPreFlightAsync(CreateRequest());
        Assert.False(preFlight.Allowed);
        Assert.Equal(429, preFlight.StatusCode);
        Assert.True(preFlight.IsBudgetExceeded);

        Assert.Equal(2, usageRepo.Records.Count);
        Assert.All(usageRepo.Records, r => Assert.Equal("429 Bütçe Limiti", r.Status));
    }

    [Fact]
    public async Task CompleteChatAsync_SetsIsBudgetWarning_WhenAboveWarningThresholdButBelowLimit()
    {
        var usageRepo = new InMemoryUsageRepository { PresetSummaryCostUsd = 42m }; // 84% of $50 (>= 80%)
        var client = new FakeProviderClient
        {
            CompleteHandler = req => new AiProviderCompletionResult(true, "OK", null, null, 200, req.Provider, req.Model, 100, 50, 150)
        };
        var sut = CreateSut(client, usageRepo, DefaultPolicy(monthlyBudgetUsd: 50m, warningPercent: 80));

        var response = await sut.CompleteChatAsync(CreateRequest());

        Assert.True(response.Success);
        Assert.True(response.IsBudgetWarning);
        Assert.False(response.IsBudgetExceeded);

        var preFlight = await sut.ValidateStreamPreFlightAsync(CreateRequest());
        Assert.True(preFlight.Allowed);
        Assert.True(preFlight.IsBudgetWarning);
        Assert.False(preFlight.IsBudgetExceeded);
    }

    [Fact]
    public async Task CompleteChatAsync_FailsOpen_WhenUsageRepositoryThrowsOnBudgetCheck()
    {
        var usageRepo = new InMemoryUsageRepository
        {
            ThrowOnSummary = new InvalidOperationException("Transient DB connection dropped")
        };
        var client = new FakeProviderClient
        {
            CompleteHandler = req => new AiProviderCompletionResult(true, "Still works", null, null, 200, req.Provider, req.Model, 100, 50, 150)
        };
        var sut = CreateSut(client, usageRepo, DefaultPolicy(monthlyBudgetUsd: 50m));

        var response = await sut.CompleteChatAsync(CreateRequest());

        Assert.True(response.Success);
        Assert.Equal("Still works", response.Content);
        Assert.False(response.IsBudgetExceeded);
    }

    [Fact]
    public async Task StreamChatAsync_EmitsMetaFallbackDeltasToolCallAndDoneWithEnrichedTelemetry()
    {
        var usageRepo = new InMemoryUsageRepository { PresetSummaryCostUsd = 42m }; // triggers budget warning
        var toolArgs = JsonSerializer.SerializeToElement(new { shopId = "53236321" });
        var toolCall = new AiToolCallDto("call_1", "get_shop_stats", toolArgs);

        async IAsyncEnumerable<AiProviderStreamChunk> StreamHandler(AiProviderCompletionRequest req)
        {
            if (req.Provider == AiProviderNames.Gemini)
            {
                yield return new AiProviderStreamChunk(false, ErrorMessage: "Quota exceeded", StatusCode: 429);
                yield break;
            }

            yield return new AiProviderStreamChunk(true, Delta: "Analiz ");
            yield return new AiProviderStreamChunk(true, Delta: "tamamlandı.", ToolCalls: [toolCall], IsCompleted: true, PromptTokens: 800, CompletionTokens: 200, TotalTokens: 1000);
            await Task.CompletedTask;
        }

        var client = new FakeProviderClient { StreamHandler = StreamHandler };
        var sut = CreateSut(client, usageRepo, DefaultPolicy(monthlyBudgetUsd: 50m, warningPercent: 80));

        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in sut.StreamChatAsync(CreateRequest("copilot-v3", repairIterations: 1)))
        {
            events.Add(ev);
        }

        Assert.Equal(new[] { "fallback", "meta", "delta", "delta", "tool_call", "done" }, events.Select(e => e.EventType).ToArray());
        Assert.True(events[1].IsBudgetWarning); // meta carries budget warning
        Assert.Equal("get_shop_stats", events[4].ToolCall?.Name);

        var done = events[^1];
        Assert.True(done.IsBudgetWarning);
        Assert.NotNull(done.Telemetry);
        Assert.Equal("copilot-v3", done.Telemetry!.PromptTemplateVersion);
        Assert.Equal(1, done.Telemetry.RepairIterations);
        Assert.True(done.Telemetry.LatencyMs >= 0);
        Assert.True(done.Telemetry.CostUsd > 0m);
        Assert.Equal(AiPriceCalculator.CalculateCostTry(done.Telemetry.CostUsd), done.Telemetry.CostTry);
        Assert.True(done.Telemetry.FallbackTriggered);

        var saved = Assert.Single(usageRepo.Records);
        Assert.Equal("Başarılı", saved.Status);
        Assert.Equal("copilot-v3", saved.PromptTemplateVersion);
        Assert.Equal(1, saved.RepairIterations);
        Assert.True(saved.EstimatedCostUsd > 0m);
    }

    [Fact]
    public async Task TestConnectionAsync_UsesSubmittedKeyOrResolvesSavedKeyViaResolver()
    {
        var usageRepo = new InMemoryUsageRepository();
        var client = new FakeProviderClient();
        var sut = CreateSut(client, usageRepo);

        // 1. Explicit submitted key takes precedence
        var resSubmitted = await sut.TestConnectionAsync(new AiProviderTestRequest(AiProviderNames.Gemini, ApiKey: "AIza-explicit-submitted-1234", Model: "gemini-2.5-flash"));
        Assert.True(resSubmitted.Success);
        Assert.Equal("AIza-explicit-submitted-1234", client.LastTestCall?.ApiKey);

        // 2. Empty key resolves saved key from IUserAiSettingsResolver
        var resEmpty = await sut.TestConnectionAsync(new AiProviderTestRequest(AiProviderNames.DeepSeek, ApiKey: null, Model: "deepseek-reasoner"));
        Assert.True(resEmpty.Success);
        Assert.Equal("sk-deepseek-saved-8888", client.LastTestCall?.ApiKey);

        // 3. Masked key ("AIza...9999") also resolves saved key from IUserAiSettingsResolver
        var resMasked = await sut.TestConnectionAsync(new AiProviderTestRequest(AiProviderNames.Gemini, ApiKey: "AIza...9999", Model: "gemini-2.5-flash"));
        Assert.True(resMasked.Success);
        Assert.Equal("AIza-saved-user-key-9999", client.LastTestCall?.ApiKey);

        // 4. Offline returns immediate local success without calling provider client
        var resOffline = await sut.TestConnectionAsync(new AiProviderTestRequest(AiProviderNames.Offline));
        Assert.True(resOffline.Success);
        Assert.Equal(AiProviderNames.Offline, resOffline.Provider);
    }
}
