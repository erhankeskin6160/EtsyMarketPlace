namespace EtsyMarketPlace.Api.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class CorsAndRateLimitingTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    public CorsAndRateLimitingTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private static CorsOriginPolicy.Settings BuildCorsSettings(
        bool isDevelopment,
        string[]? allowedOrigins = null,
        bool? allowLocalhost = null,
        bool? allowChromeExtensions = null,
        string[]? allowedExtensionIds = null)
    {
        var dict = new Dictionary<string, string?>();
        if (allowedOrigins is not null)
        {
            for (int i = 0; i < allowedOrigins.Length; i++)
                dict[$"Cors:AllowedOrigins:{i}"] = allowedOrigins[i];
        }
        if (allowLocalhost.HasValue)
            dict["Cors:AllowLocalhost"] = allowLocalhost.Value.ToString();
        if (allowChromeExtensions.HasValue)
            dict["Cors:AllowChromeExtensions"] = allowChromeExtensions.Value.ToString();
        if (allowedExtensionIds is not null)
        {
            for (int i = 0; i < allowedExtensionIds.Length; i++)
                dict[$"Cors:AllowedChromeExtensionIds:{i}"] = allowedExtensionIds[i];
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
        return CorsOriginPolicy.FromConfiguration(config, isDevelopment);
    }

    [Fact]
    public void CorsPolicy_AllowsConfiguredOrigin_AndBlocksUntrustedOrigin()
    {
        var settings = BuildCorsSettings(
            isDevelopment: false,
            allowedOrigins: ["https://app.etsymarketplace.com/", "https://chatgpt.com"]);

        Assert.True(CorsOriginPolicy.IsOriginAllowed("https://app.etsymarketplace.com", settings));
        Assert.True(CorsOriginPolicy.IsOriginAllowed("https://chatgpt.com", settings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("https://evil.example.com", settings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("http://app.etsymarketplace.com", settings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("null", settings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("javascript:alert(1)", settings));
    }

    [Fact]
    public void CorsPolicy_BlocksLocalhostInProduction_AndBlocksSubdomainSpoofingInDevelopment()
    {
        var prodSettings = BuildCorsSettings(isDevelopment: false, allowLocalhost: false);
        Assert.False(CorsOriginPolicy.IsOriginAllowed("http://localhost:4300", prodSettings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("http://127.0.0.1:4300", prodSettings));

        var devSettings = BuildCorsSettings(isDevelopment: true);
        Assert.True(CorsOriginPolicy.IsOriginAllowed("http://localhost:4300", devSettings));
        Assert.True(CorsOriginPolicy.IsOriginAllowed("http://127.0.0.1:4300", devSettings));
        // Subdomain spoofing kesinlikle engellenmelidir
        Assert.False(CorsOriginPolicy.IsOriginAllowed("http://localhost.evil.com", devSettings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("https://evil-localhost.com", devSettings));
    }

    [Fact]
    public void CorsPolicy_ChromeExtensions_RespectValidFormatAndOptionalIdAllowlist()
    {
        const string validExtId = "abcdefghijklmnopabcdefghijklmnop"; // 32 char a-p
        const string otherExtId = "ponmlkjihgfedcbaponmlkjihgfedcba";

        var openExtSettings = BuildCorsSettings(isDevelopment: false, allowChromeExtensions: true);
        Assert.True(CorsOriginPolicy.IsOriginAllowed($"chrome-extension://{validExtId}", openExtSettings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed("chrome-extension://not-valid-id", openExtSettings));

        var pinnedExtSettings = BuildCorsSettings(
            isDevelopment: false,
            allowChromeExtensions: true,
            allowedExtensionIds: [validExtId]);
        Assert.True(CorsOriginPolicy.IsOriginAllowed($"chrome-extension://{validExtId}", pinnedExtSettings));
        Assert.False(CorsOriginPolicy.IsOriginAllowed($"chrome-extension://{otherExtId}", pinnedExtSettings));

        var disabledExtSettings = BuildCorsSettings(isDevelopment: false, allowChromeExtensions: false);
        Assert.False(CorsOriginPolicy.IsOriginAllowed($"chrome-extension://{validExtId}", disabledExtSettings));
    }

    [Fact]
    public async Task LiveApi_Cors_AllowsWhitelistedOrigin_AndOmitsHeaderForEvilOrigin()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Cors:AllowedOrigins:0", "https://chatgpt.com");
            builder.UseSetting("Cors:AllowLocalhost", "false");
        });
        var client = factory.CreateClient();

        using var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        allowedReq.Headers.Add("Origin", "https://chatgpt.com");
        var allowedRes = await client.SendAsync(allowedReq);
        Assert.Equal(HttpStatusCode.OK, allowedRes.StatusCode);
        Assert.True(allowedRes.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedVals));
        Assert.Equal("https://chatgpt.com", allowedVals.Single());

        using var blockedReq = new HttpRequestMessage(HttpMethod.Get, "/health");
        blockedReq.Headers.Add("Origin", "https://evil.example.com");
        var blockedRes = await client.SendAsync(blockedReq);
        Assert.Equal(HttpStatusCode.OK, blockedRes.StatusCode);
        Assert.False(blockedRes.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task LiveApi_AuthLogin_ExceedingRateLimit_Returns429WithRetryAfterJson()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Security:RateLimiting:Enabled", "true");
            builder.UseSetting("Security:RateLimiting:AuthPermitLimit", "3");
            builder.UseSetting("Security:RateLimiting:AuthWindowSeconds", "60");
        });
        var client = factory.CreateClient();

        for (int i = 0; i < 3; i++)
        {
            using var body = new StringContent("{\"usernameOrEmail\":\"\",\"password\":\"\"}", Encoding.UTF8, "application/json");
            var res = await client.PostAsync("/api/auth/login", body);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
        }

        using var fourthBody = new StringContent("{\"usernameOrEmail\":\"\",\"password\":\"\"}", Encoding.UTF8, "application/json");
        var limitedRes = await client.PostAsync("/api/auth/login", fourthBody);

        Assert.Equal(HttpStatusCode.TooManyRequests, limitedRes.StatusCode);
        Assert.True(limitedRes.Headers.Contains("Retry-After"));
        var json = await limitedRes.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("RATE_LIMIT_EXCEEDED", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task LiveApi_AiGateway_ExceedingRateLimit_Returns429TooManyRequests()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Security:RateLimiting:Enabled", "true");
            builder.UseSetting("Security:RateLimiting:AiPermitLimit", "2");
            builder.UseSetting("Security:RateLimiting:AiWindowSeconds", "60");
        });
        var client = TestAuthHelper.CreateAuthenticatedClient(
            factory,
            userId: "rate-limit-ai-user",
            securityStamp: "rl-ai-stamp");

        for (int i = 0; i < 2; i++)
        {
            using var body = new StringContent("{\"baseUrl\":\"\",\"apiKey\":\"\"}", Encoding.UTF8, "application/json");
            var res = await client.PostAsync("/api/ai/evren/test-connection", body);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
        }

        using var thirdBody = new StringContent("{\"baseUrl\":\"\",\"apiKey\":\"\"}", Encoding.UTF8, "application/json");
        var limitedRes = await client.PostAsync("/api/ai/evren/test-connection", thirdBody);

        Assert.Equal(HttpStatusCode.TooManyRequests, limitedRes.StatusCode);
    }

    [Fact]
    public async Task LiveApi_HealthEndpoint_IsExemptFromGlobalRateLimiter()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Security:RateLimiting:Enabled", "true");
            builder.UseSetting("Security:RateLimiting:GlobalPermitLimit", "10");
            builder.UseSetting("Security:RateLimiting:GlobalWindowSeconds", "60");
        });
        var client = factory.CreateClient();

        for (int i = 0; i < 15; i++)
        {
            var res = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }
    }
}
