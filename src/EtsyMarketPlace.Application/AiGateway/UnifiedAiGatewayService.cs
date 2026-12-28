namespace EtsyMarketPlace.Application.AiGateway;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using Microsoft.Extensions.Logging;

public sealed class UnifiedAiGatewayService : IUnifiedAiGatewayService
{
    private readonly IAiProviderClient _providerClient;
    private readonly IUserAiSettingsResolver _settingsResolver;
    private readonly IAiGovernancePolicyStore _policyStore;
    private readonly IAiUsageRepository _usageRepository;
    private readonly IAiUsageRecorder _usageRecorder;
    private readonly AiResilienceInvoker _resilienceInvoker;
    private readonly PromptChainExecutor _chainExecutor;
    private readonly ILogger<UnifiedAiGatewayService>? _logger;

    public UnifiedAiGatewayService(
        IAiProviderClient providerClient,
        IUserAiSettingsResolver settingsResolver,
        IAiGovernancePolicyStore policyStore,
        IAiUsageRepository usageRepository,
        IAiUsageRecorder usageRecorder,
        AiResilienceInvoker resilienceInvoker,
        PromptChainExecutor? chainExecutor = null,
        ILogger<UnifiedAiGatewayService>? logger = null)
    {
        _providerClient = providerClient ?? throw new ArgumentNullException(nameof(providerClient));
        _settingsResolver = settingsResolver ?? throw new ArgumentNullException(nameof(settingsResolver));
        _policyStore = policyStore ?? throw new ArgumentNullException(nameof(policyStore));
        _usageRepository = usageRepository ?? throw new ArgumentNullException(nameof(usageRepository));
        _usageRecorder = usageRecorder ?? throw new ArgumentNullException(nameof(usageRecorder));
        _resilienceInvoker = resilienceInvoker ?? throw new ArgumentNullException(nameof(resilienceInvoker));
        _chainExecutor = chainExecutor ?? new PromptChainExecutor(_resilienceInvoker);
        _logger = logger;
    }

    public async Task<AiStreamPreFlightResult> ValidateStreamPreFlightAsync(
        AiGatewayChatRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null || request.Messages == null || request.Messages.Count == 0)
        {
            return new AiStreamPreFlightResult(
                Allowed: false,
                StatusCode: 400,
                ErrorMessage: "En az bir sohbet mesajı (messages) gönderilmelidir.");
        }

        var (settings, policy, isWarning, isExceeded, budgetErrorMessage) =
            await PrepareExecutionContextAsync(request.ShopId, cancellationToken);

        if (isExceeded)
        {
            var blockedTelemetry = new AiGatewayTelemetry(
                PromptTemplateVersion: request.PromptTemplateVersion,
                LatencyMs: 0,
                RepairIterations: request.RepairIterations,
                CostUsd: 0m,
                CostTry: 0m,
                PromptTokens: 0,
                CompletionTokens: 0,
                TotalTokens: 0,
                Provider: AiProviderNames.NormalizeProviderName(request.Provider ?? settings.Provider),
                ResolvedModel: request.Model ?? "budget-blocked",
                FallbackTriggered: false,
                FallbackReason: null,
                StatusCode: 429,
                IsBudgetExceeded: true);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                blockedTelemetry,
                success: false,
                errorMessage: budgetErrorMessage,
                cancellationToken: cancellationToken);

            return new AiStreamPreFlightResult(
                Allowed: false,
                StatusCode: 429,
                ErrorMessage: budgetErrorMessage,
                IsBudgetWarning: false,
                IsBudgetExceeded: true);
        }

        var plan = AiModelRouter.BuildCascadeChain(request.Provider, request.Model, policy, settings);
        if (plan.IsError)
        {
            return new AiStreamPreFlightResult(
                Allowed: false,
                StatusCode: plan.ErrorStatusCode,
                ErrorMessage: plan.ErrorMessage,
                IsBudgetWarning: isWarning);
        }

        return new AiStreamPreFlightResult(
            Allowed: true,
            StatusCode: 200,
            ErrorMessage: null,
            IsBudgetWarning: isWarning,
            IsBudgetExceeded: false,
            IsOfflineMode: plan.IsOfflineMode);
    }

    public async Task<AiGatewayChatResponse> CompleteChatAsync(
        AiGatewayChatRequest request,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();

        if (request == null || request.Messages == null || request.Messages.Count == 0)
        {
            sw.Stop();
            var invalidTelemetry = BuildEmptyTelemetry(
                request?.PromptTemplateVersion ?? "v1.0",
                sw.ElapsedMilliseconds,
                request?.RepairIterations ?? 0,
                AiProviderNames.Offline,
                "none",
                400);

            return new AiGatewayChatResponse(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: "En az bir sohbet mesajı (messages) gönderilmelidir.",
                StatusCode: 400,
                Provider: AiProviderNames.Offline,
                ResolvedModel: "none",
                ToolCalls: null,
                Telemetry: invalidTelemetry);
        }

        var (settings, policy, isWarning, isExceeded, budgetErrorMessage) =
            await PrepareExecutionContextAsync(request.ShopId, cancellationToken);

        var requestedProviderLabel = AiProviderNames.NormalizeProviderName(
            string.IsNullOrWhiteSpace(request.Provider) ? settings.Provider : request.Provider);
        if (string.IsNullOrWhiteSpace(requestedProviderLabel))
        {
            requestedProviderLabel = policy.PrimaryProvider;
        }

        if (isExceeded)
        {
            sw.Stop();
            var blockedTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                requestedProviderLabel,
                request.Model ?? "budget-blocked",
                429,
                isBudgetExceeded: true);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                blockedTelemetry,
                success: false,
                errorMessage: budgetErrorMessage,
                cancellationToken: cancellationToken);

            return new AiGatewayChatResponse(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: budgetErrorMessage,
                StatusCode: 429,
                Provider: requestedProviderLabel,
                ResolvedModel: blockedTelemetry.ResolvedModel,
                ToolCalls: null,
                Telemetry: blockedTelemetry,
                IsBudgetWarning: false,
                IsBudgetExceeded: true);
        }

        var cascadePlan = AiModelRouter.BuildCascadeChain(request.Provider, request.Model, policy, settings);
        if (cascadePlan.IsError)
        {
            sw.Stop();
            var errorTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                requestedProviderLabel,
                request.Model ?? "unconfigured",
                cascadePlan.ErrorStatusCode);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                errorTelemetry,
                success: false,
                errorMessage: cascadePlan.ErrorMessage,
                cancellationToken: cancellationToken);

            return new AiGatewayChatResponse(
                Success: false,
                Content: null,
                ReasoningContent: null,
                ErrorMessage: cascadePlan.ErrorMessage,
                StatusCode: cascadePlan.ErrorStatusCode,
                Provider: requestedProviderLabel,
                ResolvedModel: errorTelemetry.ResolvedModel,
                ToolCalls: null,
                Telemetry: errorTelemetry,
                IsBudgetWarning: isWarning);
        }

        if (cascadePlan.IsOfflineMode)
        {
            sw.Stop();
            var offlineTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                AiProviderNames.Offline,
                "local-heuristic",
                200);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                offlineTelemetry,
                success: true,
                cancellationToken: cancellationToken);

            return new AiGatewayChatResponse(
                Success: true,
                Content: "Offline mod aktif. Yerel kural motoru kullanılabilir.",
                ReasoningContent: null,
                ErrorMessage: null,
                StatusCode: 200,
                Provider: AiProviderNames.Offline,
                ResolvedModel: "local-heuristic",
                ToolCalls: null,
                Telemetry: offlineTelemetry,
                IsBudgetWarning: isWarning);
        }

        var execution = await _resilienceInvoker.ExecuteWithCascadeAsync(
            request,
            cascadePlan.Candidates,
            cancellationToken);

        sw.Stop();

        var costUsd = execution.Success
            ? AiPriceCalculator.CalculateCostUsd(execution.ResolvedModel, execution.PromptTokens, execution.CompletionTokens)
            : 0m;
        var costTry = AiPriceCalculator.CalculateCostTry(costUsd);

        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: request.PromptTemplateVersion,
            LatencyMs: sw.ElapsedMilliseconds,
            RepairIterations: request.RepairIterations,
            CostUsd: costUsd,
            CostTry: costTry,
            PromptTokens: execution.PromptTokens,
            CompletionTokens: execution.CompletionTokens,
            TotalTokens: execution.TotalTokens,
            Provider: execution.Provider,
            ResolvedModel: execution.ResolvedModel,
            FallbackTriggered: execution.FallbackTriggered,
            FallbackReason: execution.FallbackReason,
            StatusCode: execution.StatusCode);

        await _usageRecorder.RecordGatewayTelemetryAsync(
            request.ModuleName,
            telemetry,
            execution.Success,
            execution.ErrorMessage,
            cancellationToken: cancellationToken);

        return new AiGatewayChatResponse(
            Success: execution.Success,
            Content: execution.Content,
            ReasoningContent: execution.ReasoningContent,
            ErrorMessage: execution.ErrorMessage,
            StatusCode: execution.StatusCode,
            Provider: execution.Provider,
            ResolvedModel: execution.ResolvedModel,
            ToolCalls: execution.ToolCalls,
            Telemetry: telemetry,
            IsBudgetWarning: isWarning,
            IsBudgetExceeded: false);
    }

    public async IAsyncEnumerable<AiGatewayStreamEvent> StreamChatAsync(
        AiGatewayChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();

        if (request == null || request.Messages == null || request.Messages.Count == 0)
        {
            yield return new AiGatewayStreamEvent(
                EventType: "error",
                ErrorMessage: "En az bir sohbet mesajı (messages) gönderilmelidir.",
                StatusCode: 400);
            yield break;
        }

        var (settings, policy, isWarning, isExceeded, budgetErrorMessage) =
            await PrepareExecutionContextAsync(request.ShopId, cancellationToken);

        var requestedProviderLabel = AiProviderNames.NormalizeProviderName(
            string.IsNullOrWhiteSpace(request.Provider) ? settings.Provider : request.Provider);
        if (string.IsNullOrWhiteSpace(requestedProviderLabel))
        {
            requestedProviderLabel = policy.PrimaryProvider;
        }

        if (isExceeded)
        {
            sw.Stop();
            var blockedTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                requestedProviderLabel,
                request.Model ?? "budget-blocked",
                429,
                isBudgetExceeded: true);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                blockedTelemetry,
                success: false,
                errorMessage: budgetErrorMessage,
                cancellationToken: cancellationToken);

            yield return new AiGatewayStreamEvent(
                EventType: "error",
                Provider: requestedProviderLabel,
                Model: blockedTelemetry.ResolvedModel,
                ErrorMessage: budgetErrorMessage,
                StatusCode: 429);
            yield break;
        }

        var cascadePlan = AiModelRouter.BuildCascadeChain(request.Provider, request.Model, policy, settings);
        if (cascadePlan.IsError)
        {
            sw.Stop();
            var errTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                requestedProviderLabel,
                request.Model ?? "unconfigured",
                cascadePlan.ErrorStatusCode);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                errTelemetry,
                success: false,
                errorMessage: cascadePlan.ErrorMessage,
                cancellationToken: cancellationToken);

            yield return new AiGatewayStreamEvent(
                EventType: "error",
                Provider: requestedProviderLabel,
                Model: errTelemetry.ResolvedModel,
                ErrorMessage: cascadePlan.ErrorMessage,
                StatusCode: cascadePlan.ErrorStatusCode);
            yield break;
        }

        if (cascadePlan.IsOfflineMode)
        {
            yield return new AiGatewayStreamEvent(
                EventType: "meta",
                Provider: AiProviderNames.Offline,
                Model: "local-heuristic",
                IsBudgetWarning: isWarning);

            yield return new AiGatewayStreamEvent(
                EventType: "delta",
                Delta: "Offline mod aktif. Yerel kural motoru kullanılabilir.",
                Provider: AiProviderNames.Offline,
                Model: "local-heuristic");

            sw.Stop();
            var offlineTelemetry = BuildEmptyTelemetry(
                request.PromptTemplateVersion,
                sw.ElapsedMilliseconds,
                request.RepairIterations,
                AiProviderNames.Offline,
                "local-heuristic",
                200);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                offlineTelemetry,
                success: true,
                cancellationToken: cancellationToken);

            yield return new AiGatewayStreamEvent(
                EventType: "done",
                Provider: AiProviderNames.Offline,
                Model: "local-heuristic",
                Telemetry: offlineTelemetry,
                IsBudgetWarning: isWarning);
            yield break;
        }

        await foreach (var ev in _resilienceInvoker.StreamWithCascadeAsync(request, cascadePlan.Candidates, cancellationToken))
        {
            if (ev.EventType == "meta")
            {
                yield return ev with { IsBudgetWarning = isWarning };
                continue;
            }

            if (ev.EventType == "done" && ev.Telemetry is not null)
            {
                sw.Stop();
                var t = ev.Telemetry;
                var costUsd = AiPriceCalculator.CalculateCostUsd(t.ResolvedModel, t.PromptTokens, t.CompletionTokens);
                var costTry = AiPriceCalculator.CalculateCostTry(costUsd);
                var enrichedTelemetry = t with
                {
                    LatencyMs = sw.ElapsedMilliseconds,
                    CostUsd = costUsd,
                    CostTry = costTry
                };

                await _usageRecorder.RecordGatewayTelemetryAsync(
                    request.ModuleName,
                    enrichedTelemetry,
                    success: true,
                    cancellationToken: cancellationToken);

                yield return ev with
                {
                    Telemetry = enrichedTelemetry,
                    IsBudgetWarning = isWarning
                };
                continue;
            }

            if (ev.EventType == "error")
            {
                sw.Stop();
                var errStatus = ev.StatusCode ?? 502;
                var errTelemetry = BuildEmptyTelemetry(
                    request.PromptTemplateVersion,
                    sw.ElapsedMilliseconds,
                    request.RepairIterations,
                    ev.Provider ?? requestedProviderLabel,
                    ev.Model ?? request.Model ?? "unknown",
                    errStatus);

                await _usageRecorder.RecordGatewayTelemetryAsync(
                    request.ModuleName,
                    errTelemetry,
                    success: false,
                    errorMessage: ev.ErrorMessage,
                    cancellationToken: cancellationToken);

                yield return ev;
                continue;
            }

            yield return ev;
        }
    }

    public async Task<AiProviderTestResponse> TestConnectionAsync(
        AiProviderTestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var provider = AiProviderNames.NormalizeProviderName(request.Provider);
        if (string.IsNullOrWhiteSpace(provider))
        {
            return new AiProviderTestResponse(
                Success: false,
                LatencyMs: 0,
                Message: "Sağlayıcı (provider) adı boş olamaz.",
                Provider: string.Empty,
                ResolvedModel: string.Empty,
                AvailableModels: Array.Empty<string>());
        }

        if (string.Equals(provider, AiProviderNames.Offline, StringComparison.OrdinalIgnoreCase))
        {
            return new AiProviderTestResponse(
                Success: true,
                LatencyMs: 0,
                Message: "Çevrimdışı Kural Motoru hazır ve yerel çalışıyor.",
                Provider: AiProviderNames.Offline,
                ResolvedModel: "local-heuristic",
                AvailableModels: ["local-heuristic"]);
        }

        var settingsJson = await _settingsResolver.GetEffectiveAiSettingsJsonAsync(request.ShopId, cancellationToken);
        var settings = AiRoutingSettings.FromJson(settingsJson);

        var rawIncomingKey = request.ApiKey?.Trim() ?? string.Empty;
        var resolvedKey = (!string.IsNullOrWhiteSpace(rawIncomingKey) && !LooksLikeMaskedKey(rawIncomingKey))
            ? rawIncomingKey
            : settings.GetApiKeyForProvider(provider);

        var requestedModel = !string.IsNullOrWhiteSpace(request.Model)
            ? request.Model.Trim()
            : settings.GetModelForProvider(provider);
        var normalizedModel = AiModelNormalizer.NormalizeForProvider(provider, requestedModel);

        if (string.IsNullOrWhiteSpace(resolvedKey) || resolvedKey.Length < 8)
        {
            return new AiProviderTestResponse(
                Success: false,
                LatencyMs: 0,
                Message: $"{provider} için geçerli bir API anahtarı bulunamadı. Lütfen API anahtarınızı girin veya kaydedin.",
                Provider: provider,
                ResolvedModel: normalizedModel,
                AvailableModels: Array.Empty<string>());
        }

        return await _providerClient.TestConnectionAsync(provider, resolvedKey, normalizedModel, cancellationToken);
    }

    public async Task<PromptChainResult> ExecutePromptChainAsync(
        AiPromptChainRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (settings, policy, _, isExceeded, budgetErrorMessage) =
            await PrepareExecutionContextAsync(request.ShopId, cancellationToken);

        if (isExceeded)
        {
            var blockedTelemetry = BuildEmptyTelemetry(
                request.Mode == AiPromptChainMode.Vision
                    ? PromptChainExecutor.VisionTemplateVersion
                    : PromptChainExecutor.DiagnosticTemplateVersion,
                0,
                0,
                policy.PrimaryProvider,
                request.Model ?? "budget-blocked",
                429,
                isBudgetExceeded: true);

            await _usageRecorder.RecordGatewayTelemetryAsync(
                request.ModuleName,
                blockedTelemetry,
                success: false,
                errorMessage: budgetErrorMessage,
                cancellationToken: cancellationToken);

            throw new InvalidOperationException(budgetErrorMessage);
        }

        if (!string.IsNullOrWhiteSpace(request.Provider))
        {
            settings = settings with { Provider = AiProviderNames.NormalizeProviderName(request.Provider) };
        }

        if (!string.IsNullOrWhiteSpace(request.Model))
        {
            settings = settings with { CustomModel = request.Model.Trim() };
        }

        PromptChainResult result = request.Mode switch
        {
            AiPromptChainMode.Vision => await _chainExecutor.ExecuteVisionChainAsync(
                request.ListingTitle ?? string.Empty,
                request.ImageUrls ?? Array.Empty<string>(),
                settings,
                policy,
                cancellationToken),
            AiPromptChainMode.Diagnostic => await _chainExecutor.ExecuteDiagnosticChainAsync(
                request.ShopContextJson ?? "{}",
                settings,
                policy,
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(request.Mode), "Desteklenmeyen prompt zinciri modu.")
        };

        var telemetry = new AiGatewayTelemetry(
            PromptTemplateVersion: result.PromptTemplateVersion,
            LatencyMs: result.LatencyMs,
            RepairIterations: result.RepairIterations,
            CostUsd: result.CostUsd,
            CostTry: result.CostTry,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: result.TotalTokensUsed,
            Provider: string.IsNullOrWhiteSpace(result.Provider) ? settings.Provider : result.Provider,
            ResolvedModel: result.ModelUsed,
            FallbackTriggered: false,
            FallbackReason: null,
            StatusCode: 200);

        await _usageRecorder.RecordGatewayTelemetryAsync(
            request.ModuleName,
            telemetry,
            success: true,
            cancellationToken: cancellationToken);

        return result;
    }

    private async Task<(AiRoutingSettings Settings, AiGovernancePolicyDto Policy, bool IsWarning, bool IsExceeded, string? BudgetErrorMessage)>
        PrepareExecutionContextAsync(string? shopId, CancellationToken cancellationToken)
    {
        var settingsJson = await _settingsResolver.GetEffectiveAiSettingsJsonAsync(shopId, cancellationToken);
        var settings = AiRoutingSettings.FromJson(settingsJson);
        var policy = await _policyStore.GetAsync(cancellationToken);

        bool isWarning = false;
        bool isExceeded = false;
        string? budgetErrorMessage = null;

        if (policy.MonthlyBudgetLimitUsd > 0m)
        {
            try
            {
                var utcNow = DateTimeOffset.UtcNow;
                var startOfUtcMonth = new DateTimeOffset(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
                var stats = await _usageRepository.GetSummaryStatsAsync(
                    providerFilter: null,
                    since: startOfUtcMonth,
                    until: null,
                    cancellationToken: cancellationToken);

                (_, isWarning, isExceeded) = AdminOperationsCalculator.EvaluateBudget(
                    stats.TotalCostUsd,
                    policy.MonthlyBudgetLimitUsd,
                    policy.WarningThresholdPercent);

                if (isExceeded)
                {
                    budgetErrorMessage =
                        $"Aylık AI bütçe limiti (${policy.MonthlyBudgetLimitUsd:0.##}) aşıldı. Admin Operasyon Kokpiti'nden limiti güncelleyin.";
                }
            }
            catch (Exception ex)
            {
                // Fail-open on telemetry DB read errors so transient usage DB issues do not break AI chat
                _logger?.LogWarning(ex, "Aylık AI bütçe özeti okunamadı; fail-open devam ediliyor.");
            }
        }

        return (settings, policy, isWarning, isExceeded, budgetErrorMessage);
    }

    private static AiGatewayTelemetry BuildEmptyTelemetry(
        string promptTemplateVersion,
        long latencyMs,
        int repairIterations,
        string provider,
        string model,
        int statusCode,
        bool isBudgetExceeded = false)
    {
        return new AiGatewayTelemetry(
            PromptTemplateVersion: promptTemplateVersion,
            LatencyMs: latencyMs,
            RepairIterations: repairIterations,
            CostUsd: 0m,
            CostTry: 0m,
            PromptTokens: 0,
            CompletionTokens: 0,
            TotalTokens: 0,
            Provider: provider,
            ResolvedModel: model,
            FallbackTriggered: false,
            FallbackReason: null,
            StatusCode: statusCode,
            IsBudgetExceeded: isBudgetExceeded);
    }

    private static bool LooksLikeMaskedKey(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Contains("...", StringComparison.Ordinal))
            return true;
        if (trimmed.Equals("Tanımlanmadı", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var ch in trimmed)
        {
            if (ch != '*') return false;
        }
        return trimmed.Length > 0;
    }
}
