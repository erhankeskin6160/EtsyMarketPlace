namespace EtsyMarketPlace.Application.Features.Listings.Commands.UpdateListing;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;

public class UpdateListingCommandHandler(
    IEtsyListingService listingService,
    IPreFlightListingGate? preFlightGate = null,
    IListingRevisionSnapshotRepository? snapshotRepository = null
) : IRequestHandler<UpdateListingCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UpdateListingCommandRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (preFlightGate != null && request.Dto != null)
        {
            var preFlight = preFlightGate.Evaluate(new PreFlightListingInput(
                Title: request.Dto.Title ?? string.Empty,
                Description: request.Dto.Description,
                Tags: request.Dto.Tags,
                Materials: request.Dto.Materials,
                AcknowledgeRiskOverride: request.AcknowledgeRiskOverride));

            if (!preFlight.CanProceed)
            {
                return ServiceResponse.CreateError(
                    "Pre-Flight güvenlik kalkanı güncellemeyi durdurdu: " + string.Join(" | ", preFlight.BlockReasons),
                    HttpStatusCode.UnprocessableEntity);
            }
        }

        long? snapshotId = null;
        if (snapshotRepository != null &&
            request.Dto != null &&
            long.TryParse(request.ListingId, out var numericListingId) &&
            numericListingId > 0)
        {
            try
            {
                var savedSnapshot = await snapshotRepository.SaveSnapshotAsync(
                    new SaveListingRevisionSnapshotRequest(
                        ShopId: request.ShopId,
                        ListingId: numericListingId,
                        OwnerUserId: request.OwnerUserId,
                        Source: request.Source,
                        Title: request.Dto.Title ?? string.Empty,
                        Description: request.Dto.Description ?? string.Empty,
                        Tags: request.Dto.Tags ?? [],
                        Materials: request.Dto.Materials ?? []),
                    cancellationToken);
                snapshotId = savedSnapshot.Id;
            }
            catch
            {
                // Snapshot kaydı hatası canlı Etsy güncellemesini engellemez
            }
        }

        var result = await listingService.UpdateListingAsync(request.ShopId, request.ListingId, request.Dto!, cancellationToken);
        if (!result.Success)
        {
            return ServiceResponse.CreateError(result.Message, HttpStatusCode.BadRequest);
        }

        return ServiceResponse.CreateSuccess("İlan başarıyla güncellendi.", new
        {
            success = true,
            listingId = result.ListingId,
            snapshotId,
            message = result.Message
        });
    }
}
