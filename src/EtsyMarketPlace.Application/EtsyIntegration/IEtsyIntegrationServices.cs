namespace EtsyMarketPlace.Application.EtsyIntegration;

public record EtsyOAuthConnectUrlResult(
    string Url,
    string State,
    string RedirectUri,
    string? ShopId = null);

public sealed record EtsyDiscoveredShop(
    string ShopId,
    string ShopName,
    string? Url = null,
    string? CurrencyCode = null);

public interface IEtsyShopDiscoveryService
{
    Task<IReadOnlyList<EtsyDiscoveredShop>> DiscoverOwnedShopsAsync(
        string accessToken,
        CancellationToken cancellationToken = default);
}

public interface IEtsyOAuthService
{
    Task<string> CreateAuthorizationUrlAsync(string userId, string state, CancellationToken cancellationToken = default);
    Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(string? shopId, string? redirectUri = null, CancellationToken cancellationToken = default);
    Task<EtsyOAuthConnectUrlResult> CreatePkceConnectUrlAsync(string? shopId, string? redirectUri, string? initiatingUserId, CancellationToken cancellationToken = default) =>
        CreatePkceConnectUrlAsync(shopId, redirectUri, cancellationToken);
    Task<EtsyOAuthToken> ExchangeCodeAsync(string? shopId, string code, string codeVerifier, string? redirectUri = null, CancellationToken cancellationToken = default);
    Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(string? shopId, string code, string? state = null, string? codeVerifier = null, string? redirectUri = null, CancellationToken cancellationToken = default);
    Task<EtsyOAuthToken> ExchangeCodeWithPkceAsync(string? shopId, string code, string? state, string? codeVerifier, string? redirectUri, string? expectedUserId, CancellationToken cancellationToken = default) =>
        ExchangeCodeWithPkceAsync(shopId, code, state, codeVerifier, redirectUri, cancellationToken);
    Task<EtsyOAuthToken> RefreshTokenAsync(string shopId, string refreshToken, CancellationToken cancellationToken = default);
}

public record EtsyConnectedShopDto(
    string ShopId,
    string? ShopName,
    bool IsActive,
    DateTimeOffset? TokenExpiresAt,
    bool IsExpired);

public interface IEtsyTokenStore
{
    Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default);
    Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default);
    Task SaveAsync(string shopId, EtsyOAuthToken token, string? shopName, CancellationToken cancellationToken = default) =>
        SaveAsync(shopId, token, cancellationToken);
    Task DeleteAsync(string shopId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
    Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default);
}

public interface IEtsyDataClient
{
    Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EtsyFinancialTransaction>> GetFinancialTransactionsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(string shopId, CancellationToken cancellationToken = default);

    /// <summary>Web kontrol paneli: magaza fislerini (siparisleri) canli Etsy API'den ceker.</summary>
    Task<IReadOnlyList<EtsyDashboardReceipt>> GetShopReceiptsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);

    /// <summary>Web kontrol paneli: odeme hesabi defter kayitlarini (dis reklam kesintileri eslesmesi icin) ceker.</summary>
    Task<IReadOnlyList<EtsyDashboardLedgerFee>> GetPaymentAccountLedgerEntriesAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);

    /// <summary>Sunucu finans motoru: tam alanli odeme hesabi defter kayitlari (siniflandirma + USD donusumu ile).</summary>
    Task<IReadOnlyList<EtsyLedgerEntryDetail>> GetLedgerEntriesDetailedAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);

    /// <summary>Defter kayit ID'lerinden (ledger_entry_id) bagli gercek Etsy siparis ID'lerini (receipt_id) cozer.</summary>
    Task<IReadOnlyDictionary<long, long>> GetReceiptIdsByLedgerEntriesAsync(string shopId, IReadOnlyCollection<long> ledgerEntryIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<long, long>>(new Dictionary<long, long>());

    /// <summary>Capraz donem iadeleri icin tekil siparis detayini (alici adi, urun adi, siparis tarihi) ceker.</summary>
    Task<EtsyDashboardReceipt?> GetReceiptByIdAsync(string shopId, long receiptId, CancellationToken cancellationToken = default) =>
        Task.FromResult<EtsyDashboardReceipt?>(null);

    /// <summary>Verilen tarih araliginda durumu/iadesi guncellenen (min_last_modified/max_last_modified) magaza fislerini ceker.</summary>
    Task<IReadOnlyList<EtsyDashboardReceipt>> GetReceiptsModifiedBetweenAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<EtsyDashboardReceipt>>(Array.Empty<EtsyDashboardReceipt>());
}

public interface IEtsyFinancialReportService
{
    Task<FinancialPerformance> GetFinancialPerformanceAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default);
    Task<DailyShopBrief> GetDailyShopBriefAsync(string shopId, DateTimeOffset date, CancellationToken cancellationToken = default);
}

public interface IEtsySynchronizationService
{
    Task<EtsySyncResult> SynchronizeAsync(string shopId, DateTimeOffset? startDate = null, DateTimeOffset? endDate = null, CancellationToken cancellationToken = default);
}
