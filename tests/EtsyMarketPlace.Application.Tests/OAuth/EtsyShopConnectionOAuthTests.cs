using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.OAuth;
using EtsyMarketPlace.Application.Features.OAuth.Validation;
using EtsyMarketPlace.Application.Subscriptions;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using Xunit;

namespace EtsyMarketPlace.Application.Tests.OAuth;

public sealed class EtsyShopConnectionOAuthTests
{
    private const string TestJwtSecret = "test-jwt-signing-secret-key-at-least-32-chars!";

    [Fact]
    public async Task ExchangeCode_WithoutShopId_DiscoversShop_BindsToUser_AndReturnsRefreshedJwt()
    {
        var tokenStore = new InMemoryTokenStore();
        var oauthService = new FakeOAuthService(
            new EtsyOAuthToken("98765432.live-access-token", "live-refresh-token", DateTimeOffset.UtcNow.AddHours(1), "Bearer"));
        var discovery = new FakeShopDiscoveryService([new EtsyDiscoveredShop("77889900", "TagleroCraftStudio", "https://www.etsy.com/shop/TagleroCraftStudio", "USD")]);
        var userRepo = new InMemoryUserRepository(CreateStoreOwner("user-1", assignedShops: []));
        var entitlement = new FakeEntitlementService(maxShops: 1);
        var jwtService = new JwtTokenService(TestJwtSecret);

        var handler = new ExchangeEtsyOAuthCodeHandler(
            tokenStore,
            oauthService,
            discovery,
            userRepo,
            entitlement,
            jwtService);

        var response = await handler.Handle(
            new ExchangeEtsyOAuthCodeCommand(
                ShopId: null,
                Code: "auth-code-123",
                State: "pkce-state-1",
                CodeVerifier: null,
                RedirectUri: "https://taglero.com/settings/etsy-api",
                AuthenticatedUserId: "user-1",
                IsAdmin: false,
                RemoteIpAddress: "127.0.0.1"),
            CancellationToken.None);

        Assert.True(response.Success);
        Assert.Equal("77889900", tokenStore.LastSavedShopId);
        Assert.Equal("TagleroCraftStudio", tokenStore.LastSavedShopName);

        var updatedUser = await userRepo.GetByIdAsync("user-1");
        Assert.NotNull(updatedUser);
        Assert.Contains("77889900", updatedUser!.AssignedShopIds);
        Assert.Contains(userRepo.AuditLogs, l => l.Action == "EtsyShopConnected");

        var json = JsonSerializer.SerializeToElement(response.Data);
        Assert.Equal("77889900", json.GetProperty("shopId").GetString());
        Assert.Equal("TagleroCraftStudio", json.GetProperty("shopName").GetString());

        var refreshedToken = json.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(refreshedToken));
        var (isValid, principal, _, _, _) = jwtService.ValidateToken(refreshedToken);
        Assert.True(isValid);
        Assert.Contains(principal!.FindAll("shop_id"), c => c.Value == "77889900");
    }

    [Fact]
    public async Task ExchangeCode_WhenPkceStateUserMismatch_ReturnsForbidden()
    {
        var tokenStore = new InMemoryTokenStore();
        var oauthService = new FakeOAuthService(
            new EtsyOAuthToken("12345.tok", "ref", DateTimeOffset.UtcNow.AddHours(1), "Bearer"),
            throwUnauthorizedOnExchange: true);
        var discovery = new FakeShopDiscoveryService([new EtsyDiscoveredShop("77889900", "MyShop")]);

        var handler = new ExchangeEtsyOAuthCodeHandler(tokenStore, oauthService, discovery);

        var response = await handler.Handle(
            new ExchangeEtsyOAuthCodeCommand(null, "code-1", "foreign-state", null, "https://taglero.com/settings/etsy-api", "user-2"),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal((int)HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(tokenStore.LastSavedShopId);
    }

    [Fact]
    public async Task ExchangeCode_WhenMaxShopsQuotaReached_BlocksNewShop_ButAllowsReconnectingExistingShop()
    {
        var tokenStore = new InMemoryTokenStore();
        var oauthService = new FakeOAuthService(
            new EtsyOAuthToken("98765432.tok", "ref", DateTimeOffset.UtcNow.AddHours(1), "Bearer"));
        var userRepo = new InMemoryUserRepository(CreateStoreOwner("user-1", assignedShops: ["11111111"]));
        var entitlement = new FakeEntitlementService(maxShops: 1);
        var jwtService = new JwtTokenService(TestJwtSecret);

        // 1. Yeni (2.) mağaza engellenmeli
        var newShopHandler = new ExchangeEtsyOAuthCodeHandler(
            tokenStore,
            oauthService,
            new FakeShopDiscoveryService([new EtsyDiscoveredShop("22222222", "SecondShop")]),
            userRepo,
            entitlement,
            jwtService);

        var blocked = await newShopHandler.Handle(
            new ExchangeEtsyOAuthCodeCommand(null, "code-new", "s1", null, "https://taglero.com/settings/etsy-api", "user-1", IsAdmin: false),
            CancellationToken.None);

        Assert.False(blocked.Success);
        Assert.Equal((int)HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Null(tokenStore.LastSavedShopId);

        // 2. Zaten atanmış olan aynı mağaza yeniden yetkilendirilebilmeli
        var reconnectHandler = new ExchangeEtsyOAuthCodeHandler(
            tokenStore,
            oauthService,
            new FakeShopDiscoveryService([new EtsyDiscoveredShop("11111111", "OriginalShop")]),
            userRepo,
            entitlement,
            jwtService);

        var reconnected = await reconnectHandler.Handle(
            new ExchangeEtsyOAuthCodeCommand(null, "code-reconnect", "s2", null, "https://taglero.com/settings/etsy-api", "user-1", IsAdmin: false),
            CancellationToken.None);

        Assert.True(reconnected.Success);
        Assert.Equal("11111111", tokenStore.LastSavedShopId);
        Assert.Equal("OriginalShop", tokenStore.LastSavedShopName);
    }

    [Fact]
    public async Task ExchangeCode_WhenEtsyAccountHasNoSellerShop_ReturnsBadRequest()
    {
        var tokenStore = new InMemoryTokenStore();
        var oauthService = new FakeOAuthService(
            new EtsyOAuthToken("98765432.tok", "ref", DateTimeOffset.UtcNow.AddHours(1), "Bearer"));
        var discovery = new FakeShopDiscoveryService([]);

        var handler = new ExchangeEtsyOAuthCodeHandler(tokenStore, oauthService, discovery);
        var response = await handler.Handle(
            new ExchangeEtsyOAuthCodeCommand(null, "buyer-only-code", "st", null, "https://taglero.com/settings/etsy-api", "user-1"),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal((int)HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("satıcı mağazası bulunamadı", response.Message);
    }

    [Fact]
    public async Task DisconnectShop_RemovesToken_UnassignsFromUser_AndReturnsRefreshedJwt()
    {
        var tokenStore = new InMemoryTokenStore();
        await tokenStore.SaveAsync("77889900", new EtsyOAuthToken("a", "r", DateTimeOffset.UtcNow.AddHours(1), "Bearer"), "MyShop");
        var userRepo = new InMemoryUserRepository(CreateStoreOwner("user-1", assignedShops: ["77889900", "99001122"]));
        var jwtService = new JwtTokenService(TestJwtSecret);

        var handler = new DisconnectEtsyShopHandler(tokenStore, userRepo, jwtService);
        var response = await handler.Handle(
            new DisconnectEtsyShopCommand("77889900", "user-1", IsAdmin: false, "127.0.0.1"),
            CancellationToken.None);

        Assert.True(response.Success);
        Assert.Contains("77889900", tokenStore.DeletedShopIds);

        var updatedUser = await userRepo.GetByIdAsync("user-1");
        Assert.DoesNotContain("77889900", updatedUser!.AssignedShopIds);
        Assert.Contains("99001122", updatedUser.AssignedShopIds);

        var json = JsonSerializer.SerializeToElement(response.Data);
        var refreshedToken = json.GetProperty("token").GetString();
        var (isValid, principal, _, _, _) = jwtService.ValidateToken(refreshedToken);
        Assert.True(isValid);
        Assert.DoesNotContain(principal!.FindAll("shop_id"), c => c.Value == "77889900");
        Assert.Contains(principal.FindAll("shop_id"), c => c.Value == "99001122");
    }

    [Fact]
    public async Task DisconnectShop_WhenUserDoesNotOwnShop_ReturnsForbidden()
    {
        var tokenStore = new InMemoryTokenStore();
        var userRepo = new InMemoryUserRepository(CreateStoreOwner("user-1", assignedShops: ["11111111"]));
        var handler = new DisconnectEtsyShopHandler(tokenStore, userRepo);

        var response = await handler.Handle(
            new DisconnectEtsyShopCommand("99999999", "user-1", IsAdmin: false),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal((int)HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(tokenStore.DeletedShopIds);
    }

    [Theory]
    [InlineData("123456789.secret_payload_here", "123456789")]
    [InlineData(" 98765.abc.def ", "98765")]
    [InlineData("notanumber.secret", null)]
    [InlineData("", null)]
    public void TryExtractEtsyUserIdFromAccessToken_ParsesNumericPrefix(string token, string? expected)
    {
        Assert.Equal(expected, EtsyShopDiscoveryService.TryExtractEtsyUserIdFromAccessToken(token));
    }

    [Fact]
    public void ParseDiscoveredShopsJson_HandlesBothSingleObjectAndResultsArray()
    {
        const string singleJson = """{"shop_id": 53236321, "shop_name": "3DArtDesignsStore", "url": "https://www.etsy.com/shop/3DArtDesignsStore", "currency_code": "USD"}""";
        var single = EtsyShopDiscoveryService.ParseDiscoveredShopsJson(singleJson);
        Assert.Single(single);
        Assert.Equal("53236321", single[0].ShopId);
        Assert.Equal("3DArtDesignsStore", single[0].ShopName);

        const string arrayJson = """{"count": 2, "results": [{"shop_id": 1001, "shop_name": "ShopOne"}, {"shop_id": "1002", "shop_name": "ShopTwo"}]}""";
        var multi = EtsyShopDiscoveryService.ParseDiscoveredShopsJson(arrayJson);
        Assert.Equal(2, multi.Count);
        Assert.Equal("ShopOne", multi[0].ShopName);
        Assert.Equal("1002", multi[1].ShopId);
    }

    [Fact]
    public void ExchangeCodeValidator_AllowsNullOrEmptyShopId_RequiresOnlyCode()
    {
        var validator = new ExchangeEtsyOAuthCodeCommandValidator();

        var valid = validator.Validate(new ExchangeEtsyOAuthCodeCommand(null, "valid-code", "st", null, "https://taglero.com/settings/etsy-api"));
        Assert.True(valid.IsValid);

        var missingCode = validator.Validate(new ExchangeEtsyOAuthCodeCommand(null, "", "st", null, "https://taglero.com/settings/etsy-api"));
        Assert.False(missingCode.IsValid);
    }

    private static AppUser CreateStoreOwner(string id, List<string> assignedShops) =>
        new(
            id,
            "testowner",
            "owner@taglero.com",
            "hash",
            "salt",
            UserRoles.StoreOwner,
            assignedShops,
            500_000,
            0,
            true,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "starter",
            "Active",
            DateTimeOffset.UtcNow.AddMonths(1));

    private sealed class InMemoryTokenStore : IEtsyTokenStore
    {
        private readonly Dictionary<string, (EtsyOAuthToken Token, string? ShopName)> _tokens = new(StringComparer.Ordinal);
        public string? LastSavedShopId { get; private set; }
        public string? LastSavedShopName { get; private set; }
        public List<string> DeletedShopIds { get; } = [];

        public Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tokens.TryGetValue(shopId, out var entry) ? entry.Token : null);

        public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) =>
            SaveAsync(shopId, token, null, cancellationToken);

        public Task SaveAsync(string shopId, EtsyOAuthToken token, string? shopName, CancellationToken cancellationToken = default)
        {
            _tokens[shopId] = (token, shopName);
            LastSavedShopId = shopId;
            LastSavedShopName = shopName;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string shopId, CancellationToken cancellationToken = default)
        {
            _tokens.Remove(shopId);
            DeletedShopIds.Add(shopId);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<EtsyConnectedShopDto> list = _tokens
                .Select(kvp => new EtsyConnectedShopDto(
                    kvp.Key,
                    kvp.Value.ShopName ?? kvp.Key,
                    true,
                    kvp.Value.Token.AccessTokenExpiresAt,
                    kvp.Value.Token.AccessTokenExpiresAt <= DateTimeOffset.UtcNow))
                .ToList();
            return Task.FromResult(list);
        }
    }

    private sealed class FakeOAuthService(EtsyOAuthToken token, bool throwUnauthorizedOnExchange = false) : IEtsyOAuthService
    {
        public Task<string> CreateAuthorizationUrlAsync(string userId, string state, CancellationToken cancellationToken = default) =>
            Task.FromResult("https://www.etsy.com/oauth/connect");

        public Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(string? shopId, string? redirectUri = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EtsyOAuthConnectUrlResult("https://www.etsy.com/oauth/connect", "state-1", redirectUri ?? "https://taglero.com/settings/etsy-api", shopId));

        public Task<EtsyOAuthToken> ExchangeCodeAsync(string? shopId, string code, string codeVerifier, string? redirectUri = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(token);

        public Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(string? shopId, string code, string? state = null, string? codeVerifier = null, string? redirectUri = null, CancellationToken cancellationToken = default)
        {
            if (throwUnauthorizedOnExchange)
                throw new UnauthorizedAccessException("Bağlantı oturumu geçerli kullanıcı ile eşleşmiyor.");
            return Task.FromResult(token);
        }

        public Task<EtsyOAuthToken> RefreshTokenAsync(string shopId, string refreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(token);
    }

    private sealed class FakeShopDiscoveryService(IReadOnlyList<EtsyDiscoveredShop> shops) : IEtsyShopDiscoveryService
    {
        public Task<IReadOnlyList<EtsyDiscoveredShop>> DiscoverOwnedShopsAsync(string accessToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(shops);
    }

    private sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly Dictionary<string, AppUser> _users = new(StringComparer.Ordinal);
        public List<AuditLogEntry> AuditLogs { get; } = [];

        public InMemoryUserRepository(params AppUser[] users)
        {
            foreach (var u in users) _users[u.Id] = u;
        }

        public Task<AppUser?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_users.TryGetValue(id, out var u) ? u : null);

        public Task<AppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken cancellationToken = default) =>
            Task.FromResult(_users.Values.FirstOrDefault(u => u.Username == identifier || u.Email == identifier));

        public Task<IReadOnlyList<AppUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AppUser>>(_users.Values.ToList());

        public Task CreateUserAsync(AppUser user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            return Task.CompletedTask;
        }

        public Task UpdateUserAsync(AppUser user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            return Task.CompletedTask;
        }

        public Task UpdatePasswordAsync(string id, string passwordHash, string passwordSalt, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
        {
            AuditLogs.Add(entry);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditLogEntry>>(AuditLogs.Take(limit).ToList());
    }

    private sealed class FakeEntitlementService(int maxShops) : ISubscriptionEntitlementService
    {
        public Task<UserSubscriptionSummaryDto> GetEntitlementSummaryAsync(
            string userId,
            string? roleHint = null,
            string? usernameHint = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new UserSubscriptionSummaryDto(
                SubscriptionId: "sub-1",
                UserId: userId,
                Username: usernameHint ?? "testowner",
                Role: roleHint ?? UserRoles.StoreOwner,
                PlanId: "starter",
                PlanName: "Starter",
                BadgeText: "Starter",
                AccentColor: "#f97316",
                Status: "Active",
                BillingCycle: "Monthly",
                StartDateUtc: DateTimeOffset.UtcNow.ToString("O"),
                CurrentPeriodStartUtc: DateTimeOffset.UtcNow.ToString("O"),
                CurrentPeriodEndUtc: DateTimeOffset.UtcNow.AddMonths(1).ToString("O"),
                DaysRemaining: 30,
                AutoRenew: true,
                IsAdminExempt: false,
                MaxShops: maxShops,
                AssignedShopsCount: 0,
                RemainingShopSlots: maxShops,
                MonthlyAiTokenQuota: 500_000,
                UsedAiTokens: 0,
                RemainingAiTokens: 500_000,
                AiUsagePercentage: 0,
                MaxMonthlyAiListings: 50,
                MaxBatchQueueSize: 10,
                AllowedFeatures: []));

        public Task<FeatureAccessCheckDto> CheckFeatureAccessAsync(
            string userId,
            string featureKey,
            string? roleHint = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FeatureAccessCheckDto(true, featureKey, "starter", "starter", string.Empty, string.Empty));

        public Task<ShopLimitCheckDto> CheckShopLimitAsync(
            string userId,
            int requestedShopCount = 1,
            string? roleHint = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShopLimitCheckDto(requestedShopCount <= maxShops, maxShops, 0, maxShops, string.Empty));

        public Task<AiQuotaCheckDto> CheckAiTokenQuotaAsync(
            string userId,
            int requiredTokens = 1,
            string? roleHint = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiQuotaCheckDto(true, 500_000, 0, 500_000, string.Empty));
    }
}
