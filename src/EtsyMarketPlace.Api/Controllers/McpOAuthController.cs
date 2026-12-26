namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Mcp.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[AllowAnonymous]
public sealed class McpOAuthController : ControllerBase
{
    private readonly IMcpOAuthService _oauthService;
    private readonly McpOAuthOptions _options;

    public McpOAuthController(IMcpOAuthService oauthService, McpOAuthOptions options)
    {
        _oauthService = oauthService ?? throw new ArgumentNullException(nameof(oauthService));
        _options = options ?? new McpOAuthOptions();
    }

    [HttpGet("/.well-known/oauth-protected-resource")]
    [HttpGet("/.well-known/oauth-protected-resource/api/v1/etsy/mcp")]
    [HttpGet("/.well-known/oauth-protected-resource/api/etsy/mcp")]
    [EndpointSummary("MCP OAuth 2.0 Protected Resource Metadata (RFC 9728)")]
    public IActionResult GetProtectedResourceMetadata()
    {
        var metadata = _oauthService.BuildProtectedResourceMetadata(ResolvePublicBaseUrl());
        return Ok(metadata);
    }

    [HttpGet("/.well-known/oauth-authorization-server")]
    [EndpointSummary("MCP OAuth 2.0 Authorization Server Metadata (RFC 8414)")]
    public IActionResult GetAuthorizationServerMetadata()
    {
        var metadata = _oauthService.BuildAuthorizationServerMetadata(ResolvePublicBaseUrl());
        return Ok(metadata);
    }

    [HttpGet("/oauth/authorize")]
    [EndpointSummary("Gemini MCP OAuth 2.0 Giriş ve Yetkilendirme Ekranı")]
    public IActionResult AuthorizePage(
        [FromQuery(Name = "response_type")] string? responseType,
        [FromQuery(Name = "client_id")] string? clientId,
        [FromQuery(Name = "redirect_uri")] string? redirectUri,
        [FromQuery(Name = "state")] string? state,
        [FromQuery(Name = "scope")] string? scope,
        [FromQuery(Name = "code_challenge")] string? codeChallenge,
        [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod)
    {
        var req = new McpOAuthAuthorizeRequest(
            responseType, clientId, redirectUri, state, scope, codeChallenge, codeChallengeMethod);

        var validation = _oauthService.ValidateAuthorizationRequest(req);
        if (!validation.IsValid)
        {
            return Content(RenderErrorPage(validation.ErrorDescription ?? "Geçersiz OAuth isteği."), "text/html; charset=utf-8");
        }

        return Content(RenderLoginPage(req, errorMessage: null), "text/html; charset=utf-8");
    }

    [HttpPost("/oauth/authorize")]
    [EndpointSummary("Gemini MCP OAuth 2.0 Kullanıcı Doğrulama ve Authorization Code Üretimi")]
    public async Task<IActionResult> AuthorizeSubmit(CancellationToken cancellationToken)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        var req = new McpOAuthAuthorizeRequest(
            form["response_type"].ToString(),
            form["client_id"].ToString(),
            form["redirect_uri"].ToString(),
            form["state"].ToString(),
            form["scope"].ToString(),
            form["code_challenge"].ToString(),
            form["code_challenge_method"].ToString());

        var username = form["username"].ToString();
        var password = form["password"].ToString();
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();

        var result = await _oauthService.AuthorizeWithCredentialsAsync(req, username, password, remoteIp, cancellationToken);
        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.RedirectUrl))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Content(RenderLoginPage(req, result.ErrorMessage ?? "Giriş başarısız."), "text/html; charset=utf-8");
        }

        return Redirect(result.RedirectUrl);
    }

    [HttpPost("/oauth/token")]
    [EndpointSummary("Gemini MCP OAuth 2.0 Token Değişimi (authorization_code / refresh_token)")]
    public async Task<IActionResult> ExchangeToken(CancellationToken cancellationToken)
    {
        string? grantType = null;
        string? code = null;
        string? redirectUri = null;
        string? clientId = null;
        string? clientSecret = null;
        string? codeVerifier = null;
        string? refreshToken = null;

        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync(cancellationToken);
            grantType = form["grant_type"].ToString();
            code = form["code"].ToString();
            redirectUri = form["redirect_uri"].ToString();
            clientId = form["client_id"].ToString();
            clientSecret = form["client_secret"].ToString();
            codeVerifier = form["code_verifier"].ToString();
            refreshToken = form["refresh_token"].ToString();
        }
        else if (Request.ContentType?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true)
        {
            var body = await Request.ReadFromJsonAsync<McpOAuthTokenRequest>(cancellationToken: cancellationToken);
            if (body is not null)
            {
                grantType = body.GrantType;
                code = body.Code;
                redirectUri = body.RedirectUri;
                clientId = body.ClientId;
                clientSecret = body.ClientSecret;
                codeVerifier = body.CodeVerifier;
                refreshToken = body.RefreshToken;
            }
        }

        // OAuth 2.0 client_secret_basic desteği (Authorization: Basic base64(client_id:client_secret))
        if (string.IsNullOrWhiteSpace(clientId) &&
            Request.Headers.TryGetValue("Authorization", out var authHeader) &&
            authHeader.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            var encoded = authHeader.ToString()["Basic ".Length..].Trim();
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                var sep = decoded.IndexOf(':');
                if (sep > 0)
                {
                    clientId = Uri.UnescapeDataString(decoded[..sep]);
                    clientSecret = Uri.UnescapeDataString(decoded[(sep + 1)..]);
                }
            }
            catch
            {
                // Geçersiz Basic header aşağıda 401 dönecektir.
            }
        }

        var tokenRequest = new McpOAuthTokenRequest(
            grantType, code, redirectUri, clientId, clientSecret, codeVerifier, refreshToken);

        var result = await _oauthService.ExchangeTokenAsync(tokenRequest, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        if (!result.Succeeded || result.Token is null)
        {
            return StatusCode(result.HttpStatusCode, new
            {
                error = result.ErrorCode ?? "invalid_request",
                error_description = result.ErrorDescription ?? "Token işlemi başarısız."
            });
        }

        return Ok(result.Token);
    }

    private string ResolvePublicBaseUrl()
    {
        if (!string.IsNullOrWhiteSpace(_options.PublicBaseUrl))
        {
            return _options.PublicBaseUrl.Trim().TrimEnd('/');
        }

        return $"{Request.Scheme}://{Request.Host}".TrimEnd('/');
    }

    private static string RenderLoginPage(McpOAuthAuthorizeRequest req, string? errorMessage)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        var errorBlock = string.IsNullOrWhiteSpace(errorMessage)
            ? string.Empty
            : $"<div class=\"err\">{H(errorMessage)}</div>";

        return $$"""
<!DOCTYPE html>
<html lang="tr">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>EtsyMarketPlace — Gemini MCP Yetkilendirme</title>
  <style>
    body { margin:0; font-family: system-ui, -apple-system, sans-serif; background:#0b1020; color:#e5e7eb; display:flex; min-height:100vh; align-items:center; justify-content:center; padding:16px; }
    .card { width:100%; max-width:420px; background:#141b31; border:1px solid #263154; border-radius:16px; padding:28px; box-shadow:0 20px 50px rgba(0,0,0,.45); }
    h1 { font-size:20px; margin:0 0 8px; }
    p { font-size:13px; color:#9ca3af; margin:0 0 18px; line-height:1.5; }
    label { display:block; font-size:13px; margin:12px 0 6px; color:#cbd5e1; }
    input[type=text], input[type=password] { width:100%; box-sizing:border-box; padding:11px 12px; border-radius:10px; border:1px solid #334168; background:#0d1428; color:#fff; font-size:14px; }
    button { width:100%; margin-top:20px; padding:12px; border:0; border-radius:10px; background:#4f46e5; color:#fff; font-weight:600; font-size:14px; cursor:pointer; }
    button:hover { background:#4338ca; }
    .err { background:rgba(239,68,68,.15); border:1px solid rgba(239,68,68,.5); color:#fecaca; padding:10px 12px; border-radius:10px; font-size:13px; margin-bottom:14px; }
    .scope { font-size:12px; color:#93c5fd; background:rgba(59,130,246,.12); padding:8px 10px; border-radius:8px; margin-top:10px; }
  </style>
</head>
<body>
  <div class="card">
    <h1>Gemini MCP Bağlantısını Onayla</h1>
    <p>EtsyMarketPlace hesabınızla giriş yaparak Gemini'nin mağaza verilerinizi (siparişler, finans özeti, ilanlar, kargo teklifleri) canlı sorgulamasına izin verin.</p>
    {{errorBlock}}
    <form method="post" action="/oauth/authorize">
      <input type="hidden" name="response_type" value="{{H(req.ResponseType)}}" />
      <input type="hidden" name="client_id" value="{{H(req.ClientId)}}" />
      <input type="hidden" name="redirect_uri" value="{{H(req.RedirectUri)}}" />
      <input type="hidden" name="state" value="{{H(req.State)}}" />
      <input type="hidden" name="scope" value="{{H(req.Scope)}}" />
      <input type="hidden" name="code_challenge" value="{{H(req.CodeChallenge)}}" />
      <input type="hidden" name="code_challenge_method" value="{{H(req.CodeChallengeMethod)}}" />
      <label for="username">Kullanıcı Adı veya E-posta</label>
      <input id="username" name="username" type="text" required autocomplete="username" />
      <label for="password">Parola</label>
      <input id="password" name="password" type="password" required autocomplete="current-password" />
      <div class="scope">İstenen yetki: {{H(string.IsNullOrWhiteSpace(req.Scope) ? "mcp:tools" : req.Scope)}}</div>
      <button type="submit">Giriş Yap ve Gemini'ye İzin Ver</button>
    </form>
  </div>
</body>
</html>
""";
    }

    private static string RenderErrorPage(string message)
    {
        var safe = WebUtility.HtmlEncode(message);
        return $$"""
<!DOCTYPE html>
<html lang="tr">
<head><meta charset="utf-8" /><title>Yetkilendirme Hatası</title></head>
<body style="font-family:system-ui,sans-serif;background:#0b1020;color:#fecaca;padding:40px;">
  <h2>OAuth Yetkilendirme Hatası</h2>
  <p>{{safe}}</p>
</body>
</html>
""";
    }
}
