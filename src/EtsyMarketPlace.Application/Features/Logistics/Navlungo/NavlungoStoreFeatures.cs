namespace EtsyMarketPlace.Application.Features.Logistics.Navlungo;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using MediatR;

// 1. OAuth2 Connect URL (Authenticated user initiates 1-click "Navlungo ile Bağlan")
public sealed record GetNavlungoOAuthConnectUrlQuery(
    string? ReturnUrl = null,
    string? RequestOrigin = null) : IRequest<ServiceResponse>;

public sealed class GetNavlungoOAuthConnectUrlHandler(
    ICurrentUserAccessor currentUser,
    INavlungoOAuthService oauthService)
    : IRequestHandler<GetNavlungoOAuthConnectUrlQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoOAuthConnectUrlQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        try
        {
            var result = await oauthService.CreateConnectUrlAsync(
                currentUser.UserId,
                request.ReturnUrl,
                request.RequestOrigin,
                cancellationToken);

            return ServiceResponse.CreateSuccess("Navlungo OAuth2 yetkilendirme bağlantısı oluşturuldu.", result);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

// 2. OAuth2 Callback Completion (Server-side callback or explicit code exchange)
public sealed record CompleteNavlungoOAuthCallbackCommand(
    string Code,
    string State,
    string? RequestOrigin = null) : IRequest<ServiceResponse>;

public sealed class CompleteNavlungoOAuthCallbackHandler(
    INavlungoOAuthService oauthService)
    : IRequestHandler<CompleteNavlungoOAuthCallbackCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(CompleteNavlungoOAuthCallbackCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.State))
            return ServiceResponse.CreateError("Navlungo callback parametreleri (code, state) eksik.", HttpStatusCode.BadRequest);

        var result = await oauthService.CompleteCallbackAsync(
            request.Code.Trim(),
            request.State.Trim(),
            request.RequestOrigin,
            cancellationToken);

        return result.Success
            ? ServiceResponse.CreateSuccess("Navlungo Store API hesabı başarıyla bağlandı.", result)
            : ServiceResponse.CreateError(result.ErrorMessage ?? "Navlungo OAuth bağlantısı tamamlanamadı.", HttpStatusCode.BadRequest);
    }
}

// 3. Connection Status Query
public sealed record GetNavlungoConnectionStatusQuery(string? RequestOrigin = null) : IRequest<ServiceResponse>;

public sealed class GetNavlungoConnectionStatusHandler(
    ICurrentUserAccessor currentUser,
    INavlungoAppConfigService appConfigService,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<GetNavlungoConnectionStatusQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoConnectionStatusQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var appCfg = await appConfigService.GetEffectiveConfigAsync(request.RequestOrigin, cancellationToken);
        var conn = await connectionRepository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        bool legacyPortalValid = NavlungoSettingsStore.Load().IsSessionValid;

        // Ortam değiştiyse (ör. QA'dan Prod'a geçildiyse) eski ortam token'ını bağlı sayma
        bool envMatches = conn != null && conn.Environment == appCfg.Environment;
        bool isUsable = envMatches && conn!.IsUsable;

        var dto = new NavlungoConnectionStatusDto(
            IsAppConfigured: appCfg.IsConfigured,
            Environment: appCfg.EnvironmentName,
            ApiBaseUrl: appCfg.ApiBaseUrl,
            CallbackUrl: appCfg.CallbackUrl,
            IsConnected: isUsable,
            ConnectionStatus: envMatches ? conn!.ConnectionStatus : NavlungoConnectionStatuses.Disconnected,
            HasRefreshToken: envMatches && conn!.HasRefreshToken,
            IsAccessTokenValid: envMatches && conn!.HasValidAccessToken,
            AccessTokenExpiresAtUtc: envMatches && conn!.AccessTokenExpiresAtUtc > DateTime.MinValue ? conn.AccessTokenExpiresAtUtc : null,
            StoreId: envMatches && !string.IsNullOrWhiteSpace(conn!.StoreId) ? conn.StoreId : null,
            StoreName: envMatches && !string.IsNullOrWhiteSpace(conn!.StoreName) ? conn.StoreName : null,
            IossNumber: envMatches && !string.IsNullOrWhiteSpace(conn!.IossNumber) ? conn.IossNumber : null,
            LastError: envMatches ? conn!.LastError : null,
            ConnectedAtUtc: envMatches ? conn!.ConnectedAtUtc : null,
            UpdatedAtUtc: envMatches ? conn!.UpdatedAtUtc : null,
            LegacyPortalFallbackActive: !isUsable && legacyPortalValid);

        return ServiceResponse.CreateSuccess("Navlungo bağlantı durumu getirildi.", dto);
    }
}

// 4. Manual Refresh Token Command
public sealed record RefreshNavlungoOAuthTokenCommand() : IRequest<ServiceResponse>;

public sealed class RefreshNavlungoOAuthTokenHandler(
    ICurrentUserAccessor currentUser,
    INavlungoOAuthService oauthService)
    : IRequestHandler<RefreshNavlungoOAuthTokenCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(RefreshNavlungoOAuthTokenCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        try
        {
            var refreshed = await oauthService.EnsureValidAccessTokenAsync(currentUser.UserId, forceRefresh: true, cancellationToken);
            return ServiceResponse.CreateSuccess("Navlungo erişim anahtarı (Access Token) başarıyla yenilendi.", new
            {
                isConnected = refreshed.IsUsable,
                connectionStatus = refreshed.ConnectionStatus,
                accessTokenExpiresAtUtc = refreshed.AccessTokenExpiresAtUtc,
                storeId = refreshed.StoreId,
                storeName = refreshed.StoreName
            });
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError($"Navlungo token yenilenemedi: {ex.Message}", HttpStatusCode.BadRequest);
        }
    }
}

// 5. Disconnect Command
public sealed record DisconnectNavlungoCommand() : IRequest<ServiceResponse>;

public sealed class DisconnectNavlungoHandler(
    ICurrentUserAccessor currentUser,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<DisconnectNavlungoCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(DisconnectNavlungoCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        await connectionRepository.DeleteAsync(currentUser.UserId, cancellationToken);
        return ServiceResponse.CreateSuccess("Navlungo Store API bağlantısı güvenli şekilde kaldırıldı.", new { disconnected = true });
    }
}

// 6. List Stores Query
public sealed record GetNavlungoStoresQuery() : IRequest<ServiceResponse>;

public sealed class GetNavlungoStoresHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<GetNavlungoStoresQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoStoresQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var res = await storeApiClient.GetStoresAsync(currentUser.UserId, cancellationToken);
        if (!res.IsSuccess)
            return ServiceResponse.CreateError(res.ErrorMessage, HttpStatusCode.BadRequest);

        var stores = res.Data ?? Array.Empty<NavlungoStoreDto>();
        var conn = await connectionRepository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        if (conn != null && string.IsNullOrWhiteSpace(conn.StoreId) && stores.Count > 0)
        {
            await connectionRepository.UpdateSelectedStoreAsync(currentUser.UserId, stores[0].StoreId, stores[0].Name, cancellationToken);
            conn.StoreId = stores[0].StoreId;
        }

        return ServiceResponse.CreateSuccess("Navlungo mağazaları listelendi.", new
        {
            selectedStoreId = conn?.StoreId,
            stores
        });
    }
}

// 7. Create Store Command (1-time Sender & Invoice Address Setup)
public sealed record CreateNavlungoStoreCommand(
    string Name,
    string? Url,
    NavlungoStoreAddress StoreAddress,
    NavlungoStoreAddress? InvoiceAddress,
    bool InvoiceSameAsStore = true) : IRequest<ServiceResponse>;

public sealed class CreateNavlungoStoreHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<CreateNavlungoStoreCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(CreateNavlungoStoreCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var invoiceAddr = request.InvoiceSameAsStore || request.InvoiceAddress is null
            ? request.StoreAddress
            : request.InvoiceAddress;

        var createReq = new NavlungoCreateStoreRequest
        {
            Name = request.Name.Trim(),
            Url = string.IsNullOrWhiteSpace(request.Url) ? null : request.Url.Trim(),
            StoreAddress = request.StoreAddress,
            InvoiceAddress = invoiceAddr
        };

        var res = await storeApiClient.CreateStoreAsync(currentUser.UserId, createReq, cancellationToken);
        if (!res.IsSuccess || res.Data == null || string.IsNullOrWhiteSpace(res.Data.StoreId))
            return ServiceResponse.CreateError(string.IsNullOrWhiteSpace(res.ErrorMessage) ? "Navlungo mağazası oluşturulamadı." : res.ErrorMessage, HttpStatusCode.BadRequest);

        await connectionRepository.UpdateSelectedStoreAsync(
            currentUser.UserId,
            res.Data.StoreId.Trim(),
            createReq.Name,
            cancellationToken);

        return ServiceResponse.CreateSuccess("Navlungo mağazası ve gönderici/fatura adresi başarıyla oluşturuldu.", new
        {
            storeId = res.Data.StoreId.Trim(),
            name = createReq.Name
        });
    }
}

// 8. Select Active Store Command
public sealed record SelectNavlungoStoreCommand(string StoreId, string? StoreName = null) : IRequest<ServiceResponse>;

public sealed class SelectNavlungoStoreHandler(
    ICurrentUserAccessor currentUser,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<SelectNavlungoStoreCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SelectNavlungoStoreCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        if (string.IsNullOrWhiteSpace(request.StoreId))
            return ServiceResponse.CreateError("Seçilecek mağaza ID boş olamaz.", HttpStatusCode.BadRequest);

        await connectionRepository.UpdateSelectedStoreAsync(
            currentUser.UserId,
            request.StoreId.Trim(),
            string.IsNullOrWhiteSpace(request.StoreName) ? request.StoreId.Trim() : request.StoreName.Trim(),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Aktif Navlungo mağazası güncellendi.", new
        {
            storeId = request.StoreId.Trim(),
            storeName = request.StoreName?.Trim() ?? request.StoreId.Trim()
        });
    }
}

// 9. Sync Store IOSS Command
public sealed record SyncNavlungoStoreIossCommand(string? StoreId, string? IossNumber) : IRequest<ServiceResponse>;

public sealed class SyncNavlungoStoreIossHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient,
    INavlungoConnectionRepository connectionRepository)
    : IRequestHandler<SyncNavlungoStoreIossCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SyncNavlungoStoreIossCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var conn = await connectionRepository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        string storeId = !string.IsNullOrWhiteSpace(request.StoreId) ? request.StoreId.Trim() : (conn?.StoreId ?? string.Empty);
        if (string.IsNullOrWhiteSpace(storeId))
            return ServiceResponse.CreateError("Aktif Navlungo mağazası bulunamadı.", HttpStatusCode.BadRequest);

        if (string.IsNullOrWhiteSpace(request.IossNumber))
        {
            var delRes = await storeApiClient.DeleteStoreIossAsync(currentUser.UserId, storeId, cancellationToken);
            if (!delRes.IsSuccess)
                return ServiceResponse.CreateError(delRes.ErrorMessage, HttpStatusCode.BadRequest);

            await connectionRepository.UpdateIossNumberAsync(currentUser.UserId, string.Empty, cancellationToken);
            return ServiceResponse.CreateSuccess("Navlungo mağazasının IOSS numarası kaldırıldı.", new { storeId, iossNumber = "" });
        }

        string normalized = request.IossNumber.Trim().ToUpperInvariant();
        var setRes = await storeApiClient.SetStoreIossAsync(currentUser.UserId, storeId, normalized, cancellationToken);
        if (!setRes.IsSuccess)
            return ServiceResponse.CreateError(setRes.ErrorMessage, HttpStatusCode.BadRequest);

        await connectionRepository.UpdateIossNumberAsync(currentUser.UserId, normalized, cancellationToken);
        return ServiceResponse.CreateSuccess("Navlungo mağazası için IOSS numarası tanımlandı.", new { storeId, iossNumber = normalized });
    }
}

// 10. Void Pre-Warehouse Shipment Command
public sealed record VoidNavlungoShipmentCommand(Guid ShipmentId) : IRequest<ServiceResponse>;

public sealed class VoidNavlungoShipmentHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient)
    : IRequestHandler<VoidNavlungoShipmentCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(VoidNavlungoShipmentCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        if (request.ShipmentId == Guid.Empty)
            return ServiceResponse.CreateError("Geçersiz Navlungo gönderi ID'si.", HttpStatusCode.BadRequest);

        var res = await storeApiClient.VoidShipmentAsync(currentUser.UserId, request.ShipmentId, cancellationToken);
        return res.IsSuccess
            ? ServiceResponse.CreateSuccess("Navlungo gönderisi başarıyla iptal edildi.", new { shipmentId = request.ShipmentId, voided = true })
            : ServiceResponse.CreateError(res.ErrorMessage, HttpStatusCode.BadRequest);
    }
}

// 11. ETGB Download URL Query
public sealed record GetNavlungoEtgbUrlQuery(Guid ShipmentId) : IRequest<ServiceResponse>;

public sealed class GetNavlungoEtgbUrlHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient)
    : IRequestHandler<GetNavlungoEtgbUrlQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoEtgbUrlQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        if (request.ShipmentId == Guid.Empty)
            return ServiceResponse.CreateError("Geçersiz Navlungo gönderi ID'si.", HttpStatusCode.BadRequest);

        var res = await storeApiClient.GetEtgbDownloadUrlAsync(currentUser.UserId, request.ShipmentId, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("ETGB indirme bağlantısı getirildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, HttpStatusCode.BadRequest);
    }
}

// 12. Shipment Detail Query (Depo ölçüm & güncel fiyat)
public sealed record GetNavlungoShipmentDetailQuery(string ShipmentReference) : IRequest<ServiceResponse>;

public sealed class GetNavlungoShipmentDetailHandler(
    ICurrentUserAccessor currentUser,
    INavlungoStoreApiClient storeApiClient)
    : IRequestHandler<GetNavlungoShipmentDetailQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoShipmentDetailQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        if (string.IsNullOrWhiteSpace(request.ShipmentReference))
            return ServiceResponse.CreateError("Gönderi referans numarası zorunludur.", HttpStatusCode.BadRequest);

        var res = await storeApiClient.GetShipmentDetailAsync(currentUser.UserId, request.ShipmentReference.Trim(), cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("Gönderi detayları getirildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, HttpStatusCode.BadRequest);
    }
}

// 13. Admin Platform App Config Queries & Commands
public sealed record GetNavlungoAdminAppConfigQuery(string? RequestOrigin = null) : IRequest<ServiceResponse>;

public sealed class GetNavlungoAdminAppConfigHandler(
    INavlungoAppConfigService appConfigService)
    : IRequestHandler<GetNavlungoAdminAppConfigQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoAdminAppConfigQuery request, CancellationToken cancellationToken)
    {
        var view = await appConfigService.GetAdminConfigViewAsync(request.RequestOrigin, cancellationToken);
        return ServiceResponse.CreateSuccess("Navlungo uygulama yapılandırması getirildi.", view);
    }
}

public sealed record SaveNavlungoAdminAppConfigCommand(
    SaveNavlungoAdminAppConfigDto Config,
    string? RequestOrigin = null) : IRequest<ServiceResponse>;

public sealed class SaveNavlungoAdminAppConfigHandler(
    INavlungoAppConfigService appConfigService)
    : IRequestHandler<SaveNavlungoAdminAppConfigCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveNavlungoAdminAppConfigCommand request, CancellationToken cancellationToken)
    {
        try
        {
            var saved = await appConfigService.SaveAdminConfigAsync(request.Config, request.RequestOrigin, cancellationToken);
            return ServiceResponse.CreateSuccess("Navlungo Store API uygulama ayarları şifreli olarak kaydedildi.", saved);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}
