using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using EtsyMarketPlace.Application.EtsyIntegration;
using Microsoft.Extensions.Options;

namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

/// <summary>
/// Etsy OAuth v3 access token üzerinden oturum sahibinin sahip olduğu gerçek Etsy mağazalarını
/// (shop_id, shop_name, url, currency_code) otomatik olarak keşfeder.
/// </summary>
public sealed class EtsyShopDiscoveryService(
    HttpClient httpClient,
    IOptions<EtsyApiOptions> options,
    IShopSettingsRepository? settingsRepository = null) : IEtsyShopDiscoveryService
{
    private readonly EtsyApiOptions _options = options.Value;

    public async Task<IReadOnlyList<EtsyDiscoveredShop>> DiscoverOwnedShopsAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new ArgumentException("Etsy erişim anahtarı (access token) boş olamaz.", nameof(accessToken));

        var trimmedToken = accessToken.Trim();
        var (keystring, sharedSecret) = await ResolveAppCredentialsAsync(cancellationToken);
        var apiBase = ResolveApiBaseUrl();

        var etsyUserId = TryExtractEtsyUserIdFromAccessToken(trimmedToken);
        if (string.IsNullOrWhiteSpace(etsyUserId))
        {
            etsyUserId = await FetchCurrentEtsyUserIdAsync(apiBase, trimmedToken, keystring, sharedSecret, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(etsyUserId))
            return Array.Empty<EtsyDiscoveredShop>();

        using var request = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"{apiBase}application/users/{Uri.EscapeDataString(etsyUserId)}/shops",
            trimmedToken,
            keystring,
            sharedSecret);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return Array.Empty<EtsyDiscoveredShop>();

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Etsy mağaza bilgileri alınamadı (HTTP {(int)response.StatusCode}): {body}");
        }

        return ParseDiscoveredShopsJson(body);
    }

    /// <summary>
    /// Etsy OAuth v3 access token biçimi: "{etsy_user_id}.{token_secret}".
    /// Önek tamamen sayısal ise doğrudan Etsy kullanıcı kimliğidir.
    /// </summary>
    public static string? TryExtractEtsyUserIdFromAccessToken(string? accessToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            return null;

        var trimmed = accessToken.Trim();
        var dotIndex = trimmed.IndexOf('.');
        if (dotIndex <= 0)
            return null;

        var prefix = trimmed[..dotIndex];
        return long.TryParse(prefix, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed.ToString(CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>
    /// Etsy `/v3/application/users/{user_id}/shops` yanıtı tekil nesne veya `results` dizisi dönebilir.
    /// Her iki biçimi de güvenli şekilde çözümler.
    /// </summary>
    public static IReadOnlyList<EtsyDiscoveredShop> ParseDiscoveredShopsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<EtsyDiscoveredShop>();

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var shops = new List<EtsyDiscoveredShop>();

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("results", out var resultsEl) && resultsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in resultsEl.EnumerateArray())
                {
                    var parsed = ParseSingleShop(item);
                    if (parsed is not null)
                        shops.Add(parsed);
                }
            }
            else
            {
                var single = ParseSingleShop(root);
                if (single is not null)
                    shops.Add(single);
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                var parsed = ParseSingleShop(item);
                if (parsed is not null)
                    shops.Add(parsed);
            }
        }

        return shops;
    }

    private static EtsyDiscoveredShop? ParseSingleShop(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        if (!element.TryGetProperty("shop_id", out var shopIdEl))
            return null;

        string? shopId = shopIdEl.ValueKind switch
        {
            JsonValueKind.Number when shopIdEl.TryGetInt64(out var num) && num > 0 => num.ToString(CultureInfo.InvariantCulture),
            JsonValueKind.String => shopIdEl.GetString()?.Trim(),
            _ => null
        };

        if (string.IsNullOrWhiteSpace(shopId))
            return null;

        var shopName = element.TryGetProperty("shop_name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString()?.Trim()
            : null;

        var url = element.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String
            ? urlEl.GetString()?.Trim()
            : null;

        var currency = element.TryGetProperty("currency_code", out var currEl) && currEl.ValueKind == JsonValueKind.String
            ? currEl.GetString()?.Trim()
            : null;

        return new EtsyDiscoveredShop(
            shopId,
            string.IsNullOrWhiteSpace(shopName) ? shopId : shopName,
            url,
            currency);
    }

    private async Task<string?> FetchCurrentEtsyUserIdAsync(
        string apiBase,
        string accessToken,
        string keystring,
        string sharedSecret,
        CancellationToken cancellationToken)
    {
        using var request = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"{apiBase}application/users/me",
            accessToken,
            keystring,
            sharedSecret);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("user_id", out var userIdEl))
        {
            if (userIdEl.ValueKind == JsonValueKind.Number && userIdEl.TryGetInt64(out var num) && num > 0)
                return num.ToString(CultureInfo.InvariantCulture);
            if (userIdEl.ValueKind == JsonValueKind.String)
                return userIdEl.GetString()?.Trim();
        }

        return null;
    }

    private string ResolveApiBaseUrl()
    {
        var raw = string.IsNullOrWhiteSpace(_options.ApiBaseUrl)
            ? "https://api.etsy.com/v3/"
            : _options.ApiBaseUrl.Trim();
        return raw.EndsWith('/') ? raw : raw + "/";
    }

    private async Task<(string Keystring, string SharedSecret)> ResolveAppCredentialsAsync(CancellationToken cancellationToken)
    {
        var keystring = _options.ApiKey ?? string.Empty;
        var sharedSecret = _options.SharedSecret ?? string.Empty;

        if ((string.IsNullOrWhiteSpace(keystring) || string.IsNullOrWhiteSpace(sharedSecret)) && settingsRepository is not null)
        {
            var fallbackShop = string.IsNullOrWhiteSpace(_options.ShopId) ? "53236321" : _options.ShopId.Trim();
            try
            {
                var raw = await settingsRepository.GetRawEtsyAppCredentialsAsync(fallbackShop, cancellationToken);
                if (string.IsNullOrWhiteSpace(keystring)) keystring = raw.Keystring;
                if (string.IsNullOrWhiteSpace(sharedSecret)) sharedSecret = raw.SharedSecret;
            }
            catch
            {
                // Merkezi yapılandırma yeterliyse devam et
            }
        }

        return (keystring, sharedSecret);
    }

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string url,
        string accessToken,
        string keystring,
        string sharedSecret)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(keystring))
        {
            request.Headers.Add("x-api-key", EtsyOAuthService.BuildApiKeyHeaderValue(keystring, sharedSecret));
        }
        return request;
    }
}
