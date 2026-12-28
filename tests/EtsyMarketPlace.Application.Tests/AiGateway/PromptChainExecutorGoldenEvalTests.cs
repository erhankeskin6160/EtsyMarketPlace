namespace EtsyMarketPlace.Application.Tests.AiGateway;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiUsage;
using Xunit;

public sealed class PromptChainExecutorGoldenEvalTests
{
    private sealed class GoldenAiProviderClient : IAiProviderClient
    {
        private readonly Queue<Func<AiProviderCompletionRequest, AiProviderCompletionResult>> _responses = new();
        public List<AiProviderCompletionRequest> RecordedRequests { get; } = new();

        public void EnqueueSuccess(string content, int promptTokens = 400, int completionTokens = 200, string? model = null)
        {
            _responses.Enqueue(req => new AiProviderCompletionResult(
                Success: true,
                Content: content,
                ReasoningContent: null,
                ErrorMessage: null,
                StatusCode: 200,
                Provider: req.Provider,
                ResolvedModel: model ?? req.Model,
                PromptTokens: promptTokens,
                CompletionTokens: completionTokens,
                TotalTokens: promptTokens + completionTokens));
        }

        public Task<AiProviderCompletionResult> CompleteAsync(AiProviderCompletionRequest request, CancellationToken cancellationToken = default)
        {
            RecordedRequests.Add(request);
            if (_responses.Count == 0)
                throw new InvalidOperationException($"Unexpected extra LLM call for model {request.Model}");
            return Task.FromResult(_responses.Dequeue()(request));
        }

        public async IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
            AiProviderCompletionRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<AiProviderTestResponse> TestConnectionAsync(string provider, string apiKey, string? model = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiProviderTestResponse(true, 1, "OK", provider, model ?? "default", Array.Empty<string>()));
    }

    private sealed record GoldenListingEvalCase(
        string Id,
        string Title,
        string[] Tags,
        string GoldenVisionExtractJson);

    private static readonly GoldenListingEvalCase[] GoldenListings =
    [
        new(
            "3d-lamp",
            "Minimalist 3D Printed Ribbed Table Lamp, Warm Ambient Bedside Light, Modern Japandi Home Decor Gift",
            [
                "3d printed lamp", "bedside table lamp", "japandi home decor", "ribbed desk light",
                "modern warm lamp", "minimalist lighting", "living room gift", "housewarming gift",
                "aesthetic room decor", "nordic table light", "eco friendly pla", "bedroom night lamp",
                "unique desk lamp"
            ],
            """{"slots":[{"slot":1,"quality_score":86,"detected_role":"Primary","defects":[],"brightness":"good"},{"slot":2,"quality_score":62,"detected_role":"Lifestyle","defects":["MissingScale"],"brightness":"dim"}],"avg_score":74,"missing_roles":["Scale","SizeChart"],"critical_issues_count":1}"""),
        new(
            "ceramic-mug",
            "Handmade Speckled Stoneware Ceramic Coffee Mug, Artisan Pottery Tea Cup 12oz, Cozy Morning Gift",
            [
                "ceramic coffee mug", "handmade pottery cup", "speckled stoneware", "artisan tea mug",
                "12oz coffee cup", "cozy morning gift", "housewarming mug", "minimalist ceramic",
                "wheel thrown mug", "rustic kitchen decor", "coffee lover gift", "unique pottery gift",
                "earth tone mug"
            ],
            """{"slots":[{"slot":1,"quality_score":91,"detected_role":"Primary","defects":[],"brightness":"good"},{"slot":2,"quality_score":88,"detected_role":"Scale","defects":[],"brightness":"good"}],"avg_score":90,"missing_roles":["Packaging"],"critical_issues_count":0}""")
    ];

    private static AiRoutingSettings CreateGeminiSettings(bool strictNeverOffline = true) =>
        new(
            Provider: AiProviderNames.Gemini,
            GeminiApiKey: "AIza-golden-eval-key-1234",
            GeminiModel: "gemini-2.5-flash",
            StrictNeverOffline: strictNeverOffline);

    private static AiGovernancePolicyDto CreatePolicy() =>
        new(AiProviderNames.Gemini, AiProviderNames.DeepSeek, true, 50m, 80, "admin", DateTimeOffset.UtcNow);

    [Fact]
    public async Task ExecuteVisionChainAsync_RunsObserveExtractInterpretVerify_AndEnforcesGoldenEtsyInvariants()
    {
        foreach (var golden in GoldenListings)
        {
            // Verify golden Etsy SEO invariants (13 tags, each <= 20 chars, title <= 140 chars)
            Assert.True(golden.Title.Length <= 140, $"Golden title '{golden.Id}' exceeded 140 chars.");
            Assert.Equal(13, golden.Tags.Length);
            Assert.All(golden.Tags, tag =>
            {
                Assert.False(string.IsNullOrWhiteSpace(tag));
                Assert.True(tag.Length <= 20, $"Tag '{tag}' in '{golden.Id}' exceeded 20 chars.");
            });

            var client = new GoldenAiProviderClient();
            client.EnqueueSuccess("Slot 1: Beyaz arka plan, sıcak ahşap masa lambası.", 320, 110);
            client.EnqueueSuccess(golden.GoldenVisionExtractJson, 280, 140);
            client.EnqueueSuccess("1. İlk görsel güçlü ancak ölçek referansı eksik. 2. Slot 2 aydınlatması artırılmalı.", 420, 190);
            client.EnqueueSuccess("Doğrulandı: Gözlemlerle tam uyumlu, halüsinasyon tespit edilmedi.", 350, 90);

            var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
            var executor = new PromptChainExecutor(invoker);

            var result = await executor.ExecuteVisionChainAsync(
                golden.Title,
                ["https://cdn.example.com/1.jpg", "https://cdn.example.com/2.jpg"],
                CreateGeminiSettings(),
                CreatePolicy());

            Assert.Equal(PromptChainExecutor.VisionTemplateVersion, result.PromptTemplateVersion);
            Assert.Equal("vision-chain-v1", result.PromptTemplateVersion);
            Assert.Equal(0, result.RepairIterations);
            Assert.Equal(4, client.RecordedRequests.Count);
            Assert.Equal(1900, result.TotalTokensUsed);
            Assert.True(result.CostUsd > 0m);
            Assert.Equal(AiPriceCalculator.CalculateCostTry(result.CostUsd), result.CostTry);
            Assert.True(result.LatencyMs >= 0);

            using var extractDoc = JsonDocument.Parse(result.ExtractOutput);
            Assert.True(extractDoc.RootElement.TryGetProperty("slots", out var slots));
            Assert.Equal(JsonValueKind.Array, slots.ValueKind);
            Assert.True(extractDoc.RootElement.TryGetProperty("avg_score", out _));
            Assert.Contains("Gözlem Analizi", result.FinalDiagnostic);
            Assert.Contains("Yapısal Çıktı", result.FinalDiagnostic);
            Assert.Contains("Yorum ve Öneriler", result.FinalDiagnostic);
            Assert.Contains("Doğrulama", result.FinalDiagnostic);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ExecuteVisionChainAsync_RepairsMalformedExtractJson_AndTracksRepairIterations(int malformedCountBeforeSuccess)
    {
        var client = new GoldenAiProviderClient();
        client.EnqueueSuccess("Slot 1: Ahşap arka planda ürün.", 200, 80); // Observe

        for (int i = 0; i < malformedCountBeforeSuccess; i++)
        {
            client.EnqueueSuccess("Here is your JSON: {slots: [broken json...", 180, 60); // Invalid Extract
        }

        // Valid JSON wrapped in markdown fences should also normalize cleanly
        client.EnqueueSuccess(
            "```json\n{\"slots\":[{\"slot\":1,\"quality_score\":82,\"detected_role\":\"Primary\",\"defects\":[],\"brightness\":\"good\"}],\"avg_score\":82,\"missing_roles\":[\"Scale\"],\"critical_issues_count\":0}\n```",
            190,
            95);

        client.EnqueueSuccess("Yorum: Ölçek görseli eklenmeli.", 220, 100); // Interpret
        client.EnqueueSuccess("Doğrulama: Çelişki yok.", 190, 70); // Verify

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var executor = new PromptChainExecutor(invoker);

        var result = await executor.ExecuteVisionChainAsync(
            GoldenListings[0].Title,
            ["https://cdn.example.com/1.jpg"],
            CreateGeminiSettings(),
            CreatePolicy());

        Assert.Equal(malformedCountBeforeSuccess, result.RepairIterations);
        Assert.Equal(4 + malformedCountBeforeSuccess, client.RecordedRequests.Count);
        using var parsed = JsonDocument.Parse(result.ExtractOutput);
        Assert.Equal(82, parsed.RootElement.GetProperty("avg_score").GetInt32());
    }

    [Fact]
    public async Task ExecuteVisionChainAsync_CapsRepairRetriesAtMaxRepairIterationsTwo()
    {
        var client = new GoldenAiProviderClient();
        client.EnqueueSuccess("Slot 1: Ürün.", 200, 80); // Observe
        client.EnqueueSuccess("{still broken 1", 180, 60); // Extract initial
        client.EnqueueSuccess("{still broken 2", 180, 60); // Repair 1
        client.EnqueueSuccess("{still broken 3", 180, 60); // Repair 2 (cap reached)
        client.EnqueueSuccess("Yorum tamamlandı.", 200, 90); // Interpret
        client.EnqueueSuccess("Doğrulama tamamlandı.", 180, 70); // Verify

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var executor = new PromptChainExecutor(invoker);

        var result = await executor.ExecuteVisionChainAsync(
            GoldenListings[0].Title,
            ["https://cdn.example.com/1.jpg"],
            CreateGeminiSettings(),
            CreatePolicy());

        Assert.Equal(PromptChainExecutor.MaxRepairIterations, result.RepairIterations);
        Assert.Equal(2, result.RepairIterations);
        Assert.Equal(6, client.RecordedRequests.Count); // 1 Observe + 1 Extract + 2 Repairs + 1 Interpret + 1 Verify
    }

    [Fact]
    public async Task ExecuteDiagnosticChainAsync_RunsAnalyzeDiagnoseVerify_WithGoldenStoreTelemetry()
    {
        var client = new GoldenAiProviderClient();
        client.EnqueueSuccess("- Son 30 günde 13 etiketten az olan 4 ilanda trafik %28 düştü.", 500, 200); // Analyze
        client.EnqueueSuccess("1. Kök neden: eksik long-tail etiketler. 2. İlk 5 aksiyon: 13 etiketi tamamla.", 650, 310); // Diagnose
        client.EnqueueSuccess("Doğrulama: Tüm veriler mağaza JSON'u ile tutarlı.", 480, 140); // Verify

        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var executor = new PromptChainExecutor(invoker);

        var shopContextJson = """{"shopId":"53236321","activeListings":42,"avgTagsPerListing":9.5,"conversionRate":2.1}""";
        var result = await executor.ExecuteDiagnosticChainAsync(
            shopContextJson,
            CreateGeminiSettings(),
            CreatePolicy());

        Assert.Equal(PromptChainExecutor.DiagnosticTemplateVersion, result.PromptTemplateVersion);
        Assert.Equal("diagnostic-chain-v1", result.PromptTemplateVersion);
        Assert.Equal(3, client.RecordedRequests.Count);
        Assert.Equal(2280, result.TotalTokensUsed);
        Assert.Equal(0, result.RepairIterations);
        Assert.True(result.CostUsd > 0m);
        Assert.Equal(AiPriceCalculator.CalculateCostTry(result.CostUsd), result.CostTry);
        Assert.True(result.LatencyMs >= 0);

        Assert.Contains("trafik %28 düştü", result.ObserveOutput);
        Assert.Equal(string.Empty, result.ExtractOutput);
        Assert.Contains("Kök neden", result.InterpretOutput);
        Assert.Contains("tutarlı", result.VerifyOutput);
        Assert.Contains("Veri Analizi", result.FinalDiagnostic);
        Assert.Contains("Teşhis ve Reçete", result.FinalDiagnostic);
    }

    [Fact]
    public async Task ExecuteChains_EnforceStrictNeverOffline_WhenNoKeysConfigured()
    {
        var client = new GoldenAiProviderClient();
        var invoker = new AiResilienceInvoker(client, (_, _) => Task.CompletedTask);
        var executor = new PromptChainExecutor(invoker);

        var strictNoKeys = new AiRoutingSettings(StrictNeverOffline: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            executor.ExecuteVisionChainAsync("Test Lamp", ["https://cdn.example.com/1.jpg"], strictNoKeys));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            executor.ExecuteDiagnosticChainAsync("{}", strictNoKeys));

        // When StrictNeverOffline is false, offline heuristic fallback succeeds without calling provider
        var permissiveNoKeys = new AiRoutingSettings(StrictNeverOffline: false);
        var visionOffline = await executor.ExecuteVisionChainAsync("Test Lamp", ["https://cdn.example.com/1.jpg"], permissiveNoKeys);
        var diagOffline = await executor.ExecuteDiagnosticChainAsync("{}", permissiveNoKeys);

        Assert.Equal(AiProviderNames.Offline, visionOffline.Provider);
        Assert.Equal("vision-chain-v1", visionOffline.PromptTemplateVersion);
        Assert.Equal(AiProviderNames.Offline, diagOffline.Provider);
        Assert.Equal("diagnostic-chain-v1", diagOffline.PromptTemplateVersion);
        Assert.Empty(client.RecordedRequests);
    }
}
