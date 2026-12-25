using System;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Xunit;

namespace EtsyMarketPlace.Api.Tests;

public sealed class PostgresAvailabilityCircuitBreakerTests
{
    [Fact]
    public void CircuitBreaker_TripsPerConnectionString_AutoClosesAfterCooldown_AndResetsCleanly()
    {
        var csA = $"Host=127.0.0.1;Port=59991;Database=cb_a_{Guid.NewGuid():N}";
        var csB = $"Host=127.0.0.1;Port=59992;Database=cb_b_{Guid.NewGuid():N}";
        var t0 = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

        try
        {
            Assert.False(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csA, t0));
            Assert.False(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csB, t0));

            PostgresAvailabilityCircuitBreaker.Trip(csA, TimeSpan.FromSeconds(10), t0);

            // Yalnızca arızalanan bağlantı dizesinin devresi açılmalı
            Assert.True(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csA, t0.AddSeconds(5)));
            Assert.False(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csB, t0.AddSeconds(5)));

            // Soğuma süresi dolduğunda otomatik kapanmalı (self-healing)
            Assert.False(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csA, t0.AddSeconds(11)));

            // Manuel sıfırlama devreyi anında kapatmalı
            PostgresAvailabilityCircuitBreaker.Trip(csB, TimeSpan.FromSeconds(30), t0);
            Assert.True(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csB, t0.AddSeconds(1)));
            PostgresAvailabilityCircuitBreaker.Reset(csB);
            Assert.False(PostgresAvailabilityCircuitBreaker.IsCircuitOpen(csB, t0.AddSeconds(1)));
        }
        finally
        {
            PostgresAvailabilityCircuitBreaker.Reset(csA);
            PostgresAvailabilityCircuitBreaker.Reset(csB);
        }
    }
}
