using Asp.Versioning;
using EtsyMarketPlace.Application.Common.Models;
using Microsoft.AspNetCore.Mvc;

namespace EtsyMarketPlace.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
public abstract class BaseApiController : ControllerBase
{
    protected string ResolveShopId(string? queryShopId, IConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(queryShopId) && queryShopId != "523236321")
            return queryShopId.Trim();

        if (Request.Headers.TryGetValue("X-Etsy-Shop-Id", out var headerVal))
        {
            var hStr = headerVal.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(hStr) && hStr != "523236321")
                return hStr;
        }

        return config["Etsy:DefaultShopId"] ?? config["Etsy:ShopId"] ?? "53236321";
    }

    protected string ResolveShopId(string? bodyShopId, string? queryShopId, IConfiguration config)
        => !string.IsNullOrWhiteSpace(bodyShopId) && bodyShopId != "523236321"
            ? bodyShopId.Trim()
            : ResolveShopId(queryShopId, config);

    protected IActionResult FromServiceResponse(ServiceResponse response)
        => response.Success ? Ok(response.Data) : StatusCode(response.StatusCode, response);

    protected IActionResult FromErrorOrOk(ServiceResponse response)
        => response.Success
            ? Ok(response.Data)
            : StatusCode(response.StatusCode, new { error = response.Message });
}
