namespace EtsyMarketPlace.Application.Features.BatchQueue.Commands.RunBatchQueue;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;

public sealed class RunBatchQueueCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public int MaxItems { get; init; } = 25;
}

public sealed class OptimizeSingleBatchItemCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long Id { get; init; }
}

public sealed class SyncBatchItemToEtsyCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long Id { get; init; }
    public string? OwnerUserId { get; init; }
    public bool AcknowledgeRiskOverride { get; init; }
}

public sealed class RunBatchQueueCommandHandler(
    IBatchQueueRepository repository,
    ListingOptimizationService optimizationService,
    IPreFlightListingGate preFlightGate
) : IRequestHandler<RunBatchQueueCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(RunBatchQueueCommand request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        var hasShop = !string.IsNullOrWhiteSpace(request.ShopId);
        var limit = Math.Clamp(request.MaxItems, 1, 100);
        var pending = hasShop
            ? await repository.GetPendingForShopAsync(request.ShopId, limit, cancellationToken)
            : await repository.GetPendingAsync(limit, cancellationToken);

        if (pending.Count == 0)
        {
            return ServiceResponse.CreateSuccess("Kuyrukta işlenecek bekleyen ürün yok.", new
            {
                processedCount = 0,
                completedCount = 0,
                riskWarningCount = 0,
                failedCount = 0,
                items = Array.Empty<BatchQueueItem>()
            });
        }

        var processedItems = new List<BatchQueueItem>(pending.Count);
        int completedCount = 0;
        int riskWarningCount = 0;
        int failedCount = 0;

        foreach (var item in pending)
        {
            if (cancellationToken.IsCancellationRequested) break;

            var updated = await BatchQueueServerOptimizer.OptimizeAndPersistAsync(
                item,
                request.ShopId,
                repository,
                optimizationService,
                preFlightGate,
                cancellationToken);

            processedItems.Add(updated);
            if (updated.Status == BatchQueueItemStatus.Completed) completedCount++;
            else if (updated.Status == BatchQueueItemStatus.RiskWarning) riskWarningCount++;
            else if (updated.Status == BatchQueueItemStatus.Failed) failedCount++;
        }

        return ServiceResponse.CreateSuccess(
            $"{processedItems.Count} ilan gerçek sunucu motoru ile işlendi ({completedCount} hazır, {riskWarningCount} risk uyarısı, {failedCount} hata).",
            new
            {
                processedCount = processedItems.Count,
                completedCount,
                riskWarningCount,
                failedCount,
                items = processedItems
            });
    }
}

public sealed class OptimizeSingleBatchItemCommandHandler(
    IBatchQueueRepository repository,
    ListingOptimizationService optimizationService,
    IPreFlightListingGate preFlightGate
) : IRequestHandler<OptimizeSingleBatchItemCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(OptimizeSingleBatchItemCommand request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        var hasShop = !string.IsNullOrWhiteSpace(request.ShopId);
        var existing = hasShop
            ? await repository.GetByIdForShopAsync(request.ShopId, request.Id, cancellationToken)
            : await repository.GetByIdAsync(request.Id, cancellationToken);

        if (existing is null)
            return ServiceResponse.CreateNotFound($"Kuyruk öğesi #{request.Id} bulunamadı.");

        var updated = await BatchQueueServerOptimizer.OptimizeAndPersistAsync(
            existing,
            request.ShopId,
            repository,
            optimizationService,
            preFlightGate,
            cancellationToken);

        return ServiceResponse.CreateSuccess("Kuyruk öğesi gerçek sunucu motoru ile optimize edildi.", updated);
    }
}

public sealed class SyncBatchItemToEtsyCommandHandler(
    IBatchQueueRepository repository,
    IEtsyListingService listingService,
    IPreFlightListingGate preFlightGate,
    IListingRevisionSnapshotRepository? snapshotRepository = null
) : IRequestHandler<SyncBatchItemToEtsyCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SyncBatchItemToEtsyCommand request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("Mağaza kimliği (ShopId) gereklidir.", HttpStatusCode.BadRequest);

        var existing = await repository.GetByIdForShopAsync(request.ShopId, request.Id, cancellationToken);
        if (existing is null)
            return ServiceResponse.CreateNotFound($"Kuyruk öğesi #{request.Id} bulunamadı.");

        var targetTitle = !string.IsNullOrWhiteSpace(existing.OptimizedTitle) ? existing.OptimizedTitle : existing.OriginalTitle;
        var targetDesc = !string.IsNullOrWhiteSpace(existing.OptimizedDescription) ? existing.OptimizedDescription : existing.OriginalDescription;
        var targetTags = (existing.OptimizedTags is { Count: > 0 } ? existing.OptimizedTags : existing.OriginalTags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Take(13)
            .ToList();
        var targetMaterials = (existing.OptimizedMaterials ?? Array.Empty<string>())
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Take(13)
            .ToList();

        // F1 Pre-Flight Güvenlik & Kalite Kalkanı
        var preFlight = preFlightGate.Evaluate(new PreFlightListingInput(
            Title: targetTitle,
            Description: targetDesc,
            Tags: targetTags,
            Materials: targetMaterials,
            Category: existing.Category,
            TargetKeyword: existing.TargetKeyword,
            AcknowledgeRiskOverride: request.AcknowledgeRiskOverride));

        if (!preFlight.CanProceed)
        {
            return ServiceResponse.CreateError(
                "Pre-Flight kalkanı Etsy aktarımını engelledi: " + string.Join(" | ", preFlight.BlockReasons),
                HttpStatusCode.UnprocessableEntity);
        }

        // Canlı güncelleme öncesi otomatik Snapshot kaydı
        if (snapshotRepository != null && long.TryParse(existing.ListingId, out var numericListingId) && numericListingId > 0)
        {
            try
            {
                await snapshotRepository.SaveSnapshotAsync(
                    new SaveListingRevisionSnapshotRequest(
                        ShopId: request.ShopId,
                        ListingId: numericListingId,
                        OwnerUserId: request.OwnerUserId,
                        Source: "batch-queue",
                        Title: existing.OriginalTitle,
                        Description: existing.OriginalDescription,
                        Tags: existing.OriginalTags,
                        Materials: Array.Empty<string>()),
                    cancellationToken);
            }
            catch
            {
                // Snapshot kaydı canlı aktarımı durdurmaz
            }
        }

        var dto = new UpdateListingRequestDto(
            ShopId: request.ShopId,
            Title: targetTitle,
            Description: targetDesc,
            Tags: targetTags,
            Materials: targetMaterials);

        var etsyResult = await listingService.UpdateListingAsync(request.ShopId, existing.ListingId, dto, cancellationToken);
        if (!etsyResult.Success)
        {
            return ServiceResponse.CreateError($"Etsy güncellemesi başarısız: {etsyResult.Message}", HttpStatusCode.BadGateway);
        }

        var syncedItem = existing with
        {
            Status = BatchQueueItemStatus.SyncedToEtsy,
            IsSyncedToEtsy = true,
            SyncedAt = DateTimeOffset.UtcNow,
            ErrorMessage = null
        };

        var persisted = await repository.UpdateItemForShopAsync(request.ShopId, syncedItem, cancellationToken) ?? syncedItem;
        return ServiceResponse.CreateSuccess($"İlan #{existing.ListingId} başarıyla Etsy'de güncellendi.", persisted);
    }
}

internal static class BatchQueueServerOptimizer
{
    public static async Task<BatchQueueItem> OptimizeAndPersistAsync(
        BatchQueueItem item,
        string shopId,
        IBatchQueueRepository repository,
        ListingOptimizationService optimizationService,
        IPreFlightListingGate preFlightGate,
        CancellationToken cancellationToken)
    {
        var hasShop = !string.IsNullOrWhiteSpace(shopId);
        var processingItem = item with { Status = BatchQueueItemStatus.Processing, ErrorMessage = null };
        if (hasShop) await repository.UpdateItemForShopAsync(shopId, processingItem, cancellationToken);
        else await repository.UpdateItemAsync(processingItem, cancellationToken);

        try
        {
            var optResult = optimizationService.Optimize(new ListingOptimizationInput(
                Title: item.OriginalTitle,
                Description: item.OriginalDescription,
                Tags: item.OriginalTags,
                TargetKeyword: item.TargetKeyword));

            var title = optResult.TitleSuggestions.FirstOrDefault() ?? item.OriginalTitle;
            var tags = optResult.TagSuggestions.Take(13).ToList();
            var description = !string.IsNullOrWhiteSpace(optResult.DescriptionDraft)
                ? optResult.DescriptionDraft
                : item.OriginalDescription;
            var materials = optResult.MaterialSuggestions.Take(13).ToList();

            var preFlight = preFlightGate.Evaluate(new PreFlightListingInput(
                Title: title,
                Description: description,
                Tags: tags,
                Materials: materials,
                Category: item.Category,
                TargetKeyword: item.TargetKeyword));

            var combinedWarnings = preFlight.BlockReasons
                .Concat(preFlight.ReviewWarnings)
                .Concat(optResult.RiskWarnings)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var finalStatus = preFlight.Decision == PreFlightDecision.Block || preFlight.Decision == PreFlightDecision.Review
                ? BatchQueueItemStatus.RiskWarning
                : BatchQueueItemStatus.Completed;

            var completed = item with
            {
                Status = finalStatus,
                OverallScore = preFlight.SeoScore,
                OptimizedTitle = title,
                OptimizedDescription = description,
                OptimizedTags = tags,
                OptimizedMaterials = materials,
                RiskWarnings = combinedWarnings,
                Issues = preFlight.Issues,
                ProcessedAt = DateTimeOffset.UtcNow,
                ErrorMessage = null
            };

            return hasShop
                ? (await repository.UpdateItemForShopAsync(shopId, completed, cancellationToken) ?? completed)
                : (await repository.UpdateItemAsync(completed, cancellationToken) ?? completed);
        }
        catch (Exception ex)
        {
            var failed = item with
            {
                Status = BatchQueueItemStatus.Failed,
                ProcessedAt = DateTimeOffset.UtcNow,
                ErrorMessage = ex.Message
            };

            return hasShop
                ? (await repository.UpdateItemForShopAsync(shopId, failed, cancellationToken) ?? failed)
                : (await repository.UpdateItemAsync(failed, cancellationToken) ?? failed);
        }
    }
}
