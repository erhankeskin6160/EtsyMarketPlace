namespace EtsyMarketPlace.Domain.Shipping;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public static class NavlungoShippingApiEndpoints
{
    public const string DefaultScope =
        "shipping_rates_write shipping_shipments_write shipping_shipments_read shipping_labels_write";

    public static string GetIdentityTokenUrl(NavlungoEnvironment env) =>
        env == NavlungoEnvironment.Production
            ? "https://identity.navlungo.com/connect/token"
            : "https://identity-qa.navlungo.com/connect/token";

    public static string GetApiBaseUrl(NavlungoEnvironment env) =>
        NavlungoEnvironmentHelper.GetApiBaseUrl(env);
}

public sealed class NavlungoShippingSenderAddress
{
    [JsonPropertyName("contactName")]
    public string ContactName { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyName { get; set; }

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = "TR";

    [JsonPropertyName("stateCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StateCode { get; set; }

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("town")]
    public string Town { get; set; } = string.Empty;

    [JsonPropertyName("postalCode")]
    public string PostalCode { get; set; } = string.Empty;

    /// <summary>10–30 karakter.</summary>
    [JsonPropertyName("firstLine")]
    public string FirstLine { get; set; } = string.Empty;

    [JsonPropertyName("secondLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecondLine { get; set; }

    [JsonPropertyName("thirdLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThirdLine { get; set; }

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("phoneCode")]
    public string PhoneCode { get; set; } = "+90";

    [JsonPropertyName("phoneNumber")]
    public string PhoneNumber { get; set; } = string.Empty;

    [JsonPropertyName("identificationNumber")]
    public string IdentificationNumber { get; set; } = string.Empty;

    [JsonPropertyName("taxOffice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxOffice { get; set; }

    /// <summary>
    /// senderShippingAddress için fatura-özel TaxOffice alanını temizleyerek güvenli gönderici adresi kopyası üretir.
    /// </summary>
    public NavlungoShippingSenderAddress ToShippingOnlyCopy() => new()
    {
        ContactName = ContactName,
        CompanyName = CompanyName,
        CountryCode = CountryCode,
        StateCode = StateCode,
        City = City,
        Town = Town,
        PostalCode = PostalCode,
        FirstLine = FirstLine,
        SecondLine = SecondLine,
        ThirdLine = ThirdLine,
        Email = Email,
        PhoneCode = PhoneCode,
        PhoneNumber = PhoneNumber,
        IdentificationNumber = IdentificationNumber,
        TaxOffice = null
    };

    public bool IsComplete => GetMissingFields().Count == 0;

    public IReadOnlyList<string> GetMissingFields()
    {
        var missing = new List<string>();
        string contact = (ContactName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(contact)) missing.Add("Ad Soyad");
        else if (contact.Length is < 5 or > 50) missing.Add("Ad Soyad (5-50 karakter)");

        string city = (City ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(city)) missing.Add("Şehir");
        else if (city.Length > 50) missing.Add("Şehir (en fazla 50 karakter)");

        string town = (Town ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(town)) missing.Add("İlçe");
        else if (town.Length > 128) missing.Add("İlçe (en fazla 128 karakter)");

        string postal = (PostalCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(postal)) missing.Add("Posta Kodu");
        else if (postal.Length > 32) missing.Add("Posta Kodu (en fazla 32 karakter)");

        string line1 = (FirstLine ?? string.Empty).Trim();
        if (line1.Length is < 10 or > 30) missing.Add("Adres Satırı 1 (10-30 karakter)");

        if (string.IsNullOrWhiteSpace(Email)) missing.Add("E-posta");

        string phone = (PhoneNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(phone)) missing.Add("Telefon");
        else if (phone.Length is < 5 or > 21) missing.Add("Telefon (5-21 karakter)");

        string idNum = (IdentificationNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(idNum))
        {
            missing.Add("TCKN / VKN");
        }
        else if (string.Equals((CountryCode ?? "TR").Trim(), "TR", StringComparison.OrdinalIgnoreCase))
        {
            string digits = new string(idNum.Where(char.IsDigit).ToArray());
            bool isCorporate = !string.IsNullOrWhiteSpace(CompanyName);
            int expectedLen = isCorporate ? 10 : 11;
            if (digits.Length != expectedLen || digits.Length != idNum.Length)
            {
                missing.Add(isCorporate ? "VKN (10 haneli rakam)" : "TCKN (11 haneli rakam)");
            }
        }
        else if (idNum.Length > 64)
        {
            missing.Add("Kimlik/Vergi No (en fazla 64 karakter)");
        }

        return missing;
    }
}

public sealed class NavlungoShippingReceiverAddress
{
    [JsonPropertyName("contactName")]
    public string ContactName { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyName { get; set; }

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = "US";

    [JsonPropertyName("stateCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StateCode { get; set; }

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("postalCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostalCode { get; set; }

    [JsonPropertyName("firstLine")]
    public string FirstLine { get; set; } = string.Empty;

    [JsonPropertyName("secondLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecondLine { get; set; }

    [JsonPropertyName("thirdLine")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThirdLine { get; set; }

    [JsonPropertyName("email")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }

    [JsonPropertyName("phoneCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhoneCode { get; set; }

    [JsonPropertyName("phoneNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhoneNumber { get; set; }

    [JsonPropertyName("identificationNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdentificationNumber { get; set; }
}

public sealed class NavlungoShippingProductDto
{
    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("hsCode")]
    public string HsCode { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public int Quantity { get; set; } = 1;

    [JsonPropertyName("unitPrice")]
    public decimal UnitPrice { get; set; } = 10.00m;

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("originCountry")]
    public string OriginCountry { get; set; } = "TR";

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

public sealed class NavlungoShippingPackageDto
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "box";

    [JsonPropertyName("quantity")]
    public int Quantity { get; set; } = 1;

    [JsonPropertyName("weight")]
    public decimal Weight { get; set; } = 0.4m;

    [JsonPropertyName("length")]
    public decimal Length { get; set; } = 20m;

    [JsonPropertyName("width")]
    public decimal Width { get; set; } = 15m;

    [JsonPropertyName("height")]
    public decimal Height { get; set; } = 10m;
}

public sealed class NavlungoShippingRatesRequest
{
    [JsonPropertyName("shipmentType")]
    public string ShipmentType { get; set; } = "sales";

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("weightUnit")]
    public string WeightUnit { get; set; } = "kg";

    [JsonPropertyName("dimensionUnit")]
    public string DimensionUnit { get; set; } = "cm";

    [JsonPropertyName("iossNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IossNumber { get; set; }

    [JsonPropertyName("senderShippingAddress")]
    public NavlungoShippingSenderAddress SenderShippingAddress { get; set; } = new();

    [JsonPropertyName("senderInvoiceAddress")]
    public NavlungoShippingSenderAddress SenderInvoiceAddress { get; set; } = new();

    [JsonPropertyName("receiverAddress")]
    public NavlungoShippingReceiverAddress ReceiverAddress { get; set; } = new();

    [JsonPropertyName("products")]
    public List<NavlungoShippingProductDto> Products { get; set; } = new();

    [JsonPropertyName("packages")]
    public List<NavlungoShippingPackageDto> Packages { get; set; } = new();
}

public sealed class NavlungoShippingRateServiceDto
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("isRequired")]
    public bool IsRequired { get; set; }
}

public sealed class NavlungoShippingRateDto
{
    [JsonPropertyName("rateId")]
    public Guid RateId { get; set; }

    [JsonPropertyName("price")]
    public decimal Price { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("serviceType")]
    public string ServiceType { get; set; } = string.Empty;

    [JsonPropertyName("carrier")]
    public string Carrier { get; set; } = string.Empty;

    [JsonPropertyName("minTransitTime")]
    public int? MinTransitTime { get; set; }

    [JsonPropertyName("maxTransitTime")]
    public int? MaxTransitTime { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("chargeableWeight")]
    public decimal ChargeableWeight { get; set; }

    [JsonPropertyName("services")]
    public List<NavlungoShippingRateServiceDto> Services { get; set; } = new();
}

public sealed class NavlungoShippingRatesResponse
{
    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("searchId")]
    public Guid SearchId { get; set; }

    [JsonPropertyName("rates")]
    public List<NavlungoShippingRateDto> Rates { get; set; } = new();
}

public sealed class NavlungoShippingCreateShipmentRequest
{
    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("searchId")]
    public Guid SearchId { get; set; }

    [JsonPropertyName("rateId")]
    public Guid RateId { get; set; }

    [JsonPropertyName("selectedServices")]
    public List<string> SelectedServices { get; set; } = new();
}

public sealed class NavlungoShippingCreateShipmentResponse
{
    [JsonPropertyName("shipmentId")]
    public Guid ShipmentId { get; set; }

    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("trackingNumber")]
    public string TrackingNumber { get; set; } = string.Empty;

    [JsonPropertyName("trackingUrl")]
    public string TrackingUrl { get; set; } = string.Empty;

    [JsonPropertyName("packageLabels")]
    public List<string> PackageLabels { get; set; } = new();

    [JsonPropertyName("totalPrice")]
    public decimal TotalPrice { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";

    [JsonPropertyName("chargeableWeight")]
    public decimal ChargeableWeight { get; set; }
}

public sealed class NavlungoShippingLabelFileDto
{
    [JsonPropertyName("contentType")]
    public string ContentType { get; set; } = "application/pdf";

    [JsonPropertyName("base64")]
    public string Base64 { get; set; } = string.Empty;
}

public sealed class NavlungoShippingCreateLabelResponse
{
    [JsonPropertyName("trackingNumber")]
    public string TrackingNumber { get; set; } = string.Empty;

    [JsonPropertyName("lastMileTrackingNumber")]
    public string? LastMileTrackingNumber { get; set; }

    [JsonPropertyName("lastMileCarrier")]
    public string? LastMileCarrier { get; set; }

    [JsonPropertyName("created")]
    public bool Created { get; set; }

    [JsonPropertyName("label")]
    public NavlungoShippingLabelFileDto? Label { get; set; }
}

/// <summary>
/// GET api/shipping/v1/shipments/{reference}/etgb/download-url yanıt modeli (shipment.md).
/// </summary>
public sealed class NavlungoShippingEtgbDownloadResponse
{
    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("etgbNumber")]
    public string EtgbNumber { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string? FileName { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }
}

/// <summary>
/// POST api/shipping/v1/shipments/{reference}/void yanıt modeli (shipment.md).
/// </summary>
public sealed class NavlungoShippingVoidResponse
{
    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("cancelledAt")]
    public string CancelledAt { get; set; } = string.Empty;
}

/// <summary>
/// GET api/shipping/v1/shipments?reference={reference} yanıt modeli (shipment.md).
/// </summary>
public sealed class NavlungoShippingShipmentDetailResponse
{
    [JsonPropertyName("shipmentId")]
    public Guid ShipmentId { get; set; }

    [JsonPropertyName("reference")]
    public long Reference { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("trackingNumber")]
    public string? TrackingNumber { get; set; }

    [JsonPropertyName("carrier")]
    public string? Carrier { get; set; }

    [JsonPropertyName("serviceType")]
    public string? ServiceType { get; set; }

    [JsonPropertyName("price")]
    public NavlungoShippingPriceDto? Price { get; set; }

    [JsonPropertyName("chargeableWeight")]
    public decimal ChargeableWeight { get; set; }

    [JsonPropertyName("warehouseArrivalDate")]
    public string? WarehouseArrivalDate { get; set; }

    [JsonPropertyName("dispatchDate")]
    public string? DispatchDate { get; set; }

    [JsonPropertyName("iossNumber")]
    public string? IossNumber { get; set; }

    [JsonPropertyName("senderAddress")]
    public NavlungoShippingDetailAddressDto SenderAddress { get; set; } = new();

    [JsonPropertyName("receiverAddress")]
    public NavlungoShippingDetailAddressDto ReceiverAddress { get; set; } = new();

    [JsonPropertyName("products")]
    public List<NavlungoShippingDetailProductDto> Products { get; set; } = new();

    [JsonPropertyName("packages")]
    public List<NavlungoShippingDetailPackageDto> Packages { get; set; } = new();

    [JsonPropertyName("packageLabels")]
    public List<string>? PackageLabels { get; set; }
}

public sealed class NavlungoShippingPriceDto
{
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";
}

public sealed class NavlungoShippingDetailAddressDto
{
    [JsonPropertyName("contactName")] public string ContactName { get; set; } = string.Empty;
    [JsonPropertyName("companyName")] public string? CompanyName { get; set; }
    [JsonPropertyName("countryCode")] public string CountryCode { get; set; } = string.Empty;
    [JsonPropertyName("stateCode")] public string? StateCode { get; set; }
    [JsonPropertyName("postalCode")] public string? PostalCode { get; set; }
    [JsonPropertyName("city")] public string City { get; set; } = string.Empty;
    [JsonPropertyName("town")] public string? Town { get; set; }
    [JsonPropertyName("firstLine")] public string FirstLine { get; set; } = string.Empty;
    [JsonPropertyName("secondLine")] public string? SecondLine { get; set; }
    [JsonPropertyName("thirdLine")] public string? ThirdLine { get; set; }
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("phoneCode")] public string? PhoneCode { get; set; }
    [JsonPropertyName("phoneNumber")] public string? PhoneNumber { get; set; }
}

public sealed class NavlungoShippingDetailProductDto
{
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("hsCode")] public string HsCode { get; set; } = string.Empty;
    [JsonPropertyName("originCountryCode")] public string OriginCountryCode { get; set; } = string.Empty;
    [JsonPropertyName("unitPrice")] public decimal UnitPrice { get; set; }
    [JsonPropertyName("currency")] public string Currency { get; set; } = "USD";
    [JsonPropertyName("quantity")] public int Quantity { get; set; }
}

public sealed class NavlungoShippingDetailPackageDto
{
    [JsonPropertyName("type")] public string Type { get; set; } = "box";
    [JsonPropertyName("weight")] public decimal Weight { get; set; }
    [JsonPropertyName("length")] public decimal? Length { get; set; }
    [JsonPropertyName("height")] public decimal? Height { get; set; }
    [JsonPropertyName("width")] public decimal? Width { get; set; }
}

/// <summary>
/// GET api/shipping/v1/shipments/{reference}/tracking yanıt modeli (cargoTracking.md).
/// </summary>
public sealed class NavlungoShippingTrackingResponse
{
    [JsonPropertyName("reference")] public long Reference { get; set; }
    [JsonPropertyName("trackingNumber")] public string TrackingNumber { get; set; } = string.Empty;
    [JsonPropertyName("lastMileTrackingNumber")] public string? LastMileTrackingNumber { get; set; }
    [JsonPropertyName("originCountry")] public string OriginCountry { get; set; } = string.Empty;
    [JsonPropertyName("destinationCountry")] public string DestinationCountry { get; set; } = string.Empty;
    [JsonPropertyName("pickupDate")] public string? PickupDate { get; set; }
    [JsonPropertyName("expectedDeliveryDate")] public string? ExpectedDeliveryDate { get; set; }
    [JsonPropertyName("carrier")] public string Carrier { get; set; } = string.Empty;
    [JsonPropertyName("originLocation")] public string OriginLocation { get; set; } = string.Empty;
    [JsonPropertyName("destinationLocation")] public string DestinationLocation { get; set; } = string.Empty;
    [JsonPropertyName("checkpoints")] public List<NavlungoShippingTrackingCheckpointDto> Checkpoints { get; set; } = new();
}

public sealed class NavlungoShippingTrackingCheckpointDto
{
    [JsonPropertyName("checkpointTime")] public string CheckpointTime { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("subStatusMessage")] public string SubStatusMessage { get; set; } = string.Empty;
    [JsonPropertyName("subStatusDescription")] public string? SubStatusDescription { get; set; }
    [JsonPropertyName("country")] public string? Country { get; set; }
    [JsonPropertyName("city")] public string? City { get; set; }
    [JsonPropertyName("zip")] public string? Zip { get; set; }
    [JsonPropertyName("location")] public string? Location { get; set; }
}

/// <summary>
/// POST api/shipping/v1/shipments/{reference}/documents istek modeli (shipment.md).
/// </summary>
public sealed class NavlungoShippingUploadDocumentsRequest
{
    [JsonPropertyName("documents")]
    public List<NavlungoShippingDocumentInputDto> Documents { get; set; } = new();
}

public sealed class NavlungoShippingDocumentInputDto
{
    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("eArchiveInfo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NavlungoShippingEArchiveInfoDto? EArchiveInfo { get; set; }
}

public sealed class NavlungoShippingEArchiveInfoDto
{
    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    /// <summary>Tam 16 karakter e-Arşiv fatura numarası.</summary>
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;
}

/// <summary>
/// POST api/shipping/v1/shipments/{reference}/documents yanıt modeli (shipment.md).
/// </summary>
public sealed class NavlungoShippingUploadDocumentsResponse
{
    [JsonPropertyName("documents")]
    public List<NavlungoShippingDocumentUploadInfoDto> Documents { get; set; } = new();

    [JsonPropertyName("alreadyExistingFileNames")]
    public List<string> AlreadyExistingFileNames { get; set; } = new();
}

public sealed class NavlungoShippingDocumentUploadInfoDto
{
    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("contentType")] public string ContentType { get; set; } = string.Empty;
    [JsonPropertyName("uploadUrl")] public string UploadUrl { get; set; } = string.Empty;
}

/// <summary>
/// Kullanıcının çözümlenmiş (in-memory) Resmî Navlungo Shipping API kimlik bilgileri.
/// </summary>
public sealed class NavlungoShippingCredentialsState
{
    public string UserId { get; set; } = string.Empty;
    public NavlungoEnvironment Environment { get; set; } = NavlungoEnvironment.Qa;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public NavlungoShippingSenderAddress? SenderAddress { get; set; }
    public bool IsVerified { get; set; }
    public DateTime? LastTestedAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public bool HasCredentials => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    public bool HasCompleteSenderAddress => SenderAddress?.IsComplete == true;
}

/// <summary>
/// Navlungo Shipping API v1 HS kodu ve telefon ayrıştırma yardımcıları (rates.md sözleşmesi).
/// </summary>
public static class NavlungoShippingFormatHelper
{
    /// <summary>
    /// Alıcı US ise ABD noktalı HTS (XXXX.XX.XX.XX), diğer ülkelerde 12 haneli TR GTİP üretir.
    /// </summary>
    public static string FormatHsCode(string? rawHsCode, string? receiverCountryCode)
    {
        string digits = new string((rawHsCode ?? string.Empty).Where(char.IsDigit).ToArray());
        if (string.IsNullOrWhiteSpace(digits))
            digits = "3926400000";

        string country = (receiverCountryCode ?? "US").Trim().ToUpperInvariant();
        if (country == "US")
        {
            string ten = digits.Length >= 10 ? digits[..10] : digits.PadRight(10, '0');
            return $"{ten[..4]}.{ten[4..6]}.{ten[6..8]}.{ten[8..10]}";
        }

        return digits.Length >= 12 ? digits[..12] : digits.PadRight(12, '0');
    }

    /// <summary>
    /// "+1 480-555-0199" veya "+905321234567" gibi telefonları (phoneCode, phoneNumber) çiftine ayırır.
    /// </summary>
    public static (string PhoneCode, string PhoneNumber) SplitPhone(string? rawPhone, string? countryCode)
    {
        string country = (countryCode ?? "US").Trim().ToUpperInvariant();
        string defaultCode = country switch
        {
            "TR" => "+90",
            "US" or "CA" => "+1",
            "GB" or "UK" => "+44",
            "DE" => "+49",
            "FR" => "+33",
            "NL" => "+31",
            "IT" => "+39",
            "ES" => "+34",
            "AU" => "+61",
            _ => "+1"
        };

        string digits = new string((rawPhone ?? string.Empty).Where(char.IsDigit).ToArray());
        if (string.IsNullOrWhiteSpace(digits))
            return (defaultCode, country == "TR" ? "5321234567" : "4805550199");

        string codeDigits = defaultCode.TrimStart('+');
        if (digits.StartsWith("00", StringComparison.Ordinal))
            digits = digits[2..];

        if (digits.StartsWith(codeDigits, StringComparison.Ordinal) && digits.Length > codeDigits.Length + 5)
        {
            digits = digits[codeDigits.Length..];
        }
        else if (country == "TR" && digits.StartsWith('0') && digits.Length == 11)
        {
            digits = digits[1..];
        }

        if (digits.Length > 21) digits = digits[..21];
        if (digits.Length < 5) digits = country == "TR" ? "5321234567" : "4805550199";

        return (defaultCode, digits);
    }

    public static string NormalizeAddressLine(string? raw, int minLen = 10, int maxLen = 30, string fallback = "Main Street No 1")
    {
        string cleaned = (raw ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = fallback;

        if (cleaned.Length < minLen)
            cleaned = $"{cleaned}, Center".Trim();

        if (cleaned.Length < minLen)
            cleaned = cleaned.PadRight(minLen, '.');

        return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen].TrimEnd();
    }

    private static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "EUR", "USD", "TRY", "GBP", "CAD", "SAR"
    };

    /// <summary>
    /// Shipping API v1 contactName sınırı: 5–50 karakter (rates.md).
    /// </summary>
    public static string NormalizeContactName(string? raw, string fallback = "Etsy Buyer")
    {
        string cleaned = string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();
        if (cleaned.Length < 5)
            cleaned = $"{cleaned} Buyer".Trim();
        if (cleaned.Length < 5)
            cleaned = fallback;
        return cleaned.Length <= 50 ? cleaned : cleaned[..50].TrimEnd();
    }

    public static string TruncateMax(string? raw, int maxLen, string fallback = "")
    {
        string cleaned = string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();
        return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen].TrimEnd();
    }

    /// <summary>
    /// Shipping API v1 currency enum: EUR, USD, TRY, GBP, CAD, SAR (rates.md).
    /// Desteklenmeyen para birimleri USD'ye düşürülür.
    /// </summary>
    public static string NormalizeCurrency(string? rawCurrency)
    {
        string code = (rawCurrency ?? string.Empty).Trim().ToUpperInvariant();
        return SupportedCurrencies.Contains(code) ? code : "USD";
    }
}
