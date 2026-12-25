using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;

namespace EtsyMarketPlace.Api.Security;

/// <summary>
/// Wildcard yerine yapılandırma tabanlı sıkı CORS origin doğrulaması (Whitelist + Fail-Closed).
/// </summary>
public static class CorsOriginPolicy
{
    public sealed record Settings(
        IReadOnlySet<string> AllowedOrigins,
        bool AllowLocalhost,
        bool AllowChromeExtensions,
        IReadOnlySet<string> AllowedChromeExtensionIds);

    public static Settings FromConfiguration(IConfiguration configuration, bool isDevelopment)
    {
        var configured = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
        var allowedOrigins = configured
            .Select(NormalizeOrigin)
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .ToHashSet(StringComparer.OrdinalIgnoreCase)!;

        var allowLocalhost = isDevelopment || configuration.GetValue<bool>("Cors:AllowLocalhost", false);
        var allowChromeExtensions = configuration.GetValue<bool>("Cors:AllowChromeExtensions", true);
        var extIds = (configuration.GetSection("Cors:AllowedChromeExtensionIds").Get<string[]>() ?? Array.Empty<string>())
            .Select(id => id?.Trim() ?? string.Empty)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new Settings(allowedOrigins, allowLocalhost, allowChromeExtensions, extIds);
    }

    public static bool IsOriginAllowed(string? origin, Settings settings)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return false;

        var trimmed = origin.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return false;

        // 1. Chrome Extension MV3 desteği (yalnızca geçerli extension şeması ve opsiyonel ID listesi)
        if (string.Equals(uri.Scheme, "chrome-extension", StringComparison.OrdinalIgnoreCase))
        {
            if (!settings.AllowChromeExtensions || string.IsNullOrWhiteSpace(uri.Host))
                return false;

            if (settings.AllowedChromeExtensionIds.Count == 0)
                return IsValidChromeExtensionHost(uri.Host);

            return settings.AllowedChromeExtensionIds.Contains(uri.Host);
        }

        // 2. Yalnızca http / https şemalarına izin verilir
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 3. Yapılandırılmış açık whitelist eşleşmesi
        var normalized = NormalizeOrigin(uri);
        if (settings.AllowedOrigins.Contains(normalized))
            return true;

        // 4. Geliştirme veya açıkça izin verilen ortamlarda tam host eşleşmeli loopback
        //    (localhost.evil.com gibi subdomain spoofing saldırılarını reddeder)
        if (settings.AllowLocalhost && IsLoopbackHost(uri.Host))
            return true;

        return false;
    }

    public static string NormalizeOrigin(string? rawOrigin)
    {
        if (string.IsNullOrWhiteSpace(rawOrigin))
            return string.Empty;

        if (!Uri.TryCreate(rawOrigin.Trim(), UriKind.Absolute, out var uri))
            return string.Empty;

        return NormalizeOrigin(uri);
    }

    private static string NormalizeOrigin(Uri uri) =>
        uri.IsDefaultPort
            ? $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}"
            : $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}:{uri.Port}";

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "[::1]", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidChromeExtensionHost(string host)
    {
        if (host.Length != 32)
            return false;

        foreach (var ch in host)
        {
            var lower = char.ToLowerInvariant(ch);
            if (lower < 'a' || lower > 'p')
                return false;
        }

        return true;
    }
}
