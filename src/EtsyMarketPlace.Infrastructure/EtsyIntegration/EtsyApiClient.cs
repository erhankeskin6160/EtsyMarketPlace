using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EtsyMarketPlace.Application.EtsyIntegration;
using Microsoft.Extensions.Options;

namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

public sealed class EtsyApiClient(
    HttpClient httpClient,
    IOptions<EtsyApiOptions> options,
    IShopSettingsRepository settingsRepository,
    IEtsyRawDataCacheStore? rawCacheStore = null) : IEtsyDataClient
{
    public static bool TryGetOrderReferenceByTransaction(long transactionId, out TransactionOrderReference? reference)
    {
        return EtsyTransactionOrderCache.TryGetOrderReference(transactionId, out reference);
    }

    public static void RegisterTransactionOrder(long transactionId, long receiptId, string buyerName, DateTimeOffset createdAt, string title)
    {
        EtsyTransactionOrderCache.Register(transactionId, receiptId, buyerName, createdAt, title);
    }
    private readonly EtsyApiOptions _options = options.Value;

    public Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetPagedAsync("application/shops/{0}/payment-account/ledger-entries", shopId, startDate, endDate, ParsePayout, cancellationToken);

    public Task<IReadOnlyList<EtsyFinancialTransaction>> GetFinancialTransactionsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetPagedAsync("application/shops/{0}/transactions", shopId, startDate, endDate, ParseTransaction, cancellationToken);

    public async Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var startDay = new DateTimeOffset(now.UtcDateTime.Date.AddDays(-90), TimeSpan.Zero);
        var receipts = await GetPagedAsync("application/shops/{0}/receipts?includes=Transactions", shopId, startDay, now, ParseOrder, cancellationToken);
        return receipts;
    }

    /// <summary>Web kontrol paneli: verilen aralikta magaza fislerini (siparisleri) Etsy API'den canli ceker.</summary>
    public Task<IReadOnlyList<EtsyDashboardReceipt>> GetShopReceiptsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetPagedAsync("application/shops/{0}/receipts?includes=Transactions", shopId, startDate, endDate, ParseDashboardReceipt, cancellationToken);

    /// <summary>Verilen aralikta durumu/iadesi guncellenen (min_last_modified/max_last_modified) magaza fislerini ceker.</summary>
    public Task<IReadOnlyList<EtsyDashboardReceipt>> GetReceiptsModifiedBetweenAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetSingleRangePagedAsync("application/shops/{0}/receipts?includes=Transactions", shopId, startDate, endDate, ParseDashboardReceipt, cancellationToken, "min_last_modified", "max_last_modified");

    /// <summary>Web kontrol paneli: odeme hesabi defter kayitlari (dis reklam kesintilerinin siparis eslesmesi icin).</summary>
    public Task<IReadOnlyList<EtsyDashboardLedgerFee>> GetPaymentAccountLedgerEntriesAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetPagedAsync("application/shops/{0}/payment-account/ledger-entries", shopId, startDate, endDate, ParseDashboardLedgerFee, cancellationToken);

    /// <summary>
    /// Sunucu finans motoru: tam alanli odeme hesabi defter kayitlari. Tutarlar USD'ye cevrilir ve
    /// masaustu MapEntry kurallariyla siniflandirilir (parite: docs/finans-motoru-ve-parite.md).
    /// </summary>
    public Task<IReadOnlyList<EtsyLedgerEntryDetail>> GetLedgerEntriesDetailedAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        GetPagedAsync("application/shops/{0}/payment-account/ledger-entries", shopId, startDate, endDate, ParseLedgerEntryDetail, cancellationToken);

    /// <summary>
    /// Etsy'nin resmi payment-account/ledger-entries/payments ucundan defter kaydi -> receipt_id eslesmesini ceker.
    /// Etsy Payment yaniti ledger_entry_id alanini geri donmedigi icin her entryId ayri sorgulanir.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, long>> GetReceiptIdsByLedgerEntriesAsync(
        string shopId,
        IReadOnlyCollection<long> ledgerEntryIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<long, long>();
        if (ledgerEntryIds is null || ledgerEntryIds.Count == 0) return result;

        var ids = ledgerEntryIds.Where(id => id > 0).Distinct().Take(25).ToList();
        if (ids.Count == 0) return result;

        if (rawCacheStore is not null)
        {
            var cachedMappings = await rawCacheStore.GetLedgerReceiptMappingsAsync(shopId, ids, cancellationToken);
            foreach (var kv in cachedMappings)
            {
                if (kv.Key > 0 && kv.Value > 0)
                {
                    result[kv.Key] = kv.Value;
                }
            }
        }

        var missingIds = ids.Where(id => !result.ContainsKey(id)).ToList();
        if (missingIds.Count == 0) return result;

        var baseUrl = _options.ApiBaseUrl.TrimEnd('/');
        var apiKey = await ResolveApiKeyHeaderAsync(shopId, cancellationToken);

        using var throttle = new SemaphoreSlim(2, 2);
        var pairs = await Task.WhenAll(missingIds.Select(async entryId =>
        {
            await throttle.WaitAsync(cancellationToken);
            try
            {
                var uri = $"{baseUrl}/application/shops/{Uri.EscapeDataString(shopId)}/payment-account/ledger-entries/payments?ledger_entry_ids={entryId}";
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Headers.Add("X-Etsy-Shop-Id", shopId);
                    request.Headers.Add("x-api-key", apiKey);
                    using var response = await httpClient.SendAsync(request, cancellationToken);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0)
                    {
                        var delayMs = response.Headers.RetryAfter?.Delta is { TotalMilliseconds: > 0 } delta
                            ? Math.Clamp((int)delta.TotalMilliseconds, 300, 3000)
                            : 800;
                        await Task.Delay(delayMs, cancellationToken);
                        continue;
                    }
                    if (!response.IsSuccessStatusCode) return (entryId, 0L);

                    using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
                    if (doc is null || !doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                        return (entryId, 0L);

                    foreach (var entry in results.EnumerateArray())
                    {
                        var receiptId = LongValue(entry, "receipt_id");
                        if (receiptId <= 0 && entry.TryGetProperty("payments", out var payments) && payments.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var payment in payments.EnumerateArray())
                            {
                                receiptId = LongValue(payment, "receipt_id");
                                if (receiptId > 0) break;
                            }
                        }

                        if (receiptId > 0)
                        {
                            return (entryId, receiptId);
                        }
                    }

                    return (entryId, 0L);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Tekil kayit hatasi tum finansal paneli dusurmez
            }
            finally
            {
                throttle.Release();
            }

            return (entryId, 0L);
        }));

        var newlyResolved = new Dictionary<long, long>();
        foreach (var (entryId, receiptId) in pairs)
        {
            if (receiptId > 0)
            {
                result[entryId] = receiptId;
                newlyResolved[entryId] = receiptId;
            }
        }

        if (rawCacheStore is not null && newlyResolved.Count > 0)
        {
            await rawCacheStore.UpsertLedgerReceiptMappingsAsync(shopId, newlyResolved, cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Capraz donem iadeleri icin tekil siparis detayini Etsy receipts/{receipt_id} ucundan ceker.
    /// </summary>
    public async Task<EtsyDashboardReceipt?> GetReceiptByIdAsync(
        string shopId,
        long receiptId,
        CancellationToken cancellationToken = default)
    {
        if (receiptId <= 0) return null;

        if (rawCacheStore is not null)
        {
            var cachedJson = await rawCacheStore.GetRawReceiptJsonByIdAsync(shopId, receiptId, cancellationToken);
            if (!string.IsNullOrWhiteSpace(cachedJson))
            {
                using var cachedDoc = JsonDocument.Parse(cachedJson);
                var parsedCached = ParseDashboardReceipt(cachedDoc.RootElement, shopId);
                if (parsedCached is not null) return parsedCached;
            }
        }

        try
        {
            var baseUrl = _options.ApiBaseUrl.TrimEnd('/');
            var uri = $"{baseUrl}/application/shops/{Uri.EscapeDataString(shopId)}/receipts/{receiptId}?includes=Transactions";
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Etsy-Shop-Id", shopId);
            request.Headers.Add("x-api-key", await ResolveApiKeyHeaderAsync(shopId, cancellationToken));
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
            if (doc is null) return null;

            var root = doc.RootElement;
            JsonElement? receiptElement = null;
            if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in results.EnumerateArray())
                {
                    receiptElement = item;
                    break;
                }
            }
            else
            {
                receiptElement = root;
            }

            if (receiptElement is null) return null;

            if (rawCacheStore is not null)
            {
                var cachedItem = ToCachedReceiptItem(receiptElement.Value, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (cachedItem is not null)
                {
                    await rawCacheStore.UpsertRawReceiptsAsync(shopId, new[] { cachedItem }, cancellationToken);
                }
            }

            return ParseDashboardReceipt(receiptElement.Value, shopId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Etsy istekleri icin x-api-key degerini cozer: once sunucu yapilandirmasi (GitHub Secrets / appsettings.Production.json),
    /// yoksa magaza ayarlari (DPAPI sifreli kayit) kullanilir. Token uclariyla ayni kalip (EtsyOAuthService.ResolveCredentialsAsync).
    /// </summary>
    private async Task<string> ResolveApiKeyHeaderAsync(string shopId, CancellationToken cancellationToken)
    {
        var keystring = _options.ApiKey ?? string.Empty;
        var sharedSecret = _options.SharedSecret ?? string.Empty;

        if (string.IsNullOrWhiteSpace(keystring) || string.IsNullOrWhiteSpace(sharedSecret))
        {
            try
            {
                var raw = await settingsRepository.GetRawEtsyAppCredentialsAsync(shopId, cancellationToken);
                if (string.IsNullOrWhiteSpace(keystring)) keystring = raw.Keystring;
                if (string.IsNullOrWhiteSpace(sharedSecret)) sharedSecret = raw.SharedSecret;
            }
            catch
            {
                // Magaza ayarlari okunamazsa sunucu yapilandirmasi kullanilir.
            }
        }

        if (string.IsNullOrWhiteSpace(keystring))
            throw new InvalidOperationException("Etsy API keystring (Client ID) sunucuda yapilandirilmamis. Lutfen ETSY_API_KEY / Etsy:ApiKey gizli ayarini tanimlayin.");

        return !string.IsNullOrWhiteSpace(sharedSecret) ? $"{keystring.Trim()}:{sharedSecret.Trim()}" : keystring.Trim();
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset ExpiresAt, Task<IReadOnlyList<JsonElement>> Task)> _ledgerWindowCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTimeOffset ExpiresAt, Task<IReadOnlyList<JsonElement>> Task)> _singleRangeWindowCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _activeSyncLocks = new(StringComparer.OrdinalIgnoreCase);

    private async Task<IReadOnlyList<T>> GetPagedAsync<T>(string routeTemplate, string shopId, DateTimeOffset startDate, DateTimeOffset endDate, Func<JsonElement, string, T?> parser, CancellationToken cancellationToken)
        where T : class
    {
        if (routeTemplate.Contains("payment-account/ledger-entries", StringComparison.OrdinalIgnoreCase))
        {
            var rawItems = await GetRawLedgerItemsChunkedAsync(routeTemplate, shopId, startDate, endDate, cancellationToken);
            var parsedResults = new List<T>(rawItems.Count);
            foreach (var item in rawItems)
            {
                var parsed = parser(item, shopId);
                if (parsed is not null) parsedResults.Add(parsed);
            }
            return parsedResults;
        }

        return await GetSingleRangePagedAsync(routeTemplate, shopId, startDate, endDate, parser, cancellationToken);
    }

    private async Task<IReadOnlyList<JsonElement>> GetRawLedgerItemsChunkedAsync(
        string routeTemplate,
        string shopId,
        DateTimeOffset startDate,
        DateTimeOffset endDate,
        CancellationToken cancellationToken)
    {
        // Ana thread uzerinde tek bir kez API anahtarini coz (EF Core DbContext thread-safety korunur)
        var apiKeyHeader = await ResolveApiKeyHeaderAsync(shopId, cancellationToken);

        // Tarihsel kurlari parse oncesinde tek seferde hidrate et
        try
        {
            var minD = startDate.UtcDateTime.Date;
            var maxD = endDate.UtcDateTime.Date;
            var totalDays = Math.Clamp((maxD - minD).Days + 1, 1, 730);
            var allDates = Enumerable.Range(0, totalDays).Select(offset => minD.AddDays(offset));
            await HistoricalExchangeRateProvider.HydrateRatesForDatesAsync(allDates, cancellationToken);
        }
        catch
        {
            // Kur API'si ulasilamazsa varsayilan kurlarla devam edilir
        }

        var windows = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        var currentFrom = startDate;
        while (currentFrom < endDate)
        {
            var currentTo = currentFrom.AddDays(30);
            if (currentTo > endDate) currentTo = endDate;
            windows.Add((currentFrom, currentTo));
            currentFrom = currentTo.AddSeconds(1);
        }

        if (windows.Count == 0)
        {
            windows.Add((startDate, endDate));
        }

        if (windows.Count == 1)
        {
            var (wStart, wEnd) = windows[0];
            return await GetCachedLedgerWindowAsync(routeTemplate, shopId, apiKeyHeader, wStart, wEnd, cancellationToken);
        }

        var windowResults = new IReadOnlyList<JsonElement>[windows.Count];
        using var semaphore = new SemaphoreSlim(2, 2);
        var tasks = windows.Select(async (window, index) =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                windowResults[index] = await GetCachedLedgerWindowAsync(routeTemplate, shopId, apiKeyHeader, window.Start, window.End, cancellationToken);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);

        var combined = new List<JsonElement>();
        var seenEntryIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in windowResults)
        {
            if (batch is null) continue;
            foreach (var item in batch)
            {
                var entryId = StringValue(item, "entry_id", "ledger_entry_id", "id");
                if (!string.IsNullOrWhiteSpace(entryId))
                {
                    if (!seenEntryIds.Add(entryId)) continue;
                }
                combined.Add(item);
            }
        }

        return combined;
    }

    private async Task<IReadOnlyList<JsonElement>> GetCachedLedgerWindowAsync(
        string routeTemplate,
        string shopId,
        string apiKeyHeader,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var minUnix = windowStart.ToUnixTimeSeconds();
        var rawMaxUnix = windowEnd.ToUnixTimeSeconds();
        var maxUnix = windowEnd >= now.AddMinutes(-5) ? ((rawMaxUnix + 59) / 60) * 60 : rawMaxUnix;
        var isHistorical = windowEnd < now.AddDays(-2);
        var forceRefresh = EtsySyncContext.ForceDeltaRefresh;

        if (rawCacheStore is not null)
        {
            var datasetKey = isHistorical ? $"ledger_hist:{minUnix}:{maxUnix}" : $"ledger_active:{minUnix}";
            var cacheKey = $"{_options.ApiBaseUrl}:{shopId}:{minUnix}:{maxUnix}";
            if (!forceRefresh && _ledgerWindowCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > now && !cached.Task.IsFaulted && !cached.Task.IsCanceled)
            {
                return await cached.Task;
            }

            var ttl = isHistorical ? TimeSpan.FromMinutes(30) : TimeSpan.FromSeconds(60);
            var dbTask = ExecuteDbFirstSyncAsync(
                shopId,
                datasetKey,
                "ledger_active:latest",
                minUnix,
                maxUnix,
                isHistorical,
                async (fetchMin, fetchMax, _) =>
                {
                    var fetched = await FetchRawWindowElementsAsync(routeTemplate, shopId, apiKeyHeader, fetchMin, fetchMax, cancellationToken);
                    var rawItems = ToCachedLedgerItems(fetched, fetchMin);
                    await rawCacheStore.UpsertRawLedgerItemsAsync(shopId, rawItems, cancellationToken);
                },
                async (readMin, readMax) =>
                {
                    var jsons = await rawCacheStore.GetRawLedgerJsonByRangeAsync(shopId, readMin, readMax, cancellationToken);
                    return DeserializeJsonElements(jsons);
                },
                cancellationToken);

            _ledgerWindowCache[cacheKey] = (now.Add(ttl), dbTask);
            try
            {
                return await dbTask;
            }
            catch
            {
                _ledgerWindowCache.TryRemove(cacheKey, out _);
                throw;
            }
        }

        var memCacheKey = $"{_options.ApiBaseUrl}:{shopId}:{minUnix}:{maxUnix}";
        if (!forceRefresh && _ledgerWindowCache.TryGetValue(memCacheKey, out var memCached) && memCached.ExpiresAt > now && !memCached.Task.IsFaulted && !memCached.Task.IsCanceled)
        {
            return await memCached.Task;
        }

        var memTtl = isHistorical ? TimeSpan.FromMinutes(30) : TimeSpan.FromSeconds(60);
        var task = FetchRawWindowElementsAsync(routeTemplate, shopId, apiKeyHeader, minUnix, maxUnix, cancellationToken);
        _ledgerWindowCache[memCacheKey] = (now.Add(memTtl), task);

        try
        {
            return await task;
        }
        catch
        {
            _ledgerWindowCache.TryRemove(memCacheKey, out _);
            throw;
        }
    }

    private async Task<IReadOnlyList<JsonElement>> FetchRawWindowElementsAsync(
        string routeTemplate,
        string shopId,
        string apiKeyHeader,
        long minUnix,
        long maxUnix,
        CancellationToken cancellationToken)
    {
        var elements = new List<JsonElement>();
        const int limit = 100;
        var route = string.Format(CultureInfo.InvariantCulture, routeTemplate, Uri.EscapeDataString(shopId));

        for (var offset = 0; ; offset += limit)
        {
            var separator = route.Contains('?') ? "&" : "?";
            var uri = $"{_options.ApiBaseUrl.TrimEnd('/')}/{route}{separator}limit={limit}&offset={offset}&min_created={minUnix}&max_created={maxUnix}";
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Etsy-Shop-Id", shopId);
            request.Headers.Add("x-api-key", apiKeyHeader);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw await CreateApiExceptionAsync(response, cancellationToken);

            using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Etsy API boş yanıt döndürdü.");
            if (!document.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
                break;

            var count = 0;
            foreach (var item in items.EnumerateArray())
            {
                count++;
                elements.Add(item.Clone());
            }
            if (count < limit) break;
        }

        return elements;
    }

    private async Task<IReadOnlyList<T>> GetSingleRangePagedAsync<T>(string routeTemplate, string shopId, DateTimeOffset startDate, DateTimeOffset endDate, Func<JsonElement, string, T?> parser, CancellationToken cancellationToken, string minParamName = "min_created", string maxParamName = "max_created")
        where T : class
    {
        var rawItems = await GetCachedSingleRangeElementsAsync(routeTemplate, shopId, startDate, endDate, minParamName, maxParamName, cancellationToken);
        var results = new List<T>(rawItems.Count);
        foreach (var item in rawItems)
        {
            var parsed = parser(item, shopId);
            if (parsed is not null) results.Add(parsed);
        }
        return results;
    }

    private async Task<IReadOnlyList<JsonElement>> GetCachedSingleRangeElementsAsync(
        string routeTemplate,
        string shopId,
        DateTimeOffset startDate,
        DateTimeOffset endDate,
        string minParamName,
        string maxParamName,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var minUnix = startDate.ToUnixTimeSeconds();
        var rawMaxUnix = endDate.ToUnixTimeSeconds();
        var maxUnix = endDate >= now.AddMinutes(-5) ? ((rawMaxUnix + 59) / 60) * 60 : rawMaxUnix;
        var isHistorical = endDate < now.AddDays(-2);
        var forceRefresh = EtsySyncContext.ForceDeltaRefresh;
        var cacheKey = $"{_options.ApiBaseUrl}:{routeTemplate}:{shopId}:{minParamName}:{maxParamName}:{minUnix}:{maxUnix}";
        var isReceiptsWithTransactions =
            routeTemplate.Contains("receipts", StringComparison.OrdinalIgnoreCase) &&
            routeTemplate.Contains("includes=Transactions", StringComparison.OrdinalIgnoreCase);

        if (rawCacheStore is not null &&
            isReceiptsWithTransactions &&
            string.Equals(minParamName, "min_created", StringComparison.OrdinalIgnoreCase))
        {
            var datasetKey = isHistorical ? $"receipts_hist:{minUnix}:{maxUnix}" : $"receipts_active:{minUnix}";
            if (!forceRefresh && _singleRangeWindowCache.TryGetValue(cacheKey, out var cachedDb) && cachedDb.ExpiresAt > now && !cachedDb.Task.IsFaulted && !cachedDb.Task.IsCanceled)
            {
                return await cachedDb.Task;
            }

            var ttl = isHistorical ? TimeSpan.FromMinutes(30) : TimeSpan.FromSeconds(60);
            var dbTask = ExecuteDbFirstSyncAsync(
                shopId,
                datasetKey,
                "receipts_active:latest",
                minUnix,
                maxUnix,
                isHistorical,
                async (fetchMin, fetchMax, isDelta) =>
                {
                    var createdItems = await FetchSingleRangeElementsAsync(routeTemplate, shopId, fetchMin, fetchMax, "min_created", "max_created", cancellationToken);
                    var itemsToUpsert = ToCachedReceiptItems(createdItems, fetchMin).ToList();

                    if (isDelta)
                    {
                        try
                        {
                            var modifiedItems = await FetchSingleRangeElementsAsync(routeTemplate, shopId, fetchMin, fetchMax, "min_last_modified", "max_last_modified", cancellationToken);
                            itemsToUpsert.AddRange(ToCachedReceiptItems(modifiedItems, fetchMin));
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            // Ek min_last_modified sorgusu basarisiz olsa bile min_created sonuclari DB'ye yazilir.
                        }
                    }

                    await rawCacheStore.UpsertRawReceiptsAsync(shopId, itemsToUpsert, cancellationToken);
                },
                async (readMin, readMax) =>
                {
                    var jsons = await rawCacheStore.GetRawReceiptsJsonByRangeAsync(shopId, readMin, readMax, cancellationToken);
                    return DeserializeJsonElements(jsons);
                },
                cancellationToken);

            _singleRangeWindowCache[cacheKey] = (now.Add(ttl), dbTask);
            try
            {
                return await dbTask;
            }
            catch
            {
                _singleRangeWindowCache.TryRemove(cacheKey, out _);
                throw;
            }
        }

        if (!forceRefresh && _singleRangeWindowCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > now && !cached.Task.IsFaulted && !cached.Task.IsCanceled)
        {
            return await cached.Task;
        }

        var task = FetchAndCacheSingleRangeAsync(
            routeTemplate, shopId, minUnix, maxUnix, minParamName, maxParamName, isReceiptsWithTransactions, cancellationToken);
        _singleRangeWindowCache[cacheKey] = (now.AddSeconds(60), task);

        try
        {
            return await task;
        }
        catch
        {
            _singleRangeWindowCache.TryRemove(cacheKey, out _);
            throw;
        }
    }

    private async Task<IReadOnlyList<JsonElement>> FetchAndCacheSingleRangeAsync(
        string routeTemplate,
        string shopId,
        long minUnix,
        long maxUnix,
        string minParamName,
        string maxParamName,
        bool isReceiptsWithTransactions,
        CancellationToken cancellationToken)
    {
        var items = await FetchSingleRangeElementsAsync(routeTemplate, shopId, minUnix, maxUnix, minParamName, maxParamName, cancellationToken);
        if (rawCacheStore is not null &&
            isReceiptsWithTransactions &&
            string.Equals(minParamName, "min_last_modified", StringComparison.OrdinalIgnoreCase) &&
            items.Count > 0)
        {
            await rawCacheStore.UpsertRawReceiptsAsync(shopId, ToCachedReceiptItems(items, minUnix), cancellationToken);
        }

        return items;
    }

    private async Task<IReadOnlyList<JsonElement>> ExecuteDbFirstSyncAsync(
        string shopId,
        string datasetKey,
        string rollingKey,
        long minUnix,
        long maxUnix,
        bool isHistorical,
        Func<long, long, bool, Task> fetchAndUpsertAsync,
        Func<long, long, Task<IReadOnlyList<JsonElement>>> readFromDbAsync,
        CancellationToken cancellationToken)
    {
        var lockScope = isHistorical ? datasetKey : rollingKey;
        var lockKey = $"{_options.ApiBaseUrl}:{shopId}:{lockScope}";
        var syncLock = _activeSyncLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));

        await syncLock.WaitAsync(cancellationToken);
        try
        {
            var exactWatermark = await rawCacheStore!.GetWatermarkAsync(shopId, datasetKey, cancellationToken);
            var rollingWatermark = !isHistorical
                ? await rawCacheStore.GetWatermarkAsync(shopId, rollingKey, cancellationToken)
                : null;

            var baseline = ResolveEffectiveWatermark(exactWatermark, rollingWatermark, isHistorical, minUnix);
            if (baseline is null)
            {
                try
                {
                    await fetchAndUpsertAsync(minUnix, maxUnix, false);
                    var postSyncNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var syncedTo = Math.Max(minUnix, Math.Min(maxUnix, postSyncNow));
                    await PersistWatermarksAsync(shopId, datasetKey, rollingKey, isHistorical, minUnix, syncedTo, postSyncNow, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    var existing = await readFromDbAsync(minUnix, maxUnix);
                    if (existing.Count > 0)
                    {
                        return existing;
                    }
                    throw;
                }

                return await readFromDbAsync(minUnix, maxUnix);
            }

            if (isHistorical)
            {
                return await readFromDbAsync(minUnix, maxUnix);
            }

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var cooldownSeconds = EtsySyncContext.ForceDeltaRefresh
                ? Math.Max(0, _options.ForceRefreshCooldownSeconds)
                : Math.Max(60, _options.DeltaSyncIntervalMinutes * 60);

            var needsLeftFill = minUnix < baseline.MinSyncedUnix;
            var hasUnsyncedRightGap = maxUnix > baseline.MaxSyncedUnix + 300
                && baseline.MaxSyncedUnix < (baseline.LastDeltaSyncUnix - 300);
            var needsRightDelta = (nowUnix - baseline.LastDeltaSyncUnix) >= cooldownSeconds || hasUnsyncedRightGap;

            if (!needsLeftFill && !needsRightDelta)
            {
                return await readFromDbAsync(minUnix, maxUnix);
            }

            var currentMin = baseline.MinSyncedUnix;
            var currentMax = baseline.MaxSyncedUnix;
            var currentLastSync = baseline.LastDeltaSyncUnix;

            if (needsLeftFill)
            {
                var leftFillEnd = Math.Min(maxUnix, currentMin);
                if (minUnix < leftFillEnd)
                {
                    try
                    {
                        await fetchAndUpsertAsync(minUnix, leftFillEnd, false);
                        currentMin = Math.Min(currentMin, minUnix);
                        currentMax = Math.Max(currentMax, leftFillEnd);
                        await PersistWatermarksAsync(shopId, datasetKey, rollingKey, isHistorical, currentMin, currentMax, currentLastSync, cancellationToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // DB'de mevcut esitlenmis veri bulundugundan 429/ag hatalarinda mevcut veri kesintisiz donulur.
                        return await readFromDbAsync(minUnix, maxUnix);
                    }
                }
                else
                {
                    currentMin = Math.Min(currentMin, minUnix);
                }
            }

            if (needsRightDelta)
            {
                var rightStart = Math.Max(minUnix, Math.Min(maxUnix, currentMax - 300));
                try
                {
                    await fetchAndUpsertAsync(rightStart, maxUnix, !hasUnsyncedRightGap);
                    var postSyncNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var syncedTo = Math.Max(minUnix, Math.Min(maxUnix, postSyncNow));
                    currentMax = Math.Max(currentMax, syncedTo);
                    currentLastSync = postSyncNow;
                    await PersistWatermarksAsync(shopId, datasetKey, rollingKey, isHistorical, minUnix, currentMax, currentLastSync, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // DB'de mevcut esitlenmis veri bulundugundan 429/ag hatalarinda son tam veri kesintisiz donulur.
                }
            }

            return await readFromDbAsync(minUnix, maxUnix);
        }
        finally
        {
            syncLock.Release();
        }
    }

    private static EtsySyncWatermark? ResolveEffectiveWatermark(
        EtsySyncWatermark? exactWatermark,
        EtsySyncWatermark? rollingWatermark,
        bool isHistorical,
        long minUnix)
    {
        if (isHistorical)
        {
            return exactWatermark;
        }

        var usableRolling = rollingWatermark is not null && rollingWatermark.MaxSyncedUnix >= minUnix
            ? rollingWatermark
            : null;

        if (exactWatermark is null)
        {
            return usableRolling;
        }

        if (usableRolling is null)
        {
            return exactWatermark;
        }

        var overlapsOrAdjacent = usableRolling.MinSyncedUnix <= exactWatermark.MaxSyncedUnix + 300
            && usableRolling.MaxSyncedUnix >= exactWatermark.MinSyncedUnix;
        if (!overlapsOrAdjacent)
        {
            return usableRolling.LastDeltaSyncUnix >= exactWatermark.LastDeltaSyncUnix
                ? usableRolling
                : exactWatermark;
        }

        var mergedMin = Math.Min(exactWatermark.MinSyncedUnix, usableRolling.MinSyncedUnix);
        var mergedMax = Math.Max(exactWatermark.MaxSyncedUnix, usableRolling.MaxSyncedUnix);
        long mergedLastSync;
        if (usableRolling.MaxSyncedUnix > exactWatermark.MaxSyncedUnix)
        {
            mergedLastSync = usableRolling.LastDeltaSyncUnix;
        }
        else if (exactWatermark.MaxSyncedUnix > usableRolling.MaxSyncedUnix)
        {
            mergedLastSync = exactWatermark.LastDeltaSyncUnix;
        }
        else
        {
            mergedLastSync = Math.Max(exactWatermark.LastDeltaSyncUnix, usableRolling.LastDeltaSyncUnix);
        }

        return new EtsySyncWatermark(
            exactWatermark.ShopId,
            exactWatermark.DatasetKey,
            mergedMin,
            mergedMax,
            mergedLastSync);
    }

    private async Task PersistWatermarksAsync(
        string shopId,
        string datasetKey,
        string rollingKey,
        bool isHistorical,
        long exactMinUnix,
        long syncedToUnix,
        long lastDeltaSyncUnix,
        CancellationToken cancellationToken)
    {
        await rawCacheStore!.SaveWatermarkAsync(
            new EtsySyncWatermark(shopId, datasetKey, exactMinUnix, syncedToUnix, lastDeltaSyncUnix),
            cancellationToken);

        if (isHistorical)
        {
            return;
        }

        var currentRolling = await rawCacheStore.GetWatermarkAsync(shopId, rollingKey, cancellationToken);
        if (currentRolling is null)
        {
            await rawCacheStore.SaveWatermarkAsync(
                new EtsySyncWatermark(shopId, rollingKey, exactMinUnix, syncedToUnix, lastDeltaSyncUnix),
                cancellationToken);
            return;
        }

        if (exactMinUnix <= currentRolling.MaxSyncedUnix + 300 && syncedToUnix >= currentRolling.MinSyncedUnix)
        {
            var mergedMin = Math.Min(currentRolling.MinSyncedUnix, exactMinUnix);
            var mergedMax = Math.Max(currentRolling.MaxSyncedUnix, syncedToUnix);
            var mergedLastSync = Math.Max(currentRolling.LastDeltaSyncUnix, lastDeltaSyncUnix);
            await rawCacheStore.SaveWatermarkAsync(
                new EtsySyncWatermark(shopId, rollingKey, mergedMin, mergedMax, mergedLastSync),
                cancellationToken);
            return;
        }

        if (syncedToUnix > currentRolling.MaxSyncedUnix)
        {
            await rawCacheStore.SaveWatermarkAsync(
                new EtsySyncWatermark(shopId, rollingKey, exactMinUnix, syncedToUnix, lastDeltaSyncUnix),
                cancellationToken);
        }
    }

    private static IReadOnlyList<EtsyCachedRawItem> ToCachedLedgerItems(IReadOnlyList<JsonElement> elements, long fallbackUnix)
    {
        var items = new List<EtsyCachedRawItem>(elements.Count);
        foreach (var el in elements)
        {
            var rawJson = el.GetRawText();
            var itemId = StringValue(el, "entry_id", "ledger_entry_id", "id");
            if (string.IsNullOrWhiteSpace(itemId))
            {
                itemId = $"hash_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawJson)))[..16]}";
            }

            var createdUnix = ExtractUnixTimestamp(el, fallbackUnix, "create_date", "created_timestamp", "created", "date");
            items.Add(new EtsyCachedRawItem(itemId, createdUnix, createdUnix, rawJson));
        }
        return items;
    }

    private static IReadOnlyList<EtsyCachedRawItem> ToCachedReceiptItems(IReadOnlyList<JsonElement> elements, long fallbackUnix)
    {
        var items = new List<EtsyCachedRawItem>(elements.Count);
        foreach (var el in elements)
        {
            var item = ToCachedReceiptItem(el, fallbackUnix);
            if (item is not null)
            {
                items.Add(item);
            }
        }
        return items;
    }

    private static EtsyCachedRawItem? ToCachedReceiptItem(JsonElement el, long fallbackUnix)
    {
        var receiptId = LongValue(el, "receipt_id", "id");
        if (receiptId <= 0) return null;

        var createdUnix = ExtractUnixTimestamp(el, fallbackUnix, "created_timestamp", "create_timestamp", "created");
        var updatedUnix = ExtractUnixTimestamp(el, createdUnix, "updated_timestamp", "update_timestamp", "last_modified_timestamp");
        return new EtsyCachedRawItem(receiptId.ToString(CultureInfo.InvariantCulture), createdUnix, updatedUnix, el.GetRawText());
    }

    private static IReadOnlyList<JsonElement> DeserializeJsonElements(IReadOnlyList<string> rawJsonList)
    {
        var list = new List<JsonElement>(rawJsonList.Count);
        foreach (var json in rawJsonList)
        {
            if (string.IsNullOrWhiteSpace(json)) continue;
            using var doc = JsonDocument.Parse(json);
            list.Add(doc.RootElement.Clone());
        }
        return list;
    }

    private static long ExtractUnixTimestamp(JsonElement element, long fallbackUnix, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var unix)) return unix;
            if (value.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return parsed.ToUnixTimeSeconds();
            }
        }
        return fallbackUnix;
    }

    private async Task<IReadOnlyList<JsonElement>> FetchSingleRangeElementsAsync(
        string routeTemplate,
        string shopId,
        long minUnix,
        long maxUnix,
        string minParamName,
        string maxParamName,
        CancellationToken cancellationToken)
    {
        var elements = new List<JsonElement>();
        const int limit = 100;
        var route = string.Format(CultureInfo.InvariantCulture, routeTemplate, Uri.EscapeDataString(shopId));
        var apiKeyHeader = await ResolveApiKeyHeaderAsync(shopId, cancellationToken);

        for (var offset = 0; ; offset += limit)
        {
            var separator = route.Contains('?') ? "&" : "?";
            var uri = $"{_options.ApiBaseUrl.TrimEnd('/')}/{route}{separator}limit={limit}&offset={offset}&{minParamName}={minUnix}&{maxParamName}={maxUnix}";
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Etsy-Shop-Id", shopId);
            request.Headers.Add("x-api-key", apiKeyHeader);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw await CreateApiExceptionAsync(response, cancellationToken);

            using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Etsy API boş yanıt döndürdü.");
            if (!document.RootElement.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
                break;

            var count = 0;
            foreach (var item in items.EnumerateArray())
            {
                count++;
                elements.Add(item.Clone());
            }
            if (count < limit) break;
        }
        return elements;
    }

    private static EtsyBankPayout? ParsePayout(JsonElement item, string shopId)
    {
        var reference = StringValue(item, "entry_id", "ledger_entry_id", "id");
        if (string.IsNullOrWhiteSpace(reference)) return null;

        var rawType = (StringValue(item, "ledger_type", "type") ?? string.Empty).ToLowerInvariant();
        var rawRefType = (StringValue(item, "reference_type") ?? string.Empty).ToLowerInvariant();
        var desc = (StringValue(item, "description") ?? string.Empty).ToLowerInvariant();

        var isDeposit = (rawType.Contains("deposit") || rawRefType.Contains("deposit") || desc.Contains("deposit") || desc.Contains("payout") || desc.Contains("disburse"))
                        && !desc.Contains("fee") && !rawType.Contains("fee");

        if (!isDeposit) return null;

        return new EtsyBankPayout(
            shopId,
            reference,
            DateValue(item, "create_date", "created_timestamp", "created", "date"),
            Math.Abs(LedgerAmountToUsd(item)),
            StringValue(item, "currency", "currency_code") ?? "USD",
            DecimalNullable(item, "exchange_rate"),
            StringValue(item, "status") ?? "completed",
            StringValue(item, "description") ?? "Etsy payout");
    }

    private static EtsyFinancialTransaction? ParseTransaction(JsonElement item, string shopId)
    {
        var reference = StringValue(item, "transaction_id", "id");
        if (string.IsNullOrWhiteSpace(reference)) return null;
        return new EtsyFinancialTransaction(shopId, reference, DateValue(item, "created_timestamp", "created"), DecimalValue(item, "price", "amount"), DecimalValue(item, "fees", "fee"), 0, 0, 0, DecimalValue(item, "shipping_cost"), DecimalValue(item, "refunded"), StringValue(item, "currency_code", "currency") ?? "USD");
    }

    private static EtsyOrderCostAlert? ParseOrder(JsonElement item, string shopId)
    {
        var id = StringValue(item, "receipt_id", "receiptId", "id");
        if (string.IsNullOrWhiteSpace(id)) return null;
        var isOpen = !BoolValue(item, "is_shipped") && !BoolValue(item, "is_canceled");
        return isOpen ? new EtsyOrderCostAlert(shopId, id, DateValue(item, "created_timestamp", "created"), StringValue(item, "currency_code", "currency") ?? "USD", DecimalValue(item, "grandtotal", "total"), null, null, "Açık siparişin ürün/kargo maliyeti yerel kayıtlarda bulunamadı.") : null;
    }

    private static EtsyDashboardReceipt? ParseDashboardReceipt(JsonElement item, string shopId)
    {
        if (!item.TryGetProperty("receipt_id", out var idProperty) || !idProperty.TryGetInt64(out var receiptId) || receiptId <= 0)
            return null;

        var items = new List<EtsyDashboardReceiptItem>();
        if (item.TryGetProperty("transactions", out var transactions) && transactions.ValueKind == JsonValueKind.Array)
        {
            foreach (var transaction in transactions.EnumerateArray())
            {
                var txId = LongValue(transaction, "transaction_id"); if (txId <= 0) txId = LongValue(transaction, "id");
                var txTitle = StringValue(transaction, "title") ?? string.Empty;
                items.Add(new EtsyDashboardReceiptItem(
                    txTitle,
                    LongValue(transaction, "listing_id"),
                    (int)LongValue(transaction, "quantity"),
                    txId));
                if (txId > 0 && receiptId > 0)
                {
                    var txCreated = DateValue(item, "created_timestamp", "create_timestamp");
                    RegisterTransactionOrder(txId, receiptId, StringValue(item, "name", "buyer_name") ?? string.Empty, txCreated, txTitle);
                }
            }
        }

        var status = StringValue(item, "status") ?? string.Empty;
        var grandTotal = MoneyValue(item, "grandtotal");

        var refundedAmount = 0m;
        if (item.TryGetProperty("refunds", out var refunds) && refunds.ValueKind == JsonValueKind.Array)
        {
            foreach (var refund in refunds.EnumerateArray())
            {
                refundedAmount += MoneyValue(refund, "amount");
            }
        }
        else if (item.TryGetProperty("refund_amount", out _))
        {
            refundedAmount = MoneyValue(item, "refund_amount");
        }

        var isCanceled = status.Contains("cancel", StringComparison.OrdinalIgnoreCase)
            || status.Contains("refund", StringComparison.OrdinalIgnoreCase)
            || BoolValue(item, "is_canceled")
            || BoolValue(item, "was_canceled")
            || BoolValue(item, "is_refunded")
            || BoolValue(item, "was_refunded")
            || (grandTotal > 0 && refundedAmount >= grandTotal);

        var isShipped = BoolValue(item, "is_shipped")
            || status.Contains("complete", StringComparison.OrdinalIgnoreCase)
            || status.Contains("ship", StringComparison.OrdinalIgnoreCase);

        var buyerName = StringValue(item, "name", "buyer_name");
        if (string.IsNullOrWhiteSpace(buyerName))
        {
            string[] nestedNames = { "shipping_address", "destination_address", "buyer_address", "recipient" };
            foreach (var nestedProp in nestedNames)
            {
                if (item.TryGetProperty(nestedProp, out var sub) && sub.ValueKind == JsonValueKind.Object)
                {
                    buyerName = StringValue(sub, "name", "buyer_name", "recipient_name");
                    if (!string.IsNullOrWhiteSpace(buyerName)) break;
                }
            }
        }
        var buyerEmail = StringValue(item, "buyer_email");
        var uid = LongValue(item, "buyer_user_id");
        long? buyerUserId = uid > 0 ? uid : null;

        var countryCode = StringValue(item, "country_iso", "country_code");
        if (string.IsNullOrWhiteSpace(countryCode))
        {
            string[] nestedAddr = { "shipping_address", "destination_address", "buyer_address", "recipient" };
            foreach (var nestedProp in nestedAddr)
            {
                if (item.TryGetProperty(nestedProp, out var sub) && sub.ValueKind == JsonValueKind.Object)
                {
                    countryCode = StringValue(sub, "country_iso", "country_code");
                    if (!string.IsNullOrWhiteSpace(countryCode)) break;
                }
            }
        }
        countryCode = string.IsNullOrWhiteSpace(countryCode) ? null : countryCode.Trim().ToUpperInvariant();

        return new EtsyDashboardReceipt(
            receiptId,
            DateValue(item, "created_timestamp", "create_timestamp"),
            BoolValue(item, "is_paid"),
            isCanceled,
            BoolValue(item, "is_from_offsite_ads"),
            StringValue(item, "currency_code", "currency") ?? "USD",
            grandTotal,
            MoneyValue(item, "subtotal"),
            MoneyValue(item, "total_shipping_cost"),
            MoneyValue(item, "discount_amt"),
            MoneyValue(item, "total_tax_cost", "total_vat_cost"),
            refundedAmount,
            items,
            buyerName,
            buyerUserId,
            buyerEmail,
            status,
            isShipped,
            countryCode);
    }

    private static EtsyDashboardLedgerFee? ParseDashboardLedgerFee(JsonElement item, string shopId)
    {
        var rawType = (StringValue(item, "ledger_type", "type") ?? string.Empty).ToLowerInvariant();
        var rawReferenceType = (StringValue(item, "reference_type") ?? string.Empty).ToLowerInvariant();
        var description = StringValue(item, "description") ?? string.Empty;
        var lowerDescription = description.ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(rawType) && string.IsNullOrWhiteSpace(description)) return null;

        var referenceId = 0L;
        if (item.TryGetProperty("reference_id", out var referenceProperty))
        {
            if (referenceProperty.ValueKind == JsonValueKind.Number)
                referenceProperty.TryGetInt64(out referenceId);
            else if (referenceProperty.ValueKind == JsonValueKind.String)
                long.TryParse(referenceProperty.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out referenceId);
        }

        // Masaustu MapEntry ile ayni siniflandirma: tur alanlarindan veya aciklamadan "offsite" gecen kayitlar dis reklam kesintisidir.
        var kind = EtsyLedgerFinancialEngine.ClassifyEntry(rawType, rawReferenceType, lowerDescription);
        var createdAt = DateValue(item, "create_date", "created_timestamp", "created");
        var _unusedLegacyKind = (rawType.Contains("offsite") || rawReferenceType.Contains("offsite") || lowerDescription.Contains("offsite"))
            ? "offsite_ads"
            : rawType;

        var entryId = LongValue(item, "entry_id", "ledger_entry_id", "id");

        return new EtsyDashboardLedgerFee(
            kind,
            referenceId,
            description,
            LedgerAmountToUsd(item),
            createdAt,
            entryId);
    }

    private static EtsyLedgerEntryDetail? ParseLedgerEntryDetail(JsonElement item, string shopId)
    {
        // Masaustu FinancialReportService.MapEntry birebir portu (parite: docs/finans-motoru-ve-parite.md)
        long entryId = item.TryGetProperty("entry_id", out var propEntryId) && propEntryId.ValueKind == JsonValueKind.Number ? propEntryId.GetInt64() : 0;
        var rawType = (StringValue(item, "ledger_type", "type") ?? string.Empty).ToLowerInvariant();
        var rawRefType = (StringValue(item, "reference_type") ?? string.Empty).ToLowerInvariant();
        var desc = (StringValue(item, "description") ?? string.Empty).ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(rawType) && string.IsNullOrWhiteSpace(desc)) return null;

        var createdAt = DateValue(item, "create_date", "created_timestamp", "created");

        long refId = 0;
        if (item.TryGetProperty("reference_id", out var propRefId))
        {
            if (propRefId.ValueKind == JsonValueKind.Number)
            {
                refId = propRefId.GetInt64();
            }
            else if (propRefId.ValueKind == JsonValueKind.String && long.TryParse(propRefId.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRef))
            {
                refId = parsedRef;
            }
        }

        if (refId == 0 && !string.IsNullOrWhiteSpace(desc))
        {
            var match = System.Text.RegularExpressions.Regex.Match(desc, @"#?(\d{9,11})");
            if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedFromDesc))
            {
                refId = parsedFromDesc;
            }
        }

        decimal amount = 0m;
        decimal netAmount = 0m;
        if (item.TryGetProperty("amount", out var amt) && amt.ValueKind == JsonValueKind.Number && amt.TryGetDecimal(out var rawCents))
        {
            amount = rawCents / 100m;
            netAmount = amount;
        }

        if ((item.TryGetProperty("net", out var netProp) || item.TryGetProperty("net_amount", out netProp)) && netProp.ValueKind == JsonValueKind.Number)
        {
            netAmount = netProp.GetDecimal() / 100m;
        }

        var currency = StringValue(item, "currency_code", "currency");
        if (string.IsNullOrWhiteSpace(currency) && item.TryGetProperty("money", out var moneyEl))
        {
            currency = StringValue(moneyEl, "currency_code");
        }
        currency ??= "USD";

        var rate = HistoricalExchangeRateProvider.GetRateForDate(createdAt.UtcDateTime, 48.25m);

        if (currency.Equals("TRY", StringComparison.OrdinalIgnoreCase) || currency.Equals("TL", StringComparison.OrdinalIgnoreCase))
        {
            if (rate > 0) { amount /= rate; netAmount /= rate; }
            currency = "USD";
        }
        else if (currency.Equals("EUR", StringComparison.OrdinalIgnoreCase))
        {
            amount *= 1.1m;
            netAmount *= 1.1m;
            currency = "USD";
        }
        else if (currency.Equals("GBP", StringComparison.OrdinalIgnoreCase))
        {
            amount *= 1.3m;
            netAmount *= 1.3m;
            currency = "USD";
        }

        var type = EtsyLedgerFinancialEngine.ClassifyEntry(rawType, rawRefType, desc);
        var amountTry = Math.Round(amount * rate, 2);

        return new EtsyLedgerEntryDetail(type, rawType, rawRefType, desc, amount, netAmount, amountTry, currency, createdAt, rate, refId, entryId);
    }

    /// <summary>
    /// Etsy odeme hesabi defter tutarlarini USD'ye cevirir: tutarlar cent cinsinden tam sayidir (or. -547 => -5.47);
    /// TRY tutarlar masaustu gibi gunun tarihsel kuru ile bolunur, EUR x1.1 ve GBP x1.3 ile yaklasiklanir.
    /// </summary>
    private static decimal LedgerAmountToUsd(JsonElement item)
    {
        if (!item.TryGetProperty("amount", out var amount) || amount.ValueKind != JsonValueKind.Number || !amount.TryGetDecimal(out var raw))
            return 0m;

        var value = raw / 100m;
        var currency = (StringValue(item, "currency", "currency_code") ?? "USD").ToUpperInvariant();

        if (currency is "TRY" or "TL")
        {
            var entryDate = DateValue(item, "create_date", "created_timestamp");
            var rate = HistoricalExchangeRateProvider.GetRateForDate(entryDate.UtcDateTime, 48.25m);
            if (rate > 0) value /= rate;
        }
        else if (currency == "EUR")
        {
            value *= 1.1m;
        }
        else if (currency == "GBP")
        {
            value *= 1.3m;
        }

        return value;
    }

    private static string? StringValue(JsonElement element, params string[] names)
    {
        foreach (var name in names)
            if (element.TryGetProperty(name, out var value))
                return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
        return null;
    }

    private static decimal DecimalValue(JsonElement element, params string[] names) => DecimalNullable(element, names) ?? 0;

    private static decimal? DecimalNullable(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("amount", out var amount) && amount.TryGetDecimal(out number)) return number / 100m;
            if (decimal.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out number)) return number;
        }
        return null;
    }

    private static DateTimeOffset DateValue(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var unix)) return DateTimeOffset.FromUnixTimeSeconds(unix);
            if (DateTimeOffset.TryParse(value.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)) return date;
        }
        return DateTimeOffset.UtcNow;
    }

    private static bool BoolValue(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static long LongValue(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
            if (long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        return 0;
    }

    private static decimal MoneyValue(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value)) continue;

            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("amount", out var amountElement) && amountElement.ValueKind == JsonValueKind.Number && amountElement.TryGetDecimal(out var rawAmount))
            {
                var divisor = value.TryGetProperty("divisor", out var divisorElement) && divisorElement.TryGetDecimal(out var resolvedDivisor) && resolvedDivisor != 0 ? resolvedDivisor : 100m;
                return rawAmount / divisor;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
            if (decimal.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }

        return 0m;
    }

    private static async Task<Exception> CreateApiExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var detail = await response.Content.ReadAsStringAsync(cancellationToken);
        return new HttpRequestException($"Etsy API {(int)response.StatusCode} ({response.StatusCode}): {detail}", null, response.StatusCode);
    }
}

