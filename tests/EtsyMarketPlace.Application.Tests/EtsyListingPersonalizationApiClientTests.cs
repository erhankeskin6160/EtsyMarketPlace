using System.Net;
using System.Reflection;
using System.Linq;
using System.Text.Json;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace EtsyMarketPlace.Application.Tests;

public sealed class EtsyListingPersonalizationApiClientTests
{
    private sealed class StubEtsyTokenStore : IEtsyTokenStore
    {
        public Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<EtsyOAuthToken?>(new EtsyOAuthToken("access-token", "refresh-token", DateTimeOffset.UtcNow.AddHours(1)));

        public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EtsyConnectedShopDto>>(Array.Empty<EtsyConnectedShopDto>());
    }

    private sealed class CapturingHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    [Fact]
    public async Task UpdateListingPersonalizationQuestionsAsync_PostsAuthenticatedSnakeCaseQuestionPayload()
    {
        string? requestUrl = null;
        string? requestMethod = null;
        string? authorization = null;
        string? apiKey = null;
        string? requestBody = null;
        using var httpClient = new HttpClient(new CapturingHttpMessageHandler(async (request, cancellationToken) =>
        {
            requestUrl = request.RequestUri?.AbsoluteUri;
            requestMethod = request.Method.Method;
            authorization = request.Headers.Authorization?.ToString();
            apiKey = request.Headers.GetValues("x-api-key").Single();
            requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var settings = DispatchProxy.Create<IShopSettingsRepository, EtsyListingShopSettingsProxy>();
        var oauth = DispatchProxy.Create<IEtsyOAuthService, UnusedEtsyOAuthServiceProxy>();
        var configuration = DispatchProxy.Create<IConfiguration, UnusedConfigurationProxy>();
        var client = new EtsyListingApiClient(
            httpClient,
            new StubEtsyTokenStore(),
            oauth,
            settings,
            configuration);

        var result = await client.UpdateListingPersonalizationQuestionsAsync(
            "53236321",
            99887766,
            [new ListingPersonalizationQuestionInput("Add an engraved name?", "text_input", false, "Enter the name", 32, [], 0.29m)],
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, result.Count);
        Assert.Equal("POST", requestMethod);
        Assert.Equal("https://api.etsy.com/v3/application/shops/53236321/listings/99887766/personalization?supports_multiple_personalization_questions=true", requestUrl);
        Assert.Equal("Bearer access-token", authorization);
        Assert.Equal("test-key:test-secret", apiKey);

        using var document = JsonDocument.Parse(requestBody!);
        var questions = document.RootElement.GetProperty("personalization_questions");
        var question = Assert.Single(questions.EnumerateArray());
        Assert.Equal("Add an engraved name?", question.GetProperty("question_text").GetString());
        Assert.Equal("text_input", question.GetProperty("question_type").GetString());
        Assert.False(question.GetProperty("required").GetBoolean());
        Assert.Equal(32, question.GetProperty("max_allowed_characters").GetInt32());
        Assert.Equal(0.29m, question.GetProperty("add_on_price").GetDecimal());
    }

    [Fact]
    public async Task UpdateListingPersonalizationQuestionsAsync_SerializesDropdownOptionsAsLabelObjects()
    {
        string? requestBody = null;
        using var httpClient = new HttpClient(new CapturingHttpMessageHandler(async (request, cancellationToken) =>
        {
            requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var settings = DispatchProxy.Create<IShopSettingsRepository, EtsyListingShopSettingsProxy>();
        var oauth = DispatchProxy.Create<IEtsyOAuthService, UnusedEtsyOAuthServiceProxy>();
        var configuration = DispatchProxy.Create<IConfiguration, UnusedConfigurationProxy>();
        var client = new EtsyListingApiClient(httpClient, new StubEtsyTokenStore(), oauth, settings, configuration);

        var result = await client.UpdateListingPersonalizationQuestionsAsync(
            "53236321",
            99887766,
            [new ListingPersonalizationQuestionInput("Color", "dropdown", true, "should be dropped", 64, ["Red", "Blue", "A very long colour label over twenty"], 5m)],
            CancellationToken.None);

        Assert.True(result.Success);

        using var document = JsonDocument.Parse(requestBody!);
        var question = Assert.Single(document.RootElement.GetProperty("personalization_questions").EnumerateArray());
        Assert.Equal("dropdown", question.GetProperty("question_type").GetString());
        Assert.True(question.GetProperty("required").GetBoolean());
        Assert.False(question.TryGetProperty("instructions", out _));
        Assert.False(question.TryGetProperty("max_allowed_characters", out _));
        Assert.False(question.TryGetProperty("add_on_price", out _));

        var options = question.GetProperty("options").EnumerateArray().ToList();
        Assert.Equal(3, options.Count);
        Assert.All(options, o => Assert.Equal(JsonValueKind.Object, o.ValueKind));
        Assert.Equal("Red", options[0].GetProperty("label").GetString());
        Assert.Equal("Blue", options[1].GetProperty("label").GetString());
        Assert.True(options[2].GetProperty("label").GetString()!.Length <= 20);
    }
}

public class EtsyListingShopSettingsProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.Name == nameof(IShopSettingsRepository.GetRawEtsyAppCredentialsAsync)
            ? Task.FromResult(("test-key", "test-secret", "https://localhost/callback"))
            : throw new NotSupportedException($"Unexpected settings call: {targetMethod?.Name}");
}

public class UnusedEtsyOAuthServiceProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new NotSupportedException($"Unexpected OAuth call: {targetMethod?.Name}");
}

public class UnusedConfigurationProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new NotSupportedException($"Unexpected configuration call: {targetMethod?.Name}");
}
