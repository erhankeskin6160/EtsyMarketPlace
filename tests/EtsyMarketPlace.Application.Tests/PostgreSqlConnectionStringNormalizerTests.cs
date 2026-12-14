using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Npgsql;
using Xunit;

namespace EtsyMarketPlace.Application.Tests;

public class PostgreSqlConnectionStringNormalizerTests
{
    [Fact]
    public void Normalize_ShouldReplaceLocalhostWithIPv4Loopback()
    {
        var raw = "Host=localhost;Port=5432;Database=etsy_marketplace_db;Username=admin;Password=secret";

        var normalized = PostgreSqlConnectionStringNormalizer.Normalize(raw);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        Assert.Equal("127.0.0.1", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("etsy_marketplace_db", builder.Database);
        Assert.Equal("admin", builder.Username);
        Assert.Equal(PostgreSqlConnectionStringNormalizer.DefaultTimeoutSeconds, builder.Timeout);
    }

    [Fact]
    public void Normalize_ShouldPreserveCustomRemoteHostAndExplicitTimeout()
    {
        var raw = "Host=10.20.30.40;Port=5433;Database=prod_db;Username=app;Password=pw;Timeout=15";

        var normalized = PostgreSqlConnectionStringNormalizer.Normalize(raw);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        Assert.Equal("10.20.30.40", builder.Host);
        Assert.Equal(5433, builder.Port);
        Assert.Equal(15, builder.Timeout);
    }

    [Fact]
    public void Normalize_ShouldUseDefaultFallbackWhenInputIsNullOrWhitespace()
    {
        var normalized = PostgreSqlConnectionStringNormalizer.Normalize("   ");
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        Assert.Equal("127.0.0.1", builder.Host);
        Assert.Equal("etsy_marketplace_db", builder.Database);
        Assert.Equal("admin", builder.Username);
        Assert.Equal(PostgreSqlConnectionStringNormalizer.DefaultTimeoutSeconds, builder.Timeout);
        Assert.Null(builder.Password);
    }

    [Fact]
    public void SanitizeForLogging_ShouldMaskPassword()
    {
        var raw = "Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin;Password=super-secret-password";

        var sanitized = PostgreSqlConnectionStringNormalizer.SanitizeForLogging(raw);

        Assert.DoesNotContain("super-secret-password", sanitized);
        Assert.Contains("***", sanitized);
        Assert.Contains("127.0.0.1", sanitized);
    }

    [Fact]
    public void HasPassword_ShouldReturnFalseWhenPasswordMissingOrEmpty()
    {
        Assert.False(PostgreSqlConnectionStringNormalizer.HasPassword(null));
        Assert.False(PostgreSqlConnectionStringNormalizer.HasPassword("   "));
        Assert.False(PostgreSqlConnectionStringNormalizer.HasPassword("Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin"));
        Assert.False(PostgreSqlConnectionStringNormalizer.HasPassword("Host=127.0.0.1;Username=admin;Password="));
    }

    [Fact]
    public void HasPassword_ShouldReturnTrueWhenPasswordPresent()
    {
        Assert.True(PostgreSqlConnectionStringNormalizer.HasPassword("Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin;Password=my-secret"));
    }

    [Fact]
    public void ApplyPasswordIfMissing_ShouldInjectPasswordWhenMissing()
    {
        var raw = "Host=localhost;Port=5432;Database=etsy_marketplace_db;Username=admin";

        var result = PostgreSqlConnectionStringNormalizer.ApplyPasswordIfMissing(raw, "s3cr3t;pass");
        var builder = new NpgsqlConnectionStringBuilder(result);

        Assert.Equal("127.0.0.1", builder.Host);
        Assert.Equal("s3cr3t;pass", builder.Password);
    }

    [Fact]
    public void ApplyPasswordIfMissing_ShouldNotOverwriteExistingPassword()
    {
        var raw = "Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin;Password=existing-pw";

        var result = PostgreSqlConnectionStringNormalizer.ApplyPasswordIfMissing(raw, "new-pw");
        var builder = new NpgsqlConnectionStringBuilder(result);

        Assert.Equal("existing-pw", builder.Password);
    }

    [Fact]
    public void ApplyPasswordIfMissing_ShouldLeavePasswordNullWhenFallbackPasswordIsEmpty()
    {
        var raw = "Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin";

        var result = PostgreSqlConnectionStringNormalizer.ApplyPasswordIfMissing(raw, "   ");
        var builder = new NpgsqlConnectionStringBuilder(result);

        Assert.Null(builder.Password);
    }
}
