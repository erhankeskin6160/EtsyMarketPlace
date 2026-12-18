namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System.Net;
using System.Text.Json;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Infrastructure.AiGateway;
using Xunit;

public sealed class EvrenLlmApiClientTests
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
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"  \",\"reasoning_content\":\"private reasoning\"}}],\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":4,\"total_tokens\":16}}", false, null, 16)]
    [InlineData("{\"choices\":[{\"message\":{\"content\":null,\"reasoning_content\":\"private reasoning\"}}]}", false, null, 0)]
    [InlineData("{\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"Hello\"},{\"type\":\"text\",\"text\":\"world\"}]}}]}", true, "Hello\nworld", 0)]
    public async Task SendChatCompletionAsync_RequiresUserVisibleContent(string responseBody, bool expectedSuccess, string? expectedContent, int expectedTotalTokens)
    {
        using var httpClient = new HttpClient(new StaticResponseHandler(responseBody));
        var sut = new EvrenLlmApiClient(httpClient);
        var command = new EvrenChatCompletionCommand(
            ApiKey: "evren_llm_test_key",
            Model: "deepseek-v4.1-flash",
            Messages: new[]
            {
                new EvrenChatMessageDto("user", JsonSerializer.SerializeToElement("Test prompt"))
            },
            JsonMode: true);

        var result = await sut.SendChatCompletionAsync(command);

        Assert.Equal(expectedSuccess, result.Success);
        Assert.Equal(expectedContent?.Replace("\n", Environment.NewLine), result.Content);
        Assert.Equal(expectedTotalTokens, result.TotalTokens);
        Assert.Equal(200, result.StatusCode);
        if (!expectedSuccess)
        {
            Assert.Contains("içeriği boş", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.ReasoningContent);
        }
    }
}