namespace EtsyMarketPlace.Application.Features.Listings.Commands.RollbackListingSnapshot;

using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;

public sealed class RollbackListingSnapshotCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public long ListingId { get; init; }
    public long SnapshotId { get; init; }
    public string? OwnerUserId { get; init; }
}

public sealed class RollbackListingSnapshotCommandHandler(
    IListingRevisionSnapshotRepository snapshotRepository,
    IEtsyListingService listingService
) : IRequestHandler<RollbackListingSnapshotCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(RollbackListingSnapshotCommand request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (string.IsNullOrWhiteSpace(request.ShopId) || request.ListingId <= 0 || request.SnapshotId <= 0)
            return ServiceResponse.CreateError("Geçersiz mağaza, ilan veya snapshot kimliği.", HttpStatusCode.BadRequest);

        var snapshot = await snapshotRepository.GetByIdAsync(request.ShopId, request.SnapshotId, cancellationToken);
        if (snapshot is null || snapshot.ListingId != request.ListingId)
            return ServiceResponse.CreateNotFound($"İlan #{request.ListingId} için snapshot #{request.SnapshotId} bulunamadı.");

        var dto = new UpdateListingRequestDto(
            ShopId: request.ShopId,
            Title: snapshot.Title,
            Description: snapshot.Description,
            Tags: snapshot.Tags.ToList(),
            Materials: snapshot.Materials.ToList());

        var result = await listingService.UpdateListingAsync(
            request.ShopId,
            request.ListingId.ToString(CultureInfo.InvariantCulture),
            dto,
            cancellationToken);

        if (!result.Success)
            return ServiceResponse.CreateError(result.Message, HttpStatusCode.BadRequest);

        return ServiceResponse.CreateSuccess(
            $"İlan #{request.ListingId} başarıyla snapshot #{request.SnapshotId} sürümüne geri döndürüldü.",
            new { success = true, listingId = request.ListingId, restoredSnapshotId = request.SnapshotId });
    }
}
