namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using Microsoft.Extensions.Configuration;

public sealed class EtsyListingApiClient : IEtsyListingApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IEtsyTokenStore _tokenStore;
    private readonly IEtsyOAuthService _oauthService;
    private readonly IShopSettingsRepository _settingsRepo;
    private readonly IConfiguration _config;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public EtsyListingApiClient(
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

    public async Task<(long ListingId, string Url)> CreateDraftListingAsync(
        string shopId,
        CreateDraftListingRawRequest raw,
        CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var client = _httpClient;
        var postUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings";

        var formDict = new List<KeyValuePair<string, string>>
        {
            new("quantity", Math.Max(1, raw.Quantity).ToString(CultureInfo.InvariantCulture)),
            new("title", raw.Title),
            new("description", raw.Description),
            new("price", raw.Price.ToString("0.00", CultureInfo.InvariantCulture)),
            new("who_made", raw.WhoMade),
            new("when_made", raw.WhenMade),
            new("taxonomy_id", raw.TaxonomyId > 0 ? raw.TaxonomyId.ToString(CultureInfo.InvariantCulture) : "1042"),
            new("type", raw.Type),
            new("state", raw.State)
        };

        if (raw.ShippingProfileId.HasValue && raw.ShippingProfileId.Value > 0)
        {
            formDict.Add(new("shipping_profile_id", raw.ShippingProfileId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (raw.ReadinessStateId.HasValue && raw.ReadinessStateId.Value > 0)
        {
            formDict.Add(new("readiness_state_id", raw.ReadinessStateId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.Equals(raw.Type, "download", StringComparison.OrdinalIgnoreCase) &&
            raw.ReturnPolicyId.HasValue &&
            raw.ReturnPolicyId.Value > 0)
        {
            formDict.Add(new("return_policy_id", raw.ReturnPolicyId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var tag in raw.Tags)
        {
            formDict.Add(new("tags[]", tag));
        }

        foreach (var mat in raw.Materials)
        {
            formDict.Add(new("materials[]", mat));
        }

        if (raw.IsPersonalizable)
        {
            formDict.Add(new("is_personalizable", "true"));
            if (!raw.UseMultiplePersonalizationQuestions)
            {
                formDict.Add(new("personalization_is_required", raw.PersonalizationIsRequired ? "true" : "false"));
                if (raw.PersonalizationCharCountMax.HasValue && raw.PersonalizationCharCountMax.Value > 0)
                {
                    formDict.Add(new("personalization_char_count_max", Math.Clamp(raw.PersonalizationCharCountMax.Value, 1, 1024).ToString(CultureInfo.InvariantCulture)));
                }
                if (!string.IsNullOrWhiteSpace(raw.PersonalizationInstructions))
                {
                    var inst = raw.PersonalizationInstructions.Trim();
                    formDict.Add(new("personalization_instructions", inst.Length > 256 ? inst[..256] : inst));
                }
            }
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl)
        {
            Content = new FormUrlEncodedContent(formDict)
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await client.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Etsy ilan oluşturma başarısız (HTTP {(int)res.StatusCode}): {body}");
        }

        long createdListingId = 0;
        string listingUrl = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("listing_id", out var lidProp))
            {
                createdListingId = lidProp.GetInt64();
            }
            else if (root.TryGetProperty("results", out var resProp) && resProp.GetArrayLength() > 0)
            {
                createdListingId = resProp[0].GetProperty("listing_id").GetInt64();
            }

            if (root.TryGetProperty("url", out var urlProp))
            {
                listingUrl = urlProp.GetString() ?? "";
            }
        }
        catch { }

        if (createdListingId <= 0)
        {
            throw new InvalidOperationException($"İlan oluşturuldu ancak listing_id okunamadı: {body}");
        }

        if (string.IsNullOrWhiteSpace(listingUrl))
        {
            listingUrl = $"https://www.etsy.com/your/shops/me/listing-editor/edit/{createdListingId}";
        }

        return (createdListingId, listingUrl);
    }

    public Task<(bool Success, long ImageId)> UploadListingImageAsync(
        string shopId,
        long listingId,
        byte[] imageBytes,
        string fileName,
        int rank,
        CancellationToken ct) =>
        UploadListingImageWithAltTextAsync(shopId, listingId, imageBytes, fileName, rank, null, ct);

    public async Task<(bool Success, long ImageId)> UploadListingImageWithAltTextAsync(
        string shopId,
        long listingId,
        byte[] imageBytes,
        string fileName,
        int rank,
        string? altText,
        CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var client = _httpClient;
        var imgUploadUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/images";

        using var imgContent = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(imageBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        imgContent.Add(fileContent, "image", fileName);
        imgContent.Add(new StringContent(rank.ToString(CultureInfo.InvariantCulture)), "rank");
        if (!string.IsNullOrWhiteSpace(altText))
        {
            var trimmedAlt = altText.Trim();
            imgContent.Add(new StringContent(trimmedAlt.Length > 500 ? trimmedAlt[..500] : trimmedAlt), "alt_text");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, imgUploadUrl)
        {
            Content = imgContent
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await client.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            return (false, 0);
        }

        long imageId = 0;
        try
        {
            var resJson = await res.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(resJson);
            if (doc.RootElement.TryGetProperty("listing_image_id", out var imgIdProp))
            {
                imageId = imgIdProp.GetInt64();
            }
        }
        catch
        {
            // parsing fallback
        }

        return (true, imageId);
    }

    public async Task<bool> DeleteListingImageAsync(
        string shopId,
        long listingId,
        long listingImageId,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/images/{listingImageId}";

        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        return res.IsSuccessStatusCode;
    }

    public Task<bool> UpdateListingImageRankAsync(
        string shopId,
        long listingId,
        long listingImageId,
        int rank,
        CancellationToken cancellationToken = default)
        => UpdateListingImageMetadataAsync(shopId, listingId, listingImageId, rank, null, cancellationToken);

    public async Task<bool> UpdateListingImageMetadataAsync(
        string shopId,
        long listingId,
        long listingImageId,
        int rank,
        string? altText,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/images";

        using var imgContent = new MultipartFormDataContent();
        imgContent.Add(new StringContent(listingImageId.ToString(CultureInfo.InvariantCulture)), "listing_image_id");
        imgContent.Add(new StringContent(rank.ToString(CultureInfo.InvariantCulture)), "rank");
        if (altText != null)
        {
            imgContent.Add(new StringContent(altText), "alt_text");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = imgContent
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        return res.IsSuccessStatusCode;
    }

    public async Task<(bool Success, System.Net.HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> GetListingInventoryAsync(
        string shopId,
        long listingId,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var invUrl = $"https://api.etsy.com/v3/application/listings/{listingId}/inventory";

        using var req = new HttpRequestMessage(HttpMethod.Get, invUrl);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (res.IsSuccessStatusCode)
        {
            return (true, res.StatusCode, body, null);
        }

        return (false, res.StatusCode, body, body);
    }

    public async Task<(bool Success, System.Net.HttpStatusCode StatusCode, string? ResponseJson, string? ErrorMessage)> UpdateListingInventoryWithStatusAsync(
        string shopId,
        long listingId,
        EtsyInventoryPayload payload,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var invUrl = $"https://api.etsy.com/v3/application/listings/{listingId}/inventory";

        var jsonString = JsonSerializer.Serialize(payload, JsonOptions);

        using var req = new HttpRequestMessage(HttpMethod.Put, invUrl)
        {
            Content = new StringContent(jsonString, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        if (res.IsSuccessStatusCode)
        {
            return (true, res.StatusCode, body, null);
        }

        return (false, res.StatusCode, body, body);
    }

    public async Task<(bool Success, string? ErrorMessage, string? ResponseJson)> UpdateListingInventoryAsync(
        string shopId,
        long listingId,
        EtsyInventoryPayload payload,
        CancellationToken ct)
    {
        var (success, statusCode, responseJson, errorMessage) = await UpdateListingInventoryWithStatusAsync(shopId, listingId, payload, ct);
        if (success)
        {
            return (true, null, responseJson);
        }

        return (false, $"Etsy Envanter Reddi (HTTP {(int)statusCode}): {errorMessage}", null);
    }

    public async Task<(bool Success, string? ErrorMessage, int Count)> UpdateVariationImagesAsync(
        string shopId,
        long listingId,
        IReadOnlyList<EtsyVariationImageItem> variationImages,
        CancellationToken ct)
    {
        if (variationImages == null || variationImages.Count == 0)
        {
            return (true, null, 0);
        }

        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var client = _httpClient;
        var varImgUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/variation-images";

        var payload = new EtsyUpdateVariationImagesRequest
        {
            VariationImages = variationImages.ToList()
        };
        var jsonString = JsonSerializer.Serialize(payload, JsonOptions);

        using var req = new HttpRequestMessage(HttpMethod.Post, varImgUrl)
        {
            Content = new StringContent(jsonString, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await client.SendAsync(req, ct);
        if (res.IsSuccessStatusCode)
        {
            return (true, null, variationImages.Count);
        }

        var errorBody = await res.Content.ReadAsStringAsync(ct);
        return (false, $"Etsy Varyasyon Görsel Reddi (HTTP {(int)res.StatusCode}): {errorBody}", 0);
    }

    public async Task<(bool Success, string? ErrorMessage, int Count)> UpdateListingPersonalizationQuestionsAsync(
        string shopId,
        long listingId,
        IReadOnlyList<ListingPersonalizationQuestionInput> questions,
        CancellationToken ct)
    {
        if (questions == null || questions.Count == 0)
        {
            return (true, null, 0);
        }

        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/personalization?supports_multiple_personalization_questions=true";
        var payload = new EtsyListingPersonalizationQuestionsRequest
        {
            PersonalizationQuestions = questions.Select(EtsyPersonalizationQuestionPayload.FromInput).ToList()
        };
        var json = JsonSerializer.Serialize(payload, JsonOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-api-key", apiKeyHeader);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _httpClient.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return (true, null, questions.Count);
        }

        var errorBody = await response.Content.ReadAsStringAsync(ct);
        return (false, $"Etsy personalization request rejected (HTTP {(int)response.StatusCode}): {errorBody}", 0);
    }

    public async Task<bool> SetListingStateAsync(
        string shopId,
        long listingId,
        string state,
        CancellationToken ct)
    {
        var (success, _) = await SetListingStateWithDetailsAsync(shopId, listingId, state, ct);
        return success;
    }

    public async Task<(bool Success, string? ErrorMessage)> SetListingStateWithDetailsAsync(
        string shopId,
        long listingId,
        string state,
        CancellationToken ct)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var client = _httpClient;
        var patchUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}";

        var form = new List<KeyValuePair<string, string>>
        {
            new("state", state)
        };

        using var req = new HttpRequestMessage(HttpMethod.Patch, patchUrl)
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await client.SendAsync(req, ct);
        if (res.IsSuccessStatusCode)
        {
            return (true, null);
        }

        var errorBody = await res.Content.ReadAsStringAsync(ct);
        return (false, $"Etsy listing state update rejected (HTTP {(int)res.StatusCode}): {errorBody}");
    }

    public async Task<long?> GetDefaultShippingProfileIdAsync(string shopId, CancellationToken ct)
    {
        try
        {
            var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
            var client = _httpClient;
            var profUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/shipping-profiles";

            using var req = new HttpRequestMessage(HttpMethod.Get, profUrl);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var res = await client.SendAsync(req, ct);
            if (res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("results", out var rArray) && rArray.GetArrayLength() > 0)
                {
                    var first = rArray[0];
                    if (first.TryGetProperty("shipping_profile_id", out var spIdProp))
                    {
                        return spIdProp.GetInt64();
                    }
                }
            }
        }
        catch { }

        return null;
    }

    public async Task<long?> GetDefaultReadinessStateIdAsync(string shopId, CancellationToken ct)
    {
        try
        {
            var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
            var client = _httpClient;

            // 1. Tanımlı readiness state'leri dene
            var readyDefUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/readiness-state-definitions";
            using var req = new HttpRequestMessage(HttpMethod.Get, readyDefUrl);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var res = await client.SendAsync(req, ct);
            if (res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("results", out var rdArray) && rdArray.GetArrayLength() > 0)
                {
                    var firstRd = rdArray[0];
                    if (firstRd.TryGetProperty("readiness_state_id", out var rsIdProp))
                    {
                        return rsIdProp.GetInt64();
                    }
                }
            }

            // 2. Fallback: Aktif ilanlardan birinin readiness state'ini oku
            var activeListingsUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/active?limit=30";
            using var actReq = new HttpRequestMessage(HttpMethod.Get, activeListingsUrl);
            actReq.Headers.Add("x-api-key", apiKeyHeader);
            actReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var actRes = await client.SendAsync(actReq, ct);
            if (actRes.IsSuccessStatusCode)
            {
                var actBody = await actRes.Content.ReadAsStringAsync(ct);
                using var actDoc = JsonDocument.Parse(actBody);
                if (actDoc.RootElement.TryGetProperty("results", out var aListings) && aListings.GetArrayLength() > 0)
                {
                    foreach (var al in aListings.EnumerateArray())
                    {
                        if (al.TryGetProperty("readiness_state_id", out var rsProp) && rsProp.GetInt64() > 0)
                        {
                            return rsProp.GetInt64();
                        }
                    }
                }
            }
        }
        catch { }

        return null;
    }

    public async Task<long?> GetDefaultReturnPolicyIdAsync(string shopId, CancellationToken ct)
    {
        try
        {
            var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);

            // 1. Resmi iade politikaları uç noktasından dene
            var policiesUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/policies/return";
            using var req = new HttpRequestMessage(HttpMethod.Get, policiesUrl);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var res = await _httpClient.SendAsync(req, ct);
            if (res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("results", out var rpArray) && rpArray.GetArrayLength() > 0)
                {
                    foreach (var rp in rpArray.EnumerateArray())
                    {
                        if (rp.TryGetProperty("return_policy_id", out var rpIdProp) &&
                            rpIdProp.ValueKind == JsonValueKind.Number &&
                            rpIdProp.TryGetInt64(out var id) &&
                            id > 0)
                        {
                            return id;
                        }
                    }
                }
            }

            // 2. Fallback: Aktif ilanlardan kullanılan return_policy_id değerini oku
            var activeListingsUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/active?limit=30";
            using var actReq = new HttpRequestMessage(HttpMethod.Get, activeListingsUrl);
            actReq.Headers.Add("x-api-key", apiKeyHeader);
            actReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var actRes = await _httpClient.SendAsync(actReq, ct);
            if (actRes.IsSuccessStatusCode)
            {
                var actBody = await actRes.Content.ReadAsStringAsync(ct);
                using var actDoc = JsonDocument.Parse(actBody);
                if (actDoc.RootElement.TryGetProperty("results", out var aListings) && aListings.GetArrayLength() > 0)
                {
                    foreach (var al in aListings.EnumerateArray())
                    {
                        if (al.TryGetProperty("return_policy_id", out var rpProp) &&
                            rpProp.ValueKind == JsonValueKind.Number &&
                            rpProp.TryGetInt64(out var id) &&
                            id > 0)
                        {
                            return id;
                        }
                    }
                }
            }
        }
        catch { }

        return null;
    }

    public async Task<string> GetShopListingsRawJsonAsync(string shopId, int limit, CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var clampedLimit = Math.Clamp(limit, 1, 100);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/active?limit={clampedLimit}&sort_on=updated&sort_order=desc&includes=Images";

        using var response = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-api-key", apiKeyHeader);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            return _httpClient.SendAsync(req, tokenCt);
        }, cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }

        if ((int)response.StatusCode != 429)
        {
            var fallbackUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/active?limit={clampedLimit}&sort_on=updated&sort_order=desc";
            using var fbResp = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
            {
                var fbReq = new HttpRequestMessage(HttpMethod.Get, fallbackUrl);
                fbReq.Headers.Add("x-api-key", apiKeyHeader);
                fbReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                return _httpClient.SendAsync(fbReq, tokenCt);
            }, cancellationToken);
            if (fbResp.IsSuccessStatusCode)
            {
                return await fbResp.Content.ReadAsStringAsync(cancellationToken);
            }
        }

        var err = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException($"Etsy API hatası (HTTP {(int)response.StatusCode}): {err}", null, response.StatusCode);
    }

    public async Task<string?> GetListingImagesRawJsonAsync(long listingId, string shopId, CancellationToken cancellationToken = default)
    {
        try
        {
            var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
            var imgReqUrl = $"https://api.etsy.com/v3/application/listings/{listingId}/images";
            using var imgResp = await EtsyOutboundGate.SendAsync(shopId, tokenCt =>
            {
                var imgReq = new HttpRequestMessage(HttpMethod.Get, imgReqUrl);
                imgReq.Headers.Add("x-api-key", apiKeyHeader);
                imgReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                return _httpClient.SendAsync(imgReq, tokenCt);
            }, cancellationToken);

            if (imgResp.IsSuccessStatusCode)
            {
                return await imgResp.Content.ReadAsStringAsync(cancellationToken);
            }
        }
        catch { }

        return null;
    }

    public async Task<(bool Success, string Body, string? ErrorMessage)> UpdateListingRawAsync(
        string shopId,
        string listingId,
        IEnumerable<KeyValuePair<string, string>> formFields,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var patchUrl = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}";

        using var patchReq = new HttpRequestMessage(new HttpMethod("PATCH"), patchUrl)
        {
            Content = new FormUrlEncodedContent(formFields)
        };
        patchReq.Headers.Add("x-api-key", apiKeyHeader);
        patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var patchRes = await _httpClient.SendAsync(patchReq, cancellationToken);
        var patchBody = await patchRes.Content.ReadAsStringAsync(cancellationToken);

        if (!patchRes.IsSuccessStatusCode)
        {
            return (false, patchBody, $"Etsy güncelleme başarısız (HTTP {(int)patchRes.StatusCode}): {patchBody}");
        }

        return (true, patchBody, null);
    }

    public async Task<IReadOnlyList<EtsyShopReviewDto>> GetShopReviewsAsync(
        string shopId,
        int limit = 100,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var safeLimit = Math.Clamp(limit, 1, 100);
        var safeOffset = Math.Max(0, offset);
        var url = $"https://api.etsy.com/v3/application/shops/{Uri.EscapeDataString(shopId)}/reviews?limit={safeLimit}&offset={safeOffset}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        if (!string.IsNullOrWhiteSpace(accessToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        var body = await res.Content.ReadAsStringAsync(cancellationToken);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"Etsy Reviews API hatası (HTTP {(int)res.StatusCode}): {body}");

        var list = new List<EtsyShopReviewDto>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in results.EnumerateArray())
        {
            long sId = TryGetLong(el, "shop_id");
            long listingId = TryGetLong(el, "listing_id");
            long txId = TryGetLong(el, "transaction_id");
            long buyerId = TryGetLong(el, "buyer_user_id");
            int rating = el.TryGetProperty("rating", out var rEl) && rEl.ValueKind == JsonValueKind.Number ? rEl.GetInt32() : 5;
            string review = el.TryGetProperty("review", out var revEl) ? revEl.GetString() ?? "" : "";
            string lang = el.TryGetProperty("language", out var lEl) ? lEl.GetString() ?? "en" : "en";
            long ts = TryGetLong(el, "create_timestamp");
            var createdAt = ts > 0 ? DateTimeOffset.FromUnixTimeSeconds(ts) : DateTimeOffset.UtcNow;

            list.Add(new EtsyShopReviewDto(sId, listingId, txId, buyerId, rating, review, lang, createdAt));
        }

        return list;
    }

    public async Task<IReadOnlyList<EtsyListingVideoDto>> GetListingVideosAsync(
        long listingId,
        string shopId,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/listings/{listingId}/videos";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        if (!string.IsNullOrWhiteSpace(accessToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        if (!res.IsSuccessStatusCode)
            return Array.Empty<EtsyListingVideoDto>();

        var body = await res.Content.ReadAsStringAsync(cancellationToken);
        var list = new List<EtsyListingVideoDto>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in results.EnumerateArray())
        {
            list.Add(ParseVideoElement(el, listingId));
        }

        return list;
    }

    public async Task<(bool Success, EtsyListingVideoDto? Video, string? ErrorMessage)> UploadListingVideoAsync(
        string shopId,
        long listingId,
        byte[] videoBytes,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{Uri.EscapeDataString(shopId)}/listings/{listingId}/videos";

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(videoBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "video", fileName);
        form.Add(new StringContent(fileName), "name");

        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        var body = await res.Content.ReadAsStringAsync(cancellationToken);
        if (!res.IsSuccessStatusCode)
            return (false, null, $"Etsy Video yükleme hatası (HTTP {(int)res.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var dto = ParseVideoElement(doc.RootElement, listingId);
        return (true, dto, null);
    }

    public async Task<(bool Success, string? ErrorMessage)> DeleteListingVideoAsync(
        string shopId,
        long listingId,
        long videoId,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{Uri.EscapeDataString(shopId)}/listings/{listingId}/videos/{videoId}";

        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(cancellationToken);
            return (false, $"Etsy Video silme hatası (HTTP {(int)res.StatusCode}): {body}");
        }

        return (true, null);
    }

    public async Task<IReadOnlyList<EtsyShippingProfileSummaryDto>> GetShopShippingProfilesAsync(
        string shopId,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{Uri.EscapeDataString(shopId)}/shipping-profiles";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        if (!res.IsSuccessStatusCode)
            return Array.Empty<EtsyShippingProfileSummaryDto>();

        var body = await res.Content.ReadAsStringAsync(cancellationToken);
        var list = new List<EtsyShippingProfileSummaryDto>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in results.EnumerateArray())
        {
            long id = TryGetLong(el, "shipping_profile_id");
            if (id <= 0) continue;
            string title = el.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? $"Profil #{id}" : $"Profil #{id}";
            int minDays = el.TryGetProperty("min_processing_days", out var minEl) && minEl.ValueKind == JsonValueKind.Number ? minEl.GetInt32() : 0;
            int maxDays = el.TryGetProperty("max_processing_days", out var maxEl) && maxEl.ValueKind == JsonValueKind.Number ? maxEl.GetInt32() : 0;
            string label = el.TryGetProperty("processing_days_display_label", out var lEl) ? lEl.GetString() ?? $"{minDays}-{maxDays} gün" : $"{minDays}-{maxDays} gün";
            list.Add(new EtsyShippingProfileSummaryDto(id, title, minDays, maxDays, label));
        }

        return list;
    }

    public async Task<IReadOnlyList<EtsyReadinessStateSummaryDto>> GetShopReadinessStatesAsync(
        string shopId,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, cancellationToken);
        var url = $"https://api.etsy.com/v3/application/shops/{Uri.EscapeDataString(shopId)}/readiness-state-definitions";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, cancellationToken);
        if (!res.IsSuccessStatusCode)
            return Array.Empty<EtsyReadinessStateSummaryDto>();

        var body = await res.Content.ReadAsStringAsync(cancellationToken);
        var list = new List<EtsyReadinessStateSummaryDto>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in results.EnumerateArray())
        {
            long id = TryGetLong(el, "readiness_state_id");
            if (id <= 0) continue;
            string state = el.TryGetProperty("readiness_state", out var sEl) ? sEl.GetString() ?? "made_to_order" : "made_to_order";
            int minT = el.TryGetProperty("min_processing_time", out var minEl) && minEl.ValueKind == JsonValueKind.Number ? minEl.GetInt32() : 0;
            int maxT = el.TryGetProperty("max_processing_time", out var maxEl) && maxEl.ValueKind == JsonValueKind.Number ? maxEl.GetInt32() : 0;
            string unit = el.TryGetProperty("processing_time_unit", out var uEl) ? uEl.GetString() ?? "days" : "days";
            list.Add(new EtsyReadinessStateSummaryDto(id, state, minT, maxT, unit));
        }

        return list;
    }

    public async Task<IReadOnlyList<EtsyTaxonomyPropertyDto>> GetTaxonomyPropertiesAsync(
        long taxonomyId,
        string? shopId = null,
        CancellationToken ct = default)
    {
        var effectiveShopId = string.IsNullOrWhiteSpace(shopId) ? "53236321" : shopId.Trim();
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(effectiveShopId, ct);
        var url = $"https://api.etsy.com/v3/application/seller-taxonomy/nodes/{taxonomyId}/properties";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("x-api-key", apiKeyHeader);
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        using var res = await _httpClient.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Etsy taxonomy properties alınamadı (HTTP {(int)res.StatusCode}): {body}");
        }

        var list = new List<EtsyTaxonomyPropertyDto>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var el in results.EnumerateArray())
        {
            long propId = TryGetLong(el, "property_id");
            if (propId <= 0) continue;

            string name = el.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
            string displayName = el.TryGetProperty("display_name", out var dEl) ? dEl.GetString() ?? name : name;
            bool isRequired = el.TryGetProperty("is_required", out var rEl) && rEl.ValueKind == JsonValueKind.True;
            bool supportsAttributes = el.TryGetProperty("supports_attributes", out var saEl) && saEl.ValueKind == JsonValueKind.True;
            bool isMultivalued = el.TryGetProperty("is_multivalued", out var mvEl) && mvEl.ValueKind == JsonValueKind.True;
            int? maxValues = el.TryGetProperty("max_values_allowed", out var maxEl) && maxEl.ValueKind == JsonValueKind.Number
                ? maxEl.GetInt32()
                : null;

            var options = new List<EtsyTaxonomyPropertyOptionDto>();
            if (el.TryGetProperty("possible_values", out var pvEl) && pvEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var opt in pvEl.EnumerateArray())
                {
                    long valId = TryGetLong(opt, "value_id");
                    string optName = opt.TryGetProperty("name", out var onEl) ? onEl.GetString() ?? "" : "";
                    long? scaleId = opt.TryGetProperty("scale_id", out var scEl) && scEl.ValueKind == JsonValueKind.Number
                        ? scEl.GetInt64()
                        : null;
                    if (valId > 0 && !string.IsNullOrWhiteSpace(optName))
                    {
                        options.Add(new EtsyTaxonomyPropertyOptionDto(valId, optName, scaleId));
                    }
                }
            }

            list.Add(new EtsyTaxonomyPropertyDto(
                PropertyId: propId,
                Name: name,
                DisplayName: string.IsNullOrWhiteSpace(displayName) ? name : displayName,
                IsRequired: isRequired,
                SupportsAttributes: supportsAttributes,
                IsMultivalued: isMultivalued,
                MaxValuesAllowed: maxValues,
                PossibleValues: options));
        }

        return list;
    }

    public async Task<(bool Success, string? ErrorMessage)> UpdateListingPropertyAsync(
        string shopId,
        long listingId,
        ListingAttributeInput attribute,
        CancellationToken ct = default)
    {
        var (accessToken, apiKeyHeader) = await PrepareAuthAsync(shopId, ct);
        var url = $"https://api.etsy.com/v3/application/shops/{shopId}/listings/{listingId}/properties/{attribute.PropertyId}";

        var formDict = new List<KeyValuePair<string, string>>();
        if (attribute.ValueIds != null)
        {
            foreach (var vid in attribute.ValueIds.Where(v => v > 0))
            {
                formDict.Add(new("value_ids[]", vid.ToString(CultureInfo.InvariantCulture)));
            }
        }
        if (attribute.Values != null)
        {
            foreach (var val in attribute.Values.Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                formDict.Add(new("values[]", val.Trim()));
            }
        }
        if (attribute.ScaleId.HasValue && attribute.ScaleId.Value > 0)
        {
            formDict.Add(new("scale_id", attribute.ScaleId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (formDict.Count == 0)
        {
            return (true, null);
        }

        using var req = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = new FormUrlEncodedContent(formDict)
        };
        req.Headers.Add("x-api-key", apiKeyHeader);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _httpClient.SendAsync(req, ct);
        if (res.IsSuccessStatusCode)
        {
            return (true, null);
        }

        var body = await res.Content.ReadAsStringAsync(ct);
        return (false, $"HTTP {(int)res.StatusCode}: {body}");
    }

    private static EtsyListingVideoDto ParseVideoElement(JsonElement el, long listingId)
    {
        long videoId = TryGetLong(el, "video_id");
        int height = el.TryGetProperty("height", out var hEl) && hEl.ValueKind == JsonValueKind.Number ? hEl.GetInt32() : 0;
        int width = el.TryGetProperty("width", out var wEl) && wEl.ValueKind == JsonValueKind.Number ? wEl.GetInt32() : 0;
        string thumb = el.TryGetProperty("thumbnail_url", out var tEl) ? tEl.GetString() ?? "" : "";
        string videoUrl = el.TryGetProperty("video_url", out var vEl) ? vEl.GetString() ?? "" : "";
        string state = el.TryGetProperty("video_state", out var sEl) ? sEl.GetString() ?? "active" : "active";
        return new EtsyListingVideoDto(videoId, listingId, height, width, thumb, videoUrl, state);
    }

    private static long TryGetLong(JsonElement el, string propName)
    {
        if (!el.TryGetProperty(propName, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v)) return v;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out var vs)) return vs;
        return 0;
    }
}
