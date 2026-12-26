namespace EtsyMarketPlace.Api.Controllers;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using EtsyMarketPlace.Application.Mcp;

[ApiController]
[Route("api/v{version:apiVersion}/etsy/mcp")]
[Route("api/etsy/mcp")]
public sealed class EtsyMcpController : BaseApiController
{
    private const string SessionHeaderName = "Mcp-Session-Id";

    private readonly IMcpServerService _mcpService;
    private readonly IConfiguration _config;

    public EtsyMcpController(
        IMcpServerService mcpService,
        IConfiguration config)
    {
        _mcpService = mcpService ?? throw new ArgumentNullException(nameof(mcpService));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    [HttpGet]
    [EndpointSummary("Streamable HTTP MCP GET uç noktası (SSE kapalı, POST kullanılmalıdır)")]
    public IActionResult HandleGet()
    {
        Response.Headers.Allow = "POST";
        return StatusCode(StatusCodes.Status405MethodNotAllowed);
    }

    [HttpPost]
    [EndpointSummary("Standart MCP (Model Context Protocol) JSON-RPC 2.0 Streamable HTTP Uç Noktası (initialize, tools/list, tools/call)")]
    public async Task<IActionResult> HandleJsonRpc(
        [FromBody] McpJsonRpcRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var method = request?.Method?.Trim() ?? string.Empty;

        // MCP Streamable HTTP: notifications/initialized ve id içermeyen bildirimlere 202 Accepted dönülür.
        if (string.Equals(method, "notifications/initialized", StringComparison.Ordinal) ||
            (request?.Id is null && method.StartsWith("notifications/", StringComparison.Ordinal)))
        {
            return Accepted();
        }

        if (Request.Headers.TryGetValue(SessionHeaderName, out var existingSession) &&
            !string.IsNullOrWhiteSpace(existingSession))
        {
            Response.Headers[SessionHeaderName] = existingSession.ToString();
        }
        else if (string.Equals(method, "initialize", StringComparison.Ordinal))
        {
            Response.Headers[SessionHeaderName] = Guid.NewGuid().ToString("N");
        }

        var resolvedShopId = ResolveShopId(shopId, _config);
        var response = await _mcpService.HandleJsonRpcAsync(request!, resolvedShopId, cancellationToken);
        return Ok(response);
    }

    [HttpGet("tools")]
    [EndpointSummary("VDS Canlı Mağaza & Etsy MCP Araç Tanımlarını Listele")]
    public IActionResult GetTools()
    {
        var tools = _mcpService.GetToolDefinitions();
        return Ok(new
        {
            server = "EtsyMarketPlace-VDS-Live-MCP",
            version = "2.0.0",
            officialEtsyMcpBridge = "https://mcp.api.etsycloud.com/mcp",
            count = tools.Count,
            tools
        });
    }

    [HttpPost("call")]
    [EndpointSummary("Belirtilen VDS / Etsy MCP Aracını Canlı Çalıştır")]
    public async Task<IActionResult> CallTool(
        [FromBody] McpToolCallRequest request,
        [FromQuery] string? shopId = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedShopId = ResolveShopId(request?.ShopId ?? shopId, _config);
        var result = await _mcpService.ExecuteToolAsync(
            request ?? new McpToolCallRequest(string.Empty, null),
            resolvedShopId,
            cancellationToken);

        return Ok(result);
    }
}
