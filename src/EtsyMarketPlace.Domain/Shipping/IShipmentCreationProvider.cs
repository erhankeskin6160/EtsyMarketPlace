namespace EtsyMarketPlace.Domain.Shipping;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Orders;

/// <summary>
/// Kargo oluşturma işlem bağlamı (Context).
/// </summary>
public sealed class ShipmentCreationContext
{
    public EtsyOrderFulfillmentItem Order { get; set; } = new();
    public double WeightKg { get; set; } = 0.4;
    public double WidthCm { get; set; } = 15.0;
    public double LengthCm { get; set; } = 20.0;
    public double HeightCm { get; set; } = 10.0;
    public string HsCode { get; set; } = string.Empty;
    public string SelectedSubCarrier { get; set; } = "widect"; // widect, ups, vb.
    /// <summary>Secilen teklifin servis kodu (or. shipentegra-amerika-eko-plus). Etiket adiminda kullanilir.</summary>
    public string SelectedServiceCode { get; set; } = string.Empty;
    public string ServiceType { get; set; } = "Eco Express";
    public decimal CargoPrice { get; set; } = 0m;
    /// <summary>Teklif adiminda kullanilan desi (hacimsel agirlik). Tek kaynak burasidir.</summary>
    public double Desi { get; set; } = 0;
    /// <summary>Kargo kalemi kategorisi (Aras sozlesmesindeki shipmentItems[].category).</summary>
    public string Category { get; set; } = "Home Decor";
    public ArasShipmentSenderAddress SenderAddress { get; set; } = new();
    public bool NotifyEtsy { get; set; } = true;
    /// <summary>DDP (Delivered Duty Paid) aktif ise gümrük alıcıya yansıtılmadan gönderici tarafından ödenir; false ise DAP.</summary>
    public bool IsDdp { get; set; } = true;
    /// <summary>Kullanıcının Sipariş Stüdyosunda seçtiği gümrük beyan birim değeri (USD). Null ise sipariş kalemi fiyatı kullanılır.</summary>
    public decimal? DeclaredValueUsd { get; set; }
    /// <summary>Kullanıcının Sipariş Stüdyosunda seçtiği gümrük beyan adedi. Null ise sipariş adedi kullanılır.</summary>
    public int? DeclaredQuantity { get; set; }
}

/// <summary>
/// Kargo oluşturma sonucu (Takip no, etiket URL, ücret dökümü vb.).
/// </summary>
public sealed class ShipmentCreationResult
{
    public bool IsSuccess { get; set; }
    public string ShipmentId { get; set; } = string.Empty;
    public string TrackingNumber { get; set; } = string.Empty;
    public string LabelUrl { get; set; } = string.Empty;
    public string? LabelBase64 { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public ArasShipmentPriceBreakdown? PriceBreakdown { get; set; }
}

/// <summary>
/// Çoklu kargo firmaları için modüler gönderi oluşturma arayüzü.
/// Şu an Aras Global tam aktiftir; ShipEntegra, Navlungo ve Shiptomore API'leri keşfedildikçe bu arayüz üzerinden bağlanacaktır.
/// </summary>
public interface IShipmentCreationProvider
{
    string ProviderName { get; }
    bool IsCreationSupported { get; }
    Task<ShipmentCreationResult> CreateShipmentAsync(ShipmentCreationContext context, CancellationToken cancellationToken = default);
}
