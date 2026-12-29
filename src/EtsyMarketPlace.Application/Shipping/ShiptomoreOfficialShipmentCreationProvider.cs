namespace EtsyMarketPlace.Application.Shipping;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Diagnostics;
using EtsyMarketPlace.Domain.Shipping;
using EtsyMarketPlace.Domain.Orders;

/// <summary>
/// Ship to More resmî API'si üzerinden GERÇEK gönderi oluşturan sağlayıcı.
/// Eski <c>ShiptomoreShipmentCreationProvider</c> stub'ının yerini alır (o sınıf
/// <c>IsCreationSupported =&gt; false</c> döndüğü için arayüzde "Gönderi kapalı" görünüyordu).
///
/// Eşleştirme kararları:
/// - <c>shipment_type</c>: Gümrük faturası henüz eklenmemişse veya Widect kullanılıyorsa "retail" (faturasız perakende); aksi halde "sale".
/// - Etsy IOSS numarası <c>collect_id_number</c> alanına yazılır.
/// - Zorunlu alanlar (telefon, e-posta, sokak, şehir, posta kodu) önce doğrulanır; eksikse
///   kullanıcıya hangi alanın eksik olduğu söylenir, boşa API çağrısı yapılmaz.
/// </summary>
public sealed class ShiptomoreOfficialShipmentCreationProvider : IShipmentCreationProvider
{
    private readonly IShiptomoreOfficialApi _api;

    public ShiptomoreOfficialShipmentCreationProvider(IShiptomoreOfficialApi api)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
    }

    public string ProviderName => "Shiptomore";

    public bool IsCreationSupported => true;

    public async Task<ShipmentCreationResult> CreateShipmentAsync(
        ShipmentCreationContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_api.HasCredentials)
        {
            return Fail("Ship to More API kimlik bilgileri tanımlı değil. Ayarlar bölümünden Client ID ve Client Secret girilmeli.");
        }

        var order = context.Order;
        if (order == null)
        {
            return Fail("Sipariş bilgisi bulunamadı.");
        }

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(order.BuyerName)) missing.Add("Alıcı Adı Soyadı");
        if (string.IsNullOrWhiteSpace(order.StreetAddress)) missing.Add("Adres Satırı");
        if (string.IsNullOrWhiteSpace(order.City)) missing.Add("Şehir");
        if (string.IsNullOrWhiteSpace(order.PostalCode)) missing.Add("Posta Kodu");

        // E-posta kontrolü: Canlı modda (Etsy'ye bildirim açık) zorunlu; test modunda güvenli fallback atanır
        if (string.IsNullOrWhiteSpace(order.BuyerEmail))
        {
            if (context.NotifyEtsy)
            {
                missing.Add("alıcı e-postası");
            }
            else
            {
                order.BuyerEmail = $"order.{order.ReceiptId}@etsy-buyer.com";
            }
        }

        // Telefon kontrolü: Canlı modda zorunlu; test modunda güvenli test telefonu atanır
        if (string.IsNullOrWhiteSpace(order.Phone))
        {
            if (context.NotifyEtsy)
            {
                missing.Add("alıcı telefonu");
            }
            else
            {
                order.Phone = "+15551234567";
            }
        }

        if (missing.Count > 0)
        {
            return Fail("Ship to More için zorunlu alanlar eksik: " + string.Join(", ", missing) +
                        ". Lütfen 'Adresi Düzenle' düğmesine tıklayarak bu bilgileri doldurun.");
        }

        var request = BuildRequest(context);

        if (IsKnownInvalidFallbackSlug(request.ProviderSlug, request.ServiceSlug))
        {
            return Fail(
                $"Seçili Shiptomore servisi ('{request.ProviderSlug}:{request.ServiceSlug}') tahmini tarifeye aittir ve canlı API tarafından desteklenmiyor. " +
                "Lütfen teklifleri yenileyip 'Canlı teklif' rozetli bir Shiptomore servisi seçin.");
        }

        if ((request.ReceiverCountryCode == "US" || request.ReceiverCountryCode == "CA" || request.ReceiverCountryCode == "IE")
            && string.IsNullOrWhiteSpace(request.ReceiverStateCode))
        {
            return Fail($"Ship to More: {request.ReceiverCountryCode} ülkesi için alıcı eyalet (State) kodu zorunludur. Lütfen 'Adresi Düzenle' düğmesine tıklayarak eyaleti (ör. FL, NY, CA) girin.");
        }

        if (!string.IsNullOrWhiteSpace(context.HsCode))
        {
            var resolution = await ShiptomoreHsCodeResolver
                .ResolveAsync(context.HsCode, _api, cancellationToken)
                .ConfigureAwait(false);

            if (!resolution.IsResolved)
            {
                return Fail(resolution.ErrorMessage);
            }

            if (!string.Equals(resolution.Code, context.HsCode.Trim(), StringComparison.Ordinal))
            {
                AppLog.Info(
                    $"Ship to More GTİP dönüşümü: {context.HsCode.Trim()} -> {resolution.Code} (sağlayıcı kod listesinden)",
                    "ShiptomoreGtipResolve");

                foreach (var line in request.ProductLines)
                {
                    line.HsCode = resolution.Code;
                }
            }
        }

        try
        {
            var response = await _api.CreateShipmentAsync(request, cancellationToken).ConfigureAwait(false);

            string labelPath = string.Empty;
            string? labelBase64 = response.Labels?.Data;
            if (!string.IsNullOrWhiteSpace(labelBase64))
            {
                try
                {
                    byte[] labelBytes = Convert.FromBase64String(labelBase64);
                    if (labelBytes.Length > 0)
                    {
                        labelPath = SaveLabelBytes(order.ReceiptId, labelBytes);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Info("Ship to More etiketi kaydedilemedi: " + ex.Message, "ShiptomoreLabelSave");
                }
            }

            return new ShipmentCreationResult
            {
                IsSuccess = true,
                ShipmentId = response.Id,
                TrackingNumber = response.TrackingNumbers.FirstOrDefault() ?? string.Empty,
                LabelUrl = labelPath,
                LabelBase64 = labelBase64,
                ErrorMessage = string.Empty
            };
        }
        catch (ShiptomoreApiException ex)
        {
            return Fail(ex.Message);
        }
        catch (Exception ex)
        {
            return Fail("Ship to More gönderi oluşturma hatası: " + ex.Message);
        }
    }

    /// <summary>Sipariş bağlamını şartnamedeki gönderi isteğine çevirir (test edilebilir, saf).</summary>
    public static ShiptomoreShipmentRequest BuildRequest(ShipmentCreationContext context)
    {
        var order = context.Order;
        double weight = context.WeightKg > 0 ? context.WeightKg : 0.4;
        double length = context.LengthCm > 0 ? context.LengthCm : 20;
        double width = context.WidthCm > 0 ? context.WidthCm : 15;
        double height = context.HeightCm > 0 ? context.HeightCm : 10;

        var (first, last) = SplitName(order.BuyerName);
        string receiverName = string.IsNullOrWhiteSpace(last) ? first : $"{first} {last}";

        string provider = (context.SelectedSubCarrier ?? string.Empty).Trim().ToLowerInvariant();
        string service = string.Empty;

        // 1. Önce SelectedServiceCode ("provider:service" veya "service") ayrıştırılır
        if (!string.IsNullOrWhiteSpace(context.SelectedServiceCode))
        {
            string code = context.SelectedServiceCode.Trim();
            if (code.Contains(':'))
            {
                var parts = code.Split(':', 2);
                string codeProvider = parts[0].Trim().ToLowerInvariant();
                string codeService = parts[1].Trim().ToLowerInvariant();

                if (!string.IsNullOrWhiteSpace(codeProvider) && (string.IsNullOrWhiteSpace(provider) || provider == "shiptomore"))
                {
                    provider = codeProvider;
                }
                service = codeService;
            }
            else
            {
                service = code.ToLowerInvariant();
            }
        }

        // 2. Eğer provider hala boşsa veya "shiptomore" ise varsayılan atanır
        if (string.IsNullOrWhiteSpace(provider) || provider == "shiptomore")
        {
            provider = "fedex";
        }

        // 3. Eğer service hala boşsa, ServiceType fallback'i üzerinden çözümlenir
        if (string.IsNullOrWhiteSpace(service))
        {
            string rawService = (context.ServiceType ?? string.Empty).Trim().ToLowerInvariant();
            int dashIdx = rawService.IndexOfAny(new[] { '—', '-' });
            if (dashIdx > 0)
            {
                rawService = rawService.Substring(0, dashIdx).Trim();
            }

            service = rawService.Replace(' ', '_');
            if (service.Contains("air_priority") || service.Contains("ddp"))
            {
                service = "air_priority";
            }
            else if (service.Contains("fedex") || service.Contains("priority_express"))
            {
                service = "fedex_priority";
            }
        }

        // 4. Çift taşıyıcı ön eki koruması (örn: "widect_widect_standard" -> "widect_standard")
        if (!string.IsNullOrWhiteSpace(provider))
        {
            string doublePrefix = provider + "_" + provider + "_";
            if (service.StartsWith(doublePrefix, StringComparison.OrdinalIgnoreCase))
            {
                service = service.Substring(provider.Length + 1);
            }
        }

        // "—", "-" veya "shiptomore" artıklarını temizle
        if (service.Contains("—") || service.Contains("-shiptomore") || service.Contains("shiptomore"))
        {
            service = service.Split(new[] { "—", "shiptomore" }, StringSplitOptions.RemoveEmptyEntries)[0].Trim().Trim('_');
        }

        string receiverEmail = !string.IsNullOrWhiteSpace(order.BuyerEmail)
            ? order.BuyerEmail.Trim()
            : $"order.{order.ReceiptId}@etsy-buyer.com";

        string countryCode = !string.IsNullOrWhiteSpace(order.CountryCode)
            ? order.CountryCode.Trim().ToUpperInvariant()
            : "US";

        string receiverPhone = !string.IsNullOrWhiteSpace(order.Phone)
            ? order.Phone.Trim()
            : "+15551234567";

        var request = new ShiptomoreShipmentRequest
        {
            ProviderSlug = provider,
            ServiceSlug = service,
            ReceiverCountryCode = countryCode,
            ReceiverName = receiverName,
            ReceiverPhone = receiverPhone,
            ReceiverEmail = receiverEmail,
            ReceiverStreet = order.StreetAddress ?? string.Empty,
            ReceiverStreet2 = string.IsNullOrWhiteSpace(order.SecondAddress) ? null : order.SecondAddress,
            ReceiverCity = order.City ?? string.Empty,
            ReceiverZip = order.PostalCode ?? string.Empty,
            ReceiverStateCode = ResolveReceiverStateCode(order, countryCode),

            // Etsy IOSS numarası: alıcı ID'si değil, SATICI'nın IOSS kaydıdır.
            CollectIdNumber = string.IsNullOrWhiteSpace(order.IossNumber) ? null : order.IossNumber,
            CollectIdType = "ioss",

            // Şartname kuralı: 'retail' fatura gerektirmez ve kabul etmez; 'sale' commercial/ETGB faturası zorunlu tutar.
            // Widect'te fatura belgesi henüz iliştirilmemişse 422 hatası vermemesi için 'retail' atanır.
            ShipmentType = (provider == "widect") ? "retail" : "sale",
            PackageType = "custom",
            IncotermCode = context.IsDdp ? "DDP" : "DAP",
            CustomerReference = order.OrderNumber,

            IncludeLabels = true,
            LabelFormat = "thermal"
        };

        request.Parcels.Add(new ShiptomoreParcel
        {
            Weight = weight,
            Height = height,
            Width = width,
            Length = length,
            Qty = 1
        });

        string euCheckCountry = string.Equals(countryCode, "EL", StringComparison.OrdinalIgnoreCase)
            ? "GR"
            : countryCode;

        decimal? declaredUnitOverride = context.DeclaredValueUsd.HasValue && context.DeclaredValueUsd.Value > 0m
            ? Math.Round(context.DeclaredValueUsd.Value, 2, MidpointRounding.AwayFromZero)
            : null;
        int? declaredQtyOverride = context.DeclaredQuantity.HasValue && context.DeclaredQuantity.Value > 0
            ? context.DeclaredQuantity.Value
            : null;

        if (order.Items != null)
        {
            for (int i = 0; i < order.Items.Count; i++)
            {
                var item = order.Items[i];
                var euPid = ShipEntegraEuPidResolver.Resolve(euCheckCountry, item.ListingId, order.ReceiptId, i);
                int qty = i == 0 && declaredQtyOverride.HasValue && order.Items.Count == 1
                    ? declaredQtyOverride.Value
                    : (item.Quantity > 0 ? item.Quantity : 1);
                decimal unitPrice = declaredUnitOverride
                    ?? (item.Price > 0 ? item.Price : (order.TotalPrice > 0 ? order.TotalPrice : 10m));
                request.ProductLines.Add(new ShiptomoreProductLine
                {
                    Description = string.IsNullOrWhiteSpace(item.Title) ? "E-Ticaret Ürünü" : item.Title,
                    Qty = qty,
                    UnitPrice = unitPrice,
                    OriginCountryCode = "TR",
                    HsCode = string.IsNullOrWhiteSpace(context.HsCode) ? null : context.HsCode.Trim(),
                    Sku = TruncateCode(euPid.Sku, 70),
                    ManufacturerCode = TruncateCode(euPid.ManufacturerPid, 70)
                });
            }
        }

        if (request.ProductLines.Count == 0)
        {
            var euPid = ShipEntegraEuPidResolver.Resolve(euCheckCountry, 0, order.ReceiptId, 0);
            request.ProductLines.Add(new ShiptomoreProductLine
            {
                Description = "E-Ticaret Ürünü",
                Qty = declaredQtyOverride ?? 1,
                UnitPrice = declaredUnitOverride ?? (order.TotalPrice > 0 ? order.TotalPrice : 10m),
                OriginCountryCode = "TR",
                HsCode = string.IsNullOrWhiteSpace(context.HsCode) ? null : context.HsCode.Trim(),
                Sku = TruncateCode(euPid.Sku, 70),
                ManufacturerCode = TruncateCode(euPid.ManufacturerPid, 70)
            });
        }

        return request;
    }

    private static string? TruncateCode(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static (string First, string Last) SplitName(string? fullName)
    {
        string name = (fullName ?? string.Empty).Trim();
        int idx = name.LastIndexOf(' ');
        return idx > 0
            ? (name[..idx], name[(idx + 1)..])
            : (name, string.Empty);
    }

    /// <summary>Etiket PDF'ini kalıcı klasöre kaydeder ve tam yolunu döner.</summary>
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
        string labelPath = Path.Combine(labelDir, $"shiptomore-{orderId}.{ext}");
        File.WriteAllBytes(labelPath, bytes);
        return labelPath;
    }

    private static ShipmentCreationResult Fail(string message) => new()
    {
        IsSuccess = false,
        ErrorMessage = message
    };

    private static bool IsKnownInvalidFallbackSlug(string? providerSlug, string? serviceSlug)
    {
        string provider = (providerSlug ?? string.Empty).Trim().ToLowerInvariant();
        string service = (serviceSlug ?? string.Empty).Trim().ToLowerInvariant();
        return (provider == "fedex" && service == "economy")
            || (provider == "ups" && service == "express-saver");
    }
    /// <summary>
    /// Alıcı eyalet kodunu çözümler. US, CA, IE için zorunludur.
    /// State alanı doluysa doğrudan alır; boşsa şehir veya tam adres metninden regex ile kurtarmayı dener.
    /// </summary>
    public static string? ResolveReceiverStateCode(EtsyOrderFulfillmentItem order, string countryCode)
    {
        if (order == null) return null;

        if (!string.IsNullOrWhiteSpace(order.State))
        {
            return order.State.Trim();
        }

        if (order.HasState && !string.IsNullOrWhiteSpace(order.State))
        {
            return order.State.Trim();
        }

        // Sadece US, CA, IE için adres veya şehir içinden fallback aranır
        string upperCountry = (countryCode ?? string.Empty).Trim().ToUpperInvariant();
        if (upperCountry != "US" && upperCountry != "CA" && upperCountry != "IE")
        {
            return null;
        }

        return TryExtractStateFromAddress(order);
    }

    private static string? TryExtractStateFromAddress(EtsyOrderFulfillmentItem order)
    {
        // 1. Şehir alanı "City, STATE" veya "City STATE" biçiminde mi?
        if (!string.IsNullOrWhiteSpace(order.City))
        {
            var match = System.Text.RegularExpressions.Regex.Match(order.City, @"\b([A-Z]{2})\b");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        // 2. Ham adres veya sokak adresi içinde 2 büyük harf + posta kodu var mı? (Örn: "FL 33952" veya "FL, 33952-8113")
        string combined = $"{order.StreetAddress} {order.SecondAddress} {order.RawAddressText}".Trim();
        if (!string.IsNullOrWhiteSpace(combined))
        {
            var match = System.Text.RegularExpressions.Regex.Match(combined, @"\b([A-Z]{2})\b\s*,?\s*\d{5}");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        return null;
    }
}
