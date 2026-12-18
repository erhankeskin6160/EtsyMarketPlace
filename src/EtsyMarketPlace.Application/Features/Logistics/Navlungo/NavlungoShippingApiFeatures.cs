namespace EtsyMarketPlace.Application.Features.Logistics.Navlungo;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using MediatR;

// 1. Get User's Shipping API Config (Masked)
public sealed record GetNavlungoShippingConfigQuery() : IRequest<ServiceResponse>;

public sealed class GetNavlungoShippingConfigHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingCredentialRepository repository)
    : IRequestHandler<GetNavlungoShippingConfigQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoShippingConfigQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var state = await repository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        var env = state?.Environment ?? NavlungoEnvironment.Qa;

        var dto = new NavlungoShippingConfigViewDto(
            Environment: NavlungoEnvironmentHelper.ToStorageString(env),
            ClientId: state?.ClientId ?? string.Empty,
            HasClientSecret: !string.IsNullOrWhiteSpace(state?.ClientSecret),
            ClientSecretMask: MaskSecret(state?.ClientSecret),
            IsConfigured: state?.HasCredentials == true,
            IsVerified: state?.IsVerified == true,
            HasCompleteSenderAddress: state?.HasCompleteSenderAddress == true,
            SenderAddress: state?.SenderAddress,
            LastTestedAtUtc: state?.LastTestedAtUtc,
            LastError: state?.LastError,
            UpdatedAtUtc: state?.UpdatedAtUtc,
            IdentityTokenUrl: NavlungoShippingApiEndpoints.GetIdentityTokenUrl(env),
            ApiBaseUrl: NavlungoShippingApiEndpoints.GetApiBaseUrl(env));

        return ServiceResponse.CreateSuccess("Navlungo Shipping API ayarları getirildi.", dto);
    }

    internal static string MaskSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return string.Empty;
        string s = secret.Trim();
        return s.Length <= 8 ? "****" : $"{s[..4]}...{s[^4..]}";
    }
}

// 2. Test Shipping API Credentials (client_credentials against identity[-qa].navlungo.com/connect/token)
public sealed record TestNavlungoShippingCredentialsCommand(
    string Environment,
    string? ClientId,
    string? ClientSecret) : IRequest<ServiceResponse>;

public sealed class TestNavlungoShippingCredentialsHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingCredentialRepository repository,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<TestNavlungoShippingCredentialsCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(TestNavlungoShippingCredentialsCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        var existing = await repository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        var env = NavlungoEnvironmentHelper.Parse(request.Environment);
        bool hasNewSecret = !string.IsNullOrWhiteSpace(request.ClientSecret) && !request.ClientSecret.Contains("...");
        string clientId = !string.IsNullOrWhiteSpace(request.ClientId) ? request.ClientId.Trim() : (existing?.ClientId ?? string.Empty);

        bool matchesExisting = existing != null &&
                               string.Equals(existing.ClientId, clientId, StringComparison.Ordinal) &&
                               existing.Environment == env;

        if (!hasNewSecret && existing != null && !matchesExisting)
        {
            return ServiceResponse.CreateError(
                "Ortam veya Client ID değiştirdiğiniz için yeni Client Secret girmeniz gerekir.",
                HttpStatusCode.BadRequest);
        }

        string clientSecret = hasNewSecret
            ? request.ClientSecret!.Trim()
            : (existing?.ClientSecret ?? string.Empty);

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return ServiceResponse.CreateError("Client ID ve Client Secret zorunludur.", HttpStatusCode.BadRequest);

        var tokenRes = await apiClient.RequestClientCredentialsTokenAsync(env, clientId, clientSecret, null, cancellationToken);
        var now = DateTime.UtcNow;

        if (matchesExisting && !hasNewSecret && existing != null)
        {
            await repository.SaveAsync(new NavlungoShippingCredentialsState
            {
                UserId = existing.UserId,
                Environment = existing.Environment,
                ClientId = existing.ClientId,
                ClientSecret = existing.ClientSecret,
                SenderAddress = existing.SenderAddress,
                IsVerified = tokenRes.IsSuccess && tokenRes.Data != null,
                LastTestedAtUtc = now,
                LastError = tokenRes.IsSuccess ? null : tokenRes.ErrorMessage,
                UpdatedAtUtc = now
            }, cancellationToken);
        }

        if (tokenRes.IsSuccess && tokenRes.Data != null)
        {
            return ServiceResponse.CreateSuccess(
                $"Navlungo Shipping API ({NavlungoEnvironmentHelper.ToStorageString(env)}) bağlantısı doğrulandı!",
                new NavlungoShippingTestResultDto(
                    true,
                    NavlungoEnvironmentHelper.ToStorageString(env),
                    $"Başarılı! Erişim anahtarı üretildi (geçerlilik: {tokenRes.Data.ExpiresInSeconds / 60} dk).",
                    NavlungoShippingApiEndpoints.DefaultScope,
                    tokenRes.Data.ExpiresInSeconds));
        }

        return ServiceResponse.CreateError(
            tokenRes.ErrorMessage,
            HttpStatusCode.BadRequest);
    }
}

// 3. Save Shipping API Credentials + Sender Address (Encrypted)
public sealed record SaveNavlungoShippingConfigCommand(SaveNavlungoShippingConfigDto Config) : IRequest<ServiceResponse>;

public sealed class SaveNavlungoShippingConfigHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingCredentialRepository repository,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<SaveNavlungoShippingConfigCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(SaveNavlungoShippingConfigCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        if (request.Config is null || string.IsNullOrWhiteSpace(request.Config.ClientId))
            return ServiceResponse.CreateError("Navlungo API Kimliği (Client ID) zorunludur.", HttpStatusCode.BadRequest);

        var existing = await repository.GetByUserIdAsync(currentUser.UserId, cancellationToken);
        var env = NavlungoEnvironmentHelper.Parse(request.Config.Environment);
        bool hasNewSecret = !string.IsNullOrWhiteSpace(request.Config.ClientSecret) && !request.Config.ClientSecret.Contains("...");
        string clientId = request.Config.ClientId.Trim();

        bool matchesExisting = existing != null &&
                               string.Equals(existing.ClientId, clientId, StringComparison.Ordinal) &&
                               existing.Environment == env;

        if (!hasNewSecret && existing != null && !matchesExisting)
        {
            return ServiceResponse.CreateError(
                "Ortam veya Client ID değiştirdiğiniz için yeni Client Secret girmeniz gerekir.",
                HttpStatusCode.BadRequest);
        }

        string clientSecret = hasNewSecret
            ? request.Config.ClientSecret!.Trim()
            : (existing?.ClientSecret ?? string.Empty);

        if (string.IsNullOrWhiteSpace(clientSecret))
            return ServiceResponse.CreateError("Navlungo API Anahtarı (Client Secret) zorunludur.", HttpStatusCode.BadRequest);

        bool verified = existing?.IsVerified == true && existing.ClientId == clientId && existing.Environment == env;
        DateTime? lastTested = existing?.LastTestedAtUtc;
        string? lastError = null;
        string saveMessage = "Navlungo Shipping API kimlik bilgileriniz şifreli olarak kaydedildi.";

        if (!request.Config.SkipLiveVerification)
        {
            var testRes = await apiClient.RequestClientCredentialsTokenAsync(env, clientId, clientSecret, null, cancellationToken);
            lastTested = DateTime.UtcNow;
            if (testRes.IsSuccess)
            {
                verified = true;
                lastError = null;
                saveMessage = $"Navlungo Shipping API ({NavlungoEnvironmentHelper.ToStorageString(env)}) doğrulandı ve şifreli olarak kaydedildi!";
            }
            else
            {
                verified = false;
                lastError = testRes.ErrorMessage;
                saveMessage = $"Anahtarlarınız şifreli kaydedildi ancak canlı doğrulama uyarısı alındı: {testRes.ErrorMessage}";
            }
        }

        var state = new NavlungoShippingCredentialsState
        {
            UserId = currentUser.UserId.Trim(),
            Environment = env,
            ClientId = clientId,
            ClientSecret = clientSecret,
            SenderAddress = request.Config.SenderAddress ?? existing?.SenderAddress,
            IsVerified = verified,
            LastTestedAtUtc = lastTested,
            LastError = lastError,
            UpdatedAtUtc = DateTime.UtcNow
        };

        await repository.SaveAsync(state, cancellationToken);

        var view = new NavlungoShippingConfigViewDto(
            Environment: NavlungoEnvironmentHelper.ToStorageString(env),
            ClientId: state.ClientId,
            HasClientSecret: true,
            ClientSecretMask: GetNavlungoShippingConfigHandler.MaskSecret(state.ClientSecret),
            IsConfigured: true,
            IsVerified: state.IsVerified,
            HasCompleteSenderAddress: state.HasCompleteSenderAddress,
            SenderAddress: state.SenderAddress,
            LastTestedAtUtc: state.LastTestedAtUtc,
            LastError: state.LastError,
            UpdatedAtUtc: state.UpdatedAtUtc,
            IdentityTokenUrl: NavlungoShippingApiEndpoints.GetIdentityTokenUrl(env),
            ApiBaseUrl: NavlungoShippingApiEndpoints.GetApiBaseUrl(env));

        return ServiceResponse.CreateSuccess(saveMessage, view);
    }
}

// 4. Delete / Disconnect Shipping API Credentials
public sealed record DeleteNavlungoShippingConfigCommand() : IRequest<ServiceResponse>;

public sealed class DeleteNavlungoShippingConfigHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingCredentialRepository repository)
    : IRequestHandler<DeleteNavlungoShippingConfigCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(DeleteNavlungoShippingConfigCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);

        await repository.DeleteAsync(currentUser.UserId, cancellationToken);
        return ServiceResponse.CreateSuccess("Navlungo Shipping API kimlik bilgileri kaldırıldı.", new { disconnected = true });
    }
}

// 5. Get Shipment Detail (GET api/shipping/v1/shipments?reference={reference})
public sealed record GetNavlungoShippingShipmentDetailQuery(long Reference) : IRequest<ServiceResponse>;

public sealed class GetNavlungoShippingShipmentDetailHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<GetNavlungoShippingShipmentDetailQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoShippingShipmentDetailQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);
        if (request.Reference <= 0)
            return ServiceResponse.CreateError("Geçerli bir Navlungo gönderi referansı (reference) zorunludur.", HttpStatusCode.BadRequest);

        var res = await apiClient.GetShipmentAsync(currentUser.UserId, request.Reference, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("Navlungo gönderi detayı getirildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, (HttpStatusCode)Math.Clamp(res.StatusCode, 400, 599));
    }
}

// 6. Get Shipment Tracking (GET api/shipping/v1/shipments/{reference}/tracking)
public sealed record GetNavlungoShippingTrackingQuery(long Reference) : IRequest<ServiceResponse>;

public sealed class GetNavlungoShippingTrackingHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<GetNavlungoShippingTrackingQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoShippingTrackingQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);
        if (request.Reference <= 0)
            return ServiceResponse.CreateError("Geçerli bir Navlungo gönderi referansı (reference) zorunludur.", HttpStatusCode.BadRequest);

        var res = await apiClient.GetTrackingAsync(currentUser.UserId, request.Reference, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("Navlungo gönderi takip hareketleri getirildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, (HttpStatusCode)Math.Clamp(res.StatusCode, 400, 599));
    }
}

// 7. Upload Documents (POST api/shipping/v1/shipments/{reference}/documents)
public sealed record UploadNavlungoShippingDocumentsCommand(
    long Reference,
    NavlungoShippingUploadDocumentsRequest Request) : IRequest<ServiceResponse>;

public sealed class UploadNavlungoShippingDocumentsHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<UploadNavlungoShippingDocumentsCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(UploadNavlungoShippingDocumentsCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);
        if (command.Reference <= 0)
            return ServiceResponse.CreateError("Geçerli bir Navlungo gönderi referansı (reference) zorunludur.", HttpStatusCode.BadRequest);

        var docs = command.Request?.Documents;
        if (docs is null || docs.Count == 0)
            return ServiceResponse.CreateError("En az 1 belge bilgisi gönderilmelidir.", HttpStatusCode.BadRequest);

        var seenFileNames = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in docs)
        {
            string fileName = doc.FileName?.Trim() ?? string.Empty;
            string docType = doc.Type?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255)
                return ServiceResponse.CreateError("Belge dosya adı zorunludur ve en fazla 255 karakter olabilir.", HttpStatusCode.BadRequest);
            if (!seenFileNames.Add(fileName))
                return ServiceResponse.CreateError($"Aynı dosya adı birden fazla kez gönderilemez: {fileName}", HttpStatusCode.BadRequest);
            if (string.IsNullOrWhiteSpace(docType))
                return ServiceResponse.CreateError($"Belge tipi zorunludur: {fileName}", HttpStatusCode.BadRequest);

            bool isEArchive = string.Equals(docType, "e-archive", StringComparison.OrdinalIgnoreCase);
            if (isEArchive)
            {
                if (doc.EArchiveInfo is null || string.IsNullOrWhiteSpace(doc.EArchiveInfo.Date) || (doc.EArchiveInfo.Number?.Trim().Length ?? 0) != 16)
                    return ServiceResponse.CreateError($"e-Arşiv belgesi için geçerli tarih ve 16 karakterli fatura numarası zorunludur: {fileName}", HttpStatusCode.BadRequest);
            }
            else if (doc.EArchiveInfo is not null)
            {
                return ServiceResponse.CreateError($"eArchiveInfo yalnızca 'e-archive' tipindeki belgelerde gönderilebilir: {fileName}", HttpStatusCode.BadRequest);
            }
        }

        var res = await apiClient.UploadDocumentsAsync(currentUser.UserId, command.Reference, command.Request!, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("Belge yükleme adresleri oluşturuldu (5 dk içinde PUT ile yükleyin).", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, (HttpStatusCode)Math.Clamp(res.StatusCode, 400, 599));
    }
}

// 8. Get ETGB Download URL (GET api/shipping/v1/shipments/{reference}/etgb/download-url)
public sealed record GetNavlungoShippingEtgbUrlQuery(long Reference) : IRequest<ServiceResponse>;

public sealed class GetNavlungoShippingEtgbUrlHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<GetNavlungoShippingEtgbUrlQuery, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(GetNavlungoShippingEtgbUrlQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);
        if (request.Reference <= 0)
            return ServiceResponse.CreateError("Geçerli bir Navlungo gönderi referansı (reference) zorunludur.", HttpStatusCode.BadRequest);

        var res = await apiClient.GetEtgbDownloadUrlAsync(currentUser.UserId, request.Reference, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("ETGB bilgisi getirildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, (HttpStatusCode)Math.Clamp(res.StatusCode, 400, 599));
    }
}

// 9. Void Shipment (POST api/shipping/v1/shipments/{reference}/void)
public sealed record VoidNavlungoShippingShipmentCommand(long Reference) : IRequest<ServiceResponse>;

public sealed class VoidNavlungoShippingShipmentHandler(
    ICurrentUserAccessor currentUser,
    INavlungoShippingApiClient apiClient)
    : IRequestHandler<VoidNavlungoShippingShipmentCommand, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(VoidNavlungoShippingShipmentCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            return ServiceResponse.CreateError("Bu işlem için giriş yapmış olmalısınız.", HttpStatusCode.Unauthorized);
        if (request.Reference <= 0)
            return ServiceResponse.CreateError("Geçerli bir Navlungo gönderi referansı (reference) zorunludur.", HttpStatusCode.BadRequest);

        var res = await apiClient.VoidShipmentAsync(currentUser.UserId, request.Reference, cancellationToken);
        return res.IsSuccess && res.Data != null
            ? ServiceResponse.CreateSuccess("Navlungo gönderisi iptal edildi.", res.Data)
            : ServiceResponse.CreateError(res.ErrorMessage, (HttpStatusCode)Math.Clamp(res.StatusCode, 400, 599));
    }
}
