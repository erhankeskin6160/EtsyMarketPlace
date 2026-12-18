namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Text.Json;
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
/// PostgreSQL 16 EF Core + IDataProtector tabanlı kullanıcı bazlı şifreli Navlungo Shipping API kimlik bilgileri deposu.
/// PostgreSQL erişilemezse yerel SQLite yedeğine düşer.
/// </summary>
public sealed class EfPostgreSqlNavlungoShippingCredentialRepository : INavlungoShippingCredentialRepository
{
    public const string DataProtectionPurpose = "EtsyMarketPlace.NavlungoShippingApi.v1";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly IDataProtector _protector;
    private readonly ILogger<EfPostgreSqlNavlungoShippingCredentialRepository> _logger;
    private readonly SqliteEtsyIntegrationStore? _fallbackStore;

    public EfPostgreSqlNavlungoShippingCredentialRepository(
        EtsyMarketPlaceDbContext context,
        IDataProtectionProvider protectionProvider,
        ILogger<EfPostgreSqlNavlungoShippingCredentialRepository> logger,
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

    public async Task<NavlungoShippingCredentialsState?> GetByUserIdAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        string uid = userId.Trim();

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var entity = await lease.Context.UserNavlungoShippingCredentials
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);

            return entity is null ? null : MapToState(entity);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo Shipping API ayarları SQLite yedeğinden okunuyor.");
            var fallback = _fallbackStore != null
                ? await _fallbackStore.GetUserNavlungoShippingCredentialAsync(uid, ct).ConfigureAwait(false)
                : null;
            return fallback is null ? null : MapToState(fallback);
        }
    }

    public async Task SaveAsync(NavlungoShippingCredentialsState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(state.UserId))
            throw new ArgumentException("UserId boş olamaz.", nameof(state));

        string uid = state.UserId.Trim();
        string protectedSecret = string.IsNullOrWhiteSpace(state.ClientSecret)
            ? string.Empty
            : _protector.Protect(state.ClientSecret.Trim());
        string senderJson = state.SenderAddress is null
            ? "{}"
            : JsonSerializer.Serialize(state.SenderAddress);
        string protectedSender = _protector.Protect(senderJson);
        DateTime now = DateTime.UtcNow;

        var entity = new UserNavlungoShippingCredential
        {
            UserId = uid,
            Environment = NavlungoEnvironmentHelper.ToStorageString(state.Environment),
            ClientId = state.ClientId?.Trim() ?? string.Empty,
            EncryptedClientSecret = protectedSecret,
            EncryptedSenderAddressJson = protectedSender,
            IsVerified = state.IsVerified,
            LastTestedAtUtc = state.LastTestedAtUtc,
            LastError = state.LastError,
            UpdatedAtUtc = now
        };

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var ctx = lease.Context;
            var existing = await ctx.UserNavlungoShippingCredentials
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);

            if (existing is null)
            {
                ctx.UserNavlungoShippingCredentials.Add(entity);
            }
            else
            {
                existing.Environment = entity.Environment;
                existing.ClientId = entity.ClientId;
                existing.EncryptedClientSecret = entity.EncryptedClientSecret;
                existing.EncryptedSenderAddressJson = entity.EncryptedSenderAddressJson;
                existing.IsVerified = entity.IsVerified;
                existing.LastTestedAtUtc = entity.LastTestedAtUtc;
                existing.LastError = entity.LastError;
                existing.UpdatedAtUtc = now;
            }

            await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo Shipping API ayarları SQLite yedeğine kaydediliyor.");
            if (_fallbackStore != null)
                await _fallbackStore.SaveUserNavlungoShippingCredentialAsync(entity, ct).ConfigureAwait(false);
            else
                throw;
        }
    }

    public async Task DeleteAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        string uid = userId.Trim();

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var existing = await lease.Context.UserNavlungoShippingCredentials
                .FirstOrDefaultAsync(x => x.UserId == uid, ct)
                .ConfigureAwait(false);
            if (existing != null)
            {
                lease.Context.UserNavlungoShippingCredentials.Remove(existing);
                await lease.Context.SaveChangesAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            if (_fallbackStore != null)
                await _fallbackStore.DeleteUserNavlungoShippingCredentialAsync(uid, ct).ConfigureAwait(false);
        }
    }

    private NavlungoShippingCredentialsState MapToState(UserNavlungoShippingCredential entity)
    {
        NavlungoShippingSenderAddress? sender = null;
        string rawSenderJson = UnprotectSafe(entity.EncryptedSenderAddressJson);
        if (!string.IsNullOrWhiteSpace(rawSenderJson) && rawSenderJson != "{}")
        {
            try
            {
                sender = JsonSerializer.Deserialize<NavlungoShippingSenderAddress>(rawSenderJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch { }
        }

        return new NavlungoShippingCredentialsState
        {
            UserId = entity.UserId,
            Environment = NavlungoEnvironmentHelper.Parse(entity.Environment),
            ClientId = entity.ClientId ?? string.Empty,
            ClientSecret = UnprotectSafe(entity.EncryptedClientSecret),
            SenderAddress = sender,
            IsVerified = entity.IsVerified,
            LastTestedAtUtc = entity.LastTestedAtUtc,
            LastError = entity.LastError,
            UpdatedAtUtc = entity.UpdatedAtUtc
        };
    }

    private string UnprotectSafe(string? cipher)
    {
        if (string.IsNullOrWhiteSpace(cipher)) return string.Empty;
        try { return _protector.Unprotect(cipher); }
        catch { return string.Empty; }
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
