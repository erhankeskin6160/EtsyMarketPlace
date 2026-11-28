namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resmî Navlungo Store API (api.navlungo.com / api-qa.navlungo.com) tip güvenli HTTP istemcisi.
/// - Otomatik proaktif + 401 tek-seferlik refresh_token yenileme
/// - QA/Production kesin ortam izolasyonu
/// - Standart hata (ProblemDetails &amp; Shipment Error) ayrıştırma ve token gizli loglama
/// </summary>
public sealed class NavlungoStoreApiClient : INavlungoStoreApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;
    private readonly INavlungoOAuthService _oauthService;
    private readonly ILogger<NavlungoStoreApiClient> _logger;
    private readonly int[] _labelRetryDelaysMs;

    public NavlungoStoreApiClient(
        HttpClient httpClient,
        INavlungoOAuthService oauthService,
        ILogger<NavlungoStoreApiClient> logger,
        int[]? labelRetryDelaysMs = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _oauthService = oauthService ?? throw new ArgumentNullException(nameof(oauthService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _labelRetryDelaysMs = labelRetryDelaysMs ?? new[] { 900, 1800 };
    }

    public async Task<NavlungoStoreApiResult<IReadOnlyList<NavlungoStoreDto>>> GetStoresAsync(
        string userId, CancellationToken ct = default)
    {
        return await SendJsonAsync<IReadOnlyList<NavlungoStoreDto>>(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/stores/v1"),
            body =>
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("stores", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    return (IReadOnlyList<NavlungoStoreDto>)(JsonSerializer.Deserialize<List<NavlungoStoreDto>>(arr.GetRawText(), JsonOptions) ?? new List<NavlungoStoreDto>());
                }
                return Array.Empty<NavlungoStoreDto>();
            },
            ct).ConfigureAwait(false);
    }

    public Task<NavlungoStoreApiResult<NavlungoCreateStoreResponse>> CreateStoreAsync(
        string userId, NavlungoCreateStoreRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/stores/v1", payload),
            body => JsonSerializer.Deserialize<NavlungoCreateStoreResponse>(body, JsonOptions) ?? new NavlungoCreateStoreResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<bool>> UpdateStoreAddressAsync(
        string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(new { address }, JsonOptions);
        return SendNoContentAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Put, $"{baseUrl}/stores/v1/{Uri.EscapeDataString(storeId)}/storeAddress", payload),
            ct);
    }

    public Task<NavlungoStoreApiResult<bool>> UpdateInvoiceAddressAsync(
        string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(new { address }, JsonOptions);
        return SendNoContentAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Put, $"{baseUrl}/stores/v1/{Uri.EscapeDataString(storeId)}/invoiceAddress", payload),
            ct);
    }

    public Task<NavlungoStoreApiResult<bool>> SetStoreIossAsync(
        string userId, string storeId, string iossNumber, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(new { iossNumber = iossNumber.Trim().ToUpperInvariant() }, JsonOptions);
        return SendNoContentAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/stores/v2/{Uri.EscapeDataString(storeId)}/ioss", payload),
            ct);
    }

    public Task<NavlungoStoreApiResult<bool>> DeleteStoreIossAsync(
        string userId, string storeId, CancellationToken ct = default)
    {
        return SendNoContentAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Delete, $"{baseUrl}/stores/v2/{Uri.EscapeDataString(storeId)}/ioss"),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>> CreateOrderQuoteAsync(
        string userId, string storeId, NavlungoCreateOrderQuoteRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}/stores/v2/{Uri.EscapeDataString(storeId)}/orders", payload),
            body => JsonSerializer.Deserialize<NavlungoCreateOrderQuoteResponse>(body, JsonOptions) ?? new NavlungoCreateOrderQuoteResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoShipOrderResponse>> ShipStoreOrderAsync(
        string userId, string storeId, string orderReference, NavlungoShipOrderRequest request, CancellationToken ct = default)
    {
        string payload = JsonSerializer.Serialize(request, JsonOptions);
        string path = $"/stores/v2/{Uri.EscapeDataString(storeId)}/orders/{Uri.EscapeDataString(orderReference)}/ship";
        return SendJsonAsync(
            userId,
            baseUrl => CreateJsonRequest(HttpMethod.Post, $"{baseUrl}{path}", payload),
            body => JsonSerializer.Deserialize<NavlungoShipOrderResponse>(body, JsonOptions) ?? new NavlungoShipOrderResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoCreateLabelResponse>> CreateLabelAsync(
        string userId, Guid shipmentId, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/shipments/v1/{shipmentId}/label"),
            body => string.IsNullOrWhiteSpace(body)
                ? new NavlungoCreateLabelResponse()
                : (JsonSerializer.Deserialize<NavlungoCreateLabelResponse>(body, JsonOptions) ?? new NavlungoCreateLabelResponse()),
            ct);
    }

    public async Task<NavlungoStoreApiResult<NavlungoGetLabelResponse>> GetLabelAsync(
        string userId, Guid shipmentId, CancellationToken ct = default)
    {
        NavlungoStoreApiResult<NavlungoGetLabelResponse> lastResult =
            NavlungoStoreApiResult<NavlungoGetLabelResponse>.Fail(404, "Etiket henüz hazır değil.");

        for (int attempt = 0; attempt <= _labelRetryDelaysMs.Length; attempt++)
        {
            lastResult = await SendJsonAsync(
                userId,
                baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipments/v1/{shipmentId}/label"),
                body => JsonSerializer.Deserialize<NavlungoGetLabelResponse>(body, JsonOptions) ?? new NavlungoGetLabelResponse(),
                ct).ConfigureAwait(false);

            if (lastResult.IsSuccess && !string.IsNullOrWhiteSpace(lastResult.Data?.LabelUrl))
                return lastResult;

            if (attempt < _labelRetryDelaysMs.Length && lastResult.StatusCode is 404 or 400 or 202)
            {
                int delay = _labelRetryDelaysMs[attempt];
                if (delay > 0)
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                continue;
            }

            break;
        }

        return lastResult;
    }

    public Task<NavlungoStoreApiResult<NavlungoShipmentDetailResponse>> GetShipmentDetailAsync(
        string userId, string shipmentReference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipments/v1/{Uri.EscapeDataString(shipmentReference)}"),
            ParseShipmentDetail,
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoTrackingResponse>> GetOrderTrackingAsync(
        string userId, string storeId, string orderReference, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(
                HttpMethod.Get,
                $"{baseUrl}/stores/v1/{Uri.EscapeDataString(storeId)}/ordertracking?orderReference={Uri.EscapeDataString(orderReference)}"),
            body => JsonSerializer.Deserialize<NavlungoTrackingResponse>(body, JsonOptions) ?? new NavlungoTrackingResponse(),
            ct);
    }

    public Task<NavlungoStoreApiResult<NavlungoEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(
        string userId, Guid shipmentId, CancellationToken ct = default)
    {
        return SendJsonAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/shipments/v1/{shipmentId}/etgb/download-url"),
            body =>
            {
                using var doc = JsonDocument.Parse(body);
                string url = TryGetString(doc.RootElement, "downloadUrl")
                    ?? TryGetString(doc.RootElement, "url")
                    ?? TryGetString(doc.RootElement, "etgbUrl")
                    ?? string.Empty;
                return new NavlungoEtgbDownloadResponse { DownloadUrl = url };
            },
            ct);
    }

    public Task<NavlungoStoreApiResult<bool>> VoidShipmentAsync(
        string userId, Guid shipmentId, CancellationToken ct = default)
    {
        return SendNoContentAsync(
            userId,
            baseUrl => new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/shipments/v1/{shipmentId}/void"),
            ct);
    }

    private async Task<NavlungoStoreApiResult<T>> SendJsonAsync<T>(
        string userId,
        Func<string, HttpRequestMessage> requestFactory,
        Func<string, T> parser,
        CancellationToken ct)
    {
        var (response, body, authError) = await SendWithAutoRefreshAsync(userId, requestFactory, ct).ConfigureAwait(false);
        if (authError != null)
            return NavlungoStoreApiResult<T>.Fail(401, authError, "oauth.auth_error");

        using (response)
        {
            int status = (int)response!.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var (code, msg) = ParseApiError(body, response.StatusCode);
                return NavlungoStoreApiResult<T>.Fail(status, msg, code);
            }

            try
            {
                var parsed = parser(body);
                return NavlungoStoreApiResult<T>.Ok(parsed, status);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Navlungo Store API yanıtı ayrıştırılamadı (HTTP {Status})", status);
                return NavlungoStoreApiResult<T>.Fail(status, $"Navlungo yanıtı okunamadı: {ex.Message}", "parse.error");
            }
        }
    }

    private async Task<NavlungoStoreApiResult<bool>> SendNoContentAsync(
        string userId,
        Func<string, HttpRequestMessage> requestFactory,
        CancellationToken ct)
    {
        var (response, body, authError) = await SendWithAutoRefreshAsync(userId, requestFactory, ct).ConfigureAwait(false);
        if (authError != null)
            return NavlungoStoreApiResult<bool>.Fail(401, authError, "oauth.auth_error");

        using (response)
        {
            int status = (int)response!.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var (code, msg) = ParseApiError(body, response.StatusCode);
                return NavlungoStoreApiResult<bool>.Fail(status, msg, code);
            }

            return NavlungoStoreApiResult<bool>.Ok(true, status);
        }
    }

    private async Task<(HttpResponseMessage? Response, string Body, string? AuthError)> SendWithAutoRefreshAsync(
        string userId,
        Func<string, HttpRequestMessage> requestFactory,
        CancellationToken ct)
    {
        NavlungoUserConnectionState conn;
        try
        {
            conn = await _oauthService.EnsureValidAccessTokenAsync(userId, forceRefresh: false, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return (null, string.Empty, ex.Message);
        }

        string baseUrl = NavlungoEnvironmentHelper.GetApiBaseUrl(conn.Environment);
        var response = await SendOnceAsync(requestFactory(baseUrl), conn.AccessToken, ct).ConfigureAwait(false);

        // 401 aldıysak ve refresh_token varsa, en fazla 1 kez force-refresh yapıp isteği tekrarla.
        if (response.StatusCode == HttpStatusCode.Unauthorized && conn.HasRefreshToken)
        {
            response.Dispose();
            try
            {
                conn = await _oauthService.EnsureValidAccessTokenAsync(userId, forceRefresh: true, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return (null, string.Empty, ex.Message);
            }

            baseUrl = NavlungoEnvironmentHelper.GetApiBaseUrl(conn.Environment);
            response = await SendOnceAsync(requestFactory(baseUrl), conn.AccessToken, ct).ConfigureAwait(false);
        }

        string body = response.Content != null
            ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)
            : string.Empty;

        return (response, body, null);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpRequestMessage request,
        string accessToken,
        CancellationToken ct)
    {
        using (request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (!request.Headers.Accept.Any(a => a.MediaType == "application/json"))
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            }
            return await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        }
    }

    private static HttpRequestMessage CreateJsonRequest(HttpMethod method, string url, string jsonBody)
    {
        return new HttpRequestMessage(method, url)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };
    }

    public static (string Code, string Message) ParseApiError(string? body, HttpStatusCode statusCode)
    {
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            return ("rate_limit", "Navlungo API hız limitine (rate limit) ulaşıldı. Lütfen birkaç saniye bekleyip tekrar deneyin.");
        }

        if (statusCode == HttpStatusCode.Unauthorized)
        {
            return ("unauthorized", "Navlungo OAuth yetkilendirmesi geçersiz veya süresi dolmuş (HTTP 401). Lütfen 'Navlungo ile Bağlan' ile tekrar onay verin.");
        }

        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                string code = TryGetString(root, "problemCode")
                    ?? TryGetString(root, "code")
                    ?? TryGetString(root, "type")
                    ?? string.Empty;

                // Void / Shipment bilinen hata kodları için anlaşılır Türkçe mesajlar
                string? knownFriendly = MapKnownNavlungoErrorCode(code);
                if (knownFriendly != null)
                    return (code, knownFriendly);

                var parts = new List<string>();
                string? detail = TryGetString(root, "detail") ?? TryGetString(root, "message");
                string? title = TryGetString(root, "title");
                if (!string.IsNullOrWhiteSpace(detail)) parts.Add(detail);
                else if (!string.IsNullOrWhiteSpace(title)) parts.Add(title);

                if (root.TryGetProperty("errors", out var errorsEl) && errorsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in errorsEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Array)
                        {
                            var msgs = prop.Value.EnumerateArray()
                                .Where(x => x.ValueKind == JsonValueKind.String)
                                .Select(x => x.GetString())
                                .Where(s => !string.IsNullOrWhiteSpace(s));
                            string joined = string.Join(", ", msgs);
                            if (!string.IsNullOrWhiteSpace(joined))
                                parts.Add($"{prop.Name}: {joined}");
                        }
                    }
                }

                if (parts.Count > 0)
                    return (code, string.Join(" | ", parts.Distinct()));
            }
            catch
            {
                // JSON değilse kısa metin dön
            }

            string trimmed = body.Trim();
            if (trimmed.Length > 240) trimmed = trimmed[..240] + "...";
            return (string.Empty, $"Navlungo API hatası (HTTP {(int)statusCode}): {trimmed}");
        }

        return (string.Empty, $"Navlungo API isteği başarısız oldu (HTTP {(int)statusCode}).");
    }

    private static string? MapKnownNavlungoErrorCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return code.Trim().ToLowerInvariant() switch
        {
            "shipmentalreadyinwarehouse.error" => "Gönderi Navlungo deposuna ulaştığı için artık iptal edilemez.",
            "shipment.shipmentalreadycancelled.error" => "Bu Navlungo gönderisi zaten iptal edilmiş.",
            "notpublicapishipment.error" => "Bu gönderi Resmî Store API üzerinden oluşturulmadığı için API'den iptal edilemez.",
            "shipment.shipmentcannotbecancelledwhenbundlereferenceisexists.error" => "Toplu (bundle) referansına bağlı gönderi tekil olarak iptal edilemez.",
            "shipmentnotfound.error" => "Belirtilen Navlungo gönderisi bulunamadı.",
            "unauthorized.action" => "Bu Navlungo gönderisi üzerinde işlem yapma yetkiniz bulunmuyor.",
            _ => null
        };
    }

    private static NavlungoShipmentDetailResponse ParseShipmentDetail(string body)
    {
        var result = new NavlungoShipmentDetailResponse();
        if (string.IsNullOrWhiteSpace(body)) return result;

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        result.ShipmentId = TryGetString(root, "shipmentId") ?? TryGetString(root, "id") ?? string.Empty;
        result.ShipmentReference = TryGetString(root, "shipmentReference") ?? TryGetString(root, "reference") ?? string.Empty;
        result.Status = TryGetString(root, "status") ?? string.Empty;
        result.TrackingNumber = TryGetString(root, "trackingNumber") ?? TryGetString(root, "lastMileTrackingNumber") ?? string.Empty;
        result.Carrier = TryGetString(root, "carrier") ?? string.Empty;
        result.Currency = TryGetString(root, "currency") ?? "USD";
        result.Price = TryGetDecimal(root, "price") ?? TryGetDecimal(root, "totalPrice");
        result.ChargeableWeight = TryGetDecimal(root, "chargeableWeight");

        if (root.TryGetProperty("packages", out var pkgs) && pkgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in pkgs.EnumerateArray())
            {
                result.MeasuredPackages.Add(new NavlungoMeasuredPackageDto
                {
                    Weight = TryGetDecimal(p, "weight") ?? 0m,
                    Width = TryGetDecimal(p, "width") ?? 0m,
                    Length = TryGetDecimal(p, "length") ?? 0m,
                    Height = TryGetDecimal(p, "height") ?? 0m,
                    ChargeableWeight = TryGetDecimal(p, "chargeableWeight")
                });
            }
        }

        return result;
    }

    private static string? TryGetString(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in el.EnumerateObject())
        {
            if (string.Equals(p.Name, prop, StringComparison.OrdinalIgnoreCase))
            {
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    var s = p.Value.GetString()?.Trim();
                    return string.IsNullOrWhiteSpace(s) ? null : s;
                }
                if (p.Value.ValueKind == JsonValueKind.Number)
                    return p.Value.GetRawText();
            }
        }
        return null;
    }

    private static decimal? TryGetDecimal(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in el.EnumerateObject())
        {
            if (string.Equals(p.Name, prop, StringComparison.OrdinalIgnoreCase) &&
                p.Value.ValueKind == JsonValueKind.Number &&
                p.Value.TryGetDecimal(out var dec))
            {
                return dec;
            }
        }
        return null;
    }
}
