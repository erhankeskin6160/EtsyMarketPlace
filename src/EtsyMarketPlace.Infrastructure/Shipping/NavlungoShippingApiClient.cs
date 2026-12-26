namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resmî Navlungo Shipping API v1 (OAuth2 client_credentials — identity[-qa].navlungo.com/connect/token
/// ve api[-qa].navlungo.com/api/shipping/v1/*) tip güvenli HTTP istemcisi.
/// </summary>
public sealed class NavlungoShippingApiClient : INavlungoShippingApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TokenLocks = new(StringComparer.Ordinal);

    private readonly HttpClient _httpClient;
    private readonly INavlungoShippingCredentialRepository _credentialRepository;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<NavlungoShippingApiClient> _logger;

    public NavlungoShippingApiClient(
        HttpClient httpClient,
        INavlungoShippingCredentialRepository credentialRepository,
        IMemoryCache memoryCache,
        ILogger<NavlungoShippingApiClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentialRepository = credentialRepository ?? throw new ArgumentNullException(nameof(credentialRepository));
        _memoryCache = memoryCache ?? throw new ArgumentNullException(nameof(memoryCache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<NavlungoStoreApiResult<NavlungoOAuthTokenResult>> RequestClientCredentialsTokenAsync(
        NavlungoEnvironment environment,
        string clientId,
        string clientSecret,
        string? scope = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Fail(400, "Client ID ve Client Secret zorunludur.", "missing_credentials");

        string tokenUrl = NavlungoShippingApiEndpoints.GetIdentityTokenUrl(environment);
        string effectiveScope = string.IsNullOrWhiteSpace(scope)
            ? NavlungoShippingApiEndpoints.DefaultScope
            : scope.Trim();

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = clientId.Trim(),
                    ["client_secret"] = clientSecret.Trim(),
                    ["scope"] = effectiveScope
                })
            };
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                var (errCode, errMsg) = ParseTokenError(body, resp.StatusCode, environment);
                return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Fail((int)resp.StatusCode, errMsg, errCode);
            }

            var parsed = JsonSerializer.Deserialize<RawTokenResponse>(body, JsonOptions);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.AccessToken))
            {
                return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Fail(502, "Navlungo kimlik sunucusu geçerli bir access_token döndürmedi.", "invalid_token_response");
            }

            int expiresIn = parsed.ExpiresIn > 0 ? parsed.ExpiresIn : 3600;
            return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Ok(new NavlungoOAuthTokenResult
            {
                AccessToken = parsed.AccessToken.Trim(),
                TokenType = string.IsNullOrWhiteSpace(parsed.TokenType) ? "Bearer" : parsed.TokenType.Trim(),
                ExpiresInSeconds = expiresIn,
                AccessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn)
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            string qaHint = environment == NavlungoEnvironment.Qa
                ? " (Not: Navlungo QA test ortamı hafta içi gece ve hafta sonları kapalı olabilir.)"
                : string.Empty;
            return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Fail(
                503,
                $"Navlungo kimlik sunucusuna ({tokenUrl}) ulaşılamadı: {ex.Message}{qaHint}",
                "network_error");
        }
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingRatesResponse>> CreateRatesAsync(
        string userId, NavlungoShippingRatesRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/api/shipping/v1/rates", payload),
            body => JsonSerializer.Deserialize<NavlungoShippingRatesResponse>(body, JsonOptions) ?? new NavlungoShippingRatesResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>> CreateShipmentAsync(
        string userId, NavlungoShippingCreateShipmentRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/api/shipping/v1/shipments", payload),
            body => JsonSerializer.Deserialize<NavlungoShippingCreateShipmentResponse>(body, JsonOptions) ?? new NavlungoShippingCreateShipmentResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>> CreateLabelAsync(
        string userId, long reference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/shipping/v1/shipments/{reference}/labels"),
            body => JsonSerializer.Deserialize<NavlungoShippingCreateLabelResponse>(body, JsonOptions) ?? new NavlungoShippingCreateLabelResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingShipmentDetailResponse>> GetShipmentAsync(
        string userId, long reference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipping/v1/shipments?reference={reference}"),
            body => JsonSerializer.Deserialize<NavlungoShippingShipmentDetailResponse>(body, JsonOptions) ?? new NavlungoShippingShipmentDetailResponse { Reference = reference },
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingTrackingResponse>> GetTrackingAsync(
        string userId, long reference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipping/v1/shipments/{reference}/tracking"),
            body => JsonSerializer.Deserialize<NavlungoShippingTrackingResponse>(body, JsonOptions) ?? new NavlungoShippingTrackingResponse { Reference = reference },
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingUploadDocumentsResponse>> UploadDocumentsAsync(
        string userId, long reference, NavlungoShippingUploadDocumentsRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/api/shipping/v1/shipments/{reference}/documents", payload),
            body => JsonSerializer.Deserialize<NavlungoShippingUploadDocumentsResponse>(body, JsonOptions) ?? new NavlungoShippingUploadDocumentsResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingVoidResponse>> VoidShipmentAsync(
        string userId, long reference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/shipping/v1/shipments/{reference}/void"),
            body => JsonSerializer.Deserialize<NavlungoShippingVoidResponse>(body, JsonOptions) ?? new NavlungoShippingVoidResponse { Reference = reference },
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShippingEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(
        string userId, long reference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipping/v1/shipments/{reference}/etgb/download-url"),
            body => JsonSerializer.Deserialize<NavlungoShippingEtgbDownloadResponse>(body, JsonOptions) ?? new NavlungoShippingEtgbDownloadResponse { Reference = reference },
            ct);
    }

    private async Task<NavlungoStoreApiResult<T>> SendJsonAsync<T>(
        string userId,
        Func<string, HttpRequestMessage> requestFactory,
        Func<string, T> parser,
        CancellationToken ct)
    {
        var (response, body, authErr) = await SendWithClientCredentialsAsync(userId, requestFactory, ct).ConfigureAwait(false);
        if (authErr != null)
            return NavlungoStoreApiResult<T>.Fail(401, authErr, "shipping_auth_error");

        using (response)
        {
            int status = (int)response!.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var (code, msg) = ParseShippingApiError(body, response.StatusCode);
                return NavlungoStoreApiResult<T>.Fail(status, msg, code);
            }

            try
            {
                return NavlungoStoreApiResult<T>.Ok(parser(body), status);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Navlungo Shipping API yanıtı ayrıştırılamadı (HTTP {Status})", status);
                return NavlungoStoreApiResult<T>.Fail(status, $"Navlungo yanıtı okunamadı: {ex.Message}", "parse_error");
            }
        }
    }

    public static (string Code, string Message) ParseShippingApiError(string? body, HttpStatusCode statusCode)
    {
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            return ("rate_limit", "Navlungo Shipping API hız limitine (rate limit) ulaşıldı. Lütfen birkaç saniye bekleyip tekrar deneyin.");
        }

        string? code = null;
        string? type = null;
        string? detail = null;
        string? title = null;
        var fieldDetails = new List<string>();

        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("code", out var cProp) && cProp.ValueKind == JsonValueKind.String)
                    code = cProp.GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(code) && root.TryGetProperty("problemCode", out var pcProp) && pcProp.ValueKind == JsonValueKind.String)
                    code = pcProp.GetString()?.Trim();
                if (root.TryGetProperty("type", out var tProp) && tProp.ValueKind == JsonValueKind.String)
                    type = tProp.GetString()?.Trim();
                if (root.TryGetProperty("detail", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                    detail = dProp.GetString()?.Trim();
                else if (root.TryGetProperty("message", out var mProp) && mProp.ValueKind == JsonValueKind.String)
                    detail = mProp.GetString()?.Trim();
                if (root.TryGetProperty("title", out var tiProp) && tiProp.ValueKind == JsonValueKind.String)
                    title = tiProp.GetString()?.Trim();

                // Resmî Navlungo ProblemDetails.extensions / errors / validationErrors / invalidParams alanlarını oku
                ExtractExtensionFieldErrors(root, "extensions", fieldDetails);
                ExtractExtensionFieldErrors(root, "errors", fieldDetails);
                ExtractExtensionFieldErrors(root, "validationErrors", fieldDetails);
                ExtractExtensionFieldErrors(root, "invalidParams", fieldDetails);
            }
            catch
            {
                // JSON dışı gövde aşağıda güvenli şekilde özetlenir.
            }
        }

        if (statusCode == HttpStatusCode.Unauthorized)
        {
            string combined = $"{type} {code} {title} {detail}";
            if (combined.Contains("InvalidScope", StringComparison.OrdinalIgnoreCase))
            {
                return ("invalid_scope", "Navlungo Shipping API anahtarınızda gerekli scope yetkisi tanımlı değil (Authentication/InvalidScope).");
            }
            if (combined.Contains("InvalidClaim", StringComparison.OrdinalIgnoreCase))
            {
                return ("invalid_claim", "Navlungo Shipping API istemcinizde bu işlem için gerekli yetki (claim, ör. can_create_labels) tanımlı değil (Authentication/InvalidClaim).");
            }
            return ("unauthorized", "Navlungo Shipping API yetkilendirmesi başarısız (HTTP 401): Client ID / Client Secret veya erişim anahtarınızı kontrol edin.");
        }

        string effectiveCode = !string.IsNullOrWhiteSpace(code) ? code! : (!string.IsNullOrWhiteSpace(type) ? type! : $"http_{(int)statusCode}");
        string? friendly = MapKnownShippingErrorCode(effectiveCode);
        if (friendly != null)
            return (effectiveCode, friendly);

        string summary = !string.IsNullOrWhiteSpace(detail)
            ? detail!
            : (!string.IsNullOrWhiteSpace(title) ? title! : string.Empty);

        if (fieldDetails.Count > 0)
        {
            string joinedFields = string.Join(" | ", fieldDetails.Distinct(StringComparer.OrdinalIgnoreCase).Take(6));
            summary = string.IsNullOrWhiteSpace(summary)
                ? $"Alanlar: {joinedFields}"
                : $"{summary} [Alanlar: {joinedFields}]";
        }

        if (summary.Contains("Billing address of the organization cannot be used for a shipment", StringComparison.OrdinalIgnoreCase))
        {
            summary += " — Navlungo organizasyon fatura adresi gönderi için kullanılamaz; lütfen Navlungo ayarlarında fatura adresinden ayrı bir fiziksel gönderici adresi girin.";
        }

        if (string.IsNullOrWhiteSpace(summary) && !string.IsNullOrWhiteSpace(body))
        {
            string normalized = string.Join(" ", body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            summary = normalized.Length > 240 ? normalized[..240] + "..." : normalized;
        }

        return !string.IsNullOrWhiteSpace(summary)
            ? (effectiveCode, $"Navlungo Shipping API hatası (HTTP {(int)statusCode}): {summary}")
            : (effectiveCode, $"Navlungo Shipping API hatası (HTTP {(int)statusCode}).");
    }

    private static void ExtractExtensionFieldErrors(JsonElement root, string propertyName, List<string> target)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(propertyName, out var elem))
            return;

        AppendFieldElement(elem, string.Empty, target, depth: 0);
    }

    private static void AppendFieldElement(JsonElement elem, string prefix, List<string> target, int depth)
    {
        if (depth > 3 || target.Count >= 10) return;

        switch (elem.ValueKind)
        {
            case JsonValueKind.String:
                string? s = elem.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(s))
                    target.Add(string.IsNullOrWhiteSpace(prefix) ? s : $"{prefix}: {s}");
                break;

            case JsonValueKind.Array:
                var scalarItems = new List<string>();
                foreach (var item in elem.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? str = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(str)) scalarItems.Add(str);
                    }
                    else
                    {
                        AppendFieldElement(item, prefix, target, depth + 1);
                    }
                }
                if (scalarItems.Count > 0)
                {
                    string joined = string.Join(", ", scalarItems);
                    target.Add(string.IsNullOrWhiteSpace(prefix) ? joined : $"{prefix}: {joined}");
                }
                break;

            case JsonValueKind.Object:
                foreach (var prop in elem.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "traceId", StringComparison.OrdinalIgnoreCase)) continue;
                    string nextPrefix = string.IsNullOrWhiteSpace(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    AppendFieldElement(prop.Value, nextPrefix, target, depth + 1);
                }
                break;
        }
    }

    private static string? MapKnownShippingErrorCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return code.Trim().ToLowerInvariant() switch
        {
            "record.not.found" => "Navlungo gönderisi bulunamadı veya bu hesaba ait değil (record.not.found).",
            "createshipment.invalidgtipcodesareexist.error" => "Gönderilen HS/GTİP kodu Navlungo tarafından tanınmadı (createshipment.invalidgtipcodesareexist.error).",
            "producterrors.merchantproductidentifierrequiredforeuropeanunion.error" => "AB gönderilerinde (<= 150 EUR) satıcı ürün tanımlayıcısı (merchantProductIdentifier) zorunludur.",
            "producterrors.nonstandardisedmanufacturerproductidentifierrequiredforeuropeanunion.error" => "AB gönderilerinde (<= 150 EUR) üretici ürün tanımlayıcısı (nonStandardisedManufacturerProductIdentifier) zorunludur.",
            "producterrors.productidentifiertoolong.error" => "Ürün tanımlayıcısı (PID) 100 karakteri aşamaz.",
            "shipment.fromanddestinationcountrycannotbesame.error" => "Gönderici ve alıcı ülkesi aynı olamaz (can_create_domestic_shipments yetkisi gerekli).",
            "shipment.ddpisrequiredbutnotselected.error" => "Bu teklif için DDP ek hizmeti zorunludur.",
            "shipment.customstaxdutyisrequiredbutnotselected.error" => "Bu teklif için gümrük vergisi (customs-tax-duty) ek hizmeti zorunludur.",
            "rateselectionfailed.error" => "Seçilen teklif (searchId / rateId) uyuşmuyor veya süresi dolmuş; yeni teklif alın.",
            "shipmentalreadyinwarehouse.error" => "Gönderi depoya ulaştığı için iptal edilemez.",
            "shipment.shipmentalreadycancelled.error" => "Gönderi zaten iptal edilmiş.",
            "notpublicapishipment.error" => "Bu gönderi Shipping API üzerinden oluşturulmadığı için iptal edilemez.",
            "shipmentnotdelivered.error" => "Gönderi henüz teslim edilmediği için ETGB alınamıyor.",
            "etgbdocumentnotfound.error" => "ETGB belgesi henüz oluşmadı, lütfen daha sonra tekrar deneyin.",
            "trackingnotfound.error" => "Takip numarası henüz atanmadı, kısa süre sonra tekrar deneyin.",
            _ => null
        };
    }

    private async Task<(HttpResponseMessage? Response, string Body, string? AuthError)> SendWithClientCredentialsAsync(
        string userId,
        Func<string, HttpRequestMessage> requestFactory,
        CancellationToken ct)
    {
        var creds = await _credentialRepository.GetByUserIdAsync(userId, ct).ConfigureAwait(false);
        if (creds is null || !creds.HasCredentials)
            return (null, string.Empty, "Navlungo Shipping API (Client ID / Client Secret) kimlik bilgileri kayıtlı değil.");

        var (token, err) = await GetOrRefreshCachedTokenAsync(creds, forceRefresh: false, ct).ConfigureAwait(false);
        if (token is null)
            return (null, string.Empty, err ?? "Navlungo erişim anahtarı alınamadı.");

        string baseUrl = NavlungoShippingApiEndpoints.GetApiBaseUrl(creds.Environment);
        var response = await SendOnceAsync(requestFactory(baseUrl), token, ct).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            var (refreshedToken, retryErr) = await GetOrRefreshCachedTokenAsync(creds, forceRefresh: true, ct).ConfigureAwait(false);
            if (refreshedToken is null)
                return (null, string.Empty, retryErr ?? "Navlungo token yenilenemedi.");

            response = await SendOnceAsync(requestFactory(baseUrl), refreshedToken, ct).ConfigureAwait(false);
        }

        string body = response.Content != null
            ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)
            : string.Empty;

        return (response, body, null);
    }

    private async Task<(string? Token, string? Error)> GetOrRefreshCachedTokenAsync(
        NavlungoShippingCredentialsState creds,
        bool forceRefresh,
        CancellationToken ct)
    {
        string cacheKey = $"navlungo_shipping_tok:{creds.Environment}:{creds.ClientId}";
        if (!forceRefresh && _memoryCache.TryGetValue(cacheKey, out string? cached) && !string.IsNullOrWhiteSpace(cached))
            return (cached, null);

        var sem = TokenLocks.GetOrAdd(cacheKey, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _memoryCache.TryGetValue(cacheKey, out cached) && !string.IsNullOrWhiteSpace(cached))
                return (cached, null);

            if (forceRefresh)
                _memoryCache.Remove(cacheKey);

            var tokenRes = await RequestClientCredentialsTokenAsync(
                creds.Environment, creds.ClientId, creds.ClientSecret, null, ct).ConfigureAwait(false);

            if (!tokenRes.IsSuccess || tokenRes.Data is null || string.IsNullOrWhiteSpace(tokenRes.Data.AccessToken))
                return (null, tokenRes.ErrorMessage);

            int ttlSec = Math.Max(60, tokenRes.Data.ExpiresInSeconds - 120);
            _memoryCache.Set(cacheKey, tokenRes.Data.AccessToken, TimeSpan.FromSeconds(ttlSec));
            return (tokenRes.Data.AccessToken, null);
        }
        finally
        {
            sem.Release();
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpRequestMessage request, string accessToken, CancellationToken ct)
    {
        using (request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (!request.Headers.Accept.Any(a => a.MediaType == "application/json"))
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        }
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, string jsonBody) => new(method, url)
    {
        Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
    };

    public static (string Code, string Message) ParseTokenError(string? body, HttpStatusCode statusCode, NavlungoEnvironment env)
    {
        string envName = NavlungoEnvironmentHelper.ToStorageString(env);
        string qaNote = env == NavlungoEnvironment.Qa
            ? " (QA test ortamı hafta içi gece ve hafta sonları kapalı olabilir.)"
            : string.Empty;

        string? oauthErr = null;
        string? detail = null;
        string? title = null;

        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("extensions", out var ext) &&
                    ext.ValueKind == JsonValueKind.Object &&
                    ext.TryGetProperty("exceptionDetails", out var details) &&
                    details.ValueKind == JsonValueKind.Object)
                {
                    if (details.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String)
                        oauthErr = errProp.GetString()?.Trim();
                    if (details.TryGetProperty("error_description", out var descProp) && descProp.ValueKind == JsonValueKind.String)
                        detail = descProp.GetString()?.Trim();
                    else if (details.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                        detail = msgProp.GetString()?.Trim();
                }

                if (string.IsNullOrWhiteSpace(oauthErr) &&
                    root.TryGetProperty("error", out var directErr) &&
                    directErr.ValueKind == JsonValueKind.String)
                {
                    oauthErr = directErr.GetString()?.Trim();
                }

                if (string.IsNullOrWhiteSpace(detail))
                {
                    if (root.TryGetProperty("error_description", out var directDesc) && directDesc.ValueKind == JsonValueKind.String)
                        detail = directDesc.GetString()?.Trim();
                    else if (root.TryGetProperty("detail", out var detailProp) && detailProp.ValueKind == JsonValueKind.String)
                        detail = detailProp.GetString()?.Trim();
                }

                if (root.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                    title = titleProp.GetString()?.Trim();

                if (string.Equals(oauthErr, "invalid_client", StringComparison.OrdinalIgnoreCase))
                {
                    return ("invalid_client", $"Navlungo {envName} kimlik doğrulaması reddedildi (invalid_client): Client ID veya Client Secret hatalı ya da farklı ortam ({envName}) seçilmiş olabilir.");
                }
                if (string.Equals(oauthErr, "invalid_scope", StringComparison.OrdinalIgnoreCase))
                {
                    return ("invalid_scope", "Navlungo API anahtarında istenen Shipping API scope yetkileri tanımlı değil (invalid_scope).");
                }
            }
            catch
            {
                // JSON dışı yanıt gövdesi aşağıda güvenli şekilde kısaltılarak eklenecek.
            }
        }

        string safeCode = !string.IsNullOrWhiteSpace(oauthErr) ? oauthErr! : $"http_{(int)statusCode}";
        string summary = !string.IsNullOrWhiteSpace(detail)
            ? detail!
            : (!string.IsNullOrWhiteSpace(title) ? title! : string.Empty);

        if (string.IsNullOrWhiteSpace(summary) && !string.IsNullOrWhiteSpace(body))
        {
            string normalized = string.Join(" ", body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (normalized.Length > 240)
                normalized = normalized[..240] + "...";
            summary = normalized;
        }

        if (!string.IsNullOrWhiteSpace(oauthErr) && !string.IsNullOrWhiteSpace(summary))
        {
            return (safeCode, $"Navlungo {envName} token isteği başarısız oldu (HTTP {(int)statusCode}, {oauthErr}): {summary}{qaNote}");
        }
        if (!string.IsNullOrWhiteSpace(oauthErr))
        {
            return (safeCode, $"Navlungo {envName} token isteği başarısız oldu (HTTP {(int)statusCode}, {oauthErr}).{qaNote}");
        }
        if (!string.IsNullOrWhiteSpace(summary))
        {
            return (safeCode, $"Navlungo {envName} token isteği başarısız oldu (HTTP {(int)statusCode}): {summary}{qaNote}");
        }

        return (safeCode, $"Navlungo {envName} token isteği başarısız oldu (HTTP {(int)statusCode}).{qaNote}");
    }

    private sealed class RawTokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = string.Empty;
        [JsonPropertyName("token_type")] public string? TokenType { get; set; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
        [JsonPropertyName("scope")] public string? Scope { get; set; }
    }
}
