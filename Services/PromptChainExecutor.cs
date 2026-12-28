namespace SimilarProductsWinForms.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using SimilarProductsWinForms.Models;
using AppPromptChainExecutor = EtsyMarketPlace.Application.AiGateway.PromptChainExecutor;

/// <summary>
/// 4 aşamalı Prompt Chaining motoru: Observe → Extract → Interpret → Verify.
/// EtsyMarketPlace.Application.AiGateway.PromptChainExecutor için WinForms adaptörü.
/// </summary>
internal sealed class PromptChainExecutor
{
    /// <summary>Zincir adım sonuçlarının tamamını tutar.</summary>
    public sealed record ChainResult(
        string ObserveOutput,
        string ExtractOutput,
        string InterpretOutput,
        string VerifyOutput,
        string FinalDiagnostic,
        int TotalTokensUsed,
        TimeSpan TotalDuration,
        string ModelUsed);

    /// <summary>
    /// Görsel denetim için 4-adımlı zincir çalıştırır.
    /// </summary>
    public static async Task<ChainResult> ExecuteVisionChainAsync(
        string listingTitle,
        IReadOnlyList<string> imageUrls,
        AiOptimizationSettings aiSettings,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(aiSettings);

        var routingSettings = AiModelRouter.ToRoutingSettings(aiSettings);
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await AiResilienceInvoker.SharedChainExecutor.ExecuteVisionChainAsync(
                listingTitle,
                imageUrls,
                routingSettings,
                policy: null,
                ct);
            sw.Stop();

            if (!string.Equals(result.Provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
            {
                RecordChainTelemetry("Prompt Chain (Vision)", result);
            }

            return new ChainResult(
                result.ObserveOutput,
                result.ExtractOutput,
                result.InterpretOutput,
                result.VerifyOutput,
                result.FinalDiagnostic,
                result.TotalTokensUsed,
                result.TotalDuration,
                result.ModelUsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            RecordChainErrorTelemetry(
                "Prompt Chain (Vision)",
                AppPromptChainExecutor.VisionTemplateVersion,
                sw.ElapsedMilliseconds,
                aiSettings.Provider,
                ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Mağaza teşhisi için 3-adımlı zincir çalıştırır.
    /// </summary>
    public static async Task<ChainResult> ExecuteDiagnosticChainAsync(
        string shopContextJson,
        AiOptimizationSettings aiSettings,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(aiSettings);

        var routingSettings = AiModelRouter.ToRoutingSettings(aiSettings);
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await AiResilienceInvoker.SharedChainExecutor.ExecuteDiagnosticChainAsync(
                shopContextJson,
                routingSettings,
                policy: null,
                ct);
            sw.Stop();

            if (!string.Equals(result.Provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
            {
                RecordChainTelemetry("Prompt Chain (Diagnostic)", result);
            }

            return new ChainResult(
                result.ObserveOutput,
                result.ExtractOutput,
                result.InterpretOutput,
                result.VerifyOutput,
                result.FinalDiagnostic,
                result.TotalTokensUsed,
                result.TotalDuration,
                result.ModelUsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            RecordChainErrorTelemetry(
                "Prompt Chain (Diagnostic)",
                AppPromptChainExecutor.DiagnosticTemplateVersion,
                sw.ElapsedMilliseconds,
                aiSettings.Provider,
                ex.Message);
            throw;
        }
    }

    private static void RecordChainTelemetry(string moduleName, PromptChainResult result)
    {
        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: result.PromptTemplateVersion,
            LatencyMs: result.LatencyMs,
            RepairIterations: result.RepairIterations,
            CostUsd: result.CostUsd,
            CostTry: result.CostTry,
            PromptTokens: 0,
            CompletionTokens: result.TotalTokensUsed,
            TotalTokens: result.TotalTokensUsed,
            Provider: string.IsNullOrWhiteSpace(result.Provider) ? AiProviderNames.Gemini : result.Provider,
            ResolvedModel: result.ModelUsed,
            FallbackTriggered: false,
            FallbackReason: null,
            StatusCode: 200);

        AiTokenUsageTrackerService.TrackGatewayTelemetry(moduleName, telemetry, success: true);
    }

    private static void RecordChainErrorTelemetry(
        string moduleName,
        string templateVersion,
        long latencyMs,
        string? provider,
        string errorMessage)
    {
        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: templateVersion,
            LatencyMs: latencyMs,
            RepairIterations: 0,
            CostUsd: 0m,
            CostTry: 0m,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: 0,
            Provider: string.IsNullOrWhiteSpace(provider) ? AiProviderNames.Offline : provider,
            ResolvedModel: "chain",
            FallbackTriggered: false,
            FallbackReason: null,
            StatusCode: 502);

        AiTokenUsageTrackerService.TrackGatewayTelemetry(moduleName, telemetry, success: false, errorMessage: errorMessage);
    }
}
