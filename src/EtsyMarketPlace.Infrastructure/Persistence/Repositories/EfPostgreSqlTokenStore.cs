namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;

/// <summary>
/// PostgreSQL 16 EF Core ve LINQ tabanlı Etsy OAuth Token deposu.
/// Sıfır ham SQL veya ADO.NET; tamamen şifrelenmiş ve tip güvenli LINQ sorguları.
/// </summary>
public sealed class EfPostgreSqlTokenStore : IEtsyTokenStore
{
    private readonly DbContextLeaseProvider _dbLease;
    private readonly IDataProtector _protector;
    private readonly ILogger<EfPostgreSqlTokenStore> _logger;
    private readonly SqliteEtsyIntegrationStore? _fallbackStore;

    public EfPostgreSqlTokenStore(
        EtsyMarketPlaceDbContext context,
        IDataProtectionProvider protectionProvider,
        ILogger<EfPostgreSqlTokenStore> logger,
        SqliteEtsyIntegrationStore? fallbackStore = null,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _protector = protectionProvider.CreateProtector("EtsyMarketPlace.EtsyOAuthToken.v2");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _fallbackStore = fallbackStore;
    }

    private static bool IsDatabaseUnavailableException(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is Npgsql.NpgsqlException ||
                current is System.Net.Sockets.SocketException ||
                current is TimeoutException)
            {
                return true;
            }
        }
        return false;
    }

    public async Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return null;

        string? connectionString = null;
        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            connectionString = lease.Context.Database.GetConnectionString();
            if (_fallbackStore != null && PostgresAvailabilityCircuitBreaker.IsCircuitOpen(connectionString))
            {
                return await _fallbackStore.GetAsync(shopId, cancellationToken);
            }

            var entity = await lease.Context.OAuthTokens
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.ShopId == shopId.Trim(), cancellationToken);
            PostgresAvailabilityCircuitBreaker.Reset(connectionString);

            if (entity is null)
            {
                return _fallbackStore != null ? await _fallbackStore.GetAsync(shopId, cancellationToken) : null;
            }

            string accessToken = UnprotectOrRaw(entity.AccessToken);
            string refreshToken = UnprotectOrRaw(entity.RefreshToken);

            return new EtsyOAuthToken(
                accessToken,
                refreshToken,
                entity.AccessTokenExpiresAt.ToUtcOffset(),
                entity.TokenType ?? "Bearer");
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            PostgresAvailabilityCircuitBreaker.Trip(connectionString);
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, OAuth token SQLite yedeğinden alınıyor (ShopId: {ShopId})", shopId);
            return _fallbackStore != null ? await _fallbackStore.GetAsync(shopId, cancellationToken) : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PostgreSQL'den OAuth token alınırken hata oluştu (ShopId: {ShopId}): {Message}", shopId, ex.Message);
            return _fallbackStore != null ? await _fallbackStore.GetAsync(shopId, cancellationToken) : null;
        }
    }

    public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) =>
        SaveAsync(shopId, token, shopName: null, cancellationToken);

    public async Task SaveAsync(string shopId, EtsyOAuthToken token, string? shopName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || token is null) return;

        try
        {
            var normalizedShopId = shopId.Trim();
            var normalizedShopName = string.IsNullOrWhiteSpace(shopName) ? null : shopName.Trim();
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var context = lease.Context;

            // Önce mağaza bağlantısının varlığından emin ol
            var shop = await context.ShopConnections
                .FirstOrDefaultAsync(s => s.ShopId == normalizedShopId, cancellationToken);

            if (shop is null)
            {
                shop = new ShopConnection
                {
                    ShopId = normalizedShopId,
                    ShopName = normalizedShopName ?? normalizedShopId,
                    IsActive = true
                };
                context.ShopConnections.Add(shop);
            }
            else
            {
                shop.IsActive = true;
                if (!string.IsNullOrWhiteSpace(normalizedShopName))
                {
                    shop.ShopName = normalizedShopName;
                }
            }

            var existing = await context.OAuthTokens
                .FirstOrDefaultAsync(t => t.ShopId == normalizedShopId, cancellationToken);

            var protectedAccess = _protector.Protect(token.AccessToken);
            var protectedRefresh = _protector.Protect(token.RefreshToken);

            if (existing is null)
            {
                context.OAuthTokens.Add(new OAuthToken
                {
                    ShopId = normalizedShopId,
                    AccessToken = protectedAccess,
                    RefreshToken = protectedRefresh,
                    AccessTokenExpiresAt = token.AccessTokenExpiresAt.UtcDateTime,
                    TokenType = string.IsNullOrWhiteSpace(token.TokenType) ? "Bearer" : token.TokenType
                });
            }
            else
            {
                existing.AccessToken = protectedAccess;
                existing.RefreshToken = protectedRefresh;
                existing.AccessTokenExpiresAt = token.AccessTokenExpiresAt.UtcDateTime;
                existing.TokenType = string.IsNullOrWhiteSpace(token.TokenType) ? "Bearer" : token.TokenType;
            }

            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Etsy OAuth token PostgreSQL'e başarıyla kaydedildi (ShopId: {ShopId}, ShopName: {ShopName})", normalizedShopId, shop.ShopName);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, OAuth token SQLite yedeğine kaydediliyor (ShopId: {ShopId})", shopId);
            if (_fallbackStore != null)
                await _fallbackStore.SaveAsync(shopId, token, shopName, cancellationToken);
            else
                throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PostgreSQL'e OAuth token kaydedilirken hata oluştu (ShopId: {ShopId}): {Message}", shopId, ex.Message);
            if (_fallbackStore != null)
                await _fallbackStore.SaveAsync(shopId, token, shopName, cancellationToken);
            else
                throw;
        }
    }

    public async Task DeleteAsync(string shopId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return;
        var normalizedShopId = shopId.Trim();

        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var context = lease.Context;

            var existingToken = await context.OAuthTokens
                .FirstOrDefaultAsync(t => t.ShopId == normalizedShopId, cancellationToken);
            if (existingToken is not null)
            {
                context.OAuthTokens.Remove(existingToken);
            }

            var shop = await context.ShopConnections
                .FirstOrDefaultAsync(s => s.ShopId == normalizedShopId, cancellationToken);
            if (shop is not null)
            {
                shop.IsActive = false;
            }

            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Etsy OAuth token PostgreSQL'den kaldırıldı (ShopId: {ShopId})", normalizedShopId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PostgreSQL'den OAuth token silinirken hata oluştu (ShopId: {ShopId}): {Message}", normalizedShopId, ex.Message);
        }

        if (_fallbackStore != null)
        {
            await _fallbackStore.DeleteAsync(normalizedShopId, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default)
    {
        string? connectionString = null;
        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var context = lease.Context;
            connectionString = context.Database.GetConnectionString();
            if (_fallbackStore != null && PostgresAvailabilityCircuitBreaker.IsCircuitOpen(connectionString))
            {
                return await _fallbackStore.GetConnectedShopsAsync(cancellationToken);
            }

            var shops = await context.ShopConnections
                .AsNoTracking()
                .Include(s => s.OAuthToken)
                .Where(s => s.IsActive && s.OAuthToken != null)
                .ToListAsync(cancellationToken);
            PostgresAvailabilityCircuitBreaker.Reset(connectionString);

            if (shops.Count == 0)
            {
                var tokens = await context.OAuthTokens.AsNoTracking().ToListAsync(cancellationToken);
                if (tokens.Count > 0)
                {
                    return tokens.Select(t => MapConnectedShop(
                        t.ShopId,
                        t.ShopId,
                        isActive: true,
                        t.AccessTokenExpiresAt)).ToList();
                }

                if (_fallbackStore != null)
                {
                    return await _fallbackStore.GetConnectedShopsAsync(cancellationToken);
                }

                return Array.Empty<EtsyConnectedShopDto>();
            }

            return shops.Select(s => MapConnectedShop(
                s.ShopId,
                s.ShopName,
                s.IsActive,
                s.OAuthToken?.AccessTokenExpiresAt)).ToList();
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            PostgresAvailabilityCircuitBreaker.Trip(connectionString);
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, bağlı mağazalar SQLite yedeğinden alınıyor");
            return _fallbackStore != null ? await _fallbackStore.GetConnectedShopsAsync(cancellationToken) : Array.Empty<EtsyConnectedShopDto>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PostgreSQL'den bağlı mağazalar alınırken hata oluştu: {Message}", ex.Message);
            return _fallbackStore != null ? await _fallbackStore.GetConnectedShopsAsync(cancellationToken) : Array.Empty<EtsyConnectedShopDto>();
        }
    }

    public static EtsyConnectedShopDto MapConnectedShop(
        string shopId,
        string? shopName,
        bool isActive,
        DateTime? accessTokenExpiresAt,
        DateTimeOffset? nowUtc = null)
    {
        var expiresAt = accessTokenExpiresAt.ToUtcOffset();
        var utcNow = nowUtc ?? DateTimeOffset.UtcNow;
        return new EtsyConnectedShopDto(
            shopId,
            string.IsNullOrWhiteSpace(shopName) ? shopId : shopName,
            isActive,
            expiresAt,
            expiresAt is null || expiresAt <= utcNow);
    }

    private string UnprotectOrRaw(string cipherOrRaw)
    {
        if (string.IsNullOrWhiteSpace(cipherOrRaw)) return string.Empty;
        try
        {
            return _protector.Unprotect(cipherOrRaw);
        }
        catch
        {
            // Şifresiz legacy token ise doğrudan dön
            return cipherOrRaw;
        }
    }
}
