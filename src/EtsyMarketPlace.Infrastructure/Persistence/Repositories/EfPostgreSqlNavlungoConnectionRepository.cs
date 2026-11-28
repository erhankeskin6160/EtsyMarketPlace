namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Domain.Shipping;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// PostgreSQL 16 EF Core + IDataProtector tabanlı kullanıcı bazlı şifreli Navlungo OAuth2 bağlantı deposu.
/// Her kullanıcı (AspNetUsers.Id) yalnızca kendi şifreli token ve mağaza bilgilerine erişir.
/// PostgreSQL erişilemezse yerel SQLite yedeğine düşer.
/// </summary>
public sealed class EfPostgreSqlNavlungoConnectionRepository : INavlungoConnectionRepository
{
    public const string DataProtectionPurpose = "EtsyMarketPlace.NavlungoOAuth.v1";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly IDataProtector _protector;
    private readonly ILogger<EfPostgreSqlNavlungoConnectionRepository> _logger;
    private readonly SqliteEtsyIntegrationStore? _fallbackStore;

    public EfPostgreSqlNavlungoConnectionRepository(
        EtsyMarketPlaceDbContext context,
        IDataProtectionProvider protectionProvider,
        ILogger<EfPostgreSqlNavlungoConnectionRepository> logger,
        SqliteEtsyIntegrationStore? fallbackStore = null,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));
        if (protectionProvider is null)
            throw new ArgumentNullException(nameof(protectionProvider));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _protector = protectionProvider.CreateProtector(DataProtectionPurpose);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _fallbackStore = fallbackStore;
    }

    public async Task<NavlungoUserConnectionState?> GetByUserIdAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return null;

        string uid = userId.Trim();
        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var entity = await lease.Context.UserNavlungoConnections
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);

            return entity is null ? null : MapToState(entity);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo bağlantısı SQLite yedeğinden okunuyor.");
            var fallback = _fallbackStore != null
                ? await _fallbackStore.GetUserNavlungoConnectionAsync(uid, ct).ConfigureAwait(false)
                : null;
            return fallback is null ? null : MapToState(fallback);
        }
    }

    public async Task SaveAsync(NavlungoUserConnectionState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(state.UserId))
            throw new ArgumentException("UserId boş olamaz.", nameof(state));

        string uid = state.UserId.Trim();
        string protectedAccess = string.IsNullOrWhiteSpace(state.AccessToken) ? string.Empty : _protector.Protect(state.AccessToken);
        string protectedRefresh = string.IsNullOrWhiteSpace(state.RefreshToken) ? string.Empty : _protector.Protect(state.RefreshToken);
        string envStr = NavlungoEnvironmentHelper.ToStorageString(state.Environment);
        DateTime now = DateTime.UtcNow;

        var entityPayload = new UserNavlungoConnection
        {
            UserId = uid,
            Environment = envStr,
            EncryptedAccessToken = protectedAccess,
            EncryptedRefreshToken = protectedRefresh,
            AccessTokenExpiresAtUtc = state.AccessTokenExpiresAtUtc.Kind == DateTimeKind.Utc
                ? state.AccessTokenExpiresAtUtc
                : state.AccessTokenExpiresAtUtc.ToUniversalTime(),
            StoreId = state.StoreId?.Trim() ?? string.Empty,
            StoreName = state.StoreName?.Trim() ?? string.Empty,
            IossNumber = state.IossNumber?.Trim() ?? string.Empty,
            ConnectionStatus = string.IsNullOrWhiteSpace(state.ConnectionStatus)
                ? NavlungoConnectionStatuses.Connected
                : state.ConnectionStatus.Trim(),
            LastError = state.LastError,
            ConnectedAtUtc = state.ConnectedAtUtc == default ? now : state.ConnectedAtUtc,
            UpdatedAtUtc = now
        };

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var ctx = lease.Context;

            var existing = await ctx.UserNavlungoConnections
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);

            if (existing is null)
            {
                ctx.UserNavlungoConnections.Add(entityPayload);
            }
            else
            {
                existing.Environment = entityPayload.Environment;
                existing.EncryptedAccessToken = entityPayload.EncryptedAccessToken;
                existing.EncryptedRefreshToken = entityPayload.EncryptedRefreshToken;
                existing.AccessTokenExpiresAtUtc = entityPayload.AccessTokenExpiresAtUtc;
                existing.StoreId = entityPayload.StoreId;
                existing.StoreName = entityPayload.StoreName;
                existing.IossNumber = entityPayload.IossNumber;
                existing.ConnectionStatus = entityPayload.ConnectionStatus;
                existing.LastError = entityPayload.LastError;
                existing.UpdatedAtUtc = now;
            }

            await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo bağlantısı SQLite yedeğine kaydediliyor.");
            if (_fallbackStore != null)
                await _fallbackStore.SaveUserNavlungoConnectionAsync(entityPayload, ct).ConfigureAwait(false);
            else
                throw;
        }
    }

    public async Task UpdateSelectedStoreAsync(string userId, string storeId, string storeName, CancellationToken ct = default)
    {
        var current = await GetByUserIdAsync(userId, ct).ConfigureAwait(false);
        if (current is null) return;

        current.StoreId = storeId?.Trim() ?? string.Empty;
        current.StoreName = storeName?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(current.StoreId) &&
            current.ConnectionStatus == NavlungoConnectionStatuses.NeedsStoreSetup)
        {
            current.ConnectionStatus = NavlungoConnectionStatuses.Connected;
        }
        current.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(current, ct).ConfigureAwait(false);
    }

    public async Task UpdateIossNumberAsync(string userId, string? iossNumber, CancellationToken ct = default)
    {
        var current = await GetByUserIdAsync(userId, ct).ConfigureAwait(false);
        if (current is null) return;

        current.IossNumber = iossNumber?.Trim().ToUpperInvariant() ?? string.Empty;
        current.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(current, ct).ConfigureAwait(false);
    }

    public async Task MarkReauthRequiredAsync(string userId, string errorMessage, CancellationToken ct = default)
    {
        var current = await GetByUserIdAsync(userId, ct).ConfigureAwait(false);
        if (current is null) return;

        current.AccessToken = string.Empty;
        current.ConnectionStatus = NavlungoConnectionStatuses.ReauthRequired;
        current.LastError = errorMessage;
        current.UpdatedAtUtc = DateTime.UtcNow;
        await SaveAsync(current, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        string uid = userId.Trim();

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var existing = await lease.Context.UserNavlungoConnections
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);
            if (existing != null)
            {
                lease.Context.UserNavlungoConnections.Remove(existing);
                await lease.Context.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo bağlantısı SQLite yedeğinden siliniyor.");
            if (_fallbackStore != null)
                await _fallbackStore.DeleteUserNavlungoConnectionAsync(uid, ct).ConfigureAwait(false);
        }
    }

    private NavlungoUserConnectionState MapToState(UserNavlungoConnection entity) => new()
    {
        UserId = entity.UserId,
        Environment = NavlungoEnvironmentHelper.Parse(entity.Environment),
        AccessToken = UnprotectSafe(entity.EncryptedAccessToken),
        RefreshToken = UnprotectSafe(entity.EncryptedRefreshToken),
        AccessTokenExpiresAtUtc = entity.AccessTokenExpiresAtUtc,
        StoreId = entity.StoreId ?? string.Empty,
        StoreName = entity.StoreName ?? string.Empty,
        IossNumber = entity.IossNumber ?? string.Empty,
        ConnectionStatus = entity.ConnectionStatus ?? NavlungoConnectionStatuses.Disconnected,
        LastError = entity.LastError,
        ConnectedAtUtc = entity.ConnectedAtUtc,
        UpdatedAtUtc = entity.UpdatedAtUtc
    };

    private string UnprotectSafe(string? cipher)
    {
        if (string.IsNullOrWhiteSpace(cipher)) return string.Empty;
        try
        {
            return _protector.Unprotect(cipher);
        }
        catch
        {
            return string.Empty;
        }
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
}
