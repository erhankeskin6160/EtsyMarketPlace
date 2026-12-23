namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public sealed class EfPostgreSqlSystemGovernanceStore : ISystemGovernanceStore
{
    private const string GlobalShopId = "__global__";
    private const string CarrierKey = "system_governance";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly ILogger<EfPostgreSqlSystemGovernanceStore> _logger;

    private sealed record StoredGovernanceJson(
        bool MaintenanceModeEnabled = false,
        string MaintenanceMessage = "Sistem planlı bakım çalışması nedeniyle kısa süreliğine güncellenmektedir.",
        bool AnnouncementEnabled = false,
        string AnnouncementMessage = "",
        string AnnouncementSeverity = "info",
        DateTimeOffset? AnnouncementStartsAt = null,
        DateTimeOffset? AnnouncementEndsAt = null,
        string UpdatedBy = "system");

    public EfPostgreSqlSystemGovernanceStore(
        EtsyMarketPlaceDbContext context,
        ILogger<EfPostgreSqlSystemGovernanceStore> logger,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<SystemGovernanceDto> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var entity = await lease.Context.ShopCarrierSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

            if (entity is null || string.IsNullOrWhiteSpace(entity.ServiceLevel))
                return DefaultDto();

            var parsed = JsonSerializer.Deserialize<StoredGovernanceJson>(entity.ServiceLevel) ?? new StoredGovernanceJson();
            return new SystemGovernanceDto(
                parsed.MaintenanceModeEnabled,
                parsed.MaintenanceMessage,
                parsed.AnnouncementEnabled,
                parsed.AnnouncementMessage,
                AuditDiffFormatter.NormalizeSeverity(parsed.AnnouncementSeverity),
                parsed.AnnouncementStartsAt,
                parsed.AnnouncementEndsAt,
                parsed.UpdatedBy,
                entity.UpdatedAt.ToUtcOffset());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SystemGovernance okunamadı, varsayılan dönülüyor.");
            return DefaultDto();
        }
    }

    public async Task<SystemGovernanceDto> SaveAsync(
        SaveSystemGovernanceDto payload,
        string updatedBy,
        CancellationToken cancellationToken = default)
    {
        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var ctx = lease.Context;

        await EnsureGlobalShopAsync(ctx, cancellationToken);

        var existing = await ctx.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

        var stored = new StoredGovernanceJson(
            payload.MaintenanceModeEnabled,
            string.IsNullOrWhiteSpace(payload.MaintenanceMessage)
                ? "Sistem planlı bakım çalışması nedeniyle kısa süreliğine güncellenmektedir."
                : payload.MaintenanceMessage.Trim(),
            payload.AnnouncementEnabled,
            (payload.AnnouncementMessage ?? string.Empty).Trim(),
            AuditDiffFormatter.NormalizeSeverity(payload.AnnouncementSeverity),
            payload.AnnouncementStartsAt,
            payload.AnnouncementEndsAt,
            updatedBy);

        var json = JsonSerializer.Serialize(stored);
        if (existing is null)
        {
            existing = new ShopCarrierSession
            {
                ShopId = GlobalShopId,
                CarrierId = CarrierKey,
                EncryptedCredentials = string.Empty,
                AccountNo = "GLOBAL",
                ServiceLevel = json,
                IsConnected = true,
                UpdatedAt = DateTime.UtcNow
            };
            ctx.ShopCarrierSessions.Add(existing);
        }
        else
        {
            existing.ServiceLevel = json;
            existing.IsConnected = true;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await ctx.SaveChangesAsync(cancellationToken);
        return new SystemGovernanceDto(
            stored.MaintenanceModeEnabled,
            stored.MaintenanceMessage,
            stored.AnnouncementEnabled,
            stored.AnnouncementMessage,
            stored.AnnouncementSeverity,
            stored.AnnouncementStartsAt,
            stored.AnnouncementEndsAt,
            stored.UpdatedBy,
            existing.UpdatedAt.ToUtcOffset());
    }

    private static async Task EnsureGlobalShopAsync(EtsyMarketPlaceDbContext ctx, CancellationToken ct)
    {
        if (!await ctx.ShopConnections.AnyAsync(s => s.ShopId == GlobalShopId, ct))
        {
            ctx.ShopConnections.Add(new ShopConnection { ShopId = GlobalShopId, ShopName = "Platform Global", IsActive = true });
            await ctx.SaveChangesAsync(ct);
        }
    }

    private static SystemGovernanceDto DefaultDto() => new(
        false,
        "Sistem planlı bakım çalışması nedeniyle kısa süreliğine güncellenmektedir.",
        false,
        string.Empty,
        "info",
        null,
        null,
        "system",
        DateTimeOffset.UtcNow);
}

public sealed class EfPostgreSqlSupportTicketStore : ISupportTicketStore
{
    private const string GlobalShopId = "__global__";
    private const string CarrierKey = "support_tickets";
    private const int MaxStoredTickets = 200;

    private readonly DbContextLeaseProvider _dbLease;
    private readonly ILogger<EfPostgreSqlSupportTicketStore> _logger;

    public EfPostgreSqlSupportTicketStore(
        EtsyMarketPlaceDbContext context,
        ILogger<EfPostgreSqlSupportTicketStore> logger,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var entity = await lease.Context.ShopCarrierSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

            return DeserializeTickets(entity?.ServiceLevel);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Destek talepleri okunamadı.");
            return [];
        }
    }

    public async Task<SupportTicketDto> CreateAsync(SupportTicketDto ticket, CancellationToken cancellationToken = default)
    {
        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var ctx = lease.Context;

        if (!await ctx.ShopConnections.AnyAsync(s => s.ShopId == GlobalShopId, cancellationToken))
        {
            ctx.ShopConnections.Add(new ShopConnection { ShopId = GlobalShopId, ShopName = "Platform Global", IsActive = true });
            await ctx.SaveChangesAsync(cancellationToken);
        }

        var existing = await ctx.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

        var list = DeserializeTickets(existing?.ServiceLevel);
        list.Insert(0, ticket);
        if (list.Count > MaxStoredTickets)
            list = list.Take(MaxStoredTickets).ToList();

        var json = JsonSerializer.Serialize(list);
        if (existing is null)
        {
            ctx.ShopCarrierSessions.Add(new ShopCarrierSession
            {
                ShopId = GlobalShopId,
                CarrierId = CarrierKey,
                EncryptedCredentials = string.Empty,
                AccountNo = "TICKETS",
                ServiceLevel = json,
                IsConnected = true,
                UpdatedAt = DateTime.UtcNow
            });
        }
        else
        {
            existing.ServiceLevel = json;
            existing.UpdatedAt = DateTime.UtcNow;
        }

        await ctx.SaveChangesAsync(cancellationToken);
        return ticket;
    }

    public async Task<SupportTicketDto?> UpdateStatusAsync(
        string ticketId,
        string status,
        string? adminNote,
        CancellationToken cancellationToken = default)
    {
        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var ctx = lease.Context;

        var existing = await ctx.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);
        if (existing is null) return null;

        var list = DeserializeTickets(existing.ServiceLevel);
        var idx = list.FindIndex(t => string.Equals(t.Id, ticketId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return null;

        var updated = list[idx] with
        {
            Status = status,
            AdminNote = adminNote ?? list[idx].AdminNote,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        list[idx] = updated;

        existing.ServiceLevel = JsonSerializer.Serialize(list);
        existing.UpdatedAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync(cancellationToken);
        return updated;
    }

    private static List<SupportTicketDto> DeserializeTickets(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<SupportTicketDto>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }
}

public sealed class InMemorySessionRevocationService : ISessionRevocationService
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _revokedAfter = new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset RevokeUserSessions(string userId)
    {
        var now = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            _revokedAfter[userId.Trim()] = now;
        }
        return now;
    }

    public bool IsTokenRevoked(string userId, DateTimeOffset tokenIssuedAt)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;
        return _revokedAfter.TryGetValue(userId.Trim(), out var revokedAt) && tokenIssuedAt < revokedAt;
    }
}
