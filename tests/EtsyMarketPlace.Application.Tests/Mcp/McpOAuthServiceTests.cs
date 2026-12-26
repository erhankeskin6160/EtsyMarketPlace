namespace EtsyMarketPlace.Application.Tests.Mcp;

using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Mcp.OAuth;
using EtsyMarketPlace.Infrastructure.Mcp;
using Xunit;

public sealed class McpOAuthServiceTests
{
    private const string TestJwtSecret = "unit-test-jwt-secret-key-with-more-than-32-chars!!";
    private const string TestClientId = "gemini-test-client";
    private const string TestClientSecret = "gemini-test-secret-value-123456";
    private const string GeminiRedirectUri = "https://gemini.google.com/oauth/callback";

    [Fact]
    public void BuildMetadata_ReturnsExpectedRfcUrls()
    {
        var sut = CreateSut(out _);

        var resourceMeta = sut.BuildProtectedResourceMetadata("https://5-180-81-148.sslip.io/");
        Assert.Equal("https://5-180-81-148.sslip.io/api/v1/etsy/mcp", resourceMeta.Resource);
        Assert.Contains("https://5-180-81-148.sslip.io", resourceMeta.AuthorizationServers);
        Assert.Contains("header", resourceMeta.BearerMethodsSupported);

        var authMeta = sut.BuildAuthorizationServerMetadata("https://5-180-81-148.sslip.io/");
        Assert.Equal("https://5-180-81-148.sslip.io", authMeta.Issuer);
        Assert.Equal("https://5-180-81-148.sslip.io/oauth/authorize", authMeta.AuthorizationEndpoint);
        Assert.Equal("https://5-180-81-148.sslip.io/oauth/token", authMeta.TokenEndpoint);
        Assert.Contains("S256", authMeta.CodeChallengeMethodsSupported);
    }

    [Fact]
    public void ValidateAuthorizationRequest_RejectsUntrustedRedirectUri()
    {
        var sut = CreateSut(out _);
        var req = new McpOAuthAuthorizeRequest(
            "code",
            TestClientId,
            "https://evil.example.com/callback",
            "state-123",
            "mcp:tools",
            null,
            null);

        var result = sut.ValidateAuthorizationRequest(req);
        Assert.False(result.IsValid);
        Assert.Equal("invalid_request", result.ErrorCode);
    }

    [Fact]
    public async Task AuthorizeAndExchangeToken_WithPkceS256_SucceedsAndConsumesCodeOnce()
    {
        var sut = CreateSut(out var jwtService);
        var codeVerifier = "my-super-secret-pkce-verifier-string-1234567890";
        var codeChallenge = ComputeS256Challenge(codeVerifier);

        var authReq = new McpOAuthAuthorizeRequest(
            "code",
            TestClientId,
            GeminiRedirectUri,
            "xyz-state",
            "mcp:tools",
            codeChallenge,
            "S256");

        var authResult = await sut.AuthorizeWithCredentialsAsync(authReq, "erhan", "StrongPass1!");
        Assert.True(authResult.Succeeded);
        Assert.NotNull(authResult.RedirectUrl);
        Assert.StartsWith(GeminiRedirectUri, authResult.RedirectUrl);

        var query = new Uri(authResult.RedirectUrl!).Query;
        var parsed = ParseQuery(query);
        Assert.Equal("xyz-state", parsed["state"]);
        var code = parsed["code"];
        Assert.False(string.IsNullOrWhiteSpace(code));

        // Yanlis code_verifier ile reddedilmeli (ancak code tek kullanimlik oldugu icin once yeni code alalim)
        var tokenResult = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            GrantType: "authorization_code",
            Code: code,
            RedirectUri: GeminiRedirectUri,
            ClientId: TestClientId,
            ClientSecret: TestClientSecret,
            CodeVerifier: codeVerifier,
            RefreshToken: null));

        Assert.True(tokenResult.Succeeded);
        Assert.NotNull(tokenResult.Token);
        Assert.Equal("Bearer", tokenResult.Token!.TokenType);
        Assert.False(string.IsNullOrWhiteSpace(tokenResult.Token.RefreshToken));

        var (isValid, _, userId, _, username) = jwtService.ValidateToken(tokenResult.Token.AccessToken);
        Assert.True(isValid);
        Assert.Equal("user-1", userId);
        Assert.Equal("erhan", username);

        // Ayni code ikinci kez kullanilamamali
        var replayResult = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            GrantType: "authorization_code",
            Code: code,
            RedirectUri: GeminiRedirectUri,
            ClientId: TestClientId,
            ClientSecret: TestClientSecret,
            CodeVerifier: codeVerifier,
            RefreshToken: null));

        Assert.False(replayResult.Succeeded);
        Assert.Equal("invalid_grant", replayResult.ErrorCode);
    }

    [Fact]
    public async Task ExchangeToken_WithWrongPkceVerifier_ReturnsInvalidGrant()
    {
        var sut = CreateSut(out _);
        var authReq = new McpOAuthAuthorizeRequest(
            "code",
            TestClientId,
            GeminiRedirectUri,
            "st",
            "mcp:tools",
            ComputeS256Challenge("correct-verifier-value-123456"),
            "S256");

        var authResult = await sut.AuthorizeWithCredentialsAsync(authReq, "erhan", "StrongPass1!");
        var code = ParseQuery(new Uri(authResult.RedirectUrl!).Query)["code"];

        var tokenResult = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            "authorization_code",
            code,
            GeminiRedirectUri,
            TestClientId,
            TestClientSecret,
            "wrong-verifier-value-000000",
            null));

        Assert.False(tokenResult.Succeeded);
        Assert.Equal("invalid_grant", tokenResult.ErrorCode);
    }

    [Fact]
    public async Task ExchangeToken_WithInvalidClientSecret_Returns401()
    {
        var sut = CreateSut(out _);
        var result = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            "authorization_code",
            "any-code",
            GeminiRedirectUri,
            TestClientId,
            "wrong-secret",
            null,
            null));

        Assert.False(result.Succeeded);
        Assert.Equal(401, result.HttpStatusCode);
        Assert.Equal("invalid_client", result.ErrorCode);
    }

    [Fact]
    public async Task ExchangeToken_RefreshToken_RotatesAndIssuesNewJwt()
    {
        var sut = CreateSut(out var jwtService);
        var authReq = new McpOAuthAuthorizeRequest(
            "code", TestClientId, GeminiRedirectUri, null, "mcp:tools", null, null);
        var authResult = await sut.AuthorizeWithCredentialsAsync(authReq, "erhan", "StrongPass1!");
        var code = ParseQuery(new Uri(authResult.RedirectUrl!).Query)["code"];

        var initial = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            "authorization_code", code, GeminiRedirectUri, TestClientId, TestClientSecret, null, null));
        Assert.True(initial.Succeeded);

        var refreshed = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            "refresh_token", null, null, TestClientId, TestClientSecret, null, initial.Token!.RefreshToken));

        Assert.True(refreshed.Succeeded);
        Assert.NotEqual(initial.Token.RefreshToken, refreshed.Token!.RefreshToken);
        Assert.True(jwtService.ValidateToken(refreshed.Token.AccessToken).IsValid);

        // Eski refresh token rotation sonrasi reddedilmeli
        var reused = await sut.ExchangeTokenAsync(new McpOAuthTokenRequest(
            "refresh_token", null, null, TestClientId, TestClientSecret, null, initial.Token.RefreshToken));
        Assert.False(reused.Succeeded);
        Assert.Equal("invalid_grant", reused.ErrorCode);
    }

    [Fact]
    public async Task AuthorizeWithCredentials_RejectsInvalidPassword()
    {
        var sut = CreateSut(out _);
        var authReq = new McpOAuthAuthorizeRequest(
            "code", TestClientId, GeminiRedirectUri, "s", "mcp:tools", null, null);

        var result = await sut.AuthorizeWithCredentialsAsync(authReq, "erhan", "WrongPassword");
        Assert.False(result.Succeeded);
        Assert.Equal("access_denied", result.ErrorCode);
    }

    private static McpOAuthService CreateSut(out JwtTokenService jwtService)
    {
        jwtService = new JwtTokenService(TestJwtSecret);
        var store = new InMemoryMcpOAuthCodeStore();
        var options = new McpOAuthOptions
        {
            ClientId = TestClientId,
            ClientSecret = TestClientSecret,
            PublicBaseUrl = "https://5-180-81-148.sslip.io"
        };

        return new McpOAuthService(new FakeIdentityAuthService(), jwtService, store, options);
    }

    private static string ComputeS256Challenge(string verifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Convert.ToBase64String(hash).Replace("+", "-").Replace("/", "_").TrimEnd('=');
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx > 0)
            {
                dict[Uri.UnescapeDataString(pair[..idx])] = Uri.UnescapeDataString(pair[(idx + 1)..]);
            }
        }
        return dict;
    }

    private sealed class FakeIdentityAuthService : IIdentityAuthService
    {
        private static readonly AppUser TestUser = new(
            Id: "user-1",
            Username: "erhan",
            Email: "erhan@example.com",
            PasswordHash: "hash",
            PasswordSalt: "salt",
            Role: UserRoles.StoreOwner,
            AssignedShopIds: new List<string> { "53236321" },
            MonthlyAiTokenQuota: 100000,
            UsedAiTokens: 0,
            IsActive: true,
            CreatedAt: DateTimeOffset.UtcNow,
            LastLoginAt: null,
            SecurityStamp: "stamp-1");

        public Task<IdentityOperationResult<AppUser>> AuthenticateAsync(
            string usernameOrEmail,
            string password,
            string? remoteIpAddress = null,
            CancellationToken cancellationToken = default)
        {
            if (usernameOrEmail == "erhan" && password == "StrongPass1!")
            {
                return Task.FromResult(IdentityOperationResult<AppUser>.Ok(TestUser));
            }
            return Task.FromResult(IdentityOperationResult<AppUser>.Fail("Hatalı kullanıcı adı veya parola.", HttpStatusCode.Unauthorized));
        }

        public Task<IdentityOperationResult<AppUser>> RegisterAsync(
            string username, string email, string password, string? shopId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> LogoutAsync(string userId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task<IdentityOperationResult<bool>> ResetPasswordAsync(
            string userId, string newPassword, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> ValidateSecurityStampAsync(
            string userId, string? securityStamp, CancellationToken cancellationToken = default)
            => Task.FromResult(userId == TestUser.Id && securityStamp == TestUser.SecurityStamp);

        public void InvalidateSecurityStampCache(string userId) { }
    }
}
