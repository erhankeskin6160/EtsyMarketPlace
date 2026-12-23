namespace EtsyMarketPlace.Domain.Entities;

using System;

public static class FeatureFlagRolloutModes
{
    public const string Disabled = "Disabled";
    public const string AdminOnly = "AdminOnly";
    public const string Beta = "Beta";
    public const string Public = "Public";

    public static readonly string[] All = [Disabled, AdminOnly, Beta, Public];

    public static bool IsValid(string? mode) =>
        !string.IsNullOrWhiteSpace(mode) &&
        Array.Exists(All, m => string.Equals(m, mode.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Normalize(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return AdminOnly;

        foreach (var m in All)
        {
            if (string.Equals(m, mode.Trim(), StringComparison.OrdinalIgnoreCase))
                return m;
        }
        return AdminOnly;
    }
}

/// <summary>
/// Platform modüllerinin kademeli yayın (Kapalı / Sadece Admin / Beta / Herkese Açık) durumunu tutar.
/// </summary>
public class FeatureFlagEntity
{
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string Description { get; set; } = string.Empty;
    public string RolloutMode { get; set; } = FeatureFlagRolloutModes.Public;
    public string BetaUserIdsJson { get; set; } = "[]";
    public string BetaShopIdsJson { get; set; } = "[]";
    public string UpdatedBy { get; set; } = "system";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
