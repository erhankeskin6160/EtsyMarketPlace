namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

using System.Net;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Infrastructure.ListingOptimization;
using Xunit;

public sealed class GeminiListingApiClientTests
{
    private sealed class StaticResponseHandler(string responseBody) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody)
            });
        }
    }

    [Theory]
    [InlineData("gemini-2.5-flash", "test-api-key", "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"  \"}]}}]}", "Google Gemini")]
    [InlineData("gpt-4o", "test-api-key", "{\"choices\":[{\"message\":{\"content\":null}}]}", "OpenAI")]
    [InlineData("deepseek-chat", "test-api-key", "{\"choices\":[{\"message\":{\"content\":\"\"}}]}", "DeepSeek")]
    [InlineData("grok-3", "test-api-key", "{\"choices\":[{\"message\":{\"content\":\" \"}}]}", "Grok")]
    [InlineData("claude-3-7-sonnet", "test-api-key", "{\"content\":[{\"type\":\"text\",\"text\":\"  \"}]}", "Claude")]
    [InlineData("deepseek-v4.1-flash", "evren_llm_test_key", "{\"choices\":[{\"message\":{\"content\":\"\"}}]}", "Evren")]
    public async Task GenerateOptimizationJsonWithUsageAsync_RejectsEmptyContentFromEveryProvider(
        string model,
        string apiKey,
        string responseBody,
        string expectedProvider)
    {
        using var httpClient = new HttpClient(new StaticResponseHandler(responseBody));
        var sut = new GeminiListingApiClient(httpClient);

        var result = await sut.GenerateOptimizationJsonWithUsageAsync("system", "user", model, apiKey);

        Assert.False(result.Success);
        Assert.Null(result.Content);
        Assert.Contains(expectedProvider, result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("without user-visible content", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("gemini-2.5-flash", "{\"candidates\":[{\"content\":{\"parts\":[]}}]}")]
    [InlineData("gpt-4o", "{\"choices\":[{\"message\":{\"content\":\"\"}}]}")]
    public async Task GenerateVisionJsonAsync_RejectsEmptyContent(string model, string responseBody)
    {
        using var httpClient = new HttpClient(new StaticResponseHandler(responseBody));
        var sut = new GeminiListingApiClient(httpClient);

        var result = await sut.GenerateVisionJsonAsync(
            "system",
            "user",
            new[] { new VisionImageInput(null, new byte[] { 1, 2, 3 }) },
            model,
            "test-api-key");

        Assert.False(result.Success);
        Assert.Null(result.Content);
        Assert.Contains("without user-visible content", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GenerateOptimizationJsonWithUsageAsync_CombinesTextBlocksWithoutFailing()
    {
        const string expectedContent = "Generated answer";
        const string responseBody = "{\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"Generated\"},{\"type\":\"text\",\"text\":\"answer\"}]}}]}";
        using var httpClient = new HttpClient(new StaticResponseHandler(responseBody));
        var sut = new GeminiListingApiClient(httpClient);

        var result = await sut.GenerateOptimizationJsonWithUsageAsync("system", "user", "gpt-4o", "test-api-key");

        Assert.True(result.Success);
        Assert.Equal(string.Join(Environment.NewLine, "Generated", "answer"), result.Content);
    }
}