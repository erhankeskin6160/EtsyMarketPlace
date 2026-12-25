namespace EtsyMarketPlace.Application.EtsyIntegration;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

public sealed record TransactionOrderReference(
    long ReceiptId,
    string BuyerName,
    DateTimeOffset CreatedAt,
    string Title,
    decimal? ProductCost = null,
    decimal? ShippingCost = null,
    decimal? PackagingCost = null);

/// <summary>
/// Etsy Open API v3 üzerinden çekilen işlem (transaction_id) ile sipariş (receipt_id)
/// arasındaki eşleştirmeyi hafızada ve diskte tutan eşzamanlı önbellek.
/// Defter iadelerindeki (REFUND_GROSS) 12-13 haneli transaction referanslarının
/// sipariş numarası ve müşteri adıyla birebir eşleştirilmesini ve tekilleştirilmesini sağlar.
/// </summary>
public static class EtsyTransactionOrderCache
{
    private static readonly ConcurrentDictionary<long, TransactionOrderReference> Cache = new();
    private static readonly ConcurrentDictionary<long, long> KnownAliases = new();
    private static readonly object FileLock = new();

    static EtsyTransactionOrderCache()
    {
        // Diskte kayıtlı geçmiş API eşleşmelerini yükle (sabit müşteri PII / sipariş ID'si gömülmez).
        LoadFromDisk();
    }

    public static void RegisterAlias(long transactionId, long receiptId)
    {
        if (transactionId > 0 && receiptId > 0)
        {
            KnownAliases[transactionId] = receiptId;
        }
    }

    public static long GetCanonicalReceiptId(long id)
    {
        if (id <= 0) return id;
        if (KnownAliases.TryGetValue(id, out var aliasedReceiptId) && aliasedReceiptId > 0)
        {
            return aliasedReceiptId;
        }
        if (Cache.TryGetValue(id, out var reference) && reference.ReceiptId > 0)
        {
            return reference.ReceiptId;
        }
        return id;
    }

    public static bool TryGetOrderReference(long transactionId, out TransactionOrderReference? reference)
    {
        if (Cache.TryGetValue(transactionId, out reference))
        {
            return true;
        }
        if (KnownAliases.TryGetValue(transactionId, out var canonicalReceiptId))
        {
            return TryGetOrderByReceiptId(canonicalReceiptId, out reference);
        }
        reference = null;
        return false;
    }

    public static bool TryGetOrderByReceiptId(long receiptId, out TransactionOrderReference? reference)
    {
        if (receiptId <= 0)
        {
            reference = null;
            return false;
        }

        foreach (var kvp in Cache)
        {
            if (kvp.Value.ReceiptId == receiptId)
            {
                reference = kvp.Value;
                return true;
            }
        }

        // Eğer receiptId kendisi bir alias anahtarıysa
        if (KnownAliases.TryGetValue(receiptId, out var targetReceiptId) && targetReceiptId != receiptId)
        {
            return TryGetOrderByReceiptId(targetReceiptId, out reference);
        }

        reference = null;
        return false;
    }

    public static void SeedKnownAlias(
        long transactionId,
        long receiptId,
        string buyerName,
        DateTimeOffset createdAt,
        string title,
        decimal? productCost = null,
        decimal? shippingCost = null,
        decimal? packagingCost = null)
    {
        RegisterAlias(transactionId, receiptId);
        Cache[transactionId] = new TransactionOrderReference(receiptId, buyerName, createdAt, title, productCost, shippingCost, packagingCost);
    }

    public static void Register(
        long transactionId,
        long receiptId,
        string buyerName,
        DateTimeOffset createdAt,
        string title,
        decimal? productCost = null,
        decimal? shippingCost = null,
        decimal? packagingCost = null)
    {
        if (transactionId > 0 && receiptId > 0)
        {
            RegisterInternal(transactionId, receiptId, buyerName, createdAt, title, productCost, shippingCost, packagingCost);
            SaveToDisk();
        }
    }

    private static void RegisterInternal(
        long transactionId,
        long receiptId,
        string buyerName,
        DateTimeOffset createdAt,
        string title,
        decimal? productCost = null,
        decimal? shippingCost = null,
        decimal? packagingCost = null)
    {
        Cache[transactionId] = new TransactionOrderReference(receiptId, buyerName, createdAt, title, productCost, shippingCost, packagingCost);
        RegisterAlias(transactionId, receiptId);
    }

    public static void Clear()
    {
        Cache.Clear();
        KnownAliases.Clear();
    }

    private static string GetCacheFilePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "EtsyMarketPlace");
        if (!Directory.Exists(dir))
        {
            try { Directory.CreateDirectory(dir); } catch { }
        }
        return Path.Combine(dir, "transaction_order_cache.json");
    }

    private static void LoadFromDisk()
    {
        try
        {
            var filePath = GetCacheFilePath();
            if (!File.Exists(filePath)) return;

            var json = File.ReadAllText(filePath);
            var dict = JsonSerializer.Deserialize<Dictionary<string, TransactionOrderReference>>(json);
            if (dict != null)
            {
                foreach (var (keyStr, val) in dict)
                {
                    if (long.TryParse(keyStr, out var txId) && val != null)
                    {
                        Cache[txId] = val;
                    }
                }
            }
        }
        catch { }
    }

    private static void SaveToDisk()
    {
        try
        {
            var filePath = GetCacheFilePath();
            lock (FileLock)
            {
                var dict = new Dictionary<string, TransactionOrderReference>();
                foreach (var kvp in Cache)
                {
                    dict[kvp.Key.ToString()] = kvp.Value;
                }
                var json = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(filePath, json);
            }
        }
        catch { }
    }
}
