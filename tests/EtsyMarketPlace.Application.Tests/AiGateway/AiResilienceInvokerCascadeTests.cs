namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using Xunit;

public sealed class AiResilienceInvokerCascadeTests
{
    private sealed class SequenceAiProviderClient : IAiProviderClient
    {
        private readonly Func<AiProviderCompletionRequest, int, AiProviderCompletionResult>? _completeHandler;
        private readonly Func<AiProviderCompletionRequest, int, IAsyncEnumerable<AiProviderStreamChunk>>? _streamHandler;
        private int _callIndex;

        public List<AiProviderCompletionRequest> RecordedRequests { get; } = new();

        public SequenceAiProviderClient(
            Func<AiProviderCompletionRequest, int, AiProviderCompletionResult>? completeHandler = null,
            Func<AiProviderCompletionRequest, int, IAsyncEnumerable<AiProviderStreamChunk>>? streamHandler = null)
        {
            _completeHandler = completeHandler;
            _streamHandler = streamHandler;
        }

        public Task<AiProviderCompletionResult> CompleteAsync(
            AiProviderCompletionRequest request,
            CancellationToken cancellationToken = default)
        {
            RecordedRequests.Add(request);
            var idx = _callIndex++;
            if (_completeHandler is null)
                throw new InvalidOperationException("No complete handler configured.");
            return Task.FromResult(_completeHandler(request, idx));
        }

        public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
            AiProviderCompletionRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            RecordedRequests.Add(request);
            var idx = _callIndex++;
            if (_streamHandler is null)
                yield break;

            await foreach (var chunk in _streamHandler(request, idx).WithCancellation(cancellationToken))
            {
                yield return chunk;
            }
        }

        public Task<AiProviderTestResponse> TestConnectionAsync(
            string provider,
            string apiKey,
            string? model = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiProviderTestResponse(true, 1, "OK", provider, model ?? "default", Array.Empty<string>()));
    }

    private static AiGatewayChatRequest CreateChatRequest() => new(
        Provider: AiProviderNames.Gemini,
        Model: "gemini-2.5-flash",
        Messages: new[] { new AiChatMessageDto("user", "Optimize Etsy tags for wooden lamp") },
        ModuleName: "Cascade Test",
        PromptTemplateVersion: "v1.0");

    private static IReadOnlyList<AiCascadeCandidate> CreateGeminiToDeepSeekCandidates() =>
    [
        new(AiProviderNames.Gemini, "gemini-2.5-flash", "AIza-gemini-secret"),
        new(AiProviderNames.Gemini, "gemini-2.0-flash", "AIza-gemini-secret"),
        new(AiProviderNames.Gemini, "gemini-1.5-flash", "AIza-gemini-secret"),
        new(AiProviderNames.DeepSeek, "deepseek-reasoner", "sk-deepseek-secret")
    ];

    private static async IAsyncEnumerable<AiProviderStreamChunk> Chunks(params AiProviderStreamChunk[] items)
    {
        foreach (var item in items)
        {
            yield return item;
            await Task.CompletedTask;
        }
    }

    private static async IAsyncEnumerable<AiProviderStreamChunk> MidStreamThrowingChunks(
        AiProviderStreamChunk firstDelta,
        Exception exceptionToThrow)
    {
        yield return firstDelta;
        await Task.CompletedTask;
        throw exceptionToThrow;
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task ExecuteWithCascadeAsync_WhenAllGeminiModelsFailWithTransientStatus_FallsBackToDeepSeek(int transientStatus)
    {
        var client = new SequenceAiProviderClient((req, _) =>
        {
            if (req.Provider == AiProviderNames.Gemini)
            {
                return new AiProviderCompletionResult(
                    Success: false,
                    Content: null,
                    ReasoningContent: null,
                    ErrorMessage: $"Transient failure HTTP {transientStatus}",
                    StatusCode: transientStatus,
                    Provider: req.Provider,
                    ResolvedModel: req.Model,
                    PromptTokens: 0,
                    CompletionTokens: 0,
                    TotalTokens: 0);
            }

            return new AiProviderCompletionResult(
                Success: true,
                Content: "{\"title\":\"Handcrafted Wooden Desk Lamp\"}",
                ReasoningContent: "reasoned",
                ErrorMessage: null,
                StatusCode: 200,
                Provider: AiProviderNames.DeepSeek,
                ResolvedModel: req.Model,
                PromptTokens: 45,
                CompletionTokens: 25,
                TotalTokens: 70);
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var result = await invoker.ExecuteWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates());

        Assert.True(result.Success);
        Assert.Equal(AiProviderNames.DeepSeek, result.Provider);
        Assert.Equal("deepseek-reasoner", result.ResolvedModel);
        Assert.True(result.FallbackTriggered);
        Assert.NotNull(result.FallbackReason);
        Assert.Contains($"HTTP {transientStatus}", result.FallbackReason);
        Assert.Contains("Gemini/gemini-1.5-flash -> DeepSeek/deepseek-reasoner", result.FallbackReason);

        // 3 Gemini models * 2 retries + 1 DeepSeek attempt = 7
        Assert.Equal(7, client.RecordedRequests.Count);
        Assert.Equal(6, client.RecordedRequests.Count(r => r.Provider == AiProviderNames.Gemini));
        Assert.Single(client.RecordedRequests, r => r.Provider == AiProviderNames.DeepSeek);
    }

    [Fact]
    public async Task ExecuteWithCascadeAsync_WhenPrimaryModelReturns429AndBackupModelSucceeds_CascadesWithinSameProvider()
    {
        var client = new SequenceAiProviderClient((req, _) =>
        {
            if (req.Model == "gemini-2.5-flash")
            {
                return new AiProviderCompletionResult(false, null, null, "Quota exceeded", 429, req.Provider, req.Model, 0, 0, 0);
            }

            return new AiProviderCompletionResult(true, "Backup OK", null, null, 200, req.Provider, req.Model, 20, 10, 30);
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var result = await invoker.ExecuteWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates());

        Assert.True(result.Success);
        Assert.Equal(AiProviderNames.Gemini, result.Provider);
        Assert.Equal("gemini-2.0-flash", result.ResolvedModel);
        Assert.True(result.FallbackTriggered);
        Assert.Contains("gemini-2.5-flash -> Gemini/gemini-2.0-flash (HTTP 429)", result.FallbackReason);
        Assert.Equal(3, client.RecordedRequests.Count); // 2 retries on 2.5-flash + 1 on 2.0-flash
    }

    [Fact]
    public async Task ExecuteWithCascadeAsync_When404Received_AdvancesImmediatelyWithoutRetryLoop()
    {
        var client = new SequenceAiProviderClient((req, _) =>
        {
            if (req.Model == "gemini-2.5-flash")
            {
                return new AiProviderCompletionResult(false, null, null, "Model not found", 404, req.Provider, req.Model, 0, 0, 0);
            }

            return new AiProviderCompletionResult(true, "OK", null, null, 200, req.Provider, req.Model, 10, 5, 15);
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var result = await invoker.ExecuteWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates());

        Assert.True(result.Success);
        Assert.Equal("gemini-2.0-flash", result.ResolvedModel);
        Assert.True(result.FallbackTriggered);
        Assert.Single(client.RecordedRequests, r => r.Model == "gemini-2.5-flash");
        Assert.Single(client.RecordedRequests, r => r.Model == "gemini-2.0-flash");
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task ExecuteWithCascadeAsync_WhenAuthErrorReceived_DoesNotRetryOrCascade(int authStatus)
    {
        var client = new SequenceAiProviderClient((req, _) =>
            new AiProviderCompletionResult(false, null, null, "Invalid API key AIzaSySecretKey123456789", authStatus, req.Provider, req.Model, 0, 0, 0));

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var result = await invoker.ExecuteWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates());

        Assert.False(result.Success);
        Assert.Equal(authStatus, result.StatusCode);
        Assert.Single(client.RecordedRequests);
        Assert.DoesNotContain("AIzaSySecretKey123456789", result.ErrorMessage ?? string.Empty);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task StreamWithCascadeAsync_PreDeltaTransientFailure_FallsBackToSecondaryProviderAndEmitsFallbackEvent(int statusCode)
    {
        var client = new SequenceAiProviderClient(streamHandler: (req, _) =>
        {
            if (req.Provider == AiProviderNames.Gemini)
            {
                return Chunks(new AiProviderStreamChunk(
                    Success: false,
                    ErrorMessage: $"Upstream {statusCode}",
                    StatusCode: statusCode));
            }

            return Chunks(
                new AiProviderStreamChunk(true, Delta: "Hello "),
                new AiProviderStreamChunk(true, Delta: "Etsy!", IsCompleted: true, PromptTokens: 30, CompletionTokens: 12, TotalTokens: 42));
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var events = new List<AiGatewayStreamEvent>();

        await foreach (var ev in invoker.StreamWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates()))
        {
            events.Add(ev);
        }

        Assert.Equal(new[] { "fallback", "meta", "delta", "delta", "done" }, events.Select(e => e.EventType).ToArray());

        var fb = events[0];
        Assert.Equal(AiProviderNames.Gemini, fb.FromProvider);
        Assert.Equal("gemini-1.5-flash", fb.FromModel);
        Assert.Equal(AiProviderNames.DeepSeek, fb.Provider);
        Assert.Equal("deepseek-reasoner", fb.Model);
        Assert.Equal($"HTTP {statusCode}", fb.Reason);

        var done = events[^1];
        Assert.NotNull(done.Telemetry);
        Assert.True(done.Telemetry!.FallbackTriggered);
        Assert.Contains($"HTTP {statusCode}", done.Telemetry.FallbackReason);
        Assert.Equal(42, done.Telemetry.TotalTokens);
    }

    [Fact]
    public async Task StreamWithCascadeAsync_PreDelta404_AdvancesImmediatelyWithoutRetryLoop()
    {
        var client = new SequenceAiProviderClient(streamHandler: (req, _) =>
        {
            if (req.Model == "gemini-2.5-flash")
            {
                return Chunks(new AiProviderStreamChunk(false, ErrorMessage: "Not found", StatusCode: 404));
            }

            return Chunks(new AiProviderStreamChunk(true, Delta: "Recovered", IsCompleted: true, PromptTokens: 10, CompletionTokens: 5, TotalTokens: 15));
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in invoker.StreamWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates()))
        {
            events.Add(ev);
        }

        Assert.Single(client.RecordedRequests, r => r.Model == "gemini-2.5-flash");
        Assert.Single(client.RecordedRequests, r => r.Model == "gemini-2.0-flash");
        Assert.Contains(events, e => e.EventType == "fallback" && e.FromModel == "gemini-2.5-flash" && e.Model == "gemini-2.0-flash");
        Assert.Contains(events, e => e.EventType == "done" && e.Model == "gemini-2.0-flash");
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task StreamWithCascadeAsync_PreDeltaAuthError_FailsWithoutRetryingOrCascading(int authStatus)
    {
        var client = new SequenceAiProviderClient(streamHandler: (_, _) =>
            Chunks(new AiProviderStreamChunk(false, ErrorMessage: "Invalid key sk-ant-secret1234567890", StatusCode: authStatus)));

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in invoker.StreamWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates()))
        {
            events.Add(ev);
        }

        Assert.Single(client.RecordedRequests);
        var err = Assert.Single(events);
        Assert.Equal("error", err.EventType);
        Assert.Equal(authStatus, err.StatusCode);
        Assert.DoesNotContain("sk-ant-secret1234567890", err.ErrorMessage ?? string.Empty);
    }

    [Fact]
    public async Task StreamWithCascadeAsync_MidStreamFailureAfterDeltas_FailsCleanlyWithoutMixingOutputs()
    {
        var client = new SequenceAiProviderClient(streamHandler: (req, _) =>
        {
            if (req.Model == "gemini-2.5-flash")
            {
                return Chunks(
                    new AiProviderStreamChunk(true, Delta: "Partial first model "),
                    new AiProviderStreamChunk(false, ErrorMessage: "Upstream 503 mid-stream", StatusCode: 503));
            }

            return Chunks(new AiProviderStreamChunk(true, Delta: "Second model output", IsCompleted: true));
        });

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in invoker.StreamWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates()))
        {
            events.Add(ev);
        }

        Assert.Single(client.RecordedRequests);
        Assert.Equal(new[] { "meta", "delta", "error" }, events.Select(e => e.EventType).ToArray());
        Assert.DoesNotContain(events, e => e.Delta?.Contains("Second model") == true);
        Assert.DoesNotContain(events, e => e.EventType == "fallback");
        Assert.DoesNotContain(events, e => e.EventType == "done");
    }

    [Fact]
    public async Task StreamWithCascadeAsync_MidStreamExceptionAfterDeltas_FailsCleanlyWithoutMixingOutputs()
    {
        var client = new SequenceAiProviderClient(streamHandler: (_, _) =>
            MidStreamThrowingChunks(
                new AiProviderStreamChunk(true, Delta: "First chunk "),
                new TimeoutException("Socket timeout mid-stream")));

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var events = new List<AiGatewayStreamEvent>();
        await foreach (var ev in invoker.StreamWithCascadeAsync(CreateChatRequest(), CreateGeminiToDeepSeekCandidates()))
        {
            events.Add(ev);
        }

        Assert.Single(client.RecordedRequests);
        Assert.Equal(new[] { "meta", "delta", "error" }, events.Select(e => e.EventType).ToArray());
        Assert.Equal(504, events[^1].StatusCode);
    }

    [Theory]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash?key=AIzaSySecretTokenValue12345 failed")]
    [InlineData("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.secretPayload.sig failed")]
    [InlineData("Rejected sk-proj-abcdef1234567890xyz and sk-ant-secret1234567890")]
    [InlineData("Key evren_llm_secret987654 and xai-secret1234567890 invalid")]
    public void RedactSecrets_AndSanitizeApiErrorMessage_NeverLeakKeysOrBearerTokens(string raw)
    {
        var redacted = AiResilienceInvoker.RedactSecrets(raw);
        var sanitized = AiResilienceInvoker.SanitizeApiErrorMessage(raw, 401, "gemini-2.5-flash");

        Assert.DoesNotContain("AIzaSySecretTokenValue12345", redacted);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", redacted);
        Assert.DoesNotContain("sk-proj-abcdef1234567890xyz", redacted);
        Assert.DoesNotContain("sk-ant-secret1234567890", redacted);
        Assert.DoesNotContain("evren_llm_secret987654", redacted);
        Assert.DoesNotContain("xai-secret1234567890", redacted);

        Assert.DoesNotContain("AIzaSySecretTokenValue12345", sanitized);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", sanitized);
        Assert.DoesNotContain("sk-proj-abcdef1234567890xyz", sanitized);
        Assert.DoesNotContain("sk-ant-secret1234567890", sanitized);
        Assert.DoesNotContain("evren_llm_secret987654", sanitized);
        Assert.DoesNotContain("xai-secret1234567890", sanitized);
    }
}
