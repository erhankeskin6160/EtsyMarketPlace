namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Domain.Shipping;

/// <summary>
/// Çoklu kargo firmaları ve Etsy sipariş kargo oluşturma orkestrasyon servisi.
/// </summary>
public sealed class ShipmentOrchestratorService : IShipmentOrchestratorService
{
    private readonly ShipmentCreationManager _creationManager;
    private readonly IEtsyLogisticsApiClient _logisticsApiClient;
    private readonly IShipEntegraApiClient? _shipEntegraApiClient;
    private readonly IArasGlobalApiClient? _arasGlobalApiClient;
    private readonly IShiptomoreOfficialApi? _shiptomoreApi;
    private readonly IEtsyOrderFulfillmentService? _fulfillmentService;
    private readonly EtsyOrderService? _orderService;
    private readonly IOrderAddressRepository? _addressRepository;
    private readonly IShippingSessionManager? _sessionManager;
    private readonly INavlungoApiClient? _navlungoApiClient;
    private readonly INavlungoStoreApiClient? _navlungoStoreApiClient;
    private readonly INavlungoConnectionRepository? _navlungoConnectionRepository;
    private readonly ICurrentUserAccessor? _currentUserAccessor;
    private readonly INavlungoShippingApiClient? _navlungoShippingApiClient;
    private readonly INavlungoShippingCredentialRepository? _navlungoShippingCredentialRepository;

    public ShipmentOrchestratorService(
        ShipmentCreationManager creationManager,
        IEtsyLogisticsApiClient logisticsApiClient,
        IShipEntegraApiClient? shipEntegraApiClient = null,
        IShiptomoreOfficialApi? shiptomoreApi = null,
        IEtsyOrderFulfillmentService? fulfillmentService = null,
        EtsyOrderService? orderService = null,
        IArasGlobalApiClient? arasGlobalApiClient = null,
        IOrderAddressRepository? addressRepository = null,
        IShippingSessionManager? sessionManager = null,
        INavlungoApiClient? navlungoApiClient = null,
        INavlungoStoreApiClient? navlungoStoreApiClient = null,
        INavlungoConnectionRepository? navlungoConnectionRepository = null,
        ICurrentUserAccessor? currentUserAccessor = null,
        INavlungoShippingApiClient? navlungoShippingApiClient = null,
        INavlungoShippingCredentialRepository? navlungoShippingCredentialRepository = null)
    {
        _creationManager = creationManager ?? throw new ArgumentNullException(nameof(creationManager));
        _logisticsApiClient = logisticsApiClient ?? throw new ArgumentNullException(nameof(logisticsApiClient));
        _shipEntegraApiClient = shipEntegraApiClient;
        _shiptomoreApi = shiptomoreApi;
        _fulfillmentService = fulfillmentService;
        _orderService = orderService;
        _arasGlobalApiClient = arasGlobalApiClient;
        _addressRepository = addressRepository;
        _sessionManager = sessionManager;
        _navlungoApiClient = navlungoApiClient;
        _navlungoStoreApiClient = navlungoStoreApiClient;
        _navlungoConnectionRepository = navlungoConnectionRepository;
        _currentUserAccessor = currentUserAccessor;
        _navlungoShippingApiClient = navlungoShippingApiClient;
        _navlungoShippingCredentialRepository = navlungoShippingCredentialRepository;
    }

    public async Task<CreateCarrierShipmentResult> CreateShipmentAsync(
        CreateCarrierShipmentCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command == null)
        {
            return new CreateCarrierShipmentResult
            {
                Success = false,
                ErrorMessage = "Gönderi komutu boş olamaz."
            };
        }

        // Alıcı adresi komut ile gelmediyse veya eksikse sipariş kuyruğundan çek ve tamamla
        var order = command.RecipientAddress;
        if (_fulfillmentService != null && !string.IsNullOrWhiteSpace(command.ShopId))
        {
            if (order == null || string.IsNullOrWhiteSpace(order.BuyerName) || string.IsNullOrWhiteSpace(order.StreetAddress) || string.IsNullOrWhiteSpace(order.State))
            {
                try
                {
                    var queue = await _fulfillmentService.GetFulfillmentQueueAsync(command.ShopId, 90, null, cancellationToken);
                    var queueOrder = queue?.FirstOrDefault(o => o.ReceiptId == command.ReceiptId);
                    if (queueOrder != null)
                    {
                        if (order == null)
                        {
                            order = queueOrder;
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(order.BuyerName)) order.BuyerName = queueOrder.BuyerName;
                            if (string.IsNullOrWhiteSpace(order.StreetAddress)) order.StreetAddress = queueOrder.StreetAddress;
                            if (string.IsNullOrWhiteSpace(order.SecondAddress)) order.SecondAddress = queueOrder.SecondAddress;
                            if (string.IsNullOrWhiteSpace(order.City)) order.City = queueOrder.City;
                            if (string.IsNullOrWhiteSpace(order.State)) order.State = queueOrder.State;
                            if (string.IsNullOrWhiteSpace(order.PostalCode)) order.PostalCode = queueOrder.PostalCode;
                            if (string.IsNullOrWhiteSpace(order.CountryCode) || order.CountryCode == "US") order.CountryCode = queueOrder.CountryCode;
                            if (string.IsNullOrWhiteSpace(order.Phone)) order.Phone = queueOrder.Phone;
                            if (string.IsNullOrWhiteSpace(order.BuyerEmail)) order.BuyerEmail = queueOrder.BuyerEmail;
                            if (string.IsNullOrWhiteSpace(order.IossNumber)) order.IossNumber = queueOrder.IossNumber;
                            if (order.Items == null || order.Items.Count == 0) order.Items = queueOrder.Items;
                            if (order.TotalPrice <= 0) order.TotalPrice = queueOrder.TotalPrice;
                        }
                    }
                }
                catch { }
            }
        }

        if (order == null)
        {
            return new CreateCarrierShipmentResult
            {
                Success = false,
                ReceiptId = command.ReceiptId,
                CarrierKey = command.CarrierKey,
                ErrorMessage = $"Sipariş #{command.ReceiptId} alıcı adresi ve detayları bulunamadı."
            };
        }

        if (order.ReceiptId <= 0 && command.ReceiptId > 0)
        {
            order.ReceiptId = command.ReceiptId;
        }

        // Kargo sağlayıcı adını çözümle
        string providerName = ResolveProviderName(command.CarrierKey);

        var context = new ShipmentCreationContext
        {
            Order = order,
            WeightKg = command.WeightKg > 0 ? command.WeightKg : 0.4,
            WidthCm = command.WidthCm > 0 ? command.WidthCm : 15.0,
            LengthCm = command.LengthCm > 0 ? command.LengthCm : 20.0,
            HeightCm = command.HeightCm > 0 ? command.HeightCm : 10.0,
            HsCode = !string.IsNullOrWhiteSpace(command.HsCode) ? command.HsCode : "0302530000",
            SelectedServiceCode = command.ServiceCode,
            SelectedSubCarrier = !string.IsNullOrWhiteSpace(command.SubCarrier) ? command.SubCarrier : "widect",
            ServiceType = !string.IsNullOrWhiteSpace(command.ServiceType) ? command.ServiceType : "Eco Express",
            CargoPrice = command.CargoPrice,
            NotifyEtsy = command.NotifyEtsy,
            IsDdp = command.IsDdp,
            DeclaredValueUsd = command.DeclaredValueUsd,
            DeclaredQuantity = command.DeclaredQuantity
        };

        // Kargo platformunda gönderiyi oluştur
        var providerResult = await _creationManager.CreateShipmentAsync(providerName, context, cancellationToken);

        if (!providerResult.IsSuccess)
        {
            return new CreateCarrierShipmentResult
            {
                Success = false,
                ReceiptId = command.ReceiptId,
                CarrierKey = command.CarrierKey,
                ErrorMessage = providerResult.ErrorMessage
            };
        }

        var result = new CreateCarrierShipmentResult
        {
            Success = true,
            ReceiptId = command.ReceiptId,
            CarrierKey = command.CarrierKey,
            TrackingNumber = providerResult.TrackingNumber,
            CarrierShipmentId = providerResult.ShipmentId,
            LabelUrl = providerResult.LabelUrl
        };

        // Eğer provider doğrudan Base64 döndüyse veya yerel etiket dosyası üretildiyse Base64 olarak oku
        if (!string.IsNullOrWhiteSpace(providerResult.LabelBase64))
        {
            result.LabelBase64 = providerResult.LabelBase64;
        }
        else if (!string.IsNullOrWhiteSpace(providerResult.LabelUrl) && File.Exists(providerResult.LabelUrl))
        {
            try
            {
                byte[] bytes = await File.ReadAllBytesAsync(providerResult.LabelUrl, cancellationToken);
                result.LabelBase64 = Convert.ToBase64String(bytes);
            }
            catch { }
        }

        // Etsy API'ye otomatik bildirim (Etsy v3 POST /receipts/{id}/tracking)
        if (command.NotifyEtsy && !string.IsNullOrWhiteSpace(result.TrackingNumber) && !string.IsNullOrWhiteSpace(command.ShopId))
        {
            try
            {
                string carrierForEtsy = MapCarrierNameForEtsy(command.CarrierKey, command.SubCarrier);
                bool etsySubmitted = await _logisticsApiClient.SubmitTrackingAsync(
                    command.ShopId,
                    command.ReceiptId,
                    result.TrackingNumber,
                    carrierForEtsy,
                    sendBcc: false,
                    cancellationToken);

                result.EtsyTrackingSubmitted = etsySubmitted;
                result.EtsyTrackingMessage = etsySubmitted
                    ? "Takip numarası Etsy'ye başarıyla iletildi."
                    : "Takip numarası kargo platformunda oluşturuldu ancak Etsy'ye iletilemedi. Lütfen Etsy panelinden kontrol ediniz.";
            }
            catch (Exception ex)
            {
                result.EtsyTrackingSubmitted = false;
                result.EtsyTrackingMessage = $"Etsy takip bildirimi hatası: {ex.Message}";
            }
        }
        else if (!command.NotifyEtsy)
        {
            result.EtsyTrackingSubmitted = false;
            result.EtsyTrackingMessage = "🛡️ Test modu: Etsy mağazanıza bildirilmedi. Siparişiniz Etsy üzerinde güvende.";
        }

        // Yerel sipariş servisinde kargolandı olarak işaretle (yalnızca Etsy'ye bildirim istendiyse)
        if (command.NotifyEtsy && _orderService != null)
        {
            try
            {
                await _orderService.MarkOrderAsShippedAsync(
                    command.ReceiptId,
                    providerName,
                    result.TrackingNumber,
                    result.LabelUrl);
            }
            catch { }
        }

        // SQLite yerel sipariş deposuna takip no, etiket URL, kargo firması, GTİP ve paket ölçülerini kalıcı olarak kaydet
        if (_addressRepository != null && command.ReceiptId > 0 && !string.IsNullOrWhiteSpace(result.TrackingNumber))
        {
            try
            {
                var metaRecord = new OrderAddressRecord(
                    command.ReceiptId,
                    order.BuyerName ?? string.Empty,
                    order.BuyerEmail ?? string.Empty,
                    order.Phone ?? string.Empty,
                    order.StreetAddress ?? string.Empty,
                    order.SecondAddress ?? string.Empty,
                    order.City ?? string.Empty,
                    order.State ?? string.Empty,
                    order.PostalCode ?? string.Empty,
                    order.CountryCode ?? string.Empty,
                    order.CountryName ?? string.Empty,
                    "ShipmentCreated",
                    DateTime.UtcNow)
                {
                    IossNumber = order.IossNumber ?? string.Empty,
                    ShippingCostUsd = command.CargoPrice > 0 ? command.CargoPrice : order.ShippingCostUsd,
                    ProductCostUsd = order.ProductCostUsd,
                    WeightKg = command.WeightKg > 0 ? command.WeightKg : order.WeightKg,
                    WidthCm = command.WidthCm > 0 ? command.WidthCm : order.WidthCm,
                    LengthCm = command.LengthCm > 0 ? command.LengthCm : order.LengthCm,
                    HeightCm = command.HeightCm > 0 ? command.HeightCm : order.HeightCm,
                    GtipCode = !string.IsNullOrWhiteSpace(command.HsCode) ? command.HsCode : order.GtipCode,
                    SelectedCarrier = command.CarrierKey ?? providerName,
                    CarrierServiceName = !string.IsNullOrWhiteSpace(command.ServiceType) ? command.ServiceType : providerName,
                    TrackingCode = result.TrackingNumber,
                    LabelUrl = result.LabelUrl ?? string.Empty
                };

                await _addressRepository.SaveAsync(metaRecord, cancellationToken);
            }
            catch { }
        }

        return result;
    }

    public async Task<ConnectCarrierResult> ConnectCarrierAsync(
        ConnectCarrierCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command == null || string.IsNullOrWhiteSpace(command.CarrierKey))
        {
            return new ConnectCarrierResult { Success = false, Message = "Kargo firması belirtilmedi." };
        }

        string key = command.CarrierKey.Trim().ToLowerInvariant();

        if (key.Contains("shipentegra"))
        {
            var settings = ShipEntegraSettingsStore.Load();

            if (!string.IsNullOrWhiteSpace(command.ApiKey)) settings.ApiKey = command.ApiKey.Trim();
            if (!string.IsNullOrWhiteSpace(command.ApiSecret)) settings.ApiSecret = command.ApiSecret.Trim();
            if (!string.IsNullOrWhiteSpace(command.BearerToken)) settings.BearerToken = command.BearerToken.Trim();
            if (!string.IsNullOrWhiteSpace(command.Email)) settings.SavedEmail = command.Email.Trim();
            if (!string.IsNullOrWhiteSpace(command.Password)) settings.EncryptedPassword = command.Password.Trim();

            string? authWarning = null;

            // EÄŸer API Key ve Secret varsa resmi endpoint'ten token almaya Ã§alÄ±ÅŸ
            if (_shipEntegraApiClient != null && !string.IsNullOrWhiteSpace(settings.ApiKey) && !string.IsNullOrWhiteSpace(settings.ApiSecret))
            {
                try
                {
                    var tokens = await _shipEntegraApiClient.AuthenticateWithClientCredentialsAsync(settings.ApiKey, settings.ApiSecret, cancellationToken);
                    if (tokens != null && !string.IsNullOrWhiteSpace(tokens.AccessToken))
                    {
                        settings.BearerToken = tokens.AccessToken;
                        settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                        if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
                        {
                            settings.RefreshToken = tokens.RefreshToken;
                            settings.RefreshTokenLastUpdatedUtc = DateTime.UtcNow;
                        }
                    }
                    else
                    {
                        authWarning = "API AnahtarlarÄ±nÄ±z kaydedildi ancak ShipEntegra 'Yetkisiz API istemcisi (ERR.12015.1035)' yanÄ±tÄ± verdi. ShipEntegra panelinden API yetkinizi kontrol ediniz veya doÄŸrudan web oturum token'Ä±nÄ±zÄ± giriniz.";
                    }
                }
                catch (Exception ex)
                {
                    authWarning = $"API AnahtarÄ± ile token alÄ±nÄ±rken hata oluÅŸtu: {ex.Message}";
                }
            }

            // EÄŸer token yoksa veya sÃ¼resi dolmuÅŸsa ve e-posta/ÅŸifre varsa LoginAsync dene
            if ((string.IsNullOrWhiteSpace(settings.BearerToken) || JwtTokenInspector.IsExpired(settings.CleanToken)) &&
                _shipEntegraApiClient != null && !string.IsNullOrWhiteSpace(settings.SavedEmail) && !string.IsNullOrWhiteSpace(settings.EncryptedPassword))
            {
                try
                {
                    var tokens = await _shipEntegraApiClient.LoginAsync(settings.SavedEmail, settings.EncryptedPassword, cancellationToken);
                    if (tokens != null && !string.IsNullOrWhiteSpace(tokens.AccessToken))
                    {
                        settings.BearerToken = tokens.AccessToken;
                        settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                        if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
                        {
                            settings.RefreshToken = tokens.RefreshToken;
                            settings.RefreshTokenLastUpdatedUtc = DateTime.UtcNow;
                        }
                        authWarning = null;
                    }
                }
                catch { }
            }

            ShipEntegraSettingsStore.Save(settings);

            bool isConnected = settings.HasValidTokenFormat || (!string.IsNullOrWhiteSpace(settings.ApiKey) && !string.IsNullOrWhiteSpace(settings.ApiSecret));
            string? snippet = settings.HasValidTokenFormat
                ? (settings.CleanToken.Length > 8 ? settings.CleanToken[..4] + "..." + settings.CleanToken[^4..] : "***")
                : (!string.IsNullOrWhiteSpace(settings.ApiKey) ? settings.ApiKey[..4] + "..." : null);

            string message;
            if (isConnected)
            {
                message = "ShipEntegra baÄŸlantÄ±sÄ± ve aktif oturum token'Ä± baÅŸarÄ±yla kaydedildi ve doÄŸrulandÄ±.";
            }
            else if (!string.IsNullOrWhiteSpace(authWarning))
            {
                message = authWarning;
            }
            else
            {
                message = "ShipEntegra ayarlarÄ± kaydedildi ancak geÃ§erli bir oturum token'Ä± bulunamadÄ±. LÃ¼tfen geÃ§erli bir web oturum token'Ä± giriniz.";
            }

            return new ConnectCarrierResult
            {
                Success = isConnected || !string.IsNullOrWhiteSpace(settings.ApiKey) || !string.IsNullOrWhiteSpace(settings.SavedEmail),
                CarrierKey = "shipentegra",
                IsConnected = isConnected,
                TokenSnippet = snippet,
                Message = message
            };
        }

        if (key.Contains("shiptomore"))
        {
            var clientId = command.ApiKey?.Trim() ?? command.BearerToken?.Trim();
            var clientSecret = command.ApiSecret?.Trim();

            if (!string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret))
            {
                ShiptomoreSettingsStore.SaveCredentials(clientId, clientSecret);
            }

            bool isConnected = ShiptomoreSettingsStore.HasCredentials();
            string? snippet = clientId != null && clientId.Length > 8
                ? clientId[..4] + "..." + clientId[^4..]
                : null;

            IReadOnlyList<string>? providers = null;
            if (_shiptomoreApi != null && isConnected)
            {
                try
                {
                    providers = await _shiptomoreApi.GetProvidersAsync(cancellationToken);
                }
                catch { }
            }

            string msg = providers != null && providers.Count > 0
                ? $"Ship to More API bağlantısı başarıyla doğrulandı. Canlı sağlayıcılar: {string.Join(", ", providers)}"
                : (isConnected ? "Ship to More API anahtarları kaydedildi." : "Lütfen geçerli Client ID ve Client Secret girin.");

            return new ConnectCarrierResult
            {
                Success = true,
                CarrierKey = "shiptomore",
                IsConnected = isConnected,
                TokenSnippet = snippet,
                Message = msg
            };
        }

        if (key.Contains("aras"))
        {
            var settings = ArasGlobalSettingsStore.Load();
            string token = (command.BearerToken ?? command.ApiKey ?? string.Empty).Trim();
            if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = token.Substring("Bearer ".Length).Trim();
            }

            if (!string.IsNullOrWhiteSpace(token))
            {
                settings.BearerToken = token;
                settings.TokenLastUpdatedUtc = DateTime.UtcNow;
            }
            if (!string.IsNullOrWhiteSpace(command.RefreshToken))
            {
                settings.RefreshToken = command.RefreshToken.Trim();
            }
            if (!string.IsNullOrWhiteSpace(command.Email)) settings.SavedEmail = command.Email.Trim();
            if (!string.IsNullOrWhiteSpace(command.Password)) settings.EncryptedPassword = command.Password.Trim();

            ArasGlobalSettingsStore.Save(settings);

            // 1. Eğer token verilmediyse ama kayıtlı RefreshToken varsa sessizce yenilemeyi dene
            if (string.IsNullOrWhiteSpace(token) && !command.OpenBrowser && !settings.IsTokenValid && settings.HasValidRefreshToken && _arasGlobalApiClient != null)
            {
                string? refreshed = await _arasGlobalApiClient.RefreshAccessTokenAsync(settings.CleanToken, settings.CleanRefreshToken, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(refreshed))
                {
                    settings = ArasGlobalSettingsStore.Load();
                    settings.BearerToken = refreshed;
                    settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                    ArasGlobalSettingsStore.Save(settings);
                }
            }

            // 2. Tarayıcıdan yakalama istendiyse veya şifreyle otomatik giriş istendiyse Puppeteer ile yakala
            if ((command.OpenBrowser || (string.IsNullOrWhiteSpace(token) && (!string.IsNullOrWhiteSpace(command.Email) || !string.IsNullOrWhiteSpace(settings.SavedEmail))))
                && (!settings.IsTokenValid || command.OpenBrowser)
                && _sessionManager != null)
            {
                string? captured = await _sessionManager.RefreshArasGlobalTokenAsync(
                    settings.SavedEmail,
                    settings.EncryptedPassword,
                    showBrowser: command.OpenBrowser || string.IsNullOrWhiteSpace(settings.EncryptedPassword),
                    ct: cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(captured))
                {
                    settings = ArasGlobalSettingsStore.Load();
                    if (string.IsNullOrWhiteSpace(settings.CleanToken))
                    {
                        settings.BearerToken = captured;
                        settings.TokenLastUpdatedUtc = DateTime.UtcNow;
                        ArasGlobalSettingsStore.Save(settings);
                    }
                }
            }

            settings = ArasGlobalSettingsStore.Load();
            bool isConnected = settings.IsTokenValid;
            string? snippet = !string.IsNullOrWhiteSpace(settings.CleanToken) && settings.CleanToken.Length > 8
                ? settings.CleanToken[..4] + "..." + settings.CleanToken[^4..]
                : null;

            return new ConnectCarrierResult
            {
                Success = isConnected,
                CarrierKey = "aras",
                IsConnected = isConnected,
                TokenSnippet = snippet,
                BearerToken = isConnected ? settings.CleanToken : null,
                RefreshToken = settings.HasValidRefreshToken ? settings.CleanRefreshToken : null,
                ExpiresAtUtc = settings.GetTokenExpiryUtc(),
                Message = isConnected
                    ? "Aras Global oturum tokenı yakalandı, şifreli olarak kaydedildi ve aktif edildi."
                    : "Aras Global oturum tokenı yakalanamadı. Lütfen 'Tarayıcıda Giriş Yap & Yakala' butonunu kullanın veya geçerli bir Bearer Token girin."
            };
        }

        if (key.Contains("navlungo"))
        {
            var settings = NavlungoSettingsStore.Load();
            string token = NavlungoSettings.SanitizeRawToken(command.BearerToken ?? command.ApiKey);
            string? expiredJwtWarning = null;
            if (!string.IsNullOrWhiteSpace(token))
            {
                if (NavlungoSettings.LooksLikeJwt(token))
                {
                    string cleanJwt = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                        ? NavlungoSettings.SanitizeRawToken(token["Bearer ".Length..])
                        : token;
                    settings.IdToken = cleanJwt;
                    DateTime? jwtExp = JwtTokenInspector.GetExpirationUtc(cleanJwt);
                    settings.ExpiresAtUtc = jwtExp;
                    if (JwtTokenInspector.IsExpired(cleanJwt))
                    {
                        expiredJwtWarning = jwtExp.HasValue
                            ? $"Yapıştırdığınız Navlungo JWT token'ının süresi dolmuş ({jwtExp.Value:yyyy-MM-dd HH:mm} UTC). Lütfen ship.navlungo.com üzerinden güncel token alın."
                            : "Yapıştırdığınız Navlungo JWT token'ının süresi dolmuş. Lütfen güncel token alın.";
                    }
                }
                else
                {
                    settings.SessionCookie = token;
                    // Yeni çerez kaydedilirken eski süresi dolmuş JWT'yi temizle
                    if (NavlungoSettings.LooksLikeJwt(settings.CleanToken) && JwtTokenInspector.IsExpired(settings.CleanToken))
                    {
                        settings.IdToken = string.Empty;
                    }
                    settings.ExpiresAtUtc = DateTime.UtcNow.AddHours(12);
                }
                settings.TokenLastUpdatedUtc = DateTime.UtcNow;
            }
            if (!string.IsNullOrWhiteSpace(command.Email)) settings.SavedEmail = command.Email.Trim();
            if (!string.IsNullOrWhiteSpace(command.Password)) settings.EncryptedPassword = command.Password.Trim();

            NavlungoSettingsStore.Save(settings);

            string? captureError = expiredJwtWarning;
            if ((command.OpenBrowser || (string.IsNullOrWhiteSpace(token) && (!settings.IsSessionValid || !string.IsNullOrWhiteSpace(settings.SavedEmail))))
                && _sessionManager != null)
            {
                string? captured = await _sessionManager.RefreshNavlungoTokenAsync(
                    settings.SavedEmail,
                    settings.EncryptedPassword,
                    showBrowser: command.OpenBrowser,
                    statusCallback: msg => captureError = msg,
                    ct: cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(captured))
                {
                    settings = NavlungoSettingsStore.Load();
                }
            }

            string activeToken = !string.IsNullOrWhiteSpace(settings.CleanToken) && !JwtTokenInspector.IsExpired(settings.CleanToken)
                ? settings.CleanToken
                : (settings.SessionCookie ?? string.Empty);
            bool isConnected = settings.IsSessionValid;
            string? snippet = isConnected && activeToken.Length > 8
                ? activeToken[..4] + "..." + activeToken[^4..]
                : null;

            return new ConnectCarrierResult
            {
                Success = isConnected,
                CarrierKey = "navlungo",
                IsConnected = isConnected,
                TokenSnippet = snippet,
                BearerToken = isConnected ? activeToken : null,
                ExpiresAtUtc = settings.GetTokenExpiryUtc(),
                Message = isConnected
                    ? "Navlungo oturum bilgileri başarıyla yenilendi ve kaydedildi."
                    : (captureError ?? "Navlungo oturumu yenilenemedi. Lütfen 'Tarayıcıda Giriş Yap & Yakala' ile giriş yapın veya geçerli Token/Çerez girin.")
            };
        }

        return new ConnectCarrierResult
        {
            Success = true,
            CarrierKey = key,
            IsConnected = true,
            Message = $"{key} kimlik bilgileri başarıyla kaydedildi."
        };
    }

    public async Task<IReadOnlyList<CarrierSessionStatusDto>> GetCarrierSessionsAsync(CancellationToken ct = default)
    {
        var list = new List<CarrierSessionStatusDto>();

        // 1. Aras Global (varsa süresi geçmiş token'ı RefreshToken ile otomatik yenile)
        var aras = ArasGlobalSettingsStore.Load();
        if (!aras.IsTokenValid && aras.HasValidRefreshToken && _arasGlobalApiClient != null)
        {
            string? refreshed = await _arasGlobalApiClient.RefreshAccessTokenAsync(aras.CleanToken, aras.CleanRefreshToken, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(refreshed))
            {
                aras.BearerToken = refreshed;
                aras.TokenLastUpdatedUtc = DateTime.UtcNow;
                ArasGlobalSettingsStore.Save(aras);
            }
        }
        string arasClean = aras.CleanToken;
        list.Add(new CarrierSessionStatusDto
        {
            CarrierKey = "aras",
            CarrierName = "Aras Global",
            IsConnected = aras.IsTokenValid,
            HasRefreshToken = aras.HasValidRefreshToken,
            BearerToken = aras.IsTokenValid ? arasClean : null,
            TokenSnippet = arasClean.Length > 8 ? arasClean[..4] + "..." + arasClean[^4..] : null,
            SavedEmail = aras.SavedEmail,
            ExpiresAtUtc = aras.GetTokenExpiryUtc(),
            UpdatedAtUtc = aras.TokenLastUpdatedUtc
        });

        // 2. ShipEntegra
        var se = ShipEntegraSettingsStore.Load();
        string seClean = se.CleanToken;
        DateTime? seExpiry = JwtTokenInspector.GetExpirationUtc(seClean);
        bool seIsExpired = seExpiry.HasValue ? DateTime.UtcNow >= seExpiry.Value : (string.IsNullOrWhiteSpace(seClean) || seClean.Length <= 20);
        bool seConnected = !string.IsNullOrWhiteSpace(seClean) && !seIsExpired;
        list.Add(new CarrierSessionStatusDto
        {
            CarrierKey = "shipentegra",
            CarrierName = "ShipEntegra",
            IsConnected = seConnected,
            HasRefreshToken = !string.IsNullOrWhiteSpace(se.RefreshToken),
            BearerToken = se.HasValidTokenFormat ? seClean : null,
            ApiKey = se.ApiKey,
            TokenSnippet = seClean.Length > 8 ? seClean[..4] + "..." + seClean[^4..] : null,
            SavedEmail = se.SavedEmail,
            ExpiresAtUtc = JwtTokenInspector.GetExpirationUtc(seClean),
            UpdatedAtUtc = se.TokenLastUpdatedUtc
        });

        // 3. Navlungo (Öncelik 1: Resmî Shipping API client_credentials, 2: Store API OAuth2, 3: Legacy Portal)
        NavlungoShippingCredentialsState? navShippingCreds = null;
        NavlungoUserConnectionState? navStoreConn = null;
        string? activeUserId = _currentUserAccessor?.UserId;
        if (!string.IsNullOrWhiteSpace(activeUserId))
        {
            if (_navlungoShippingCredentialRepository != null)
            {
                try { navShippingCreds = await _navlungoShippingCredentialRepository.GetByUserIdAsync(activeUserId, ct).ConfigureAwait(false); }
                catch { }
            }
            if (_navlungoConnectionRepository != null)
            {
                try { navStoreConn = await _navlungoConnectionRepository.GetByUserIdAsync(activeUserId, ct).ConfigureAwait(false); }
                catch { }
            }
        }

        if (navShippingCreds != null && navShippingCreds.HasCredentials)
        {
            string envLabel = navShippingCreds.Environment == NavlungoEnvironment.Production ? "Canlı" : "QA Test";
            string label = $"Shipping API ({envLabel})";
            list.Add(new CarrierSessionStatusDto
            {
                CarrierKey = "navlungo",
                CarrierName = "Navlungo",
                IsConnected = true,
                HasRefreshToken = true,
                BearerToken = null,
                ApiKey = navShippingCreds.ClientId,
                TokenSnippet = label,
                SavedEmail = label,
                UpdatedAtUtc = navShippingCreds.UpdatedAtUtc
            });
        }
        else if (navStoreConn != null && navStoreConn.IsUsable)
        {
            string storeLabel = !string.IsNullOrWhiteSpace(navStoreConn.StoreName)
                ? $"Store API · {navStoreConn.StoreName}"
                : $"Store API ({navStoreConn.Environment})";
            list.Add(new CarrierSessionStatusDto
            {
                CarrierKey = "navlungo",
                CarrierName = "Navlungo",
                IsConnected = true,
                HasRefreshToken = navStoreConn.HasRefreshToken,
                BearerToken = null,
                TokenSnippet = storeLabel,
                SavedEmail = storeLabel,
                ExpiresAtUtc = navStoreConn.AccessTokenExpiresAtUtc > DateTime.MinValue ? navStoreConn.AccessTokenExpiresAtUtc : null,
                UpdatedAtUtc = navStoreConn.UpdatedAtUtc
            });
        }
        else
        {
            var nav = NavlungoSettingsStore.Load();
            string navToken = (!string.IsNullOrWhiteSpace(nav.CleanToken) ? nav.CleanToken : nav.SessionCookie) ?? string.Empty;
            bool navConnected = nav.IsSessionValid;
            list.Add(new CarrierSessionStatusDto
            {
                CarrierKey = "navlungo",
                CarrierName = "Navlungo",
                IsConnected = navConnected,
                HasRefreshToken = !string.IsNullOrWhiteSpace(nav.SavedEmail),
                BearerToken = navConnected ? navToken : null,
                TokenSnippet = navToken.Length > 8 ? navToken[..4] + "..." + navToken[^4..] : null,
                SavedEmail = nav.SavedEmail,
                ExpiresAtUtc = nav.GetTokenExpiryUtc(),
                UpdatedAtUtc = nav.TokenLastUpdatedUtc
            });
        }

        // 4. ShipToMore
        var stm = ShiptomoreSettingsStore.Load();
        string stmKey = stm.ClientId?.Trim() ?? string.Empty;
        bool stmConnected = ShiptomoreSettingsStore.HasCredentials();
        list.Add(new CarrierSessionStatusDto
        {
            CarrierKey = "shiptomore",
            CarrierName = "ShipToMore",
            IsConnected = stmConnected,
            HasRefreshToken = false,
            BearerToken = stmConnected ? stmKey : null,
            ApiKey = stmKey,
            TokenSnippet = stmKey.Length > 8 ? stmKey[..4] + "..." + stmKey[^4..] : null
        });

        return list;
    }


    public async Task<CarrierQuotesResponseDto> GetCarrierQuotesAsync(
        CarrierQuotesQuery query,
        CancellationToken cancellationToken = default)
    {
        query ??= new CarrierQuotesQuery();
        string country = string.IsNullOrWhiteSpace(query.CountryCode) ? "US" : query.CountryCode.Trim().ToUpperInvariant();
        double weight = query.WeightKg > 0 ? query.WeightKg : 0.4;
        double width = query.WidthCm > 0 ? query.WidthCm : 15.0;
        double length = query.LengthCm > 0 ? query.LengthCm : 20.0;
        double height = query.HeightCm > 0 ? query.HeightCm : 10.0;
        decimal usdTry = query.UsdTryRate > 0 ? query.UsdTryRate : 36.25m;
        string hsDigits = new string((query.HsCode ?? string.Empty).Where(char.IsDigit).ToArray());
        string hsCode = string.IsNullOrWhiteSpace(hsDigits) ? "3926400000" : hsDigits;
        decimal declaredValue = query.DeclaredValueUsd.HasValue && query.DeclaredValueUsd.Value.Value > 0m
            ? query.DeclaredValueUsd.Value.Value
            : 1.00m;
        int quantity = query.Quantity > 0 ? query.Quantity : 1;

        double desi = Math.Round((width * length * height) / 5000.0, 2);
        double billable = Math.Max(weight, desi);

        var sePricing = new ShipEntegraPricingService(_shipEntegraApiClient);
        var arasPricing = new ArasGlobalPricingService(_arasGlobalApiClient);

        var seTask = SafeFetchShipEntegraQuotesAsync(sePricing, new ShipEntegraQuoteRequest
        {
            ReceiverCountry = country,
            ReceiverPostalCode = string.IsNullOrWhiteSpace(query.PostalCode) ? "10001" : query.PostalCode,
            WeightKg = weight,
            WidthCm = width,
            LengthCm = length,
            HeightCm = height,
            HsCode = hsCode,
            DeclaredValueUsd = declaredValue,
            Quantity = quantity
        }, cancellationToken);

        var arasTask = SafeFetchArasQuotesAsync(arasPricing, new ArasGlobalQuoteRequest
        {
            ReceiverCountry = country,
            ReceiverPostalCode = string.IsNullOrWhiteSpace(query.PostalCode) ? "10001" : query.PostalCode,
            ReceiverCity = query.City ?? string.Empty,
            ReceiverState = query.State ?? string.Empty,
            WeightKg = weight,
            WidthCm = width,
            LengthCm = length,
            HeightCm = height
        }, cancellationToken);

        var stmTask = _shiptomoreApi != null
            ? SafeFetchShiptomoreQuotesAsync(_shiptomoreApi, new ShiptomoreQuoteRequest
            {
                ToCountry = country,
                WeightKg = weight,
                WidthCm = width,
                LengthCm = length,
                HeightCm = height,
                Quantity = 1,
                IsDdp = query.IsDdp,
                DeclaredValueUsd = Math.Round(declaredValue * quantity, 2)
            }, cancellationToken)
            : Task.FromResult<(List<ShiptomoreQuoteOffer> Offers, string? Warning)>((new List<ShiptomoreQuoteOffer>(), null));

        Task<IReadOnlyList<ShiptomoreHsCode>> stmHsTask = (_shiptomoreApi != null && country == "US" && hsCode.Length >= 6)
            ? SafeSearchShiptomoreHsAsync(_shiptomoreApi, hsCode[..Math.Min(8, hsCode.Length)], cancellationToken)
            : Task.FromResult<IReadOnlyList<ShiptomoreHsCode>>(Array.Empty<ShiptomoreHsCode>());

        var navReq = new NavlungoQuoteRequest
        {
            FromCountry = "TR",
            ToCountry = country,
            WeightKg = weight,
            LengthCm = length,
            WidthCm = width,
            HeightCm = height,
            PostalCode = string.IsNullOrWhiteSpace(query.PostalCode) ? "10001" : query.PostalCode,
            City = query.City ?? string.Empty,
            State = query.State ?? string.Empty,
            DeclaredValueUsd = Math.Round(declaredValue * quantity, 2)
        };
        var navSettings = NavlungoSettingsStore.Load();
        Task<(List<NavlungoQuoteOffer> Offers, string? Warning)> navTask = FetchNavlungoQuotesUnifiedAsync(
            query, navReq, hsCode, quantity, declaredValue, navSettings, cancellationToken);

        await Task.WhenAll(seTask, arasTask, stmTask, stmHsTask, navTask);

        var (seResult, seWarning) = await seTask;
        var (arasResult, arasWarning) = await arasTask;
        var (stmOffers, stmWarning) = await stmTask;
        string? navWarning = null;

        IReadOnlyList<ShiptomoreHsCode> stmHsCodes = await stmHsTask;
        var (defaultGenRate, defaultAddRate, defaultAddHts) = ShipEntegraTariffCalculator.GetDefaultDutyRates(hsCode, country);
        var matchedStmHs = stmHsCodes.FirstOrDefault(h => h.UsTariffRate.HasValue && h.UsTariffRate.Value > 0.0);
        decimal? stmLiveUsRate = matchedStmHs?.UsTariffRate != null
            ? Math.Round((decimal)matchedStmHs.UsTariffRate.Value, 2)
            : null;
        var seRefOffer = seResult.Offers.FirstOrDefault(o => o.GeneralDutyRatePercent > 0m || o.AdditionalDutyRatePercent > 0m);
        decimal baseGenRate = seRefOffer != null && seRefOffer.GeneralDutyRatePercent > 0m ? seRefOffer.GeneralDutyRatePercent : defaultGenRate;
        decimal baseAddRate = seRefOffer != null && seRefOffer.AdditionalDutyRatePercent > 0m ? seRefOffer.AdditionalDutyRatePercent : defaultAddRate;
        string baseAddHts = seRefOffer != null && !string.IsNullOrWhiteSpace(seRefOffer.AdditionalDutyHtsCode)
            ? seRefOffer.AdditionalDutyHtsCode
            : defaultAddHts;
        decimal declaredTotalUsd = Math.Round(declaredValue * quantity, 2);

        var quotes = new List<UnifiedCarrierQuoteDto>();

        // 1. Aras Global Teklifleri (Navlun tek kalem, Gümrük/DDP ayrıntı kartı)
        foreach (var offer in arasResult.Offers)
        {
            decimal priceUsd = Math.Round(offer.Price, 2);
            var (ddpFee, ddpListFee, ddpLabel) = ResolveCarrierDdpProcessingFee("aras", offer.Cargo, offer.ProviderServiceType);
            var quote = new UnifiedCarrierQuoteDto
            {
                CarrierKey = "aras",
                CarrierName = "Aras Global",
                ServiceCode = offer.Cargo.ToLowerInvariant().Replace(" ", "-"),
                ServiceType = $"{offer.Cargo} — {offer.ProviderServiceType}".Trim(' ', '—'),
                SubCarrier = offer.Cargo,
                EstimatedDays = offer.DeliveryDaysText,
                PriceUsd = priceUsd,
                PriceTry = Math.Round(priceUsd * usdTry, 2),
                IsLive = arasResult.IsLive && offer.IsLivePrice,
                QuoteSourceBadge = (arasResult.IsLive && offer.IsLivePrice) ? "Canlı teklif" : "Tahmini tarife",
                HasDetailedBreakdown = false,
                BillableWeightKg = billable,
                UnDiscountedPriceUsd = offer.UnDiscountedPrice > priceUsd ? Math.Round(offer.UnDiscountedPrice, 2) : null,
                DiscountRatePercent = offer.DiscountRate > 0 ? Math.Round(offer.DiscountRate, 1) : null
            };
            ApplyCustomsBreakdownToQuote(
                quote, declaredTotalUsd, hsCode, baseGenRate, baseAddRate, baseAddHts,
                ddpFee, ddpListFee, ddpLabel,
                country == "US" ? "ABD Tarife + Taşıyıcı DDP Ücreti" : "Tahmini Gümrük Tarifesi",
                usdTry);
            quotes.Add(quote);
        }

        // 2. ShipEntegra Teklifleri (Resmî API'den tam navlun kırılımı ve Hızlı Gümrük / DDP)
        foreach (var offer in seResult.Offers)
        {
            decimal priceUsd = Math.Round(offer.TotalPrice > 0 ? offer.TotalPrice : offer.CargoPrice, 2);
            string label = !string.IsNullOrWhiteSpace(offer.ClearServiceName) ? offer.ClearServiceName : offer.ServiceName;
            decimal fastCustoms = offer.FastCustomsPaymentUsd;
            decimal grandTotal = offer.GrandTotalUsd > 0 ? offer.GrandTotalUsd : Math.Round(priceUsd + fastCustoms, 2);
            decimal discFreight = offer.DiscountedTotalPriceUsd > 0 ? offer.DiscountedTotalPriceUsd : priceUsd;
            decimal discGrand = offer.DiscountedGrandTotalUsd > 0 ? offer.DiscountedGrandTotalUsd : Math.Round(discFreight + fastCustoms, 2);

            quotes.Add(new UnifiedCarrierQuoteDto
            {
                CarrierKey = "shipentegra",
                CarrierName = "ShipEntegra",
                ServiceCode = offer.ServiceName,
                ServiceType = $"{label} — {offer.ServiceType}",
                SubCarrier = label.Contains("UPS", StringComparison.OrdinalIgnoreCase) ? "UPS"
                    : label.Contains("FedEx", StringComparison.OrdinalIgnoreCase) ? "FedEx"
                    : label.Contains("DHL", StringComparison.OrdinalIgnoreCase) ? "DHL"
                    : "ShipEntegra",
                EstimatedDays = offer.DeliveryDaysText,
                PriceUsd = priceUsd,
                PriceTry = Math.Round(priceUsd * usdTry, 2),
                IsLive = seResult.IsLive && offer.IsLivePrice,
                QuoteSourceBadge = (seResult.IsLive && offer.IsLivePrice) ? "Canlı teklif" : "Tahmini tarife",
                HasDetailedBreakdown = true,
                HasCustomsBreakdown = true,
                CustomsSourceBadge = (seResult.IsLive && offer.IsLivePrice) ? "Canlı ShipEntegra DDP API" : "Tahmini Gümrük Tarifesi",
                CarrierProcessingFeeLabel = "Taşıyıcı İşlem Bedeli",
                BillableWeightKg = billable,
                BaseCargoPriceUsd = Math.Round(offer.CargoPrice, 2),
                FuelCostUsd = Math.Round(offer.FuelCost, 2),
                FuelMultiplierPercent = Math.Round(offer.FuelMultiplierPercent, 2),
                AdditionalFeeUsd = Math.Round(offer.AdditionalFeeUsd, 2),
                AdditionalFeeDescription = offer.AdditionalFeeDescription,
                DiscountedFreightUsd = discFreight,
                PricingTemplate = offer.PricingTemplate,
                ReturnPolicyNote = offer.ReturnPolicyNote,
                InsuranceNote = offer.InsuranceNote,
                DeclaredValueUsd = offer.DeclaredValueUsd > 0 ? offer.DeclaredValueUsd : declaredTotalUsd,
                HsCode = !string.IsNullOrWhiteSpace(offer.HsCode) ? offer.HsCode : hsCode,
                GeneralDutyUsd = offer.GeneralDutyUsd,
                GeneralDutyRatePercent = offer.GeneralDutyRatePercent,
                AdditionalDutyUsd = offer.AdditionalDutyUsd,
                AdditionalDutyRatePercent = offer.AdditionalDutyRatePercent,
                AdditionalDutyHtsCode = offer.AdditionalDutyHtsCode,
                TaxAndDutySubtotalUsd = offer.TaxAndDutySubtotalUsd,
                CarrierProcessingFeeUsd = offer.CarrierProcessingFeeUsd,
                FastCustomsPaymentUsd = fastCustoms,
                FastCustomsPaymentTry = Math.Round(fastCustoms * usdTry, 2),
                GrandTotalUsd = grandTotal,
                GrandTotalTry = Math.Round(grandTotal * usdTry, 2),
                DiscountedGrandTotalUsd = discGrand
            });
        }

        // 3. Shiptomore Teklifleri (Navlun: gerçek tek kalem API fiyatı; DDP: /v1/hs-codes tarife + taşıyıcı DDP işlem bedeli)
        decimal stmGenRate = stmLiveUsRate ?? baseGenRate;
        string stmCustomsBadge = stmLiveUsRate.HasValue
            ? "Shiptomore HS API + DDP Tarife"
            : "Shiptomore DDP Tarife";

        if (stmOffers.Count > 0)
        {
            foreach (var offer in stmOffers)
            {
                decimal priceUsd = Math.Round(offer.Price, 2);
                var (ddpFee, ddpListFee, ddpLabel) = ResolveCarrierDdpProcessingFee("shiptomore", offer.Carrier, offer.ServiceName, offer);
                var quote = new UnifiedCarrierQuoteDto
                {
                    CarrierKey = "shiptomore",
                    CarrierName = "Shiptomore",
                    ServiceCode = $"{offer.Carrier}:{offer.ServiceName}",
                    ServiceType = $"{offer.Carrier.ToUpperInvariant()} {offer.ServiceName} — Shiptomore",
                    SubCarrier = offer.Carrier.ToUpperInvariant(),
                    EstimatedDays = string.IsNullOrWhiteSpace(offer.DeliveryEstimate) ? "2-5 İş Günü" : offer.DeliveryEstimate,
                    PriceUsd = priceUsd,
                    PriceTry = Math.Round(priceUsd * usdTry, 2),
                    IsLive = true,
                    QuoteSourceBadge = "Canlı teklif",
                    HasDetailedBreakdown = false,
                    BillableWeightKg = offer.BillableWeight > 0 ? Math.Round(offer.BillableWeight, 2) : billable
                };
                ApplyCustomsBreakdownToQuote(
                    quote, declaredTotalUsd, hsCode, stmGenRate, baseAddRate, baseAddHts,
                    ddpFee, ddpListFee, ddpLabel, stmCustomsBadge, usdTry);
                quotes.Add(quote);
            }
        }
        else
        {
            double extraUnits = Math.Max(0, Math.Ceiling((billable - 0.5) / 0.5));
            double mult = country == "US" ? 1.0 : country == "CA" ? 1.08 : 0.94;
            decimal stmEco = Math.Round((decimal)((10.90 + extraUnits * 2.15) * mult), 2);
            decimal stmExp = Math.Round((decimal)((13.45 + extraUnits * 2.55) * mult), 2);

            var (ecoFee, ecoListFee, ecoLabel) = ResolveCarrierDdpProcessingFee("shiptomore", "FedEx", "fedex_express_3day");
            var stmEcoQuote = new UnifiedCarrierQuoteDto
            {
                CarrierKey = "shiptomore",
                CarrierName = "Shiptomore",
                ServiceCode = "fedex:fedex_express_3day",
                ServiceType = "FedEx Express — Shiptomore",
                SubCarrier = "FedEx",
                EstimatedDays = "3-6 İş Günü",
                PriceUsd = stmEco,
                PriceTry = Math.Round(stmEco * usdTry, 2),
                IsLive = false,
                QuoteSourceBadge = "Tahmini tarife",
                HasDetailedBreakdown = false,
                BillableWeightKg = billable
            };
            ApplyCustomsBreakdownToQuote(
                stmEcoQuote, declaredTotalUsd, hsCode, stmGenRate, baseAddRate, baseAddHts,
                ecoFee, ecoListFee, ecoLabel, stmCustomsBadge, usdTry);
            quotes.Add(stmEcoQuote);

            var (expFee, expListFee, expLabel) = ResolveCarrierDdpProcessingFee("shiptomore", "UPS", "ups_express_3day");
            var stmExpQuote = new UnifiedCarrierQuoteDto
            {
                CarrierKey = "shiptomore",
                CarrierName = "Shiptomore",
                ServiceCode = "ups:ups_express_3day",
                ServiceType = "UPS Express — Shiptomore",
                SubCarrier = "UPS",
                EstimatedDays = "2-4 İş Günü",
                PriceUsd = stmExp,
                PriceTry = Math.Round(stmExp * usdTry, 2),
                IsLive = false,
                QuoteSourceBadge = "Tahmini tarife",
                HasDetailedBreakdown = false,
                BillableWeightKg = billable
            };
            ApplyCustomsBreakdownToQuote(
                stmExpQuote, declaredTotalUsd, hsCode, stmGenRate, baseAddRate, baseAddHts,
                expFee, expListFee, expLabel, stmCustomsBadge, usdTry);
            quotes.Add(stmExpQuote);
        }

        // 4. Navlungo Teklifleri (Canlı API veya 4 Kademeli Navlungo Referans Tarifesi + Tam Kalem & DDP Kırılımı)
        {
            var (navOffers, navFetchWarning) = await navTask;
            navWarning = navFetchWarning;
            bool navSessionActive = navSettings != null && navSettings.IsSessionValid;
            bool navUsingLive = navOffers.Count > 0 &&
                navOffers.Any(o => o.DdpFeeUsd > 0m ||
                                   o.Note.Contains("Üye", StringComparison.OrdinalIgnoreCase) ||
                                   o.Note.Contains("API Canlı", StringComparison.OrdinalIgnoreCase));
            if (!navUsingLive)
            {
                // Anonim quick-price-calculator liste fiyatlarını ($30.07 / $37.03) kullanmak yerine
                // ship.navlungo.com üye portalı api.navlungo.com verilerine kalibre edilmiş tarifeyi kullan.
                navOffers = NavlungoFallbackPricing.GenerateRealisticQuotes(navReq);
            }

            foreach (var offer in navOffers)
            {
                decimal priceUsd = Math.Round(offer.Price, 2, MidpointRounding.AwayFromZero);
                decimal baseSystem = offer.BaseSystemOfferUsd > 0m
                    ? Math.Round(offer.BaseSystemOfferUsd, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(Math.Max(0m, priceUsd - offer.FuelSurchargeUsd - offer.PeakSeasonSurchargeUsd), 2, MidpointRounding.AwayFromZero);
                decimal fuelCost = Math.Round(offer.FuelSurchargeUsd, 2, MidpointRounding.AwayFromZero);
                decimal peakFee = Math.Round(offer.PeakSeasonSurchargeUsd, 2, MidpointRounding.AwayFromZero);
                decimal fuelPct = baseSystem > 0m && fuelCost > 0m
                    ? Math.Round((fuelCost / baseSystem) * 100m, 2, MidpointRounding.AwayFromZero)
                    : 0m;

                string carrierSlug = offer.Carrier.ToLowerInvariant() switch
                {
                    "widect" => "nav-widect",
                    "fedex" when offer.ServiceType.Contains("road", StringComparison.OrdinalIgnoreCase) ||
                                 offer.ServiceType.Contains("kara", StringComparison.OrdinalIgnoreCase) ||
                                 offer.ServiceType.Contains("economy", StringComparison.OrdinalIgnoreCase) ||
                                 offer.ServiceName.Contains("kara", StringComparison.OrdinalIgnoreCase) ||
                                 offer.QuoteDescription.Contains("kara", StringComparison.OrdinalIgnoreCase) ||
                                 offer.QuoteDescription.Contains("road", StringComparison.OrdinalIgnoreCase) => "nav-fedex-road",
                    "fedex" => "nav-fedex",
                    "ups" when offer.ServiceType.Contains("Saver", StringComparison.OrdinalIgnoreCase) ||
                               offer.CustomerName.Contains("Expedited", StringComparison.OrdinalIgnoreCase) => "nav-ups-saver",
                    "ups" => "nav-ups-express",
                    _ => $"nav-{offer.Carrier.ToLowerInvariant().Replace(" ", "-")}"
                };

                string serviceLabel = carrierSlug switch
                {
                    "nav-widect" => "Widect — Navlungo",
                    "nav-fedex-road" => "FedEx Kara Yolu — Navlungo",
                    "nav-fedex" => "FedEx Express — Navlungo",
                    "nav-ups-saver" => "UPS Expedited — Navlungo",
                    "nav-ups-express" => "UPS Express — Navlungo",
                    _ => $"{offer.Carrier} {offer.ServiceType} — Navlungo"
                };

                bool offerLive = navUsingLive && offer.Note.Contains("Canlı", StringComparison.OrdinalIgnoreCase);
                double offerBillable = offer.ChargeableWeightKg > 0 ? offer.ChargeableWeightKg : billable;

                var (navFee, navListFee, navLabel) = ResolveCarrierDdpProcessingFee(
                    "navlungo", offer.Carrier, offer.ServiceType,
                    navDdpFeeUsd: offer.DdpFeeUsd,
                    declaredTotalUsd: declaredTotalUsd,
                    generalDutyRatePercent: baseGenRate,
                    additionalDutyRatePercent: baseAddRate);

                var notes = new List<string>();
                if (offer.InsuranceFeeUsd > 0m) notes.Add($"Opsiyonel Sigorta: ${offer.InsuranceFeeUsd:0.00}");
                if (offer.PremiumTrackingFeeUsd > 0m) notes.Add($"Premium Takip: ${offer.PremiumTrackingFeeUsd:0.00}");
                if (offer.SignatureRequiredFeeUsd > 0m) notes.Add($"İmzalı Teslimat: ${offer.SignatureRequiredFeeUsd:0.00}");

                var navQuote = new UnifiedCarrierQuoteDto
                {
                    CarrierKey = "navlungo",
                    CarrierName = "Navlungo",
                    ServiceCode = carrierSlug,
                    ServiceType = serviceLabel,
                    SubCarrier = offer.Carrier,
                    EstimatedDays = string.IsNullOrWhiteSpace(offer.DeliveryEstimate) ? "2-5 İş Günü" : offer.DeliveryEstimate,
                    PriceUsd = priceUsd,
                    PriceTry = Math.Round(priceUsd * usdTry, 2, MidpointRounding.AwayFromZero),
                    IsLive = offerLive,
                    QuoteSourceBadge = offerLive ? "Canlı teklif" : "Tahmini tarife",
                    HasDetailedBreakdown = true,
                    BillableWeightKg = offerBillable,
                    BaseCargoPriceUsd = baseSystem,
                    FuelCostUsd = fuelCost,
                    FuelMultiplierPercent = fuelPct,
                    AdditionalFeeUsd = peakFee,
                    AdditionalFeeDescription = peakFee > 0m ? "Yoğun Sezon Ek Ücreti (Peak Season Surcharge)" : string.Empty,
                    PricingTemplate = offer.EarlyTrackingEnabled ? "Erken Takip No Aktif (Navlungo)" : "Navlungo Portal",
                    InsuranceNote = notes.Count > 0 ? string.Join(" · ", notes) : "Navlungo standart kapsam",
                    ReturnPolicyNote = offer.IsDdpRequired
                        ? "DDP/DDU Seçilebilir · ABD & AB gönderilerinde gümrük peşin ödenebilir"
                        : "DDU seçilirse alıcı vergisi/iade riski göndericiye yansır"
                };

                string navCustomsBadge = navUsingLive && offer.DdpFeeUsd > 0m
                    ? "Navlungo Canlı DDP API"
                    : (country == "US" ? "Navlungo DDP Hizmeti + ABD Tarife" : "Navlungo DDP Tarife");

                ApplyCustomsBreakdownToQuote(
                    navQuote, declaredTotalUsd, hsCode, baseGenRate, baseAddRate, baseAddHts,
                    navFee, navListFee, navLabel, navCustomsBadge, usdTry);
                quotes.Add(navQuote);
            }
        }

        quotes = quotes.OrderBy(q => q.PriceUsd).ToList();
        if (quotes.Count > 0)
        {
            quotes[0].IsLowestPrice = true;
            var bestLive = quotes.FirstOrDefault(q => q.IsLive) ?? quotes[0];
            bestLive.IsRecommended = true;
        }

        var carrierWarnings = new List<string>();
        if (arasResult.TokenExpired && !string.IsNullOrWhiteSpace(arasResult.StatusMessage))
            carrierWarnings.Add(arasResult.StatusMessage);
        if (!string.IsNullOrWhiteSpace(arasWarning))
            carrierWarnings.Add(arasWarning);
        if (!string.IsNullOrWhiteSpace(seWarning))
            carrierWarnings.Add(seWarning);
        if (!string.IsNullOrWhiteSpace(stmWarning))
            carrierWarnings.Add(stmWarning);
        if (!string.IsNullOrWhiteSpace(navWarning))
            carrierWarnings.Add(navWarning);

        return new CarrierQuotesResponseDto
        {
            CalculatedDesi = desi,
            BillableWeightKg = billable,
            LiveCount = quotes.Count(q => q.IsLive),
            EstimatedCount = quotes.Count(q => !q.IsLive),
            WarningMessage = carrierWarnings.Count > 0 ? string.Join(" | ", carrierWarnings) : null,
            Quotes = quotes
        };
    }

    private static readonly (string Code, string Category, string Description, string Keywords)[] CuratedHsCatalog =
    [
        ("3926400000", "3D Baskı & Figür", "Plastikten / PLA / Reçineden 3D Baskı Heykelcik, Biblolar ve Süs Eşyası", "3d print pla resin figure figurine statue decor miniature dragon"),
        ("3926909990", "3D Baskı & Aparat", "Plastikten Diğer Eşyalar (Stand, Tutucu, Organizer, Yedek Parça)", "plastic holder stand mount organizer clip bracket custom 3d"),
        ("9503007000", "Oyuncak & Hobi", "Plastik Oyuncaklar, Eklemli 3D Figürler (Articulated Fidget / Toy)", "toy fidget articulated flexi game puzzle"),
        ("9405210000", "Aydınlatma & Lamba", "LED Masa Lambası, Gece Lambası, Lithophane / 3D Baskı Aydınlatma", "lamp led light nightlight lithophane lampshade"),
        ("6912002510", "Seramik & Kupa", "Seramik / Porselen Kahve Kupası, Bardak ve Sofra Eşyası (Mug)", "mug cup ceramic coffee tea tableware"),
        ("4420190000", "Ahşap & Dekor", "Ahşap Dekoratif Süs Eşyası, Lazer Kesim Duvar Dekoru ve Heykelcik", "wood wooden laser cut sign wall art plaque"),
        ("7117199000", "Takı & Aksesuar", "Bijuteri, Kolye, Küpe, Bileklik ve Metal/Plastik Takılar", "jewelry necklace earring bracelet ring pendant charm"),
        ("7113110000", "Gümüş Takı", "925 Ayar Gümüş Takı ve Mücevherat (Kolye, Yüzük, Küpe)", "silver 925 sterling ring necklace jewelry"),
        ("6109100012", "Tekstil & Giyim", "Pamuklu Baskılı Tişört, Sweatshirt ve Örme Giyim Eşyası", "t-shirt shirt tee hoodie sweatshirt apparel cotton"),
        ("4202229000", "Çanta & Cüzdan", "Bez Çanta (Tote Bag), Deri/Tekstil Cüzdan ve Kılıf", "bag tote wallet pouch purse leather case"),
        ("4911910040", "Tablo & Poster", "Basılı Sanat Posteri, Kanvas Tablo, Fotoğraf ve Sticker", "poster print canvas art sticker decal paper"),
        ("8306290000", "Metal Dekor", "Adi Metalden Duvar Sanatı, Dekoratif Metal Tablo ve Heykelcik", "metal wall art iron steel decor sculpture"),
        ("3406000000", "Mum & Kokulu Ürün", "El Yapımı Soya Mumu, Dekoratif Kokulu Mum", "candle soy wax scented aroma"),
        ("6307909891", "Ev Tekstili", "Dekoratif Yastık Kılıfı, Makrome ve Dokuma Ev Tekstili", "pillow cushion macrame tapestry textile woven"),
        ("3924104000", "Mutfak & Sunum", "Plastik Mutfak Gereçleri, Kurabiye Kalıbı (Cookie Cutter)", "cookie cutter kitchen coaster tray")
    ];

    public IReadOnlyList<HsCodeSearchItemDto> SearchHsCodes(string? query, int limit = 25)
    {
        int take = Math.Clamp(limit, 1, 50);
        string q = (query ?? string.Empty).Trim();
        string digitsOnly = new string(q.Where(char.IsDigit).ToArray());
        string lower = q.ToLowerInvariant();

        var results = new List<HsCodeSearchItemDto>();

        foreach (var item in CuratedHsCatalog)
        {
            if (string.IsNullOrWhiteSpace(q) ||
                item.Code.Contains(digitsOnly, StringComparison.OrdinalIgnoreCase) && digitsOnly.Length > 0 ||
                item.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Keywords.Contains(lower, StringComparison.OrdinalIgnoreCase) ||
                lower.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(tok =>
                    tok.Length >= 2 && (
                        item.Description.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                        item.Keywords.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
                        item.Category.Contains(tok, StringComparison.OrdinalIgnoreCase))))
            {
                results.Add(new HsCodeSearchItemDto
                {
                    Code = item.Code,
                    FormattedCode = ShipEntegraHsCodeCatalog.Format(item.Code),
                    Category = item.Category,
                    Description = item.Description,
                    IsUsValidated = ShipEntegraHsCodeCatalog.IsUsCode(item.Code)
                });
            }
        }

        // Eğer kullanıcı rakam girdiyse gömülü 23.457 ABD HTS kataloğundan da eşleşmeleri ekle
        if (digitsOnly.Length >= 4 && results.Count < take)
        {
            string formattedPrefix = ShipEntegraHsCodeCatalog.Format(digitsOnly);
            try
            {
                var usMatches = ShipEntegraHsCodeCatalog.AllUsCodes
                    .Where(c => c.StartsWith(formattedPrefix, StringComparison.Ordinal))
                    .Take(take - results.Count);

                foreach (string formatted in usMatches)
                {
                    string rawDigits = new string(formatted.Where(char.IsDigit).ToArray());
                    if (results.Any(r => r.Code == rawDigits)) continue;

                    results.Add(new HsCodeSearchItemDto
                    {
                        Code = rawDigits,
                        FormattedCode = formatted,
                        Category = "ABD HTS Gümrük Kataloğu",
                        Description = $"ABD Gümrük Tarife Kodu ({formatted}) — Doğrulanmış HTS",
                        IsUsValidated = true
                    });
                }
            }
            catch { }
        }

        return results.Take(take).ToList();
    }

    private static string ResolveProviderName(string? carrierKey)
    {
        string k = (carrierKey ?? string.Empty).Trim().ToLowerInvariant();
        if (k.Contains("shipentegra")) return "ShipEntegra";
        if (k.Contains("aras")) return "Aras Global";
        if (k.Contains("shiptomore")) return "Shiptomore";
        if (k.Contains("navlungo")) return "Navlungo";
        return carrierKey ?? string.Empty;
    }

    private static string MapCarrierNameForEtsy(string carrierKey, string subCarrier)
    {
        string sub = (subCarrier ?? string.Empty).Trim().ToLowerInvariant();
        if (sub.Contains("fedex")) return "FedEx";
        if (sub.Contains("ups")) return "UPS";
        if (sub.Contains("dhl")) return "DHL";
        if (sub.Contains("usps")) return "USPS";
        if (sub.Contains("widect") || sub.Contains("aras")) return "Aras Cargo";
        if (carrierKey.Contains("shipentegra")) return "ShipEntegra";
        if (carrierKey.Contains("shiptomore")) return "Ship to More";
        return !string.IsNullOrWhiteSpace(subCarrier) ? subCarrier : "Other";
    }

    private static async Task<IReadOnlyList<ShiptomoreHsCode>> SafeSearchShiptomoreHsAsync(
        IShiptomoreOfficialApi api,
        string hsPrefix,
        CancellationToken ct)
    {
        try
        {
            return await api.SearchHsCodesAsync(hsPrefix, 10, ct);
        }
        catch
        {
            return Array.Empty<ShiptomoreHsCode>();
        }
    }

    private static async Task<(List<ShiptomoreQuoteOffer> Offers, string? Warning)> SafeFetchShiptomoreQuotesAsync(
        IShiptomoreOfficialApi api,
        ShiptomoreQuoteRequest request,
        CancellationToken ct)
    {
        if (!api.HasCredentials)
        {
            return (new List<ShiptomoreQuoteOffer>(), "Shiptomore API kimlik bilgileri tanımlı değil; canlı teklif alınamadı.");
        }

        try
        {
            var offers = await new ShiptomoreOfficialQuoteSource(api).GetQuotesAsync(request, ct).ConfigureAwait(false);
            if (offers.Count == 0)
            {
                return (offers, "Shiptomore canlı teklifi boş döndü (bu paket/ülke için canlı tarife dönmedi).");
            }

            return (offers, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (new List<ShiptomoreQuoteOffer>(), $"Shiptomore canlı teklifi alınamadı: {ex.Message}");
        }
    }

    private static async Task<(ShipEntegraPricingResult Result, string? Warning)> SafeFetchShipEntegraQuotesAsync(
        ShipEntegraPricingService service,
        ShipEntegraQuoteRequest request,
        CancellationToken ct)
    {
        try
        {
            var res = await service.GetQuotesAsync(request, ct).ConfigureAwait(false);
            return (res, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (new ShipEntegraPricingResult { Offers = new List<ShipEntegraQuoteOffer>() }, $"ShipEntegra canlı teklifi alınamadı: {ex.Message}");
        }
    }

    private static async Task<(ArasGlobalPricingResult Result, string? Warning)> SafeFetchArasQuotesAsync(
        ArasGlobalPricingService service,
        ArasGlobalQuoteRequest request,
        CancellationToken ct)
    {
        try
        {
            var res = await service.GetQuotesAsync(request, ct).ConfigureAwait(false);
            return (res, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (new ArasGlobalPricingResult { Offers = new List<ArasGlobalQuoteOffer>() }, $"Aras Global canlı teklifi alınamadı: {ex.Message}");
        }
    }

    private async Task<(List<NavlungoQuoteOffer> Offers, string? Warning)> FetchNavlungoQuotesUnifiedAsync(
        CarrierQuotesQuery query,
        NavlungoQuoteRequest navReq,
        string hsCode,
        int quantity,
        decimal unitDeclaredValueUsd,
        NavlungoSettings legacySettings,
        CancellationToken ct)
    {
        string? userId = _currentUserAccessor?.UserId;
        string? shippingApiWarning = null;

        // 0. Öncelik: Resmî Navlungo Shipping API v1 (client_credentials — Client ID + Client Secret + Gönderici Adresi)
        if (_navlungoShippingApiClient != null && _navlungoShippingCredentialRepository != null && !string.IsNullOrWhiteSpace(userId))
        {
            try
            {
                var creds = await _navlungoShippingCredentialRepository.GetByUserIdAsync(userId, ct).ConfigureAwait(false);
                if (creds != null && creds.HasCredentials && creds.HasCompleteSenderAddress && creds.SenderAddress != null)
                {
                    var (shippingOffers, errMsg) = await SafeFetchNavlungoShippingApiRatesAsync(
                        _navlungoShippingApiClient, creds, query, navReq, hsCode, quantity, unitDeclaredValueUsd, ct).ConfigureAwait(false);
                    if (shippingOffers.Count > 0)
                        return (shippingOffers, null);
                    if (!string.IsNullOrWhiteSpace(errMsg))
                        shippingApiWarning = $"Navlungo Shipping API: {errMsg}";
                }
            }
            catch (Exception ex)
            {
                shippingApiWarning = $"Navlungo Shipping API hatası: {ex.Message}";
            }
        }

        // 1. Öncelik: Kullanıcının Resmî Navlungo Store API (OAuth2 + StoreId) bağlantısı varsa canlı Store API tekliflerini çek.
        if (_navlungoStoreApiClient != null && _navlungoConnectionRepository != null && !string.IsNullOrWhiteSpace(userId))
        {
            try
            {
                var conn = await _navlungoConnectionRepository.GetByUserIdAsync(userId, ct).ConfigureAwait(false);
                if (conn != null && conn.IsUsable && !string.IsNullOrWhiteSpace(conn.StoreId))
                {
                    var storeOffers = await SafeFetchNavlungoStoreApiQuotesAsync(
                        _navlungoStoreApiClient, conn.UserId, conn.StoreId, query, navReq, hsCode, quantity, unitDeclaredValueUsd, ct).ConfigureAwait(false);
                    if (storeOffers.Count > 0)
                        return (storeOffers, shippingApiWarning);
                }
            }
            catch
            {
                // Store API geçici hata verirse legacy/tarifeye düş
            }
        }

        // 2. Yedek: Legacy portal istemcisi enjekte edildiyse çağır (oturumlu veya anonim/test senaryoları için).
        if (_navlungoApiClient != null)
        {
            var legacyOffers = await SafeFetchNavlungoQuotesAsync(_navlungoApiClient, navReq, legacySettings, ct).ConfigureAwait(false);
            return (legacyOffers, shippingApiWarning);
        }

        return (new List<NavlungoQuoteOffer>(), shippingApiWarning);
    }

    private static async Task<(List<NavlungoQuoteOffer> Offers, string? ErrorMessage)> SafeFetchNavlungoShippingApiRatesAsync(
        INavlungoShippingApiClient shippingApi,
        NavlungoShippingCredentialsState creds,
        CarrierQuotesQuery query,
        NavlungoQuoteRequest navReq,
        string hsCode,
        int quantity,
        decimal unitDeclaredValueUsd,
        CancellationToken ct)
    {
        try
        {
            string country = string.IsNullOrWhiteSpace(navReq.ToCountry) ? "US" : navReq.ToCountry.Trim().ToUpperInvariant();
            // Navlungo Shipping API v1: stateCode yalnızca US/CA gibi eyalet kullanan ülkelerde gönderilmeli
            // (AB illeri ör. IT "CT" gönderilirse destinationcountrystatecodeisnotvalid 400 hatası döner).
            string state = country is "US" or "CA"
                ? (!string.IsNullOrWhiteSpace(navReq.State)
                    ? navReq.State.Trim().ToUpperInvariant()
                    : (country == "US" ? "NY" : "ON"))
                : string.Empty;

            int qty = Math.Max(1, quantity);
            decimal unitPrice = unitDeclaredValueUsd > 0m ? Math.Round(unitDeclaredValueUsd, 2) : 10.00m;
            string formattedHs = NavlungoShippingHsResolver.Resolve(hsCode, country);
            string sku = query.ReceiptId.HasValue && query.ReceiptId.Value > 0 ? $"ETSY-{query.ReceiptId.Value}" : "ETSY-QUOTE-1";
            var (phoneCode, phoneNum) = NavlungoShippingFormatHelper.SplitPhone(null, country);

            string? validIoss = NavlungoEuPidCompliancePolicy.IsValidIossNumber(query.IossNumber)
                ? query.IossNumber!.Trim().ToUpperInvariant()
                : null;

            var req = new NavlungoShippingRatesRequest
            {
                ShipmentType = "sales",
                Currency = "USD",
                WeightUnit = "kg",
                DimensionUnit = "cm",
                IossNumber = validIoss,
                SenderShippingAddress = creds.SenderAddress!,
                SenderInvoiceAddress = creds.SenderAddress!,
                ReceiverAddress = new NavlungoShippingReceiverAddress
                {
                    ContactName = NavlungoShippingFormatHelper.NormalizeContactName(query.ReceiverName),
                    CountryCode = country,
                    StateCode = string.IsNullOrWhiteSpace(state) ? null : state,
                    City = NavlungoShippingFormatHelper.TruncateMax(navReq.City, 50, country == "US" ? "New York" : "London"),
                    PostalCode = NavlungoShippingFormatHelper.TruncateMax(navReq.PostalCode, 32, "10001"),
                    FirstLine = NavlungoShippingFormatHelper.NormalizeAddressLine(query.StreetAddress, 10, 30),
                    Email = "quote@etsy-buyer.com",
                    PhoneCode = phoneCode,
                    PhoneNumber = phoneNum
                },
                Products = new List<NavlungoShippingProductDto>
                {
                    new()
                    {
                        Description = "Handmade Decorative Gift Item",
                        HsCode = formattedHs,
                        Quantity = qty,
                        UnitPrice = unitPrice,
                        Currency = "USD",
                        OriginCountry = "TR",
                        MerchantProductIdentifier = NavlungoEuPidCompliancePolicy.SanitizeIdentifier(sku, 100),
                        NonStandardisedManufacturerProductIdentifier = NavlungoEuPidCompliancePolicy.SanitizeIdentifier($"MFR-{sku}", 100)
                    }
                },
                Packages = new List<NavlungoShippingPackageDto>
                {
                    new()
                    {
                        Type = "box",
                        Quantity = 1,
                        Weight = Math.Round((decimal)navReq.WeightKg, 2),
                        Length = Math.Round((decimal)navReq.LengthCm, 2),
                        Width = Math.Round((decimal)navReq.WidthCm, 2),
                        Height = Math.Round((decimal)navReq.HeightCm, 2)
                    }
                }
            };

            var res = await shippingApi.CreateRatesAsync(creds.UserId, req, ct).ConfigureAwait(false);
            if (!res.IsSuccess || res.Data == null || res.Data.Rates.Count == 0)
                return (new List<NavlungoQuoteOffer>(), res.IsSuccess ? null : res.ErrorMessage);

            var offers = new List<NavlungoQuoteOffer>();
            foreach (var r in res.Data.Rates)
            {
                decimal ddpFee = r.Services?
                    .Where(s =>
                    {
                        string code = (s.Code ?? string.Empty).Trim();
                        if (string.Equals(code, "premium-tracking", StringComparison.OrdinalIgnoreCase))
                            return false;
                        return s.IsRequired ||
                               string.Equals(code, "ddp", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(code, "customs-tax-duty", StringComparison.OrdinalIgnoreCase);
                    })
                    .Sum(s => s.Price) ?? 0m;
                bool ddpReq = r.Services?.Any(s =>
                    !string.Equals((s.Code ?? string.Empty).Trim(), "premium-tracking", StringComparison.OrdinalIgnoreCase) &&
                    s.IsRequired) == true;
                string days = r.MinTransitTime.HasValue && r.MaxTransitTime.HasValue
                    ? $"{r.MinTransitTime}-{r.MaxTransitTime} iş günü"
                    : "2-5 iş günü";

                string carrierRaw = r.Carrier ?? string.Empty;
                string serviceTypeRaw = r.ServiceType ?? string.Empty;
                string descRaw = r.Description ?? string.Empty;
                string carrierShort = carrierRaw.Contains("Federal", StringComparison.OrdinalIgnoreCase) ? "FedEx"
                    : carrierRaw.Contains("Parcel Service", StringComparison.OrdinalIgnoreCase) ? "UPS"
                    : (serviceTypeRaw.Contains("widect", StringComparison.OrdinalIgnoreCase) || descRaw.Contains("widect", StringComparison.OrdinalIgnoreCase)) ? "Widect"
                    : carrierRaw;

                offers.Add(new NavlungoQuoteOffer
                {
                    QuoteId = r.RateId.ToString(),
                    SearchId = res.Data.SearchId.ToString(),
                    SearchReference = res.Data.Reference.ToString(),
                    Carrier = string.IsNullOrWhiteSpace(carrierShort) ? "Navlungo" : carrierShort.Trim(),
                    CustomerName = r.Description ?? string.Empty,
                    ServiceName = !string.IsNullOrWhiteSpace(r.Description) ? r.Description.Trim() : r.ServiceType,
                    ServiceType = !string.IsNullOrWhiteSpace(r.ServiceType) ? r.ServiceType.Trim() : "Express",
                    DeliveryEstimate = days,
                    Price = r.Price,
                    Currency = string.IsNullOrWhiteSpace(r.Currency) ? "USD" : r.Currency.Trim(),
                    BaseSystemOfferUsd = r.Price,
                    ChargeableWeightKg = r.ChargeableWeight > 0 ? (double)r.ChargeableWeight : navReq.BillableWeightKg,
                    VolumetricWeightKg = navReq.VolumetricDesi,
                    DdpFeeUsd = ddpFee,
                    IsDdpRequired = ddpReq,
                    AvailableValueAddedServices = r.Services?.Select(s => s.Code).Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new List<string>(),
                    QuoteDescription = r.Description ?? string.Empty,
                    Note = "Resmî Navlungo Shipping API Canlı Teklif"
                });
            }

            return (offers, null);
        }
        catch (Exception ex)
        {
            return (new List<NavlungoQuoteOffer>(), ex.Message);
        }
    }

    private static async Task<List<NavlungoQuoteOffer>> SafeFetchNavlungoStoreApiQuotesAsync(
        INavlungoStoreApiClient storeApi,
        string userId,
        string storeId,
        CarrierQuotesQuery query,
        NavlungoQuoteRequest navReq,
        string hsCode,
        int quantity,
        decimal unitDeclaredValueUsd,
        CancellationToken ct)
    {
        try
        {
            string orderRef = query.ReceiptId.HasValue && query.ReceiptId.Value > 0
                ? $"ETSY-{query.ReceiptId.Value}"
                : $"QUOTE-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            string country = string.IsNullOrWhiteSpace(navReq.ToCountry) ? "US" : navReq.ToCountry.Trim().ToUpperInvariant();
            string state = country is "US" or "CA"
                ? (!string.IsNullOrWhiteSpace(navReq.State)
                    ? navReq.State.Trim().ToUpperInvariant()
                    : (country == "US" ? "NY" : "ON"))
                : string.Empty;

            int qty = Math.Max(1, quantity);
            decimal unitPrice = unitDeclaredValueUsd > 0m ? Math.Round(unitDeclaredValueUsd, 2) : 10.00m;
            decimal totalValue = unitPrice * qty;
            bool requiresEuPid = NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers(country, totalValue, "USD", "sales");

            var item = new NavlungoOrderItemDto
            {
                Quantity = qty,
                Price = unitPrice,
                Description = "Handmade Decorative Gift Item",
                Sku = $"ETSY-{orderRef}",
                HsCode = hsCode.Length > 10 ? hsCode[..10] : hsCode
            };
            NavlungoEuPidCompliancePolicy.ApplyItemCompliance(item, orderRef, 0, requiresEuPid);

            var req = new NavlungoCreateOrderQuoteRequest
            {
                ShipmentType = "sales",
                Order = new NavlungoOrderPayload
                {
                    OrderReference = orderRef,
                    CurrencyCode = "USD",
                    ReceiverEmail = "quote@etsy-buyer.com",
                    ReceiverPhoneNumber = country == "US" ? "+14805550199" : "+442079460199",
                    ReceiverAddress = new NavlungoOrderReceiverAddress
                    {
                        ContactName = string.IsNullOrWhiteSpace(query.ReceiverName) ? "Etsy Buyer" : query.ReceiverName.Trim(),
                        CountryCode = country,
                        State = string.IsNullOrWhiteSpace(state) ? null : state,
                        City = string.IsNullOrWhiteSpace(navReq.City) ? (country == "US" ? "New York" : "London") : navReq.City.Trim(),
                        PostalCode = string.IsNullOrWhiteSpace(navReq.PostalCode) ? "10001" : navReq.PostalCode.Trim(),
                        FirstLine = string.IsNullOrWhiteSpace(query.StreetAddress) ? "100 Main Street" : query.StreetAddress.Trim()
                    },
                    OrderItems = new List<NavlungoOrderItemDto> { item }
                },
                Packages = new List<NavlungoOrderPackageDto>
                {
                    new()
                    {
                        Quantity = 1,
                        Type = "box",
                        Weight = Math.Round((decimal)navReq.WeightKg, 2),
                        Width = Math.Round((decimal)navReq.WidthCm, 2),
                        Length = Math.Round((decimal)navReq.LengthCm, 2),
                        Height = Math.Round((decimal)navReq.HeightCm, 2)
                    }
                }
            };

            var res = await storeApi.CreateOrderQuoteAsync(userId, storeId, req, ct).ConfigureAwait(false);
            if (!res.IsSuccess || res.Data == null || res.Data.Quotes.Count == 0)
                return new List<NavlungoQuoteOffer>();

            var offers = new List<NavlungoQuoteOffer>();
            foreach (var q in res.Data.Quotes)
            {
                var ddpSvc = q.AdditionalServices?.FirstOrDefault(s =>
                    string.Equals(s.ServiceCode?.Trim(), "ddp", StringComparison.OrdinalIgnoreCase));
                string days = q.MinTransitTime.HasValue && q.MaxTransitTime.HasValue
                    ? $"{q.MinTransitTime}-{q.MaxTransitTime} iş günü"
                    : "2-5 iş günü";

                offers.Add(new NavlungoQuoteOffer
                {
                    QuoteId = q.QuoteReference.ToString(),
                    SearchId = res.Data.SearchId.ToString(),
                    Carrier = string.IsNullOrWhiteSpace(q.Carrier) ? "Navlungo" : q.Carrier.Trim(),
                    CustomerName = q.Description ?? string.Empty,
                    ServiceName = !string.IsNullOrWhiteSpace(q.ServiceType) ? q.ServiceType.Trim() : q.Carrier,
                    ServiceType = !string.IsNullOrWhiteSpace(q.ServiceType) ? q.ServiceType.Trim() : "Express",
                    DeliveryEstimate = days,
                    Price = q.Price,
                    Currency = string.IsNullOrWhiteSpace(q.Currency) ? "USD" : q.Currency.Trim(),
                    BaseSystemOfferUsd = q.Price,
                    ChargeableWeightKg = navReq.BillableWeightKg,
                    VolumetricWeightKg = navReq.VolumetricDesi,
                    DdpFeeUsd = ddpSvc?.PriceAmount ?? 0m,
                    IsDdpRequired = ddpSvc?.IsRequired ?? false,
                    AvailableValueAddedServices = q.AdditionalServices?.Select(s => s.ServiceCode).Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new List<string>(),
                    QuoteDescription = q.Description ?? string.Empty,
                    Note = "Resmî Navlungo Store API Canlı Teklif"
                });
            }

            return offers;
        }
        catch
        {
            return new List<NavlungoQuoteOffer>();
        }
    }

    private static async Task<List<NavlungoQuoteOffer>> SafeFetchNavlungoQuotesAsync(
        INavlungoApiClient api,
        NavlungoQuoteRequest request,
        NavlungoSettings settings,
        CancellationToken ct)
    {
        try
        {
            return await api.FetchLiveQuotesAsync(request, settings, ct);
        }
        catch
        {
            return new List<NavlungoQuoteOffer>();
        }
    }

    private static (decimal FeeUsd, decimal? ListFeeUsd, string Label) ResolveCarrierDdpProcessingFee(
        string carrierKey,
        string? subCarrier,
        string? serviceCode,
        ShiptomoreQuoteOffer? stmOffer = null,
        decimal navDdpFeeUsd = 0m,
        decimal declaredTotalUsd = 1m,
        decimal generalDutyRatePercent = 0m,
        decimal additionalDutyRatePercent = 0m)
    {
        if (carrierKey == "navlungo" && navDdpFeeUsd > 0m)
        {
            decimal expectedTax = Math.Round(declaredTotalUsd * (generalDutyRatePercent / 100m), 2, MidpointRounding.AwayFromZero)
                                + Math.Round(declaredTotalUsd * (additionalDutyRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
            decimal inferredProcessing = Math.Round(Math.Max(0m, navDdpFeeUsd - expectedTax), 2, MidpointRounding.AwayFromZero);
            string navLbl = (subCarrier ?? string.Empty).Contains("widect", StringComparison.OrdinalIgnoreCase)
                ? "Navlungo DDP Hizmeti (Widect)"
                : "Navlungo DDP Hizmeti (Express)";
            return (inferredProcessing, null, navLbl);
        }

        if (stmOffer != null && stmOffer.DdpFeeUsd > 0m)
        {
            decimal? listFee = stmOffer.DdpFeeUnDiscountedUsd.HasValue && stmOffer.DdpFeeUnDiscountedUsd.Value > stmOffer.DdpFeeUsd
                ? Math.Round(stmOffer.DdpFeeUnDiscountedUsd.Value, 2)
                : null;
            string label = !string.IsNullOrWhiteSpace(stmOffer.DdpFeeName)
                ? stmOffer.DdpFeeName!
                : "DDP Taşıyıcı İşlem Bedeli";
            return (Math.Round(stmOffer.DdpFeeUsd, 2), listFee, label);
        }

        string sub = $"{subCarrier} {serviceCode}".ToLowerInvariant();
        if (carrierKey == "aras")
        {
            // panel.arasglobalcargo.com Step 5 (Gönderici Öder / DDP) canlı kalibrasyonu:
            // Gümrük İşlem Bedeli ($1.50 Widect / $2.50 Express) + Yoğun Dönem Ücreti ($1.00) + Aras Global Hizmet Bedeli ($0.25)
            if (sub.Contains("widect") || sub.Contains("eco"))
                return (2.75m, null, "Aras DDP ($1.50) + Yoğun Dönem ($1.00) + Hizmet ($0.25)");
            return (3.75m, null, "Aras DDP ($2.50) + Yoğun Dönem ($1.00) + Hizmet ($0.25)");
        }

        if (carrierKey == "navlungo")
        {
            if (sub.Contains("widect") || sub.Contains("eco"))
                return (1.50m, null, "Navlungo DDP Hizmeti (Widect)");
            return (4.50m, null, "Navlungo DDP Hizmeti (Express)");
        }

        if (sub.Contains("fedex"))
        {
            decimal? fedexList = carrierKey == "shiptomore" ? 4.50m : null;
            return (2.50m, fedexList, "DDP Taşıyıcı İşlem Bedeli (FedEx)");
        }

        if (sub.Contains("widect") || sub.Contains("eco"))
            return (0.45m, null, "DDP Ücreti (Widect)");

        if (sub.Contains("ups") || sub.Contains("dhl") || sub.Contains("express"))
            return (1.45m, null, "DDP Taşıyıcı İşlem Bedeli (Express)");

        return (1.45m, null, "DDP Taşıyıcı İşlem Bedeli");
    }

    private static void ApplyCustomsBreakdownToQuote(
        UnifiedCarrierQuoteDto quote,
        decimal declaredTotalUsd,
        string hsCode,
        decimal generalRatePercent,
        decimal additionalRatePercent,
        string additionalHtsCode,
        decimal processingFeeUsd,
        decimal? processingFeeListUsd,
        string processingFeeLabel,
        string customsSourceBadge,
        decimal usdTry)
    {
        decimal generalDutyUsd = Math.Round(declaredTotalUsd * (generalRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
        decimal additionalDutyUsd = Math.Round(declaredTotalUsd * (additionalRatePercent / 100m), 2, MidpointRounding.AwayFromZero);
        decimal taxSubtotal = Math.Round(generalDutyUsd + additionalDutyUsd, 2);
        decimal fastCustomsUsd = Math.Round(taxSubtotal + processingFeeUsd, 2);
        decimal grandTotalUsd = Math.Round(quote.PriceUsd + fastCustomsUsd, 2);

        quote.HasCustomsBreakdown = true;
        quote.CustomsSourceBadge = customsSourceBadge;
        quote.DeclaredValueUsd = declaredTotalUsd;
        quote.HsCode = hsCode;
        quote.GeneralDutyRatePercent = Math.Round(generalRatePercent, 2);
        quote.GeneralDutyUsd = generalDutyUsd;
        quote.AdditionalDutyRatePercent = Math.Round(additionalRatePercent, 2);
        quote.AdditionalDutyUsd = additionalDutyUsd;
        quote.AdditionalDutyHtsCode = additionalHtsCode;
        quote.TaxAndDutySubtotalUsd = taxSubtotal;
        quote.CarrierProcessingFeeUsd = Math.Round(processingFeeUsd, 2);
        quote.CarrierProcessingFeeLabel = processingFeeLabel;
        quote.CarrierProcessingFeeListUsd = processingFeeListUsd;
        quote.FastCustomsPaymentUsd = fastCustomsUsd;
        quote.FastCustomsPaymentTry = Math.Round(fastCustomsUsd * usdTry, 2);
        quote.GrandTotalUsd = grandTotalUsd;
        quote.GrandTotalTry = Math.Round(grandTotalUsd * usdTry, 2);
    }
}
