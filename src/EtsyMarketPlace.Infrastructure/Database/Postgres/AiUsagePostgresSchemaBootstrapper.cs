namespace EtsyMarketPlace.Infrastructure.Database.Postgres;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// ai_usage_history tablosuna F3 AI Gateway telemetri kolonlarını
/// (prompt_template_version, latency_ms, repair_iterations) idempotent biçimde ekleyen başlatıcı.
/// </summary>
public static class AiUsagePostgresSchemaBootstrapper
{
    private static readonly SemaphoreSlim BootstrapLock = new(1, 1);

    public const string EnsureColumnsSql = """
        ALTER TABLE ai_usage_history ADD COLUMN IF NOT EXISTS prompt_template_version character varying(64) NOT NULL DEFAULT '';
        ALTER TABLE ai_usage_history ADD COLUMN IF NOT EXISTS latency_ms bigint NOT NULL DEFAULT 0;
        ALTER TABLE ai_usage_history ADD COLUMN IF NOT EXISTS repair_iterations integer NOT NULL DEFAULT 0;
        """;

    public static async Task<bool> EnsureColumnsExistAsync(
        EtsyMarketPlaceDbContext context,
        CancellationToken cancellationToken = default)
    {
        return await EnsureColumnsExistAsync(context, logger: null, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<bool> EnsureColumnsExistAsync(
        EtsyMarketPlaceDbContext context,
        ILogger? logger,
        CancellationToken cancellationToken = default)
    {
        if (context?.Database is null || !context.Database.IsNpgsql())
        {
            return false;
        }

        await BootstrapLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await context.Database.ExecuteSqlRawAsync(EnsureColumnsSql, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation("PostgreSQL ai_usage_history telemetri kolonları doğrulandı.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "PostgreSQL ai_usage_history telemetri kolonları otomatik eklenemedi: {Message}", ex.Message);
            return false;
        }
        finally
        {
            BootstrapLock.Release();
        }
    }
}
