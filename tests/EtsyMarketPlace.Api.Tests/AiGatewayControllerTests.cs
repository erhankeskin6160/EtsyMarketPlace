namespace EtsyMarketPlace.Api.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

public sealed class AiGatewayControllerTests : IClassFixture<ApiTestFactory>, IDisposable
{
    private static readonly JsonSerializerOptions JsonWebOptions = new(JsonSerializerDefaults.Web);

    private readonly FakeAiProviderClient _fakeProvider = new();
    private readonly InMemoryAiGovernancePolicyStore _policyStore = new();
    private readonly InMemoryAiUsageRepository _usageRepo = new();
    private readonly WebApplicationFactory<Program> _factory;

    public AiGatewayControllerTests(ApiTestFactory baseFactory)
    {
        _factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAiProviderClient>();
                services.AddSingleton<IAiProviderClient>(_fakeProvider);

                services.RemoveAll<IAiGovernancePolicyStore>();
                services.AddSingleton<IAiGovernancePolicyStore>(_policyStore);

                services.RemoveAll<IAiUsageRepository>();
                services.AddSingleton<IAiUsageRepository>(_usageRepo);

                services.RemoveAll<AiResilienceInvoker>();
                services.AddScoped(sp => new AiResilienceInvoker(
                    sp.GetRequiredService<IAiProviderClient>(),
                    (_, _) => Task.CompletedTask));
            });
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    // -------------------------------------------------------------------------
    // 1. SSE Streaming & Reverse-Proxy Headers (/api/ai/chat/stream & /api/v1/ai/chat/stream)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("/api/ai/chat/stream")]
    [InlineData("/api/v1/ai/chat/stream")]
    public async Task StreamChat_ValidRequest_SetsReverseProxySseHeaders_AndEmitsMetaDeltaDoneWithTelemetry(string endpoint)
    {
        var userId = $"sse-user-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "Gemini",
            geminiApiKey = "AIzaSySseStreamTestKey_1234567890",
            geminiModel = "gemini-2.5-flash",
            strictNeverOffline = true
        });

        _fakeProvider.StreamHandler = (req, _) => StreamChunks(
            new AiProviderStreamChunk(true, Delta: "Merhaba "),
            new AiProviderStreamChunk(true, Delta: "Etsy satıcısı!"),
            new AiProviderStreamChunk(true, IsCompleted: true, PromptTokens: 1200, CompletionTokens: 450, TotalTokens: 1650));

        using var httpRequest = CreateJsonPostRequest(endpoint, new
        {
            provider = "Gemini",
            model = "gemini-2.5-flash",
            promptTemplateVersion = "copilot-v2.1",
            repairIterations = 1,
            messages = new[] { new { role = "user", content = "Mağaza durumumu özetle." } }
        });

        using var response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("text/event-stream", response.Content.Headers.ContentType?.ToString(), StringComparison.OrdinalIgnoreCase);

        var cacheControl = response.Headers.CacheControl?.ToString() ?? string.Empty;
        Assert.Contains("no-cache", cacheControl, StringComparison.OrdinalIgnoreCase);

        Assert.True(response.Headers.TryGetValues("X-Accel-Buffering", out var accelValues));
        Assert.Equal("no", accelValues.Single());

        var rawSse = await response.Content.ReadAsStringAsync();
        var events = ParseSseEvents(rawSse);

        Assert.Equal(["meta", "delta", "delta", "done"], events.Select(e => e.EventType).ToArray());
        Assert.Equal("Merhaba Etsy satıcısı!", string.Concat(events.Where(e => e.EventType == "delta").Select(e => e.Data.GetProperty("delta").GetString())));

        var doneTelemetry = events.Single(e => e.EventType == "done").Data.GetProperty("telemetry");
        Assert.Equal("copilot-v2.1", doneTelemetry.GetProperty("promptTemplateVersion").GetString());
        Assert.True(doneTelemetry.GetProperty("latencyMs").GetInt64() >= 0);
        Assert.Equal(1, doneTelemetry.GetProperty("repairIterations").GetInt32());
        Assert.True(doneTelemetry.GetProperty("costUsd").GetDecimal() > 0m);
        Assert.Equal("Gemini", doneTelemetry.GetProperty("provider").GetString());
        Assert.Equal("gemini-2.5-flash", doneTelemetry.GetProperty("resolvedModel").GetString());
        Assert.False(doneTelemetry.GetProperty("fallbackTriggered").GetBoolean());
    }

    // -------------------------------------------------------------------------
    // 2. Multi-Provider Cascade on 429 / 503 & Multi-Provider Support
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task StreamChat_GeminiTransientFailureAcrossBackupModels_CascadesToDeepSeekAndEmitsFallbackEvent(int geminiStatusCode)
    {
        var userId = $"cascade-stream-{geminiStatusCode}-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "Gemini",
            geminiApiKey = "AIzaSyPrimaryGemini_1234567890",
            geminiModel = "gemini-2.5-flash",
            deepSeekApiKey = "sk-deepseek-fallback-1234567890",
            deepSeekModel = "deepseek-reasoner",
            strictNeverOffline = true
        });

        _policyStore.Policy = new AiGovernancePolicyDto(
            PrimaryProvider: "Gemini",
            FallbackProvider: "DeepSeek",
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "qa",
            UpdatedAt: DateTimeOffset.UtcNow);

        _fakeProvider.StreamHandler = (req, _) =>
        {
            if (string.Equals(req.Provider, AiProviderNames.Gemini, StringComparison.OrdinalIgnoreCase))
            {
                return StreamChunks(new AiProviderStreamChunk(
                    Success: false,
                    ErrorMessage: $"Gemini {geminiStatusCode} overload",
                    StatusCode: geminiStatusCode));
            }

            return StreamChunks(
                new AiProviderStreamChunk(true, Delta: "DeepSeek kurtarma yanıtı."),
                new AiProviderStreamChunk(true, IsCompleted: true, PromptTokens: 800, CompletionTokens: 300, TotalTokens: 1100));
        };

        using var httpRequest = CreateJsonPostRequest("/api/ai/chat/stream", new
        {
            promptTemplateVersion = "cascade-v1",
            messages = new[] { new { role = "user", content = "Etiket önerisi ver" } }
        });

        using var response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var events = ParseSseEvents(await response.Content.ReadAsStringAsync());
        Assert.Equal(["fallback", "meta", "delta", "done"], events.Select(e => e.EventType).ToArray());

        var fallbackEvent = events[0].Data;
        Assert.Equal("Gemini", fallbackEvent.GetProperty("fromProvider").GetString());
        Assert.Equal("DeepSeek", fallbackEvent.GetProperty("provider").GetString());
        Assert.Contains(geminiStatusCode.ToString(), fallbackEvent.GetProperty("reason").GetString(), StringComparison.Ordinal);

        var doneTelemetry = events[^1].Data.GetProperty("telemetry");
        Assert.True(doneTelemetry.GetProperty("fallbackTriggered").GetBoolean());
        Assert.Equal("DeepSeek", doneTelemetry.GetProperty("provider").GetString());
        Assert.True(doneTelemetry.GetProperty("costUsd").GetDecimal() > 0m);

        var attemptedGeminiModels = _fakeProvider.RecordedStreamRequests
            .Where(r => r.Provider == AiProviderNames.Gemini)
            .Select(r => r.Model)
            .Distinct()
            .ToArray();
        Assert.Contains("gemini-2.5-flash", attemptedGeminiModels);
        Assert.Contains("gemini-1.5-pro", attemptedGeminiModels);
        Assert.Contains(_fakeProvider.RecordedStreamRequests, r => r.Provider == AiProviderNames.DeepSeek);
    }

    [Fact]
    public async Task CompleteChat_GeminiReturns429And503_CascadesToDeepSeekWithTelemetry()
    {
        var userId = $"cascade-chat-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "Gemini",
            geminiApiKey = "AIzaSyPrimaryChat_1234567890",
            deepSeekApiKey = "sk-deepseek-chat-1234567890",
            deepSeekModel = "deepseek-chat",
            strictNeverOffline = true
        });

        _policyStore.Policy = new AiGovernancePolicyDto(
            PrimaryProvider: "Gemini",
            FallbackProvider: "DeepSeek",
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "qa",
            UpdatedAt: DateTimeOffset.UtcNow);

        int geminiCalls = 0;
        _fakeProvider.CompleteHandler = (req, _) =>
        {
            if (req.Provider == AiProviderNames.Gemini)
            {
                int call = Interlocked.Increment(ref geminiCalls);
                int status = call % 2 == 1 ? 429 : 503;
                return Task.FromResult(new AiProviderCompletionResult(
                    Success: false,
                    Content: null,
                    ReasoningContent: null,
                    ErrorMessage: $"Transient {status}",
                    StatusCode: status,
                    Provider: req.Provider,
                    ResolvedModel: req.Model,
                    PromptTokens: 0,
                    CompletionTokens: 0,
                    TotalTokens: 0));
            }

            return Task.FromResult(new AiProviderCompletionResult(
                Success: true,
                Content: "DeepSeek yanıtı hazır.",
                ReasoningContent: null,
                ErrorMessage: null,
                StatusCode: 200,
                Provider: AiProviderNames.DeepSeek,
                ResolvedModel: req.Model,
                PromptTokens: 900,
                CompletionTokens: 400,
                TotalTokens: 1300));
        };

        using var payload = CreateJsonContent(new
        {
            promptTemplateVersion = "chat-cascade-v1",
            messages = new[] { new { role = "user", content = "SEO analizi yap" } }
        });

        var response = await client.PostAsync("/api/ai/chat", payload);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal("DeepSeek", root.GetProperty("provider").GetString());
        Assert.Equal("DeepSeek yanıtı hazır.", root.GetProperty("content").GetString());

        var telemetry = root.GetProperty("telemetry");
        Assert.True(telemetry.GetProperty("fallbackTriggered").GetBoolean());
        Assert.Equal("DeepSeek", telemetry.GetProperty("provider").GetString());
        Assert.Equal("chat-cascade-v1", telemetry.GetProperty("promptTemplateVersion").GetString());
        Assert.True(telemetry.GetProperty("costUsd").GetDecimal() > 0m);
        Assert.True(geminiCalls >= 4);
    }

    [Theory]
    [InlineData("OpenAI", "gpt-4o")]
    [InlineData("Claude", "claude-3-7-sonnet-20250219")]
    [InlineData("Grok", "grok-3")]
    [InlineData("DeepSeek", "deepseek-reasoner")]
    [InlineData("Gemini", "gemini-2.5-flash")]
    public async Task GatewayEndpoints_AllSupportedProviders_StreamAndCompleteAndTestSuccessfully(string provider, string expectedModel)
    {
        var userId = $"multi-provider-{provider}-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider,
            geminiApiKey = "AIzaSyGeminiKey_1234567890",
            openAiApiKey = "sk-proj-openai-1234567890",
            claudeApiKey = "sk-ant-claude-1234567890",
            deepSeekApiKey = "sk-deepseek-1234567890",
            grokApiKey = "xai-grok-1234567890",
            strictNeverOffline = true
        });

        _fakeProvider.StreamHandler = (req, _) => StreamChunks(
            new AiProviderStreamChunk(true, Delta: $"[{req.Provider}] "),
            new AiProviderStreamChunk(true, Delta: "OK"),
            new AiProviderStreamChunk(true, IsCompleted: true, PromptTokens: 600, CompletionTokens: 200, TotalTokens: 800));

        _fakeProvider.CompleteHandler = (req, _) => Task.FromResult(new AiProviderCompletionResult(
            Success: true,
            Content: $"Complete from {req.Provider}",
            ReasoningContent: null,
            ErrorMessage: null,
            StatusCode: 200,
            Provider: req.Provider,
            ResolvedModel: req.Model,
            PromptTokens: 600,
            CompletionTokens: 200,
            TotalTokens: 800));

        // 1. SSE Stream
        using var streamReq = CreateJsonPostRequest("/api/ai/chat/stream", new
        {
            provider,
            messages = new[] { new { role = "user", content = "Merhaba" } }
        });
        using var streamRes = await client.SendAsync(streamReq, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, streamRes.StatusCode);

        var events = ParseSseEvents(await streamRes.Content.ReadAsStringAsync());
        var doneTelemetry = events.Single(e => e.EventType == "done").Data.GetProperty("telemetry");
        Assert.Equal(provider, doneTelemetry.GetProperty("provider").GetString());
        Assert.Equal(expectedModel, doneTelemetry.GetProperty("resolvedModel").GetString());
        Assert.True(doneTelemetry.GetProperty("costUsd").GetDecimal() > 0m);

        // 2. Non-streaming Chat
        using var chatBody = CreateJsonContent(new
        {
            provider,
            messages = new[] { new { role = "user", content = "Merhaba" } }
        });
        var chatRes = await client.PostAsync("/api/ai/chat", chatBody);
        Assert.Equal(HttpStatusCode.OK, chatRes.StatusCode);
        using var chatDoc = JsonDocument.Parse(await chatRes.Content.ReadAsStringAsync());
        Assert.Equal(provider, chatDoc.RootElement.GetProperty("provider").GetString());
        Assert.Equal(expectedModel, chatDoc.RootElement.GetProperty("resolvedModel").GetString());

        // 3. Test Connection (without passing raw key in request -> uses server-encrypted key)
        using var testBody = CreateJsonContent(new { provider });
        var testRes = await client.PostAsync("/api/ai/test-connection", testBody);
        Assert.Equal(HttpStatusCode.OK, testRes.StatusCode);
        using var testDoc = JsonDocument.Parse(await testRes.Content.ReadAsStringAsync());
        Assert.True(testDoc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(provider, testDoc.RootElement.GetProperty("provider").GetString());
    }

    // -------------------------------------------------------------------------
    // 3. Pre-stream Budget Gate (429), Validation (400), & Upstream 401/403 Isolation
    // -------------------------------------------------------------------------

    [Fact]
    public async Task StreamChat_MonthlyBudgetExceeded_Returns429JsonBeforeStreamingStarts()
    {
        var userId = $"budget-gate-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "Gemini",
            geminiApiKey = "AIzaSyBudgetTestKey_1234567890",
            strictNeverOffline = true
        });

        _policyStore.Policy = new AiGovernancePolicyDto(
            PrimaryProvider: "Gemini",
            FallbackProvider: "DeepSeek",
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 10.00m,
            WarningThresholdPercent: 80,
            UpdatedBy: "qa",
            UpdatedAt: DateTimeOffset.UtcNow);

        _usageRepo.SeedUsage(new AiUsageRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            ModuleName = "AI Gateway",
            Provider = "Gemini",
            ModelName = "gemini-2.5-flash",
            EstimatedCostUsd = 12.50m,
            Status = "Başarılı"
        });

        using var streamReq = CreateJsonPostRequest("/api/ai/chat/stream", new
        {
            provider = "Gemini",
            messages = new[] { new { role = "user", content = "Bütçe testi" } }
        });

        using var response = await client.SendAsync(streamReq, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? string.Empty;
        Assert.Contains("application/json", contentType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("text/event-stream", contentType, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("isBudgetExceeded").GetBoolean());
        Assert.Equal(429, doc.RootElement.GetProperty("statusCode").GetInt32());
        Assert.Empty(_fakeProvider.RecordedStreamRequests);
    }

    [Theory]
    [InlineData("/api/ai/chat/stream")]
    [InlineData("/api/ai/chat")]
    public async Task ChatEndpoints_EmptyMessages_Return400BadRequestJson(string endpoint)
    {
        var userId = $"validation-empty-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);

        using var body = CreateJsonContent(new
        {
            provider = "Gemini",
            messages = Array.Empty<object>()
        });

        var response = await client.PostAsync(endpoint, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? string.Empty;
        Assert.Contains("application/json", contentType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("text/event-stream", contentType, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task CompleteChat_UpstreamAuthFailure_MapsTo502NeverVds401Or403(int upstreamStatus)
    {
        var userId = $"upstream-auth-{upstreamStatus}-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "OpenAI",
            openAiApiKey = "sk-proj-invalid-upstream-1234567890",
            strictNeverOffline = true
        });

        _fakeProvider.CompleteHandler = (req, _) => Task.FromResult(new AiProviderCompletionResult(
            Success: false,
            Content: null,
            ReasoningContent: null,
            ErrorMessage: $"Upstream HTTP {upstreamStatus}",
            StatusCode: upstreamStatus,
            Provider: req.Provider,
            ResolvedModel: req.Model,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: 0));

        using var body = CreateJsonContent(new
        {
            provider = "OpenAI",
            messages = new[] { new { role = "user", content = "Yetki testi" } }
        });

        var response = await client.PostAsync("/api/ai/chat", body);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(502, doc.RootElement.GetProperty("statusCode").GetInt32());
        Assert.Equal(upstreamStatus, doc.RootElement.GetProperty("upstreamStatusCode").GetInt32());
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task StreamChat_UpstreamAuthFailure_EmitsSseErrorWith502StatusCode(int upstreamStatus)
    {
        var userId = $"upstream-stream-auth-{upstreamStatus}-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId);
        await SaveUserSettingsAsync(client, new
        {
            provider = "Claude",
            claudeApiKey = "sk-ant-invalid-upstream-1234567890",
            strictNeverOffline = true
        });

        _fakeProvider.StreamHandler = (req, _) => StreamChunks(new AiProviderStreamChunk(
            Success: false,
            ErrorMessage: $"Upstream HTTP {upstreamStatus}",
            StatusCode: upstreamStatus));

        using var req = CreateJsonPostRequest("/api/ai/chat/stream", new
        {
            provider = "Claude",
            messages = new[] { new { role = "user", content = "Stream yetki testi" } }
        });

        using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var events = ParseSseEvents(await response.Content.ReadAsStringAsync());
        var errorEvent = Assert.Single(events, e => e.EventType == "error");
        Assert.Equal(502, errorEvent.Data.GetProperty("statusCode").GetInt32());
    }

    // -------------------------------------------------------------------------
    // 4. [SkipShopAccessCheck] Multi-Tenant StoreOwner Isolation & Auth Enforcement
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("11111111")]
    [InlineData(null)]
    public async Task SkipShopAccessCheck_StoreOwnerWithoutDefaultShop_CanStreamChatAndMigrateKeys(string? assignedShopId)
    {
        var assignedShopIds = assignedShopId is null ? Array.Empty<string>() : new[] { assignedShopId };
        var userId = $"store-owner-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(
            userId,
            role: UserRoles.StoreOwner,
            assignedShopIds: assignedShopIds);

        var legacyJson = JsonSerializer.Serialize(new
        {
            provider = "Gemini",
            geminiApiKey = "AIzaSyStoreOwnerKey_1234567890"
        });

        using var migrateBody = CreateJsonContent(new
        {
            legacySettingsJson = legacyJson
        });
        var migrateResponse = await client.PostAsync("/api/settings/ai/migrate-keys", migrateBody);
        var migrateRaw = await migrateResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, migrateResponse.StatusCode);
        Assert.DoesNotContain("SHOP_ACCESS_DENIED", migrateRaw, StringComparison.Ordinal);

        _fakeProvider.StreamHandler = (_, _) => StreamChunks(
            new AiProviderStreamChunk(true, Delta: "StoreOwner SSE OK"),
            new AiProviderStreamChunk(true, IsCompleted: true, PromptTokens: 400, CompletionTokens: 150, TotalTokens: 550));

        using var streamReq = CreateJsonPostRequest("/api/ai/chat/stream", new
        {
            provider = "Gemini",
            messages = new[] { new { role = "user", content = "Mağaza özeti" } }
        });
        using var streamResponse = await client.SendAsync(streamReq, HttpCompletionOption.ResponseHeadersRead);
        var streamRaw = await streamResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, streamResponse.StatusCode);
        Assert.DoesNotContain("SHOP_ACCESS_DENIED", streamRaw, StringComparison.Ordinal);
        Assert.Contains("StoreOwner SSE OK", streamRaw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("POST", "/api/ai/chat/stream", "{\"messages\":[{\"role\":\"user\",\"content\":\"hi\"}]}")]
    [InlineData("POST", "/api/ai/test-connection", "{\"provider\":\"Gemini\"}")]
    [InlineData("GET", "/api/settings/ai/summary", null)]
    [InlineData("POST", "/api/settings/ai/migrate-keys", "{\"legacySettingsJson\":\"{}\"}")]
    public async Task UnauthenticatedRequests_ToGatewayAndAiSettings_Return401Unauthorized(
        string method,
        string url,
        string? jsonBody)
    {
        var anonymousClient = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        var response = await anonymousClient.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // -------------------------------------------------------------------------
    // 5. Settings Summary, One-Time Key Migration & Key Preservation
    // -------------------------------------------------------------------------

    [Fact]
    public async Task SettingsSummaryAndMigration_NeverExposeRawKeys_AndPreserveServerKeysAcrossSubsequentWrites()
    {
        const string geminiSecret = "AIzaSyMigrateSecret_9988776655ABCD";
        const string deepSeekSecret = "sk-deepseek-migrate-5544332211WXYZ";
        const string openAiSecret = "sk-proj-migrate-1122334455EFGH";
        const string overwriteAttemptSecret = "AIzaSyOverwriteAttempt_00001111ZZZZ";

        var userId = $"migration-user-{Guid.NewGuid():N}";
        var client = CreateAuthenticatedClient(userId, role: UserRoles.StoreOwner, assignedShopIds: ["11111111"]);

        // 1. First one-time migration
        var legacyPayload = JsonSerializer.Serialize(new
        {
            provider = "Gemini",
            geminiApiKey = geminiSecret,
            deepSeekApiKey = deepSeekSecret,
            openAiApiKey = openAiSecret,
            geminiModel = "gemini-2.5-flash"
        });

        using var firstMigrateBody = CreateJsonContent(new
        {
            legacySettingsJson = legacyPayload
        });
        var firstMigrateRes = await client.PostAsync("/api/settings/ai/migrate-keys", firstMigrateBody);
        var firstMigrateJson = await firstMigrateRes.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, firstMigrateRes.StatusCode);
        Assert.DoesNotContain(geminiSecret, firstMigrateJson, StringComparison.Ordinal);
        Assert.DoesNotContain(deepSeekSecret, firstMigrateJson, StringComparison.Ordinal);
        Assert.DoesNotContain(openAiSecret, firstMigrateJson, StringComparison.Ordinal);

        using (var doc = JsonDocument.Parse(firstMigrateJson))
        {
            var root = doc.RootElement;
            Assert.True(root.GetProperty("migrated").GetBoolean());
            var providers = root.GetProperty("migratedProviders").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("Gemini", providers);
            Assert.Contains("DeepSeek", providers);
            Assert.Contains("OpenAI", providers);

            var summary = root.GetProperty("summary");
            var keyStatus = summary.GetProperty("keyStatus");
            Assert.True(keyStatus.GetProperty("gemini").GetProperty("hasKey").GetBoolean());
            Assert.True(keyStatus.GetProperty("deepSeek").GetProperty("hasKey").GetBoolean());
            Assert.True(keyStatus.GetProperty("openAi").GetProperty("hasKey").GetBoolean());
        }

        // 2. GET /api/settings/ai/summary returns masked keys and zero raw keys
        var summaryRes = await client.GetAsync("/api/settings/ai/summary");
        var summaryJson = await summaryRes.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, summaryRes.StatusCode);
        Assert.DoesNotContain(geminiSecret, summaryJson, StringComparison.Ordinal);
        Assert.DoesNotContain(deepSeekSecret, summaryJson, StringComparison.Ordinal);
        Assert.DoesNotContain(openAiSecret, summaryJson, StringComparison.Ordinal);

        using (var summaryDoc = JsonDocument.Parse(summaryJson))
        {
            var keyStatus = summaryDoc.RootElement.GetProperty("keyStatus");
            var geminiStatus = keyStatus.GetProperty("gemini");
            Assert.True(geminiStatus.GetProperty("hasKey").GetBoolean());
            var maskedGemini = geminiStatus.GetProperty("maskedKey").GetString();
            Assert.False(string.IsNullOrWhiteSpace(maskedGemini));
            Assert.Contains("...", maskedGemini, StringComparison.Ordinal);
            Assert.EndsWith("ABCD", maskedGemini, StringComparison.Ordinal);
        }

        // 3. Second migration must NOT overwrite existing encrypted server keys
        var secondLegacyPayload = JsonSerializer.Serialize(new
        {
            provider = "OpenAI",
            geminiApiKey = overwriteAttemptSecret
        });
        using var secondMigrateBody = CreateJsonContent(new
        {
            legacySettingsJson = secondLegacyPayload
        });
        var secondMigrateRes = await client.PostAsync("/api/settings/ai/migrate-keys", secondMigrateBody);
        var secondMigrateJson = await secondMigrateRes.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, secondMigrateRes.StatusCode);
        Assert.DoesNotContain(overwriteAttemptSecret, secondMigrateJson, StringComparison.Ordinal);
        Assert.DoesNotContain(geminiSecret, secondMigrateJson, StringComparison.Ordinal);

        using (var secondDoc = JsonDocument.Parse(secondMigrateJson))
        {
            Assert.False(secondDoc.RootElement.GetProperty("migrated").GetBoolean());
            Assert.Empty(secondDoc.RootElement.GetProperty("migratedProviders").EnumerateArray());
            var maskedAfter = secondDoc.RootElement
                .GetProperty("summary")
                .GetProperty("keyStatus")
                .GetProperty("gemini")
                .GetProperty("maskedKey")
                .GetString();
            Assert.EndsWith("ABCD", maskedAfter, StringComparison.Ordinal);
        }

        // 4. POST /api/settings/ai with empty / masked key fields preserves existing encrypted server keys
        var saveEmptyAndMaskedJson = JsonSerializer.Serialize(new
        {
            provider = "DeepSeek",
            geminiApiKey = "",
            deepSeekApiKey = "sk-d...WXYZ",
            openAiApiKey = "********",
            deepSeekModel = "deepseek-chat"
        });
        using var saveBody = CreateJsonContent(new
        {
            settingsJson = saveEmptyAndMaskedJson
        });
        var saveRes = await client.PostAsync("/api/settings/ai", saveBody);
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);

        var summaryAfterSaveRes = await client.GetAsync("/api/settings/ai/summary");
        var summaryAfterSaveJson = await summaryAfterSaveRes.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, summaryAfterSaveRes.StatusCode);
        Assert.DoesNotContain(geminiSecret, summaryAfterSaveJson, StringComparison.Ordinal);
        Assert.DoesNotContain(deepSeekSecret, summaryAfterSaveJson, StringComparison.Ordinal);
        Assert.DoesNotContain(openAiSecret, summaryAfterSaveJson, StringComparison.Ordinal);

        using (var afterSaveDoc = JsonDocument.Parse(summaryAfterSaveJson))
        {
            var root = afterSaveDoc.RootElement;
            Assert.Equal("DeepSeek", root.GetProperty("provider").GetString());
            Assert.Equal("deepseek-chat", root.GetProperty("deepSeekModel").GetString());
            var ks = root.GetProperty("keyStatus");
            Assert.True(ks.GetProperty("gemini").GetProperty("hasKey").GetBoolean());
            Assert.True(ks.GetProperty("deepSeek").GetProperty("hasKey").GetBoolean());
            Assert.True(ks.GetProperty("openAi").GetProperty("hasKey").GetBoolean());
        }

        // Verify the preserved Gemini key is actually passed intact to the provider client on test-connection
        using var testConnBody = CreateJsonContent(new { provider = "Gemini" });
        var testConnRes = await client.PostAsync("/api/ai/test-connection", testConnBody);
        Assert.Equal(HttpStatusCode.OK, testConnRes.StatusCode);
        Assert.Contains(_fakeProvider.RecordedTestRequests, t =>
            t.Provider == AiProviderNames.Gemini && t.ApiKey == geminiSecret);
    }

    // -------------------------------------------------------------------------
    // Helpers & Deterministic Test Fakes
    // -------------------------------------------------------------------------

    private HttpClient CreateAuthenticatedClient(
        string userId,
        string role = UserRoles.Admin,
        IReadOnlyList<string>? assignedShopIds = null)
    {
        return TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: userId,
            securityStamp: $"stamp-{userId}",
            role: role,
            assignedShopIds: assignedShopIds);
    }

    private async Task SaveUserSettingsAsync(HttpClient client, object settings)
    {
        var settingsJson = JsonSerializer.Serialize(settings, JsonWebOptions);
        using var body = CreateJsonContent(new { settingsJson });
        var res = await client.PostAsync("/api/settings/ai", body);
        res.EnsureSuccessStatusCode();
    }

    private static HttpRequestMessage CreateJsonPostRequest(string url, object body) =>
        new(HttpMethod.Post, url)
        {
            Content = CreateJsonContent(body)
        };

    private static StringContent CreateJsonContent(object body) =>
        new(JsonSerializer.Serialize(body, JsonWebOptions), Encoding.UTF8, "application/json");

    private static async IAsyncEnumerable<AiProviderStreamChunk> StreamChunks(params AiProviderStreamChunk[] chunks)
    {
        foreach (var chunk in chunks)
        {
            yield return chunk;
            await Task.Yield();
        }
    }

    private static List<ParsedSseEvent> ParseSseEvents(string rawSse)
    {
        var list = new List<ParsedSseEvent>();
        var blocks = rawSse.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries);

        foreach (var block in blocks)
        {
            string? eventType = null;
            var dataBuilder = new StringBuilder();

            foreach (var line in block.Split('\n'))
            {
                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    eventType = line["event:".Length..].Trim();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (dataBuilder.Length > 0)
                        dataBuilder.Append('\n');
                    dataBuilder.Append(line["data:".Length..].Trim());
                }
            }

            if (!string.IsNullOrWhiteSpace(eventType) && dataBuilder.Length > 0)
            {
                using var doc = JsonDocument.Parse(dataBuilder.ToString());
                list.Add(new ParsedSseEvent(eventType, doc.RootElement.Clone()));
            }
        }

        return list;
    }

    private sealed record ParsedSseEvent(string EventType, JsonElement Data);

    private sealed class FakeAiProviderClient : IAiProviderClient
    {
        public ConcurrentQueue<AiProviderCompletionRequest> RecordedCompleteRequests { get; } = new();
        public ConcurrentQueue<AiProviderCompletionRequest> RecordedStreamRequests { get; } = new();
        public ConcurrentQueue<(string Provider, string ApiKey, string? Model)> RecordedTestRequests { get; } = new();

        public Func<AiProviderCompletionRequest, CancellationToken, Task<AiProviderCompletionResult>>? CompleteHandler { get; set; }
        public Func<AiProviderCompletionRequest, CancellationToken, IAsyncEnumerable<AiProviderStreamChunk>>? StreamHandler { get; set; }

        public Task<AiProviderCompletionResult> CompleteAsync(
            AiProviderCompletionRequest request,
            CancellationToken cancellationToken = default)
        {
            RecordedCompleteRequests.Enqueue(request);
            if (CompleteHandler is not null)
            {
                return CompleteHandler(request, cancellationToken);
            }

            return Task.FromResult(new AiProviderCompletionResult(
                Success: true,
                Content: "Default fake response",
                ReasoningContent: null,
                ErrorMessage: null,
                StatusCode: 200,
                Provider: request.Provider,
                ResolvedModel: request.Model,
                PromptTokens: 500,
                CompletionTokens: 200,
                TotalTokens: 700));
        }

        public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
            AiProviderCompletionRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            RecordedStreamRequests.Enqueue(request);
            if (StreamHandler is not null)
            {
                await foreach (var chunk in StreamHandler(request, cancellationToken).WithCancellation(cancellationToken))
                {
                    yield return chunk;
                }
                yield break;
            }

            yield return new AiProviderStreamChunk(true, Delta: "Default stream", IsCompleted: true, PromptTokens: 500, CompletionTokens: 200, TotalTokens: 700);
        }

        public Task<AiProviderTestResponse> TestConnectionAsync(
            string provider,
            string apiKey,
            string? model = null,
            CancellationToken cancellationToken = default)
        {
            RecordedTestRequests.Enqueue((provider, apiKey, model));
            return Task.FromResult(new AiProviderTestResponse(
                Success: true,
                LatencyMs: 5,
                Message: $"{provider} bağlantısı doğrulandı.",
                Provider: provider,
                ResolvedModel: model ?? "default-model",
                AvailableModels: [model ?? "default-model"]));
        }
    }

    private sealed class InMemoryAiGovernancePolicyStore : IAiGovernancePolicyStore
    {
        public AiGovernancePolicyDto Policy { get; set; } = new(
            PrimaryProvider: "Gemini",
            FallbackProvider: "DeepSeek",
            AutoFallbackOn429: true,
            MonthlyBudgetLimitUsd: 50m,
            WarningThresholdPercent: 80,
            UpdatedBy: "system",
            UpdatedAt: DateTimeOffset.UtcNow);

        public Task<AiGovernancePolicyDto> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Policy);

        public Task<AiGovernancePolicyDto> SaveAsync(
            SaveAiGovernancePolicyDto payload,
            string updatedBy,
            CancellationToken cancellationToken = default)
        {
            Policy = new AiGovernancePolicyDto(
                payload.PrimaryProvider,
                payload.FallbackProvider,
                payload.AutoFallbackOn429,
                payload.MonthlyBudgetLimitUsd,
                payload.WarningThresholdPercent,
                updatedBy,
                DateTimeOffset.UtcNow);
            return Task.FromResult(Policy);
        }
    }

    private sealed class InMemoryAiUsageRepository : IAiUsageRepository
    {
        private readonly ConcurrentBag<AiUsageRecord> _records = [];

        public void SeedUsage(AiUsageRecord record) => _records.Add(record);

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<AiUsageRecord> SaveUsageAsync(AiUsageRecord record, CancellationToken cancellationToken = default)
        {
            record.Id = _records.Count + 1;
            _records.Add(record);
            return Task.FromResult(record);
        }

        public Task<IReadOnlyList<AiUsageRecord>> GetHistoryAsync(
            string? providerFilter = null,
            DateTimeOffset? since = null,
            int limit = 300,
            DateTimeOffset? until = null,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<AiUsageRecord> result = _records
                .Where(r => !since.HasValue || r.Timestamp >= since.Value)
                .Where(r => !until.HasValue || r.Timestamp <= until.Value)
                .OrderByDescending(r => r.Timestamp)
                .Take(limit)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<AiUsageSummaryStats> GetSummaryStatsAsync(
            string? providerFilter = null,
            DateTimeOffset? since = null,
            DateTimeOffset? until = null,
            CancellationToken cancellationToken = default)
        {
            var items = _records
                .Where(r => !since.HasValue || r.Timestamp >= since.Value)
                .Where(r => !until.HasValue || r.Timestamp <= until.Value)
                .ToList();

            return Task.FromResult(new AiUsageSummaryStats
            {
                ProviderFilter = providerFilter ?? "Tümü",
                TotalRequests = items.Count,
                SuccessfulRequests = items.Count(x => x.Status == "Başarılı"),
                Blocked429Requests = items.Count(x => x.Status.Contains("429", StringComparison.Ordinal)),
                ErrorRequests = items.Count(x => x.Status.Contains("Hata", StringComparison.Ordinal)),
                TotalPromptTokens = items.Sum(x => (long)x.PromptTokens),
                TotalCompletionTokens = items.Sum(x => (long)x.CompletionTokens),
                TotalTokens = items.Sum(x => (long)x.TotalTokens),
                TotalCostUsd = items.Sum(x => x.EstimatedCostUsd),
                TotalCostTry = items.Sum(x => x.EstimatedCostTry)
            });
        }

        public Task<string?> GetCachedPayloadAsync(string provider, string cacheKey, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public Task SaveCachedPayloadAsync(string provider, string cacheKey, string category, string payloadJson, bool isFinalized, DateTimeOffset? expiresAt = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<IReadOnlyDictionary<string, string>> GetFinalizedDailyItemsAsync(string provider, string category, DateTimeOffset since, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task InvalidateCacheAsync(string? provider = null, string? cacheKey = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
