namespace EtsyMarketPlace.Application.AiGateway;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public interface IUnifiedAiGatewayService
{
    Task<AiStreamPreFlightResult> ValidateStreamPreFlightAsync(
        AiGatewayChatRequest request,
        CancellationToken cancellationToken = default);

    Task<AiGatewayChatResponse> CompleteChatAsync(
        AiGatewayChatRequest request,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<AiGatewayStreamEvent> StreamChatAsync(
        AiGatewayChatRequest request,
        CancellationToken cancellationToken = default);

    Task<AiProviderTestResponse> TestConnectionAsync(
        AiProviderTestRequest request,
        CancellationToken cancellationToken = default);

    Task<PromptChainResult> ExecutePromptChainAsync(
        AiPromptChainRequest request,
        CancellationToken cancellationToken = default);
}
