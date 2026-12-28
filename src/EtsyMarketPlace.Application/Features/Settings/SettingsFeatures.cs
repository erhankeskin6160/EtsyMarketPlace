namespace EtsyMarketPlace.Application.Features.Settings;

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ShopPerformance;
using MediatR;

// 1. AI Settings (Kullanıcı Bazlı İzolasyon — PostgreSQL user_ai_settings)
public sealed record GetAiSettingsRequest(
    string ShopId,
    string? UserId = null,
    bool IsApiClient = false) : IRequest<ServiceResponse>;

public sealed class GetAiSettingsHandler(
    IUserAiSettingsRepository userAiSettingsRepository,
    IShopSettingsRepository shopSettingsRepository)
    : IRequestHandler<GetAiSettingsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetAiSettingsRequest request, CancellationToken cancellationToken)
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

        var data = string.IsNullOrWhiteSpace(json)
            ? new { exists = false, settingsJson = "{}" }
            : new { exists = true, settingsJson = json };
        return ServiceResponse.CreateSuccess("AI ayarları başarıyla getirildi.", data);
    }
}

public sealed record SaveAiSettingsCommandRequest(
    string ShopId,
    string SettingsJson,
    string? UserId = null,
    bool IsApiClient = false) : IRequest<ServiceResponse>;

public sealed class SaveAiSettingsHandler(
    IUserAiSettingsRepository userAiSettingsRepository,
    IShopSettingsRepository shopSettingsRepository)
    : IRequestHandler<SaveAiSettingsCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveAiSettingsCommandRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SettingsJson))
            return ServiceResponse.CreateError("Ayarlar boş olamaz.", HttpStatusCode.BadRequest);

        JsonObject? incomingObj;
        try
        {
            incomingObj = JsonNode.Parse(request.SettingsJson) as JsonObject;
        }
        catch
        {
            incomingObj = null;
        }

        if (incomingObj is null)
            return ServiceResponse.CreateError("Geçersiz AI ayarları JSON formatı.", HttpStatusCode.BadRequest);

        if (!string.IsNullOrWhiteSpace(request.UserId) && !request.IsApiClient)
        {
            var userId = request.UserId.Trim();
            var existingJson = await userAiSettingsRepository.GetUserAiSettingsJsonAsync(userId, cancellationToken);
            var mergedJson = AiSettingsJsonSecretHelper.MergePreservingExistingKeys(existingJson, incomingObj);
            await userAiSettingsRepository.SaveUserAiSettingsJsonAsync(userId, mergedJson, cancellationToken);
        }
        else if (request.IsApiClient)
        {
            var existingJson = await shopSettingsRepository.GetAiSettingsJsonAsync(request.ShopId, cancellationToken);
            var mergedJson = AiSettingsJsonSecretHelper.MergePreservingExistingKeys(existingJson, incomingObj);
            await shopSettingsRepository.SaveAiSettingsJsonAsync(request.ShopId, mergedJson, cancellationToken);
        }
        else
        {
            return ServiceResponse.CreateError("AI ayarlarını kaydetmek için geçerli kullanıcı oturumu gereklidir.", HttpStatusCode.Unauthorized);
        }

        return ServiceResponse.CreateSuccess("AI ayarları ve API anahtarları kullanıcı hesabınıza şifreli olarak kaydedildi!", new { success = true });
    }
}

// 2. Etsy Credentials
public sealed record GetEtsyCredentialsRequest(string ShopId, string DefaultApiKey, string DefaultSecret, string DefaultRedirect) : IRequest<ServiceResponse>;

public sealed class GetEtsyCredentialsHandler(IShopSettingsRepository repository)
    : IRequestHandler<GetEtsyCredentialsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetEtsyCredentialsRequest request, CancellationToken cancellationToken)
    {
        var creds = await repository.GetEtsyAppCredentialsAsync(request.ShopId, cancellationToken);
        if (creds is not null)
            return ServiceResponse.CreateSuccess("Etsy kimlik bilgileri getirildi.", creds);

        static string Mask(string s) => string.IsNullOrWhiteSpace(s) ? "" : (s.Length <= 8 ? "****" : $"{s[..4]}...{s[^4..]}");
        var fallback = new EtsyAppCredentialsRecord(
            request.ShopId,
            Mask(request.DefaultApiKey),
            Mask(request.DefaultSecret),
            request.DefaultRedirect,
            DateTimeOffset.UtcNow);

        return ServiceResponse.CreateSuccess("Etsy kimlik bilgileri (varsayılan) getirildi.", fallback);
    }
}

public sealed record SaveEtsyCredentialsCommandRequest(SaveEtsyAppCredentialsRequest Request) : IRequest<ServiceResponse>;

public sealed class SaveEtsyCredentialsHandler(IShopSettingsRepository repository)
    : IRequestHandler<SaveEtsyCredentialsCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveEtsyCredentialsCommandRequest request, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveEtsyAppCredentialsAsync(request.Request, cancellationToken);
        return ServiceResponse.CreateSuccess("Etsy kimlik bilgileri başarıyla kaydedildi.", saved);
    }
}

// 3. Telegram Settings
public sealed record GetTelegramSettingsRequest(string ShopId) : IRequest<ServiceResponse>;

public sealed class GetTelegramSettingsHandler(IShopSettingsRepository repository)
    : IRequestHandler<GetTelegramSettingsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetTelegramSettingsRequest request, CancellationToken cancellationToken)
    {
        var settings = await repository.GetTelegramSettingsAsync(request.ShopId, cancellationToken);
        var data = settings ?? new TelegramShopSettings(request.ShopId, "", "", false, true, true, true, DateTimeOffset.UtcNow);
        return ServiceResponse.CreateSuccess("Telegram bildirim ayarları getirildi.", data);
    }
}

public sealed record SaveTelegramSettingsCommandRequest(SaveTelegramSettingsRequest Request) : IRequest<ServiceResponse>;

public sealed class SaveTelegramSettingsHandler(IShopSettingsRepository repository)
    : IRequestHandler<SaveTelegramSettingsCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveTelegramSettingsCommandRequest request, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveTelegramSettingsAsync(request.Request, cancellationToken);
        return ServiceResponse.CreateSuccess("Telegram bildirim ayarları başarıyla kaydedildi.", saved);
    }
}

// 4. Persisted Carrier Sessions (Veritabanında saklanan oturum kayıtları)
public sealed record GetPersistedCarrierSessionsRequest(string ShopId) : IRequest<ServiceResponse>;

public sealed class GetPersistedCarrierSessionsHandler(IShopSettingsRepository repository)
    : IRequestHandler<GetPersistedCarrierSessionsRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetPersistedCarrierSessionsRequest request, CancellationToken cancellationToken)
    {
        var sessions = await repository.GetCarrierSessionsAsync(request.ShopId, cancellationToken);
        return ServiceResponse.CreateSuccess("Kargo taşıyıcı oturumları getirildi.", sessions);
    }
}

public sealed record SaveCarrierSessionCommandRequest(SaveCarrierSessionRequest Request) : IRequest<ServiceResponse>;

public sealed class SaveCarrierSessionHandler(IShopSettingsRepository repository)
    : IRequestHandler<SaveCarrierSessionCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveCarrierSessionCommandRequest request, CancellationToken cancellationToken)
    {
        var saved = await repository.SaveCarrierSessionAsync(request.Request, cancellationToken);
        return ServiceResponse.CreateSuccess("Kargo taşıyıcı oturumu başarıyla kaydedildi.", saved);
    }
}

// 5. Shop Performance History
public sealed record GetShopPerformanceHistoryRequest(long ShopId) : IRequest<ServiceResponse>;

public sealed class GetShopPerformanceHistoryHandler(IShopPerformanceHistoryRepository repository)
    : IRequestHandler<GetShopPerformanceHistoryRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetShopPerformanceHistoryRequest request, CancellationToken cancellationToken)
    {
        var history = await repository.GetByShopAsync(request.ShopId, cancellationToken);
        return ServiceResponse.CreateSuccess("Mağaza performans geçmişi getirildi.", history);
    }
}
