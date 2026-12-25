using System;

namespace EtsyMarketPlace.Application.ListingOptimization;

/// <summary>
/// İlan AI uç noktaları için sağlayıcı bazlı API anahtarı çözümleyicisi.
/// Gemini dışı sağlayıcılar (DeepSeek, OpenAI, Claude, Grok vb.) için Gemini anahtarının sızmasını kesin olarak engeller.
/// </summary>
public static class AiProviderApiKeyResolver
{
    public static string Resolve(
        string? provider,
        string? requestApiKey,
        string? geminiHeaderKey,
        string? configuredGeminiKey)
    {
        if (!string.IsNullOrWhiteSpace(requestApiKey))
        {
            return requestApiKey.Trim();
        }

        var isGeminiOrDefault = string.IsNullOrWhiteSpace(provider)
            || provider.Contains("Gemini", StringComparison.OrdinalIgnoreCase);

        if (!isGeminiOrDefault)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(geminiHeaderKey))
        {
            return geminiHeaderKey.Trim();
        }

        return configuredGeminiKey?.Trim() ?? string.Empty;
    }
}
