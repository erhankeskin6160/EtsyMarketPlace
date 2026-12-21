namespace EtsyMarketPlace.Application.Features.Listings.Inventory;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using EtsyMarketPlace.Application.ListingOptimization;

public static class EtsyListingInventoryMapper
{
    public const decimal MinEtsyPrice = 0.20m;
    public const int MaxVariationGroups = 2;
    public const int MaxValuesPerGroup = 70;
    public const int MaxTotalCombinations = MaxValuesPerGroup * MaxValuesPerGroup;
    public const long CustomPropertyId1 = 513;
    public const long CustomPropertyId2 = 514;

    public static ListingInventoryResponseDto ParseInventoryJson(long listingId, string shopId, string? rawJson)
    {
        var products = new List<ListingInventoryProductDto>();
        var priceOnProp = new List<long>();
        var qtyOnProp = new List<long>();
        var skuOnProp = new List<long>();
        string currencyCode = "USD";
        long? defaultReadinessStateId = null;

        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;

            priceOnProp = ReadLongArray(root, "price_on_property");
            qtyOnProp = ReadLongArray(root, "quantity_on_property");
            skuOnProp = ReadLongArray(root, "sku_on_property");

            if (root.TryGetProperty("products", out var productsEl) && productsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var prodEl in productsEl.EnumerateArray())
                {
                    if (prodEl.TryGetProperty("is_deleted", out var delEl) && delEl.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

                    long? productId = TryReadInt64(prodEl, "product_id");
                    string sku = prodEl.TryGetProperty("sku", out var skuEl) && skuEl.ValueKind == JsonValueKind.String
                        ? skuEl.GetString() ?? string.Empty
                        : string.Empty;

                    var propValues = new List<ListingInventoryPropertyValueDto>();
                    if (prodEl.TryGetProperty("property_values", out var pvArr) && pvArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var pv in pvArr.EnumerateArray())
                        {
                            long propId = TryReadInt64(pv, "property_id") ?? 0;
                            string propName = DecodeHtml(ReadString(pv, "property_name"));
                            long? scaleId = TryReadInt64(pv, "scale_id");
                            string? scaleName = pv.TryGetProperty("scale_name", out var snEl) && snEl.ValueKind == JsonValueKind.String
                                ? DecodeHtml(snEl.GetString())
                                : null;
                            var valueIds = ReadLongArray(pv, "value_ids");
                            var values = ReadStringArray(pv, "values").Select(DecodeHtml).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();

                            if (propId > 0 || values.Count > 0)
                            {
                                propValues.Add(new ListingInventoryPropertyValueDto(
                                    propId,
                                    string.IsNullOrWhiteSpace(propName) ? "Custom" : propName,
                                    scaleId,
                                    scaleName,
                                    valueIds,
                                    values));
                            }
                        }
                    }

                    decimal price = 0m;
                    int quantity = 0;
                    bool isEnabled = true;
                    long? readinessStateId = null;
                    long? offeringId = null;
                    string rowCurrency = currencyCode;

                    if (prodEl.TryGetProperty("offerings", out var offArr) && offArr.ValueKind == JsonValueKind.Array)
                    {
                        JsonElement? chosenOffering = null;
                        foreach (var off in offArr.EnumerateArray())
                        {
                            if (off.TryGetProperty("is_deleted", out var offDel) && offDel.ValueKind == JsonValueKind.True)
                            {
                                continue;
                            }

                            chosenOffering = off;
                            break;
                        }

                        if (chosenOffering.HasValue)
                        {
                            var off = chosenOffering.Value;
                            offeringId = TryReadInt64(off, "offering_id");
                            quantity = (int)(TryReadInt64(off, "quantity") ?? 0);
                            isEnabled = !off.TryGetProperty("is_enabled", out var enEl) || enEl.ValueKind != JsonValueKind.False;
                            readinessStateId = TryReadInt64(off, "readiness_state_id");
                            if (readinessStateId.HasValue && readinessStateId.Value > 0 && !defaultReadinessStateId.HasValue)
                            {
                                defaultReadinessStateId = readinessStateId;
                            }

                            if (off.TryGetProperty("price", out var priceEl))
                            {
                                if (priceEl.ValueKind == JsonValueKind.Object)
                                {
                                    var amount = TryReadInt64(priceEl, "amount") ?? 0;
                                    var divisor = TryReadInt64(priceEl, "divisor") ?? 100;
                                    if (divisor <= 0) divisor = 100;
                                    price = Math.Round(amount / (decimal)divisor, 2, MidpointRounding.AwayFromZero);

                                    var cur = ReadString(priceEl, "currency_code");
                                    if (!string.IsNullOrWhiteSpace(cur))
                                    {
                                        rowCurrency = cur;
                                        currencyCode = cur;
                                    }
                                }
                                else if (priceEl.ValueKind == JsonValueKind.Number && priceEl.TryGetDecimal(out var decPrice))
                                {
                                    price = Math.Round(decPrice, 2, MidpointRounding.AwayFromZero);
                                }
                            }
                        }
                    }

                    var key = BuildCombinationKey(propValues.Select(pv => pv.Values.FirstOrDefault() ?? string.Empty));
                    products.Add(new ListingInventoryProductDto(
                        ProductId: productId,
                        Sku: sku,
                        Key: key,
                        PropertyValues: propValues,
                        Price: price,
                        Quantity: quantity,
                        IsEnabled: isEnabled,
                        ReadinessStateId: readinessStateId,
                        OfferingId: offeringId,
                        CurrencyCode: rowCurrency));
                }
            }
        }

        // Build ordered variation groups from products
        var groupOrder = new List<long>();
        var groupMeta = new Dictionary<long, (string Name, long? ScaleId, string? ScaleName, List<ListingInventoryValueOptionDto> Values, HashSet<string> SeenValues)>();

        foreach (var product in products)
        {
            foreach (var pv in product.PropertyValues)
            {
                if (!groupMeta.TryGetValue(pv.PropertyId, out var meta))
                {
                    meta = (pv.PropertyName, pv.ScaleId, pv.ScaleName, new List<ListingInventoryValueOptionDto>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    groupMeta[pv.PropertyId] = meta;
                    groupOrder.Add(pv.PropertyId);
                }

                for (int i = 0; i < pv.Values.Count; i++)
                {
                    var val = pv.Values[i];
                    if (string.IsNullOrWhiteSpace(val) || !meta.SeenValues.Add(val))
                    {
                        continue;
                    }

                    long? valId = i < pv.ValueIds.Count && pv.ValueIds[i] > 0 ? pv.ValueIds[i] : null;
                    meta.Values.Add(new ListingInventoryValueOptionDto(valId, val));
                }
            }
        }

        var variationGroups = groupOrder
            .Select(pid =>
            {
                var m = groupMeta[pid];
                return new ListingInventoryVariationGroupDto(pid, m.Name, m.ScaleId, m.ScaleName, m.Values);
            })
            .ToList();

        bool isVariationListing = variationGroups.Count > 0;
        var activeProducts = products.Where(p => p.IsEnabled).ToList();
        decimal basePrice = activeProducts.Count > 0
            ? activeProducts.Min(p => p.Price)
            : (products.Count > 0 ? products.Min(p => p.Price) : 0m);
        int totalQuantity = activeProducts.Sum(p => Math.Max(0, p.Quantity));

        return new ListingInventoryResponseDto(
            ListingId: listingId,
            ShopId: shopId,
            IsVariationListing: isVariationListing,
            CurrencyCode: currencyCode,
            BasePrice: basePrice,
            TotalQuantity: totalQuantity,
            ActiveProductCount: activeProducts.Count,
            TotalProductCount: products.Count,
            DefaultReadinessStateId: defaultReadinessStateId,
            PriceOnProperty: priceOnProp,
            QuantityOnProperty: qtyOnProp,
            SkuOnProperty: skuOnProp,
            VariationGroups: variationGroups,
            Products: products);
    }

    public static (bool Success, string? ErrorMessage, EtsyInventoryPayload? Payload) BuildInventoryPayload(
        UpdateListingInventoryRequestDto request,
        ListingInventoryResponseDto? existingInventory,
        long? fallbackShopReadinessStateId = null)
    {
        if (request == null)
            return (false, "Envanter güncelleme isteği boş olamaz.", null);

        long? effectiveDefaultReadinessId =
            (request.DefaultReadinessStateId.HasValue && request.DefaultReadinessStateId.Value > 0)
                ? request.DefaultReadinessStateId
                : (existingInventory?.DefaultReadinessStateId is > 0
                    ? existingInventory.DefaultReadinessStateId
                    : (fallbackShopReadinessStateId is > 0 ? fallbackShopReadinessStateId : null));

        // Single-SKU (non-variation) listing mode
        if (!request.EnableVariations || request.Groups == null || request.Groups.Count == 0)
        {
            var singleInput = request.Products?.FirstOrDefault();
            var price = singleInput is { Price: > 0 } ? singleInput.Price : request.BasePrice;
            var qty = singleInput != null ? singleInput.Quantity : request.BaseQuantity;
            var sku = (singleInput?.Sku ?? request.BaseSku ?? existingInventory?.Products.FirstOrDefault()?.Sku ?? string.Empty).Trim();
            var readinessId = singleInput?.ReadinessStateId is > 0
                ? singleInput.ReadinessStateId
                : (existingInventory?.Products.FirstOrDefault()?.ReadinessStateId ?? effectiveDefaultReadinessId);

            if (price < MinEtsyPrice)
                return (false, $"Etsy minimum fiyatı ${MinEtsyPrice:0.00} olmalıdır.", null);

            if (qty < 1)
                return (false, "Tekil ilan stok adedi en az 1 olmalıdır.", null);

            var singlePayload = new EtsyInventoryPayload
            {
                Products =
                [
                    new EtsyInventoryProduct
                    {
                        Sku = sku,
                        PropertyValues = [],
                        Offerings =
                        [
                            new EtsyInventoryOffering
                            {
                                Price = Math.Round((double)price, 2, MidpointRounding.AwayFromZero),
                                Quantity = qty,
                                IsEnabled = true,
                                ReadinessStateId = readinessId
                            }
                        ]
                    }
                ],
                PriceOnProperty = [],
                QuantityOnProperty = [],
                SkuOnProperty = []
            };

            return (true, null, singlePayload);
        }

        // Variation listing mode
        if (request.Groups.Count > MaxVariationGroups)
            return (false, $"Etsy en fazla {MaxVariationGroups} varyasyon özelliğini destekler.", null);

        var resolvedGroups = new List<(long PropertyId, string PropertyName, long? ScaleId, List<string> Values)>();
        var usedPropertyIds = new HashSet<long>();

        for (int i = 0; i < request.Groups.Count; i++)
        {
            var g = request.Groups[i];
            var cleanValues = (g.Values ?? Array.Empty<string>())
                .Select(v => (v ?? string.Empty).Trim())
                .Where(v => v.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (cleanValues.Count == 0)
                return (false, $"Varyasyon grubu #{i + 1} ('{g.PropertyName}') için en az 1 değer girilmelidir.", null);

            if (cleanValues.Count > MaxValuesPerGroup)
                return (false, $"Varyasyon grubu #{i + 1} ('{g.PropertyName}') en fazla {MaxValuesPerGroup} değer içerebilir (mevcut: {cleanValues.Count}).", null);

            long propId;
            string propName;
            long? scaleId = g.ScaleId;

            if (g.PropertyId.HasValue && g.PropertyId.Value > 0 && !usedPropertyIds.Contains(g.PropertyId.Value))
            {
                propId = g.PropertyId.Value;
                propName = FastListingDraftHelper.CleanVariationPropertyName(g.PropertyName);
            }
            else
            {
                var fallbackId = i == 0 ? CustomPropertyId1 : CustomPropertyId2;
                if (usedPropertyIds.Contains(fallbackId))
                {
                    fallbackId = fallbackId == CustomPropertyId1 ? CustomPropertyId2 : CustomPropertyId1;
                }
                propId = fallbackId;
                propName = FastListingDraftHelper.CleanVariationPropertyName(g.PropertyName);
                // Custom 513/514 properties cannot carry a taxonomy scale_id unless explicitly matched
                if (propId == CustomPropertyId1 || propId == CustomPropertyId2)
                {
                    scaleId = null;
                }
            }

            usedPropertyIds.Add(propId);
            resolvedGroups.Add((propId, propName, scaleId, cleanValues));
        }

        // Check total combination count
        int totalCombos = resolvedGroups.Count == 1
            ? resolvedGroups[0].Values.Count
            : resolvedGroups[0].Values.Count * resolvedGroups[1].Values.Count;

        if (totalCombos == 0)
            return (false, "En az 1 varyasyon kombinasyonu gereklidir.", null);

        if (totalCombos > MaxTotalCombinations)
            return (false, $"Kombinasyon sayısı ({totalCombos}) Etsy sınırını ({MaxTotalCombinations}) aşıyor.", null);

        // Map existing value IDs by (PropertyId, Value) to preserve standard Etsy value_ids
        var existingValueIdMap = new Dictionary<(long PropertyId, string Value), long>(new PropertyValueTupleComparer());
        var existingProductMap = new Dictionary<string, ListingInventoryProductDto>(StringComparer.OrdinalIgnoreCase);

        if (existingInventory != null)
        {
            foreach (var grp in existingInventory.VariationGroups)
            {
                foreach (var opt in grp.Values)
                {
                    if (opt.ValueId.HasValue && opt.ValueId.Value > 0)
                    {
                        existingValueIdMap[(grp.PropertyId, opt.Value)] = opt.ValueId.Value;
                    }
                }
            }

            foreach (var prod in existingInventory.Products)
            {
                if (!string.IsNullOrWhiteSpace(prod.Key) && !existingProductMap.ContainsKey(prod.Key))
                {
                    existingProductMap[prod.Key] = prod;
                }
            }
        }

        // Map incoming product inputs by key
        var inputMap = new Dictionary<string, UpdateListingInventoryProductInput>(StringComparer.OrdinalIgnoreCase);
        if (request.Products != null)
        {
            foreach (var p in request.Products)
            {
                var k = (p.Key ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(k) && p.Values is { Count: > 0 })
                {
                    k = BuildCombinationKey(p.Values);
                }

                if (!string.IsNullOrEmpty(k) && !inputMap.ContainsKey(k))
                {
                    inputMap[k] = p;
                }
            }
        }

        // Build complete Cartesian matrix
        var combinations = new List<List<(long PropertyId, string PropertyName, long? ScaleId, string Value)>>();
        if (resolvedGroups.Count == 1)
        {
            var g1 = resolvedGroups[0];
            foreach (var v1 in g1.Values)
            {
                combinations.Add([(g1.PropertyId, g1.PropertyName, g1.ScaleId, v1)]);
            }
        }
        else
        {
            var g1 = resolvedGroups[0];
            var g2 = resolvedGroups[1];
            foreach (var v1 in g1.Values)
            {
                foreach (var v2 in g2.Values)
                {
                    combinations.Add([
                        (g1.PropertyId, g1.PropertyName, g1.ScaleId, v1),
                        (g2.PropertyId, g2.PropertyName, g2.ScaleId, v2)
                    ]);
                }
            }
        }

        var allGroupPropIds = resolvedGroups.Select(g => g.PropertyId).ToArray();
        var priceOnProperty = ResolveOnProperty(request.PriceVariesByVariation, request.PriceOnPropertyIds, allGroupPropIds);
        var quantityOnProperty = ResolveOnProperty(request.QuantityVariesByVariation, request.QuantityOnPropertyIds, allGroupPropIds);
        var skuOnProperty = ResolveOnProperty(request.SkuVariesByVariation, request.SkuOnPropertyIds, allGroupPropIds);

        decimal uniformPrice = request.BasePrice > 0
            ? request.BasePrice
            : (request.Products?.FirstOrDefault(p => p.IsEnabled && p.Price > 0)?.Price
               ?? existingInventory?.BasePrice
               ?? 0m);
        int uniformQuantity = request.BaseQuantity > 0
            ? request.BaseQuantity
            : Math.Max(1, request.Products?.FirstOrDefault(p => p.IsEnabled && p.Quantity > 0)?.Quantity ?? 1);
        string uniformSku = (request.BaseSku ?? string.Empty).Trim();

        var builtProducts = new List<EtsyInventoryProduct>(combinations.Count);
        int enabledCount = 0;

        foreach (var combo in combinations)
        {
            var key = BuildCombinationKey(combo.Select(c => c.Value));
            inputMap.TryGetValue(key, out var inputRow);
            existingProductMap.TryGetValue(key, out var existingRow);

            bool isEnabled = inputRow?.IsEnabled ?? existingRow?.IsEnabled ?? true;
            decimal rowPrice = priceOnProperty.Length == 0
                ? uniformPrice
                : (inputRow is { Price: > 0 } ? inputRow.Price : (existingRow is { Price: > 0 } ? existingRow.Price : uniformPrice));

            int rowQty = quantityOnProperty.Length == 0
                ? uniformQuantity
                : (inputRow != null ? Math.Max(0, inputRow.Quantity) : (existingRow != null ? Math.Max(0, existingRow.Quantity) : uniformQuantity));

            if (isEnabled && rowQty <= 0)
            {
                rowQty = 1;
            }

            string rowSku = skuOnProperty.Length == 0
                ? uniformSku
                : (inputRow?.Sku ?? existingRow?.Sku ?? string.Empty).Trim();

            long? rowReadinessId = inputRow?.ReadinessStateId is > 0
                ? inputRow.ReadinessStateId
                : (existingRow?.ReadinessStateId is > 0
                    ? existingRow.ReadinessStateId
                    : effectiveDefaultReadinessId);

            if (rowPrice < MinEtsyPrice)
                return (false, $"'{key}' kombinasyonu için fiyat en az ${MinEtsyPrice:0.00} olmalıdır.", null);

            if (isEnabled)
            {
                enabledCount++;
            }

            var propValues = combo.Select(c =>
            {
                long[] valIds = [];
                // Only preserve Etsy value_ids for non-custom taxonomy properties (not 513/514) or if exact match exists
                if (c.PropertyId != CustomPropertyId1 && c.PropertyId != CustomPropertyId2 &&
                    existingValueIdMap.TryGetValue((c.PropertyId, c.Value), out var vid))
                {
                    valIds = [vid];
                }

                return new EtsyInventoryPropertyValue
                {
                    PropertyId = c.PropertyId,
                    PropertyName = c.PropertyName,
                    ScaleId = c.ScaleId,
                    ValueIds = valIds,
                    Values = [c.Value]
                };
            }).ToList();

            builtProducts.Add(new EtsyInventoryProduct
            {
                Sku = rowSku,
                PropertyValues = propValues,
                Offerings =
                [
                    new EtsyInventoryOffering
                    {
                        Price = Math.Round((double)rowPrice, 2, MidpointRounding.AwayFromZero),
                        Quantity = rowQty,
                        IsEnabled = isEnabled,
                        ReadinessStateId = rowReadinessId
                    }
                ]
            });
        }

        if (enabledCount == 0)
            return (false, "Etsy en az 1 aktif (satışta) kombinasyon gerektirir.", null);

        var payload = new EtsyInventoryPayload
        {
            Products = builtProducts,
            PriceOnProperty = priceOnProperty,
            QuantityOnProperty = quantityOnProperty,
            SkuOnProperty = skuOnProperty
        };

        return (true, null, payload);
    }

    public static ListingInventoryDiffSummaryDto ComputeDiff(
        ListingInventoryResponseDto? before,
        EtsyInventoryPayload afterPayload)
    {
        var beforeKeys = new Dictionary<string, ListingInventoryProductDto>(StringComparer.OrdinalIgnoreCase);
        if (before != null)
        {
            foreach (var p in before.Products)
            {
                var k = string.IsNullOrWhiteSpace(p.Key) ? "__SINGLE__" : p.Key;
                beforeKeys[k] = p;
            }
        }

        var afterKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int created = 0;
        int updated = 0;
        int disabled = 0;

        foreach (var prod in afterPayload.Products)
        {
            var k = prod.PropertyValues.Count == 0
                ? "__SINGLE__"
                : BuildCombinationKey(prod.PropertyValues.Select(pv => pv.Values.FirstOrDefault() ?? string.Empty));
            afterKeys.Add(k);

            var offering = prod.Offerings.FirstOrDefault();
            if (offering is { IsEnabled: false })
            {
                disabled++;
            }

            if (beforeKeys.ContainsKey(k))
            {
                updated++;
            }
            else
            {
                created++;
            }
        }

        int removed = beforeKeys.Keys.Count(k => !afterKeys.Contains(k));
        return new ListingInventoryDiffSummaryDto(created, updated, disabled, removed, afterPayload.Products.Count);
    }

    public static string ExtractReadableEtsyError(HttpStatusCode statusCode, string? rawBody)
    {
        var code = (int)statusCode;
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return $"Etsy API hatası (HTTP {code}).";
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var parts = new List<string>();

            if (root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.String)
            {
                var err = errEl.GetString();
                if (!string.IsNullOrWhiteSpace(err)) parts.Add(err.Trim());
            }

            if (root.TryGetProperty("error_description", out var descEl) && descEl.ValueKind == JsonValueKind.String)
            {
                var desc = descEl.GetString();
                if (!string.IsNullOrWhiteSpace(desc)) parts.Add(desc.Trim());
            }

            if (root.TryGetProperty("error_msg", out var msgEl) && msgEl.ValueKind == JsonValueKind.String)
            {
                var msg = msgEl.GetString();
                if (!string.IsNullOrWhiteSpace(msg)) parts.Add(msg.Trim());
            }

            if (parts.Count > 0)
            {
                return $"Etsy HTTP {code}: {string.Join(" — ", parts.Distinct(StringComparer.OrdinalIgnoreCase))}";
            }
        }
        catch
        {
            // Non-JSON body; return trimmed raw body
        }

        var trimmed = rawBody.Trim();
        if (trimmed.Length > 600) trimmed = trimmed[..600] + "...";
        return $"Etsy HTTP {code}: {trimmed}";
    }

    public static string BuildCombinationKey(IEnumerable<string> values) =>
        string.Join(" / ", values.Select(v => (v ?? string.Empty).Trim()).Where(v => v.Length > 0));

    private static long[] ResolveOnProperty(bool varies, IReadOnlyList<long>? explicitIds, long[] allGroupPropIds)
    {
        if (!varies || allGroupPropIds.Length == 0)
        {
            return [];
        }

        if (explicitIds != null && explicitIds.Count > 0)
        {
            var valid = explicitIds.Where(id => allGroupPropIds.Contains(id)).Distinct().ToArray();
            if (valid.Length > 0)
            {
                return valid;
            }
        }

        return allGroupPropIds;
    }

    private static string DecodeHtml(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : WebUtility.HtmlDecode(value).Trim();

    private static string ReadString(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? string.Empty) : string.Empty;

    private static long? TryReadInt64(JsonElement el, string propName)
    {
        if (!el.TryGetProperty(propName, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var val)) return val;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out var parsed)) return parsed;
        return null;
    }

    private static List<long> ReadLongArray(JsonElement el, string propName)
    {
        var list = new List<long>();
        if (el.TryGetProperty(propName, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var v))
                {
                    list.Add(v);
                }
            }
        }
        return list;
    }

    private static List<string> ReadStringArray(JsonElement el, string propName)
    {
        var list = new List<string>();
        if (el.TryGetProperty(propName, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
                }
            }
        }
        return list;
    }

    private sealed class PropertyValueTupleComparer : IEqualityComparer<(long PropertyId, string Value)>
    {
        public bool Equals((long PropertyId, string Value) x, (long PropertyId, string Value) y) =>
            x.PropertyId == y.PropertyId && StringComparer.OrdinalIgnoreCase.Equals(x.Value, y.Value);

        public int GetHashCode((long PropertyId, string Value) obj) =>
            HashCode.Combine(obj.PropertyId, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Value ?? string.Empty));
    }
}
