namespace EtsyMarketPlace.Application.Features.OAuth;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Subscriptions;
using MediatR;

// 1. Import Token (Admin / Desktop bridge)
public sealed record ImportEtsyTokenCommand(
    string ShopId,
    string AccessToken,
    string RefreshToken,
    DateTimeOffset AccessTokenExpiresAt,
    string TokenType = "Bearer") : IRequest<ServiceResponse>;

public sealed class ImportEtsyTokenHandler(IEtsyTokenStore tokenStore)
    : IRequestHandler<ImportEtsyTokenCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ImportEtsyTokenCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId) ||
            string.IsNullOrWhiteSpace(request.AccessToken) ||
            string.IsNullOrWhiteSpace(request.RefreshToken) ||
            request.AccessTokenExpiresAt <= DateTimeOffset.UtcNow)
        {
            return ServiceResponse.CreateError("ShopId, geçerli access token, refresh token ve gelecekteki token son kullanma zamanı zorunludur.", HttpStatusCode.BadRequest);
        }

        var shopId = request.ShopId.Trim();
        var tokenType = string.IsNullOrWhiteSpace(request.TokenType) ? "Bearer" : request.TokenType.Trim();

        await tokenStore.SaveAsync(
            shopId,
            new EtsyOAuthToken(
                request.AccessToken.Trim(),
                request.RefreshToken.Trim(),
                request.AccessTokenExpiresAt,
                tokenType),
            cancellationToken);

        var savedToken = await tokenStore.GetAsync(shopId, cancellationToken);
        if (savedToken is null)
            return ServiceResponse.CreateError("Token kaydedilemedi.", HttpStatusCode.InternalServerError);

        return ServiceResponse.CreateSuccess("Etsy token başarıyla kaydedildi.", new
        {
            saved = true,
            shopId,
            expiresAt = savedToken.AccessTokenExpiresAt,
            isExpired = savedToken.AccessTokenExpiresAt <= DateTimeOffset.UtcNow,
            tokenType = savedToken.TokenType
        });
    }
}

// 2. Token Status
public sealed record GetEtsyTokenStatusQuery(string ShopId) : IRequest<ServiceResponse>;

public sealed class GetEtsyTokenStatusHandler(
    IEtsyTokenStore tokenStore,
    IEtsyOAuthService oauthService)
    : IRequestHandler<GetEtsyTokenStatusQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetEtsyTokenStatusQuery request, CancellationToken cancellationToken)
    {
        var token = await tokenStore.GetAsync(request.ShopId, cancellationToken);
        if (token is null)
            return ServiceResponse.CreateError("Token bulunamadı.", HttpStatusCode.NotFound);

        if (token.AccessTokenExpiresAt <= DateTimeOffset.UtcNow && !string.IsNullOrWhiteSpace(token.RefreshToken))
        {
            try
            {
                var refreshed = await oauthService.RefreshTokenAsync(request.ShopId, token.RefreshToken, cancellationToken);
                await tokenStore.SaveAsync(request.ShopId, refreshed, cancellationToken);
                token = refreshed;
            }
            catch
            {
                // Refresh token da geçersizleşmişse isExpired true kalır
            }
        }

        return ServiceResponse.CreateSuccess("Token durumu getirildi.", new
        {
            exists = true,
            shopId = request.ShopId,
            expiresAt = token.AccessTokenExpiresAt,
            isExpired = token.AccessTokenExpiresAt <= DateTimeOffset.UtcNow,
            tokenType = token.TokenType
        });
    }
}

// 3. Refresh Token
public sealed record RefreshEtsyTokenCommand(string ShopId) : IRequest<ServiceResponse>;

public sealed class RefreshEtsyTokenHandler(
    IEtsyTokenStore tokenStore,
    IEtsyOAuthService oauthService)
    : IRequestHandler<RefreshEtsyTokenCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(RefreshEtsyTokenCommand request, CancellationToken cancellationToken)
    {
        var token = await tokenStore.GetAsync(request.ShopId, cancellationToken);
        if (token is null)
            return ServiceResponse.CreateError("Bu mağaza için kayıtlı token bulunamadı.", HttpStatusCode.NotFound);

        try
        {
            var refreshed = await oauthService.RefreshTokenAsync(request.ShopId, token.RefreshToken, cancellationToken);
            await tokenStore.SaveAsync(request.ShopId, refreshed, cancellationToken);
            return ServiceResponse.CreateSuccess("Etsy OAuth v3 token başarıyla yenilendi.", new
            {
                success = true,
                shopId = request.ShopId,
                expiresAt = refreshed.AccessTokenExpiresAt,
                isExpired = false,
                message = "Etsy OAuth v3 token başarıyla yenilendi."
            });
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError("Token yenilenemedi: " + ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

// 4. Connect Url (ShopId opsiyonel — son kullanıcı Shop ID bilmeden bağlanabilir)
public sealed record GetEtsyOAuthConnectUrlQuery(
    string? ShopId,
    string? RedirectUri,
    string? AuthenticatedUserId = null) : IRequest<ServiceResponse>;

public sealed class GetEtsyOAuthConnectUrlHandler(IEtsyOAuthService oauthService)
    : IRequestHandler<GetEtsyOAuthConnectUrlQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetEtsyOAuthConnectUrlQuery request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await oauthService.CreatePkceConnectUrlAsync(
                request.ShopId,
                request.RedirectUri,
                request.AuthenticatedUserId,
                cancellationToken);
            return ServiceResponse.CreateSuccess("Etsy yetkilendirme bağlantısı üretildi.", result);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

// 5. Exchange Code + Otomatik Etsy Mağaza Keşfi + Kullanıcıya Bağlama + Taze JWT
public sealed record ExchangeEtsyOAuthCodeCommand(
    string? ShopId,
    string Code,
    string? State,
    string? CodeVerifier,
    string? RedirectUri,
    string? AuthenticatedUserId = null,
    bool IsAdmin = false,
    string? RemoteIpAddress = null) : IRequest<ServiceResponse>;

public sealed class ExchangeEtsyOAuthCodeHandler(
    IEtsyTokenStore tokenStore,
    IEtsyOAuthService oauthService,
    IEtsyShopDiscoveryService? shopDiscoveryService = null,
    IUserRepository? userRepository = null,
    ISubscriptionEntitlementService? entitlementService = null,
    JwtTokenService? jwtTokenService = null)
    : IRequestHandler<ExchangeEtsyOAuthCodeCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ExchangeEtsyOAuthCodeCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
            return ServiceResponse.CreateError("Etsy yetkilendirme kodu (code) gereklidir.", HttpStatusCode.BadRequest);

        try
        {
            var newToken = await oauthService.ExchangeCodeWithPkceAsync(
                request.ShopId,
                request.Code.Trim(),
                request.State,
                request.CodeVerifier,
                request.RedirectUri,
                request.AuthenticatedUserId,
                cancellationToken);

            // 1. Etsy'den kullanıcının sahip olduğu gerçek mağazayı otomatik keşfet
            string? resolvedShopId = string.IsNullOrWhiteSpace(request.ShopId) ? null : request.ShopId.Trim();
            string? resolvedShopName = null;

            if (shopDiscoveryService is not null)
            {
                var ownedShops = await shopDiscoveryService.DiscoverOwnedShopsAsync(newToken.AccessToken, cancellationToken);
                if (ownedShops.Count == 0 && string.IsNullOrWhiteSpace(resolvedShopId))
                {
                    return ServiceResponse.CreateError(
                        "Bu Etsy hesabında aktif bir satıcı mağazası bulunamadı. Lütfen satıcı mağazanızın bulunduğu Etsy hesabıyla giriş yapın.",
                        HttpStatusCode.BadRequest);
                }

                if (ownedShops.Count > 0)
                {
                    var matched = !string.IsNullOrWhiteSpace(resolvedShopId)
                        ? ownedShops.FirstOrDefault(s => string.Equals(s.ShopId, resolvedShopId, StringComparison.Ordinal))
                        : null;

                    var selected = matched ?? ownedShops[0];
                    resolvedShopId = selected.ShopId;
                    resolvedShopName = selected.ShopName;
                }
            }

            if (string.IsNullOrWhiteSpace(resolvedShopId))
            {
                return ServiceResponse.CreateError(
                    "Etsy mağaza kimliği otomatik olarak belirlenemedi. Lütfen tekrar deneyin.",
                    HttpStatusCode.BadRequest);
            }

            // 2. Oturumdaki kullanıcıya mağazayı güvenli şekilde bağla ve abonelik kotasını denetle
            string? refreshedJwt = null;
            UserDto? updatedUserDto = null;

            if (!string.IsNullOrWhiteSpace(request.AuthenticatedUserId) &&
                !string.Equals(request.AuthenticatedUserId, "api-client", StringComparison.OrdinalIgnoreCase) &&
                userRepository is not null)
            {
                var user = await userRepository.GetByIdAsync(request.AuthenticatedUserId, cancellationToken);
                if (user is not null)
                {
                    var currentShops = user.AssignedShopIds
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .ToList();

                    var alreadyAssigned = currentShops.Contains(resolvedShopId, StringComparer.Ordinal);
                    var isAdminExempt = request.IsAdmin || UserRoles.IsAdminRole(user.Role);

                    if (!alreadyAssigned && !isAdminExempt && entitlementService is not null)
                    {
                        var summary = await entitlementService.GetEntitlementSummaryAsync(
                            user.Id,
                            user.Role,
                            user.Username,
                            cancellationToken);

                        if (currentShops.Count >= summary.MaxShops)
                        {
                            return ServiceResponse.CreateError(
                                $"Mevcut paketiniz en fazla {summary.MaxShops} Etsy mağazası bağlamanıza izin veriyor. Yeni mağaza eklemek için paketinizi yükseltebilir veya mevcut bir mağaza bağlantısını kaldırabilirsiniz.",
                                HttpStatusCode.Forbidden);
                        }
                    }

                    if (!alreadyAssigned)
                    {
                        currentShops.Add(resolvedShopId);
                        var updatedUser = user with { AssignedShopIds = currentShops };
                        await userRepository.UpdateUserAsync(updatedUser, cancellationToken);
                        user = updatedUser;
                    }

                    await userRepository.AddAuditLogAsync(
                        new AuditLogEntry(
                            0,
                            user.Id,
                            user.Username,
                            "EtsyShopConnected",
                            $"Etsy mağazası bağlandı: {resolvedShopName ?? resolvedShopId} (ID: {resolvedShopId})",
                            request.RemoteIpAddress,
                            DateTimeOffset.UtcNow),
                        cancellationToken);

                    if (jwtTokenService is not null)
                    {
                        refreshedJwt = jwtTokenService.GenerateToken(user);
                    }

                    updatedUserDto = user.ToDto();
                }
            }

            // 3. Token'ı ve gerçek mağaza adını şifreli kaydet
            await tokenStore.SaveAsync(resolvedShopId, newToken, resolvedShopName, cancellationToken);

            var displayName = string.IsNullOrWhiteSpace(resolvedShopName) ? resolvedShopId : resolvedShopName;
            return ServiceResponse.CreateSuccess(
                $"'{displayName}' Etsy mağazanız başarıyla bağlandı!",
                new
                {
                    success = true,
                    shopId = resolvedShopId,
                    shopName = displayName,
                    expiresAt = newToken.AccessTokenExpiresAt,
                    isExpired = false,
                    token = refreshedJwt,
                    user = updatedUserDto,
                    message = $"'{displayName}' Etsy mağazanız başarıyla bağlandı!"
                });
        }
        catch (UnauthorizedAccessException ex)
        {
            return ServiceResponse.CreateError(ex.Message, HttpStatusCode.Forbidden);
        }
        catch (Exception ex)
        {
            return ServiceResponse.CreateError("Etsy mağaza bağlantısı tamamlanamadı: " + ex.Message, HttpStatusCode.BadRequest);
        }
    }
}

// 6. Disconnect Shop (Son kullanıcı kendi mağazasının bağlantısını temizce kesebilir)
public sealed record DisconnectEtsyShopCommand(
    string ShopId,
    string? AuthenticatedUserId,
    bool IsAdmin = false,
    string? RemoteIpAddress = null) : IRequest<ServiceResponse>;

public sealed class DisconnectEtsyShopHandler(
    IEtsyTokenStore tokenStore,
    IUserRepository? userRepository = null,
    JwtTokenService? jwtTokenService = null)
    : IRequestHandler<DisconnectEtsyShopCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(DisconnectEtsyShopCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ShopId))
            return ServiceResponse.CreateError("Bağlantısı kesilecek mağaza belirtilmedi.", HttpStatusCode.BadRequest);

        var targetShopId = request.ShopId.Trim();
        string? refreshedJwt = null;
        UserDto? updatedUserDto = null;

        if (!string.IsNullOrWhiteSpace(request.AuthenticatedUserId) &&
            !string.Equals(request.AuthenticatedUserId, "api-client", StringComparison.OrdinalIgnoreCase) &&
            userRepository is not null)
        {
            var user = await userRepository.GetByIdAsync(request.AuthenticatedUserId, cancellationToken);
            if (user is null)
                return ServiceResponse.CreateError("Kullanıcı oturumu bulunamadı.", HttpStatusCode.Unauthorized);

            var isAdminExempt = request.IsAdmin || UserRoles.IsAdminRole(user.Role);
            var hasAccess = isAdminExempt || user.AssignedShopIds.Any(s => string.Equals(s?.Trim(), targetShopId, StringComparison.Ordinal));
            if (!hasAccess)
                return ServiceResponse.CreateError("Bu mağaza üzerinde işlem yapma yetkiniz bulunmuyor.", HttpStatusCode.Forbidden);

            var remainingShops = user.AssignedShopIds
                .Where(s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s.Trim(), targetShopId, StringComparison.Ordinal))
                .Select(s => s.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var updatedUser = user with { AssignedShopIds = remainingShops };
            await userRepository.UpdateUserAsync(updatedUser, cancellationToken);

            await userRepository.AddAuditLogAsync(
                new AuditLogEntry(
                    0,
                    user.Id,
                    user.Username,
                    "EtsyShopDisconnected",
                    $"Etsy mağaza bağlantısı kaldırıldı (ID: {targetShopId})",
                    request.RemoteIpAddress,
                    DateTimeOffset.UtcNow),
                cancellationToken);

            if (jwtTokenService is not null)
                refreshedJwt = jwtTokenService.GenerateToken(updatedUser);

            updatedUserDto = updatedUser.ToDto();
        }

        await tokenStore.DeleteAsync(targetShopId, cancellationToken);

        return ServiceResponse.CreateSuccess("Mağaza bağlantısı başarıyla kaldırıldı.", new
        {
            success = true,
            disconnectedShopId = targetShopId,
            token = refreshedJwt,
            user = updatedUserDto
        });
    }
}

// 7. Connected Shops
public sealed record GetConnectedShopsQuery(
    IReadOnlyCollection<string>? AllowedShopIds = null,
    bool IsAdmin = true) : IRequest<ServiceResponse>;

public sealed class GetConnectedShopsHandler(IEtsyTokenStore tokenStore)
    : IRequestHandler<GetConnectedShopsQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetConnectedShopsQuery request, CancellationToken cancellationToken)
    {
        var shops = await tokenStore.GetConnectedShopsAsync(cancellationToken);

        if (!request.IsAdmin)
        {
            var allowed = (request.AllowedShopIds ?? Array.Empty<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .ToHashSet(StringComparer.Ordinal);

            if (allowed.Count == 0)
            {
                return ServiceResponse.CreateSuccess("Bağlı mağazalar getirildi.", Array.Empty<EtsyConnectedShopDto>());
            }

            var filtered = shops
                .Where(s => allowed.Contains(s.ShopId))
                .ToList();

            return ServiceResponse.CreateSuccess("Bağlı mağazalar getirildi.", filtered);
        }

        if (shops.Count == 0)
        {
            var defaultShop = new EtsyConnectedShopDto("53236321", "53236321", true, null, false);
            return ServiceResponse.CreateSuccess("Bağlı mağazalar getirildi.", new[] { defaultShop });
        }

        return ServiceResponse.CreateSuccess("Bağlı mağazalar getirildi.", shops);
    }
}
