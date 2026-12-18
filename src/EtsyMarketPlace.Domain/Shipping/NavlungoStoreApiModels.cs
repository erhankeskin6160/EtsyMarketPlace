namespace EtsyMarketPlace.Domain.Shipping;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

/// <summary>
/// Resmî Navlungo Store API ortam ayrımı (QA ve Production tamamen izoledir).
/// </summary>
public enum NavlungoEnvironment
{
    Qa = 0,
    Production = 1
}

public static class NavlungoEnvironmentHelper
{
    public static NavlungoEnvironment Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return NavlungoEnvironment.Qa;

        string normalized = value.Trim().ToLowerInvariant();
        return normalized is "prod" or "production" or "live"
            ? NavlungoEnvironment.Production
            : NavlungoEnvironment.Qa;
    }

    public static string ToStorageString(NavlungoEnvironment env) =>
        env == NavlungoEnvironment.Production ? "Production" : "Qa";

    public static string GetAuthorizeBaseUrl(NavlungoEnvironment env) =>
        env == NavlungoEnvironment.Production
            ? "https://navlungo.com/authorize"
            : "https://qa.navlungo.com/authorize";

    public static string GetApiBaseUrl(NavlungoEnvironment env) =>
        env == NavlungoEnvironment.Production
            ? "https://api.navlungo.com"
            : "https://api-qa.navlungo.com";

    public static string GetTokenEndpointUrl(NavlungoEnvironment env) =>
        $"{GetApiBaseUrl(env)}/v1/oauth/token";
}

public static class NavlungoConnectionStatuses
{
    public const string Connected = "Connected";
    public const string NeedsStoreSetup = "NeedsStoreSetup";
    public const string ReauthRequired = "ReauthRequired";
    public const string Disconnected = "Disconnected";
}

/// <summary>
/// OAuth2 token uç noktasından (authorization_code veya refresh_token) dönen ham token sonucu.
/// </summary>
public sealed class NavlungoOAuthTokenResult
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = "Bearer";
    public int ExpiresInSeconds { get; set; }
    public DateTime AccessTokenExpiresAtUtc { get; set; } = DateTime.UtcNow;
    public string? IdToken { get; set; }
}

/// <summary>
/// Kullanıcının çözülmüş (in-memory) Resmî Navlungo Store API bağlantı durumu.
/// Asla doğrudan HTTP yanıtı veya log olarak dışa açılmaz.
/// </summary>
public sealed class NavlungoUserConnectionState
{
    public string UserId { get; set; } = string.Empty;
    public NavlungoEnvironment Environment { get; set; } = NavlungoEnvironment.Qa;
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTime AccessTokenExpiresAtUtc { get; set; } = DateTime.MinValue;
    public string StoreId { get; set; } = string.Empty;
    public string StoreName { get; set; } = string.Empty;
    public string IossNumber { get; set; } = string.Empty;
    public string ConnectionStatus { get; set; } = NavlungoConnectionStatuses.Disconnected;
    public string? LastError { get; set; }
    public DateTime ConnectedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public bool HasRefreshToken => !string.IsNullOrWhiteSpace(RefreshToken);
    public bool HasValidAccessToken => !string.IsNullOrWhiteSpace(AccessToken) && AccessTokenExpiresAtUtc > DateTime.UtcNow.AddSeconds(30);
    public bool IsUsable =>
        !string.Equals(ConnectionStatus, NavlungoConnectionStatuses.Disconnected, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(ConnectionStatus, NavlungoConnectionStatuses.ReauthRequired, StringComparison.OrdinalIgnoreCase) &&
        (HasValidAccessToken || HasRefreshToken);
}

/// <summary>
/// Resmî Navlungo Store API Address şeması (stores/v1).
/// </summary>
public sealed class NavlungoStoreAddress
{
    /// <summary>Individual veya Corporate.</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "Individual";

    [JsonPropertyName("companyName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyName { get; set; }

    [JsonPropertyName("identificationNumber")]
    public string IdentificationNumber { get; set; } = string.Empty;

    [JsonPropertyName("taxOffice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxOffice { get; set; }

    [JsonPropertyName("contactName")]
    public string ContactName { get; set; } = string.Empty;

    [JsonPropertyName("contactPhone")]
    public string ContactPhone { get; set; } = string.Empty;

    [JsonPropertyName("contactMail")]
    public string ContactMail { get; set; } = string.Empty;

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = "TR";

    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? State { get; set; }

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("town")]
    public string Town { get; set; } = string.Empty;

    [JsonPropertyName("postalCode")]
    public string PostalCode { get; set; } = string.Empty;

    /// <summary>Minimum 10, maksimum 30 karakter.</summary>
    [JsonPropertyName("firstLine")]
    public string FirstLine { get; set; } = string.Empty;

    /// <summary>Maksimum 30 karakter.</summary>
    [JsonPropertyName("secondLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecondLine { get; set; }

    /// <summary>Maksimum 30 karakter.</summary>
    [JsonPropertyName("thirdLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThirdLine { get; set; }
}

public sealed class NavlungoStoreDto
{
    [JsonPropertyName("storeId")]
    public string StoreId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("storeAddress")]
    public NavlungoStoreAddress? StoreAddress { get; set; }

    [JsonPropertyName("invoiceAddress")]
    public NavlungoStoreAddress? InvoiceAddress { get; set; }
}

public sealed class NavlungoCreateStoreRequest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; set; }

    [JsonPropertyName("storeId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StoreId { get; set; }

    [JsonPropertyName("storeAddress")]
    public NavlungoStoreAddress StoreAddress { get; set; } = new();

    [JsonPropertyName("invoiceAddress")]
    public NavlungoStoreAddress InvoiceAddress { get; set; } = new();
}

public sealed class NavlungoCreateStoreResponse
{
    [JsonPropertyName("storeId")]
    public string StoreId { get; set; } = string.Empty;
}

public sealed class NavlungoOrderReceiverAddress
{
    [JsonPropertyName("contactName")]
    public string ContactName { get; set; } = string.Empty;

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = "US";

    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? State { get; set; }

    [JsonPropertyName("town")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Town { get; set; }

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("postalCode")]
    public string PostalCode { get; set; } = string.Empty;

    [JsonPropertyName("firstLine")]
    public string FirstLine { get; set; } = string.Empty;

    [JsonPropertyName("secondLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecondLine { get; set; }

    [JsonPropertyName("thirdLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThirdLine { get; set; }
}

public sealed class NavlungoOrderItemDto
{
    [JsonPropertyName("quantity")]
    public int Quantity { get; set; } = 1;

    [JsonPropertyName("price")]
    public decimal Price { get; set; } = 10.00m;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("sku")]
    public string Sku { get; set; } = string.Empty;

    [JsonPropertyName("hsCode")]
    public string HsCode { get; set; } = "39264000";

    [JsonPropertyName("merchantProductIdentifier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MerchantProductIdentifier { get; set; }

    [JsonPropertyName("nonStandardisedManufacturerProductIdentifier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NonStandardisedManufacturerProductIdentifier { get; set; }

    [JsonPropertyName("standardisedManufacturerProductIdentifier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StandardisedManufacturerProductIdentifier { get; set; }
}

public sealed class NavlungoOrderPackageDto
{
    [JsonPropertyName("quantity")]
    public int Quantity { get; set; } = 1;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "box";

    [JsonPropertyName("weight")]
    public decimal Weight { get; set; } = 0.4m;

    [JsonPropertyName("width")]
    public decimal Width { get; set; } = 15m;

    [JsonPropertyName("length")]
    public decimal Length { get; set; } = 20m;

    [JsonPropertyName("height")]
    public decimal Height { get; set; } = 10m;
}

public sealed class NavlungoOrderPayload
{
    [JsonPropertyName("orderReference")]
    public string OrderReference { get; set; } = string.Empty;

    [JsonPropertyName("currencyCode")]
    public string CurrencyCode { get; set; } = "USD";

    [JsonPropertyName("receiverAddress")]
    public NavlungoOrderReceiverAddress ReceiverAddress { get; set; } = new();

    [JsonPropertyName("receiverEmail")]
    public string ReceiverEmail { get; set; } = string.Empty;

    [JsonPropertyName("receiverPhoneNumber")]
    public string ReceiverPhoneNumber { get; set; } = string.Empty;

    [JsonPropertyName("orderItems")]
    public List<NavlungoOrderItemDto> OrderItems { get; set; } = new();
}

public sealed class NavlungoCreateOrderQuoteRequest
{
    [JsonPropertyName("order")]
    public NavlungoOrderPayload Order { get; set; } = new();

    [JsonPropertyName("packages")]
    public List<NavlungoOrderPackageDto> Packages { get; set; } = new();

    [JsonPropertyName("shipmentType")]
    public string ShipmentType { get; set; } = "sales";
}

public sealed class NavlungoAdditionalServiceDto
{
    [JsonPropertyName("serviceCode")]
    public string ServiceCode { get; set; } = string.Empty;

    [JsonPropertyName("priceAmount")]
    public decimal PriceAmount { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("isRequired")]
    public bool IsRequired { get; set; }
}

public sealed class NavlungoStoreQuoteDto
{
    [JsonPropertyName("quoteReference")]
    public Guid QuoteReference { get; set; }

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("serviceType")]
    public string ServiceType { get; set; } = string.Empty;

    [JsonPropertyName("minTransitTime")]
    public int? MinTransitTime { get; set; }

    [JsonPropertyName("maxTransitTime")]
    public int? MaxTransitTime { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("carrier")]
    public string Carrier { get; set; } = string.Empty;

    [JsonPropertyName("additionalServices")]
    public List<NavlungoAdditionalServiceDto> AdditionalServices { get; set; } = new();
}

public sealed class NavlungoCreateOrderQuoteResponse
{
    [JsonPropertyName("searchId")]
    public Guid SearchId { get; set; }

    [JsonPropertyName("quotes")]
    public List<NavlungoStoreQuoteDto> Quotes { get; set; } = new();
}

public sealed class NavlungoShipOrderRequest
{
    [JsonPropertyName("quoteReference")]
    public Guid QuoteReference { get; set; }

    [JsonPropertyName("searchId")]
    public Guid SearchId { get; set; }

    [JsonPropertyName("selectedAdditionalServices")]
    public List<string> SelectedAdditionalServices { get; set; } = new();
}

public sealed class NavlungoShipOrderResponse
{
    [JsonPropertyName("shipmentId")]
    public Guid ShipmentId { get; set; }

    [JsonPropertyName("shipmentReference")]
    public string ShipmentReference { get; set; } = string.Empty;

    [JsonPropertyName("trackingUrl")]
    public string TrackingUrl { get; set; } = string.Empty;

    [JsonPropertyName("cargoLabels")]
    public List<string> CargoLabels { get; set; } = new();

    [JsonPropertyName("chargeableWeight")]
    public decimal? ChargeableWeight { get; set; }
}

public sealed class NavlungoCreateLabelResponse
{
    [JsonPropertyName("lastMileTrackingNumber")]
    public string LastMileTrackingNumber { get; set; } = string.Empty;
}

public sealed class NavlungoGetLabelResponse
{
    [JsonPropertyName("labelUrl")]
    public string LabelUrl { get; set; } = string.Empty;
}

public sealed class NavlungoEtgbDownloadResponse
{
    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = string.Empty;
}

public sealed class NavlungoMeasuredPackageDto
{
    public decimal Weight { get; set; }
    public decimal Width { get; set; }
    public decimal Length { get; set; }
    public decimal Height { get; set; }
    public decimal? ChargeableWeight { get; set; }
}

public sealed class NavlungoShipmentDetailResponse
{
    public string ShipmentId { get; set; } = string.Empty;
    public string ShipmentReference { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string TrackingNumber { get; set; } = string.Empty;
    public string Carrier { get; set; } = string.Empty;
    public decimal? Price { get; set; }
    public string Currency { get; set; } = "USD";
    public decimal? ChargeableWeight { get; set; }
    public List<NavlungoMeasuredPackageDto> MeasuredPackages { get; set; } = new();
}

public sealed class NavlungoTrackingCheckpointDto
{
    public string CheckpointTime { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
}

public sealed class NavlungoTrackingResponse
{
    public string TrackingNumber { get; set; } = string.Empty;
    public string Courier { get; set; } = string.Empty;
    public string CourierTrackingLink { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? SignedBy { get; set; }
    public List<NavlungoTrackingCheckpointDto> Checkpoints { get; set; } = new();
}

public sealed class NavlungoStoreApiResult<T>
{
    public bool IsSuccess { get; set; }
    public int StatusCode { get; set; }
    public T? Data { get; set; }
    public string ErrorCode { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public bool IsUnauthorized => StatusCode == 401;
    public bool IsRateLimited => StatusCode == 429;

    public static NavlungoStoreApiResult<T> Ok(T data, int statusCode = 200) => new()
    {
        IsSuccess = true,
        StatusCode = statusCode,
        Data = data
    };

    public static NavlungoStoreApiResult<T> Fail(int statusCode, string errorMessage, string errorCode = "") => new()
    {
        IsSuccess = false,
        StatusCode = statusCode,
        ErrorMessage = errorMessage,
        ErrorCode = errorCode
    };
}
