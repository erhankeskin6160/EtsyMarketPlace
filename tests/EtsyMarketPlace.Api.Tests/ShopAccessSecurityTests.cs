namespace EtsyMarketPlace.Api.Tests;

using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.Auth;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class ShopAccessSecurityTests : IClassFixture<ApiTestFactory>
{
    private readonly ApiTestFactory _factory;

    public ShopAccessSecurityTests(ApiTestFactory factory)
    {
        _factory = factory;
    }

    private static ShopAccessPolicy CreatePolicy(params string[] allowedShopIds)
    {
        var dict = new Dictionary<string, string?>();
        for (int i = 0; i < allowedShopIds.Length; i++)
        {
            dict[$"Security:AllowedShopIds:{i}"] = allowedShopIds[i];
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();
        return new ShopAccessPolicy(config);
    }

    private static ClaimsPrincipal CreateUser(string role, bool authenticated, params string[] shopIds)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "u-1"),
            new(ClaimTypes.Name, "seller1"),
            new(ClaimTypes.Role, role)
        };
        foreach (var sid in shopIds)
        {
            claims.Add(new Claim("shop_id", sid));
        }

        var identity = authenticated
            ? new ClaimsIdentity(claims, "Bearer")
            : new ClaimsIdentity(claims);
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public void Policy_StoreOwnerWithNoAssignedShops_IsDeniedFailClosed()
    {
        var policy = CreatePolicy(); // AllowedShopIds boş olsa bile fail-closed!
        var user = CreateUser(UserRoles.StoreOwner, authenticated: true);

        Assert.False(policy.IsAllowed("53236321", user));
        Assert.False(policy.IsAllowed("99999999", user));
    }

    [Fact]
    public void Policy_StoreOwnerWithAssignedShop_AllowedOnlyForOwnShop()
    {
        var policy = CreatePolicy();
        var user = CreateUser(UserRoles.StoreOwner, authenticated: true, "11111111");

        Assert.True(policy.IsAllowed("11111111", user));
        Assert.False(policy.IsAllowed("53236321", user));
    }

    [Fact]
    public void Policy_StoreOwnerWithOwnAssignedShops_IsNotBlockedByLegacyAllowedShopIds()
    {
        var policy = CreatePolicy("53236321");
        var user = CreateUser(UserRoles.StoreOwner, authenticated: true, "69919314");

        // Multi-Tenant SaaS: OAuth ile kendi hesabına bağlı mağaza statik tek-mağaza AllowedShopIds ile bloklanmaz
        Assert.True(policy.IsAllowed("69919314", user));
        // Başka mağazaya erişim yine fail-closed reddedilir
        Assert.False(policy.IsAllowed("53236321", user));
    }

    [Fact]
    public void Policy_UnauthenticatedUser_IsDeniedFailClosed()
    {
        var policy = CreatePolicy("53236321");
        var user = CreateUser(UserRoles.Admin, authenticated: false, "53236321");

        Assert.False(policy.IsAllowed("53236321", user));
    }

    [Fact]
    public void Policy_WithoutUserContext_EmptyAllowedList_IsDeniedFailClosed()
    {
        var policy = CreatePolicy();
        Assert.False(policy.IsAllowed("53236321"));
    }

    [Fact]
    public void Policy_WithoutUserContext_ConfiguredAllowlist_PermitsOnlyListedShop()
    {
        var policy = CreatePolicy("53236321");
        Assert.True(policy.IsAllowed("53236321"));
        Assert.False(policy.IsAllowed("99999999"));
    }

    [Theory]
    [InlineData(UserRoles.Admin)]
    [InlineData(UserRoles.SuperAdmin)]
    public void Policy_AdminAndSuperAdmin_AllowedForAnyShop(string role)
    {
        var policy = CreatePolicy("53236321");
        var admin = CreateUser(role, authenticated: true);

        Assert.True(policy.IsAllowed("53236321", admin));
        Assert.True(policy.IsAllowed("99887766", admin));
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerAccessingAnotherShopFinancials_Returns403Forbidden()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "idor-store-owner-1",
            securityStamp: "idor-stamp-1",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        var response = await client.GetAsync("/api/etsy/financial/performance?shopId=53236321&period=last_month");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("SHOP_ACCESS_DENIED", body);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerAccessingPaymentReserveOfAnotherShop_Returns403Forbidden()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "idor-store-owner-2",
            securityStamp: "idor-stamp-2",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        var response = await client.GetAsync("/api/etsy/financial/payment-reserve-snapshot?shopId=53236321");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerSyncExtensionWithOtherShopInBodyDto_Returns403Forbidden()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "idor-store-owner-3",
            securityStamp: "idor-stamp-3",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        using var payload = new StringContent(
            "{\"shopId\":\"53236321\",\"orders\":[]}",
            Encoding.UTF8,
            "application/json");

        var response = await client.PostAsync("/api/etsy/orders/sync-from-extension", payload);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerWithLongShopIdQueryForOtherShop_Returns403Forbidden()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "idor-store-owner-4",
            securityStamp: "idor-stamp-4",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        var response = await client.GetAsync("/api/etsy/shop/performance?shopId=53236321");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerWithEmptyAssignedShops_IsDeniedOnDefaultShopFallback()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "idor-no-shop-owner",
            securityStamp: "idor-stamp-empty",
            role: UserRoles.StoreOwner,
            assignedShopIds: []);

        // shopId belirtilmediğinde bile controller varsayılan "53236321"e düşeceği için 403 dönmelidir
        var response = await client.GetAsync("/api/etsy/financial/performance");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerWithNoShops_CanStillLoadOwnFeatureFlags()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "new-store-owner-flags",
            securityStamp: "flags-stamp-1",
            role: UserRoles.StoreOwner,
            assignedShopIds: []);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/features/me");
        req.Headers.Add("X-Etsy-Shop-Id", "53236321");

        var response = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ConnectedShops_StoreOwner_DoesNotSeeUnassignedDefaultShop()
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "connected-shops-owner",
            securityStamp: "connected-stamp-1",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        var response = await client.GetAsync("/api/etsy/shops/connected");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("53236321", json);
    }

    [Theory]
    [InlineData("/api/etsy/ab-tests?shopId=53236321")]
    [InlineData("/api/etsy/batch-queue?shopId=53236321")]
    [InlineData("/api/etsy/tracking?shopId=53236321")]
    public async Task Phase1Controllers_StoreOwnerAccessingOtherShop_Returns403Forbidden(string url)
    {
        var client = TestAuthHelper.CreateAuthenticatedClient(
            _factory,
            userId: "phase1-idor-owner",
            securityStamp: "phase1-idor-stamp",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["11111111"]);

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GlobalFilter_StoreOwnerAccessingOwnShop_WithLegacyAllowedShopIds_IsNotDenied()
    {
        using var restrictedFactory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Security:AllowedShopIds:0", "53236321"));

        var client = TestAuthHelper.CreateAuthenticatedClient(
            restrictedFactory,
            userId: "multi-tenant-owner-69919314",
            securityStamp: "mt-stamp-69919314",
            role: UserRoles.StoreOwner,
            assignedShopIds: ["69919314"]);

        var ownShopResponse = await client.GetAsync("/api/etsy/token/status?shopId=69919314");
        Assert.NotEqual(HttpStatusCode.Forbidden, ownShopResponse.StatusCode);

        var otherShopResponse = await client.GetAsync("/api/etsy/token/status?shopId=53236321");
        Assert.Equal(HttpStatusCode.Forbidden, otherShopResponse.StatusCode);
    }
}
