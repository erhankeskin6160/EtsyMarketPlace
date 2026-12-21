namespace EtsyMarketPlace.Application.Features.Listings.Inventory;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using MediatR;

public sealed class UpdateListingInventoryCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long ListingId { get; init; }
    public UpdateListingInventoryRequestDto Request { get; init; } = null!;
}

public sealed class UpdateListingInventoryCommandHandler(
    IEtsyListingApiClient apiClient
) : IRequestHandler<UpdateListingInventoryCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UpdateListingInventoryCommand command, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (command.ListingId <= 0 || string.IsNullOrWhiteSpace(command.ShopId) || command.Request == null)
            return ServiceResponse.CreateError("Geçersiz mağaza, ilan kimliği veya envanter isteği.", HttpStatusCode.BadRequest);

        var shopId = command.ShopId.Trim();

        // 1. Fetch existing inventory to preserve readiness_state_id, standard value_ids, and compute accurate diff
        ListingInventoryResponseDto? existingInventory = null;
        var (getOk, _, existingRawJson, _) = await apiClient.GetListingInventoryAsync(shopId, command.ListingId, cancellationToken);
        if (getOk && !string.IsNullOrWhiteSpace(existingRawJson))
        {
            existingInventory = EtsyListingInventoryMapper.ParseInventoryJson(command.ListingId, shopId, existingRawJson);
        }

        long? fallbackReadinessId = existingInventory?.DefaultReadinessStateId ?? command.Request.DefaultReadinessStateId;
        if (!fallbackReadinessId.HasValue || fallbackReadinessId.Value <= 0)
        {
            fallbackReadinessId = await apiClient.GetDefaultReadinessStateIdAsync(shopId, cancellationToken);
        }

        // 2. Build & validate complete Etsy OpenAPI v3 inventory payload
        var (buildOk, buildError, payload) = EtsyListingInventoryMapper.BuildInventoryPayload(
            command.Request,
            existingInventory,
            fallbackReadinessId);

        if (!buildOk || payload == null)
        {
            return ServiceResponse.CreateError(buildError ?? "Envanter verisi geçersiz.", HttpStatusCode.BadRequest);
        }

        var diff = EtsyListingInventoryMapper.ComputeDiff(existingInventory, payload);

        // 3. PUT complete matrix to Etsy
        var (putOk, putStatus, putResponseJson, putError) = await apiClient.UpdateListingInventoryWithStatusAsync(
            shopId,
            command.ListingId,
            payload,
            cancellationToken);

        if (!putOk)
        {
            var readable = EtsyListingInventoryMapper.ExtractReadableEtsyError(putStatus, putError ?? putResponseJson);
            var mappedStatus = putStatus is HttpStatusCode.BadRequest
                or HttpStatusCode.Conflict
                or HttpStatusCode.UnprocessableEntity
                or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound
                ? putStatus
                : HttpStatusCode.BadGateway;
            return ServiceResponse.CreateError(readable, mappedStatus);
        }

        // 4. Verification GET to confirm live state on Etsy
        var (verifyOk, _, verifyJson, _) = await apiClient.GetListingInventoryAsync(shopId, command.ListingId, cancellationToken);
        var finalJson = verifyOk && !string.IsNullOrWhiteSpace(verifyJson) ? verifyJson : putResponseJson;
        var updatedInventory = EtsyListingInventoryMapper.ParseInventoryJson(command.ListingId, shopId, finalJson);

        var result = new UpdateListingInventoryResponseDto(
            Inventory: updatedInventory,
            Summary: diff,
            VerifiedWithGet: verifyOk);

        return ServiceResponse.CreateSuccess("İlan varyasyonları ve stok bilgisi Etsy'de güncellendi.", result);
    }
}
