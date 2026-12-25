using EtsyMarketPlace.Application.ListingOptimization;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

public sealed class AiProviderApiKeyResolverTests
{
    [Fact]
    public void Resolve_PrefersExplicitRequestKeyForAnyProvider()
    {
        var key = AiProviderApiKeyResolver.Resolve("DeepSeek", "  sk-ds-explicit  ", "AIza-header", "AIza-config");
        Assert.Equal("sk-ds-explicit", key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Gemini")]
    [InlineData("gemini-2.5-flash")]
    public void Resolve_FallsBackToHeaderThenConfigOnlyForGeminiOrDefault(string? provider)
    {
        Assert.Equal("AIza-header", AiProviderApiKeyResolver.Resolve(provider, null, "  AIza-header ", "AIza-config"));
        Assert.Equal("AIza-config", AiProviderApiKeyResolver.Resolve(provider, "", "   ", " AIza-config "));
    }

    [Theory]
    [InlineData("DeepSeek")]
    [InlineData("OpenAI")]
    [InlineData("Claude")]
    [InlineData("Grok")]
    public void Resolve_NeverLeaksGeminiHeaderOrConfigToNonGeminiProviders(string provider)
    {
        var key = AiProviderApiKeyResolver.Resolve(provider, "", "AIza-header-secret", "AIza-config-secret");
        Assert.Equal(string.Empty, key);
    }
}
