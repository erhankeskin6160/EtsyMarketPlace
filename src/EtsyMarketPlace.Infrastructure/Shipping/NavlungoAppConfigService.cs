namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Domain.Shipping;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Resmî Navlungo Store API uygulama anahtarlarını (ClientId, şifreli ClientSecret, QA/Production ortamı, CallbackUrl)
/// önce Admin veritabanı kaydından, yoksa appsettings / Ortam Değişkenlerinden çözümleyen servis.
/// </summary>
public sealed class NavlungoAppConfigService : INavlungoAppConfigService
{
    public const string DataProtectionPurpose = "EtsyMarketPlace.NavlungoAppConfig.v1";
    private const string SingletonId = "default";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly IOptionsMonitor<NavlungoStoreApiOptions> _optionsMonitor;
    private readonly IDataProtector _protector;
    private readonly ILogger<NavlungoAppConfigService> _logger;
    private readonly SqliteEtsyIntegrationStore? _fallbackStore;

    public NavlungoAppConfigService(
        EtsyMarketPlaceDbContext context,
        IOptionsMonitor<NavlungoStoreApiOptions> optionsMonitor,
        IDataProtectionProvider protectionProvider,
        ILogger<NavlungoAppConfigService> logger,
        SqliteEtsyIntegrationStore? fallbackStore = null,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _optionsMonitor = optionsMonitor ?? throw new ArgumentNullException(nameof(optionsMonitor));
        _protector = protectionProvider.CreateProtector(DataProtectionPurpose);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _fallbackStore = fallbackStore;
    }

    public async Task<NavlungoResolvedAppConfig> GetEffectiveConfigAsync(
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        var fileOpts = _optionsMonitor.CurrentValue ?? new NavlungoStoreApiOptions();
        var dbEntity = await TryLoadEntityAsync(ct).ConfigureAwait(false);

        string source = "Config";
        NavlungoEnvironment env = NavlungoEnvironmentHelper.Parse(fileOpts.Environment);
        string clientId = fileOpts.ClientId?.Trim() ?? string.Empty;
        string clientSecret = fileOpts.ClientSecret?.Trim() ?? string.Empty;
        string callbackUrl = fileOpts.CallbackUrl?.Trim() ?? string.Empty;
        string frontendReturnUrl = string.IsNullOrWhiteSpace(fileOpts.FrontendReturnUrl) ? "/orders" : fileOpts.FrontendReturnUrl.Trim();
        string scope = string.IsNullOrWhiteSpace(fileOpts.Scope) ? "openid offline_access" : fileOpts.Scope.Trim();

        if (dbEntity != null && !string.IsNullOrWhiteSpace(dbEntity.ClientId))
        {
            source = "AdminPanel";
            env = NavlungoEnvironmentHelper.Parse(dbEntity.Environment);
            clientId = dbEntity.ClientId.Trim();
            string dbSecret = UnprotectSafe(dbEntity.EncryptedClientSecret);
            if (!string.IsNullOrWhiteSpace(dbSecret))
                clientSecret = dbSecret;
            if (!string.IsNullOrWhiteSpace(dbEntity.CallbackUrl))
                callbackUrl = dbEntity.CallbackUrl.Trim();
            if (!string.IsNullOrWhiteSpace(dbEntity.FrontendReturnUrl))
                frontendReturnUrl = dbEntity.FrontendReturnUrl.Trim();
        }

        if (string.IsNullOrWhiteSpace(callbackUrl) && !string.IsNullOrWhiteSpace(requestOrigin))
        {
            callbackUrl = $"{requestOrigin.TrimEnd('/')}/api/navlungo/oauth/callback";
        }

        return new NavlungoResolvedAppConfig(
            env,
            clientId,
            clientSecret,
            callbackUrl,
            frontendReturnUrl,
            scope,
            source);
    }

    public async Task<NavlungoAdminAppConfigDto> GetAdminConfigViewAsync(
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        var effective = await GetEffectiveConfigAsync(requestOrigin, ct).ConfigureAwait(false);
        var dbEntity = await TryLoadEntityAsync(ct).ConfigureAwait(false);

        return new NavlungoAdminAppConfigDto(
            Environment: effective.EnvironmentName,
            ClientId: effective.ClientId,
            HasClientSecret: !string.IsNullOrWhiteSpace(effective.ClientSecret),
            ClientSecretMask: MaskSecret(effective.ClientSecret),
            CallbackUrl: effective.CallbackUrl,
            FrontendReturnUrl: effective.FrontendReturnUrl,
            IsConfigured: effective.IsConfigured,
            Source: effective.Source,
            AuthorizeBaseUrl: effective.AuthorizeBaseUrl,
            ApiBaseUrl: effective.ApiBaseUrl,
            UpdatedAtUtc: dbEntity?.UpdatedAtUtc);
    }

    public async Task<NavlungoAdminAppConfigDto> SaveAdminConfigAsync(
        SaveNavlungoAdminAppConfigDto request,
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ClientId))
            throw new InvalidOperationException("Navlungo Client ID boş olamaz.");

        var env = NavlungoEnvironmentHelper.Parse(request.Environment);
        var existing = await TryLoadEntityAsync(ct).ConfigureAwait(false);

        string encryptedSecret = existing?.EncryptedClientSecret ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(request.ClientSecret) && !request.ClientSecret.Contains("..."))
        {
            encryptedSecret = _protector.Protect(request.ClientSecret.Trim());
        }
        else if (string.IsNullOrWhiteSpace(encryptedSecret))
        {
            // Eğer config dosyasında zaten bir secret varsa onu koru
            var fileSecret = _optionsMonitor.CurrentValue?.ClientSecret?.Trim();
            if (!string.IsNullOrWhiteSpace(fileSecret))
                encryptedSecret = _protector.Protect(fileSecret);
        }

        DateTime now = DateTime.UtcNow;
        var entity = new NavlungoAppConfigEntity
        {
            Id = SingletonId,
            Environment = NavlungoEnvironmentHelper.ToStorageString(env),
            ClientId = request.ClientId.Trim(),
            EncryptedClientSecret = encryptedSecret,
            CallbackUrl = request.CallbackUrl?.Trim() ?? string.Empty,
            FrontendReturnUrl = string.IsNullOrWhiteSpace(request.FrontendReturnUrl) ? "/orders" : request.FrontendReturnUrl.Trim(),
            UpdatedAtUtc = now
        };

        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            var ctx = lease.Context;
            var tracked = await ctx.NavlungoAppConfigs
                .FirstOrDefaultAsync(x => x.Id == SingletonId, ct)
                .ConfigureAwait(false);

            if (tracked is null)
            {
                ctx.NavlungoAppConfigs.Add(entity);
            }
            else
            {
                tracked.Environment = entity.Environment;
                tracked.ClientId = entity.ClientId;
                tracked.EncryptedClientSecret = entity.EncryptedClientSecret;
                tracked.CallbackUrl = entity.CallbackUrl;
                tracked.FrontendReturnUrl = entity.FrontendReturnUrl;
                tracked.UpdatedAtUtc = now;
            }

            await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            _logger.LogWarning(ex, "PostgreSQL çevrimdışı, Navlungo uygulama yapılandırması SQLite yedeğine kaydediliyor.");
            if (_fallbackStore != null)
                await _fallbackStore.SaveNavlungoAppConfigAsync(entity, ct).ConfigureAwait(false);
            else
                throw;
        }

        return await GetAdminConfigViewAsync(requestOrigin, ct).ConfigureAwait(false);
    }

    private async Task<NavlungoAppConfigEntity?> TryLoadEntityAsync(CancellationToken ct)
    {
        try
        {
            await using var lease = await _dbLease.AcquireAsync(ct).ConfigureAwait(false);
            return await lease.Context.NavlungoAppConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == SingletonId, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDatabaseUnavailableException(ex))
        {
            return _fallbackStore != null
                ? await _fallbackStore.GetNavlungoAppConfigAsync(ct).ConfigureAwait(false)
                : null;
        }
        catch
        {
            return _fallbackStore != null
                ? await _fallbackStore.GetNavlungoAppConfigAsync(ct).ConfigureAwait(false)
                : null;
        }
    }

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

    private static string MaskSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return string.Empty;
        string s = secret.Trim();
        return s.Length <= 8 ? "****" : $"{s[..4]}...{s[^4..]}";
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
