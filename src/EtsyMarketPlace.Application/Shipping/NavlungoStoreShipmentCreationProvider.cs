namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Resmî Navlungo Store API (OAuth2 Authorization Code + PKCE + Refresh Token) üzerinden
/// teklif oluşturma (createOrderQuote), sevkiyat başlatma (shipStoreOrder), etiket oluşturma/indirme
/// (createLabel + getLabel) akışını yürüten Clean Architecture sağlayıcısı.
/// OAuth2 Store API bağlı değilse ve eski portal JWT oturumu geçerliyse kontrollü olarak portal yedeğine delege eder.
/// </summary>
public sealed class NavlungoStoreShipmentCreationProvider : IShipmentCreationProvider
{
    private readonly INavlungoStoreApiClient _storeApiClient;
    private readonly INavlungoConnectionRepository _connectionRepository;
    private readonly ICurrentUserAccessor? _currentUserAccessor;
    private readonly NavlungoPortalShipmentCreationProvider? _legacyPortalFallback;
    private readonly INavlungoShippingApiClient? _shippingApiClient;
    private readonly INavlungoShippingCredentialRepository? _shippingCredentialRepository;

    public NavlungoStoreShipmentCreationProvider(
        INavlungoStoreApiClient storeApiClient,
        INavlungoConnectionRepository connectionRepository,
        ICurrentUserAccessor? currentUserAccessor = null,
        NavlungoPortalShipmentCreationProvider? legacyPortalFallback = null,
        INavlungoShippingApiClient? shippingApiClient = null,
        INavlungoShippingCredentialRepository? shippingCredentialRepository = null)
    {
        _storeApiClient = storeApiClient ?? throw new ArgumentNullException(nameof(storeApiClient));
        _connectionRepository = connectionRepository ?? throw new ArgumentNullException(nameof(connectionRepository));
        _currentUserAccessor = currentUserAccessor;
        _legacyPortalFallback = legacyPortalFallback;
        _shippingApiClient = shippingApiClient;
        _shippingCredentialRepository = shippingCredentialRepository;
    }

    public string ProviderName => "Navlungo";

    public bool IsCreationSupported => true;

    public async Task<ShipmentCreationResult> CreateShipmentAsync(
        ShipmentCreationContext context,
        CancellationToken cancellationToken = default)
    {
        if (context == null || context.Order == null)
            return Fail("Sipariş bilgisi bulunamadı.");

        string? userId = _currentUserAccessor?.UserId;

        // 0. Öncelik: Resmî Navlungo Shipping API v1 (client_credentials — Client ID + Client Secret)
        if (!string.IsNullOrWhiteSpace(userId) && _shippingApiClient != null && _shippingCredentialRepository != null)
        {
            var shippingCreds = await _shippingCredentialRepository.GetByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (shippingCreds != null && shippingCreds.HasCredentials)
            {
                return await CreateViaShippingApiV1Async(context, shippingCreds, cancellationToken).ConfigureAwait(false);
            }
        }

        NavlungoUserConnectionState? connection = null;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            connection = await _connectionRepository.GetByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        if (connection != null &&
            string.Equals(connection.ConnectionStatus, NavlungoConnectionStatuses.ReauthRequired, StringComparison.OrdinalIgnoreCase))
        {
            return Fail("Navlungo OAuth yetkisinin yenilenmesi gerekiyor. Lütfen üst menüden 'Navlungo → Navlungo ile Bağlan' ile yeniden yetkilendirin.");
        }

        if (connection == null || !connection.IsUsable)
        {
            if (_legacyPortalFallback != null && NavlungoSettingsStore.Load().IsSessionValid)
            {
                return await _legacyPortalFallback.CreateShipmentAsync(context, cancellationToken).ConfigureAwait(false);
            }

            return Fail("Navlungo hesabınız bağlı değil. Lütfen üst menüden 'Navlungo → Navlungo ile Bağlan' butonuyla tek tıkla bağlanın.");
        }

        string storeId = connection.StoreId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(storeId))
        {
            var storesRes = await _storeApiClient.GetStoresAsync(connection.UserId, cancellationToken).ConfigureAwait(false);
            var firstStore = storesRes.IsSuccess ? storesRes.Data?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.StoreId)) : null;
            if (firstStore != null)
            {
                storeId = firstStore.StoreId.Trim();
                await _connectionRepository.UpdateSelectedStoreAsync(connection.UserId, storeId, firstStore.Name, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                return Fail("Navlungo hesabınız bağlı ancak henüz gönderici mağaza kaydı bulunamadı. Lütfen Navlungo penceresinden tek seferlik 'Gönderici Mağaza & Adres Kurulumu'nu tamamlayın.");
            }
        }

        var validation = ValidateAndBuildOrderQuoteRequest(context, out var quoteRequest, out var orderReference);
        if (validation != null)
            return Fail(validation);

        // 1. Canlı Teklif Al (POST /stores/v2/{store_id}/orders)
        var quoteResponse = await _storeApiClient
            .CreateOrderQuoteAsync(connection.UserId, storeId, quoteRequest!, cancellationToken)
            .ConfigureAwait(false);

        if (!quoteResponse.IsSuccess || quoteResponse.Data == null || quoteResponse.Data.Quotes.Count == 0)
        {
            return Fail(string.IsNullOrWhiteSpace(quoteResponse.ErrorMessage)
                ? "Navlungo Store API canlı kargo teklifi döndürmedi."
                : $"Navlungo teklif hatası: {quoteResponse.ErrorMessage}");
        }

        var selectedQuote = SelectMatchingQuote(
            quoteResponse.Data.Quotes,
            context.SelectedSubCarrier,
            context.SelectedServiceCode,
            context.ServiceType);

        if (selectedQuote == null || selectedQuote.QuoteReference == Guid.Empty)
        {
            return Fail("Seçilen kargo servisine uygun geçerli Navlungo teklifi eşleştirilemedi.");
        }

        // 2. Ek hizmet (DDP) uygunluk kontrolü — store.md kuralı: teklif yanıtında olmayan ek hizmet gönderilemez.
        var selectedAdditionalServices = ResolveSelectedAdditionalServices(selectedQuote, context.IsDdp);

        // 3. Sevkiyatı Başlat (POST /stores/v2/{store_id}/orders/{order_reference}/ship)
        var shipReq = new NavlungoShipOrderRequest
        {
            QuoteReference = selectedQuote.QuoteReference,
            SearchId = quoteResponse.Data.SearchId,
            SelectedAdditionalServices = selectedAdditionalServices
        };

        var shipResponse = await _storeApiClient
            .ShipStoreOrderAsync(connection.UserId, storeId, orderReference, shipReq, cancellationToken)
            .ConfigureAwait(false);

        if (!shipResponse.IsSuccess || shipResponse.Data == null)
        {
            return Fail(string.IsNullOrWhiteSpace(shipResponse.ErrorMessage)
                ? "Navlungo sevkiyat oluşturma başarısız oldu."
                : $"Navlungo gönderi hatası: {shipResponse.ErrorMessage}");
        }

        var shipped = shipResponse.Data;
        string trackingNumber = shipped.ShipmentReference;
        string labelUrl = string.Empty;

        // 4. Barkod / Etiket Oluştur (POST /api/shipments/v1/{shipmentId}/label)
        if (shipped.ShipmentId != Guid.Empty)
        {
            var createLabelRes = await _storeApiClient
                .CreateLabelAsync(connection.UserId, shipped.ShipmentId, cancellationToken)
                .ConfigureAwait(false);

            if (createLabelRes.IsSuccess && !string.IsNullOrWhiteSpace(createLabelRes.Data?.LastMileTrackingNumber))
            {
                trackingNumber = createLabelRes.Data.LastMileTrackingNumber.Trim();
            }

            // 5. Etiket PDF URL'ini Al (GET /api/shipments/v1/{shipmentId}/label)
            var getLabelRes = await _storeApiClient
                .GetLabelAsync(connection.UserId, shipped.ShipmentId, cancellationToken)
                .ConfigureAwait(false);

            if (getLabelRes.IsSuccess && !string.IsNullOrWhiteSpace(getLabelRes.Data?.LabelUrl))
            {
                labelUrl = getLabelRes.Data.LabelUrl.Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(trackingNumber))
        {
            trackingNumber = shipped.CargoLabels.FirstOrDefault() ?? shipped.ShipmentId.ToString("N");
        }

        return new ShipmentCreationResult
        {
            IsSuccess = true,
            ShipmentId = shipped.ShipmentId != Guid.Empty ? shipped.ShipmentId.ToString() : shipped.ShipmentReference,
            TrackingNumber = trackingNumber,
            LabelUrl = labelUrl
        };
    }

    public static string? ValidateAndBuildOrderQuoteRequest(
        ShipmentCreationContext context,
        out NavlungoCreateOrderQuoteRequest? request,
        out string orderReference)
    {
        request = null;
        var order = context.Order;
        orderReference = order.ReceiptId > 0
            ? $"ETSY-{order.ReceiptId}"
            : $"ETSY-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(order.BuyerName)) missing.Add("Alıcı Adı Soyadı");
        if (string.IsNullOrWhiteSpace(order.StreetAddress)) missing.Add("Adres Satırı");
        if (string.IsNullOrWhiteSpace(order.City)) missing.Add("Şehir");
        if (string.IsNullOrWhiteSpace(order.PostalCode)) missing.Add("Posta Kodu");

        string email = order.BuyerEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email))
        {
            if (context.NotifyEtsy)
                missing.Add("Alıcı E-postası");
            else
                email = $"order.{order.ReceiptId}@etsy-buyer.com";
        }

        string phone = order.Phone?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(phone))
        {
            if (context.NotifyEtsy)
                missing.Add("Alıcı Telefonu");
            else
                phone = "+14805550199";
        }
        else if (!context.NotifyEtsy && new string(phone.Where(char.IsDigit).ToArray()) is "15551234567" or "5551234567")
        {
            phone = "+14805550199";
        }

        if (missing.Count > 0)
        {
            return "Navlungo Store API için zorunlu alanlar eksik: " + string.Join(", ", missing) +
                   ". Lütfen 'Adresi Düzenle' düğmesinden tamamlayın.";
        }

        string countryCode = string.IsNullOrWhiteSpace(order.CountryCode)
            ? "US"
            : order.CountryCode.Trim().ToUpperInvariant();
        string stateCode = order.State?.Trim().ToUpperInvariant() ?? string.Empty;

        if ((countryCode == "US" || countryCode == "CA") && string.IsNullOrWhiteSpace(stateCode))
        {
            return $"Navlungo Store API: {countryCode} ülkesi için alıcı eyalet (State) kodu zorunludur (ör. AZ, NY, CA).";
        }

        string hsDigits = new string((context.HsCode ?? string.Empty).Where(char.IsDigit).ToArray());
        if (string.IsNullOrWhiteSpace(hsDigits))
            hsDigits = "39264000";
        else if (hsDigits.Length > 10)
            hsDigits = hsDigits[..10];

        string currency = string.IsNullOrWhiteSpace(order.Currency) ? "USD" : order.Currency.Trim().ToUpperInvariant();
        var items = new List<NavlungoOrderItemDto>();
        if (order.Items != null && order.Items.Count > 0)
        {
            for (int i = 0; i < order.Items.Count; i++)
            {
                var src = order.Items[i];
                int qty = Math.Max(1, src.Quantity);
                decimal price = src.Price > 0m ? Math.Round(src.Price, 2, MidpointRounding.AwayFromZero) : 10.00m;
                items.Add(new NavlungoOrderItemDto
                {
                    Quantity = qty,
                    Price = price,
                    Description = NavlungoPortalShipmentCreationProvider.NormalizeProductDescription(src.Title),
                    Sku = src.ListingId > 0 ? $"ETSY-{src.ListingId}" : $"ETSY-{order.ReceiptId}-{i + 1}",
                    HsCode = hsDigits
                });
            }
        }
        else
        {
            decimal total = order.TotalPrice > 0m ? Math.Round(order.TotalPrice, 2, MidpointRounding.AwayFromZero) : 10.00m;
            items.Add(new NavlungoOrderItemDto
            {
                Quantity = 1,
                Price = total,
                Description = NavlungoPortalShipmentCreationProvider.NormalizeProductDescription(context.Category),
                Sku = $"ETSY-{order.ReceiptId}-1",
                HsCode = hsDigits
            });
        }

        decimal totalValue = items.Sum(i => i.Price * i.Quantity);
        bool requiresEuPid = NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers(
            countryCode, totalValue, currency, "sales");

        for (int i = 0; i < items.Count; i++)
        {
            NavlungoEuPidCompliancePolicy.ApplyItemCompliance(items[i], orderReference, i, requiresEuPid);
        }

        request = new NavlungoCreateOrderQuoteRequest
        {
            ShipmentType = "sales",
            Order = new NavlungoOrderPayload
            {
                OrderReference = orderReference,
                CurrencyCode = currency,
                ReceiverEmail = email,
                ReceiverPhoneNumber = phone,
                ReceiverAddress = new NavlungoOrderReceiverAddress
                {
                    ContactName = order.BuyerName.Trim(),
                    CountryCode = countryCode,
                    State = string.IsNullOrWhiteSpace(stateCode) ? null : stateCode,
                    City = order.City.Trim(),
                    PostalCode = order.PostalCode.Trim(),
                    FirstLine = order.StreetAddress.Trim(),
                    SecondLine = string.IsNullOrWhiteSpace(order.SecondAddress) ? null : order.SecondAddress.Trim()
                },
                OrderItems = items
            },
            Packages = new List<NavlungoOrderPackageDto>
            {
                new()
                {
                    Quantity = 1,
                    Type = "box",
                    Weight = Math.Round((decimal)(context.WeightKg > 0 ? context.WeightKg : 0.4), 2, MidpointRounding.AwayFromZero),
                    Width = Math.Round((decimal)(context.WidthCm > 0 ? context.WidthCm : 15.0), 2, MidpointRounding.AwayFromZero),
                    Length = Math.Round((decimal)(context.LengthCm > 0 ? context.LengthCm : 20.0), 2, MidpointRounding.AwayFromZero),
                    Height = Math.Round((decimal)(context.HeightCm > 0 ? context.HeightCm : 10.0), 2, MidpointRounding.AwayFromZero)
                }
            }
        };

        return null;
    }

    public static NavlungoStoreQuoteDto? SelectMatchingQuote(
        IReadOnlyList<NavlungoStoreQuoteDto> quotes,
        string? subCarrier,
        string? serviceCode,
        string? serviceType)
    {
        if (quotes == null || quotes.Count == 0)
            return null;

        // 1. Birebir QuoteReference GUID verilmişse doğrudan eşle
        if (Guid.TryParse(serviceCode, out var exactGuid))
        {
            var byGuid = quotes.FirstOrDefault(q => q.QuoteReference == exactGuid);
            if (byGuid != null) return byGuid;
        }

        string hint = $"{subCarrier} {serviceCode} {serviceType}".Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(hint))
        {
            if (hint.Contains("widect"))
            {
                var m = quotes.FirstOrDefault(q =>
                    q.Carrier.Contains("widect", StringComparison.OrdinalIgnoreCase) ||
                    q.ServiceType.Contains("widect", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
            if (hint.Contains("fedex"))
            {
                var m = quotes.FirstOrDefault(q =>
                    q.Carrier.Contains("fedex", StringComparison.OrdinalIgnoreCase) ||
                    q.Description.Contains("fedex", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
            if (hint.Contains("ups"))
            {
                bool wantSaver = hint.Contains("saver") || hint.Contains("expedited");
                var upsQuotes = quotes
                    .Where(q => q.Carrier.Contains("ups", StringComparison.OrdinalIgnoreCase) ||
                                q.Description.Contains("ups", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(q => q.Price)
                    .ToList();
                if (upsQuotes.Count > 0)
                {
                    if (wantSaver)
                    {
                        return upsQuotes.FirstOrDefault(q =>
                            q.ServiceType.Contains("saver", StringComparison.OrdinalIgnoreCase) ||
                            q.ServiceType.Contains("expedited", StringComparison.OrdinalIgnoreCase) ||
                            q.Description.Contains("expedited", StringComparison.OrdinalIgnoreCase)) ?? upsQuotes[0];
                    }
                    return upsQuotes.FirstOrDefault(q =>
                        q.ServiceType.Contains("express", StringComparison.OrdinalIgnoreCase)) ?? upsQuotes[0];
                }
            }
            if (hint.Contains("dhl"))
            {
                var m = quotes.FirstOrDefault(q =>
                    q.Carrier.Contains("dhl", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
        }

        return quotes.OrderBy(q => q.Price).First();
    }

    public static List<string> ResolveSelectedAdditionalServices(NavlungoStoreQuoteDto quote, bool userRequestedDdp)
    {
        var selected = new List<string>();
        if (quote?.AdditionalServices == null || quote.AdditionalServices.Count == 0)
            return selected;

        var ddp = quote.AdditionalServices.FirstOrDefault(s =>
            string.Equals(s.ServiceCode?.Trim(), "ddp", StringComparison.OrdinalIgnoreCase));

        if (ddp != null && (userRequestedDdp || ddp.IsRequired))
        {
            selected.Add("ddp");
        }

        return selected;
    }

    private async Task<ShipmentCreationResult> CreateViaShippingApiV1Async(
        ShipmentCreationContext context,
        NavlungoShippingCredentialsState creds,
        CancellationToken ct)
    {
        if (!creds.HasCompleteSenderAddress || creds.SenderAddress is null)
        {
            var missingSender = creds.SenderAddress?.GetMissingFields();
            string detail = missingSender != null && missingSender.Count > 0
                ? $" Eksik alanlar: {string.Join(", ", missingSender)}."
                : string.Empty;
            return Fail($"Navlungo Shipping API kimlik bilgileriniz kayıtlı ancak Gönderici Çıkış/Fatura Adresiniz eksik.{detail} Lütfen 'Navlungo → Oturum Aç' penceresinden tamamlayıp kaydedin.");
        }

        var order = context.Order;
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(order.BuyerName)) missing.Add("Alıcı Adı Soyadı");
        if (string.IsNullOrWhiteSpace(order.StreetAddress)) missing.Add("Adres Satırı");
        if (string.IsNullOrWhiteSpace(order.City)) missing.Add("Şehir");
        if (string.IsNullOrWhiteSpace(order.PostalCode)) missing.Add("Posta Kodu");

        string countryCode = string.IsNullOrWhiteSpace(order.CountryCode)
            ? "US"
            : order.CountryCode.Trim().ToUpperInvariant();
        string stateCode = order.State?.Trim().ToUpperInvariant() ?? string.Empty;
        if ((countryCode == "US" || countryCode == "CA") && string.IsNullOrWhiteSpace(stateCode))
            missing.Add($"Eyalet ({countryCode})");

        if (missing.Count > 0)
            return Fail("Navlungo Shipping API için zorunlu alanlar eksik: " + string.Join(", ", missing) + ".");

        long safeReceiptId = order.ReceiptId > 0 ? order.ReceiptId : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string email = string.IsNullOrWhiteSpace(order.BuyerEmail)
            ? $"order.{safeReceiptId}@etsy-buyer.com"
            : order.BuyerEmail.Trim();
        var (phoneCode, phoneNum) = NavlungoShippingFormatHelper.SplitPhone(order.Phone, countryCode);
        string formattedHs = NavlungoShippingHsResolver.Resolve(context.HsCode, countryCode);
        string currency = NavlungoShippingFormatHelper.NormalizeCurrency(order.Currency);
        decimal? declaredUnitOverride = context.DeclaredValueUsd.HasValue && context.DeclaredValueUsd.Value > 0m
            ? Math.Round(context.DeclaredValueUsd.Value, 2, MidpointRounding.AwayFromZero)
            : null;
        int? declaredQtyOverride = context.DeclaredQuantity.HasValue && context.DeclaredQuantity.Value > 0
            ? context.DeclaredQuantity.Value
            : null;

        var products = new List<NavlungoShippingProductDto>();
        if (order.Items != null && order.Items.Count > 0)
        {
            for (int i = 0; i < order.Items.Count; i++)
            {
                var src = order.Items[i];
                int qty = i == 0 && declaredQtyOverride.HasValue && order.Items.Count == 1
                    ? declaredQtyOverride.Value
                    : Math.Max(1, src.Quantity);
                decimal price = declaredUnitOverride
                    ?? (src.Price > 0m ? Math.Round(src.Price, 2, MidpointRounding.AwayFromZero) : 10.00m);
                string rawSku = src.ListingId > 0 ? $"ETSY-{src.ListingId}" : $"ETSY-{safeReceiptId}-{i + 1}";
                string sku = NavlungoEuPidCompliancePolicy.SanitizeIdentifier(rawSku, 100);
                string mfrPid = NavlungoEuPidCompliancePolicy.SanitizeIdentifier($"MFR-{sku}", 100);
                products.Add(new NavlungoShippingProductDto
                {
                    Description = NavlungoPortalShipmentCreationProvider.NormalizeProductDescription(src.Title),
                    HsCode = formattedHs,
                    Quantity = qty,
                    UnitPrice = price,
                    Currency = currency,
                    OriginCountry = "TR",
                    MerchantProductIdentifier = sku,
                    NonStandardisedManufacturerProductIdentifier = mfrPid
                });
            }
        }
        else
        {
            int qty = declaredQtyOverride ?? 1;
            decimal unitPrice = declaredUnitOverride
                ?? (order.TotalPrice > 0m ? Math.Round(order.TotalPrice, 2, MidpointRounding.AwayFromZero) : 10.00m);
            string sku = NavlungoEuPidCompliancePolicy.SanitizeIdentifier($"ETSY-{safeReceiptId}-1", 100);
            string mfrPid = NavlungoEuPidCompliancePolicy.SanitizeIdentifier($"MFR-{sku}", 100);
            products.Add(new NavlungoShippingProductDto
            {
                Description = NavlungoPortalShipmentCreationProvider.NormalizeProductDescription(context.Category),
                HsCode = formattedHs,
                Quantity = qty,
                UnitPrice = unitPrice,
                Currency = currency,
                OriginCountry = "TR",
                MerchantProductIdentifier = sku,
                NonStandardisedManufacturerProductIdentifier = mfrPid
            });
        }

        string? validIoss = NavlungoEuPidCompliancePolicy.IsValidIossNumber(order.IossNumber)
            ? order.IossNumber!.Trim().ToUpperInvariant()
            : null;

        var ratesReq = new NavlungoShippingRatesRequest
        {
            ShipmentType = "sales",
            Currency = currency,
            WeightUnit = "kg",
            DimensionUnit = "cm",
            IossNumber = validIoss,
            SenderShippingAddress = creds.SenderAddress!.ToShippingOnlyCopy(),
            SenderInvoiceAddress = creds.SenderAddress!,
            ReceiverAddress = new NavlungoShippingReceiverAddress
            {
                ContactName = NavlungoShippingFormatHelper.NormalizeContactName(order.BuyerName),
                CountryCode = countryCode,
                StateCode = countryCode is "US" or "CA" && !string.IsNullOrWhiteSpace(stateCode) ? stateCode : null,
                City = NavlungoShippingFormatHelper.TruncateMax(order.City, 50),
                PostalCode = NavlungoShippingFormatHelper.TruncateMax(order.PostalCode, 32),
                FirstLine = NavlungoShippingFormatHelper.NormalizeAddressLine(order.StreetAddress, 10, 30),
                SecondLine = string.IsNullOrWhiteSpace(order.SecondAddress) ? null : NavlungoEuPidCompliancePolicy.TruncateLine(order.SecondAddress, 30),
                Email = email,
                PhoneCode = phoneCode,
                PhoneNumber = phoneNum
            },
            Products = products,
            Packages = new List<NavlungoShippingPackageDto>
            {
                new()
                {
                    Type = "box",
                    Quantity = 1,
                    Weight = Math.Round((decimal)(context.WeightKg > 0 ? context.WeightKg : 0.4), 2, MidpointRounding.AwayFromZero),
                    Length = Math.Round((decimal)(context.LengthCm > 0 ? context.LengthCm : 20.0), 2, MidpointRounding.AwayFromZero),
                    Width = Math.Round((decimal)(context.WidthCm > 0 ? context.WidthCm : 15.0), 2, MidpointRounding.AwayFromZero),
                    Height = Math.Round((decimal)(context.HeightCm > 0 ? context.HeightCm : 10.0), 2, MidpointRounding.AwayFromZero)
                }
            }
        };

        // 1. POST /api/shipping/v1/rates
        var ratesRes = await _shippingApiClient!.CreateRatesAsync(creds.UserId, ratesReq, ct).ConfigureAwait(false);
        if (!ratesRes.IsSuccess || ratesRes.Data is null || ratesRes.Data.Rates.Count == 0)
        {
            return Fail(string.IsNullOrWhiteSpace(ratesRes.ErrorMessage)
                ? "Navlungo Shipping API canlı teklif döndürmedi."
                : $"Navlungo Shipping API teklif hatası: {ratesRes.ErrorMessage}");
        }

        var chosenRate = SelectMatchingShippingRate(
            ratesRes.Data.Rates,
            context.SelectedSubCarrier,
            context.SelectedServiceCode,
            context.ServiceType);
        if (chosenRate is null)
            return Fail("Seçilen kargo servisine uygun Navlungo Shipping API teklifi eşleştirilemedi.");

        var selectedServices = ResolveShippingSelectedServices(chosenRate, context.IsDdp);

        // 2. POST /api/shipping/v1/shipments
        var shipRes = await _shippingApiClient.CreateShipmentAsync(
            creds.UserId,
            new NavlungoShippingCreateShipmentRequest
            {
                Reference = ratesRes.Data.Reference,
                SearchId = ratesRes.Data.SearchId,
                RateId = chosenRate.RateId,
                SelectedServices = selectedServices
            },
            ct).ConfigureAwait(false);

        if (!shipRes.IsSuccess || shipRes.Data is null)
        {
            return Fail(string.IsNullOrWhiteSpace(shipRes.ErrorMessage)
                ? "Navlungo Shipping API gönderi oluşturulamadı."
                : $"Navlungo gönderi hatası: {shipRes.ErrorMessage}");
        }

        string trackingNumber = shipRes.Data.TrackingNumber;
        string? labelBase64 = null;

        // 3. POST /api/shipping/v1/shipments/{reference}/labels (idempotent; yetki varsa lastMileTrackingNumber + PDF base64 döner)
        var labelRes = await _shippingApiClient.CreateLabelAsync(creds.UserId, shipRes.Data.Reference, ct).ConfigureAwait(false);
        if (labelRes.IsSuccess && labelRes.Data != null)
        {
            if (!string.IsNullOrWhiteSpace(labelRes.Data.LastMileTrackingNumber))
                trackingNumber = labelRes.Data.LastMileTrackingNumber.Trim();
            if (!string.IsNullOrWhiteSpace(labelRes.Data.Label?.Base64))
                labelBase64 = labelRes.Data.Label.Base64.Trim();
        }

        return new ShipmentCreationResult
        {
            IsSuccess = true,
            ShipmentId = shipRes.Data.Reference.ToString(),
            TrackingNumber = string.IsNullOrWhiteSpace(trackingNumber) ? $"NVL{shipRes.Data.Reference:D12}" : trackingNumber,
            LabelUrl = shipRes.Data.TrackingUrl ?? string.Empty,
            LabelBase64 = labelBase64
        };
    }

    public static NavlungoShippingRateDto? SelectMatchingShippingRate(
        IReadOnlyList<NavlungoShippingRateDto> rates,
        string? subCarrier,
        string? serviceCode,
        string? serviceType)
    {
        if (rates == null || rates.Count == 0) return null;
        if (Guid.TryParse(serviceCode, out var exactGuid))
        {
            var byId = rates.FirstOrDefault(r => r.RateId == exactGuid);
            if (byId != null) return byId;
        }

        string hint = $"{subCarrier} {serviceCode} {serviceType}".Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(hint))
        {
            if (hint.Contains("widect"))
            {
                var m = rates.FirstOrDefault(r =>
                    r.ServiceType.Contains("widect", StringComparison.OrdinalIgnoreCase) ||
                    r.Carrier.Contains("widect", StringComparison.OrdinalIgnoreCase) ||
                    r.Description.Contains("widect", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
            if (hint.Contains("fedex") || hint.Contains("federal"))
            {
                var m = rates.FirstOrDefault(r =>
                    r.Carrier.Contains("fedex", StringComparison.OrdinalIgnoreCase) ||
                    r.Carrier.Contains("federal", StringComparison.OrdinalIgnoreCase) ||
                    r.Description.Contains("fedex", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
            if (hint.Contains("ups") || hint.Contains("parcel"))
            {
                var ups = rates.Where(r =>
                    r.Carrier.Contains("ups", StringComparison.OrdinalIgnoreCase) ||
                    r.Carrier.Contains("parcel", StringComparison.OrdinalIgnoreCase) ||
                    r.Description.Contains("ups", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => r.Price).ToList();
                if (ups.Count > 0)
                {
                    if (hint.Contains("saver") || hint.Contains("expedited"))
                        return ups.FirstOrDefault(r => r.Description.Contains("saver", StringComparison.OrdinalIgnoreCase) || r.Description.Contains("expedited", StringComparison.OrdinalIgnoreCase)) ?? ups[0];
                    return ups[0];
                }
            }
            if (hint.Contains("dhl"))
            {
                var m = rates.FirstOrDefault(r => r.Carrier.Contains("dhl", StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
        }

        return rates.OrderBy(r => r.Price).First();
    }

    public static List<string> ResolveShippingSelectedServices(NavlungoShippingRateDto rate, bool userRequestedDdp)
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (rate?.Services == null) return new List<string>();

        foreach (var svc in rate.Services)
        {
            string code = svc.Code?.Trim().ToLowerInvariant() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(code) || code == "premium-tracking") continue;

            if (svc.IsRequired)
            {
                selected.Add(code);
            }
            else if (userRequestedDdp && (code == "ddp" || code == "customs-tax-duty"))
            {
                selected.Add(code);
            }
        }

        return selected.ToList();
    }

    private static ShipmentCreationResult Fail(string message) => new()
    {
        IsSuccess = false,
        ErrorMessage = message
    };
}
