namespace EtsyMarketPlace.Infrastructure.Shopier;

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shopier;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Shopier PAT token ve varsayılan aktarım ayarlarını mevcut `ShopCarrierSessions`
/// tablosu üzerinde (`carrier_id = "shopier"`) DataProtection şifreli olarak saklar.
/// </summary>
public sealed class ShopierSettingsStore : IShopierSettingsStore
{
    public const string CarrierKey = "shopier";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly IDataProtector _protector;
    private readonly ILogger<ShopierSettingsStore> _logger;

    private sealed record ShopierPrefsJson(
        decimal DefaultMarginPercent = 0m,
        decimal FixedShippingFeeTry = 0m,
        decimal? CustomExchangeRate = null,
        string DefaultShippingPayer = ShopierShippingPayers.SellerPays,
        bool DefaultCustomListing = false,
        bool DefaultRoundTo90 = true);

    public ShopierSettingsStore(
        EtsyMarketPlaceDbContext context,
        IDataProtectionProvider protectionProvider,
        ILogger<ShopierSettingsStore> logger,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _protector = protectionProvider.CreateProtector("EtsyMarketPlace.ShopSettings.v1");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ShopierSettingsDto> GetSettingsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        var raw = await GetRawSettingsAsync(shopId, cancellationToken);
        return ToDto(raw);
    }

    public async Task<ShopierRawSettings> GetRawSettingsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        var sid = (shopId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(sid))
        {
            return EmptyRaw(sid);
        }

        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var entity = await lease.Context.ShopCarrierSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ShopId == sid && c.CarrierId == CarrierKey, cancellationToken);

        if (entity is null)
        {
            return EmptyRaw(sid);
        }

        var prefs = DeserializePrefs(entity.ServiceLevel);
        var pat = UnprotectSafe(entity.EncryptedCredentials);

        return new ShopierRawSettings(
            ShopId: sid,
            PersonalAccessToken: pat,
            DefaultMarginPercent: prefs.DefaultMarginPercent,
            FixedShippingFeeTry: prefs.FixedShippingFeeTry,
            CustomExchangeRate: prefs.CustomExchangeRate,
            DefaultShippingPayer: string.IsNullOrWhiteSpace(prefs.DefaultShippingPayer)
                ? ShopierShippingPayers.SellerPays
                : prefs.DefaultShippingPayer,
            DefaultCustomListing: prefs.DefaultCustomListing,
            DefaultRoundTo90: prefs.DefaultRoundTo90,
            IsConnected: entity.IsConnected && !string.IsNullOrWhiteSpace(pat),
            UpdatedAt: entity.UpdatedAt.ToUtcOffset());
    }

    public async Task<ShopierSettingsDto> SaveSettingsAsync(SaveShopierSettingsCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var sid = command.ShopId.Trim();

        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var context = lease.Context;

        var shopExists = await context.ShopConnections.AnyAsync(s => s.ShopId == sid, cancellationToken);
        if (!shopExists)
        {
            context.ShopConnections.Add(new ShopConnection
            {
                ShopId = sid,
                ShopName = sid,
                IsActive = true
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        var existing = await context.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == sid && c.CarrierId == CarrierKey, cancellationToken);

        var prefs = new ShopierPrefsJson(
            command.DefaultMarginPercent,
            command.FixedShippingFeeTry,
            command.CustomExchangeRate,
            command.DefaultShippingPayer,
            command.DefaultCustomListing,
            command.DefaultRoundTo90);

        var prefsJson = JsonSerializer.Serialize(prefs);
        var hasNewToken = !string.IsNullOrWhiteSpace(command.PersonalAccessToken);

        if (existing is null)
        {
            existing = new ShopCarrierSession
            {
                ShopId = sid,
                CarrierId = CarrierKey,
                EncryptedCredentials = hasNewToken ? _protector.Protect(command.PersonalAccessToken!.Trim()) : string.Empty,
                AccountNo = "PAT",
                ServiceLevel = prefsJson,
                IsConnected = hasNewToken,
                UpdatedAt = DateTime.UtcNow
            };
            context.ShopCarrierSessions.Add(existing);
        }
        else
        {
            if (hasNewToken)
            {
                existing.EncryptedCredentials = _protector.Protect(command.PersonalAccessToken!.Trim());
            }
            existing.ServiceLevel = prefsJson;
            existing.IsConnected = !string.IsNullOrWhiteSpace(existing.EncryptedCredentials);
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken);

        var raw = new ShopierRawSettings(
            sid,
            UnprotectSafe(existing.EncryptedCredentials),
            prefs.DefaultMarginPercent,
            prefs.FixedShippingFeeTry,
            prefs.CustomExchangeRate,
            prefs.DefaultShippingPayer,
            prefs.DefaultCustomListing,
            prefs.DefaultRoundTo90,
            existing.IsConnected,
            existing.UpdatedAt.ToUtcOffset());

        return ToDto(raw);
    }

    public async Task MarkConnectionStatusAsync(string shopId, bool isConnected, CancellationToken cancellationToken = default)
    {
        var sid = (shopId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(sid)) return;

        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var existing = await lease.Context.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == sid && c.CarrierId == CarrierKey, cancellationToken);

        if (existing is null) return;

        existing.IsConnected = isConnected;
        existing.UpdatedAt = DateTime.UtcNow;
        await lease.Context.SaveChangesAsync(cancellationToken);
    }

    private string UnprotectSafe(string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted)) return string.Empty;
        try
        {
            return _protector.Unprotect(encrypted);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Shopier token şifre çözme başarısız oldu.");
            return string.Empty;
        }
    }

    private static ShopierPrefsJson DeserializePrefs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new ShopierPrefsJson();

        try
        {
            return JsonSerializer.Deserialize<ShopierPrefsJson>(json) ?? new ShopierPrefsJson();
        }
        catch
        {
            return new ShopierPrefsJson();
        }
    }

    private static ShopierRawSettings EmptyRaw(string shopId) => new(
        ShopId: shopId,
        PersonalAccessToken: string.Empty,
        DefaultMarginPercent: 0m,
        FixedShippingFeeTry: 0m,
        CustomExchangeRate: null,
        DefaultShippingPayer: ShopierShippingPayers.SellerPays,
        DefaultCustomListing: false,
        DefaultRoundTo90: true,
        IsConnected: false,
        UpdatedAt: null);

    private static ShopierSettingsDto ToDto(ShopierRawSettings raw) => new(
        ShopId: raw.ShopId,
        HasToken: !string.IsNullOrWhiteSpace(raw.PersonalAccessToken),
        TokenMasked: MaskSecret(raw.PersonalAccessToken),
        DefaultMarginPercent: raw.DefaultMarginPercent,
        FixedShippingFeeTry: raw.FixedShippingFeeTry,
        CustomExchangeRate: raw.CustomExchangeRate,
        DefaultShippingPayer: raw.DefaultShippingPayer,
        DefaultCustomListing: raw.DefaultCustomListing,
        DefaultRoundTo90: raw.DefaultRoundTo90,
        IsConnected: raw.IsConnected,
        UpdatedAt: raw.UpdatedAt);

    private static string MaskSecret(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return string.Empty;
        if (secret.Length <= 8) return new string('•', secret.Length);
        return $"{secret[..4]}••••••{secret[^4..]}";
    }
}
