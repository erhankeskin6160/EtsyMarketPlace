namespace EtsyMarketPlace.Application.Tests.ListingOptimization;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using Xunit;

public sealed class CustomerObjectionsAndPlainTextRuleTests
{
    [Fact]
    public void SanitizePlainTextDraft_StripsMarkdownAndConvertsHeadersAndBullets()
    {
        var markdownDraft = """
            # Product Highlights
            This **hand-painted** 3D printed sculpture brings __authentic__ shelf presence to #1 collectors.

            ### Dimensions and Box Contents
            * Total height including base: **24 cm (9.4 inches)**
            - Power & Mechanism: Static decorative display model; __no batteries, LED lights, or sound effects__.
            + Display Stand: Detachable display base included in the box.
            """;

        var sanitized = EtsyDescriptionFormatter.SanitizePlainTextDraft(markdownDraft);

        Assert.DoesNotContain("**", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("__", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("###", sanitized, StringComparison.Ordinal);
        Assert.Contains("PRODUCT HIGHLIGHTS", sanitized, StringComparison.Ordinal);
        Assert.Contains("DIMENSIONS AND BOX CONTENTS", sanitized, StringComparison.Ordinal);
        Assert.Contains("#1 collectors", sanitized, StringComparison.Ordinal);
        Assert.Contains("• Total height including base: 24 cm (9.4 inches)", sanitized, StringComparison.Ordinal);
        Assert.Contains("• Power & Mechanism: Static decorative display model; no batteries, LED lights, or sound effects.", sanitized, StringComparison.Ordinal);
        Assert.Contains("• Display Stand: Detachable display base included in the box.", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizePlainTextDraft_PreservesCleanPlainTextUnchanged()
    {
        var cleanPlain = "WHAT IS IN THE BOX\n\n• 1x Hand-painted PLA Plus figure (total height including base: 22 cm)\n• Static display collectible — no batteries, light, or sound effects.";

        var sanitized = EtsyDescriptionFormatter.SanitizePlainTextDraft(cleanPlain);

        Assert.Equal(cleanPlain, sanitized);
    }

    [Fact]
    public void Validator_FlagsForbiddenMarkdownInDescription_AndAcceptsPlainText()
    {
        var validator = new ListingDraftValidator();
        var fullTags = new[]
        {
            "dragon statue", "3d printed art", "resin figure", "fantasy decor", "shelf display",
            "collector gift", "hand painted", "desk sculpture", "gamer room art", "tabletop bust",
            "mythic dragon", "bookcase decor", "gift for him"
        };

        var markdownReport = validator.Validate(new ListingDraftValidationInput(
            "Hand-Painted Dragon Bust 24cm - Fantasy Resin Sculpture | Collector Shelf Display and Desk Room Decor Gift for Him",
            "### SPECIFICATIONS\n\nThis **dragon bust** is crafted from resin.\n\n• Total height including base: 24 cm.\n\n• Static display piece with __no electronics__.",
            fullTags,
            ["Resin", "Acrylic Paint"],
            "Sculptures & Figurines",
            "dragon bust"));

        Assert.Contains(markdownReport.Description.Issues, i => i.Contains("Markdown", StringComparison.OrdinalIgnoreCase));

        var plainReport = validator.Validate(new ListingDraftValidationInput(
            "Hand-Painted Dragon Bust 24cm - Fantasy Resin Sculpture | Collector Shelf Display and Desk Room Decor Gift for Him",
            "SPECIFICATIONS\n\nThis dragon bust is crafted from premium casting resin with hand-painted acrylic detailing for fantasy shelf collectors.\n\n• Total height including base: 24 cm (9.4 inches).\n\n• Mechanism: Static decorative sculpture with no battery, no light, and no sound effects.",
            fullTags,
            ["Resin", "Acrylic Paint"],
            "Sculptures & Figurines",
            "dragon bust"));

        Assert.DoesNotContain(plainReport.Description.Issues, i => i.Contains("Markdown", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ListingOptimizationService_FlagsMissingDimensionsLedPowerAndWearableSizingInTurkish()
    {
        var service = new ListingOptimizationService();

        var ledAndWearableMissingSpecs = new ListingOptimizationInput(
            Title: "3D Printed Sci-Fi Cosplay Mask with Glowing LED Visor",
            Description: "Handmade PLA Plus cosplay mask, hand-painted finish.",
            Tags: ["cosplay mask", "led visor"],
            TargetKeyword: "cosplay mask");

        var result = service.Optimize(ledAndWearableMissingSpecs);

        Assert.Contains(result.RiskWarnings, w => w.StartsWith("Eksik Müşteri Bilgisi:", StringComparison.Ordinal) && w.Contains("ölçü", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.RiskWarnings, w => w.StartsWith("Eksik Müşteri Bilgisi:", StringComparison.Ordinal) && w.Contains("LED", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.RiskWarnings, w => w.StartsWith("Eksik Müşteri Bilgisi:", StringComparison.Ordinal) && w.Contains("mezura", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ListingOptimizationService_DoesNotFlagMissingInfo_WhenAllCriticalSpecsProvided()
    {
        var service = new ListingOptimizationService();

        var completeWearableLedInput = new ListingOptimizationInput(
            Title: "3D Printed Sci-Fi Cosplay Mask with LED Visor",
            Description: "Kafa çevresi: 56-60 cm (esnek mezura ile alın çevrenizi ölçüp Personalization kutusuna yazınız). USB Type-C kablo ve gizli düğme ile çalışır. PLA Plus malzeme.",
            Tags: ["cosplay mask", "sci fi helmet"],
            TargetKeyword: "sci fi mask");

        var result = service.Optimize(completeWearableLedInput);

        Assert.DoesNotContain(result.RiskWarnings, w => w.StartsWith("Eksik Müşteri Bilgisi:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AiListingOptimizationUseCase_SanitizesMarkdownAndPreservesMissingInfoRiskWarnings()
    {
        var aiJson = """
        {
            "title_suggestions": [
                "3D Printed Sci-Fi Desk Lamp Replica - Hand-Painted PLA Night Light | Futuristic Gaming Room and Shelf Display Gift",
                "Hand-Painted Futuristic Sci-Fi Lamp - Artisan 3D Printed PLA Decor | Ambient Desk Display and Collector Gift Idea",
                "Sci-Fi Collector Desk Light Sculpture - Custom 3D Printed Room Accent | Gamer Desk Setup and Birthday Gift for Him"
            ],
            "tag_suggestions": [
                "sci fi desk lamp", "3d printed light", "futuristic decor", "gamer desk gift", "pla night light",
                "hand painted prop", "ambient room lamp", "shelf display art", "collector gift", "modern table lamp",
                "custom desk light", "space room decor", "gift for him"
            ],
            "material_suggestions": ["PLA Plastic", "Acrylic Paint"],
            "description_draft": "### PRODUCT OVERVIEW\n\nBring **futuristic atmosphere** to your desk setup.\n\n* Material: __PLA Plastic__ with hand-painted acrylic finish",
            "risk_warnings": [
                "Eksik Müşteri Bilgisi: LED seçeneğinin pil/USB çalışma şekli açıklanmamış, yayınlamadan önce ekleyin.",
                "Eksik Müşteri Bilgisi: Net ürün ölçüleri (cm/inch) belirtilmemiş, yayınlamadan önce ekleyin."
            ],
            "current_seo_score": 62,
            "optimized_seo_score": 95,
            "seo_critique": "Başlık ve 13 etiket optimize edildi; eksik LED ve ölçü bilgileri risk uyarılarına eklendi."
        }
        """;

        var fakeAi = new StubGeminiClient(aiJson);
        var useCase = new AiListingOptimizationUseCase(fakeAi, new ListingOptimizationService(), new StubSettingsRepo());

        var result = await useCase.OptimizeListingAsync(
            "777",
            "53236321",
            new OptimizeListingCommandDto(
                ShopId: "53236321",
                Title: "Sci-Fi LED Lamp",
                Description: "PLA hand-painted lamp",
                Tags: ["lamp"],
                TargetKeyword: "sci fi desk lamp",
                DescriptionStyle: "Storytelling",
                FocusKeywords: null,
                TargetBuyerPersona: null,
                Tone: null,
                Model: "gemini-2.5-flash",
                ApiKey: "test-key",
                Provider: "Gemini"));

        Assert.True(result.Success);
        Assert.DoesNotContain("**", result.DescriptionDraft, StringComparison.Ordinal);
        Assert.DoesNotContain("__", result.DescriptionDraft, StringComparison.Ordinal);
        Assert.DoesNotContain("###", result.DescriptionDraft, StringComparison.Ordinal);
        Assert.Contains("PRODUCT OVERVIEW", result.DescriptionDraft, StringComparison.Ordinal);
        Assert.Contains("• Material: PLA Plastic with hand-painted acrylic finish", result.DescriptionDraft, StringComparison.Ordinal);
        Assert.Equal(2, result.RiskWarnings.Count);
        Assert.Contains(result.RiskWarnings, w => w.Contains("LED seçeneğinin pil/USB çalışma şekli", StringComparison.Ordinal));
    }

    private sealed class StubGeminiClient(string content) : IGeminiListingApiClient
    {
        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateOptimizationJsonAsync(
            string systemInstruction,
            string userPrompt,
            string model,
            string apiKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, string?, string?)>((true, content, null));

        public Task<(bool Success, string? Content, string? ErrorMessage)> GenerateVisionJsonAsync(
            string systemInstruction,
            string userPrompt,
            IReadOnlyList<VisionImageInput> images,
            string model,
            string apiKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<(bool, string?, string?)>((true, content, null));
    }

    private sealed class StubSettingsRepo : IShopSettingsRepository
    {
        public Task<IReadOnlyList<SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SavedListingAuditRecord>>([]);
        public Task SaveListingAuditAsync(SaveListingAuditRecordRequest request, CancellationToken ct) => Task.CompletedTask;
        public Task<TelegramShopSettings?> GetTelegramSettingsAsync(string shopId, CancellationToken ct) => Task.FromResult<TelegramShopSettings?>(null);
        public Task<TelegramShopSettings> SaveTelegramSettingsAsync(SaveTelegramSettingsRequest request, CancellationToken ct) => Task.FromResult<TelegramShopSettings>(null!);
        public Task<IReadOnlyList<CarrierSessionRecord>> GetCarrierSessionsAsync(string shopId, CancellationToken ct) => Task.FromResult<IReadOnlyList<CarrierSessionRecord>>([]);
        public Task<CarrierSessionRecord> SaveCarrierSessionAsync(SaveCarrierSessionRequest request, CancellationToken ct) => Task.FromResult<CarrierSessionRecord>(null!);
        public Task<EtsyAppCredentialsRecord?> GetEtsyAppCredentialsAsync(string shopId, CancellationToken ct) => Task.FromResult<EtsyAppCredentialsRecord?>(null);
        public Task<(string Keystring, string SharedSecret, string RedirectUri)> GetRawEtsyAppCredentialsAsync(string shopId, CancellationToken ct) => Task.FromResult(("k", "s", "http://localhost"));
        public Task<EtsyAppCredentialsRecord> SaveEtsyAppCredentialsAsync(SaveEtsyAppCredentialsRequest request, CancellationToken ct) => Task.FromResult<EtsyAppCredentialsRecord>(null!);
        public Task<string?> GetAiSettingsJsonAsync(string shopId, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task SaveAiSettingsJsonAsync(string shopId, string settingsJson, CancellationToken ct) => Task.CompletedTask;
        public Task<string?> GetPaymentReserveSnapshotJsonAsync(string shopId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task SavePaymentReserveSnapshotJsonAsync(string shopId, string json, CancellationToken ct = default) => Task.CompletedTask;
    }
}
