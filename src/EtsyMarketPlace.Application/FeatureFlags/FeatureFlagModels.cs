namespace EtsyMarketPlace.Application.FeatureFlags;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Entities;

public sealed record FeatureFlagDto(
    string Key,
    string DisplayName,
    string Category,
    string Description,
    string RolloutMode,
    IReadOnlyList<string> BetaUserIds,
    IReadOnlyList<string> BetaShopIds,
    string UpdatedBy,
    DateTimeOffset UpdatedAt);

public sealed record UpdateFeatureFlagDto(
    string RolloutMode,
    IReadOnlyList<string>? BetaUserIds = null,
    IReadOnlyList<string>? BetaShopIds = null);

public sealed record FeatureFlagEvaluationContext(
    string? UserId,
    string? Role,
    IReadOnlyList<string> AssignedShopIds,
    string? ActiveShopId = null)
{
    public bool IsAdmin =>
        string.Equals(Role, "Admin", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
}

public interface IFeatureFlagRepository
{
    Task<IReadOnlyList<FeatureFlagDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<FeatureFlagDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<FeatureFlagDto> UpsertAsync(
        string key,
        string rolloutMode,
        IReadOnlyList<string> betaUserIds,
        IReadOnlyList<string> betaShopIds,
        string updatedBy,
        CancellationToken cancellationToken = default);
}

public interface IFeatureFlagEvaluator
{
    bool Evaluate(FeatureFlagDto flag, FeatureFlagEvaluationContext context);
    Task<bool> IsEnabledAsync(string key, FeatureFlagEvaluationContext context, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, bool>> EvaluateAllAsync(FeatureFlagEvaluationContext context, CancellationToken cancellationToken = default);
}

public static class DefaultFeatureFlagCatalog
{
    public sealed record Definition(
        string Key,
        string DisplayName,
        string Category,
        string Description,
        string DefaultRolloutMode);

    public static readonly IReadOnlyList<Definition> All =
    [
        new(
            "shopier_export",
            "Shopier Tek Tıkla Aktarım",
            "Integrations",
            "Etsy ilanlarını AI ile Türkçeye çevirip Shopier REST API v1'e tek tıkla aktarır.",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "ai_audit",
            "AI Listing Denetim Stüdyosu",
            "Analytics",
            "Aktif Etsy ilanlarını 0-100 puanlayıp AI ile optimize eder.",
            FeatureFlagRolloutModes.Public),
        new(
            "viral_3d",
            "Viral 3D Model Radar",
            "Research",
            "3D baskı trendlerini ve viral ürünleri tarar (niş modül).",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "competitor_spy",
            "Rakip Mağaza Casusu",
            "Research",
            "Rakip Etsy mağazalarının ürün, fiyat ve etiket analizini sunar.",
            FeatureFlagRolloutModes.Public),
        new(
            "shop_vault",
            "Mağaza Yedek & Transfer (Vault)",
            "Tools",
            "Mağaza ilanlarını şifreli arşivleme ve anti-ban görsel koruma.",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "automation",
            "Otomasyon Zamanlayıcı",
            "Tools",
            "Arka plan görev zamanlayıcısı (masaüstü/VDS odaklı).",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "external",
            "Dış Pazar Yeri Bulucu",
            "Research",
            "Etsy dışı arbitraj/pazar tarama aracı.",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "ai_usage",
            "AI Kullanım & Token Paneli",
            "Tools",
            "Detaylı AI token ve maliyet geçmişi (son kullanıcı için sadeleştirilmiş).",
            FeatureFlagRolloutModes.AdminOnly),
        new(
            "financial_ai",
            "Finansal AI Analiz & Tahmin",
            "Finance",
            "Canlı Etsy defter verileriyle nakit akışı ve kâr tahmini.",
            FeatureFlagRolloutModes.Public),
        new(
            "research_agent",
            "Otonom Mağaza Araştırma Ajanı",
            "Research",
            "Pazar ve niş fırsatlarını otonom araştırır.",
            FeatureFlagRolloutModes.Public),
        new(
            "navlungo_oauth",
            "Resmî Navlungo Store API (OAuth2)",
            "Shipping",
            "Navlungo OAuth2 bağlantısı ile canlı kargo etiketi ve navlun teklifi.",
            FeatureFlagRolloutModes.Public)
    ];

    public static Definition? Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var k = key.Trim();
        foreach (var d in All)
        {
            if (string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase))
                return d;
        }
        return null;
    }
}
