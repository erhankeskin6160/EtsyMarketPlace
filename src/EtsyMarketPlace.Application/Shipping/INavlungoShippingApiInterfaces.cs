namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Shipping;

public sealed record NavlungoShippingConfigViewDto(
    string Environment,
    string ClientId,
    bool HasClientSecret,
    string ClientSecretMask,
    bool IsConfigured,
    bool IsVerified,
    bool HasCompleteSenderAddress,
    NavlungoShippingSenderAddress? SenderAddress,
    DateTime? LastTestedAtUtc,
    string? LastError,
    DateTime? UpdatedAtUtc,
    string IdentityTokenUrl,
    string ApiBaseUrl);

public sealed class SaveNavlungoShippingConfigDto
{
    public string Environment { get; set; } = "Qa";
    public string ClientId { get; set; } = string.Empty;
    public string? ClientSecret { get; set; }
    public NavlungoShippingSenderAddress? SenderAddress { get; set; }
    public bool SkipLiveVerification { get; set; }
}

public sealed record NavlungoShippingTestResultDto(
    bool Success,
    string Environment,
    string Message,
    string? GrantedScope,
    int? ExpiresInSeconds);

public interface INavlungoShippingCredentialRepository
{
    Task<NavlungoShippingCredentialsState?> GetByUserIdAsync(string userId, CancellationToken ct = default);
    Task SaveAsync(NavlungoShippingCredentialsState state, CancellationToken ct = default);
    Task DeleteAsync(string userId, CancellationToken ct = default);
}

public interface INavlungoShippingApiClient
{
    Task<NavlungoStoreApiResult<NavlungoOAuthTokenResult>> RequestClientCredentialsTokenAsync(
        NavlungoEnvironment environment,
        string clientId,
        string clientSecret,
        string? scope = null,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingRatesResponse>> CreateRatesAsync(
        string userId,
        NavlungoShippingRatesRequest request,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>> CreateShipmentAsync(
        string userId,
        NavlungoShippingCreateShipmentRequest request,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>> CreateLabelAsync(
        string userId,
        long reference,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingShipmentDetailResponse>> GetShipmentAsync(
        string userId,
        long reference,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingTrackingResponse>> GetTrackingAsync(
        string userId,
        long reference,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingUploadDocumentsResponse>> UploadDocumentsAsync(
        string userId,
        long reference,
        NavlungoShippingUploadDocumentsRequest request,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingVoidResponse>> VoidShipmentAsync(
        string userId,
        long reference,
        CancellationToken ct = default);

    Task<NavlungoStoreApiResult<NavlungoShippingEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(
        string userId,
        long reference,
        CancellationToken ct = default);
}
