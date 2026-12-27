namespace EtsyMarketPlace.Application.Features.Listings.Commands.EvaluatePreFlight;

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.ListingOptimization.PreFlight;
using MediatR;

public sealed class EvaluatePreFlightCommand : IRequest<ServiceResponse>
{
    public string ShopId { get; init; } = string.Empty;
    public PreFlightListingInput Input { get; init; } = null!;
}

public sealed class EvaluatePreFlightCommandHandler(
    IPreFlightListingGate preFlightGate
) : IRequestHandler<EvaluatePreFlightCommand, ServiceResponse>
{
    public Task<ServiceResponse> Handle(EvaluatePreFlightCommand request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromResult(ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout));

        if (request.Input == null)
            return Task.FromResult(ServiceResponse.CreateError("Pre-Flight değerlendirme girdisi boş olamaz.", HttpStatusCode.BadRequest));

        var result = preFlightGate.Evaluate(request.Input);
        return Task.FromResult(ServiceResponse.CreateSuccess(ResponseMessage.Succeed, result));
    }
}
