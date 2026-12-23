namespace EtsyMarketPlace.Infrastructure.Shopier;

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Shopier;
using Microsoft.Extensions.Logging;

public sealed class ShopierApiClient : IShopierApiClient
{
    public const string BaseUrl = "https://api.shopier.com/v1/";
    private readonly HttpClient _httpClient;
    private readonly ILogger<ShopierApiClient> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ShopierApiClient(HttpClient httpClient, ILogger<ShopierApiClient> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        if (_httpClient.BaseAddress is null)
        {
            _httpClient.BaseAddress = new Uri(BaseUrl);
        }
    }

    public async Task<ShopierConnectionTestResultDto> TestConnectionAsync(
        string personalAccessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(personalAccessToken))
        {
            return new ShopierConnectionTestResultDto(false, "Personal Access Token boş olamaz.", 400);
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "products?limit=1&page=1");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", personalAccessToken.Trim());
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var detail = ExtractErrorMessage(body) ?? resp.ReasonPhrase ?? $"HTTP {(int)resp.StatusCode}";
                return new ShopierConnectionTestResultDto(
                    false,
                    $"Shopier bağlantısı reddedildi ({(int)resp.StatusCode}): {detail}",
                    (int)resp.StatusCode);
            }

            int? count = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    count = doc.RootElement.GetArrayLength();
                }
                else if (doc.RootElement.TryGetProperty("total", out var totalProp) && totalProp.TryGetInt32(out var totalVal))
                {
                    count = totalVal;
                }
            }
            catch
            {
                // Non-critical parse issue on count
            }

            return new ShopierConnectionTestResultDto(
                true,
                "Shopier API bağlantısı başarılı.",
                (int)resp.StatusCode,
                count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Shopier bağlantı testi başarısız: {Message}", ex.Message);
            return new ShopierConnectionTestResultDto(false, $"Shopier API erişim hatası: {ex.Message}");
        }
    }

    public async Task<ShopierCreateProductResult> CreateProductAsync(
        string personalAccessToken,
        ShopierCreateProductRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(personalAccessToken))
        {
            return new ShopierCreateProductResult(false, null, null, 400, "Personal Access Token boş olamaz.");
        }

        try
        {
            var payload = new Dictionary<string, object?>
            {
                ["title"] = request.Title,
                ["description"] = request.Description,
                ["type"] = request.Type,
                ["priceData"] = new
                {
                    currency = request.PriceData.Currency,
                    price = request.PriceData.Price
                },
                ["stockQuantity"] = request.StockQuantity,
                ["shippingPayer"] = request.ShippingPayer,
                ["customListing"] = request.CustomListing
            };

            if (request.Media != null && request.Media.Count > 0)
            {
                payload["media"] = request.Media;
            }

            var json = JsonSerializer.Serialize(payload, JsonOptions);
            using var req = new HttpRequestMessage(HttpMethod.Post, "products")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", personalAccessToken.Trim());
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var detail = ExtractErrorMessage(body) ?? resp.ReasonPhrase ?? $"HTTP {(int)resp.StatusCode}";
                _logger.LogWarning("Shopier POST /products başarısız ({StatusCode}): {Detail}", (int)resp.StatusCode, detail);
                return new ShopierCreateProductResult(false, null, null, (int)resp.StatusCode, detail, body);
            }

            string? productId = null;
            string? productUrl = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("id", out var idProp))
                {
                    productId = idProp.ToString();
                }
                if (root.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String)
                {
                    productUrl = urlProp.GetString();
                }
                else if (root.TryGetProperty("productUrl", out var pUrlProp) && pUrlProp.ValueKind == JsonValueKind.String)
                {
                    productUrl = pUrlProp.GetString();
                }
            }
            catch
            {
                // Keep raw response even if JSON shape differs
            }

            return new ShopierCreateProductResult(true, productId, productUrl, (int)resp.StatusCode, null, body);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Shopier ürün oluşturma hatası: {Message}", ex.Message);
            return new ShopierCreateProductResult(false, null, null, 0, ex.Message);
        }
    }

    private static string? ExtractErrorMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return msg.GetString();
            if (root.TryGetProperty("error", out var err))
                return err.ValueKind == JsonValueKind.String ? err.GetString() : err.ToString();
            if (root.TryGetProperty("errors", out var errs))
                return errs.ToString();
        }
        catch
        {
            // Return truncated raw text below
        }

        return body.Length > 300 ? body[..300] + "..." : body;
    }
}
