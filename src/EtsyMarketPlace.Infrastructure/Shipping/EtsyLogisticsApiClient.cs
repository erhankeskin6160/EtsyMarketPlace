namespace EtsyMarketPlace.Infrastructure.Shipping;

using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using Microsoft.Extensions.Configuration;

public sealed class EtsyLogisticsApiClient : IEtsyLogisticsApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IEtsyTokenStore _tokenStore;
    private readonly IEtsyOAuthService _oauthService;
    private readonly IShopSettingsRepository _settingsRepo;
    private readonly IConfiguration _config;

    public EtsyLogisticsApiClient(
        HttpClient httpClient,
        IEtsyTokenStore tokenStore,
        IEtsyOAuthService oauthService,
        IShopSettingsRepository settingsRepo,
        IConfiguration config)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _tokenStore = tokenStore ?? throw new ArgumentNullException(nameof(tokenStore));
        _oauthService = oauthService ?? throw new ArgumentNullException(nameof(oauthService));
        _settingsRepo = settingsRepo ?? throw new ArgumentNullException(nameof(settingsRepo));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    private async Task<(string AccessToken, string ApiKeyHeader)> PrepareAuthAsync(string shopId, CancellationToken ct)
    {
        var token = await EtsyOutboundGate.GetValidTokenAsync(shopId, _tokenStore, _oauthService, ct);

        var raw = await _settingsRepo.GetRawEtsyAppCredentialsAsync(shopId, ct);
        var keystring = !string.IsNullOrWhiteSpace(raw.Keystring) ? raw.Keystring : (_config["Etsy:ApiKey"] ?? string.Empty);
        var sharedSecret = !string.IsNullOrWhiteSpace(raw.SharedSecret) ? raw.SharedSecret : (_config["Etsy:SharedSecret"] ?? string.Empty);

        if (string.IsNullOrWhiteSpace(keystring))
            throw new InvalidOperationException("Etsy Keystring (Client ID) bulunamadı. Lütfen Ayarlar > Etsy API sayfasından API anahtarınızı kaydedin.");

        var apiKeyHeader = !string.IsNullOrWhiteSpace(sharedSecret) ? $"{keystring.Trim()}:{sharedSecret.Trim()}" : keystring.Trim();
        return (token.AccessToken, apiKeyHeader);
    }

    public async Task<string> GetRawShippingProfilesJsonAsync(string shopId, CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/shipping-profiles";

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Kargo profilleri Etsy'den alınamadı (HTTP {(int)res.StatusCode}): {body}");
        }
        return body;
    }

    public async Task<string?> GetRawReadinessDefinitionsJsonAsync(string shopId, CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/readiness-state-definitions";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        return await res.Content.ReadAsStringAsync(ct);
    }

    public async Task<string?> GetRawReturnPoliciesJsonAsync(string shopId, CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/policies/return";

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        if (!res.IsSuccessStatusCode) return null;
        return await res.Content.ReadAsStringAsync(ct);
    }

    public async Task<(bool Success, string? ResponseJson, string? ErrorMessage)> CreateReturnPolicyRawAsync(
        string shopId,
        bool acceptsReturns,
        bool acceptsExchanges,
        int? returnDeadline,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/policies/return";

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("accepts_returns", acceptsReturns ? "true" : "false"),
            new("accepts_exchanges", acceptsExchanges ? "true" : "false")
        };

        if ((acceptsReturns || acceptsExchanges) && returnDeadline.HasValue && returnDeadline.Value > 0)
        {
            formFields.Add(new("return_deadline", returnDeadline.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(formFields)
            };
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        var statusCode = (int)res.StatusCode;
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            return (false, body, BuildLogisticsWriteErrorMessage("Etsy iade politikası oluşturulamadı", statusCode, body));
        }

        return (true, body, null);
    }

    public static List<KeyValuePair<string, string>> BuildCreateShippingProfileFormFields(
        CreateEtsyShippingProfileCommand command,
        out bool needsEverywhereDestination)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var originIso = command.OriginCountryIso.Trim().ToUpperInvariant();

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("title", command.Title.Trim()),
            new("origin_country_iso", originIso),
            new("primary_cost", command.PrimaryCost.ToString("0.##", culture)),
            new("secondary_cost", command.SecondaryCost.ToString("0.##", culture)),
            new("min_delivery_days", command.MinDeliveryDays.ToString(culture)),
            new("max_delivery_days", command.MaxDeliveryDays.ToString(culture))
        };

        if (!string.IsNullOrWhiteSpace(command.OriginPostalCode))
        {
            formFields.Add(new("origin_postal_code", command.OriginPostalCode.Trim()));
        }

        var countryIso = (command.DestinationCountryIso ?? string.Empty).Trim().ToUpperInvariant();
        var region = (command.DestinationRegion ?? string.Empty).Trim().ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(countryIso))
        {
            needsEverywhereDestination = false;
            formFields.Add(new("destination_country_iso", countryIso));
        }
        else if (region is "eu" or "non_eu")
        {
            needsEverywhereDestination = false;
            formFields.Add(new("destination_region", region));
        }
        else
        {
            // Etsy Open API v3 createShopShippingProfile rejects destination_region=none alone with HTTP 400.
            // Start with origin country as the initial destination, then append the "Everywhere Else" destination.
            needsEverywhereDestination = true;
            formFields.Add(new("destination_country_iso", originIso));
        }

        return formFields;
    }

    public async Task<(bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage)> CreateShippingProfileRawAsync(
        string shopId,
        CreateEtsyShippingProfileCommand command,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/shipping-profiles";
        var formFields = BuildCreateShippingProfileFormFields(command, out var needsEverywhereDestination);

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(formFields)
            };
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        var statusCode = (int)res.StatusCode;
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            return (false, statusCode, body, BuildLogisticsWriteErrorMessage("Etsy kargo profili oluşturulamadı", statusCode, body));
        }

        if (needsEverywhereDestination && TryExtractShippingProfileId(body, out var createdProfileId))
        {
            await TryAddEverywhereDestinationAsync(shopId, createdProfileId, command, accessToken, apiKeyHeader, ct);
        }

        return (true, statusCode, body, null);
    }

    private static bool TryExtractShippingProfileId(string? responseJson, out long shippingProfileId)
    {
        shippingProfileId = 0;
        if (string.IsNullOrWhiteSpace(responseJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("shipping_profile_id", out var idProp) &&
                idProp.ValueKind == JsonValueKind.Number &&
                idProp.TryGetInt64(out var id) &&
                id > 0)
            {
                shippingProfileId = id;
                return true;
            }
        }
        catch
        {
            // ignore parse errors
        }

        return false;
    }

    private async Task TryAddEverywhereDestinationAsync(
        string shopId,
        long shippingProfileId,
        CreateEtsyShippingProfileCommand command,
        string accessToken,
        string apiKeyHeader,
        CancellationToken ct)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var destUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/shipping-profiles/{shippingProfileId}/destinations";

        var baseFields = new List<KeyValuePair<string, string>>
        {
            new("primary_cost", command.PrimaryCost.ToString("0.##", culture)),
            new("secondary_cost", command.SecondaryCost.ToString("0.##", culture)),
            new("min_delivery_days", command.MinDeliveryDays.ToString(culture)),
            new("max_delivery_days", command.MaxDeliveryDays.ToString(culture))
        };

        try
        {
            // Etsy v3: omitting both destination_country_iso and destination_region creates "Everywhere Else".
            using var res1 = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, destUrl)
                {
                    Content = new FormUrlEncodedContent(baseFields)
                };
                req.Headers.Add("x-api-key", apiKeyHeader);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                return _httpClient.SendAsync(req, tokenCt);
            }, ct);

            if (res1.IsSuccessStatusCode) return;

            // Fallback: explicitly send destination_region=none if Etsy requires the region field.
            var fallbackFields = new List<KeyValuePair<string, string>>(baseFields)
            {
                new("destination_region", "none")
            };

            using var res2 = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
            {
                var req = new HttpRequestMessage(HttpMethod.Post, destUrl)
                {
                    Content = new FormUrlEncodedContent(fallbackFields)
                };
                req.Headers.Add("x-api-key", apiKeyHeader);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                return _httpClient.SendAsync(req, tokenCt);
            }, ct);
        }
        catch
        {
            // Non-fatal: profile is already created and usable.
        }
    }

    public async Task<(bool Success, int StatusCode, string? ResponseJson, string? ErrorMessage)> CreateReadinessStateRawAsync(
        string shopId,
        CreateEtsyReadinessStateCommand command,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/readiness-state-definitions";
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        var unit = string.Equals(command.ProcessingTimeUnit?.Trim(), "weeks", StringComparison.OrdinalIgnoreCase)
            ? "weeks"
            : "days";

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("readiness_state", command.ReadinessState.Trim().ToLowerInvariant()),
            new("min_processing_time", command.MinProcessingTime.ToString(culture)),
            new("max_processing_time", command.MaxProcessingTime.ToString(culture)),
            new("processing_time_unit", unit)
        };

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(formFields)
            };
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        var statusCode = (int)res.StatusCode;
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            return (false, statusCode, body, BuildLogisticsWriteErrorMessage("Etsy hazırlık süresi profili oluşturulamadı", statusCode, body));
        }

        return (true, statusCode, body, null);
    }

    public static string BuildLogisticsWriteErrorMessage(string operationLabel, int statusCode, string? responseBody)
    {
        if (statusCode == 403 &&
            !string.IsNullOrWhiteSpace(responseBody) &&
            (responseBody.Contains("lacks scope", StringComparison.OrdinalIgnoreCase) ||
             responseBody.Contains("shops_w", StringComparison.OrdinalIgnoreCase)))
        {
            return $"Mevcut Etsy bağlantınız 'shops_w' (mağaza ayarları yazma) iznine sahip değil. Lütfen Ayarlar → Etsy API sayfasından 'Etsy ile Yetkilendir' butonuna tıklayarak bağlantıyı yenileyin. (HTTP {statusCode})";
        }

        return $"{operationLabel} (HTTP {statusCode}): {responseBody}";
    }

    public async Task<string?> GetRawActiveListingsJsonAsync(string shopId, CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/active?limit=100";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        return await res.Content.ReadAsStringAsync(ct);
    }

    public async Task<string> GetRawSellerTaxonomyNodesJsonAsync(string shopId, CancellationToken ct)
    {
        var raw = await _settingsRepo.GetRawEtsyAppCredentialsAsync(shopId, ct);
        var keystring = !string.IsNullOrWhiteSpace(raw.Keystring) ? raw.Keystring : (_config["Etsy:ApiKey"] ?? string.Empty);
        var sharedSecret = !string.IsNullOrWhiteSpace(raw.SharedSecret) ? raw.SharedSecret : (_config["Etsy:SharedSecret"] ?? string.Empty);
        var apiKeyHeader = !string.IsNullOrWhiteSpace(sharedSecret) ? $"{keystring.Trim()}:{sharedSecret.Trim()}" : keystring.Trim();

        var url = "https://api.etsy.com/v3/application/seller-taxonomy/nodes";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);

        using var res = await _httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Etsy taxonomy nodes API çağrısı başarısız (HTTP {(int)res.StatusCode}): {body}");
        }
        return body;
    }

    public static string BuildFulfillmentReceiptsUrl(
        string shopId,
        int pageSize,
        int offset,
        long minCreated,
        bool? wasShipped)
    {
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/receipts?limit={pageSize}&offset={offset}&min_created={minCreated}";
        if (wasShipped.HasValue)
        {
            if (!wasShipped.Value)
            {
                url += "&was_paid=true&was_shipped=false&was_canceled=false";
            }
            else
            {
                url += "&was_shipped=true&was_canceled=false";
            }
        }
        else
        {
            url += "&was_canceled=false";
        }

        return url;
    }

    public async Task<IReadOnlyList<EtsyFulfillmentReceipt>> GetFulfillmentReceiptsAsync(
        string shopId,
        int lookbackDays = 45,
        bool? wasShipped = null,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        int effectiveDays = (wasShipped.HasValue && !wasShipped.Value) ? Math.Max(lookbackDays, 180) : Math.Max(1, lookbackDays);
        long minCreated = DateTimeOffset.UtcNow.AddDays(-effectiveDays).ToUnixTimeSeconds();
        const int pageSize = 100;
        int maxPages = wasShipped switch
        {
            false => 5,
            true => 2,
            null => 3
        };
        var receipts = new List<EtsyFulfillmentReceipt>();
        var offset = 0;
        var page = 0;

        while (page < maxPages)
        {
            page++;
            var url = BuildFulfillmentReceiptsUrl(shopId, pageSize, offset, minCreated, wasShipped);

            using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("x-api-key", apiKeyHeader);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                return _httpClient.SendAsync(req, tokenCt);
            }, ct);

            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Etsy siparişleri alınamadı (HTTP {(int)res.StatusCode}): {body}");
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            {
                break;
            }

            var count = 0;
            foreach (var item in results.EnumerateArray())
            {
                count++;
                var parsed = ParseFulfillmentReceipt(item);
                if (parsed != null)
                {
                    receipts.Add(parsed);
                }
            }

            offset += count;
            int totalCount = doc.RootElement.TryGetProperty("count", out var countEl) && countEl.TryGetInt32(out var c) ? c : 0;
            if (count < pageSize || (totalCount > 0 && offset >= totalCount))
            {
                break;
            }
        }

        return receipts;
    }

    public async Task<EtsyFulfillmentReceipt?> GetFulfillmentReceiptByIdAsync(
        string shopId,
        long receiptId,
        CancellationToken ct = default)
    {
        if (receiptId <= 0 || string.IsNullOrWhiteSpace(shopId)) return null;
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/receipts/{receiptId}";

        using var res = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, ct);

        if (!res.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await res.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        return ParseFulfillmentReceipt(doc.RootElement);
    }

    public async Task<bool> SubmitTrackingAsync(
        string shopId,
        long receiptId,
        string trackingCode,
        string carrierName,
        bool sendBcc = false,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/receipts/{receiptId}/tracking";

        var payload = new
        {
            tracking_code = trackingCode.Trim(),
            carrier_name = carrierName.Trim(),
            send_bcc = sendBcc
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");

        using var res = await _httpClient.SendAsync(req, ct);
        return res.IsSuccessStatusCode;
    }

    private static EtsyFulfillmentReceipt ParseFulfillmentReceipt(JsonElement receipt)
    {
        long receiptId = receipt.TryGetProperty("receipt_id", out var rIdProp) && rIdProp.TryGetInt64(out var rId) ? rId : 0;
        var (total, currency) = ReadMoney(receipt, "grandtotal");
        var (subtotal, _) = ReadMoney(receipt, "subtotal");
        var (shippingCost, _) = ReadMoney(receipt, "total_shipping_cost");
        var (discountAmt, _) = ReadMoney(receipt, "discount_amt");
        var (taxCost, _) = ReadMoney(receipt, "total_tax_cost");
        if (taxCost <= 0m)
        {
            (taxCost, _) = ReadMoney(receipt, "total_vat_cost");
        }
        bool isFromOffsiteAds = receipt.TryGetProperty("is_from_offsite_ads", out var oaProp) && oaProp.ValueKind == JsonValueKind.True;

        var lines = new List<EtsyFulfillmentLine>();
        if (receipt.TryGetProperty("transactions", out var txArray) && txArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var tx in txArray.EnumerateArray())
            {
                long listingId = tx.TryGetProperty("listing_id", out var lIdProp) && lIdProp.TryGetInt64(out var lId) ? lId : 0;
                long txId = tx.TryGetProperty("transaction_id", out var txIdProp) && txIdProp.TryGetInt64(out var tid) ? tid : 0;
                string title = tx.TryGetProperty("title", out var titleProp) ? titleProp.GetString() ?? string.Empty : string.Empty;
                int quantity = tx.TryGetProperty("quantity", out var qProp) && qProp.TryGetInt32(out var q) ? Math.Max(1, q) : 1;
                var (price, _) = ReadMoney(tx, "price");
                lines.Add(new EtsyFulfillmentLine(listingId, title, quantity, price, txId));
            }
        }

        long createdTimestamp = 0;
        if (receipt.TryGetProperty("created_timestamp", out var ctProp) && ctProp.TryGetInt64(out var cts))
        {
            createdTimestamp = cts;
        }
        else if (receipt.TryGetProperty("create_timestamp", out var ctProp2) && ctProp2.TryGetInt64(out var cts2))
        {
            createdTimestamp = cts2;
        }

        var trackingCodes = new List<string>();
        if (receipt.TryGetProperty("shipments", out var shipments) && shipments.ValueKind == JsonValueKind.Array)
        {
            foreach (var shipment in shipments.EnumerateArray())
            {
                if (shipment.TryGetProperty("tracking_code", out var codeProp))
                {
                    string? code = codeProp.GetString();
                    if (!string.IsNullOrWhiteSpace(code)) trackingCodes.Add(code.Trim());
                }
            }
        }

        var addr = EtsyAddressParser.Parse(receipt);
        string countryCode = !string.IsNullOrWhiteSpace(addr.CountryCode)
            ? addr.CountryCode
            : (receipt.TryGetProperty("country_iso", out var isoProp) ? isoProp.GetString() ?? "US" : "US");

        string buyerName = !string.IsNullOrWhiteSpace(addr.BuyerName)
            ? addr.BuyerName
            : (receipt.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? string.Empty : string.Empty);

        string buyerEmail = !string.IsNullOrWhiteSpace(addr.BuyerEmail)
            ? addr.BuyerEmail
            : (receipt.TryGetProperty("buyer_email", out var eProp) ? eProp.GetString() ?? string.Empty : string.Empty);

        string phone = !string.IsNullOrWhiteSpace(addr.Phone)
            ? addr.Phone
            : (receipt.TryGetProperty("phone", out var pProp) ? pProp.GetString() ?? string.Empty : string.Empty);

        string ioss = receipt.TryGetProperty("ioss_number", out var iossProp) ? iossProp.GetString() ?? string.Empty : string.Empty;
        bool wasShipped = (receipt.TryGetProperty("is_shipped", out var isProp) && isProp.ValueKind == JsonValueKind.True) ||
                          (receipt.TryGetProperty("was_shipped", out var wsProp) && wsProp.ValueKind == JsonValueKind.True);
        bool isCanceled = (receipt.TryGetProperty("is_canceled", out var icProp) && icProp.ValueKind == JsonValueKind.True) ||
                          (receipt.TryGetProperty("was_canceled", out var wcProp) && wcProp.ValueKind == JsonValueKind.True);
        string etsyStatus = receipt.TryGetProperty("status", out var stProp) ? stProp.GetString() ?? string.Empty : string.Empty;

        return new EtsyFulfillmentReceipt(
            receiptId,
            buyerName,
            buyerEmail,
            phone,
            addr.StreetAddress,
            addr.SecondAddress,
            addr.City,
            addr.State,
            addr.PostalCode,
            countryCode,
            EtsyFulfillmentQueuePolicy.CountryDisplayName(countryCode),
            ioss,
            total,
            currency,
            createdTimestamp > 0 ? DateTimeOffset.FromUnixTimeSeconds(createdTimestamp) : DateTimeOffset.UtcNow,
            wasShipped,
            trackingCodes,
            lines,
            subtotal,
            shippingCost,
            discountAmt,
            taxCost,
            isFromOffsiteAds,
            isCanceled,
            etsyStatus);
    }

    private static (decimal Amount, string Currency) ReadMoney(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var element)) return (0m, "USD");
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var num))
        {
            return (num, "USD");
        }
        if (element.ValueKind == JsonValueKind.Object)
        {
            decimal amt = 0m;
            decimal div = 100m;
            if (element.TryGetProperty("amount", out var aProp) && aProp.TryGetDecimal(out var a)) amt = a;
            if (element.TryGetProperty("divisor", out var dProp) && dProp.TryGetDecimal(out var d) && d > 0) div = d;
            string cur = element.TryGetProperty("currency_code", out var cProp) ? cProp.GetString() ?? "USD" : "USD";
            return (amt / div, cur);
        }
        return (0m, "USD");
    }
}
