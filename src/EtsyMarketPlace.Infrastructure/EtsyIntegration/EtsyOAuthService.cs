using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using EtsyMarketPlace.Application.EtsyIntegration;
using Microsoft.Extensions.Options;

namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

public sealed class EtsyOAuthService(HttpClient httpClient, IOptions<EtsyApiOptions> options, IShopSettingsRepository settingsRepository) : IEtsyOAuthService
{
    private readonly EtsyApiOptions _options = options.Value;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PkcePendingEntry> PendingPkceSessions = new();

    private sealed record PkcePendingEntry(
        string CodeVerifier,
        string? ShopId,
        string RedirectUri,
        string? InitiatingUserId,
        DateTimeOffset CreatedAt);

    public Task<string> CreateAuthorizationUrlAsync(string userId, string state, CancellationToken cancellationToken = default)
    {
        var codeChallenge = Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = _options.ApiKey,
            ["redirect_uri"] = _options.RedirectUri,
            ["scope"] = ResolveEffectiveScopes(),
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256"
        };
        var url = _options.AuthorizationBaseUrl + "?" + string.Join('&', query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        return Task.FromResult(url);
    }

    public Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(string? shopId, string? redirectUri = null, CancellationToken cancellationToken = default) =>
        CreatePkceConnectUrlAsync(shopId, redirectUri, initiatingUserId: null, cancellationToken);

    public async Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(
        string? shopId,
        string? redirectUri,
        string? initiatingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedShopId = string.IsNullOrWhiteSpace(shopId) ? null : shopId.Trim();
        var (keystring, _) = await ResolveCredentialsAsync(normalizedShopId, cancellationToken);
        var targetRedirectUri = !string.IsNullOrWhiteSpace(redirectUri)
            ? redirectUri.Trim()
            : _options.RedirectUri?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(targetRedirectUri))
        {
            var lookupShopId = normalizedShopId ?? ResolveFallbackCredentialShopId();
            var raw = await settingsRepository.GetRawEtsyAppCredentialsAsync(lookupShopId, cancellationToken);
            targetRedirectUri = raw.RedirectUri?.Trim() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(targetRedirectUri))
            throw new InvalidOperationException("Etsy OAuth dönüş adresi (Redirect URI) belirlenemedi.");

        var verifierBytes = RandomNumberGenerator.GetBytes(64);
        var codeVerifier = Base64Url(verifierBytes);
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        var codeChallenge = Base64Url(challengeBytes);
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));

        PendingPkceSessions[state] = new PkcePendingEntry(
            codeVerifier,
            normalizedShopId,
            targetRedirectUri,
            string.IsNullOrWhiteSpace(initiatingUserId) ? null : initiatingUserId.Trim(),
            DateTimeOffset.UtcNow);

        var expireThreshold = DateTimeOffset.UtcNow.AddMinutes(-30);
        foreach (var kvp in PendingPkceSessions)
        {
            if (kvp.Value.CreatedAt < expireThreshold)
                PendingPkceSessions.TryRemove(kvp.Key, out _);
        }

        var scopes = ResolveEffectiveScopes();

        var authBase = !string.IsNullOrWhiteSpace(_options.AuthorizationBaseUrl) ? _options.AuthorizationBaseUrl : "https://www.etsy.com/oauth/connect";
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = keystring.Trim(),
            ["redirect_uri"] = targetRedirectUri.Trim(),
            ["scope"] = scopes,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256"
        };

        var url = authBase + "?" + string.Join('&', query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"));
        return new EtsyOAuthConnectUrlResult(url, state, targetRedirectUri, normalizedShopId);
    }

    public Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(
        string? shopId,
        string code,
        string? state = null,
        string? codeVerifier = null,
        string? redirectUri = null,
        CancellationToken cancellationToken = default) =>
        ExchangeCodeWithPkceAsync(shopId, code, state, codeVerifier, redirectUri, expectedUserId: null, cancellationToken);

    public async Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(
        string? shopId,
        string code,
        string? state,
        string? codeVerifier,
        string? redirectUri,
        string? expectedUserId,
        CancellationToken cancellationToken = default)
    {
        var resolvedVerifier = codeVerifier;
        var resolvedRedirectUri = redirectUri;

        if (!string.IsNullOrWhiteSpace(state) && PendingPkceSessions.TryRemove(state.Trim(), out var session))
        {
            if (!string.IsNullOrWhiteSpace(session.InitiatingUserId) &&
                !string.IsNullOrWhiteSpace(expectedUserId) &&
                !string.Equals(session.InitiatingUserId, expectedUserId.Trim(), StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Bağlantı oturumu geçerli kullanıcı ile eşleşmiyor. Lütfen Etsy mağaza bağlama işlemini yeniden başlatın.");
            }

            resolvedVerifier ??= session.CodeVerifier;
            if (string.IsNullOrWhiteSpace(resolvedRedirectUri))
                resolvedRedirectUri = session.RedirectUri;
        }

        if (string.IsNullOrWhiteSpace(resolvedVerifier))
            throw new InvalidOperationException("Bağlantı oturumu zaman aşımına uğradı. Lütfen 'Etsy Mağazamı Bağla' butonuna tekrar tıklayın.");

        return await ExchangeCodeAsync(shopId, code, resolvedVerifier, resolvedRedirectUri, cancellationToken);
    }

    public async Task<EtsyOAuthToken> ExchangeCodeAsync(string? shopId, string code, string codeVerifier, string? redirectUri = null, CancellationToken cancellationToken = default)
    {
        var (keystring, sharedSecret) = await ResolveCredentialsAsync(shopId, cancellationToken);
        var targetRedirectUri = !string.IsNullOrWhiteSpace(redirectUri) ? redirectUri.Trim() : _options.RedirectUri;
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = keystring,
                ["redirect_uri"] = targetRedirectUri,
                ["code"] = code,
                ["code_verifier"] = codeVerifier
            })
        };
        ApplyApiKeyHeader(request, keystring, sharedSecret);
        return await SendTokenRequestAsync(request, cancellationToken);
    }

    public async Task<EtsyOAuthToken> RefreshTokenAsync(string shopId, string refreshToken, CancellationToken cancellationToken = default)
    {
        var (keystring, sharedSecret) = await ResolveCredentialsAsync(shopId, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = keystring,
                ["refresh_token"] = refreshToken
            })
        };
        ApplyApiKeyHeader(request, keystring, sharedSecret);
        return await SendTokenRequestAsync(request, cancellationToken);
    }

    /// <summary>
    /// Etsy token uç noktası, gizli (confidential) istemcilerde x-api-key başlığını
    /// "keystring:shared_secret" biçiminde bekler. Kimlik bilgileri önce merkezi sunucu
    /// yapılandırmasından, bulunamazsa veritabanı ayarlarından okunur.
    /// </summary>
    internal static string BuildApiKeyHeaderValue(string keystring, string sharedSecret) =>
        !string.IsNullOrWhiteSpace(sharedSecret) ? $"{keystring.Trim()}:{sharedSecret.Trim()}" : keystring.Trim();

    private static void ApplyApiKeyHeader(HttpRequestMessage request, string keystring, string sharedSecret)
    {
        if (!string.IsNullOrWhiteSpace(keystring))
            request.Headers.Add("x-api-key", BuildApiKeyHeaderValue(keystring, sharedSecret));
    }

    private string ResolveFallbackCredentialShopId() =>
        string.IsNullOrWhiteSpace(_options.ShopId) ? "53236321" : _options.ShopId.Trim();

    private async Task<(string Keystring, string SharedSecret)> ResolveCredentialsAsync(string? shopId, CancellationToken cancellationToken)
    {
        string keystring = _options.ApiKey ?? string.Empty;
        string sharedSecret = _options.SharedSecret ?? string.Empty;

        if (string.IsNullOrWhiteSpace(keystring) || string.IsNullOrWhiteSpace(sharedSecret))
        {
            var lookupShopId = string.IsNullOrWhiteSpace(shopId) ? ResolveFallbackCredentialShopId() : shopId.Trim();
            try
            {
                var raw = await settingsRepository.GetRawEtsyAppCredentialsAsync(lookupShopId, cancellationToken);
                if (string.IsNullOrWhiteSpace(keystring)) keystring = raw.Keystring;
                if (string.IsNullOrWhiteSpace(sharedSecret)) sharedSecret = raw.SharedSecret;
            }
            catch
            {
                // Mağaza ayarları okunamazsa sunucu yapılandırması kullanılır.
            }
        }

        if (string.IsNullOrWhiteSpace(keystring))
            throw new InvalidOperationException("Etsy uygulama kimliği sunucuda yapılandırılmamış. Lütfen sistem yöneticisiyle iletişime geçin.");

        return (keystring, sharedSecret);
    }

    private async Task<EtsyOAuthToken> SendTokenRequestAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException($"Etsy OAuth sunucu hatası (HTTP {(int)response.StatusCode}): {errorBody}");
        }

        var token = await response.Content.ReadFromJsonAsync<EtsyTokenResponse>(cancellationToken);
        if (token is null || string.IsNullOrWhiteSpace(token.AccessToken) || string.IsNullOrWhiteSpace(token.RefreshToken))
            throw new InvalidOperationException("Etsy OAuth yanıtı geçersiz veya eksik token içeriyor.");
        return new EtsyOAuthToken(token.AccessToken, token.RefreshToken, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn), token.TokenType ?? "Bearer");
    }

    internal string ResolveEffectiveScopes()
    {
        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_options.Scopes is not null)
        {
            foreach (var raw in _options.Scopes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                foreach (var token in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (seen.Add(token)) merged.Add(token);
                }
            }
        }

        foreach (var required in EtsyApiOptions.DefaultScopes)
        {
            if (seen.Add(required)) merged.Add(required);
        }

        return string.Join(' ', merged);
    }

    public static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class EtsyTokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = string.Empty;
        [JsonPropertyName("refresh_token")] public string RefreshToken { get; set; } = string.Empty;
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("token_type")] public string? TokenType { get; set; }
    }
}
