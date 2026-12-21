namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Logistics.Navlungo;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Shipping;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Resmî Navlungo Store API (OAuth2 Authorization Code + PKCE + Mağaza / Gönderi / ETGB / İptal)
/// Thin Controller: Tüm iş mantığı MediatR handler'larına delege edilir.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/etsy/shipping/navlungo")]
[Route("api/etsy/shipping/navlungo")]
public sealed class NavlungoOAuthController : BaseApiController
{
    private readonly IMediator _mediator;

    public NavlungoOAuthController(IMediator mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    [HttpGet("status")]
    [EndpointSummary("Kullanıcının Resmî Navlungo Store API Bağlantı ve Mağaza Durumunu Getir")]
    public async Task<IActionResult> GetStatus(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoConnectionStatusQuery(ResolveRequestOrigin()), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("oauth/connect-url")]
    [EndpointSummary("Tek Tıkla 'Navlungo ile Bağlan' için OAuth2 + PKCE Yetkilendirme URL'i Üret")]
    public async Task<IActionResult> GetConnectUrl(
        [FromQuery] string? returnUrl = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(
            new GetNavlungoOAuthConnectUrlQuery(returnUrl, ResolveRequestOrigin()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    /// <summary>
    /// Navlungo yetkilendirme sunucusunun tarayıcıyı geri yönlendirdiği kayıtlı callback uç noktası.
    /// CSRF koruması tek kullanımlık sunucu-taraflı state ile sağlanır; başarılı olduğunda SPA'ya 302 döner.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("/api/navlungo/oauth/callback")]
    [HttpGet("/api/v{version:apiVersion}/navlungo/oauth/callback")]
    [EndpointSummary("Navlungo OAuth2 Callback (Tarayıcı Dönüşü → Token Takası → SPA Yönlendirme)")]
    public async Task<IActionResult> HandleOAuthCallback(
        [FromQuery] string? code = null,
        [FromQuery] string? state = null,
        [FromQuery] string? error = null,
        [FromQuery(Name = "error_description")] string? errorDescription = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            string reason = !string.IsNullOrWhiteSpace(errorDescription) ? errorDescription : error;
            return Redirect($"/orders?navlungo_oauth=error&reason={Uri.EscapeDataString(reason)}");
        }

        var response = await _mediator.Send(
            new CompleteNavlungoOAuthCallbackCommand(code ?? string.Empty, state ?? string.Empty, ResolveRequestOrigin()),
            cancellationToken);

        var cbResult = response.Data as NavlungoOAuthCallbackResult;
        string targetPath = !string.IsNullOrWhiteSpace(cbResult?.FrontendReturnUrl)
            ? cbResult!.FrontendReturnUrl
            : "/orders";
        string sep = targetPath.Contains('?') ? "&" : "?";

        if (response.Success && cbResult != null && cbResult.Success)
        {
            bool needsStore = string.Equals(cbResult.ConnectionStatus, NavlungoConnectionStatuses.NeedsStoreSetup, StringComparison.OrdinalIgnoreCase);
            return Redirect($"{targetPath}{sep}navlungo_oauth=connected&needs_store={(needsStore ? "1" : "0")}");
        }

        string errMsg = cbResult?.ErrorMessage ?? response.Message ?? "Navlungo bağlantısı tamamlanamadı.";
        return Redirect($"{targetPath}{sep}navlungo_oauth=error&reason={Uri.EscapeDataString(errMsg)}");
    }

    [HttpPost("oauth/exchange-code")]
    [EndpointSummary("SPA / Masaüstü İçin Alternatif Navlungo OAuth2 Kod Takası")]
    public async Task<IActionResult> ExchangeCode(
        [FromBody] NavlungoExchangeCodeApiRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
            return BadRequest(new { success = false, message = "Geçersiz istek gövdesi." });

        var response = await _mediator.Send(
            new CompleteNavlungoOAuthCallbackCommand(request.Code, request.State, ResolveRequestOrigin()),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("refresh")]
    [EndpointSummary("Navlungo Access Token'ı Refresh Token ile Manuel Yenile")]
    public async Task<IActionResult> RefreshToken(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new RefreshNavlungoOAuthTokenCommand(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("disconnect")]
    [EndpointSummary("Navlungo Store API Bağlantısını Kaldır")]
    public async Task<IActionResult> Disconnect(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new DisconnectNavlungoCommand(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("stores")]
    [EndpointSummary("Kullanıcının Navlungo Mağazalarını Listele")]
    public async Task<IActionResult> GetStores(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoStoresQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("stores")]
    [EndpointSummary("Navlungo'da Yeni Gönderici Mağaza ve Adres Kaydı Oluştur")]
    public async Task<IActionResult> CreateStore(
        [FromBody] CreateNavlungoStoreCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command is null)
            return BadRequest(new { success = false, message = "Mağaza oluşturma bilgileri boş olamaz." });

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("stores/select")]
    [EndpointSummary("Aktif Kullanılacak Navlungo Mağazasını Seç")]
    public async Task<IActionResult> SelectStore(
        [FromBody] SelectNavlungoStoreCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command is null)
            return BadRequest(new { success = false, message = "Mağaza seçim bilgisi boş olamaz." });

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("stores/ioss")]
    [EndpointSummary("Aktif Navlungo Mağazasına AB IOSS Numarası Tanımla veya Kaldır")]
    public async Task<IActionResult> SyncStoreIoss(
        [FromBody] SyncNavlungoStoreIossCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command is null)
            return BadRequest(new { success = false, message = "IOSS isteği boş olamaz." });

        var response = await _mediator.Send(command, cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shipments/{shipmentId:guid}/void")]
    [EndpointSummary("Henüz Depoya Ulaşmamış Navlungo Gönderisini İptal Et")]
    public async Task<IActionResult> VoidShipment(Guid shipmentId, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new VoidNavlungoShipmentCommand(shipmentId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("shipments/{shipmentId:guid}/etgb")]
    [EndpointSummary("Navlungo Gönderisi İçin ETGB PDF İndirme Bağlantısını Al")]
    public async Task<IActionResult> GetEtgbDownloadUrl(Guid shipmentId, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoEtgbUrlQuery(shipmentId), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("shipments/{shipmentReference}/detail")]
    [EndpointSummary("Navlungo Gönderi Detayını ve Depo Ölçüm Bilgilerini Getir")]
    public async Task<IActionResult> GetShipmentDetail(string shipmentReference, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoShipmentDetailQuery(shipmentReference), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("admin/config")]
    [EndpointSummary("Admin: Resmî Navlungo Store API Uygulama Yapılandırmasını (Maskeli) Görüntüle")]
    public async Task<IActionResult> GetAdminAppConfig(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoAdminAppConfigQuery(ResolveRequestOrigin()), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("admin/config")]
    [EndpointSummary("Admin: Resmî Navlungo Store API ClientId / ClientSecret / QA-Prod Ayarlarını Kaydet")]
    public async Task<IActionResult> SaveAdminAppConfig(
        [FromBody] SaveNavlungoAdminAppConfigDto request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
            return BadRequest(new { success = false, message = "Yapılandırma gövdesi boş olamaz." });

        var response = await _mediator.Send(new SaveNavlungoAdminAppConfigCommand(request, ResolveRequestOrigin()), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    // ── Resmî Navlungo Shipping API v1 (client_credentials — Client ID + Client Secret) ──
    [HttpGet("shipping-api/config")]
    [EndpointSummary("Kullanıcının Resmî Navlungo Shipping API (Client ID / Secret + Gönderici Adresi) Durumunu Getir")]
    public async Task<IActionResult> GetShippingApiConfig(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoShippingConfigQuery(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shipping-api/test")]
    [EndpointSummary("Navlungo Shipping API Client ID + Client Secret Bağlantısını Canlı Test Et")]
    public async Task<IActionResult> TestShippingApiCredentials(
        [FromBody] NavlungoTestShippingApiRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
            return BadRequest(new { success = false, message = "Test isteği boş olamaz." });

        var response = await _mediator.Send(
            new TestNavlungoShippingCredentialsCommand(request.Environment, request.ClientId, request.ClientSecret),
            cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPut("shipping-api/config")]
    [EndpointSummary("Navlungo Shipping API Client ID + Client Secret + Gönderici Adresini Şifreli Kaydet")]
    public async Task<IActionResult> SaveShippingApiConfig(
        [FromBody] SaveNavlungoShippingConfigDto request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
            return BadRequest(new { success = false, message = "Yapılandırma gövdesi boş olamaz." });

        var response = await _mediator.Send(new SaveNavlungoShippingConfigCommand(request), cancellationToken);
        return response.Success ? Ok(new { success = true, message = response.Message, data = response.Data }) : StatusCode(response.StatusCode, response);
    }

    [HttpDelete("shipping-api/config")]
    [EndpointSummary("Navlungo Shipping API Kimlik Bilgilerini Kaldır")]
    public async Task<IActionResult> DeleteShippingApiConfig(CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new DeleteNavlungoShippingConfigCommand(), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("shipping-api/shipments/{reference:long}")]
    [EndpointSummary("Navlungo Shipping API Gönderi Detayını Getir")]
    public async Task<IActionResult> GetShippingApiShipment(long reference, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoShippingShipmentDetailQuery(reference), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("shipping-api/shipments/{reference:long}/tracking")]
    [EndpointSummary("Navlungo Shipping API Gönderi Takip Hareketlerini Getir")]
    public async Task<IActionResult> GetShippingApiTracking(long reference, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoShippingTrackingQuery(reference), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shipping-api/shipments/{reference:long}/documents")]
    [EndpointSummary("Navlungo Shipping API Belge Kaydı Oluştur ve Yükleme URL'lerini Al")]
    public async Task<IActionResult> UploadShippingApiDocuments(
        long reference,
        [FromBody] NavlungoShippingUploadDocumentsRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
            return BadRequest(new { success = false, message = "Belge isteği boş olamaz." });

        var response = await _mediator.Send(new UploadNavlungoShippingDocumentsCommand(reference, request), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpGet("shipping-api/shipments/{reference:long}/etgb/download-url")]
    [EndpointSummary("Navlungo Shipping API ETGB Numarası ve İndirme URL'ini Getir")]
    public async Task<IActionResult> GetShippingApiEtgbUrl(long reference, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new GetNavlungoShippingEtgbUrlQuery(reference), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    [HttpPost("shipping-api/shipments/{reference:long}/void")]
    [EndpointSummary("Navlungo Shipping API Gönderisini İptal Et")]
    public async Task<IActionResult> VoidShippingApiShipment(long reference, CancellationToken cancellationToken = default)
    {
        var response = await _mediator.Send(new VoidNavlungoShippingShipmentCommand(reference), cancellationToken);
        return response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);
    }

    private string ResolveRequestOrigin()
    {
        if (Request?.Host.HasValue == true)
        {
            return $"{Request.Scheme}://{Request.Host.Value}";
        }
        return string.Empty;
    }
}

public sealed record NavlungoExchangeCodeApiRequest(string Code, string State);
public sealed record NavlungoTestShippingApiRequest(string Environment, string? ClientId, string? ClientSecret);
