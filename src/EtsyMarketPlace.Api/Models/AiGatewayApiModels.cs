namespace EtsyMarketPlace.Api.Models;

using EtsyMarketPlace.Application.AiGateway;

public sealed record MigrateUserAiKeysApiRequest(
    string? ShopId,
    string LegacySettingsJson);

public sealed record AiGatewayErrorResponse(
    bool Success,
    string Message,
    string Error,
    string ErrorMessage,
    int StatusCode,
    int UpstreamStatusCode,
    bool IsBudgetExceeded = false,
    string? Provider = null,
    string? ResolvedModel = null,
    AiGatewayTelemetry? Telemetry = null);
