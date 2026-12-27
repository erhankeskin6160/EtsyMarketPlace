namespace EtsyMarketPlace.Application.ListingOptimization;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

public sealed class FastListingPublishService : IFastListingPublishService
{
    public const int MaxListingImages = 20;
    private const int MaxConcurrentEtsyCalls = 3;
    private static readonly TimeSpan PerImageUploadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PerAttributeUpdateTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan StateActivationTimeout = TimeSpan.FromSeconds(30);
    private readonly IEtsyListingApiClient _apiClient;
    private readonly HttpClient _httpClient;

    public FastListingPublishService(
        IEtsyListingApiClient apiClient,
        HttpClient httpClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<FastListingPublishResult> PublishListingAsync(
        FastListingPublishCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command == null)
            throw new ArgumentNullException(nameof(command));

        if (string.IsNullOrWhiteSpace(command.ShopId))
            return Failure(0, "", "Mağaza kimliği (Shop ID) belirtilmedi.");

        if (string.IsNullOrWhiteSpace(command.Title) || command.Title.Trim().Length > FastListingDraftHelper.MaxTitleLength)
            return Failure(0, "", $"Başlık 1 ile {FastListingDraftHelper.MaxTitleLength} karakter arasında olmalıdır.");

        if (command.Price <= 0)
            return Failure(0, "", "Fiyat 0'dan büyük olmalıdır.");

        if (command.Quantity <= 0)
            return Failure(0, "", "Stok adedi en az 1 olmalıdır.");

        var shopId = command.ShopId.Trim();

        // 1. Kargo Profili, Hazırlık Durumu & İade Politikası Çözümleme
        long? effectiveShippingProfileId = command.ShippingProfileId;
        long? effectiveReadinessStateId = command.ReadinessStateId;
        long? effectiveReturnPolicyId = command.IsDigital ? null : command.ReturnPolicyId;

        if (!command.IsDigital)
        {
            if (!effectiveShippingProfileId.HasValue || effectiveShippingProfileId.Value <= 0)
            {
                effectiveShippingProfileId = await _apiClient.GetDefaultShippingProfileIdAsync(shopId, cancellationToken);
            }

            if (!effectiveShippingProfileId.HasValue || effectiveShippingProfileId.Value <= 0)
            {
                return Failure(0, "", "Fiziksel ürünler için Etsy'de tanımlı bir Kargo Profili gereklidir. Lütfen Etsy Mağaza Yöneticisi alanından bir kargo profili oluşturun veya ilanı 'Dijital' olarak seçin.");
            }

            if (!effectiveReadinessStateId.HasValue || effectiveReadinessStateId.Value <= 0)
            {
                effectiveReadinessStateId = await _apiClient.GetDefaultReadinessStateIdAsync(shopId, cancellationToken);
            }

            if (!effectiveReturnPolicyId.HasValue || effectiveReturnPolicyId.Value <= 0)
            {
                effectiveReturnPolicyId = await _apiClient.GetDefaultReturnPolicyIdAsync(shopId, cancellationToken);
            }
        }

        // 2. Etiket ve Materyalleri Temizleme
        var sanitizedTags = FastListingDraftHelper.SanitizeTags(command.Tags);
        var sanitizedMaterials = FastListingDraftHelper.SanitizeMaterials(command.Materials);

        // 3. Taslak İlan Oluşturma (POST /v3/application/shops/{shop_id}/listings)
        // Varyasyonlara özel fiyat ve stok girildiyse, Etsy v3 kuralları gereği kök seviyedeki fiyat
        // en düşük aktif varyasyon fiyatı (taban fiyat), kök stok ise tüm varyasyonların toplamıdır.
        decimal effectivePrice = command.Price;
        int effectiveQuantity = Math.Max(1, command.Quantity);

        if (command.Variations != null && command.Variations.Count > 0)
        {
            var activeVars = command.Variations.Where(v => v.Active).ToList();
            if (activeVars.Count > 0)
            {
                var minVarPrice = activeVars.Where(v => v.Price > 0).Select(v => v.Price).DefaultIfEmpty(0).Min();
                if (minVarPrice > 0)
                {
                    effectivePrice = minVarPrice;
                }
                var totalVarQty = activeVars.Sum(v => v.Quantity);
                if (totalVarQty > 0)
                {
                    effectiveQuantity = totalVarQty;
                }
            }
        }

        var hasMultiPersonalizationQuestions = command.PersonalizationQuestions is { Count: > 0 };
        var useLegacyPersonalization = command.IsPersonalizable && !hasMultiPersonalizationQuestions;
        var normalizedPersMax = useLegacyPersonalization
            ? Math.Clamp(command.PersonalizationCharCountMax ?? 256, 1, 1024)
            : (int?)null;
        var normalizedPersInstructions = useLegacyPersonalization && !string.IsNullOrWhiteSpace(command.PersonalizationInstructions)
            ? (command.PersonalizationInstructions.Trim().Length > 256
                ? command.PersonalizationInstructions.Trim()[..256]
                : command.PersonalizationInstructions.Trim())
            : null;

        var rawDraftRequest = new CreateDraftListingRawRequest(
            Title: command.Title.Trim(),
            Description: string.IsNullOrWhiteSpace(command.Description) ? "Handmade artisan item." : command.Description.Trim(),
            Price: effectivePrice > 0 ? effectivePrice : command.Price,
            Quantity: effectiveQuantity,
            TaxonomyId: command.TaxonomyId > 0 ? command.TaxonomyId : 1042,
            Type: command.IsDigital ? "download" : "physical",
            State: "draft",
            WhoMade: string.IsNullOrWhiteSpace(command.WhoMade) ? "i_did" : command.WhoMade.Trim(),
            WhenMade: string.IsNullOrWhiteSpace(command.WhenMade) ? "made_to_order" : command.WhenMade.Trim(),
            ShippingProfileId: effectiveShippingProfileId,
            ReadinessStateId: effectiveReadinessStateId,
            Tags: sanitizedTags,
            Materials: sanitizedMaterials,
            ReturnPolicyId: effectiveReturnPolicyId,
            IsPersonalizable: command.IsPersonalizable || hasMultiPersonalizationQuestions,
            PersonalizationIsRequired: useLegacyPersonalization && command.PersonalizationIsRequired,
            PersonalizationCharCountMax: normalizedPersMax,
            PersonalizationInstructions: normalizedPersInstructions,
            UseMultiplePersonalizationQuestions: hasMultiPersonalizationQuestions
        );

        long createdListingId;
        string listingUrl;
        try
        {
            var created = await _apiClient.CreateDraftListingAsync(shopId, rawDraftRequest, cancellationToken);
            createdListingId = created.ListingId;
            listingUrl = created.Url;
        }
        catch (Exception ex)
        {
            return Failure(0, "", $"Etsy ilan oluşturma hatası: {ex.Message}");
        }

        if (createdListingId <= 0)
        {
            return Failure(0, "", "İlan oluşturuldu ancak geçerli bir listing_id alınamadı.");
        }

        // 4. Görselleri Kontrollü Eşzamanlılıkla Yükleme (Etsy QPS:5 limitine saygılı, en fazla 3 paralel)
        int uploadedImageCount = 0;
        var rankToImageId = new ConcurrentDictionary<int, long>();
        if (command.Images != null && command.Images.Count > 0)
        {
            var indexedImages = command.Images
                .Take(MaxListingImages)
                .Select((img, idx) => (Image: img, Rank: idx + 1))
                .ToList();

            using var imageGate = new SemaphoreSlim(MaxConcurrentEtsyCalls, MaxConcurrentEtsyCalls);
            var uploadTasks = indexedImages.Select(async item =>
            {
                await imageGate.WaitAsync(cancellationToken);
                try
                {
                    using var callCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    callCts.CancelAfter(PerImageUploadTimeout);
                    var callCt = callCts.Token;

                    byte[]? imageBytes = null;
                    string fileName = $"image_{item.Rank}.jpg";

                    if (!string.IsNullOrWhiteSpace(item.Image.DataUrl) && item.Image.DataUrl.StartsWith("data:image/"))
                    {
                        var base64Part = item.Image.DataUrl[(item.Image.DataUrl.IndexOf(',') + 1)..];
                        imageBytes = Convert.FromBase64String(base64Part);
                    }
                    else if (!string.IsNullOrWhiteSpace(item.Image.Url) && (item.Image.Url.StartsWith("http://") || item.Image.Url.StartsWith("https://")))
                    {
                        using var imgDownload = await _httpClient.GetAsync(item.Image.Url, callCt);
                        if (imgDownload.IsSuccessStatusCode)
                        {
                            imageBytes = await imgDownload.Content.ReadAsByteArrayAsync(callCt);
                        }
                    }

                    if (imageBytes != null && imageBytes.Length > 0)
                    {
                        var cleanAlt = string.IsNullOrWhiteSpace(item.Image.AltText)
                            ? null
                            : (item.Image.AltText.Trim().Length > 500 ? item.Image.AltText.Trim()[..500] : item.Image.AltText.Trim());
                        var (uploadSuccess, imageId) = await _apiClient.UploadListingImageWithAltTextAsync(
                            shopId, createdListingId, imageBytes, fileName, item.Rank, cleanAlt, callCt);
                        if (uploadSuccess)
                        {
                            Interlocked.Increment(ref uploadedImageCount);
                            if (imageId > 0)
                            {
                                rankToImageId[item.Rank] = imageId;
                            }
                        }
                    }
                }
                catch
                {
                    // Tekil görsel yükleme/timeout hatası ilanın tamamını durdurmaz
                }
                finally
                {
                    imageGate.Release();
                }
            });

            await Task.WhenAll(uploadTasks);
        }

        // 5. Varyasyonları ve Envanteri Hazırlayıp Güncelleme
        int uploadedVariationCount = 0;
        string? variationErrorMessage = null;
        string? inventoryResponseJson = null;

        if (command.Variations != null && command.Variations.Count > 0)
        {
            try
            {
                var inventoryPayload = BuildInventoryPayload(
                    createdListingId,
                    command,
                    effectiveReadinessStateId);

                if (inventoryPayload != null && inventoryPayload.Products.Count > 0)
                {
                    var (success, error, resJson) = await _apiClient.UpdateListingInventoryAsync(
                        shopId, createdListingId, inventoryPayload, cancellationToken);

                    if (success)
                    {
                        uploadedVariationCount = inventoryPayload.Products.Count;
                        inventoryResponseJson = resJson;
                    }
                    else
                    {
                        variationErrorMessage = error ?? "Etsy varyasyon güncelleme reddi.";
                    }
                }
            }
            catch (Exception ex)
            {
                variationErrorMessage = $"Varyasyon hazırlama hatası: {ex.Message}";
            }
        }

        // 5.1 Varyasyon Görsellerini Bağlama (POST /v3/application/shops/{shop_id}/listings/{listing_id}/variation-images)
        int variationImagesCount = 0;
        if (uploadedVariationCount > 0 && command.Variations != null && rankToImageId.Count > 0)
        {
            try
            {
                var valueIdMap = ParseInventoryValueMap(inventoryResponseJson);
                long? targetPropertyId = null;
                var variationImagesList = new List<EtsyVariationImageItem>();
                var seenValueIds = new HashSet<long>();

                foreach (var varItem in command.Variations)
                {
                    if (varItem.ImageRank.HasValue && rankToImageId.TryGetValue(varItem.ImageRank.Value, out var imgId))
                    {
                        bool found = valueIdMap.TryGetValue(varItem.Key, out var matchedPropVal);
                        if (!found && varItem.Key.Contains('/'))
                        {
                            var parts = varItem.Key.Split('/');
                            found = valueIdMap.TryGetValue(parts[0].Trim(), out matchedPropVal) ||
                                    (parts.Length > 1 && valueIdMap.TryGetValue(parts[1].Trim(), out matchedPropVal));
                        }

                        if (found && matchedPropVal.ValueId > 0)
                        {
                            if (targetPropertyId == null)
                            {
                                targetPropertyId = matchedPropVal.PropertyId;
                            }

                            if (matchedPropVal.PropertyId == targetPropertyId.Value && !seenValueIds.Contains(matchedPropVal.ValueId))
                            {
                                seenValueIds.Add(matchedPropVal.ValueId);
                                variationImagesList.Add(new EtsyVariationImageItem(matchedPropVal.PropertyId, matchedPropVal.ValueId, imgId));
                            }
                        }
                    }
                }

                if (variationImagesList.Count > 0)
                {
                    var (varImgSuccess, varImgError, count) = await _apiClient.UpdateVariationImagesAsync(
                        shopId, createdListingId, variationImagesList, cancellationToken);
                    if (varImgSuccess)
                    {
                        variationImagesCount = count;
                    }
                }
            }
            catch
            {
                // Varyasyon görsel bağlama hatası ilanı durdurmaz
            }
        }

        // 5.5 Etsy Attributes (Kategori Özellikleri) Güncelleme (kontrollü eşzamanlı + per-call timeout)
        int attributesUpdatedCount = 0;
        var attributeErrors = new ConcurrentBag<string>();
        if (command.Attributes != null && command.Attributes.Count > 0)
        {
            var validAttrs = command.Attributes
                .Where(attr => attr.PropertyId > 0 && ((attr.ValueIds != null && attr.ValueIds.Count > 0) || (attr.Values != null && attr.Values.Count > 0)))
                .ToList();

            if (validAttrs.Count > 0)
            {
                using var attrGate = new SemaphoreSlim(MaxConcurrentEtsyCalls, MaxConcurrentEtsyCalls);
                var attrTasks = validAttrs.Select(async attr =>
                {
                    await attrGate.WaitAsync(cancellationToken);
                    try
                    {
                        using var callCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        callCts.CancelAfter(PerAttributeUpdateTimeout);
                        var (attrSuccess, attrErr) = await _apiClient.UpdateListingPropertyAsync(
                            shopId, createdListingId, attr, callCts.Token);
                        if (attrSuccess)
                        {
                            Interlocked.Increment(ref attributesUpdatedCount);
                        }
                        else if (!string.IsNullOrWhiteSpace(attrErr))
                        {
                            attributeErrors.Add($"Property #{attr.PropertyId}: {attrErr}");
                        }
                    }
                    catch (Exception ex)
                    {
                        attributeErrors.Add($"Property #{attr.PropertyId}: {ex.Message}");
                    }
                    finally
                    {
                        attrGate.Release();
                    }
                });

                await Task.WhenAll(attrTasks);
            }
        }
        string? attributesWarning = !attributeErrors.IsEmpty ? string.Join(" | ", attributeErrors) : null;

        int personalizationQuestionsCount = 0;
        string? personalizationWarning = null;
        if (hasMultiPersonalizationQuestions)
        {
            try
            {
                var (success, error, count) = await _apiClient.UpdateListingPersonalizationQuestionsAsync(
                    shopId, createdListingId, command.PersonalizationQuestions!, cancellationToken);
                if (success)
                {
                    personalizationQuestionsCount = count;
                }
                else
                {
                    personalizationWarning = error ?? "Etsy personalization questions were not accepted.";
                }
            }
            catch (Exception ex)
            {
                personalizationWarning = $"Personalization setup failed: {ex.Message}";
            }
        }

        // 6. Canlı Yayın Aktivasyonu (State PATCH)
        // Etsy bir taslağı yalnızca en az 1 görsel varsa ve zorunlu alanlar sorunsuzsa canlıya alır.
        // Aktivasyon atlanır/başarısız olursa nedeni (Etsy'nin hata gövdesi dahil) ActivationWarning ile kullanıcıya iletilir.
        string finalState = "draft";
        string? activationWarning = null;
        if (command.State.Equals("active", StringComparison.OrdinalIgnoreCase))
        {
            if (personalizationWarning != null)
            {
                activationWarning = "İlan canlıya alınmadı: kişiselleştirme alanları Etsy tarafından kabul edilmedi. " +
                                    "Alanları düzeltip tekrar deneyin veya Etsy'de taslağı elle yayınlayın.";
            }
            else
            {
                try
                {
                    using var activationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    activationCts.CancelAfter(StateActivationTimeout);
                    var (activated, activationError) = await _apiClient.SetListingStateWithDetailsAsync(
                        shopId, createdListingId, "active", activationCts.Token);
                    if (activated)
                    {
                        finalState = "active";
                    }
                    else
                    {
                        activationWarning = string.IsNullOrWhiteSpace(activationError)
                            ? "İlan canlıya alınamadı; Etsy durum güncellemesini reddetti."
                            : $"İlan canlıya alınamadı: {activationError}";
                    }
                }
                catch (Exception ex)
                {
                    // State aktifleşemezse taslak olarak kalır
                    activationWarning = $"İlan canlıya alınamadı: {ex.Message}";
                }
            }
        }

        var message = uploadedVariationCount > 0
            ? (variationImagesCount > 0
                ? $"İlan ({finalState}), {uploadedVariationCount} varyasyon ve {variationImagesCount} varyasyon görseli başarıyla bağlandı."
                : $"İlan ({finalState}) ve {uploadedVariationCount} varyasyon başarıyla oluşturuldu.")
            : (variationErrorMessage != null
                ? $"İlan oluşturuldu ancak varyasyonlar eklenemedi: {variationErrorMessage}"
                : $"İlan ({finalState}) başarıyla oluşturuldu.");

        return new FastListingPublishResult(
            Success: true,
            ListingId: createdListingId,
            Url: listingUrl,
            State: finalState,
            UploadedImages: uploadedImageCount,
            VariationsCount: uploadedVariationCount,
            VariationError: variationErrorMessage,
            Message: message,
            VariationImagesCount: variationImagesCount,
            AttributesUpdatedCount: attributesUpdatedCount,
            AttributesWarning: attributesWarning,
            PersonalizationQuestionsCount: personalizationQuestionsCount,
            PersonalizationWarning: personalizationWarning,
            ActivationWarning: activationWarning
        );
    }

    private static EtsyInventoryPayload? BuildInventoryPayload(
        long listingId,
        FastListingPublishCommand command,
        long? effectiveReadinessStateId)
    {
        var groups = new List<(string Name, long PropertyId, List<string> Values)>();

        if (command.VariationGroups != null && command.VariationGroups.Count > 0)
        {
            int gIdx = 1;
            foreach (var g in command.VariationGroups.Take(2))
            {
                var (name, propId) = FastListingDraftHelper.ParseVariationType(g.Name, gIdx);
                var vals = g.Values
                    .Select(v => v.Trim())
                    .Where(v => v.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (vals.Count > 0)
                {
                    groups.Add((name, propId, vals));
                    gIdx++;
                }
            }
        }

        if (groups.Count == 0 && command.Variations != null)
        {
            var distinctKeys = command.Variations.Select(v => v.Key).Distinct().ToList();
            bool hasCompoundKeys = distinctKeys.Any(k => k.Contains('/'));
            if (hasCompoundKeys)
            {
                var g1Vals = distinctKeys.Select(k => k.Split('/')[0].Trim()).Where(v => v.Length > 0).Distinct().ToList();
                var g2Vals = distinctKeys.Where(k => k.Contains('/')).Select(k => k.Split('/')[1].Trim()).Where(v => v.Length > 0).Distinct().ToList();
                groups.Add(("Size", 513, g1Vals));
                if (g2Vals.Count > 0)
                {
                    groups.Add(("Color", 514, g2Vals));
                }
            }
            else
            {
                var g1Vals = distinctKeys.Select(k => k.Trim()).Where(v => v.Length > 0).Distinct().ToList();
                groups.Add(("Custom", 513, g1Vals));
            }
        }

        if (groups.Count == 0) return null;

        var customPricingMap = new Dictionary<string, ListingVariationInput>(StringComparer.OrdinalIgnoreCase);
        if (command.Variations != null)
        {
            foreach (var v in command.Variations)
            {
                var trimmedKey = v.Key?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(trimmedKey) && !customPricingMap.ContainsKey(trimmedKey))
                {
                    customPricingMap[trimmedKey] = v;
                }
            }
        }

        var combinations = new List<List<(string GroupName, long PropId, string Value)>>();
        if (groups.Count == 1)
        {
            foreach (var val in groups[0].Values)
            {
                combinations.Add([ (groups[0].Name, groups[0].PropertyId, val) ]);
            }
        }
        else if (groups.Count >= 2)
        {
            foreach (var val1 in groups[0].Values)
            {
                foreach (var val2 in groups[1].Values)
                {
                    combinations.Add([
                        (groups[0].Name, groups[0].PropertyId, val1),
                        (groups[1].Name, groups[1].PropertyId, val2)
                    ]);
                }
            }
        }

        var productsList = new List<EtsyInventoryProduct>();
        var distinctPricesG1 = new HashSet<decimal>();
        var distinctPricesG2 = new HashSet<decimal>();
        var distinctQuantities = new HashSet<int>();
        var sharedSku = $"AUTO-{listingId}";

        foreach (var combo in combinations.Take(FastListingDraftHelper.MaxVariationCombinations))
        {
            var comboKey = string.Join(" / ", combo.Select(c => c.Value));
            decimal rowPrice = command.Price;
            int rowQty = Math.Max(1, command.Quantity);
            bool isEnabled = true;

            if (customPricingMap.TryGetValue(comboKey, out var matchedVar) ||
                (combo.Count > 0 && customPricingMap.TryGetValue(combo[0].Value, out matchedVar)))
            {
                rowPrice = matchedVar.Price > 0 ? matchedVar.Price : command.Price;
                rowQty = matchedVar.Quantity > 0 ? matchedVar.Quantity : Math.Max(1, command.Quantity);
                isEnabled = matchedVar.Active;
            }

            distinctPricesG1.Add(rowPrice);
            if (combo.Count > 1) distinctPricesG2.Add(rowPrice);
            distinctQuantities.Add(Math.Max(1, rowQty));

            var offering = new EtsyInventoryOffering
            {
                Price = Math.Round((double)rowPrice, 2), // Etsy Open API v3 expects a numeric float
                Quantity = Math.Max(1, rowQty),
                IsEnabled = isEnabled,
                ReadinessStateId = effectiveReadinessStateId
            };

            var propValues = combo.Select(c => new EtsyInventoryPropertyValue
            {
                PropertyId = c.PropId,
                PropertyName = c.GroupName,
                ScaleId = null,
                ValueIds = [],
                Values = [ c.Value ]
            }).ToList();

            productsList.Add(new EtsyInventoryProduct
            {
                Sku = sharedSku,
                PropertyValues = propValues,
                Offerings = [ offering ]
            });
        }

        var priceOnProperty = new List<long>();
        if (distinctPricesG1.Count > 1 && groups.Count >= 1)
        {
            priceOnProperty.Add(groups[0].PropertyId);
        }
        if (distinctPricesG2.Count > 1 && groups.Count >= 2 && !priceOnProperty.Contains(groups[1].PropertyId))
        {
            priceOnProperty.Add(groups[1].PropertyId);
        }

        var quantityOnProperty = new List<long>();
        if (distinctQuantities.Count > 1)
        {
            if (groups.Count >= 1)
            {
                quantityOnProperty.Add(groups[0].PropertyId);
            }
            if (groups.Count >= 2 && !quantityOnProperty.Contains(groups[1].PropertyId))
            {
                quantityOnProperty.Add(groups[1].PropertyId);
            }
        }

        return new EtsyInventoryPayload
        {
            Products = productsList,
            PriceOnProperty = priceOnProperty.ToArray(),
            QuantityOnProperty = quantityOnProperty.ToArray(),
            SkuOnProperty = []
        };
    }

    private static FastListingPublishResult Failure(long listingId, string url, string message) =>
        new(
            Success: false,
            ListingId: listingId,
            Url: url,
            State: "draft",
            UploadedImages: 0,
            VariationsCount: 0,
            VariationError: null,
            Message: message
        );

    private static Dictionary<string, (long PropertyId, long ValueId)> ParseInventoryValueMap(string? inventoryJson)
    {
        var map = new Dictionary<string, (long PropertyId, long ValueId)>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(inventoryJson)) return map;

        try
        {
            using var doc = JsonDocument.Parse(inventoryJson);
            if (!doc.RootElement.TryGetProperty("products", out var productsElem) || productsElem.ValueKind != JsonValueKind.Array)
            {
                return map;
            }

            foreach (var prod in productsElem.EnumerateArray())
            {
                if (!prod.TryGetProperty("property_values", out var propsElem) || propsElem.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var prop in propsElem.EnumerateArray())
                {
                    long propId = 0;
                    if (prop.TryGetProperty("property_id", out var pidElem))
                    {
                        propId = pidElem.GetInt64();
                    }

                    if (prop.TryGetProperty("values", out var valuesElem) &&
                        prop.TryGetProperty("value_ids", out var vidsElem) &&
                        valuesElem.ValueKind == JsonValueKind.Array &&
                        vidsElem.ValueKind == JsonValueKind.Array)
                    {
                        var valList = valuesElem.EnumerateArray().Select(v => v.GetString()).ToList();
                        var idList = vidsElem.EnumerateArray().Select(i => i.GetInt64()).ToList();

                        for (int i = 0; i < Math.Min(valList.Count, idList.Count); i++)
                        {
                            var vName = valList[i];
                            var vId = idList[i];
                            if (!string.IsNullOrWhiteSpace(vName) && vId > 0 && propId > 0)
                            {
                                map[vName.Trim()] = (propId, vId);
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback parse error
        }

        return map;
    }
}
