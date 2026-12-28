namespace SimilarProductsWinForms.Services;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Infrastructure.AiUsage;

public static class AiTokenUsageTrackerService
{
    private static IAiUsageRepository? _repository;
    private static IAiUsageRecorder? _usageRecorder;
    private static readonly object Lock = new();
    private static bool _initialized;

    public static void Initialize(string? databasePath = null)
    {
        lock (Lock)
        {
            if (_initialized) return;

            if (string.IsNullOrWhiteSpace(databasePath))
            {
                var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EtsyMarketPlace");
                databasePath = Path.Combine(appDataDir, "ai-usage.db");
            }

            var repo = new SqliteAiUsageRepository(databasePath);
            _repository = repo;
            _usageRecorder = new WinFormsAiUsageRecorder(new AiUsageRecorderService(repo));
            _initialized = true;

            // Arka planda tabloyu oluştur (SqliteAiUsageRepository.EnsureInitializedAsync ile thread-safe)
            _ = Task.Run(async () =>
            {
                try
                {
                    await repo.InitializeAsync();
                }
                catch (Exception caught) { AppLog.Swallowed(caught); }
            });
        }
    }

    public static IAiUsageRepository GetRepository()
    {
        if (_repository == null)
        {
            Initialize();
        }
        return _repository!;
    }

    internal static IAiUsageRecorder GetUsageRecorder()
    {
        if (_usageRecorder == null)
        {
            Initialize();
        }
        return _usageRecorder!;
    }

    public static void TrackUsage(
        string moduleName,
        string provider,
        string modelName,
        int promptTokens,
        int completionTokens,
        string status = "Başarılı",
        string? note = null)
    {
        TrackUsage(
            moduleName,
            provider,
            modelName,
            promptTokens,
            completionTokens,
            status,
            note,
            promptTemplateVersion: string.Empty,
            latencyMs: 0L,
            repairIterations: 0,
            costUsdOverride: null);
    }

    public static void TrackUsage(
        string moduleName,
        string provider,
        string modelName,
        int promptTokens,
        int completionTokens,
        string status,
        string? note,
        string? promptTemplateVersion,
        long latencyMs,
        int repairIterations,
        decimal? costUsdOverride = null)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var repo = GetRepository();
                int totalTokens = Math.Max(0, promptTokens) + Math.Max(0, completionTokens);
                decimal costUsd = costUsdOverride is > 0m
                    ? costUsdOverride.Value
                    : AiPriceCalculator.CalculateCostUsd(modelName, promptTokens, completionTokens);
                decimal costTry = AiPriceCalculator.CalculateCostTry(costUsd);

                var record = new AiUsageRecord
                {
                    Timestamp = DateTimeOffset.Now,
                    ModuleName = moduleName,
                    Provider = provider,
                    ModelName = modelName,
                    PromptTokens = Math.Max(0, promptTokens),
                    CompletionTokens = Math.Max(0, completionTokens),
                    TotalTokens = totalTokens,
                    EstimatedCostUsd = costUsd,
                    EstimatedCostTry = costTry,
                    Status = status,
                    Note = note,
                    PromptTemplateVersion = promptTemplateVersion ?? string.Empty,
                    LatencyMs = Math.Max(0L, latencyMs),
                    RepairIterations = Math.Max(0, repairIterations)
                };

                await repo.SaveUsageAsync(record);
                AiDataCacheService.InvalidateTodayAndBalance(provider);
            }
            catch (Exception caught) { AppLog.Swallowed(caught); }
        });
    }

    internal static void TrackGatewayTelemetry(
        string moduleName,
        AiGatewayTelemetry telemetry,
        bool success,
        string? errorMessage = null,
        string? note = null)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GetUsageRecorder().RecordGatewayTelemetryAsync(
                    moduleName,
                    telemetry,
                    success,
                    errorMessage,
                    note);
            }
            catch (Exception caught) { AppLog.Swallowed(caught); }
        });
    }

    internal static Task RecordGatewayTelemetryAsync(
        string moduleName,
        AiGatewayTelemetry telemetry,
        bool success,
        string? errorMessage = null,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        return GetUsageRecorder().RecordGatewayTelemetryAsync(
            moduleName,
            telemetry,
            success,
            errorMessage,
            note,
            cancellationToken);
    }

    public static void TrackBlockedOrError(
        string moduleName,
        string provider,
        string modelName,
        int httpStatusCode,
        string? errorMessage = null,
        string? note = null)
    {
        string status = httpStatusCode == 429
            ? "⚠️ Engellendi (429 Kota Aşımı)"
            : httpStatusCode == 404
                ? "⚠️ Hata (404 Model Bulunamadı)"
                : $"⚠️ Hata (HTTP {httpStatusCode})";

        string combinedNote = string.IsNullOrWhiteSpace(errorMessage)
            ? (note ?? "")
            : $"{note ?? ""} | {errorMessage}".Trim(' ', '|');

        TrackUsage(moduleName, provider, modelName, 0, 0, status, combinedNote);
    }

    private sealed class WinFormsAiUsageRecorder : IAiUsageRecorder
    {
        private readonly AiUsageRecorderService _inner;

        public WinFormsAiUsageRecorder(AiUsageRecorderService inner)
        {
            _inner = inner;
        }

        public async Task RecordAsync(
            string moduleName,
            LlmJsonResult result,
            string? note = null,
            CancellationToken cancellationToken = default)
        {
            await _inner.RecordAsync(moduleName, result, note, cancellationToken);
            AiDataCacheService.InvalidateTodayAndBalance(result?.Provider);
        }

        public async Task RecordGatewayTelemetryAsync(
            string moduleName,
            AiGatewayTelemetry telemetry,
            bool success,
            string? errorMessage = null,
            string? note = null,
            CancellationToken cancellationToken = default)
        {
            await _inner.RecordGatewayTelemetryAsync(
                moduleName,
                telemetry,
                success,
                errorMessage,
                note,
                cancellationToken);
            AiDataCacheService.InvalidateTodayAndBalance(telemetry?.Provider);
        }
    }
}
