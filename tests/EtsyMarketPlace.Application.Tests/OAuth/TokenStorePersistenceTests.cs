using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.OAuth;

public sealed class TokenStorePersistenceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _sqlitePath;

    public TokenStorePersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"etsy-token-store-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _sqlitePath = Path.Combine(_tempDir, "etsy-finance.db");
    }

    [Fact]
    public void MapConnectedShop_WithLocalDateTimeKind_DoesNotThrowAndComputesUtcExpiration()
    {
        // Npgsql.EnableLegacyTimestampBehavior = true ortamında timestamptz sütunu DateTimeKind.Local döner.
        var futureLocal = DateTime.SpecifyKind(DateTime.Now.AddHours(1), DateTimeKind.Local);
        var pastLocal = DateTime.SpecifyKind(DateTime.Now.AddMinutes(-10), DateTimeKind.Local);
        var nowUtc = DateTimeOffset.UtcNow;

        var activeShop = EfPostgreSqlTokenStore.MapConnectedShop(
            "69919314",
            "LumaStudioNestCo",
            isActive: true,
            futureLocal,
            nowUtc);

        Assert.Equal("69919314", activeShop.ShopId);
        Assert.Equal("LumaStudioNestCo", activeShop.ShopName);
        Assert.True(activeShop.IsActive);
        Assert.False(activeShop.IsExpired);
        Assert.NotNull(activeShop.TokenExpiresAt);
        Assert.Equal(TimeSpan.Zero, activeShop.TokenExpiresAt!.Value.Offset);

        var expiredShop = EfPostgreSqlTokenStore.MapConnectedShop(
            "69919314",
            "LumaStudioNestCo",
            isActive: true,
            pastLocal,
            nowUtc);

        Assert.True(expiredShop.IsExpired);
        Assert.NotNull(expiredShop.TokenExpiresAt);
        Assert.Equal(TimeSpan.Zero, expiredShop.TokenExpiresAt!.Value.Offset);
    }

    [Fact]
    public async Task SqliteTokenStore_SaveWithShopName_PreservesShopNameAndDeletesCleanly()
    {
        var store = new SqliteEtsyIntegrationStore(
            Options.Create(new EtsyIntegrationOptions { DatabasePath = _sqlitePath }),
            new EphemeralDataProtectionProvider());

        var token = new EtsyOAuthToken(
            "69919314.live_access",
            "69919314.live_refresh",
            DateTimeOffset.UtcNow.AddHours(1),
            "Bearer");

        await store.SaveAsync("69919314", token, "LumaStudioNestCo");

        var shops = await store.GetConnectedShopsAsync();
        var match = shops.Single(s => s.ShopId == "69919314");
        Assert.Equal("LumaStudioNestCo", match.ShopName);
        Assert.True(match.IsActive);
        Assert.False(match.IsExpired);

        await store.DeleteAsync("69919314");
        var afterDelete = await store.GetConnectedShopsAsync();
        Assert.DoesNotContain(afterDelete, s => s.ShopId == "69919314");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); }
            catch { }
        }
    }
}
