namespace EtsyMarketPlace.Infrastructure.Shopier;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Shopier;
using Microsoft.Extensions.Configuration;

public sealed class ShopierListingTranslator : IShopierListingTranslator
{
    private const string DefaultModel = "gemini-2.5-flash";

    private readonly IGeminiListingApiClient _llmClient;
    private readonly IShopSettingsRepository _settingsRepository;
    private readonly IConfiguration _config;

    public ShopierListingTranslator(
        IGeminiListingApiClient llmClient,
        IShopSettingsRepository settingsRepository,
        IConfiguration config)
    {
        _llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public async Task<ShopierTranslationResult> TranslateToTurkishAsync(
        string shopId,
        string englishTitle,
        string englishDescription,
        IReadOnlyList<string> tags,
        string? modelOverride = null,
        string? apiKeyOverride = null,
        CancellationToken cancellationToken = default)
    {
        var (model, apiKey) = await ResolveAiCredentialsAsync(shopId, modelOverride, apiKeyOverride, cancellationToken);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ShopierTranslationResult(
                Success: false,
                TurkishTitle: string.Empty,
                TurkishDescription: string.Empty,
                Warnings: [],
                Provider: "AI",
                Model: model,
                ErrorMessage: "Türkçe çeviri için AI API anahtarı bulunamadı. Lütfen Ayarlar > AI Modelleri bölümünden bir anahtar kaydedin.");
        }

        const string systemInstruction = """
            Sen Türkiye e-ticaret pazarı (Shopier) için uzman bir ürün metni çevirmeni ve SEO editörüsün.
            Sana verilen İngilizce Etsy ilan başlığını, açıklamasını ve etiketlerini doğal, güven veren ve satış odaklı Türkçe'ye çevir.
            Kurallar:
            1. Başlık en fazla 140 karakter olmalıdır; ana ürün adı en başta yer almalıdır.
            2. Açıklama anlaşılır paragraflar ve maddeler halinde Türkçe yazılmalıdır; ölçü/malzeme/kargo/bakım bilgilerini koru.
            3. Etsy'ye özgü ifadeleri ("Etsy shop", "Free US shipping" vb.) Türkiye'de müşteriyi yanıltmaması için temizle veya doğal Türkçe karşılığına uyarla.
            4. Sadece aşağıdaki JSON şemasını döndür, başka hiçbir metin ekleme:
            {
              "turkishTitle": "...",
              "turkishDescription": "...",
              "warnings": ["varsa uyarılar"]
            }
            """;

        var tagsText = tags != null && tags.Count > 0 ? string.Join(", ", tags) : "(yok)";
        var userPrompt = $"""
            Orijinal Etsy Başlığı:
            {englishTitle}

            Etiketler:
            {tagsText}

            Orijinal Etsy Açıklaması:
            {englishDescription}
            """;

        var llmResult = await _llmClient.GenerateOptimizationJsonWithUsageAsync(
            systemInstruction,
            userPrompt,
            model,
            apiKey,
            maxOutputTokens: 2048,
            cancellationToken);

        if (!llmResult.Success || string.IsNullOrWhiteSpace(llmResult.Content))
        {
            return new ShopierTranslationResult(
                Success: false,
                TurkishTitle: string.Empty,
                TurkishDescription: string.Empty,
                Warnings: [],
                Provider: llmResult.Provider,
                Model: llmResult.ResolvedModel,
                ErrorMessage: llmResult.ErrorMessage ?? "AI çeviri yanıtı boş döndü.");
        }

        try
        {
            var cleanedJson = StripCodeFences(llmResult.Content);
            using var doc = JsonDocument.Parse(cleanedJson);
            var root = doc.RootElement;

            var trTitle = root.TryGetProperty("turkishTitle", out var tProp) && tProp.ValueKind == JsonValueKind.String
                ? tProp.GetString()?.Trim() ?? string.Empty
                : string.Empty;

            var trDesc = root.TryGetProperty("turkishDescription", out var dProp) && dProp.ValueKind == JsonValueKind.String
                ? dProp.GetString()?.Trim() ?? string.Empty
                : string.Empty;

            var warnings = new List<string>();
            if (root.TryGetProperty("warnings", out var wProp) && wProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in wProp.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        warnings.Add(item.GetString()!.Trim());
                }
            }

            if (string.IsNullOrWhiteSpace(trTitle) || string.IsNullOrWhiteSpace(trDesc))
            {
                return new ShopierTranslationResult(
                    Success: false,
                    TurkishTitle: trTitle,
                    TurkishDescription: trDesc,
                    Warnings: warnings,
                    Provider: llmResult.Provider,
                    Model: llmResult.ResolvedModel,
                    ErrorMessage: "AI yanıtı beklenen Türkçe başlık/açıklama alanlarını içermiyor.");
            }

            return new ShopierTranslationResult(
                Success: true,
                TurkishTitle: ShopierPriceCalculator.SanitizeTurkishTitle(trTitle),
                TurkishDescription: trDesc,
                Warnings: warnings,
                Provider: llmResult.Provider,
                Model: llmResult.ResolvedModel);
        }
        catch (Exception ex)
        {
            return new ShopierTranslationResult(
                Success: false,
                TurkishTitle: string.Empty,
                TurkishDescription: string.Empty,
                Warnings: [],
                Provider: llmResult.Provider,
                Model: llmResult.ResolvedModel,
                ErrorMessage: $"AI çeviri JSON çıktısı çözümlenemedi: {ex.Message}");
        }
    }

    private async Task<(string Model, string ApiKey)> ResolveAiCredentialsAsync(
        string shopId,
        string? modelOverride,
        string? apiKeyOverride,
        CancellationToken ct)
    {
        var resolvedModel = !string.IsNullOrWhiteSpace(modelOverride) ? modelOverride.Trim() : DefaultModel;
        if (!string.IsNullOrWhiteSpace(apiKeyOverride))
        {
            return (resolvedModel, apiKeyOverride.Trim());
        }

        try
        {
            var settingsJson = await _settingsRepository.GetAiSettingsJsonAsync(shopId, ct);
            if (!string.IsNullOrWhiteSpace(settingsJson))
            {
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;

                var savedKey = ReadFirstNonEmptyString(root, "geminiApiKey", "apiKey", "openAiApiKey", "deepseekApiKey");
                var savedModel = ReadFirstNonEmptyString(root, "activeModel", "geminiModel", "model");

                if (!string.IsNullOrWhiteSpace(savedKey))
                {
                    return (!string.IsNullOrWhiteSpace(modelOverride) ? resolvedModel : (!string.IsNullOrWhiteSpace(savedModel) ? savedModel : DefaultModel), savedKey);
                }
            }
        }
        catch
        {
            // Fall through to configuration key
        }

        var configGeminiKey = _config["Gemini:ApiKey"] ?? string.Empty;
        return (resolvedModel, configGeminiKey.Trim());
    }

    private static string ReadFirstNonEmptyString(JsonElement root, params string[] propertyNames)
    {
        foreach (var name in propertyNames)
        {
            if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                var val = prop.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                    return val.Trim();
            }
        }
        return string.Empty;
    }

    private static string StripCodeFences(string content)
    {
        var trimmed = content.Trim();
        if (trimmed.StartsWith("```"))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
                trimmed = trimmed[(firstNewline + 1)..];
            if (trimmed.EndsWith("```"))
                trimmed = trimmed[..^3];
        }
        return trimmed.Trim();
    }
}
