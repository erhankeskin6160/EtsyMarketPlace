namespace EtsyMarketPlace.Application.Mcp.OAuth;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;

public sealed class McpOAuthService : IMcpOAuthService
{
    public const string DefaultScope = "mcp:tools";
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    private static readonly string[] DefaultAllowedRedirectPrefixes =
    {
        "https://gemini.google.com/",
        "https://oauth-redirect.googleusercontent.com/",
        "https://vertexaisearch.cloud.google.com/",
        "https://developers.google.com/oauthplayground",
        "http://localhost:",
        "http://127.0.0.1:",
        "https://localhost:",
        "https://127.0.0.1:"
    };

    private readonly IIdentityAuthService _identityAuthService;
    private readonly JwtTokenService _jwtTokenService;
    private readonly IMcpOAuthCodeStore _codeStore;
    private readonly McpOAuthOptions _options;

    public McpOAuthService(
        IIdentityAuthService identityAuthService,
        JwtTokenService jwtTokenService,
        IMcpOAuthCodeStore codeStore,
        McpOAuthOptions options)
    {
        _identityAuthService = identityAuthService ?? throw new ArgumentNullException(nameof(identityAuthService));
        _jwtTokenService = jwtTokenService ?? throw new ArgumentNullException(nameof(jwtTokenService));
        _codeStore = codeStore ?? throw new ArgumentNullException(nameof(codeStore));
        _options = options ?? new McpOAuthOptions();
    }

    public McpOAuthProtectedResourceMetadata BuildProtectedResourceMetadata(string publicBaseUrl)
    {
        var baseUrl = NormalizeBaseUrl(publicBaseUrl);
        return new McpOAuthProtectedResourceMetadata(
            Resource: $"{baseUrl}/api/v1/etsy/mcp",
            AuthorizationServers: new[] { baseUrl },
            BearerMethodsSupported: new[] { "header" },
            ScopesSupported: new[] { DefaultScope });
    }

    public McpOAuthAuthorizationServerMetadata BuildAuthorizationServerMetadata(string publicBaseUrl)
    {
        var baseUrl = NormalizeBaseUrl(publicBaseUrl);
        return new McpOAuthAuthorizationServerMetadata(
            Issuer: baseUrl,
            AuthorizationEndpoint: $"{baseUrl}/oauth/authorize",
            TokenEndpoint: $"{baseUrl}/oauth/token",
            ResponseTypesSupported: new[] { "code" },
            GrantTypesSupported: new[] { "authorization_code", "refresh_token" },
            CodeChallengeMethodsSupported: new[] { "S256" },
            TokenEndpointAuthMethodsSupported: new[] { "client_secret_post", "client_secret_basic", "none" },
            ScopesSupported: new[] { DefaultScope });
    }

    public McpOAuthValidationResult ValidateAuthorizationRequest(McpOAuthAuthorizeRequest request)
    {
        if (request is null)
        {
            return new McpOAuthValidationResult(false, "invalid_request", "Yetkilendirme isteği boş olamaz.");
        }

        if (!IsConfigured())
        {
            return new McpOAuthValidationResult(
                false,
                "server_error",
                "MCP OAuth istemci bilgileri sunucuda yapılandırılmamış (ETSYMARKETPLACE_MCP_OAUTH_CLIENT_ID / CLIENT_SECRET).");
        }

        if (!string.Equals(request.ResponseType?.Trim(), "code", StringComparison.Ordinal))
        {
            return new McpOAuthValidationResult(false, "unsupported_response_type", "Yalnızca 'code' response_type desteklenir.");
        }

        if (!ValidateClientId(request.ClientId))
        {
            return new McpOAuthValidationResult(false, "unauthorized_client", "Geçersiz OAuth İstemci Kimliği (client_id).");
        }

        if (!IsAllowedRedirectUri(request.RedirectUri))
        {
            return new McpOAuthValidationResult(false, "invalid_request", "Yönlendirme URI'si (redirect_uri) izin listesinde değil.");
        }

        if (!string.IsNullOrWhiteSpace(request.CodeChallenge) &&
            !string.IsNullOrWhiteSpace(request.CodeChallengeMethod) &&
            !string.Equals(request.CodeChallengeMethod.Trim(), "S256", StringComparison.Ordinal))
        {
            return new McpOAuthValidationResult(false, "invalid_request", "Yalnızca 'S256' PKCE yöntemi desteklenir.");
        }

        return new McpOAuthValidationResult(true);
    }

    public async Task<McpOAuthAuthorizeResult> AuthorizeWithCredentialsAsync(
        McpOAuthAuthorizeRequest request,
        string usernameOrEmail,
        string password,
        string? remoteIpAddress = null,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateAuthorizationRequest(request);
        if (!validation.IsValid)
        {
            return new McpOAuthAuthorizeResult(false, ErrorCode: validation.ErrorCode, ErrorMessage: validation.ErrorDescription);
        }

        if (string.IsNullOrWhiteSpace(usernameOrEmail) || string.IsNullOrWhiteSpace(password))
        {
            return new McpOAuthAuthorizeResult(false, ErrorCode: "invalid_credentials", ErrorMessage: "Kullanıcı adı/e-posta ve parola zorunludur.");
        }

        var authResult = await _identityAuthService.AuthenticateAsync(
            usernameOrEmail.Trim(),
            password,
            remoteIpAddress,
            cancellationToken);

        if (!authResult.Succeeded || authResult.Data is null)
        {
            return new McpOAuthAuthorizeResult(
                false,
                ErrorCode: "access_denied",
                ErrorMessage: authResult.ErrorMessage ?? "Kullanıcı adı veya parola hatalı.");
        }

        var code = GenerateOpaqueToken();
        var lifetimeSeconds = Math.Clamp(_options.AuthorizationCodeLifetimeSeconds, 60, 600);
        var scope = string.IsNullOrWhiteSpace(request.Scope) ? DefaultScope : request.Scope.Trim();

        _codeStore.StoreAuthorizationCode(new McpOAuthAuthorizationCodeEntry(
            Code: code,
            ClientId: request.ClientId!.Trim(),
            RedirectUri: request.RedirectUri!.Trim(),
            Scope: scope,
            CodeChallenge: string.IsNullOrWhiteSpace(request.CodeChallenge) ? null : request.CodeChallenge.Trim(),
            CodeChallengeMethod: string.IsNullOrWhiteSpace(request.CodeChallengeMethod) ? null : request.CodeChallengeMethod.Trim(),
            User: authResult.Data,
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddSeconds(lifetimeSeconds)));

        var redirectUrl = AppendQueryParams(request.RedirectUri!.Trim(), code, request.State);
        return new McpOAuthAuthorizeResult(true, RedirectUrl: redirectUrl);
    }

    public async Task<McpOAuthTokenResult> ExchangeTokenAsync(
        McpOAuthTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.GrantType))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_request", ErrorDescription: "grant_type zorunludur.", HttpStatusCode: 400);
        }

        if (!IsConfigured())
        {
            return new McpOAuthTokenResult(false, ErrorCode: "server_error", ErrorDescription: "MCP OAuth sunucuda yapılandırılmamış.", HttpStatusCode: 500);
        }

        if (!ValidateClientCredentials(request.ClientId, request.ClientSecret))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_client", ErrorDescription: "Geçersiz client_id veya client_secret.", HttpStatusCode: 401);
        }

        var grantType = request.GrantType.Trim();
        if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
        {
            return HandleAuthorizationCodeGrant(request);
        }

        if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
        {
            return await HandleRefreshTokenGrantAsync(request, cancellationToken);
        }

        return new McpOAuthTokenResult(false, ErrorCode: "unsupported_grant_type", ErrorDescription: $"Desteklenmeyen grant_type: {grantType}", HttpStatusCode: 400);
    }

    private McpOAuthTokenResult HandleAuthorizationCodeGrant(McpOAuthTokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_request", ErrorDescription: "code parametresi zorunludur.", HttpStatusCode: 400);
        }

        var entry = _codeStore.ConsumeAuthorizationCode(request.Code.Trim());
        if (entry is null || entry.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "Yetkilendirme kodu geçersiz, kullanılmış veya süresi dolmuş.", HttpStatusCode: 400);
        }

        if (!FixedTimeEquals(entry.ClientId, request.ClientId?.Trim() ?? string.Empty))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "Yetkilendirme kodu bu istemciye ait değil.", HttpStatusCode: 400);
        }

        if (!string.IsNullOrWhiteSpace(request.RedirectUri) &&
            !string.Equals(entry.RedirectUri, request.RedirectUri.Trim(), StringComparison.Ordinal))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "redirect_uri yetkilendirme isteğiyle eşleşmiyor.", HttpStatusCode: 400);
        }

        if (!VerifyPkce(entry.CodeChallenge, entry.CodeChallengeMethod, request.CodeVerifier))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "PKCE code_verifier doğrulaması başarısız.", HttpStatusCode: 400);
        }

        return IssueTokenPair(entry.User, entry.ClientId, entry.Scope);
    }

    private async Task<McpOAuthTokenResult> HandleRefreshTokenGrantAsync(
        McpOAuthTokenRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_request", ErrorDescription: "refresh_token parametresi zorunludur.", HttpStatusCode: 400);
        }

        var entry = _codeStore.ConsumeRefreshToken(request.RefreshToken.Trim());
        if (entry is null || entry.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "Refresh token geçersiz veya süresi dolmuş.", HttpStatusCode: 400);
        }

        if (!FixedTimeEquals(entry.ClientId, request.ClientId?.Trim() ?? string.Empty))
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "Refresh token bu istemciye ait değil.", HttpStatusCode: 400);
        }

        var stampValid = await _identityAuthService.ValidateSecurityStampAsync(
            entry.User.Id,
            entry.User.SecurityStamp,
            cancellationToken);

        if (!stampValid)
        {
            return new McpOAuthTokenResult(false, ErrorCode: "invalid_grant", ErrorDescription: "Kullanıcı oturumu sonlandırılmış.", HttpStatusCode: 401);
        }

        return IssueTokenPair(entry.User, entry.ClientId, entry.Scope);
    }

    private McpOAuthTokenResult IssueTokenPair(AppUser user, string clientId, string scope)
    {
        var lifetimeSeconds = Math.Clamp(_options.AccessTokenLifetimeSeconds, 300, 86400);
        var accessToken = _jwtTokenService.GenerateToken(user, TimeSpan.FromSeconds(lifetimeSeconds));
        var refreshToken = GenerateOpaqueToken();

        _codeStore.StoreRefreshToken(new McpOAuthRefreshTokenEntry(
            Token: refreshToken,
            ClientId: clientId,
            Scope: scope,
            User: user,
            ExpiresAtUtc: DateTimeOffset.UtcNow.Add(RefreshTokenLifetime)));

        return new McpOAuthTokenResult(
            true,
            Token: new McpOAuthTokenSuccess(
                AccessToken: accessToken,
                TokenType: "Bearer",
                ExpiresIn: lifetimeSeconds,
                RefreshToken: refreshToken,
                Scope: scope),
            HttpStatusCode: 200);
    }

    private bool IsConfigured()
    {
        return !string.IsNullOrWhiteSpace(_options.ClientId)
               && !string.IsNullOrWhiteSpace(_options.ClientSecret);
    }

    private bool ValidateClientId(string? clientId)
    {
        return !string.IsNullOrWhiteSpace(clientId)
               && FixedTimeEquals(_options.ClientId!.Trim(), clientId.Trim());
    }

    private bool ValidateClientCredentials(string? clientId, string? clientSecret)
    {
        return ValidateClientId(clientId)
               && !string.IsNullOrWhiteSpace(clientSecret)
               && FixedTimeEquals(_options.ClientSecret!.Trim(), clientSecret.Trim());
    }

    private bool IsAllowedRedirectUri(string? redirectUri)
    {
        if (string.IsNullOrWhiteSpace(redirectUri))
            return false;

        var trimmed = redirectUri.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_options.AllowedRedirectUris.Any(u =>
                !string.IsNullOrWhiteSpace(u) &&
                string.Equals(trimmed, u.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return DefaultAllowedRedirectPrefixes.Any(prefix =>
            trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool VerifyPkce(string? codeChallenge, string? codeChallengeMethod, string? codeVerifier)
    {
        if (string.IsNullOrWhiteSpace(codeChallenge))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(codeVerifier))
        {
            return false;
        }

        var method = string.IsNullOrWhiteSpace(codeChallengeMethod) ? "S256" : codeChallengeMethod.Trim();
        if (!string.Equals(method, "S256", StringComparison.Ordinal))
        {
            return false;
        }

        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier.Trim()));
        var computed = Base64UrlEncode(hash);
        return FixedTimeEquals(codeChallenge.Trim(), computed);
    }

    private static string AppendQueryParams(string redirectUri, string code, string? state)
    {
        var separator = redirectUri.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var sb = new StringBuilder();
        sb.Append(redirectUri);
        sb.Append(separator);
        sb.Append("code=").Append(Uri.EscapeDataString(code));
        if (!string.IsNullOrEmpty(state))
        {
            sb.Append("&state=").Append(Uri.EscapeDataString(state));
        }
        return sb.ToString();
    }

    private static string NormalizeBaseUrl(string url)
    {
        return (url ?? string.Empty).Trim().TrimEnd('/');
    }

    private static string GenerateOpaqueToken()
    {
        return Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    private static bool FixedTimeEquals(string expected, string actual)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
