namespace EtsyMarketPlace.Application.ListingOptimization.PreFlight;

public interface IPreFlightListingGate
{
    PreFlightEvaluationResult Evaluate(PreFlightListingInput input);
}
