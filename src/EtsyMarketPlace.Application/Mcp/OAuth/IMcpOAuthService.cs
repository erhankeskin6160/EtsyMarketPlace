namespace EtsyMarketPlace.Application.Mcp.OAuth;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;

public sealed class McpOAuthOptions
{
    public const string SectionName = "McpOAuth";

    /// <summary>
    /// Gemini MCP bağlayıcı ekranındaki "OAuth İstemci Kimliği" (env: ETSYMARKETPLACE_MCP_OAUTH_CLIENT_ID).
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// Gemini MCP bağlayıcı ekranındaki "OAuth İstemci Sırrı" (env: ETSYMARKETPLACE_MCP_OAUTH_CLIENT_SECRET).
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// HTTPS public base URL (ör. https://5-180-81-148.sslip.io). Boş ise istek başlıklarından üretilir.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>
    /// İzin verilen ek OAuth yönlendirme URI'leri (virgülle veya liste olarak).
    /// </summary>
    public List<string> AllowedRedirectUris { get; set; } = new();

    /// <summary>
    /// Access token geçerlilik süresi (saniye). Varsayılan: 3600 (1 saat).
    /// </summary>
    public int AccessTokenLifetimeSeconds { get; set; } = 3600;

    /// <summary>
    /// Authorization code geçerlilik süresi (saniye). Varsayılan: 300 (5 dakika).
    /// </summary>
    public int AuthorizationCodeLifetimeSeconds { get; set; } = 300;
}

public sealed record McpOAuthProtectedResourceMetadata(
    [property: JsonPropertyName("resource")] string Resource,
    [property: JsonPropertyName("authorization_servers")] IReadOnlyList<string> AuthorizationServers,
    [property: JsonPropertyName("bearer_methods_supported")] IReadOnlyList<string> BearerMethodsSupported,
    [property: JsonPropertyName("scopes_supported")] IReadOnlyList<string> ScopesSupported);

public sealed record McpOAuthAuthorizationServerMetadata(
    [property: JsonPropertyName("issuer")] string Issuer,
    [property: JsonPropertyName("authorization_endpoint")] string AuthorizationEndpoint,
    [property: JsonPropertyName("token_endpoint")] string TokenEndpoint,
    [property: JsonPropertyName("response_types_supported")] IReadOnlyList<string> ResponseTypesSupported,
    [property: JsonPropertyName("grant_types_supported")] IReadOnlyList<string> GrantTypesSupported,
    [property: JsonPropertyName("code_challenge_methods_supported")] IReadOnlyList<string> CodeChallengeMethodsSupported,
    [property: JsonPropertyName("token_endpoint_auth_methods_supported")] IReadOnlyList<string> TokenEndpointAuthMethodsSupported,
    [property: JsonPropertyName("scopes_supported")] IReadOnlyList<string> ScopesSupported);

public sealed record McpOAuthAuthorizeRequest(
    string? ResponseType,
    string? ClientId,
    string? RedirectUri,
    string? State,
    string? Scope,
    string? CodeChallenge,
    string? CodeChallengeMethod);

public sealed record McpOAuthValidationResult(
    bool IsValid,
    string? ErrorCode = null,
    string? ErrorDescription = null);

public sealed record McpOAuthAuthorizeResult(
    bool Succeeded,
    string? RedirectUrl = null,
    string? ErrorMessage = null,
    string? ErrorCode = null);

public sealed record McpOAuthTokenRequest(
    string? GrantType,
    string? Code,
    string? RedirectUri,
    string? ClientId,
    string? ClientSecret,
    string? CodeVerifier,
    string? RefreshToken);

public sealed record McpOAuthTokenSuccess(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("scope")] string Scope);

public sealed record McpOAuthTokenResult(
    bool Succeeded,
    McpOAuthTokenSuccess? Token = null,
    string? ErrorCode = null,
    string? ErrorDescription = null,
    int HttpStatusCode = 200);

public sealed record McpOAuthAuthorizationCodeEntry(
    string Code,
    string ClientId,
    string RedirectUri,
    string Scope,
    string? CodeChallenge,
    string? CodeChallengeMethod,
    AppUser User,
    DateTimeOffset ExpiresAtUtc);

public sealed record McpOAuthRefreshTokenEntry(
    string Token,
    string ClientId,
    string Scope,
    AppUser User,
    DateTimeOffset ExpiresAtUtc);

public interface IMcpOAuthCodeStore
{
    void StoreAuthorizationCode(McpOAuthAuthorizationCodeEntry entry);
    McpOAuthAuthorizationCodeEntry? ConsumeAuthorizationCode(string code);
    void StoreRefreshToken(McpOAuthRefreshTokenEntry entry);
    McpOAuthRefreshTokenEntry? ConsumeRefreshToken(string refreshToken);
}

public interface IMcpOAuthService
{
    McpOAuthProtectedResourceMetadata BuildProtectedResourceMetadata(string publicBaseUrl);
    McpOAuthAuthorizationServerMetadata BuildAuthorizationServerMetadata(string publicBaseUrl);
    McpOAuthValidationResult ValidateAuthorizationRequest(McpOAuthAuthorizeRequest request);

    Task<McpOAuthAuthorizeResult> AuthorizeWithCredentialsAsync(
        McpOAuthAuthorizeRequest request,
        string usernameOrEmail,
        string password,
        string? remoteIpAddress = null,
        CancellationToken cancellationToken = default);

    Task<McpOAuthTokenResult> ExchangeTokenAsync(
        McpOAuthTokenRequest request,
        CancellationToken cancellationToken = default);
}
