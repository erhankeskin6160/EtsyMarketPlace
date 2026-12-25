namespace EtsyMarketPlace.Application.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.OAuth;
using Xunit;

public sealed class GetConnectedShopsHandlerTests
{
    private sealed class StubTokenStore(IReadOnlyList<EtsyConnectedShopDto> shops) : IEtsyTokenStore
    {
        public Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<EtsyOAuthToken?>(null);
        public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default) => Task.FromResult(shops);
    }

    [Fact]
    public async Task NonAdminUser_SeesOnlyAssignedShops_NotOtherTenants()
    {
        var store = new StubTokenStore(new[]
        {
            new EtsyConnectedShopDto("53236321", "OwnerShop", true, DateTimeOffset.UtcNow.AddDays(30), false),
            new EtsyConnectedShopDto("11111111", "TenantShop", true, DateTimeOffset.UtcNow.AddDays(30), false)
        });
        var handler = new GetConnectedShopsHandler(store);

        var response = await handler.Handle(
            new GetConnectedShopsQuery(AllowedShopIds: ["11111111"], IsAdmin: false),
            CancellationToken.None);

        Assert.True(response.Success);
        var data = Assert.IsAssignableFrom<IEnumerable<EtsyConnectedShopDto>>(response.Data);
        var list = data.ToList();
        Assert.Single(list);
        Assert.Equal("11111111", list[0].ShopId);
    }

    [Fact]
    public async Task NonAdminUser_WithNoAssignedShops_GetsEmptyList_NeverDefaultShop()
    {
        var store = new StubTokenStore(Array.Empty<EtsyConnectedShopDto>());
        var handler = new GetConnectedShopsHandler(store);

        var response = await handler.Handle(
            new GetConnectedShopsQuery(AllowedShopIds: Array.Empty<string>(), IsAdmin: false),
            CancellationToken.None);

        Assert.True(response.Success);
        var data = Assert.IsAssignableFrom<IEnumerable<EtsyConnectedShopDto>>(response.Data);
        Assert.Empty(data);
    }

    [Fact]
    public async Task AdminUser_SeesAllConnectedShops()
    {
        var store = new StubTokenStore(new[]
        {
            new EtsyConnectedShopDto("53236321", "OwnerShop", true, DateTimeOffset.UtcNow.AddDays(30), false),
            new EtsyConnectedShopDto("11111111", "TenantShop", true, DateTimeOffset.UtcNow.AddDays(30), false)
        });
        var handler = new GetConnectedShopsHandler(store);

        var response = await handler.Handle(new GetConnectedShopsQuery(IsAdmin: true), CancellationToken.None);

        Assert.True(response.Success);
        var data = Assert.IsAssignableFrom<IEnumerable<EtsyConnectedShopDto>>(response.Data);
        Assert.Equal(2, data.Count());
    }
}
