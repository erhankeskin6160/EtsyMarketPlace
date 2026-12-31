namespace EtsyMarketPlace.Api.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using EtsyMarketPlace.Application.Auth;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Çoklu kiracılı (Multi-Tenant) mağaza erişim politikası (Fail-Closed).
/// Admin / SuperAdmin tüm mağazalara erişebilir.
/// Standart kullanıcılar (StoreOwner vb.) yalnızca JWT <c>shop_id</c> claim'inde açıkça atanmış
/// mağazalara erişebilir; mağaza ataması boşsa erişim reddedilir.
/// </summary>
public sealed class ShopAccessPolicy(IConfiguration configuration)
{
    private const string LegacyTypoShopId = "523236321";
    private const string CanonicalDefaultShopId = "53236321";

    public bool IsAllowed(string shopId) => IsAllowed(shopId, user: null);

    public bool IsAllowed(string shopId, ClaimsPrincipal? user)
    {
        var normalizedShopId = NormalizeShopId(shopId);
        if (string.IsNullOrWhiteSpace(normalizedShopId))
            return false;

        if (user is not null)
        {
            if (user.Identity?.IsAuthenticated != true)
                return false;

            if (user.IsInRole(UserRoles.Admin) || user.IsInRole(UserRoles.SuperAdmin))
                return true;

            var assignedShops = GetAssignedShops(user);
            // Fail-Closed: Mağaza ataması olmayan standart kullanıcı hiçbir mağazaya erişemez.
            if (assignedShops.Count == 0)
                return false;

            // Çoklu kiracılı (Multi-Tenant) SaaS: Kimliği doğrulanmış kullanıcının kendi
            // imzalı JWT shop_id claim'inde yer alan (resmi Etsy OAuth PKCE veya Admin ile
            // atanmış) mağazalar statik Security:AllowedShopIds listesiyle bloklanmaz.
            return assignedShops.Contains(normalizedShopId);
        }

        // Kullanıcı bağlamı olmadan yapılan denetimlerde de fail-closed:
        // yalnızca Security:AllowedShopIds içinde açıkça izin verilmiş mağazalar geçerlidir.
        var allowed = GetConfiguredAllowedShops();
        return allowed.Count > 0 && allowed.Contains(normalizedShopId);
    }

    public static HashSet<string> GetAssignedShops(ClaimsPrincipal user) =>
        user.FindAll("shop_id")
            .Select(c => NormalizeShopId(c.Value))
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);

    public static string NormalizeShopId(string? shopId)
    {
        var trimmed = (shopId ?? string.Empty).Trim();
        return string.Equals(trimmed, LegacyTypoShopId, StringComparison.Ordinal)
            ? CanonicalDefaultShopId
            : trimmed;
    }

    private HashSet<string> GetConfiguredAllowedShops()
    {
        var allowed = configuration.GetSection("Security:AllowedShopIds").Get<string[]>();
        if (allowed is null || allowed.Length == 0)
            return new HashSet<string>(StringComparer.Ordinal);

        return allowed
            .Select(NormalizeShopId)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.Ordinal);
    }
}
