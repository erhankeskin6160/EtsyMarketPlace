namespace EtsyMarketPlace.Infrastructure.Persistence.Repositories;

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

public sealed class EfPostgreSqlAiGovernancePolicyStore : IAiGovernancePolicyStore
{
    private const string GlobalShopId = "__global__";
    private const string CarrierKey = "ai_governance";

    private readonly DbContextLeaseProvider _dbLease;
    private readonly ILogger<EfPostgreSqlAiGovernancePolicyStore> _logger;

    private sealed record StoredPolicyJson(
        string PrimaryProvider = "Gemini",
        string FallbackProvider = "DeepSeek",
        bool AutoFallbackOn429 = true,
        decimal MonthlyBudgetLimitUsd = 50m,
        int WarningThresholdPercent = 80,
        string UpdatedBy = "system");

    public EfPostgreSqlAiGovernancePolicyStore(
        EtsyMarketPlaceDbContext context,
        ILogger<EfPostgreSqlAiGovernancePolicyStore> logger,
        IDbContextFactory<EtsyMarketPlaceDbContext>? contextFactory = null)
    {
        if (context is null && contextFactory is null)
            throw new ArgumentNullException(nameof(context));

        _dbLease = new DbContextLeaseProvider(context, contextFactory);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<AiGovernancePolicyDto> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var lease = await _dbLease.AcquireAsync(cancellationToken);
            var entity = await lease.Context.ShopCarrierSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

            if (entity is null || string.IsNullOrWhiteSpace(entity.ServiceLevel))
                return DefaultPolicy();

            var parsed = JsonSerializer.Deserialize<StoredPolicyJson>(entity.ServiceLevel) ?? new StoredPolicyJson();
            return new AiGovernancePolicyDto(
                parsed.PrimaryProvider,
                parsed.FallbackProvider,
                parsed.AutoFallbackOn429,
                parsed.MonthlyBudgetLimitUsd,
                parsed.WarningThresholdPercent,
                parsed.UpdatedBy,
                entity.UpdatedAt.ToUtcOffset());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI governance politikası okunamadı, varsayılan dönülüyor.");
            return DefaultPolicy();
        }
    }

    public async Task<AiGovernancePolicyDto> SaveAsync(
        SaveAiGovernancePolicyDto payload,
        string updatedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        await using var lease = await _dbLease.AcquireAsync(cancellationToken);
        var ctx = lease.Context;

        var globalShopExists = await ctx.ShopConnections.AnyAsync(s => s.ShopId == GlobalShopId, cancellationToken);
        if (!globalShopExists)
        {
            ctx.ShopConnections.Add(new ShopConnection
            {
                ShopId = GlobalShopId,
                ShopName = "Platform Global",
                IsActive = true
            });
            await ctx.SaveChangesAsync(cancellationToken);
        }

        var existing = await ctx.ShopCarrierSessions
            .FirstOrDefaultAsync(c => c.ShopId == GlobalShopId && c.CarrierId == CarrierKey, cancellationToken);

        var stored = new StoredPolicyJson(
            payload.PrimaryProvider.Trim(),
            payload.FallbackProvider.Trim(),
            payload.AutoFallbackOn429,
            Math.Max(0m, payload.MonthlyBudgetLimitUsd),
            Math.Clamp(payload.WarningThresholdPercent, 10, 100),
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
        return new AiGovernancePolicyDto(
            stored.PrimaryProvider,
            stored.FallbackProvider,
            stored.AutoFallbackOn429,
            stored.MonthlyBudgetLimitUsd,
            stored.WarningThresholdPercent,
            stored.UpdatedBy,
            existing.UpdatedAt.ToUtcOffset());
    }

    private static AiGovernancePolicyDto DefaultPolicy() => new(
        PrimaryProvider: "Gemini",
        FallbackProvider: "DeepSeek",
        AutoFallbackOn429: true,
        MonthlyBudgetLimitUsd: 50m,
        WarningThresholdPercent: 80,
        UpdatedBy: "system",
        UpdatedAt: DateTimeOffset.UtcNow);
}
