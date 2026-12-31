namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

public sealed class EtsyApiOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string SharedSecret { get; set; } = string.Empty;
    public string RedirectUri { get; set; } = string.Empty;
    public string ShopId { get; set; } = string.Empty;
    public static readonly string[] DefaultScopes =
    [
        "listings_r",
        "listings_w",
        "listings_d",
        "shops_r",
        "shops_w",
        "transactions_r",
        "transactions_w",
        "billing_r"
    ];

    public string[] Scopes { get; set; } = [.. DefaultScopes];
    public string ApiBaseUrl { get; set; } = "https://api.etsy.com/v3/";
    public string AuthorizationBaseUrl { get; set; } = "https://www.etsy.com/oauth/connect";
    public string TokenUrl { get; set; } = "https://api.etsy.com/v3/public/oauth/token";
    public int DeltaSyncIntervalMinutes { get; set; } = 30;
    public int ForceRefreshCooldownSeconds { get; set; } = 120;
}