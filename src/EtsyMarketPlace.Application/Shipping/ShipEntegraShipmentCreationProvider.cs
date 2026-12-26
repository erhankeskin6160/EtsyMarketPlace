namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// ShipEntegra gönderi oluşturma sağlayıcısı.
/// Akış, panelin GERÇEK ağ trafiğinden birebir alınmıştır:
/// sipariş oluştur (/v1/orders) → kalem kimliklerini doğrula → etiket oluştur
/// (/v1/logistics/labels/shipentegra). Etiket PDF'i yerelde saklanır.
/// Ödeme adımı kapsam dışıdır; panelin kendi ödeme/bakiye modeliyle yürür.
/// </summary>
public sealed class ShipEntegraShipmentCreationProvider : IShipmentCreationProvider
{
    public const int MaxOrderDescriptionLength = 50;
    public const int MaxProductNameLength = 120;
    private const string DefaultOrderDescription = "Etsy Order Item";

    private readonly IShipEntegraApiClient? _apiClient;
    private readonly IShippingSessionManager? _sessionManager;
    private readonly Func<string, string>? _passwordDecryptor;
    private readonly Func<ShipEntegraSettings> _settingsProvider;

    public string ProviderName => "ShipEntegra";
    public bool IsCreationSupported => true;

    public ShipEntegraShipmentCreationProvider(
        IShipEntegraApiClient? apiClient = null,
        IShippingSessionManager? sessionManager = null,
        Func<string, string>? passwordDecryptor = null,
        Func<ShipEntegraSettings>? settingsProvider = null)
    {
        _apiClient = apiClient;
        _sessionManager = sessionManager;
        _passwordDecryptor = passwordDecryptor;
        _settingsProvider = settingsProvider ?? (() => ShipEntegraSettingsStore.Load());
    }

    public async Task<ShipmentCreationResult> CreateShipmentAsync(
        ShipmentCreationContext context,
        CancellationToken cancellationToken = default)
    {
        if (context == null || context.Order == null)
        {
            return Fail("Gönderi bağlamı veya Etsy sipariş bilgisi eksik.");
        }

        if (_apiClient == null)
        {
            return Fail("ShipEntegra API istemcisi yapılandırılmamış.");
        }

        var settings = _settingsProvider();
        string token = settings.CleanToken;

        bool isTokenExpired = !string.IsNullOrWhiteSpace(token) && JwtTokenInspector.IsExpired(token);
        if (string.IsNullOrWhiteSpace(token) || token.Length <= 20 || isTokenExpired)
        {
            string? fresh = await TryRefreshTokenAsync(settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(fresh))
            {
                token = fresh;
            }
            else
            {
                return Fail("ShipEntegra oturum tokeni bulunamadı. Lütfen oturum düğmesinden giriş yapın.");
            }
        }

        try
        {
            return await ExecuteAsync(context, token!, cancellationToken);
        }
        catch (ShipEntegraTokenExpiredException)
        {
            string? fresh = await TryRefreshTokenAsync(settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(fresh))
            {
                try
                {
                    return await ExecuteAsync(context, fresh, cancellationToken);
                }
                catch (Exception retryEx)
                {
                    return Fail($"Token yenilendi ancak gönderi oluşturulamadı: {retryEx.Message}");
                }
            }

            return Fail("ShipEntegra oturumunuzun süresi dolmuş. Lütfen yeniden giriş yapın.");
        }
        catch (ShipEntegraBusinessException bex)
        {
            return Fail($"ShipEntegra isteği reddedildi: {bex.Description} ({bex.Code})");
        }
        catch (Exception ex)
        {
            return Fail($"ShipEntegra gönderi oluşturma hatası: {ex.Message}");
        }
    }

    private async Task<ShipmentCreationResult> ExecuteAsync(
        ShipmentCreationContext context,
        string token,
        CancellationToken cancellationToken)
    {
        var order = context.Order;

        double length = context.LengthCm > 0 ? context.LengthCm : 20.0;
        double width = context.WidthCm > 0 ? context.WidthCm : 15.0;
        double height = context.HeightCm > 0 ? context.HeightCm : 10.0;
        double weight = context.WeightKg > 0 ? context.WeightKg : 0.4;
        string currency = string.IsNullOrWhiteSpace(order.Currency) ? "USD" : order.Currency;

        string hsCode = !string.IsNullOrWhiteSpace(context.HsCode)
            ? context.HsCode!
            : (order.Items.Count > 0 && !string.IsNullOrWhiteSpace(order.Items[0].HsCode) ? order.Items[0].HsCode! : "0302530000");

        decimal? overrideUnitPrice = context.DeclaredValueUsd.HasValue && context.DeclaredValueUsd.Value > 0m
            ? Math.Round(context.DeclaredValueUsd.Value, 2)
            : null;
        int? overrideQty = context.DeclaredQuantity.HasValue && context.DeclaredQuantity.Value > 0
            ? context.DeclaredQuantity.Value
            : null;

        var products = new List<ShipEntegraOrderProduct>();
        for (int idx = 0; idx < order.Items.Count; idx++)
        {
            var itm = order.Items[idx];
            var pid = ShipEntegraEuPidResolver.Resolve(order.CountryCode, itm.ListingId, order.ReceiptId, idx);
            decimal unitPrice = (idx == 0 && overrideUnitPrice.HasValue)
                ? overrideUnitPrice.Value
                : (itm.Price > 0 ? itm.Price : (order.TotalPrice > 0 ? order.TotalPrice : 11.0m));
            int qty = (idx == 0 && overrideQty.HasValue)
                ? overrideQty.Value
                : (itm.Quantity > 0 ? itm.Quantity : 1);
            products.Add(new ShipEntegraOrderProduct
            {
                Name = NormalizeProductName(itm.Title),
                Quantity = qty,
                UnitPrice = unitPrice,
                HsCode = string.IsNullOrWhiteSpace(itm.HsCode) ? hsCode : itm.HsCode!,
                Sku = pid.Sku,
                MerchantPid = pid.MerchantPid,
                ManufacturerPid = pid.ManufacturerPid,
                StandardizedPid = pid.StandardizedPid
            });
        }

        if (products.Count == 0)
        {
            var pid = ShipEntegraEuPidResolver.Resolve(order.CountryCode, 0, order.ReceiptId, 0);
            products.Add(new ShipEntegraOrderProduct
            {
                Name = "Etsy Order Item",
                Quantity = overrideQty ?? 1,
                UnitPrice = overrideUnitPrice ?? (order.TotalPrice > 0 ? order.TotalPrice : 11.0m),
                HsCode = hsCode,
                Sku = pid.Sku,
                MerchantPid = pid.MerchantPid,
                ManufacturerPid = pid.ManufacturerPid,
                StandardizedPid = pid.StandardizedPid
            });
        }

        if (string.Equals(order.CountryCode, "US", StringComparison.OrdinalIgnoreCase))
        {
            // Panel kodu 4-2-2-2-2 gruplayıp kendi HTS listesiyle karşılaştırır. Listede
            // birebir bulunmayan "00" istatistik gruplu kodları en yakın geçerli üst koda indir
            // (örn. 3926400000 -> 3926.40.00), aksi halde geçerli bir gönderi boşuna reddedilir.
            foreach (var product in products)
            {
                string? normalized = ShipEntegraHsCodeCatalog.NormalizeForUs(product.HsCode);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    product.HsCode = normalized;
                }
            }

            var invalidCodes = products
                .Select(p => p.HsCode)
                .Where(code => !ShipEntegraHsCodeCatalog.IsUsCode(code))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (invalidCodes.Count > 0)
            {
                string suggestions = ShipEntegraHsCodeCatalog.SuggestFor(invalidCodes[0]);
                string hint = string.IsNullOrEmpty(suggestions)
                    ? string.Empty
                    : $" Benzer geçerli kodlar: {suggestions}.";
                throw new InvalidOperationException(
                    "ABD gönderilerinde HS kodu, ShipEntegra ABD tarife listesinden (HTS) seçilmelidir. " +
                    $"Geçersiz: {string.Join(", ", invalidCodes)}.{hint} Kodu düzeltip yeniden deneyin.");
            }
        }

        string description = NormalizeOrderDescription(products[0].Name);

        string? normalizedIoss = string.IsNullOrWhiteSpace(order.IossNumber)
            ? null
            : order.IossNumber.Trim();

        var request = new ShipEntegraCreateOrderRequest
        {
            RememberSenderAddress = false,
            RememberShipToContact = false,
            ShipTo = new ShipEntegraShipTo
            {
                Name = NormalizeRecipientName(order.BuyerName),
                Address1 = !string.IsNullOrWhiteSpace(order.StreetAddress) ? order.StreetAddress : "-",
                City = string.IsNullOrWhiteSpace(order.City) ? "-" : order.City,
                State = !string.IsNullOrWhiteSpace(order.State) ? order.State.Trim() : (order.HasState ? (order.State ?? string.Empty) : null),
                ZipCode = string.IsNullOrWhiteSpace(order.PostalCode) ? "-" : order.PostalCode,
                Country = !string.IsNullOrWhiteSpace(order.CountryCode) ? order.CountryCode : "US",
                Email = string.IsNullOrWhiteSpace(order.BuyerEmail) ? null : order.BuyerEmail
            },
            Currency = currency,
            Reference = order.ReceiptId.ToString(),
            ShippingType = ShipEntegraShippingTypeResolver.Resolve(order.CountryCode, normalizedIoss),
            IossNumber = normalizedIoss,
            Description = description,
            Products = products,
            Packages = new List<ShipEntegraOrderPackage>
            {
                new ShipEntegraOrderPackage
                {
                    PackageQuantity = 1,
                    Weight = weight,
                    Width = width,
                    Length = length,
                    Height = height
                }
            }
        };

        var orderResult = await _apiClient!.CreateOrderAsync(request, token, cancellationToken);
        if (orderResult.OrderId == 0)
        {
            return Fail("ShipEntegra sipariş kimliği alınamadı. Yanıt: " + orderResult.RawJson);
        }

        if (orderResult.ItemIds.Count < products.Count)
        {
            try
            {
                var details = await _apiClient.GetOrderItemsAsync(orderResult.OrderId, token, cancellationToken);
                if (details.Count > orderResult.ItemIds.Count)
                {
                    orderResult.ItemIds = details;
                }
            }
            catch (Exception)
            {
                // Kalem kimlikleri eksik kalırsa etiket adımı anlamlı bir hata üretir.
            }
        }

        if (orderResult.ItemIds.Count == 0)
        {
            return Fail("ShipEntegra sipariş kalem kimlikleri alınamadı; etiket oluşturulamaz. Sipariş no: " + orderResult.OrderId);
        }

        var labelItems = new List<ShipEntegraLabelItem>();
        for (int i = 0; i < products.Count; i++)
        {
            long itemId = i < orderResult.ItemIds.Count ? orderResult.ItemIds[i] : orderResult.ItemIds[0];
            labelItems.Add(new ShipEntegraLabelItem
            {
                ItemId = itemId,
                DeclaredPrice = products[i].UnitPrice,
                DeclaredQuantity = products[i].Quantity,
                OrderId = orderResult.OrderId,
                Gtip = products[i].HsCode,
                MerchantPid = products[i].MerchantPid,
                ManufacturerPid = products[i].ManufacturerPid,
                StandardizedPid = products[i].StandardizedPid
            });
        }

        string specialServiceCode = ShipEntegraLabelServiceCodes.ResolveForDestination(
            context.SelectedServiceCode, context.SelectedSubCarrier, request.ShipTo.Country) ?? string.Empty;
        // Resmî OpenAPI verpackg enum: -1 (Almanya dışı), 1 (Ambalaj yasasını biliyorum, kendim uygulayacağım), 2 (ShipEntegra yürütsün).
        int verpackg = string.Equals(request.ShipTo.Country, "DE", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
        var labelRequest = new ShipEntegraCreateLabelRequest
        {
            SpecialService = specialServiceCode,
            Content = description,
            Weight = weight,
            IossNumber = normalizedIoss ?? string.Empty,
            Currency = currency,
            Items = labelItems,
            OrderId = orderResult.OrderId,
            ServiceType = ShipEntegraLabelServiceCodes.ResolveServiceType(specialServiceCode, context.ServiceType),
            Country = request.ShipTo.Country,
            Insurance = false,
            NoTracking = false,
            Verpackg = verpackg
        };

        byte[]? labelBytes = null;
        string labelRemoteUrl = string.Empty;
        string? labelError = null;
        try
        {
            byte[]? labelResponseBytes = await _apiClient.CreateLabelAsync(labelRequest, token, cancellationToken);
            (labelBytes, labelRemoteUrl) = await ResolveLabelPdfAsync(labelResponseBytes, cancellationToken);
        }
        catch (ShipEntegraBusinessException bex)
        {
            labelError = $"{bex.Description} ({bex.Code})";
        }
        catch (Exception ex)
        {
            labelError = ex.Message;
        }

        // Panel sözleşmesi: 200 yanıtta etiket oluşmuştur (data.label URL'si gelir).
        // İndirme başarısız olsa bile etiket alınmış sayılır; çift etiket alınmaz.
        bool labelSucceeded = labelBytes is { Length: > 0 } || !string.IsNullOrEmpty(labelRemoteUrl);
        if (!labelSucceeded)
        {
            ShipEntegraPendingLabelStore.Save(
                order.ReceiptId,
                orderResult.OrderId,
                JsonSerializer.Serialize(labelRequest),
                labelRequest.SpecialService);

            if (!string.IsNullOrWhiteSpace(labelError))
            {
                return Fail($"ShipEntegra siparişi (#{orderResult.OrderId}) oluştu ancak etiket reddedildi: {labelError}");
            }
        }

        string labelPath = string.Empty;
        if (labelSucceeded)
        {
            try
            {
                labelPath = labelBytes is { Length: > 0 }
                    ? SaveLabelBytes(orderResult.OrderId, labelBytes!)
                    : labelRemoteUrl;
            }
            catch (Exception)
            {
                labelPath = labelRemoteUrl;
            }
        }

        return new ShipmentCreationResult
        {
            IsSuccess = true,
            ShipmentId = orderResult.OrderId.ToString(),
            TrackingNumber = orderResult.OrderId.ToString(),
            LabelUrl = labelPath,
            PriceBreakdown = null
        };
    }

    /// <summary>
    /// Gönderisi oluşturulmuş ancak etiketi alınamamış siparişin etiketini yeniden dener.
    /// Sipariş çoğaltılmaz; yalnızca bekleyen etiket isteği tekrar gönderilir.
    /// </summary>
    public async Task<ShipmentCreationResult> RetryLabelAsync(
        long receiptId,
        CancellationToken cancellationToken = default)
    {
        if (_apiClient == null)
        {
            return Fail("ShipEntegra API istemcisi yapılandırılmamış.");
        }

        if (!ShipEntegraPendingLabelStore.TryLoad(receiptId, out long orderId, out string requestJson))
        {
            return Fail("Bu sipariş için bekleyen etiket kaydı bulunamadı.");
        }

        ShipEntegraCreateLabelRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<ShipEntegraCreateLabelRequest>(requestJson);
        }
        catch (Exception)
        {
            request = null;
        }

        if (request == null)
        {
            return Fail("Bekleyen etiket isteği okunamadı.");
        }

        if (string.IsNullOrWhiteSpace(request.SpecialService))
        {
            return Fail("Bu servis için etiket kodu tanımlı değil; kod tanımlandığında tekrar deneyin.");
        }

        // Bekleyen kayıt ülkeye uygun olmayan bir Eko Plus varyantı taşıyorsa destinasyona
        // göre düzelt (canlı: shipentegra-amerika-eko-plus, GB/DE için reddedilmişti, 29.09.2026).
        string? destinationSpecialService = ShipEntegraLabelServiceCodes.ResolveForDestination(
            request.SpecialService, null, request.Country);
        if (!string.IsNullOrWhiteSpace(destinationSpecialService))
        {
            request.SpecialService = destinationSpecialService;
            request.ServiceType = ShipEntegraLabelServiceCodes.ResolveServiceType(destinationSpecialService);
        }

        var settings = _settingsProvider();
        string token = settings.CleanToken;
        bool isTokenExpired = !string.IsNullOrWhiteSpace(token) && JwtTokenInspector.IsExpired(token);
        if (string.IsNullOrWhiteSpace(token) || token.Length <= 20 || isTokenExpired)
        {
            string? fresh = await TryRefreshTokenAsync(settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(fresh))
            {
                token = fresh;
            }
            else
            {
                return Fail("ShipEntegra oturum tokeni bulunamadı. Lütfen oturum düğmesinden giriş yapın.");
            }
        }

        try
        {
            (byte[]? labelPdf, string labelUrl) = await SendLabelAsync(request, token, cancellationToken);
            return SaveRetriedLabel(receiptId, orderId, labelPdf, labelUrl);
        }
        catch (ShipEntegraTokenExpiredException)
        {
            string? fresh = await TryRefreshTokenAsync(settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(fresh))
            {
                try
                {
                    (byte[]? labelPdf, string labelUrl) = await SendLabelAsync(request, fresh, cancellationToken);
                    return SaveRetriedLabel(receiptId, orderId, labelPdf, labelUrl);
                }
                catch (Exception retryEx)
                {
                    return Fail($"Etiket yeniden alınamadı: {retryEx.Message}");
                }
            }

            return Fail("ShipEntegra oturumunuzun süresi dolmuş. Lütfen yeniden giriş yapın.");
        }
        catch (ShipEntegraBusinessException bex)
        {
            return Fail($"ShipEntegra etiketi reddedildi: {bex.Description} ({bex.Code})");
        }
        catch (Exception ex)
        {
            return Fail($"ShipEntegra etiketi alınamadı: {ex.Message}");
        }
    }

    private async Task<(byte[]? Bytes, string RemoteUrl)> SendLabelAsync(
        ShipEntegraCreateLabelRequest request,
        string token,
        CancellationToken cancellationToken)
    {
        byte[]? responseBytes = await _apiClient!.CreateLabelAsync(request, token, cancellationToken);
        (byte[]? pdfBytes, string remoteUrl) = await ResolveLabelPdfAsync(responseBytes, cancellationToken);
        if (pdfBytes == null && string.IsNullOrEmpty(remoteUrl))
        {
            throw new InvalidOperationException("Etiket yanıtı boş veya tanınmayan biçimde döndü.");
        }

        return (pdfBytes, remoteUrl);
    }

    /// <summary>
    /// Etiket yanıtını çözümler: yanıt JSON ise data.label URL'sinden gerçek PDF'i indirir;
    /// yanıt doğrudan PDF ise olduğu gibi kullanır. İndirme başarısız olsa bile etiket
    /// sunucuda oluştuğu için uzak URL ile devam edilir (çift etiket alınmaz).
    /// </summary>
    private async Task<(byte[]? Pdf, string RemoteUrl)> ResolveLabelPdfAsync(
        byte[]? labelResponseBytes,
        CancellationToken cancellationToken)
    {
        string remoteUrl = ShipEntegraLabelResponseParser.TryExtractLabelFileUrl(labelResponseBytes) ?? string.Empty;
        if (!string.IsNullOrEmpty(remoteUrl) && _apiClient != null)
        {
            try
            {
                byte[]? pdf = await _apiClient.DownloadLabelFileAsync(remoteUrl, cancellationToken);
                if (ShipEntegraLabelResponseParser.IsPdf(pdf))
                {
                    return (pdf, remoteUrl);
                }
            }
            catch (Exception)
            {
                // İndirme başarısız; uzak URL ile devam edilir.
            }
        }

        return (ShipEntegraLabelResponseParser.IsPdf(labelResponseBytes) ? labelResponseBytes : null, remoteUrl);
    }

    private static ShipmentCreationResult SaveRetriedLabel(long receiptId, long orderId, byte[]? bytes, string remoteUrl)
    {
        if ((bytes == null || bytes.Length == 0) && string.IsNullOrEmpty(remoteUrl))
        {
            throw new InvalidOperationException("Etiket yanıtı boş döndü.");
        }

        string path;
        if (bytes is { Length: > 0 })
        {
            try
            {
                path = SaveLabelBytes(orderId, bytes);
            }
            catch (Exception)
            {
                path = remoteUrl;
            }
        }
        else
        {
            path = remoteUrl;
        }

        ShipEntegraPendingLabelStore.Delete(receiptId);
        return new ShipmentCreationResult
        {
            IsSuccess = true,
            ShipmentId = orderId.ToString(),
            TrackingNumber = orderId.ToString(),
            LabelUrl = path
        };
    }

    private static string SaveLabelBytes(long orderId, byte[] bytes)
    {
        string labelDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SimilarProductsWinForms",
            "labels");
        Directory.CreateDirectory(labelDir);
        bool isPdf = bytes.Length > 4 &&
                     bytes[0] == 0x25 && bytes[1] == 0x50 &&
                     bytes[2] == 0x44 && bytes[3] == 0x46;
        string ext = isPdf ? "pdf" : "bin";
        string labelPath = Path.Combine(labelDir, $"shipentegra-{orderId}.{ext}");
        File.WriteAllBytes(labelPath, bytes);
        return labelPath;
    }

    private async Task<string?> TryRefreshTokenAsync(ShipEntegraSettings settings, CancellationToken cancellationToken)
    {
        // 0) API Anahtarları (Client ID & Client Secret) ile resmi token alma:
        if (_apiClient != null && !string.IsNullOrWhiteSpace(settings.ApiKey) && !string.IsNullOrWhiteSpace(settings.ApiSecret))
        {
            try
            {
                var tokens = await _apiClient.AuthenticateWithClientCredentialsAsync(settings.ApiKey, settings.ApiSecret, cancellationToken);
                if (tokens != null && !string.IsNullOrWhiteSpace(tokens.AccessToken))
                {
                    settings.BearerToken = tokens.AccessToken;
                    settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                    if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
                    {
                        settings.RefreshToken = tokens.RefreshToken;
                        settings.RefreshTokenLastUpdatedUtc = DateTime.UtcNow;
                    }

                    ShipEntegraSettingsStore.Save(settings);
                    return tokens.AccessToken;
                }
            }
            catch (Exception caught)
            {
                AppLog.Swallowed(caught, "ShipEntegraShipmentCreationProvider.TryRefreshTokenAsync.ClientCredentials");
            }
        }

        if (string.IsNullOrWhiteSpace(settings.SavedEmail))
        {
            return null;
        }

        // 1) API ile doğrudan giriş: tarayıcısız, en hızlı ve en güvenilir yol.
        if (_apiClient != null &&
            !string.IsNullOrWhiteSpace(settings.EncryptedPassword))
        {
            try
            {
                string pass = _passwordDecryptor != null
                    ? _passwordDecryptor(settings.EncryptedPassword)
                    : settings.EncryptedPassword;
                if (!string.IsNullOrWhiteSpace(pass))
                {
                    var tokens = await _apiClient.LoginAsync(settings.SavedEmail, pass, cancellationToken);
                    if (tokens != null && !string.IsNullOrWhiteSpace(tokens.AccessToken))
                    {
                        settings.BearerToken = tokens.AccessToken;
                        settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                        if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
                        {
                            settings.RefreshToken = tokens.RefreshToken;
                            settings.RefreshTokenLastUpdatedUtc = DateTime.UtcNow;
                        }

                        ShipEntegraSettingsStore.Save(settings);
                        return tokens.AccessToken;
                    }
                }
            }
            catch (Exception caught)
            {
                AppLog.Swallowed(caught, "ShipEntegraShipmentCreationProvider.TryRefreshTokenAsync.ApiLogin");
            }
        }

        // 2) Yedek yol: görünmez tarayıcı oturumu üzerinden yakalama.
        if (_sessionManager == null)
        {
            return null;
        }

        try
        {
            string pass = (!string.IsNullOrWhiteSpace(settings.EncryptedPassword) && _passwordDecryptor != null)
                ? _passwordDecryptor(settings.EncryptedPassword)
                : string.Empty;

            // Sunucu tarafında (ör. VDS API) tarayıcı profili yoksa bu çağrı uzun süre bekleyebilir;
            // HTTP isteğini kilitlememesi için üst sınır koyuyoruz.
            using var sessionTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            sessionTimeout.CancelAfter(TimeSpan.FromSeconds(20));

            string? fresh = await _sessionManager.RefreshShipEntegraTokenAsync(
                settings.SavedEmail,
                pass,
                showBrowser: false,
                ct: sessionTimeout.Token);

            if (!string.IsNullOrWhiteSpace(fresh))
            {
                string clean = fresh.Trim();
                if (clean.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    clean = clean.Substring(7).Trim();
                }

                settings.BearerToken = clean;
                settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                ShipEntegraSettingsStore.Save(settings);
                return clean;
            }
        }
        catch (Exception caught)
        {
            AppLog.Swallowed(caught, "ShipEntegraShipmentCreationProvider.TryRefreshTokenAsync.SessionManager");
        }

        return null;
    }

    /// <summary>
    /// ShipEntegra /v1/orders (description) ve /v1/logistics/labels/shipentegra (content)
    /// alanları için sipariş açıklamasını özel karakterlerden (|, /, &amp;, ;, emoji vb.) arındırır
    /// ve en fazla 50 karaktere normalize eder.
    /// </summary>
    public static string NormalizeOrderDescription(string? raw)
        => NormalizeSafeText(raw, MaxOrderDescriptionLength);

    /// <summary>
    /// ShipEntegra sipariş ürün adını (items[].name) yasaklı sembollerden arındırıp
    /// en fazla 120 karaktere normalize eder.
    /// </summary>
    public static string NormalizeProductName(string? raw)
        => NormalizeSafeText(raw, MaxProductNameLength);

    private static string NormalizeSafeText(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultOrderDescription;
        }

        // Beyaz liste: yalnızca harf, rakam, boşluk, kısa tire, virgül ve nokta korunur;
        // '|', '/', '&', ';', ':', parantez, emoji vb. ShipEntegra format hatası üreten karakterler boşluğa çevrilir.
        var buffer = new char[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            buffer[i] = (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == ',' || c == '.')
                ? c
                : ' ';
        }

        string collapsed = string.Join(
            " ",
            new string(buffer).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim(' ', '-', ',', '.');

        if (string.IsNullOrWhiteSpace(collapsed))
        {
            return DefaultOrderDescription;
        }

        if (collapsed.Length <= maxLength)
        {
            return collapsed;
        }

        string candidate = collapsed.Substring(0, maxLength);
        int lastSpace = candidate.LastIndexOf(' ');
        if (lastSpace >= Math.Min(25, maxLength / 2))
        {
            candidate = candidate.Substring(0, lastSpace);
        }

        candidate = candidate.Trim(' ', '-', ',', '.');
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = collapsed.Substring(0, maxLength).Trim(' ', '-', ',', '.');
        }

        return string.IsNullOrWhiteSpace(candidate) ? DefaultOrderDescription : candidate;
    }

    /// <summary>
    /// ShipEntegra /v1/orders (shipTo.name) için alıcı adını Ad + Soyad (en az 2 kelime) formatına normalize eder.
    /// Bitişik CamelCase adları ("PatrickLeifeld" -> "Patrick Leifeld") ve ayraçlı kullanıcı adlarını
    /// ("patrick_leifeld" -> "patrick leifeld") otomatik ayırır; tek kelimelik adlara güvenli soyad ekler.
    /// </summary>
    public static string NormalizeRecipientName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Etsy Buyer";
        }

        string collapsed = string.Join(
            " ",
            raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

        if (string.IsNullOrWhiteSpace(collapsed) || collapsed == "-")
        {
            return "Etsy Buyer";
        }

        // Tek kelime (boşluksuz) geldiyse ShipEntegra ERR.20050.002 (Alıcı adı zorunludur) hatasını önlemek için böl
        if (!collapsed.Contains(' '))
        {
            // 1. CamelCase sınırı: "PatrickLeifeld" -> "Patrick Leifeld"
            string camelSplit = System.Text.RegularExpressions.Regex.Replace(
                collapsed,
                @"(?<=\p{Ll})(?=\p{Lu})",
                " ");

            if (camelSplit.Contains(' '))
            {
                collapsed = camelSplit;
            }
            else if (collapsed.Contains('_') || collapsed.Contains('.'))
            {
                // 2. Ayraçlı kullanıcı adı: "patrick_leifeld" -> "patrick leifeld"
                string sepSplit = string.Join(
                    " ",
                    collapsed.Split(new[] { '_', '.' }, StringSplitOptions.RemoveEmptyEntries));
                if (!string.IsNullOrWhiteSpace(sepSplit))
                {
                    collapsed = sepSplit;
                }
            }

            // 3. Hâlâ tek kelimeyse güvenli soyad ekle
            if (!collapsed.Contains(' '))
            {
                collapsed = $"{collapsed} Buyer";
            }
        }

        return collapsed.Length <= 60 ? collapsed : collapsed[..60].TrimEnd();
    }

    private static ShipmentCreationResult Fail(string message) => new() { IsSuccess = false, ErrorMessage = message };
}
