namespace EtsyMarketPlace.Api.Middleware;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

/// <summary>
/// UseStaticFiles sonrasında bulunamayan frontend statik varlık isteklerini (.js, .css, görsel, font vb.)
/// FallbackPolicy'ye (401 Unauthorized JSON) düşürmeden doğrudan 404 Not Found ve Cache-Control: no-store ile sonlandırır.
/// API, Swagger, Health ve MCP rotalarına dokunmaz.
/// </summary>
public sealed class MissingStaticAssetMiddleware
{
    private static readonly HashSet<string> StaticAssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js",
        ".mjs",
        ".css",
        ".map",
        ".ico",
        ".png",
        ".jpg",
        ".jpeg",
        ".gif",
        ".webp",
        ".svg",
        ".woff",
        ".woff2",
        ".ttf",
        ".eot",
        ".webmanifest"
    };

    private readonly RequestDelegate _next;

    public MissingStaticAssetMiddleware(RequestDelegate next)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (ShouldReturnNotFound(context.Request.Method, context.Request.Path.Value))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.CacheControl = "no-store";
            context.Response.ContentType = "text/plain; charset=utf-8";
            if (!HttpMethods.IsHead(context.Request.Method))
            {
                await context.Response.WriteAsync("Static asset not found.");
            }
            return;
        }

        await _next(context);
    }

    public static bool ShouldReturnNotFound(string? method, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (!HttpMethods.IsGet(method ?? string.Empty) && !HttpMethods.IsHead(method ?? string.Empty))
        {
            return false;
        }

        if (IsProtectedBackendPrefix(path))
        {
            return false;
        }

        var extension = Path.GetExtension(path);
        if (string.IsNullOrEmpty(extension))
        {
            return false;
        }

        if (StaticAssetExtensions.Contains(extension))
        {
            return true;
        }

        // /assets/ altındaki eksik JSON (ör. i18n) dosyaları için 404 dön; /swagger/*.json etkilenmez.
        return extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
            && path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtectedBackendPrefix(string path)
    {
        return HasPathSegmentPrefix(path, "/api")
            || HasPathSegmentPrefix(path, "/swagger")
            || HasPathSegmentPrefix(path, "/health")
            || HasPathSegmentPrefix(path, "/mcp");
    }

    private static bool HasPathSegmentPrefix(string path, string prefix)
    {
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return path.Length == prefix.Length || path[prefix.Length] == '/';
    }
}
