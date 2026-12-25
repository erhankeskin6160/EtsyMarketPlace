using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace EtsyMarketPlace.Infrastructure.Database.Postgres;

/// <summary>
/// Erişilemeyen PostgreSQL bağlantı dizeleri için kısa süreli devre kesici (circuit breaker).
/// Her sorguda kapalı TCP soketine tekrar tekrar 2+ saniye zaman aşımı yaşanmasını engelleyerek
/// SQLite yedeğine milisaniye düzeyinde geçiş sağlar; soğuma süresi bitince PostgreSQL'i otomatik yeniden dener.
/// </summary>
public static class PostgresAvailabilityCircuitBreaker
{
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromSeconds(15);

    private static readonly ConcurrentDictionary<string, DateTimeOffset> OpenUntilByConnection =
        new(StringComparer.Ordinal);

    private static string NormalizeKey(string? connectionString)
        => string.IsNullOrWhiteSpace(connectionString) ? "<empty>" : connectionString.Trim();

    public static bool IsCircuitOpen(string? connectionString, DateTimeOffset? nowUtc = null)
    {
        var key = NormalizeKey(connectionString);
        if (!OpenUntilByConnection.TryGetValue(key, out var openUntil))
        {
            return false;
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        if (now < openUntil)
        {
            return true;
        }

        OpenUntilByConnection.TryRemove(key, out _);
        return false;
    }

    public static void Trip(string? connectionString, TimeSpan? cooldown = null, DateTimeOffset? nowUtc = null)
    {
        var key = NormalizeKey(connectionString);
        var duration = cooldown is { Ticks: > 0 } custom ? custom : DefaultCooldown;
        var until = (nowUtc ?? DateTimeOffset.UtcNow).Add(duration);
        OpenUntilByConnection[key] = until;
    }

    public static void Reset(string? connectionString = null)
    {
        if (connectionString is null)
        {
            OpenUntilByConnection.Clear();
            return;
        }

        OpenUntilByConnection.TryRemove(NormalizeKey(connectionString), out _);
    }
}

/// <summary>
/// Tüm EF Core PostgreSQL depoları için tek noktadan devre kesici bağlantısı sağlayan interceptor.
/// Kapalı/ulaşılamayan PostgreSQL bağlantı dizesinde yeni TCP soket beklemesi yapmadan hızlı NpgsqlException fırlatır
/// ve mevcut SQLite yedekleme (fallback) katmanlarının anında devreye girmesini sağlar.
/// </summary>
public sealed class PostgresCircuitBreakerConnectionInterceptor : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        if (PostgresAvailabilityCircuitBreaker.IsCircuitOpen(connection.ConnectionString))
        {
            throw new NpgsqlException("PostgreSQL circuit breaker is open (fast-fail to fallback).");
        }

        return base.ConnectionOpening(connection, eventData, result);
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (PostgresAvailabilityCircuitBreaker.IsCircuitOpen(connection.ConnectionString))
        {
            throw new NpgsqlException("PostgreSQL circuit breaker is open (fast-fail to fallback).");
        }

        return base.ConnectionOpeningAsync(connection, eventData, result, cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        PostgresAvailabilityCircuitBreaker.Reset(connection.ConnectionString);
        base.ConnectionOpened(connection, eventData);
    }

    public override Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        PostgresAvailabilityCircuitBreaker.Reset(connection.ConnectionString);
        return base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        PostgresAvailabilityCircuitBreaker.Trip(connection.ConnectionString);
        base.ConnectionFailed(connection, eventData);
    }

    public override Task ConnectionFailedAsync(
        DbConnection connection,
        ConnectionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        PostgresAvailabilityCircuitBreaker.Trip(connection.ConnectionString);
        return base.ConnectionFailedAsync(connection, eventData, cancellationToken);
    }
}
