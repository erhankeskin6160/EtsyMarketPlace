namespace EtsyMarketPlace.Application.Orders;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Orders;

/// <summary>
/// Etsy canlı sipariş kuyruğu ve teslimat adresi servisi (Clean Architecture Application Katmanı).
/// </summary>
public sealed class EtsyOrderFulfillmentService : IEtsyOrderFulfillmentService
{
    private readonly IEtsyLogisticsApiClient _logisticsApiClient;
    private readonly IOrderAddressRepository? _addressRepository;
    private readonly IEtsyDataClient? _integrationDataClient;
    private readonly IEtsyIntegrationRepository? _integrationRepository;
    private readonly IEtsyListingApiClient? _listingApiClient;
    private readonly IListingThumbnailCacheRepository? _thumbnailCache;

    public EtsyOrderFulfillmentService(
        IEtsyLogisticsApiClient logisticsApiClient,
        IOrderAddressRepository? addressRepository = null,
        IEtsyDataClient? integrationDataClient = null,
        IEtsyIntegrationRepository? integrationRepository = null,
        IEtsyListingApiClient? listingApiClient = null,
        IListingThumbnailCacheRepository? thumbnailCache = null)
    {
        _logisticsApiClient = logisticsApiClient ?? throw new ArgumentNullException(nameof(logisticsApiClient));
        _addressRepository = addressRepository;
        _integrationDataClient = integrationDataClient;
        _integrationRepository = integrationRepository;
        _listingApiClient = listingApiClient;
        _thumbnailCache = thumbnailCache;
    }

    public async Task<IReadOnlyList<EtsyOrderFulfillmentItem>> GetFulfillmentQueueAsync(
        string shopId,
        int lookbackDays = 45,
        bool? wasShipped = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId))
        {
            return Array.Empty<EtsyOrderFulfillmentItem>();
        }

        var receipts = await _logisticsApiClient.GetFulfillmentReceiptsAsync(shopId, lookbackDays, wasShipped, cancellationToken);
        if (receipts == null || receipts.Count == 0)
        {
            return Array.Empty<EtsyOrderFulfillmentItem>();
        }

        // Kayıtlı yerel adresleri yükle
        IReadOnlyDictionary<long, OrderAddressRecord>? savedAddresses = null;
        if (_addressRepository != null)
        {
            try
            {
                savedAddresses = await _addressRepository.GetAllAsync(cancellationToken);
            }
            catch
            {
                // Yerel depo okunamasa dahi canlı API verisiyle devam et
            }
        }

        // Finansal raporlamada (order_costs) kayıtlı ürün/kargo/paketleme maliyetlerini yükle
        IReadOnlyDictionary<long, EtsyDashboardOrderCost>? savedOrderCosts = null;
        if (_integrationRepository != null)
        {
            try
            {
                savedOrderCosts = await _integrationRepository.GetOrderCostsAsync(shopId, cancellationToken);
            }
            catch
            {
                // Maliyet tablosu okunamasa dahi kuyruk devam eder
            }
        }

        // Canlı Etsy defter kayıtlarını (ledger-entries) çek; hata olursa formül fallback'i çalışır
        Dictionary<long, List<EtsyLedgerEntryDetail>>? ledgerByRef = null;
        if (_integrationDataClient != null)
        {
            try
            {
                var minCreated = receipts.Min(r => r.CreatedAt).AddDays(-1);
                var ledgerEntries = await _integrationDataClient.GetLedgerEntriesDetailedAsync(
                    shopId, minCreated, DateTimeOffset.UtcNow, cancellationToken);
                ledgerByRef = EtsyOrderFeeBreakdownPolicy.IndexLedgerByReference(ledgerEntries);
            }
            catch
            {
                // Defter alınamasa dahi sipariş kuyruğu receipt formülüyle devam eder
            }
        }

        var queue = new List<EtsyOrderFulfillmentItem>(receipts.Count);
        foreach (var receipt in receipts)
        {
            var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);
            EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, ledgerByRef);

            // Takip no ve gönderim durumu: "No tracking" takip kodu sayılamaz
            if (receipt.TrackingCodes != null && receipt.TrackingCodes.Count > 0)
            {
                var candidate = receipt.TrackingCodes[0]?.Trim();
                if (!string.IsNullOrWhiteSpace(candidate) && !candidate.Equals("No tracking", StringComparison.OrdinalIgnoreCase))
                {
                    item.TrackingCode = candidate;
                }
                else
                {
                    item.TrackingCode = string.Empty;
                }
            }

            bool hasValidTracking = !string.IsNullOrWhiteSpace(item.TrackingCode) &&
                                    !string.Equals(item.TrackingCode.Trim(), "No tracking", StringComparison.OrdinalIgnoreCase);

            item.Status = hasValidTracking ? "shipped" : "unfulfilled";

            // Yerel kayıtlı adres / maliyet / GTİP / takip no düzeltmesi varsa uygula
            if (savedAddresses != null && savedAddresses.TryGetValue(item.ReceiptId, out var savedRecord))
            {
                EtsyOrderService.ApplyRecord(item, savedRecord);
            }

            // Finansal raporlama (order_costs) maliyetlerini senkron uygula (tek gerçeklik kaynağı)
            if (savedOrderCosts != null && savedOrderCosts.TryGetValue(item.ReceiptId, out var finCost))
            {
                if (finCost.ProductCost > 0m) item.ProductCostUsd = Math.Round(finCost.ProductCost, 2);
                if (finCost.ShippingCost > 0m) item.ShippingCostUsd = Math.Round(finCost.ShippingCost, 2);
                if (finCost.PackagingCost > 0m) item.PackagingCostUsd = Math.Round(finCost.PackagingCost, 2);
            }

            // Kural: "New" siparişleri ve "Completed" olup takip kodu olmayan siparişler kesinlikle Bekleyen (unfulfilled) sekmesindedir.
            // Sadece ve sadece gerçek, geçerli bir kargo takip numarası olanlar Gönderildi (shipped) sekmesine geçer.
            bool finalHasValidTracking = !string.IsNullOrWhiteSpace(item.TrackingCode) &&
                                         !string.Equals(item.TrackingCode.Trim(), "No tracking", StringComparison.OrdinalIgnoreCase);

            item.Status = finalHasValidTracking ? "shipped" : "unfulfilled";

            // Eksik adres tespiti
            bool isMissing = string.IsNullOrWhiteSpace(item.StreetAddress) || string.IsNullOrWhiteSpace(item.City);
            item.IsAddressMissing = isMissing;
            item.AddressWarning = isMissing
                ? "Alıcı sokak veya şehir bilgisi eksik. Lütfen düzenleyin."
                : string.Empty;

            queue.Add(item);
        }

        await PopulateOrderItemImagesAsync(shopId, queue, cancellationToken);

        return queue;
    }

    public async Task<EtsyOrderFulfillmentItem?> GetReceiptDetailAsync(
        string shopId,
        long receiptId,
        CancellationToken cancellationToken = default)
    {
        if (receiptId <= 0 || string.IsNullOrWhiteSpace(shopId)) return null;

        var receipt = await _logisticsApiClient.GetFulfillmentReceiptByIdAsync(shopId, receiptId, cancellationToken);
        if (receipt == null) return null;

        var item = EtsyFulfillmentQueuePolicy.ToQueueItem(receipt);
        Dictionary<long, List<EtsyLedgerEntryDetail>>? ledgerByRef = null;
        if (_integrationDataClient != null)
        {
            try
            {
                var ledgerEntries = await _integrationDataClient.GetLedgerEntriesDetailedAsync(
                    shopId, receipt.CreatedAt.AddDays(-1), DateTimeOffset.UtcNow, cancellationToken);
                ledgerByRef = EtsyOrderFeeBreakdownPolicy.IndexLedgerByReference(ledgerEntries);
            }
            catch
            {
                // Defter alınamasa dahi receipt formülüyle devam eder
            }
        }
        EtsyOrderFeeBreakdownPolicy.ApplyFeeBreakdown(item, receipt, ledgerByRef);

        if (receipt.TrackingCodes != null && receipt.TrackingCodes.Count > 0)
        {
            var candidate = receipt.TrackingCodes[0]?.Trim();
            if (!string.IsNullOrWhiteSpace(candidate) && !candidate.Equals("No tracking", StringComparison.OrdinalIgnoreCase))
            {
                item.TrackingCode = candidate;
            }
        }

        bool hasValidTracking = !string.IsNullOrWhiteSpace(item.TrackingCode) &&
                                !string.Equals(item.TrackingCode.Trim(), "No tracking", StringComparison.OrdinalIgnoreCase);
        item.Status = hasValidTracking ? "shipped" : "unfulfilled";

        if (_addressRepository != null)
        {
            try
            {
                var existing = await _addressRepository.GetByReceiptIdAsync(receiptId, cancellationToken);
                if (existing != null)
                {
                    EtsyOrderService.ApplyRecord(item, existing);
                }
                else if (!string.IsNullOrWhiteSpace(item.BuyerName) &&
                         !item.BuyerName.StartsWith("Etsy Siparişi #", StringComparison.OrdinalIgnoreCase))
                {
                    await SaveOrderAddressAsync(receiptId, item, cancellationToken);
                }
            }
            catch
            {
                // Yerel depo hatası akışı bozmasın
            }
        }

        if (_integrationRepository != null)
        {
            try
            {
                var orderCosts = await _integrationRepository.GetOrderCostsAsync(shopId, cancellationToken);
                if (orderCosts.TryGetValue(receiptId, out var finCost))
                {
                    if (finCost.ProductCost > 0m) item.ProductCostUsd = Math.Round(finCost.ProductCost, 2);
                    if (finCost.ShippingCost > 0m) item.ShippingCostUsd = Math.Round(finCost.ShippingCost, 2);
                    if (finCost.PackagingCost > 0m) item.PackagingCostUsd = Math.Round(finCost.PackagingCost, 2);
                }
            }
            catch
            {
                // Maliyet tablosu okunamasa dahi detay devam eder
            }
        }

        bool isMissing = string.IsNullOrWhiteSpace(item.StreetAddress) || string.IsNullOrWhiteSpace(item.City);
        item.IsAddressMissing = isMissing;
        item.AddressWarning = isMissing
            ? "Alıcı sokak veya şehir bilgisi eksik. Lütfen düzenleyin."
            : string.Empty;

        await PopulateOrderItemImagesAsync(shopId, [item], cancellationToken);

        return item;
    }

    public async Task SaveOrderAddressAsync(
        long receiptId,
        EtsyOrderFulfillmentItem updatedAddress,
        CancellationToken cancellationToken = default)
    {
        if (receiptId <= 0 || updatedAddress == null || _addressRepository == null)
        {
            return;
        }

        string gtip = !string.IsNullOrWhiteSpace(updatedAddress.GtipCode)
            ? updatedAddress.GtipCode.Trim()
            : (updatedAddress.Items?.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.HsCode))?.HsCode ?? string.Empty);

        string buyerName = updatedAddress.BuyerName ?? string.Empty;
        if (buyerName.StartsWith("Etsy Siparişi #", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var existing = await _addressRepository.GetByReceiptIdAsync(receiptId, cancellationToken);
                if (existing != null && !string.IsNullOrWhiteSpace(existing.BuyerName) &&
                    !existing.BuyerName.StartsWith("Etsy Siparişi #", StringComparison.OrdinalIgnoreCase))
                {
                    buyerName = existing.BuyerName;
                }
            }
            catch
            {
                // sessiz devam
            }
        }

        string normalizedCountryCode = (updatedAddress.CountryCode ?? string.Empty).Trim().ToUpperInvariant();
        string normalizedCountryName = EtsyFulfillmentQueuePolicy.ResolveCountryName(normalizedCountryCode, updatedAddress.CountryName);

        var record = new OrderAddressRecord(
            receiptId,
            buyerName,
            updatedAddress.BuyerEmail ?? string.Empty,
            updatedAddress.Phone ?? string.Empty,
            updatedAddress.StreetAddress ?? string.Empty,
            updatedAddress.SecondAddress ?? string.Empty,
            updatedAddress.City ?? string.Empty,
            updatedAddress.State ?? string.Empty,
            updatedAddress.PostalCode ?? string.Empty,
            normalizedCountryCode,
            normalizedCountryName,
            "WebManual",
            DateTime.UtcNow)
        {
            IossNumber = updatedAddress.IossNumber ?? string.Empty,
            ProductCostUsd = updatedAddress.ProductCostUsd,
            ShippingCostUsd = updatedAddress.ShippingCostUsd,
            WeightKg = updatedAddress.WeightKg,
            WidthCm = updatedAddress.WidthCm,
            LengthCm = updatedAddress.LengthCm,
            HeightCm = updatedAddress.HeightCm,
            GtipCode = gtip,
            SelectedCarrier = updatedAddress.SelectedCarrier ?? string.Empty,
            CarrierServiceName = updatedAddress.CarrierServiceName ?? string.Empty,
            TrackingCode = updatedAddress.TrackingCode ?? string.Empty,
            LabelUrl = updatedAddress.LabelUrl ?? string.Empty
        };

        await _addressRepository.SaveAsync(record, cancellationToken);
    }

    private async Task PopulateOrderItemImagesAsync(
        string shopId,
        IReadOnlyList<EtsyOrderFulfillmentItem> orders,
        CancellationToken cancellationToken)
    {
        if (orders == null || orders.Count == 0) return;

        var neededListingIds = orders
            .Where(o => o.Items != null)
            .SelectMany(o => o.Items!)
            .Where(i => i.ListingId > 0 && string.IsNullOrWhiteSpace(i.ImageUrl))
            .Select(i => i.ListingId)
            .Distinct()
            .ToList();

        if (neededListingIds.Count == 0) return;

        var resolvedMap = new ConcurrentDictionary<long, string>();

        // 1. Önce DB önbelleğinden oku (hızlı, sıfır Etsy API çağrısı)
        if (_thumbnailCache != null)
        {
            try
            {
                var cached = await _thumbnailCache.GetByListingIdsAsync(neededListingIds, cancellationToken);
                foreach (var kv in cached)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                    {
                        resolvedMap[kv.Key] = kv.Value;
                    }
                }
            }
            catch
            {
                // Önbellek okuma hatası akışı kesmez
            }
        }

        // 2. DB'de olmayanları Etsy API'den çek (anti-ban: max 4 paralel, çağrı başı en fazla 15 yeni ilan)
        var missingIds = neededListingIds
            .Where(id => !resolvedMap.ContainsKey(id))
            .Take(15)
            .ToList();

        if (missingIds.Count > 0 && _listingApiClient != null)
        {
            var newlyFetched = new ConcurrentDictionary<long, string>();
            using var gate = new SemaphoreSlim(4, 4);

            var tasks = missingIds.Select(async lid =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    var rawJson = await _listingApiClient.GetListingImagesRawJsonAsync(lid, shopId, cancellationToken);
                    var thumbUrl = ExtractPrimaryThumbUrl(rawJson);
                    if (!string.IsNullOrWhiteSpace(thumbUrl))
                    {
                        resolvedMap[lid] = thumbUrl;
                        newlyFetched[lid] = thumbUrl;
                    }
                }
                catch
                {
                    // Tekil ilan görseli çekilemese dahi diğer siparişler devam eder
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks);

            if (newlyFetched.Count > 0 && _thumbnailCache != null)
            {
                try
                {
                    await _thumbnailCache.UpsertBatchAsync(newlyFetched, cancellationToken);
                }
                catch
                {
                    // DB kayıt hatası akışı kesmez
                }
            }
        }

        // 3. Sipariş kalemlerine görsel URL'lerini uygula
        if (resolvedMap.IsEmpty) return;

        foreach (var order in orders)
        {
            if (order.Items == null) continue;
            foreach (var item in order.Items)
            {
                if (item.ListingId > 0 &&
                    string.IsNullOrWhiteSpace(item.ImageUrl) &&
                    resolvedMap.TryGetValue(item.ListingId, out var imgUrl))
                {
                    item.ImageUrl = imgUrl;
                }
            }
        }
    }

    internal static string? ExtractPrimaryThumbUrl(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return null;

            string? bestUrl = null;
            int bestRank = int.MaxValue;

            foreach (var el in results.EnumerateArray())
            {
                int rank = el.TryGetProperty("rank", out var rProp) && rProp.TryGetInt32(out var rVal) ? rVal : int.MaxValue;
                string? candidate = null;
                if (el.TryGetProperty("url_170x135", out var p170) && p170.ValueKind == JsonValueKind.String) candidate = p170.GetString();
                if (string.IsNullOrWhiteSpace(candidate) && el.TryGetProperty("url_570xN", out var p570) && p570.ValueKind == JsonValueKind.String) candidate = p570.GetString();
                if (string.IsNullOrWhiteSpace(candidate) && el.TryGetProperty("url_75x75", out var p75) && p75.ValueKind == JsonValueKind.String) candidate = p75.GetString();
                if (string.IsNullOrWhiteSpace(candidate) && el.TryGetProperty("url_fullxfull", out var pFull) && pFull.ValueKind == JsonValueKind.String) candidate = pFull.GetString();

                if (!string.IsNullOrWhiteSpace(candidate) && rank < bestRank)
                {
                    bestRank = rank;
                    bestUrl = candidate;
                }
            }

            return bestUrl;
        }
        catch
        {
            return null;
        }
    }
}
