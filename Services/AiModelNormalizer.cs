namespace SimilarProductsWinForms.Services;

using AppAiModelNormalizer = EtsyMarketPlace.Application.AiGateway.AiModelNormalizer;

internal static class AiModelNormalizer
{
    public static string NormalizeGeminiTextModel(string? model) =>
        AppAiModelNormalizer.NormalizeGeminiTextModel(model);

    public static string NormalizeGeminiImageModel(string? model) =>
        AppAiModelNormalizer.NormalizeGeminiImageModel(model);

    public static string NormalizeOpenAiTextModel(string? model) =>
        AppAiModelNormalizer.NormalizeOpenAiTextModel(model);

    public static string NormalizeOpenAiImageModel(string? model) =>
        AppAiModelNormalizer.NormalizeOpenAiImageModel(model);

    public static string NormalizeClaudeTextModel(string? model) =>
        AppAiModelNormalizer.NormalizeClaudeTextModel(model);

    public static string NormalizeDeepSeekModel(string? model) =>
        AppAiModelNormalizer.NormalizeDeepSeekModel(model);

    public static string NormalizeGrokModel(string? model) =>
        AppAiModelNormalizer.NormalizeGrokModel(model);

    public static string NormalizeEvrenModel(string? model) =>
        AppAiModelNormalizer.NormalizeEvrenModel(model);

    public static string NormalizeForProvider(string? provider, string? model) =>
        AppAiModelNormalizer.NormalizeForProvider(provider, model);
}
