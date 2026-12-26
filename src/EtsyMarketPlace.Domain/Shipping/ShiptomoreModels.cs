namespace EtsyMarketPlace.Domain.Shipping;

using System.Text.Json.Serialization;

using System;
using System.Collections.Generic;

/// <summary>
/// Shiptomore fiyat hesaplama istek parametreleri.
/// </summary>
public sealed class ShiptomoreQuoteRequest
{
    public string FromCountry { get; set; } = "TR";
    public string ToCountry { get; set; } = "US";
    public double WeightKg { get; set; } = 0.4;
    public double LengthCm { get; set; } = 20;
    public double WidthCm { get; set; } = 15;
    public double HeightCm { get; set; } = 10;
    public int Quantity { get; set; } = 1;
    public string PackageType { get; set; } = "custom";
    /// <summary>Gümrük dahil (DDP) teklif hesaplamasının aktif olup olmadığı.</summary>
    public bool IsDdp { get; set; } = true;
    /// <summary>Toplam gümrük beyan değeri (USD).</summary>
    public decimal DeclaredValueUsd { get; set; }
    /// <summary>Gümrük tarife (HS/GTİP) kodu.</summary>
    public string? HsCode { get; set; }
    /// <summary>Ürün açıklaması (gümrük kalemi için).</summary>
    public string? ProductDescription { get; set; }
    /// <summary>Ürün adedi (gümrük kalemi adedi; paket adedi Quantity'den ayrıdır).</summary>
    public int ProductQuantity { get; set; } = 1;
    /// <summary>Birim gümrük beyan değeri (USD).</summary>
    public decimal UnitDeclaredValueUsd { get; set; }
    /// <summary>Satıcının IOSS numarası (AB gönderilerinde Widect vb. için).</summary>
    public string? IossNumber { get; set; }

    public double VolumetricDesi => (LengthCm * WidthCm * HeightCm) / 5000.0;
    public double BillableWeightKg => Math.Max(WeightKg, VolumetricDesi);
}

/// <summary>
/// Shiptomore canlı fiyat teklifi modeli (Widect, FedEx, UPS vb.).
/// </summary>
public sealed class ShiptomoreQuoteOffer
{
    public int ProviderId { get; set; }
    public string Carrier { get; set; } = string.Empty; // "Widect", "FedEx", "UPS"
    public string ServiceName { get; set; } = string.Empty; // "by THY", "Express - 3 Gün"
    public string ServiceDescription { get; set; } = string.Empty; // "4-9 İş Günü"
    public string DeliveryEstimate { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string Currency { get; set; } = "USD";
    public string CurrencySymbol { get; set; } = "$";
    public double BillableWeight { get; set; }
    public string? ProviderLogoUrl { get; set; }
    public bool IsMemberRate { get; set; }
    public string Note { get; set; } = string.Empty;
    /// <summary>Varsa DDP dahil toplam fiyat (USD).</summary>
    public decimal? TotalPrice { get; set; }
    /// <summary>DDP taşıyıcı işlem ücreti (USD).</summary>
    public decimal DdpFeeUsd { get; set; }
    /// <summary>İndirimsiz liste DDP taşıyıcı işlem ücreti (USD).</summary>
    public decimal? DdpFeeUnDiscountedUsd { get; set; }
    /// <summary>DDP işlem ücreti açıklaması (ör. "DDP Ücreti", "DDP Taşıyıcı İşlem Bedeli - FedEx").</summary>
    public string? DdpFeeName { get; set; }
    /// <summary>Varsa yoğun sezon ek ücreti (USD).</summary>
    public decimal PeakSeasonFeeUsd { get; set; }
    /// <summary>Yoğun sezon ek ücreti açıklaması.</summary>
    public string? PeakSeasonFeeName { get; set; }
    /// <summary>Resmî API'den freight_price + charges + total_price kırılımı döndü mü?</summary>
    public bool HasOfficialPricingBreakdown { get; set; }
    /// <summary>Resmî API indirim tutarı (0 veya negatif).</summary>
    public decimal ApiDiscountUsd { get; set; }
}

/// <summary>
/// Shiptomore oturum, kimlik bilgileri ve çerez yapılandırma modeli.
/// </summary>
public sealed class ShiptomoreSettings
{
    public string? SessionCookie { get; set; }
    public string? SavedEmail { get; set; }
    public string? EncryptedPassword { get; set; }
    public DateTime? TokenLastUpdatedUtc { get; set; }
    public bool AutoRefreshEnabled { get; set; } = true;

    /// <summary>Resmî API Client ID (HTTP Basic kullanıcı adı).</summary>
    public string? ClientId { get; set; }

    /// <summary>Resmî API Client Secret — DPAPI ile şifreli saklanır.</summary>
    public string? EncryptedClientSecret { get; set; }

    /// <summary>Bellekteki düz metin secret. Diske YAZILMAZ; kalıcı alan EncryptedClientSecret'tır.</summary>
    [JsonIgnore]
    public string? ClientSecret { get; set; }

    /// <summary>Diskteki secret şifreli mi? (yalnızca kalıcılık göstergesi)</summary>
    public bool ClientSecretProtected { get; set; }
}
