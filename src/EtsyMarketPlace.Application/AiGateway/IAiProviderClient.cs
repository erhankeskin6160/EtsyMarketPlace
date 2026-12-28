namespace EtsyMarketPlace.Application.AiGateway;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public interface IAiProviderClient
{
    Task<AiProviderCompletionResult> CompleteAsync(
        AiProviderCompletionRequest request,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<AiProviderStreamChunk> StreamAsync(
        AiProviderCompletionRequest request,
        CancellationToken cancellationToken = default);

    Task<AiProviderTestResponse> TestConnectionAsync(
        string provider,
        string apiKey,
        string? model = null,
        CancellationToken cancellationToken = default);
}
