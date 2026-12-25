using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EtsyMarketPlace.Api.Filters;

/// <summary>
/// Mağaza-bağımsız (kullanıcı-bazlı) uçlarda global <see cref="ShopAccessAuthorizationFilter"/>
/// denetimini atlamak için kullanılır (örn. <c>GET /api/features/me</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class SkipShopAccessCheckAttribute : Attribute
{
}

/// <summary>
/// Tüm controller aksiyonlarında çoklu kiracılı (Multi-Tenant) <c>shopId</c> erişim yetkisini
/// merkezi ve fail-closed olarak doğrulayan global eylem filtresi (IDOR / BOLA koruması).
/// <see cref="Order"/> = -3000 sayesinde <c>ModelStateInvalidFilter</c> (-2000) ve
/// <see cref="ValidationFilter"/> (0) öncesinde çalışır; yetkisiz kullanıcı doğrulama detaylarını bile göremez.
/// </summary>
public sealed class ShopAccessAuthorizationFilter : IAsyncActionFilter, IOrderedFilter
{
    public int Order => -3000;

    private const string LegacyTypoShopId = "523236321";

    private static readonly ConcurrentDictionary<Type, PropertyInfo?> ShopIdPropertyCache = new();

    private readonly ShopAccessPolicy _shopAccessPolicy;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ShopAccessAuthorizationFilter> _logger;

    public ShopAccessAuthorizationFilter(
        ShopAccessPolicy shopAccessPolicy,
        IConfiguration configuration,
        ILogger<ShopAccessAuthorizationFilter> logger)
    {
        _shopAccessPolicy = shopAccessPolicy ?? throw new ArgumentNullException(nameof(shopAccessPolicy));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var endpointMetadata = context.ActionDescriptor.EndpointMetadata;
        if (endpointMetadata.OfType<IAllowAnonymous>().Any() ||
            endpointMetadata.OfType<SkipShopAccessCheckAttribute>().Any())
        {
            await next();
            return;
        }

        var user = context.HttpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            await next();
            return;
        }

        if (user.IsInRole(UserRoles.Admin) || user.IsInRole(UserRoles.SuperAdmin))
        {
            await next();
            return;
        }

        var targetShopIds = ExtractTargetShopIds(context);
        if (targetShopIds.Count == 0)
        {
            await next();
            return;
        }

        foreach (var candidateShopId in targetShopIds)
        {
            if (!_shopAccessPolicy.IsAllowed(candidateShopId, user))
            {
                _logger.LogWarning(
                    "Multi-tenant mağaza erişimi reddedildi (IDOR koruması). User={User}, TargetShopId={ShopId}, Path={Path}",
                    user.Identity?.Name ?? "unknown",
                    candidateShopId,
                    context.HttpContext.Request.Path.Value);

                context.Result = new ObjectResult(new
                {
                    error = "Bu mağaza için erişim yetkiniz bulunmuyor.",
                    code = "SHOP_ACCESS_DENIED",
                    shopId = candidateShopId
                })
                {
                    StatusCode = StatusCodes.Status403Forbidden
                };
                return;
            }
        }

        await next();
    }

    private HashSet<string> ExtractTargetShopIds(ActionExecutingContext context)
    {
        var targets = new HashSet<string>(StringComparer.Ordinal);
        // ASP.NET Core varsayılan değerli parametreleri (örn. string shopId = "53236321") query'de gelmediğinde
        // ActionArguments'a eklemez; bu nedenle ActionDescriptor.Parameters üzerinden de kontrol şarttır!
        var hasShopIdActionParameter = context.ActionDescriptor.Parameters.Any(p =>
            string.Equals(p.Name, "shopId", StringComparison.OrdinalIgnoreCase));
        var foundExplicitShopId = false;

        // 1. Aksiyon parametreleri (query/route/body)
        foreach (var (paramName, argValue) in context.ActionArguments)
        {
            if (string.Equals(paramName, "shopId", StringComparison.OrdinalIgnoreCase))
            {
                hasShopIdActionParameter = true;
                var converted = ConvertToShopIdString(argValue);
                if (!string.IsNullOrWhiteSpace(converted))
                {
                    targets.Add(converted);
                    foundExplicitShopId = true;
                }
                continue;
            }

            if (argValue is null)
                continue;

            var argType = argValue.GetType();
            if (argType.IsPrimitive || argType == typeof(string) || argType.IsEnum || argType == typeof(decimal))
                continue;

            var prop = GetShopIdProperty(argType);
            if (prop is not null)
            {
                hasShopIdActionParameter = true;
                var propVal = ConvertToShopIdString(prop.GetValue(argValue));
                if (!string.IsNullOrWhiteSpace(propVal))
                {
                    targets.Add(propVal);
                    foundExplicitShopId = true;
                }
            }
        }

        // 2. Ham QueryString ?shopId=...
        if (context.HttpContext.Request.Query.TryGetValue("shopId", out var queryVals))
        {
            foreach (var raw in queryVals)
            {
                var trimmed = raw?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    targets.Add(trimmed);
                    foundExplicitShopId = true;
                }
            }
        }

        // 3. Route parametreleri /{shopId}/...
        if (context.RouteData.Values.TryGetValue("shopId", out var routeVal))
        {
            var converted = ConvertToShopIdString(routeVal);
            if (!string.IsNullOrWhiteSpace(converted))
            {
                targets.Add(converted);
                foundExplicitShopId = true;
            }
        }

        // 4. X-Etsy-Shop-Id HTTP başlığı
        if (context.HttpContext.Request.Headers.TryGetValue("X-Etsy-Shop-Id", out var headerVals))
        {
            var headerShopId = headerVals.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(headerShopId))
            {
                targets.Add(headerShopId);
                foundExplicitShopId = true;
            }
        }

        // 5. Aksiyon shopId bekliyor ancak istemci boş/null bıraktıysa controller'ın ResolveShopId fallback'i ile
        // ulaşacağı etkin mağaza kimliğini de denetle (varsayılan mağazaya sızmayı önler).
        if (hasShopIdActionParameter && !foundExplicitShopId)
        {
            var fallbackShopId = ResolveFallbackShopId(context.HttpContext);
            if (!string.IsNullOrWhiteSpace(fallbackShopId))
            {
                targets.Add(fallbackShopId);
            }
        }

        return targets;
    }

    private string ResolveFallbackShopId(HttpContext httpContext)
    {
        if (httpContext.Request.Headers.TryGetValue("X-Etsy-Shop-Id", out var headerVal))
        {
            var hStr = headerVal.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(hStr) && hStr != LegacyTypoShopId)
                return hStr;
        }

        return _configuration["Etsy:DefaultShopId"] ?? _configuration["Etsy:ShopId"] ?? "53236321";
    }

    private static PropertyInfo? GetShopIdProperty(Type type) =>
        ShopIdPropertyCache.GetOrAdd(type, t =>
            t.GetProperty("ShopId", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase));

    private static string? ConvertToShopIdString(object? value)
    {
        if (value is null)
            return null;

        if (value is string str)
            return string.IsNullOrWhiteSpace(str) ? null : str.Trim();

        if (value is long l)
            return l > 0 ? l.ToString(CultureInfo.InvariantCulture) : null;

        if (value is int i)
            return i > 0 ? i.ToString(CultureInfo.InvariantCulture) : null;

        return null;
    }
}
