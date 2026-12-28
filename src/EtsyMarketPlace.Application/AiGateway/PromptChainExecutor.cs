namespace EtsyMarketPlace.Application.AiGateway;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiUsage;

/// <summary>
/// 4 aşamalı Görsel Prompt Chaining (Observe -> Extract -> Interpret -> Verify)
/// ve 3 aşamalı Mağaza Teşhis (Analyze -> Diagnose -> Verify) motoru.
/// Tüm adımlar AiResilienceInvoker kaskadı üzerinden yürütülür.
/// </summary>
public sealed class PromptChainExecutor
{
    public const string VisionTemplateVersion = "vision-chain-v1";
    public const string DiagnosticTemplateVersion = "diagnostic-chain-v1";
    public const int MaxRepairIterations = 2;

    private readonly AiResilienceInvoker _resilienceInvoker;

    public PromptChainExecutor(AiResilienceInvoker resilienceInvoker)
    {
        _resilienceInvoker = resilienceInvoker ?? throw new ArgumentNullException(nameof(resilienceInvoker));
    }

    public async Task<PromptChainResult> ExecuteVisionChainAsync(
        string listingTitle,
        IReadOnlyList<string> imageUrls,
        AiRoutingSettings settings,
        AiGovernancePolicyDto? policy = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var sw = Stopwatch.StartNew();
        var routing = AiModelRouter.Route(AiTaskComplexity.Standard, settings, requiresVision: true);

        if (string.Equals(routing.Provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            if (settings.StrictNeverOffline)
            {
                throw new InvalidOperationException(
                    "🚨 'Asla Offline Motoru Kullanma' kuralı devrede! Canlı AI bağlantısı ve geçerli API anahtarı olmadan işlem yapılamaz.");
            }

            sw.Stop();
            return new PromptChainResult(
                ObserveOutput: string.Empty,
                ExtractOutput: string.Empty,
                InterpretOutput: string.Empty,
                VerifyOutput: string.Empty,
                FinalDiagnostic: "Offline mod — sezgisel analiz kullanılıyor.",
                TotalTokensUsed: 0,
                TotalDuration: sw.Elapsed,
                ModelUsed: "local-heuristic",
                PromptTemplateVersion: VisionTemplateVersion,
                LatencyMs: sw.ElapsedMilliseconds,
                RepairIterations: 0,
                CostUsd: 0m,
                Provider: AiProviderNames.Offline,
                CostTry: 0m);
        }

        var selectedModel = !string.IsNullOrWhiteSpace(routing.VisionModelId) ? routing.VisionModelId : routing.ModelId;
        var cascadePlan = AiModelRouter.BuildCascadeChain(routing.Provider, selectedModel, policy, settings);
        if (cascadePlan.IsError || cascadePlan.Candidates.Count == 0)
        {
            throw new InvalidOperationException(cascadePlan.ErrorMessage ?? "Canlı AI sağlayıcı adayı bulunamadı.");
        }

        int totalPromptTokens = 0;
        int totalCompletionTokens = 0;
        int totalTokens = 0;
        decimal totalCostUsd = 0m;
        int repairIterations = 0;
        string lastProvider = routing.Provider;
        string lastModel = selectedModel;

        async Task<string> RunStepAsync(string userPrompt, string systemPrompt, bool jsonMode = false, IReadOnlyList<AiAttachmentDto>? attachments = null)
        {
            var req = new AiGatewayChatRequest(
                Provider: routing.Provider,
                Model: selectedModel,
                SystemPrompt: systemPrompt,
                Messages: [new AiChatMessageDto("user", userPrompt, attachments)],
                Temperature: routing.Temperature,
                MaxTokens: routing.MaxOutputTokens > 0 ? routing.MaxOutputTokens : 1200,
                JsonMode: jsonMode,
                ModuleName: "Prompt Chain (Vision)",
                PromptTemplateVersion: VisionTemplateVersion);

            var stepResult = await _resilienceInvoker.ExecuteWithCascadeAsync(req, cascadePlan.Candidates, ct);
            if (!stepResult.Success)
            {
                throw new InvalidOperationException(stepResult.ErrorMessage ?? "Prompt zinciri adımı başarısız oldu.");
            }

            var content = stepResult.Content ?? string.Empty;
            lastProvider = stepResult.Provider;
            lastModel = stepResult.ResolvedModel;

            int pTokens = stepResult.PromptTokens > 0 ? stepResult.PromptTokens : EstimateTokens(systemPrompt) + EstimateTokens(userPrompt);
            int cTokens = stepResult.CompletionTokens > 0 ? stepResult.CompletionTokens : EstimateTokens(content);
            int tTokens = stepResult.TotalTokens > 0 ? stepResult.TotalTokens : pTokens + cTokens;

            totalPromptTokens += pTokens;
            totalCompletionTokens += cTokens;
            totalTokens += tTokens;
            totalCostUsd += AiPriceCalculator.CalculateCostUsd(lastModel, pTokens, cTokens);

            return content;
        }

        var imageAttachments = BuildImageAttachments(imageUrls);

        // === Step 1: OBSERVE ===
        string observePrompt = BuildObservePrompt(listingTitle, imageUrls?.Count ?? 0, routing.PromptStyleHint);
        string observeResult = await RunStepAsync(
            observePrompt,
            "You are a meticulous visual observer. List ONLY what you see. Do not interpret.",
            jsonMode: false,
            attachments: imageAttachments);

        // === Step 2: EXTRACT (with JSON validation & up to MaxRepairIterations = 2 repair retries) ===
        string extractPrompt = BuildExtractPrompt(observeResult, routing.PromptStyleHint);
        string extractResult = await RunStepAsync(
            extractPrompt,
            "You are a structured data extraction engine. Return valid JSON only.",
            jsonMode: true);

        while (!TryNormalizeValidJson(extractResult, out var normalizedJson) && repairIterations < MaxRepairIterations)
        {
            repairIterations++;
            string repairPrompt = BuildExtractRepairPrompt(extractResult);
            extractResult = await RunStepAsync(
                repairPrompt,
                "You are a strict JSON repair engine. Return ONLY valid JSON matching the requested schema, with no markdown or commentary.",
                jsonMode: true);
        }

        if (TryNormalizeValidJson(extractResult, out var cleanExtractJson))
        {
            extractResult = cleanExtractJson;
        }

        // === Step 3: INTERPRET ===
        string interpretPrompt = BuildInterpretPrompt(listingTitle, extractResult, routing.PromptStyleHint);
        string interpretResult = await RunStepAsync(
            interpretPrompt,
            "You are an Etsy conversion optimization expert. Provide actionable Turkish analysis.");

        // === Step 4: VERIFY ===
        string verifyPrompt = BuildVerifyPrompt(observeResult, interpretResult, routing.PromptStyleHint);
        string verifyResult = await RunStepAsync(
            verifyPrompt,
            "You are a quality assurance auditor. Check for hallucinations and contradictions. Respond in Turkish.");

        sw.Stop();

        string finalDiagnostic =
            $"📋 Gözlem Analizi:\n{observeResult}\n\n📊 Yapısal Çıktı:\n{extractResult}\n\n🎯 Yorum ve Öneriler:\n{interpretResult}\n\n✅ Doğrulama:\n{verifyResult}";

        decimal roundedCostUsd = Math.Round(totalCostUsd, 6);
        decimal roundedCostTry = AiPriceCalculator.CalculateCostTry(roundedCostUsd);

        return new PromptChainResult(
            ObserveOutput: observeResult,
            ExtractOutput: extractResult,
            InterpretOutput: interpretResult,
            VerifyOutput: verifyResult,
            FinalDiagnostic: finalDiagnostic,
            TotalTokensUsed: totalTokens,
            TotalDuration: sw.Elapsed,
            ModelUsed: lastModel,
            PromptTemplateVersion: VisionTemplateVersion,
            LatencyMs: sw.ElapsedMilliseconds,
            RepairIterations: repairIterations,
            CostUsd: roundedCostUsd,
            Provider: lastProvider,
            CostTry: roundedCostTry);
    }

    public async Task<PromptChainResult> ExecuteDiagnosticChainAsync(
        string shopContextJson,
        AiRoutingSettings settings,
        AiGovernancePolicyDto? policy = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var sw = Stopwatch.StartNew();
        var routing = AiModelRouter.Route(AiTaskComplexity.Complex, settings);

        if (string.Equals(routing.Provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            if (settings.StrictNeverOffline)
            {
                throw new InvalidOperationException(
                    "🚨 'Asla Offline Motoru Kullanma' kuralı devrede! Canlı AI bağlantısı ve geçerli API anahtarı olmadan teşhis zinciri çalıştırılamaz.");
            }

            sw.Stop();
            return new PromptChainResult(
                ObserveOutput: string.Empty,
                ExtractOutput: string.Empty,
                InterpretOutput: string.Empty,
                VerifyOutput: string.Empty,
                FinalDiagnostic: "Offline mod — kural tabanlı teşhis kullanılıyor.",
                TotalTokensUsed: 0,
                TotalDuration: sw.Elapsed,
                ModelUsed: "local-heuristic",
                PromptTemplateVersion: DiagnosticTemplateVersion,
                LatencyMs: sw.ElapsedMilliseconds,
                RepairIterations: 0,
                CostUsd: 0m,
                Provider: AiProviderNames.Offline,
                CostTry: 0m);
        }

        var selectedModel = routing.ModelId;
        var cascadePlan = AiModelRouter.BuildCascadeChain(routing.Provider, selectedModel, policy, settings);
        if (cascadePlan.IsError || cascadePlan.Candidates.Count == 0)
        {
            throw new InvalidOperationException(cascadePlan.ErrorMessage ?? "Canlı AI sağlayıcı adayı bulunamadı.");
        }

        int totalTokens = 0;
        decimal totalCostUsd = 0m;
        string lastProvider = routing.Provider;
        string lastModel = selectedModel;

        async Task<string> RunStepAsync(string userPrompt, string systemPrompt)
        {
            var req = new AiGatewayChatRequest(
                Provider: routing.Provider,
                Model: selectedModel,
                SystemPrompt: systemPrompt,
                Messages: [new AiChatMessageDto("user", userPrompt)],
                Temperature: routing.Temperature,
                MaxTokens: routing.MaxOutputTokens > 0 ? routing.MaxOutputTokens : 2000,
                JsonMode: false,
                ModuleName: "Prompt Chain (Diagnostic)",
                PromptTemplateVersion: DiagnosticTemplateVersion);

            var stepResult = await _resilienceInvoker.ExecuteWithCascadeAsync(req, cascadePlan.Candidates, ct);
            if (!stepResult.Success)
            {
                throw new InvalidOperationException(stepResult.ErrorMessage ?? "Teşhis zinciri adımı başarısız oldu.");
            }

            var content = stepResult.Content ?? string.Empty;
            lastProvider = stepResult.Provider;
            lastModel = stepResult.ResolvedModel;

            int pTokens = stepResult.PromptTokens > 0 ? stepResult.PromptTokens : EstimateTokens(systemPrompt) + EstimateTokens(userPrompt);
            int cTokens = stepResult.CompletionTokens > 0 ? stepResult.CompletionTokens : EstimateTokens(content);
            int tTokens = stepResult.TotalTokens > 0 ? stepResult.TotalTokens : pTokens + cTokens;

            totalTokens += tTokens;
            totalCostUsd += AiPriceCalculator.CalculateCostUsd(lastModel, pTokens, cTokens);

            return content;
        }

        // === Step 1: ANALYZE ===
        string analyzePrompt =
            $"Analyze the following Etsy store data and identify ALL patterns, anomalies, and critical issues:\n\n{shopContextJson}\n\nList your findings as bullet points.";
        string analyzeResult = await RunStepAsync(
            analyzePrompt,
            "You are a senior e-commerce data analyst. Be thorough and precise.");

        // === Step 2: DIAGNOSE ===
        string diagnosePrompt =
            $"Based on these analytical findings:\n{analyzeResult}\n\nProvide:\n1. Root causes for order decline or stagnation (in Turkish)\n2. Success drivers (in Turkish)\n3. Top 5 prioritized action items with estimated revenue impact (in Turkish)\n4. A 30-day forecast narrative (in Turkish)";
        string diagnoseResult = await RunStepAsync(
            diagnosePrompt,
            "You are an elite Etsy Store Doctor. Give strategic, actionable diagnosis in professional Turkish.");

        // === Step 3: VERIFY ===
        string verifyPrompt =
            $"Review this store diagnostic for accuracy. Original data:\n{shopContextJson}\n\nDiagnosis:\n{diagnoseResult}\n\nAre there any contradictions, unsupported claims, or missing critical insights? Respond in Turkish.";
        string verifyResult = await RunStepAsync(
            verifyPrompt,
            "You are a quality assurance editor. Check for accuracy and completeness.");

        sw.Stop();

        string finalDiagnostic =
            $"🔍 Veri Analizi:\n{analyzeResult}\n\n🩺 Teşhis ve Reçete:\n{diagnoseResult}\n\n✅ Doğrulama:\n{verifyResult}";

        decimal roundedCostUsd = Math.Round(totalCostUsd, 6);
        decimal roundedCostTry = AiPriceCalculator.CalculateCostTry(roundedCostUsd);

        return new PromptChainResult(
            ObserveOutput: analyzeResult,
            ExtractOutput: string.Empty,
            InterpretOutput: diagnoseResult,
            VerifyOutput: verifyResult,
            FinalDiagnostic: finalDiagnostic,
            TotalTokensUsed: totalTokens,
            TotalDuration: sw.Elapsed,
            ModelUsed: lastModel,
            PromptTemplateVersion: DiagnosticTemplateVersion,
            LatencyMs: sw.ElapsedMilliseconds,
            RepairIterations: 0,
            CostUsd: roundedCostUsd,
            Provider: lastProvider,
            CostTry: roundedCostTry);
    }

    public static bool TryNormalizeValidJson(string? raw, out string normalizedJson)
    {
        normalizedJson = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var candidate = StripMarkdownFences(raw);
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(candidate);
            if (doc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                normalizedJson = candidate;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string StripMarkdownFences(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }
            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }
        return trimmed.Trim();
    }

    private static IReadOnlyList<AiAttachmentDto>? BuildImageAttachments(IReadOnlyList<string>? imageUrls)
    {
        if (imageUrls == null || imageUrls.Count == 0)
            return null;

        var list = new List<AiAttachmentDto>();
        for (int i = 0; i < imageUrls.Count; i++)
        {
            var url = imageUrls[i];
            if (string.IsNullOrWhiteSpace(url)) continue;
            list.Add(new AiAttachmentDto($"image-{i + 1}", "image", "image/jpeg", DataUrl: url.Trim()));
        }
        return list.Count > 0 ? list : null;
    }

    private static string BuildObservePrompt(string title, int imageCount, string style) =>
        $"Product: \"{title}\" ({imageCount} images).\n" +
        "For each image slot, list:\n" +
        "- Visible objects, materials, colors\n" +
        "- Background type (white, wooden, lifestyle, cluttered)\n" +
        "- Lighting quality (bright, dark, natural, artificial)\n" +
        "- Text/watermarks present\n" +
        "- Scale reference objects (hand, ruler, coin)\n" +
        "Do NOT interpret quality. ONLY describe what you see.";

    private static string BuildExtractPrompt(string observations, string style) =>
        $"From these observations:\n{observations}\n\n" +
        "Extract structured data as JSON with this schema:\n" +
        "{\"slots\": [{\"slot\": 1, \"quality_score\": 0-100, \"detected_role\": \"Primary|MultiAngle|Scale|MacroTexture|Lifestyle|Packaging|Variations|ArtisanProof|SocialProof|SizeChart\", " +
        "\"defects\": [\"Dark\", \"Blurry\", \"Cluttered\", \"MissingScale\", \"MobileSquintFail\"], \"brightness\": \"good|dim|dark\"}], " +
        "\"avg_score\": 0-100, \"missing_roles\": [\"Scale\", \"Lifestyle\"], \"critical_issues_count\": 0}";

    private static string BuildExtractRepairPrompt(string invalidOutput) =>
        "The previous extraction output was NOT valid JSON. Repair and return ONLY valid JSON matching the schema " +
        "{\"slots\": [{\"slot\": 1, \"quality_score\": 0, \"detected_role\": \"Primary\", \"defects\": [], \"brightness\": \"good\"}], " +
        "\"avg_score\": 0, \"missing_roles\": [], \"critical_issues_count\": 0}.\n\n" +
        $"Invalid output to repair:\n{invalidOutput}";

    private static string BuildInterpretPrompt(string title, string extractedJson, string style) =>
        $"Product: \"{title}\"\nExtracted visual data: {extractedJson}\n\n" +
        "As an Etsy conversion expert, answer in Turkish:\n" +
        "1. Bu görseller bir Etsy alıcısının satın alma kararını nasıl etkiler?\n" +
        "2. Hangi görsel slotları acil iyileştirme gerektirir ve neden?\n" +
        "3. Bu görseller düzeltilirse tahmini CTR artışı ne olur?\n" +
        "4. Öncelik sırasıyla ilk 3 aksiyon maddesi verin.";

    private static string BuildVerifyPrompt(string observations, string interpretation, string style) =>
        $"Original visual observations:\n{observations}\n\nFinal interpretation:\n{interpretation}\n\n" +
        "Check: Does the interpretation contradict any observation? Are there unsupported claims? Respond in Turkish with corrections or confirm accuracy.";

    private static int EstimateTokens(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (int)Math.Ceiling(text.Length / 3.5));
}
