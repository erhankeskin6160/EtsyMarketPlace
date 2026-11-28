namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resmî Navlungo Store API OAuth2 (Authorization Code + Standart Base64 PKCE + Otomatik Refresh Token) servisi.
/// Her kullanıcı için ayrı SemaphoreSlim kilidi ile eşzamanlı token yenileme yarış durumlarını önler.
/// </summary>
public sealed class NavlungoOAuthService : INavlungoOAuthService
{
    private const string PkceCacheKeyPrefix = "navlungo_oauth_pkce:";
    private static readonly TimeSpan PkceStateTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ProactiveRefreshWindow = TimeSpan.FromMinutes(2);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> UserRefreshLocks = new(StringComparer.Ordinal);

    private readonly HttpClient _httpClient;
    private readonly INavlungoAppConfigService _appConfigService;
    private readonly INavlungoConnectionRepository _connectionRepository;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<NavlungoOAuthService> _logger;

    private sealed record PendingPkceSession(
        string UserId,
        string CodeVerifier,
        NavlungoEnvironment Environment,
        string FrontendReturnUrl,
        DateTime CreatedAtUtc);

    public NavlungoOAuthService(
        HttpClient httpClient,
        INavlungoAppConfigService appConfigService,
        INavlungoConnectionRepository connectionRepository,
        IMemoryCache memoryCache,
        ILogger<NavlungoOAuthService> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _appConfigService = appConfigService ?? throw new ArgumentNullException(nameof(appConfigService));
        _connectionRepository = connectionRepository ?? throw new ArgumentNullException(nameof(connectionRepository));
        _memoryCache = memoryCache ?? throw new ArgumentNullException(nameof(memoryCache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<NavlungoConnectUrlResult> CreateConnectUrlAsync(
        string userId,
        string? returnUrl = null,
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new ArgumentException("Kullanıcı kimliği boş olamaz.", nameof(userId));

        var cfg = await _appConfigService.GetEffectiveConfigAsync(requestOrigin, ct).ConfigureAwait(false);
        if (!cfg.IsConfigured)
        {
            throw new InvalidOperationException(
                "Resmî Navlungo Store API uygulama anahtarları (Client ID / Client Secret) henüz yapılandırılmamış. " +
                "Lütfen Yönetici (Admin) Paneli → Navlungo Store API Ayarları bölümünden veya appsettings.Local.json dosyasından kaydedin.");
        }

        string codeVerifier = NavlungoPkceGenerator.GenerateCodeVerifier(64);
        string codeChallenge = NavlungoPkceGenerator.ComputeCodeChallenge(codeVerifier);
        string state = NavlungoPkceGenerator.GenerateState(32);

        string safeReturnUrl = NormalizeReturnUrl(returnUrl, cfg.FrontendReturnUrl);
        var pending = new PendingPkceSession(
            userId.Trim(),
            codeVerifier,
            cfg.Environment,
            safeReturnUrl,
            DateTime.UtcNow);

        _memoryCache.Set(PkceCacheKeyPrefix + state, pending, PkceStateTtl);

        string authorizeUrl = NavlungoPkceGenerator.BuildAuthorizeUrl(
            cfg.Environment,
            cfg.ClientId,
            codeChallenge,
            state);

        return new NavlungoConnectUrlResult(authorizeUrl, state, cfg.CallbackUrl, cfg.EnvironmentName);
    }

    public async Task<NavlungoOAuthCallbackResult> CompleteCallbackAsync(
        string code,
        string state,
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        var cfg = await _appConfigService.GetEffectiveConfigAsync(requestOrigin, ct).ConfigureAwait(false);
        string fallbackReturn = NormalizeReturnUrl(null, cfg.FrontendReturnUrl);

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
        {
            return new NavlungoOAuthCallbackResult(
                false, string.Empty, cfg.EnvironmentName, NavlungoConnectionStatuses.Disconnected,
                null, null, 0, fallbackReturn, "Yetkilendirme kodu (code) veya güvenlik anahtarı (state) eksik.");
        }

        string cacheKey = PkceCacheKeyPrefix + state.Trim();
        if (!_memoryCache.TryGetValue(cacheKey, out PendingPkceSession? pending) || pending is null)
        {
            return new NavlungoOAuthCallbackResult(
                false, string.Empty, cfg.EnvironmentName, NavlungoConnectionStatuses.Disconnected,
                null, null, 0, fallbackReturn, "Navlungo OAuth güvenlik oturumu (state) geçersiz veya süresi dolmuş. Lütfen tekrar 'Navlungo ile Bağlan'a tıklayın.");
        }

        // Tek kullanımlık state (CSRF / replay koruması)
        _memoryCache.Remove(cacheKey);

        try
        {
            var token = await ExchangeCodeAsync(code.Trim(), pending.CodeVerifier, requestOrigin, ct).ConfigureAwait(false);

            // Mevcut mağazaları anında keşfet (GET /stores/v1)
            string discoveredStoreId = string.Empty;
            string discoveredStoreName = string.Empty;
            int discoveredCount = 0;

            try
            {
                var stores = await FetchStoresWithTokenAsync(pending.Environment, token.AccessToken, ct).ConfigureAwait(false);
                discoveredCount = stores.Count;
                var first = stores.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.StoreId));
                if (first != null)
                {
                    discoveredStoreId = first.StoreId.Trim();
                    discoveredStoreName = string.IsNullOrWhiteSpace(first.Name) ? discoveredStoreId : first.Name.Trim();
                }
            }
            catch (Exception storeEx)
            {
                _logger.LogWarning(storeEx, "Navlungo OAuth callback sonrası mağaza keşfi başarısız oldu (kullanıcı daha sonra oluşturabilir).");
            }

            string status = string.IsNullOrWhiteSpace(discoveredStoreId)
                ? NavlungoConnectionStatuses.NeedsStoreSetup
                : NavlungoConnectionStatuses.Connected;

            var existing = await _connectionRepository.GetByUserIdAsync(pending.UserId, ct).ConfigureAwait(false);
            string preservedIoss = existing != null && existing.Environment == pending.Environment
                ? existing.IossNumber
                : string.Empty;

            var stateModel = new NavlungoUserConnectionState
            {
                UserId = pending.UserId,
                Environment = pending.Environment,
                AccessToken = token.AccessToken,
                RefreshToken = token.RefreshToken,
                AccessTokenExpiresAtUtc = token.AccessTokenExpiresAtUtc,
                StoreId = discoveredStoreId,
                StoreName = discoveredStoreName,
                IossNumber = preservedIoss,
                ConnectionStatus = status,
                LastError = null,
                ConnectedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };

            await _connectionRepository.SaveAsync(stateModel, ct).ConfigureAwait(false);
            _logger.LogInformation(
                "Navlungo Store API OAuth2 bağlantısı tamamlandı (Env: {Env}, Status: {Status}, Stores: {Count})",
                pending.Environment, status, discoveredCount);

            return new NavlungoOAuthCallbackResult(
                true,
                pending.UserId,
                NavlungoEnvironmentHelper.ToStorageString(pending.Environment),
                status,
                string.IsNullOrWhiteSpace(discoveredStoreId) ? null : discoveredStoreId,
                string.IsNullOrWhiteSpace(discoveredStoreName) ? null : discoveredStoreName,
                discoveredCount,
                pending.FrontendReturnUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Navlungo OAuth2 kod takası başarısız: {Message}", ex.Message);
            return new NavlungoOAuthCallbackResult(
                false,
                pending.UserId,
                NavlungoEnvironmentHelper.ToStorageString(pending.Environment),
                NavlungoConnectionStatuses.ReauthRequired,
                null,
                null,
                0,
                pending.FrontendReturnUrl,
                ex.Message);
        }
    }

    public async Task<NavlungoOAuthTokenResult> ExchangeCodeAsync(
        string code,
        string codeVerifier,
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        var cfg = await _appConfigService.GetEffectiveConfigAsync(requestOrigin, ct).ConfigureAwait(false);
        if (!cfg.IsConfigured)
            throw new InvalidOperationException("Navlungo Store API ClientId/ClientSecret yapılandırılmamış.");

        var form = new Dictionary<string, string>
        {
            ["client_id"] = cfg.ClientId,
            ["client_secret"] = cfg.ClientSecret,
            ["grant_type"] = "authorization_code",
            ["code"] = code.Trim(),
            ["code_verifier"] = codeVerifier.Trim(),
            ["scope"] = string.IsNullOrWhiteSpace(cfg.Scope) ? "openid offline_access" : cfg.Scope.Trim()
        };

        return await SendTokenRequestAsync(cfg.TokenUrl, form, ct).ConfigureAwait(false);
    }

    public async Task<NavlungoOAuthTokenResult> RefreshTokenAsync(
        string refreshToken,
        string? requestOrigin = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("Navlungo refresh_token bulunamadı. Lütfen yeniden bağlanın.");

        var cfg = await _appConfigService.GetEffectiveConfigAsync(requestOrigin, ct).ConfigureAwait(false);
        if (!cfg.IsConfigured)
            throw new InvalidOperationException("Navlungo Store API ClientId/ClientSecret yapılandırılmamış.");

        var form = new Dictionary<string, string>
        {
            ["client_id"] = cfg.ClientId,
            ["client_secret"] = cfg.ClientSecret,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken.Trim()
        };

        return await SendTokenRequestAsync(cfg.TokenUrl, form, ct).ConfigureAwait(false);
    }

    public async Task<NavlungoUserConnectionState> EnsureValidAccessTokenAsync(
        string userId,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new InvalidOperationException("Kullanıcı kimliği çözümlenemedi.");

        string uid = userId.Trim();
        var cfg = await _appConfigService.GetEffectiveConfigAsync(null, ct).ConfigureAwait(false);
        var conn = await _connectionRepository.GetByUserIdAsync(uid, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Navlungo Store API bağlantısı bulunamadı. Lütfen 'Navlungo ile Bağlan' ile bağlanın.");

        if (conn.Environment != cfg.Environment)
        {
            throw new InvalidOperationException(
                $"Navlungo bağlantınız '{conn.Environment}' ortamına ait, ancak sistem şu an '{cfg.EnvironmentName}' ortamında çalışıyor. Lütfen yeniden bağlanın.");
        }

        if (!forceRefresh &&
            !string.IsNullOrWhiteSpace(conn.AccessToken) &&
            conn.AccessTokenExpiresAtUtc > DateTime.UtcNow.Add(ProactiveRefreshWindow))
        {
            return conn;
        }

        var userLock = UserRefreshLocks.GetOrAdd(uid, _ => new SemaphoreSlim(1, 1));
        await userLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Double-check locking: başka bir paralel istek az önce yenilemiş olabilir.
            conn = await _connectionRepository.GetByUserIdAsync(uid, ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Navlungo Store API bağlantısı bulunamadı.");

            if (!forceRefresh &&
                !string.IsNullOrWhiteSpace(conn.AccessToken) &&
                conn.AccessTokenExpiresAtUtc > DateTime.UtcNow.Add(ProactiveRefreshWindow))
            {
                return conn;
            }

            if (string.IsNullOrWhiteSpace(conn.RefreshToken))
            {
                await _connectionRepository.MarkReauthRequiredAsync(uid, "Refresh token bulunamadı; yeniden yetkilendirme gerekli.", ct).ConfigureAwait(false);
                throw new InvalidOperationException("Navlungo oturumunu otomatik yenilemek için refresh_token bulunamadı. Lütfen yeniden bağlanın.");
            }

            try
            {
                var refreshed = await RefreshTokenAsync(conn.RefreshToken, null, ct).ConfigureAwait(false);
                conn.AccessToken = refreshed.AccessToken;
                // Navlungo refresh yanıtında yeni refresh_token dönmezse mevcut geçerli refresh_token korunur.
                if (!string.IsNullOrWhiteSpace(refreshed.RefreshToken))
                {
                    conn.RefreshToken = refreshed.RefreshToken;
                }
                conn.AccessTokenExpiresAtUtc = refreshed.AccessTokenExpiresAtUtc;
                conn.ConnectionStatus = string.IsNullOrWhiteSpace(conn.StoreId)
                    ? NavlungoConnectionStatuses.NeedsStoreSetup
                    : NavlungoConnectionStatuses.Connected;
                conn.LastError = null;
                conn.UpdatedAtUtc = DateTime.UtcNow;

                await _connectionRepository.SaveAsync(conn, ct).ConfigureAwait(false);
                return conn;
            }
            catch (NavlungoOAuthHttpException oauthEx) when (oauthEx.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                await _connectionRepository.MarkReauthRequiredAsync(uid, oauthEx.Message, ct).ConfigureAwait(false);
                throw new InvalidOperationException($"Navlungo yetkisi geçersizleşmiş ({oauthEx.Message}). Lütfen 'Navlungo ile Bağlan' ile tekrar onay verin.", oauthEx);
            }
        }
        finally
        {
            userLock.Release();
        }
    }

    private async Task<NavlungoOAuthTokenResult> SendTokenRequestAsync(
        string tokenUrl,
        Dictionary<string, string> formFields,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
        {
            Content = new FormUrlEncodedContent(formFields)
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string summary = ExtractOAuthErrorSummary(body, response.StatusCode);
            throw new NavlungoOAuthHttpException(response.StatusCode, summary);
        }

        var parsed = JsonSerializer.Deserialize<NavlungoRawTokenResponse>(body, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        if (parsed is null || string.IsNullOrWhiteSpace(parsed.AccessToken))
        {
            throw new InvalidOperationException("Navlungo OAuth yanıtı geçerli bir access_token içermiyor.");
        }

        int expiresIn = parsed.ExpiresIn > 0 ? parsed.ExpiresIn : 3600;
        return new NavlungoOAuthTokenResult
        {
            AccessToken = parsed.AccessToken.Trim(),
            RefreshToken = parsed.RefreshToken?.Trim() ?? string.Empty,
            TokenType = string.IsNullOrWhiteSpace(parsed.TokenType) ? "Bearer" : parsed.TokenType.Trim(),
            ExpiresInSeconds = expiresIn,
            AccessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn),
            IdToken = parsed.IdToken
        };
    }

    private async Task<IReadOnlyList<NavlungoStoreDto>> FetchStoresWithTokenAsync(
        NavlungoEnvironment env,
        string accessToken,
        CancellationToken ct)
    {
        string url = $"{NavlungoEnvironmentHelper.GetApiBaseUrl(env)}/stores/v1";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return Array.Empty<NavlungoStoreDto>();

        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("stores", out var storesEl) && storesEl.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<NavlungoStoreDto>>(storesEl.GetRawText(), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<NavlungoStoreDto>();
        }
        return Array.Empty<NavlungoStoreDto>();
    }

    public static string ExtractOAuthErrorSummary(string? rawBody, HttpStatusCode statusCode)
    {
        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawBody);
                var root = doc.RootElement;
                string? desc = TryGetString(root, "error_description")
                    ?? TryGetString(root, "detail")
                    ?? TryGetString(root, "message")
                    ?? TryGetString(root, "title");
                string? err = TryGetString(root, "error") ?? TryGetString(root, "code");

                if (!string.IsNullOrWhiteSpace(desc) && !string.IsNullOrWhiteSpace(err))
                    return $"{err}: {desc}";
                if (!string.IsNullOrWhiteSpace(desc))
                    return desc;
                if (!string.IsNullOrWhiteSpace(err))
                    return err;
            }
            catch
            {
                // JSON değilse ham metnin kısa bölümünü kullan
            }
        }
        return $"Navlungo OAuth sunucusu HTTP {(int)statusCode} döndürdü.";
    }

    private static string? TryGetString(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(prop, out var v) &&
            v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        return null;
    }

    private static string NormalizeReturnUrl(string? candidate, string fallback)
    {
        string raw = string.IsNullOrWhiteSpace(candidate) ? fallback : candidate.Trim();
        // Open-redirect koruması: yalnızca uygulama içi göreceli rotalara izin ver.
        if (raw.StartsWith('/') && !raw.StartsWith("//", StringComparison.Ordinal))
            return raw;
        return "/orders";
    }

    private sealed class NavlungoRawTokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = string.Empty;
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
        [JsonPropertyName("token_type")] public string? TokenType { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("id_token")] public string? IdToken { get; set; }
    }

    private sealed class NavlungoOAuthHttpException(HttpStatusCode statusCode, string message) : Exception(message)
    {
        public HttpStatusCode StatusCode { get; } = statusCode;
    }
}
