namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Shipping;

public sealed record NavlungoConnectUrlResult(
    string AuthorizeUrl,
    string State,
    string CallbackUrl,
    string Environment);

public sealed record NavlungoOAuthCallbackResult(
    bool Success,
    string UserId,
    string Environment,
    string ConnectionStatus,
    string? StoreId,
    string? StoreName,
    int DiscoveredStoreCount,
    string FrontendReturnUrl,
    string? ErrorMessage = null);

public sealed record NavlungoConnectionStatusDto(
    bool IsAppConfigured,
    string Environment,
    string ApiBaseUrl,
    string CallbackUrl,
    bool IsConnected,
    string ConnectionStatus,
    bool HasRefreshToken,
    bool IsAccessTokenValid,
    DateTime? AccessTokenExpiresAtUtc,
    string? StoreId,
    string? StoreName,
    string? IossNumber,
    string? LastError,
    DateTime? ConnectedAtUtc,
    DateTime? UpdatedAtUtc,
    bool LegacyPortalFallbackActive);

public interface INavlungoAppConfigService
{
    Task<NavlungoResolvedAppConfig> GetEffectiveConfigAsync(string? requestOrigin = null, CancellationToken ct = default);
    Task<NavlungoAdminAppConfigDto> GetAdminConfigViewAsync(string? requestOrigin = null, CancellationToken ct = default);
    Task<NavlungoAdminAppConfigDto> SaveAdminConfigAsync(SaveNavlungoAdminAppConfigDto request, string? requestOrigin = null, CancellationToken ct = default);
}

public interface INavlungoConnectionRepository
{
    Task<NavlungoUserConnectionState?> GetByUserIdAsync(string userId, CancellationToken ct = default);
    Task SaveAsync(NavlungoUserConnectionState state, CancellationToken ct = default);
    Task UpdateSelectedStoreAsync(string userId, string storeId, string storeName, CancellationToken ct = default);
    Task UpdateIossNumberAsync(string userId, string? iossNumber, CancellationToken ct = default);
    Task MarkReauthRequiredAsync(string userId, string errorMessage, CancellationToken ct = default);
    Task DeleteAsync(string userId, CancellationToken ct = default);
}

public interface INavlungoOAuthService
{
    Task<NavlungoConnectUrlResult> CreateConnectUrlAsync(
        string userId,
        string? returnUrl = null,
        string? requestOrigin = null,
        CancellationToken ct = default);

    Task<NavlungoOAuthCallbackResult> CompleteCallbackAsync(
        string code,
        string state,
        string? requestOrigin = null,
        CancellationToken ct = default);

    Task<NavlungoOAuthTokenResult> ExchangeCodeAsync(
        string code,
        string codeVerifier,
        string? requestOrigin = null,
        CancellationToken ct = default);

    Task<NavlungoOAuthTokenResult> RefreshTokenAsync(
        string refreshToken,
        string? requestOrigin = null,
        CancellationToken ct = default);

    Task<NavlungoUserConnectionState> EnsureValidAccessTokenAsync(
        string userId,
        bool forceRefresh = false,
        CancellationToken ct = default);
}

public interface INavlungoStoreApiClient
{
    Task<NavlungoStoreApiResult<IReadOnlyList<NavlungoStoreDto>>> GetStoresAsync(string userId, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoCreateStoreResponse>> CreateStoreAsync(string userId, NavlungoCreateStoreRequest request, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<bool>> UpdateStoreAddressAsync(string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<bool>> UpdateInvoiceAddressAsync(string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<bool>> SetStoreIossAsync(string userId, string storeId, string iossNumber, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<bool>> DeleteStoreIossAsync(string userId, string storeId, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>> CreateOrderQuoteAsync(string userId, string storeId, NavlungoCreateOrderQuoteRequest request, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoShipOrderResponse>> ShipStoreOrderAsync(string userId, string storeId, string orderReference, NavlungoShipOrderRequest request, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoCreateLabelResponse>> CreateLabelAsync(string userId, Guid shipmentId, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoGetLabelResponse>> GetLabelAsync(string userId, Guid shipmentId, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoShipmentDetailResponse>> GetShipmentDetailAsync(string userId, string shipmentReference, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoTrackingResponse>> GetOrderTrackingAsync(string userId, string storeId, string orderReference, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<NavlungoEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(string userId, Guid shipmentId, CancellationToken ct = default);
    Task<NavlungoStoreApiResult<bool>> VoidShipmentAsync(string userId, Guid shipmentId, CancellationToken ct = default);
}
