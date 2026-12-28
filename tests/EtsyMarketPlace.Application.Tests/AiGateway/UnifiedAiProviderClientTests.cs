namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Infrastructure.AiGateway;
using Xunit;

public sealed class UnifiedAiProviderClientTests
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        public List<(Uri? Uri, string? AuthHeader, string? XApiKey, string? Body)> CapturedRequests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;

            string? xApiKey = request.Headers.TryGetValues("X-API-Key", out var vals)
                ? string.Join(",", vals)
                : null;

            CapturedRequests.Add((
                request.RequestUri,
                request.Headers.Authorization?.ToString(),
                xApiKey,
                body));

            return await handler(request, body, cancellationToken);
        }
    }

    private static AiToolDefinitionDto CreateSampleTool()
    {
        using var doc = JsonDocument.Parse("""{"type":"object","properties":{"shopId":{"type":"string"}},"required":["shopId"]}""");
        return new AiToolDefinitionDto("get_shop_stats", "Fetches shop KPIs", doc.RootElement.Clone());
    }

    private static HttpResponseMessage CreateSseResponse(params string[] sseLines)
    {
        var sb = new StringBuilder();
        foreach (var line in sseLines)
        {
            sb.Append(line).Append('\n');
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString())))
        };
    }

    [Fact]
    public async Task DeepSeekReasoner_OmitsToolsTemperatureAndResponseFormat_WhileDeepSeekChatIncludesThem()
    {
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"choices":[{"message":{"role":"assistant","content":"OK","reasoning_content":"step 1"}}],"usage":{"prompt_tokens":10,"completion_tokens":5,"total_tokens":15}}""",
                Encoding.UTF8,
                "application/json")
        }));

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);
        var tool = CreateSampleTool();

        var reasonerResult = await sut.CompleteAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.DeepSeek,
            Model: "deepseek-reasoner",
            ApiKey: "sk-deepseek-test-123456",
            SystemPrompt: "System",
            Messages: [new AiChatMessageDto("user", "Analyze")],
            Temperature: 0.7,
            MaxTokens: 1000,
            JsonMode: true,
            Tools: [tool]));

        Assert.True(reasonerResult.Success);
        using (var doc = JsonDocument.Parse(handler.CapturedRequests[0].Body!))
        {
            var root = doc.RootElement;
            Assert.Equal("deepseek-reasoner", root.GetProperty("model").GetString());
            Assert.False(root.TryGetProperty("tools", out _));
            Assert.False(root.TryGetProperty("tool_choice", out _));
            Assert.False(root.TryGetProperty("temperature", out _));
            Assert.False(root.TryGetProperty("response_format", out _));
        }

        var chatResult = await sut.CompleteAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.DeepSeek,
            Model: "deepseek-chat",
            ApiKey: "sk-deepseek-test-123456",
            SystemPrompt: "System",
            Messages: [new AiChatMessageDto("user", "Analyze")],
            Temperature: 0.7,
            MaxTokens: 1000,
            JsonMode: true,
            Tools: [tool]));

        Assert.True(chatResult.Success);
        using (var doc2 = JsonDocument.Parse(handler.CapturedRequests[1].Body!))
        {
            var root2 = doc2.RootElement;
            Assert.Equal("deepseek-chat", root2.GetProperty("model").GetString());
            Assert.True(root2.TryGetProperty("tools", out _));
            Assert.True(root2.TryGetProperty("tool_choice", out _));
            Assert.True(root2.TryGetProperty("temperature", out _));
            Assert.True(root2.TryGetProperty("response_format", out _));
        }
    }

    [Theory]
    [InlineData(AiProviderNames.OpenAI, "gpt-4o", "https://api.openai.com/v1/chat/completions")]
    [InlineData(AiProviderNames.Grok, "grok-3", "https://api.x.ai/v1/chat/completions")]
    [InlineData(AiProviderNames.Evren, "deepseek-v4.1-flash", "https://evren-llmapi.ssyz.org.tr/v1/chat/completions")]
    public async Task StreamOpenAiCompatible_StitchesMultiChunkToolCalls_AndFallsBackWhenUsageOmitted(
        string provider,
        string model,
        string expectedUrl)
    {
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(CreateSseResponse(
            """data: {"choices":[{"delta":{"role":"assistant","content":null,"tool_calls":[{"index":0,"id":"call_abc","type":"function","function":{"name":"get_shop_stats","arguments":""}}]}}]}""",
            "",
            """data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"shopId\":"}}]}}]}""",
            "",
            """data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"53236321\"}"}}]}}]}""",
            "",
            "data: [DONE]",
            "")));

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);

        var chunks = new List<AiProviderStreamChunk>();
        await foreach (var c in sut.StreamAsync(new AiProviderCompletionRequest(
            Provider: provider,
            Model: model,
            ApiKey: "evren_llm_testkey_123456",
            SystemPrompt: "You are a store assistant.",
            Messages: [new AiChatMessageDto("user", "Get stats")],
            Tools: [CreateSampleTool()])))
        {
            chunks.Add(c);
        }

        Assert.Equal(expectedUrl, handler.CapturedRequests[0].Uri?.ToString());
        if (provider == AiProviderNames.Evren)
        {
            Assert.Equal("evren_llm_testkey_123456", handler.CapturedRequests[0].XApiKey);
        }

        var completed = Assert.Single(chunks, c => c.IsCompleted);
        Assert.True(completed.Success);
        var tc = Assert.Single(completed.ToolCalls!);
        Assert.Equal("call_abc", tc.Id);
        Assert.Equal("get_shop_stats", tc.Name);
        Assert.Equal("53236321", tc.Arguments.GetProperty("shopId").GetString());

        // Fallback usage estimation when upstream omits usage chunk
        Assert.True(completed.PromptTokens > 0);
        Assert.True(completed.CompletionTokens > 0);
        Assert.Equal(completed.PromptTokens + completed.CompletionTokens, completed.TotalTokens);
    }

    [Fact]
    public async Task StreamClaude_ParsesDeltasToolUseJsonStitching_AndExtractsUsageOrFallsBack()
    {
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(CreateSseResponse(
            "event: message_start",
            """data: {"type":"message_start","message":{"usage":{"input_tokens":85}}}""",
            "",
            "event: content_block_start",
            """data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
            "",
            "event: content_block_delta",
            """data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Analiz "}}""",
            "",
            "event: content_block_start",
            """data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_1","name":"get_shop_stats","input":{}}}""",
            "",
            "event: content_block_delta",
            """data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"shopId\":\"53"}}""",
            "",
            "event: content_block_delta",
            """data: {"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"236321\"}"}}""",
            "",
            "event: message_delta",
            """data: {"type":"message_delta","usage":{"output_tokens":34}}""",
            "",
            "event: message_stop",
            """data: {"type":"message_stop"}""",
            "")));

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);

        var chunks = new List<AiProviderStreamChunk>();
        await foreach (var c in sut.StreamAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.Claude,
            Model: "claude-3-7-sonnet-20250219",
            ApiKey: "sk-ant-testkey-123456",
            SystemPrompt: "System",
            Messages: [new AiChatMessageDto("user", "Inspect shop")],
            Tools: [CreateSampleTool()])))
        {
            chunks.Add(c);
        }

        Assert.Equal("Analiz ", string.Concat(chunks.Where(c => c.Delta != null).Select(c => c.Delta)));
        var completed = Assert.Single(chunks, c => c.IsCompleted);
        Assert.Equal(85, completed.PromptTokens);
        Assert.Equal(34, completed.CompletionTokens);
        Assert.Equal(119, completed.TotalTokens);

        var tc = Assert.Single(completed.ToolCalls!);
        Assert.Equal("toolu_1", tc.Id);
        Assert.Equal("get_shop_stats", tc.Name);
        Assert.Equal("53236321", tc.Arguments.GetProperty("shopId").GetString());
    }

    [Fact]
    public async Task StreamGemini_ParsesTextThoughtFunctionCall_AndFallsBackWhenUsageMetadataOmitted()
    {
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(CreateSseResponse(
            """data: {"candidates":[{"content":{"parts":[{"text":"Thinking...","thought":true},{"text":"Merhaba!"}]}}]}""",
            "",
            """data: {"candidates":[{"content":{"parts":[{"functionCall":{"name":"get_shop_stats","args":{"shopId":"53236321"}}}]}}]}""",
            "")));

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);

        var chunks = new List<AiProviderStreamChunk>();
        await foreach (var c in sut.StreamAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.Gemini,
            Model: "gemini-2.5-flash",
            ApiKey: "AIzaSyGeminiTestKey123456",
            SystemPrompt: "System",
            Messages: [new AiChatMessageDto("user", "Merhaba")],
            Tools: [CreateSampleTool()])))
        {
            chunks.Add(c);
        }

        Assert.Contains("alt=sse", handler.CapturedRequests[0].Uri?.Query ?? string.Empty);
        var deltaChunk = Assert.Single(chunks, c => !c.IsCompleted);
        Assert.Equal("Merhaba!", deltaChunk.Delta);
        Assert.Equal("Thinking...", deltaChunk.ReasoningDelta);

        var completed = Assert.Single(chunks, c => c.IsCompleted);
        var tc = Assert.Single(completed.ToolCalls!);
        Assert.Equal("get_shop_stats", tc.Name);
        Assert.Equal("53236321", tc.Arguments.GetProperty("shopId").GetString());

        // Fallback usage estimation when usageMetadata omitted
        Assert.True(completed.PromptTokens > 0);
        Assert.True(completed.CompletionTokens > 0);
        Assert.Equal(completed.PromptTokens + completed.CompletionTokens, completed.TotalTokens);
    }

    [Fact]
    public async Task StreamAndComplete_RedactsGeminiQueryKeysAndBearerTokensOnErrors()
    {
        const string geminiSecret = "AIzaSyTopSecretGeminiKey987654";
        const string bearerSecret = "eyJhbGciOiJIUzI1NiJ9.topSecretPayload.sig";

        var handler = new StubHttpMessageHandler((_, _, _) =>
            throw new HttpRequestException(
                $"Connection failed to https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:streamGenerateContent?alt=sse&key={geminiSecret} with Authorization: Bearer {bearerSecret}"));

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);

        var complete = await sut.CompleteAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.Gemini,
            Model: "gemini-2.5-flash",
            ApiKey: geminiSecret,
            SystemPrompt: null,
            Messages: [new AiChatMessageDto("user", "Ping")]));

        Assert.False(complete.Success);
        Assert.Equal(502, complete.StatusCode);
        Assert.DoesNotContain(geminiSecret, complete.ErrorMessage ?? string.Empty);
        Assert.DoesNotContain(bearerSecret, complete.ErrorMessage ?? string.Empty);

        var streamChunks = new List<AiProviderStreamChunk>();
        await foreach (var c in sut.StreamAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.Gemini,
            Model: "gemini-2.5-flash",
            ApiKey: geminiSecret,
            SystemPrompt: null,
            Messages: [new AiChatMessageDto("user", "Ping")])))
        {
            streamChunks.Add(c);
        }

        var errChunk = Assert.Single(streamChunks);
        Assert.False(errChunk.Success);
        Assert.DoesNotContain(geminiSecret, errChunk.ErrorMessage ?? string.Empty);
        Assert.DoesNotContain(bearerSecret, errChunk.ErrorMessage ?? string.Empty);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task UpstreamAuthFailures_PreserveStatusCodeForGateway502Mapping_AndRedactSecrets(int statusCode)
    {
        const string geminiSecret = "AIzaSyInvalidUpstreamKey99999";
        const string openAiSecret = "sk-proj-invalidUpstreamKey88888";

        var handler = new StubHttpMessageHandler((req, _, _) =>
        {
            var body = req.RequestUri?.Host.Contains("googleapis.com", StringComparison.OrdinalIgnoreCase) == true
                ? JsonSerializer.Serialize(new
                {
                    error = new
                    {
                        code = statusCode,
                        message = $"API key invalid at ?key={geminiSecret}"
                    }
                })
                : JsonSerializer.Serialize(new
                {
                    error = new
                    {
                        message = $"Incorrect API key provided: {openAiSecret}"
                    }
                });

            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        });

        using var httpClient = new HttpClient(handler);
        var sut = new UnifiedAiProviderClient(httpClient);

        var complete = await sut.CompleteAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.OpenAI,
            Model: "gpt-4o",
            ApiKey: openAiSecret,
            SystemPrompt: null,
            Messages: [new AiChatMessageDto("user", "Ping")]));

        Assert.False(complete.Success);
        Assert.Equal(statusCode, complete.StatusCode);
        Assert.DoesNotContain(openAiSecret, complete.ErrorMessage ?? string.Empty);

        var streamChunks = new List<AiProviderStreamChunk>();
        await foreach (var c in sut.StreamAsync(new AiProviderCompletionRequest(
            Provider: AiProviderNames.Gemini,
            Model: "gemini-2.5-flash",
            ApiKey: geminiSecret,
            SystemPrompt: null,
            Messages: [new AiChatMessageDto("user", "Ping")])))
        {
            streamChunks.Add(c);
        }

        var streamErr = Assert.Single(streamChunks);
        Assert.False(streamErr.Success);
        Assert.Equal(statusCode, streamErr.StatusCode);
        Assert.DoesNotContain(geminiSecret, streamErr.ErrorMessage ?? string.Empty);

        var testRes = await sut.TestConnectionAsync(AiProviderNames.Gemini, geminiSecret, "gemini-2.5-flash");
        Assert.False(testRes.Success);
        Assert.DoesNotContain(geminiSecret, testRes.Message);
    }
}
