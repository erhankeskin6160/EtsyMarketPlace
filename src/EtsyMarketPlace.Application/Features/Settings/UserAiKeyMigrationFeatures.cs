namespace EtsyMarketPlace.Application.Features.Settings;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using MediatR;

public sealed record AiKeyStatusDto(
    bool HasKey,
    string MaskedKey);

public sealed record AiSettingsSummaryDto(
    bool Exists,
    string Provider,
    string GeminiModel,
    string GeminiImageModel,
    string OpenAiModel,
    string OpenAiImageModel,
    string ClaudeModel,
    string DeepSeekModel,
    string EvrenModel,
    string GrokModel,
    string CustomModel,
    bool AllowSilentOfflineFallback,
    bool StrictNeverOffline,
    IReadOnlyDictionary<string, AiKeyStatusDto> KeyStatus);

public sealed record MigrateUserAiKeysResultDto(
    bool Migrated,
    IReadOnlyList<string> MigratedProviders,
    AiSettingsSummaryDto Summary);

public sealed record GetAiSettingsSummaryRequest(
    string ShopId,
    string? UserId = null,
    bool IsApiClient = false) : IRequest<ServiceResponse>;

public sealed class GetAiSettingsSummaryHandler(
    IUserAiSettingsRepository userAiSettingsRepository,
    IShopSettingsRepository shopSettingsRepository)
    : IRequestHandler<GetAiSettingsSummaryRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetAiSettingsSummaryRequest request, CancellationToken cancellationToken)
    {
        string? json;
        if (!string.IsNullOrWhiteSpace(request.UserId) && !request.IsApiClient)
        {
            json = await userAiSettingsRepository.GetUserAiSettingsJsonAsync(request.UserId.Trim(), cancellationToken);
        }
        else if (request.IsApiClient)
        {
            json = await shopSettingsRepository.GetAiSettingsJsonAsync(request.ShopId, cancellationToken);
        }
        else
        {
            return ServiceResponse.CreateError("AI ayarlarına erişmek için geçerli kullanıcı oturumu gereklidir.", HttpStatusCode.Unauthorized);
        }

        var summary = AiSettingsJsonSecretHelper.BuildSummary(json);
        return ServiceResponse.CreateSuccess("AI ayarları özeti getirildi.", summary);
    }
}

public sealed record MigrateUserAiKeysCommand(
    string ShopId,
    string LegacySettingsJson,
    string? UserId = null,
    bool IsApiClient = false) : IRequest<ServiceResponse>;

public sealed class MigrateUserAiKeysHandler(
    IUserAiSettingsRepository userAiSettingsRepository,
    IShopSettingsRepository shopSettingsRepository)
    : IRequestHandler<MigrateUserAiKeysCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(MigrateUserAiKeysCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserId) && !request.IsApiClient)
        {
            return ServiceResponse.CreateError("AI anahtarlarını aktarmak için geçerli kullanıcı oturumu gereklidir.", HttpStatusCode.Unauthorized);
        }

        if (string.IsNullOrWhiteSpace(request.LegacySettingsJson))
        {
            return ServiceResponse.CreateError("Aktarılacak ayar verisi boş olamaz.", HttpStatusCode.BadRequest);
        }

        JsonObject? legacyObj;
        try
        {
            legacyObj = JsonNode.Parse(request.LegacySettingsJson) as JsonObject;
        }
        catch
        {
            legacyObj = null;
        }

        if (legacyObj is null)
        {
            return ServiceResponse.CreateError("Geçersiz legacy AI ayarları JSON formatı.", HttpStatusCode.BadRequest);
        }

        string? existingJson;
        if (!string.IsNullOrWhiteSpace(request.UserId) && !request.IsApiClient)
        {
            existingJson = await userAiSettingsRepository.GetUserAiSettingsJsonAsync(request.UserId.Trim(), cancellationToken);
        }
        else
        {
            existingJson = await shopSettingsRepository.GetAiSettingsJsonAsync(request.ShopId, cancellationToken);
        }

        var (mergedJson, migratedProviders, hasChanges) =
            AiSettingsJsonSecretHelper.MergeLegacyKeysIdempotently(existingJson, legacyObj);

        if (hasChanges)
        {
            if (!string.IsNullOrWhiteSpace(request.UserId) && !request.IsApiClient)
            {
                await userAiSettingsRepository.SaveUserAiSettingsJsonAsync(request.UserId.Trim(), mergedJson, cancellationToken);
            }
            else
            {
                await shopSettingsRepository.SaveAiSettingsJsonAsync(request.ShopId, mergedJson, cancellationToken);
            }
        }

        var summary = AiSettingsJsonSecretHelper.BuildSummary(mergedJson);
        var result = new MigrateUserAiKeysResultDto(
            Migrated: hasChanges,
            MigratedProviders: migratedProviders,
            Summary: summary);

        return ServiceResponse.CreateSuccess("AI anahtarları güvenli şekilde sunucuya aktarıldı.", result);
    }
}

internal static class AiSettingsJsonSecretHelper
{
    private static readonly (string CamelKey, string PascalKey, string SummaryKey, string ProviderLabel)[] SecretKeyDescriptors =
    [
        ("geminiApiKey", "GeminiApiKey", "gemini", AiProviderNames.Gemini),
        ("openAiApiKey", "OpenAiApiKey", "openAi", AiProviderNames.OpenAI),
        ("claudeApiKey", "ClaudeApiKey", "claude", AiProviderNames.Claude),
        ("deepSeekApiKey", "DeepSeekApiKey", "deepSeek", AiProviderNames.DeepSeek),
        ("evrenApiKey", "EvrenApiKey", "evren", AiProviderNames.Evren),
        ("grokApiKey", "GrokApiKey", "grok", AiProviderNames.Grok),
        ("photoRoomApiKey", "PhotoRoomApiKey", "photoRoom", "PhotoRoom"),
        ("bflApiKey", "BflApiKey", "bfl", "Bfl"),
        ("ideogramApiKey", "IdeogramApiKey", "ideogram", "Ideogram"),
        ("openAiAdminApiKey", "OpenAiAdminApiKey", "openAiAdmin", "OpenAiAdmin"),
        ("platformToken", "PlatformToken", "platformToken", "Platform")
    ];

    private static readonly (string CamelKey, string PascalKey)[] NonSecretPreferenceKeys =
    [
        ("provider", "Provider"),
        ("geminiModel", "GeminiModel"),
        ("geminiImageModel", "GeminiImageModel"),
        ("openAiModel", "OpenAiModel"),
        ("openAiImageModel", "OpenAiImageModel"),
        ("claudeModel", "ClaudeModel"),
        ("deepSeekModel", "DeepSeekModel"),
        ("evrenModel", "EvrenModel"),
        ("grokModel", "GrokModel"),
        ("customModel", "CustomModel"),
        ("allowSilentOfflineFallback", "AllowSilentOfflineFallback"),
        ("strictNeverOffline", "StrictNeverOffline")
    ];

    public static string MergePreservingExistingKeys(string? existingJson, JsonObject incomingObj)
    {
        var clearKeys = ExtractClearKeys(incomingObj);
        incomingObj.Remove("clearKeys");
        incomingObj.Remove("ClearKeys");

        var existingObj = TryParseObject(existingJson);

        foreach (var (camelKey, pascalKey, _, _) in SecretKeyDescriptors)
        {
            bool explicitlyCleared = clearKeys.Contains(camelKey) || clearKeys.Contains(pascalKey);
            if (explicitlyCleared)
            {
                WriteKeyPreservingCase(incomingObj, camelKey, pascalKey, string.Empty);
                continue;
            }

            string? existingVal = existingObj is not null ? ReadString(existingObj, camelKey, pascalKey) : null;
            string? incomingVal = ReadString(incomingObj, camelKey, pascalKey);

            if (!string.IsNullOrWhiteSpace(existingVal) &&
                (string.IsNullOrWhiteSpace(incomingVal) || IsMaskedKey(incomingVal, existingVal)))
            {
                WriteKeyPreservingCase(incomingObj, camelKey, pascalKey, existingVal.Trim());
            }
            else if (!string.IsNullOrWhiteSpace(incomingVal))
            {
                WriteKeyPreservingCase(incomingObj, camelKey, pascalKey, incomingVal.Trim());
            }
        }

        return incomingObj.ToJsonString();
    }

    public static (string MergedJson, IReadOnlyList<string> MigratedProviders, bool HasChanges)
        MergeLegacyKeysIdempotently(string? existingJson, JsonObject legacyObj)
    {
        var existingObj = TryParseObject(existingJson);
        bool hadExistingRecord = existingObj is not null;
        var targetObj = existingObj is not null
            ? (JsonObject)existingObj.DeepClone()
            : new JsonObject();

        var migratedProviders = new List<string>();
        bool hasChanges = !hadExistingRecord;

        foreach (var (camelKey, pascalKey, _, providerLabel) in SecretKeyDescriptors)
        {
            var existingVal = ReadString(targetObj, camelKey, pascalKey);
            if (!string.IsNullOrWhiteSpace(existingVal) && !IsMaskedKey(existingVal))
            {
                // Server already has a valid non-empty key; never overwrite
                continue;
            }

            var legacyVal = ReadString(legacyObj, camelKey, pascalKey);
            if (!string.IsNullOrWhiteSpace(legacyVal) && !IsMaskedKey(legacyVal))
            {
                WriteKeyPreservingCase(targetObj, camelKey, pascalKey, legacyVal.Trim());
                if (!migratedProviders.Contains(providerLabel, StringComparer.OrdinalIgnoreCase))
                {
                    migratedProviders.Add(providerLabel);
                }
                hasChanges = true;
            }
        }

        foreach (var (camelKey, pascalKey) in NonSecretPreferenceKeys)
        {
            if (TryGetNode(targetObj, camelKey, pascalKey, out var existingNode) && existingNode is not null)
            {
                var existingStr = existingNode.GetValueKind() == JsonValueKind.String ? existingNode.GetValue<string>() : null;
                if (existingNode.GetValueKind() != JsonValueKind.String || !string.IsNullOrWhiteSpace(existingStr))
                {
                    continue;
                }
            }

            if (TryGetNode(legacyObj, camelKey, pascalKey, out var legacyNode) && legacyNode is not null)
            {
                targetObj[camelKey] = legacyNode.DeepClone();
                hasChanges = true;
            }
        }

        return (targetObj.ToJsonString(), migratedProviders, hasChanges);
    }

    public static AiSettingsSummaryDto BuildSummary(string? json)
    {
        bool exists = !string.IsNullOrWhiteSpace(json);
        var routing = AiRoutingSettings.FromJson(json);
        var rootObj = TryParseObject(json);

        var geminiImageModel = (rootObj is not null ? ReadString(rootObj, "geminiImageModel", "GeminiImageModel") : null)
            ?? "gemini-2.5-flash-image";
        var openAiImageModel = (rootObj is not null ? ReadString(rootObj, "openAiImageModel", "OpenAiImageModel") : null)
            ?? "gpt-image-2.5-flare";

        var keyStatus = new Dictionary<string, AiKeyStatusDto>(StringComparer.Ordinal);
        foreach (var (camelKey, pascalKey, summaryKey, _) in SecretKeyDescriptors)
        {
            if (summaryKey == "platformToken")
                continue;

            var raw = rootObj is not null ? ReadString(rootObj, camelKey, pascalKey) : null;
            bool hasKey = !string.IsNullOrWhiteSpace(raw) && !IsMaskedKey(raw);
            string masked = hasKey ? AiPriceCalculator.MaskApiKey(raw) : string.Empty;
            keyStatus[summaryKey] = new AiKeyStatusDto(hasKey, masked);
        }

        return new AiSettingsSummaryDto(
            Exists: exists,
            Provider: routing.Provider,
            GeminiModel: routing.GeminiModel,
            GeminiImageModel: geminiImageModel,
            OpenAiModel: routing.OpenAiModel,
            OpenAiImageModel: openAiImageModel,
            ClaudeModel: routing.ClaudeModel,
            DeepSeekModel: routing.DeepSeekModel,
            EvrenModel: routing.EvrenModel,
            GrokModel: routing.GrokModel,
            CustomModel: routing.CustomModel,
            AllowSilentOfflineFallback: routing.AllowSilentOfflineFallback,
            StrictNeverOffline: routing.StrictNeverOffline,
            KeyStatus: keyStatus);
    }

    public static bool IsMaskedKey(string? value, string? existingValue = null)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        if (trimmed.Equals("Tanımlanmadı", StringComparison.OrdinalIgnoreCase))
            return true;

        if (trimmed.Contains("...", StringComparison.Ordinal))
            return true;

        if (trimmed.All(c => c == '*'))
            return true;

        if (!string.IsNullOrWhiteSpace(existingValue) &&
            string.Equals(trimmed, AiPriceCalculator.MaskApiKey(existingValue), StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static HashSet<string> ExtractClearKeys(JsonObject incomingObj)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var arr = (incomingObj["clearKeys"] ?? incomingObj["ClearKeys"]) as JsonArray;
        if (arr is null)
            return set;

        foreach (var item in arr)
        {
            if (item is JsonValue val && val.TryGetValue<string>(out var keyName) && !string.IsNullOrWhiteSpace(keyName))
            {
                set.Add(keyName.Trim());
            }
        }

        return set;
    }

    private static JsonObject? TryParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadString(JsonObject obj, string camelKey, string pascalKey)
    {
        if (obj.TryGetPropertyValue(camelKey, out var node) && node is JsonValue val && val.TryGetValue<string>(out var str))
            return str;
        if (obj.TryGetPropertyValue(pascalKey, out var node2) && node2 is JsonValue val2 && val2.TryGetValue<string>(out var str2))
            return str2;
        return null;
    }

    private static bool TryGetNode(JsonObject obj, string camelKey, string pascalKey, out JsonNode? node)
    {
        if (obj.TryGetPropertyValue(camelKey, out node))
            return true;
        if (obj.TryGetPropertyValue(pascalKey, out node))
            return true;
        node = null;
        return false;
    }

    private static void WriteKeyPreservingCase(JsonObject obj, string camelKey, string pascalKey, string value)
    {
        if (obj.ContainsKey(pascalKey) && !obj.ContainsKey(camelKey))
        {
            obj[pascalKey] = value;
        }
        else
        {
            obj[camelKey] = value;
        }
    }
}
