using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Database.Migrations;
using EtsyMarketPlace.Infrastructure.Database.Migrations.EtsyFinance;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace EtsyMarketPlace.Infrastructure.EtsyIntegration;

public sealed class SqliteEtsyIntegrationStore : IEtsyTokenStore, IEtsyIntegrationRepository, IEtsyReportingService, IUserRepository, IShopSettingsRepository, IEtsyRawDataCacheStore, IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly IDataProtector _protector;
    private readonly ISqliteMigrationRunner _migrationRunner;
    private readonly SemaphoreSlim _schemaLock = new(1, 1);
    private bool _initialized;

    public SqliteEtsyIntegrationStore(
        IOptions<EtsyIntegrationOptions> options,
        IDataProtectionProvider protectionProvider,
        ISqliteMigrationRunner? migrationRunner = null)
    {
        var path = options.Value.ResolveDatabasePath();
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
        }.ToString();
        _protector = protectionProvider.CreateProtector("EtsyMarketPlace.EtsyOAuthToken.v2");
        _migrationRunner = migrationRunner ?? new SqliteMigrationRunner();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        await _schemaLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;
            await _migrationRunner.MigrateAsync(_connectionString, EtsyFinanceMigrations.All, cancellationToken);
            await EnsureOrderCostPackagingColumnAsync(cancellationToken);
            await EnsureUserSubscriptionColumnsAsync(cancellationToken);
            _initialized = true;
        }
        finally
        {
            _schemaLock.Release();
        }
    }

    private async Task EnsureOrderCostPackagingColumnAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(order_costs);";
            var hasPackaging = false;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (string.Equals(reader.GetString(1), "packaging_cost", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPackaging = true;
                        break;
                    }
                }
            }

            if (!hasPackaging)
            {
                await using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE order_costs ADD COLUMN packaging_cost REAL NULL;";
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (SqliteException)
        {
            // Sütun zaten mevcut veya tablo henüz başlatılmadı
        }
    }

    private async Task EnsureUserSubscriptionColumnsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(app_users);";
            var existingCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    existingCols.Add(reader.GetString(1));
                }
            }

            if (existingCols.Count == 0) return;

            var alters = new List<string>();
            if (!existingCols.Contains("subscription_plan_id"))
                alters.Add("ALTER TABLE app_users ADD COLUMN subscription_plan_id TEXT NOT NULL DEFAULT 'pro';");
            if (!existingCols.Contains("subscription_status"))
                alters.Add("ALTER TABLE app_users ADD COLUMN subscription_status TEXT NOT NULL DEFAULT 'Active';");
            if (!existingCols.Contains("subscription_expires_at"))
                alters.Add("ALTER TABLE app_users ADD COLUMN subscription_expires_at TEXT NULL;");

            foreach (var sql in alters)
            {
                await using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = sql;
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (SqliteException)
        {
            // Sütun zaten mevcut veya tablo henüz başlatılmadı
        }
    }

    public async Task<EtsyOAuthToken?> GetAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT access_token, refresh_token, access_token_expires_at, token_type FROM oauth_tokens WHERE shop_id = $shopId;";
        command.Parameters.AddWithValue("$shopId", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new EtsyOAuthToken(
            _protector.Unprotect(reader.GetString(0)),
            _protector.Unprotect(reader.GetString(1)),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
            reader.GetString(3));
    }

    public Task SaveAsync(string shopId, EtsyOAuthToken token, CancellationToken cancellationToken = default) =>
        SaveAsync(shopId, token, shopName: null, cancellationToken);

    public async Task SaveAsync(string shopId, EtsyOAuthToken token, string? shopName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || token is null) return;
        var normalizedShopId = shopId.Trim();
        var normalizedShopName = string.IsNullOrWhiteSpace(shopName) ? null : shopName.Trim();

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);

        await using (var shopCmd = connection.CreateCommand())
        {
            shopCmd.CommandText = """
                INSERT INTO shop_connections(shop_id, shop_name, user_id, is_active)
                VALUES($shopId, $shopName, '', 1)
                ON CONFLICT(shop_id) DO UPDATE SET
                    shop_name = CASE WHEN $hasExplicitName = 1 THEN excluded.shop_name ELSE shop_connections.shop_name END,
                    is_active = 1;
                """;
            shopCmd.Parameters.AddWithValue("$shopId", normalizedShopId);
            shopCmd.Parameters.AddWithValue("$shopName", normalizedShopName ?? normalizedShopId);
            shopCmd.Parameters.AddWithValue("$hasExplicitName", normalizedShopName is not null ? 1 : 0);
            await shopCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO oauth_tokens(shop_id, access_token, refresh_token, access_token_expires_at, token_type)
            VALUES($shopId, $accessToken, $refreshToken, $expiresAt, $tokenType)
            ON CONFLICT(shop_id) DO UPDATE SET
                access_token = excluded.access_token,
                refresh_token = excluded.refresh_token,
                access_token_expires_at = excluded.access_token_expires_at,
                token_type = excluded.token_type;
            """;
        command.Parameters.AddWithValue("$shopId", normalizedShopId);
        command.Parameters.AddWithValue("$accessToken", _protector.Protect(token.AccessToken));
        command.Parameters.AddWithValue("$refreshToken", _protector.Protect(token.RefreshToken));
        command.Parameters.AddWithValue("$expiresAt", token.AccessTokenExpiresAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$tokenType", token.TokenType);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(string shopId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId)) return;
        var normalizedShopId = shopId.Trim();
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM oauth_tokens WHERE shop_id = $shopId;";
            command.Parameters.AddWithValue("$shopId", normalizedShopId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var shopCmd = connection.CreateCommand())
        {
            shopCmd.CommandText = "UPDATE shop_connections SET is_active = 0 WHERE shop_id = $shopId;";
            shopCmd.Parameters.AddWithValue("$shopId", normalizedShopId);
            await shopCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<EtsyConnectedShopDto>> GetConnectedShopsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT t.shop_id, COALESCE(NULLIF(TRIM(s.shop_name), ''), t.shop_id) AS shop_name, t.access_token_expires_at
            FROM oauth_tokens t
            LEFT JOIN shop_connections s ON s.shop_id = t.shop_id
            WHERE s.is_active IS NULL OR s.is_active = 1;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var list = new List<EtsyConnectedShopDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var shopId = reader.GetString(0);
            var shopName = reader.IsDBNull(1) ? shopId : reader.GetString(1);
            DateTimeOffset? expiresAt = null;
            if (!reader.IsDBNull(2))
            {
                var expiresStr = reader.GetString(2);
                if (DateTimeOffset.TryParse(expiresStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedExpires))
                {
                    expiresAt = parsedExpires;
                }
            }
            var isExpired = expiresAt == null || expiresAt <= DateTimeOffset.UtcNow;
            list.Add(new EtsyConnectedShopDto(shopId, string.IsNullOrWhiteSpace(shopName) ? shopId : shopName, true, expiresAt, isExpired));
        }
        return list;
    }

    public async Task<DateTimeOffset?> GetLastCursorAsync(string shopId, string dataType, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT last_cursor_at FROM sync_states WHERE shop_id = $shopId AND data_type = $dataType;";
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$dataType", dataType);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is string text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var cursor) ? cursor : null;
    }

    public Task SavePayoutsAsync(IReadOnlyCollection<EtsyBankPayout> payouts, CancellationToken cancellationToken = default) =>
        UpsertPayoutsAsync(payouts, cancellationToken);

    private async Task UpsertPayoutsAsync(IReadOnlyCollection<EtsyBankPayout> payouts, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var payout in payouts)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO bank_payouts(shop_id, reference_id, occurred_at, amount, currency, exchange_rate_to_try, status, description)
                VALUES($shopId, $referenceId, $occurredAt, $amount, $currency, $rate, $status, $description)
                ON CONFLICT(shop_id, reference_id) DO UPDATE SET
                    occurred_at=excluded.occurred_at, amount=excluded.amount, currency=excluded.currency,
                    exchange_rate_to_try=excluded.exchange_rate_to_try, status=excluded.status, description=excluded.description;
                """;
            AddPayoutParameters(command, payout);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveTransactionsAsync(IReadOnlyCollection<EtsyFinancialTransaction> transactions, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var item in transactions)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO financial_transactions(shop_id, reference_id, occurred_at, gross_sales, platform_fees, internal_ads_cost, external_ads_cost, product_cost, shipping_cost, refunds, currency)
                VALUES($shopId, $referenceId, $occurredAt, $gross, $fees, $internalAds, $externalAds, $product, $shipping, $refunds, $currency)
                ON CONFLICT(shop_id, reference_id) DO UPDATE SET
                    occurred_at=excluded.occurred_at, gross_sales=excluded.gross_sales, platform_fees=excluded.platform_fees,
                    internal_ads_cost=excluded.internal_ads_cost, external_ads_cost=excluded.external_ads_cost,
                    product_cost=excluded.product_cost, shipping_cost=excluded.shipping_cost, refunds=excluded.refunds, currency=excluded.currency;
                """;
            command.Parameters.AddWithValue("$shopId", item.ShopId);
            command.Parameters.AddWithValue("$referenceId", item.ReferenceId);
            command.Parameters.AddWithValue("$occurredAt", item.OccurredAt.ToUniversalTime().ToString("O"));
            command.Parameters.AddWithValue("$gross", (double)item.GrossSales);
            command.Parameters.AddWithValue("$fees", (double)item.PlatformFees);
            command.Parameters.AddWithValue("$internalAds", (double)item.InternalAdsCost);
            command.Parameters.AddWithValue("$externalAds", (double)item.ExternalAdsCost);
            command.Parameters.AddWithValue("$product", (double)item.ProductCost);
            command.Parameters.AddWithValue("$shipping", (double)item.ShippingCost);
            command.Parameters.AddWithValue("$refunds", (double)item.Refunds);
            command.Parameters.AddWithValue("$currency", item.Currency);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveOrderAlertsAsync(IReadOnlyCollection<EtsyOrderCostAlert> alerts, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var item in alerts)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO order_costs(shop_id, order_id, created_at, currency, order_total, product_cost, shipping_cost, alert_reason)
                VALUES($shopId, $orderId, $createdAt, $currency, $total, $product, $shipping, $reason)
                ON CONFLICT(shop_id, order_id) DO UPDATE SET
                    created_at=excluded.created_at, currency=excluded.currency, order_total=excluded.order_total,
                    -- Null gelen maliyet, mevcut dolu degeri EZMEZ (kostuk guncellemesi farkli kaynaklardan gelebilir).
                    product_cost=COALESCE(excluded.product_cost, order_costs.product_cost),
                    shipping_cost=COALESCE(excluded.shipping_cost, order_costs.shipping_cost),
                    alert_reason=excluded.alert_reason;
                """;
            command.Parameters.AddWithValue("$shopId", item.ShopId);
            command.Parameters.AddWithValue("$orderId", item.OrderId);
            command.Parameters.AddWithValue("$createdAt", item.CreatedAt.ToUniversalTime().ToString("O"));
            command.Parameters.AddWithValue("$currency", item.Currency);
            command.Parameters.AddWithValue("$total", (double)item.OrderTotal);
            command.Parameters.AddWithValue("$product", (object?)item.ProductCost ?? DBNull.Value);
            command.Parameters.AddWithValue("$shipping", (object?)item.ShippingCost ?? DBNull.Value);
            command.Parameters.AddWithValue("$reason", (object?)item.Reason ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveSyncStateAsync(string shopId, string dataType, DateTimeOffset cursor, string? error = null, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sync_states(shop_id, data_type, last_successful_sync_at, last_cursor_at, last_error)
            VALUES($shopId, $dataType, CASE WHEN $error IS NULL THEN $now ELSE NULL END, $cursor, $error)
            ON CONFLICT(shop_id, data_type) DO UPDATE SET
                last_successful_sync_at = CASE WHEN excluded.last_error IS NULL THEN excluded.last_successful_sync_at ELSE sync_states.last_successful_sync_at END,
                last_cursor_at = excluded.last_cursor_at, last_error = excluded.last_error;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$dataType", dataType);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$cursor", cursor.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EtsyBankPayout>> GetBankPayoutsAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT reference_id, occurred_at, amount, currency, exchange_rate_to_try, status, description FROM bank_payouts WHERE shop_id=$shopId AND occurred_at >= $start AND occurred_at <= $end ORDER BY occurred_at DESC;";
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$start", startDate.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$end", endDate.ToUniversalTime().ToString("O"));
        var result = new List<EtsyBankPayout>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new EtsyBankPayout(shopId, reader.GetString(0), ParseDate(reader.GetString(1)), reader.GetDecimal(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4), reader.GetString(5), reader.GetString(6)));
        return result;
    }

    public async Task<FinancialPerformance> GetFinancialPerformanceAsync(string shopId, DateTimeOffset startDate, DateTimeOffset endDate, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT gross_sales, platform_fees, internal_ads_cost, external_ads_cost, product_cost, shipping_cost, refunds, currency FROM financial_transactions WHERE shop_id=$shopId AND occurred_at >= $start AND occurred_at <= $end;";
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$start", startDate.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$end", endDate.ToUniversalTime().ToString("O"));
        decimal gross=0, fees=0, internalAds=0, externalAds=0, product=0, shipping=0, refunds=0;
        string? currency = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var rowCurrency = reader.GetString(7);
            if (currency is not null && !string.Equals(currency, rowCurrency, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Farklı para birimleri aynı finansal raporda birleştirilemez.");
            currency = rowCurrency;
            gross += reader.GetDecimal(0); fees += reader.GetDecimal(1); internalAds += reader.GetDecimal(2); externalAds += reader.GetDecimal(3);
            product += reader.GetDecimal(4); shipping += reader.GetDecimal(5); refunds += reader.GetDecimal(6);
        }
        var net = gross - fees - internalAds - externalAds - product - shipping - refunds;
        var margin = gross == 0 ? 0 : net / gross * 100;

        // 1. En güncel döviz kurunu çek (bank_payouts tablosundaki kur veya varsayılan 48.25)
        decimal exchangeRate = 48.25m;
        await using (var rateCmd = connection.CreateCommand())
        {
            rateCmd.CommandText = "SELECT exchange_rate_to_try FROM bank_payouts WHERE shop_id=$shopId AND exchange_rate_to_try > 30 ORDER BY occurred_at DESC LIMIT 1;";
            rateCmd.Parameters.AddWithValue("$shopId", shopId);
            var rateObj = await rateCmd.ExecuteScalarAsync(cancellationToken);
            if (rateObj is not null && rateObj is not DBNull)
            {
                exchangeRate = Convert.ToDecimal(rateObj, CultureInfo.InvariantCulture);
            }
        }

        // 2. monthly_order_summaries tablosundan sipariş bazlı ciroyu çek (Masaüstü paneliyle birebir senkron için)
        decimal? orderGrossUSD = null;
        var startMonth = startDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var endMonth = endDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        await using (var orderCmd = connection.CreateCommand())
        {
            orderCmd.CommandText = "SELECT SUM(gross_revenue) FROM monthly_order_summaries WHERE shop_id=$shopId AND year_month >= $startMonth AND year_month <= $endMonth;";
            orderCmd.Parameters.AddWithValue("$shopId", shopId);
            orderCmd.Parameters.AddWithValue("$startMonth", startMonth);
            orderCmd.Parameters.AddWithValue("$endMonth", endMonth);
            var orderObj = await orderCmd.ExecuteScalarAsync(cancellationToken);
            if (orderObj is not null && orderObj is not DBNull)
            {
                orderGrossUSD = Convert.ToDecimal(orderObj, CultureInfo.InvariantCulture);
            }
        }

        decimal grossSalesTRY = Math.Round(gross * exchangeRate, 2);
        decimal netProfitTRY = Math.Round(net * exchangeRate, 2);

        decimal? orderGrossSalesTRY = orderGrossUSD.HasValue ? Math.Round(orderGrossUSD.Value * exchangeRate, 2) : null;
        decimal? orderNetProfitTRY = orderGrossUSD.HasValue
            ? Math.Round((orderGrossUSD.Value - fees - internalAds - externalAds - product - shipping - refunds) * exchangeRate, 2)
            : null;

        return new FinancialPerformance(
            startDate, endDate, currency ?? "USD",
            gross, fees, internalAds, externalAds, product, shipping, refunds, net, margin,
            grossSalesTRY, netProfitTRY,
            orderGrossUSD, orderGrossSalesTRY, orderNetProfitTRY, exchangeRate);
    }

    public async Task<IReadOnlyList<EtsyOrderCostAlert>> GetUnfulfilledCostAlertsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT order_id, created_at, currency, order_total, product_cost, shipping_cost, alert_reason FROM order_costs WHERE shop_id=$shopId AND (product_cost IS NULL OR shipping_cost IS NULL) ORDER BY created_at;";
        command.Parameters.AddWithValue("$shopId", shopId);
        var result = new List<EtsyOrderCostAlert>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new EtsyOrderCostAlert(shopId, reader.GetString(0), ParseDate(reader.GetString(1)), reader.GetString(2), reader.GetDecimal(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4), reader.IsDBNull(5) ? null : reader.GetDecimal(5), reader.IsDBNull(6) ? "Maliyet bilgisi eksik." : reader.GetString(6)));
        return result;
    }

    public async Task<IReadOnlyDictionary<long, EtsyDashboardOrderCost>> GetOrderCostsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT order_id, product_cost, shipping_cost, packaging_cost, alert_reason FROM order_costs WHERE shop_id=$shopId AND (product_cost IS NOT NULL OR shipping_cost IS NOT NULL OR packaging_cost IS NOT NULL);";
        command.Parameters.AddWithValue("$shopId", shopId);
        var result = new Dictionary<long, EtsyDashboardOrderCost>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!long.TryParse(reader.GetString(0), NumberStyles.Integer, CultureInfo.InvariantCulture, out var orderId))
                continue;

            var productCost = reader.IsDBNull(1) ? 0m : Convert.ToDecimal(reader.GetValue(1), CultureInfo.InvariantCulture);
            var shippingCost = reader.IsDBNull(2) ? 0m : Convert.ToDecimal(reader.GetValue(2), CultureInfo.InvariantCulture);
            var packagingCost = reader.IsDBNull(3) ? 0m : Convert.ToDecimal(reader.GetValue(3), CultureInfo.InvariantCulture);
            var notes = reader.IsDBNull(4) ? null : reader.GetString(4);
            result[orderId] = new EtsyDashboardOrderCost(productCost, shippingCost, packagingCost, notes);
        }

        return result;
    }

    public async Task UpsertOrderCostAsync(string shopId, string orderId, decimal? productCost, decimal? shippingCost, decimal? packagingCost, string? notes, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO order_costs(shop_id, order_id, created_at, currency, order_total, product_cost, shipping_cost, packaging_cost, alert_reason)
            VALUES($shopId, $orderId, $now, 'USD', 0, $productCost, $shippingCost, $packagingCost, $reason)
            ON CONFLICT(shop_id, order_id) DO UPDATE SET
                product_cost = COALESCE(excluded.product_cost, order_costs.product_cost),
                shipping_cost = COALESCE(excluded.shipping_cost, order_costs.shipping_cost),
                packaging_cost = COALESCE(excluded.packaging_cost, order_costs.packaging_cost),
                alert_reason = COALESCE(excluded.alert_reason, order_costs.alert_reason);
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$orderId", orderId);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$productCost", (object?)productCost ?? DBNull.Value);
        command.Parameters.AddWithValue("$shippingCost", (object?)shippingCost ?? DBNull.Value);
        command.Parameters.AddWithValue("$packagingCost", (object?)packagingCost ?? DBNull.Value);
        command.Parameters.AddWithValue("$reason", (object?)notes ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DailyShopBrief> GetDailyShopBriefAsync(string shopId, DateTimeOffset date, CancellationToken cancellationToken = default)
    {
        var start = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, date.Offset);
        var performance = await GetFinancialPerformanceAsync(shopId, start, start.AddDays(1).AddTicks(-1), cancellationToken);
        var payouts = await GetBankPayoutsAsync(shopId, start, start.AddDays(1).AddTicks(-1), cancellationToken);
        var alerts = await GetUnfulfilledCostAlertsAsync(shopId, cancellationToken);
        var score = performance.GrossSales == 0 ? 0 : Math.Clamp((int)Math.Round(performance.NetProfitMargin), 0, 100);
        return new DailyShopBrief(
            date, score, score >= 80 ? "Mükemmel" : score >= 50 ? "Dikkat" : "Riskli",
            0, performance.GrossSales, performance.NetProfit, payouts.Sum(x => x.Amount), alerts.Count,
            performance.GrossSalesTRY, performance.NetProfitTRY, performance.ExchangeRateUsed);
    }

    public async Task SaveMonthlyOrderSummariesAsync(IReadOnlyCollection<EtsyMonthlyOrderSummary> summaries, CancellationToken cancellationToken = default)
    {
        if (summaries.Count == 0) return;
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO monthly_order_summaries (
                shop_id, year_month, order_count, units_sold, gross_revenue,
                avg_order_value, shipped_orders, unfulfilled_orders, currency
            ) VALUES (
                $shopId, $yearMonth, $orderCount, $unitsSold, $grossRevenue,
                $avgOrderValue, $shippedOrders, $unfulfilledOrders, $currency
            )
            ON CONFLICT(shop_id, year_month) DO UPDATE SET
                order_count = excluded.order_count,
                units_sold = excluded.units_sold,
                gross_revenue = excluded.gross_revenue,
                avg_order_value = excluded.avg_order_value,
                shipped_orders = excluded.shipped_orders,
                unfulfilled_orders = excluded.unfulfilled_orders,
                currency = excluded.currency;
            """;
        var pShopId = command.Parameters.Add("$shopId", SqliteType.Text);
        var pYearMonth = command.Parameters.Add("$yearMonth", SqliteType.Text);
        var pOrderCount = command.Parameters.Add("$orderCount", SqliteType.Integer);
        var pUnitsSold = command.Parameters.Add("$unitsSold", SqliteType.Integer);
        var pGrossRevenue = command.Parameters.Add("$grossRevenue", SqliteType.Real);
        var pAvgOrderValue = command.Parameters.Add("$avgOrderValue", SqliteType.Real);
        var pShippedOrders = command.Parameters.Add("$shippedOrders", SqliteType.Integer);
        var pUnfulfilledOrders = command.Parameters.Add("$unfulfilledOrders", SqliteType.Integer);
        var pCurrency = command.Parameters.Add("$currency", SqliteType.Text);

        foreach (var item in summaries)
        {
            pShopId.Value = item.ShopId;
            pYearMonth.Value = item.YearMonth;
            pOrderCount.Value = item.OrderCount;
            pUnitsSold.Value = item.UnitsSold;
            pGrossRevenue.Value = (double)item.GrossRevenue;
            pAvgOrderValue.Value = (double)item.AvgOrderValue;
            pShippedOrders.Value = item.ShippedOrders;
            pUnfulfilledOrders.Value = item.UnfulfilledOrders;
            pCurrency.Value = item.Currency;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EtsyMonthlyOrderSummary>> GetMonthlyOrderSummariesAsync(string shopId, int months = 12, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT year_month, order_count, units_sold, gross_revenue,
                   avg_order_value, shipped_orders, unfulfilled_orders, currency
            FROM monthly_order_summaries
            WHERE shop_id = $shopId
            ORDER BY year_month DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$limit", months);
        var result = new List<EtsyMonthlyOrderSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new EtsyMonthlyOrderSummary(
                shopId,
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4),
                reader.GetInt32(5),
                reader.GetInt32(6),
                reader.GetString(7)));
        }
        return result;
    }

    public async Task SaveListingTrafficDailyAsync(IReadOnlyCollection<EtsyListingTrafficRecord> records, CancellationToken cancellationToken = default)
    {
        if (records.Count == 0) return;
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO listing_traffic_daily (
                shop_id, listing_id, snapshot_date, title, views, favorites,
                views_today, favorites_today, units_sold_month, revenue_month,
                conversion_rate, image_url, listing_url
            ) VALUES (
                $shopId, $listingId, $snapshotDate, $title, $views, $favorites,
                $viewsToday, $favoritesToday, $unitsSoldMonth, $revenueMonth,
                $conversionRate, $imageUrl, $listingUrl
            )
            ON CONFLICT(shop_id, listing_id, snapshot_date) DO UPDATE SET
                title = excluded.title,
                views = excluded.views,
                favorites = excluded.favorites,
                views_today = excluded.views_today,
                favorites_today = excluded.favorites_today,
                units_sold_month = excluded.units_sold_month,
                revenue_month = excluded.revenue_month,
                conversion_rate = excluded.conversion_rate,
                image_url = excluded.image_url,
                listing_url = excluded.listing_url;
            """;
        var pShopId = command.Parameters.Add("$shopId", SqliteType.Text);
        var pListingId = command.Parameters.Add("$listingId", SqliteType.Integer);
        var pSnapshotDate = command.Parameters.Add("$snapshotDate", SqliteType.Text);
        var pTitle = command.Parameters.Add("$title", SqliteType.Text);
        var pViews = command.Parameters.Add("$views", SqliteType.Integer);
        var pFavorites = command.Parameters.Add("$favorites", SqliteType.Integer);
        var pViewsToday = command.Parameters.Add("$viewsToday", SqliteType.Integer);
        var pFavoritesToday = command.Parameters.Add("$favoritesToday", SqliteType.Integer);
        var pUnitsSoldMonth = command.Parameters.Add("$unitsSoldMonth", SqliteType.Integer);
        var pRevenueMonth = command.Parameters.Add("$revenueMonth", SqliteType.Real);
        var pConversionRate = command.Parameters.Add("$conversionRate", SqliteType.Real);
        var pImageUrl = command.Parameters.Add("$imageUrl", SqliteType.Text);
        var pListingUrl = command.Parameters.Add("$listingUrl", SqliteType.Text);

        foreach (var item in records)
        {
            pShopId.Value = item.ShopId;
            pListingId.Value = item.ListingId;
            pSnapshotDate.Value = item.SnapshotDate;
            pTitle.Value = item.Title;
            pViews.Value = item.Views;
            pFavorites.Value = item.Favorites;
            pViewsToday.Value = item.ViewsToday;
            pFavoritesToday.Value = item.FavoritesToday;
            pUnitsSoldMonth.Value = item.UnitsSoldMonth;
            pRevenueMonth.Value = (double)item.RevenueMonth;
            pConversionRate.Value = (double)item.ConversionRate;
            pImageUrl.Value = item.ImageUrl;
            pListingUrl.Value = item.ListingUrl;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EtsyListingTrafficRecord>> GetListingTrafficAnalyticsAsync(string shopId, string? snapshotDate = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();

        if (string.IsNullOrWhiteSpace(snapshotDate))
        {
            command.CommandText = "SELECT MAX(snapshot_date) FROM listing_traffic_daily WHERE shop_id = $shopId;";
            command.Parameters.AddWithValue("$shopId", shopId);
            var maxObj = await command.ExecuteScalarAsync(cancellationToken);
            snapshotDate = maxObj is string str && !string.IsNullOrWhiteSpace(str) ? str : DateTime.UtcNow.ToString("yyyy-MM-dd");
            command.Parameters.Clear();
        }

        command.CommandText = """
            SELECT listing_id, snapshot_date, title, views, favorites,
                   views_today, favorites_today, units_sold_month, revenue_month,
                   conversion_rate, image_url, listing_url
            FROM listing_traffic_daily
            WHERE shop_id = $shopId AND snapshot_date = $snapshotDate
            ORDER BY views_today DESC, views DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$snapshotDate", snapshotDate);
        command.Parameters.AddWithValue("$limit", limit);

        var result = new List<EtsyListingTrafficRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new EtsyListingTrafficRecord(
                shopId,
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetInt32(6),
                reader.GetInt32(7),
                reader.GetDecimal(8),
                reader.GetDecimal(9),
                reader.GetString(10),
                reader.GetString(11)));
        }
        return result;
    }

    public async Task SaveChartSnapshotAsync(EtsyChartSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO chart_snapshots (
                shop_id, chart_type, period_start, period_end, image_png_base64, updated_at
            ) VALUES (
                $shopId, $chartType, $periodStart, $periodEnd, $image, $updatedAt
            )
            ON CONFLICT(shop_id, chart_type) DO UPDATE SET
                period_start = excluded.period_start,
                period_end = excluded.period_end,
                image_png_base64 = excluded.image_png_base64,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shopId", snapshot.ShopId);
        command.Parameters.AddWithValue("$chartType", snapshot.ChartType);
        command.Parameters.AddWithValue("$periodStart", snapshot.PeriodStart.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$periodEnd", snapshot.PeriodEnd.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$image", snapshot.ImagePngBase64);
        command.Parameters.AddWithValue("$updatedAt", snapshot.UpdatedAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EtsyChartSnapshot?> GetChartSnapshotAsync(string shopId, string chartType, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT period_start, period_end, image_png_base64, updated_at
            FROM chart_snapshots
            WHERE shop_id = $shopId AND chart_type = $chartType;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$chartType", chartType);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        return new EtsyChartSnapshot(
            shopId,
            chartType,
            ParseDate(reader.GetString(0)),
            ParseDate(reader.GetString(1)),
            reader.GetString(2),
            ParseDate(reader.GetString(3)));
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken) => await InitializeAsync(cancellationToken);

    private static DateTimeOffset ParseDate(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static void AddPayoutParameters(SqliteCommand command, EtsyBankPayout payout)
    {
        command.Parameters.AddWithValue("$shopId", payout.ShopId);
        command.Parameters.AddWithValue("$referenceId", payout.ReferenceId);
        command.Parameters.AddWithValue("$occurredAt", payout.OccurredAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$amount", (double)payout.Amount);
        command.Parameters.AddWithValue("$currency", payout.Currency);
        command.Parameters.AddWithValue("$rate", (object?)payout.ExchangeRateToTry ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", payout.Status);
        command.Parameters.AddWithValue("$description", payout.Description);
    }

    private const string UserSelectColumns =
        "id, username, email, password_hash, password_salt, role, assigned_shop_ids, monthly_ai_token_quota, used_ai_tokens, is_active, created_at, last_login_at, subscription_plan_id, subscription_status, subscription_expires_at";

    public async Task<AppUser?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {UserSelectColumns} FROM app_users WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return MapUser(reader);
    }

    public async Task<AppUser?> GetByUsernameOrEmailAsync(string identifier, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {UserSelectColumns} FROM app_users WHERE LOWER(username) = LOWER($id) OR LOWER(email) = LOWER($id);";
        command.Parameters.AddWithValue("$id", identifier.Trim());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return MapUser(reader);
    }

    public async Task<IReadOnlyList<AppUser>> GetAllUsersAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {UserSelectColumns} FROM app_users ORDER BY created_at DESC;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var users = new List<AppUser>();
        while (await reader.ReadAsync(cancellationToken))
        {
            users.Add(MapUser(reader));
        }
        return users;
    }

    public async Task CreateUserAsync(AppUser user, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO app_users (id, username, email, password_hash, password_salt, role, assigned_shop_ids, monthly_ai_token_quota, used_ai_tokens, is_active, created_at, last_login_at, subscription_plan_id, subscription_status, subscription_expires_at)
            VALUES ($id, $username, $email, $hash, $salt, $role, $shops, $quota, $usedTokens, $isActive, $createdAt, $lastLoginAt, $subPlanId, $subStatus, $subExpiresAt);
            """;
        command.Parameters.AddWithValue("$id", user.Id);
        command.Parameters.AddWithValue("$username", user.Username);
        command.Parameters.AddWithValue("$email", user.Email);
        command.Parameters.AddWithValue("$hash", user.PasswordHash);
        command.Parameters.AddWithValue("$salt", user.PasswordSalt);
        command.Parameters.AddWithValue("$role", user.Role);
        command.Parameters.AddWithValue("$shops", JsonSerializer.Serialize(user.AssignedShopIds));
        command.Parameters.AddWithValue("$quota", user.MonthlyAiTokenQuota);
        command.Parameters.AddWithValue("$usedTokens", user.UsedAiTokens);
        command.Parameters.AddWithValue("$isActive", user.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$createdAt", user.CreatedAt.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$lastLoginAt", (object?)user.LastLoginAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("$subPlanId", string.IsNullOrWhiteSpace(user.SubscriptionPlanId) ? "pro" : user.SubscriptionPlanId);
        command.Parameters.AddWithValue("$subStatus", string.IsNullOrWhiteSpace(user.SubscriptionStatus) ? "Active" : user.SubscriptionStatus);
        command.Parameters.AddWithValue("$subExpiresAt", (object?)user.SubscriptionExpiresAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateUserAsync(AppUser user, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE app_users SET
                email = $email,
                role = $role,
                assigned_shop_ids = $shops,
                monthly_ai_token_quota = $quota,
                used_ai_tokens = $usedTokens,
                is_active = $isActive,
                subscription_plan_id = $subPlanId,
                subscription_status = $subStatus,
                subscription_expires_at = $subExpiresAt
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", user.Id);
        command.Parameters.AddWithValue("$email", user.Email);
        command.Parameters.AddWithValue("$role", user.Role);
        command.Parameters.AddWithValue("$shops", JsonSerializer.Serialize(user.AssignedShopIds));
        command.Parameters.AddWithValue("$quota", user.MonthlyAiTokenQuota);
        command.Parameters.AddWithValue("$usedTokens", user.UsedAiTokens);
        command.Parameters.AddWithValue("$isActive", user.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$subPlanId", string.IsNullOrWhiteSpace(user.SubscriptionPlanId) ? "pro" : user.SubscriptionPlanId);
        command.Parameters.AddWithValue("$subStatus", string.IsNullOrWhiteSpace(user.SubscriptionStatus) ? "Active" : user.SubscriptionStatus);
        command.Parameters.AddWithValue("$subExpiresAt", (object?)user.SubscriptionExpiresAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdatePasswordAsync(string id, string passwordHash, string passwordSalt, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE app_users SET password_hash = $hash, password_salt = $salt WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$hash", passwordHash);
        command.Parameters.AddWithValue("$salt", passwordSalt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateLastLoginAsync(string id, DateTimeOffset lastLoginAt, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE app_users SET last_login_at = $lastLogin WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$lastLogin", lastLoginAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddAuditLogAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO audit_logs (user_id, username, action, details, ip_address, timestamp)
            VALUES ($userId, $username, $action, $details, $ip, $timestamp);
            """;
        command.Parameters.AddWithValue("$userId", entry.UserId);
        command.Parameters.AddWithValue("$username", entry.Username);
        command.Parameters.AddWithValue("$action", entry.Action);
        command.Parameters.AddWithValue("$details", (object?)entry.Details ?? DBNull.Value);
        command.Parameters.AddWithValue("$ip", (object?)entry.IpAddress ?? DBNull.Value);
        command.Parameters.AddWithValue("$timestamp", entry.Timestamp.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, user_id, username, action, details, ip_address, timestamp FROM audit_logs ORDER BY id DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var logs = new List<AuditLogEntry>();
        while (await reader.ReadAsync(cancellationToken))
        {
            logs.Add(new AuditLogEntry(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }
        return logs;
    }

    private static AppUser MapUser(SqliteDataReader reader)
    {
        var assignedShopsRaw = reader.GetString(6);
        List<string> shops;
        try
        {
            shops = JsonSerializer.Deserialize<List<string>>(assignedShopsRaw) ?? [];
        }
        catch
        {
            shops = [];
        }

        return new AppUser(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            shops,
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetInt32(9) == 1,
            DateTimeOffset.Parse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            reader.IsDBNull(11) ? null : DateTimeOffset.Parse(reader.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            reader.FieldCount > 12 && !reader.IsDBNull(12) ? reader.GetString(12) : "pro",
            reader.FieldCount > 13 && !reader.IsDBNull(13) ? reader.GetString(13) : "Active",
            reader.FieldCount > 14 && !reader.IsDBNull(14)
                ? DateTimeOffset.Parse(reader.GetString(14), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                : null);
    }

    public async Task<TelegramShopSettings?> GetTelegramSettingsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT shop_id, encrypted_bot_token, chat_id, is_enabled, notify_on_orders, notify_on_stock, daily_brief_enabled, updated_at
            FROM shop_telegram_settings
            WHERE shop_id = $shop_id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        var encryptedToken = reader.GetString(1);
        string maskedToken = string.Empty;
        if (!string.IsNullOrWhiteSpace(encryptedToken))
        {
            try
            {
                var decrypted = _protector.Unprotect(encryptedToken);
                maskedToken = MaskSecret(decrypted);
            }
            catch
            {
                maskedToken = "****";
            }
        }

        return new TelegramShopSettings(
            reader.GetString(0),
            maskedToken,
            reader.GetString(2),
            reader.GetInt32(3) == 1,
            reader.GetInt32(4) == 1,
            reader.GetInt32(5) == 1,
            reader.GetInt32(6) == 1,
            DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    public async Task<TelegramShopSettings> SaveTelegramSettingsAsync(SaveTelegramSettingsRequest request, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);

        string encryptedToken = string.Empty;
        if (string.IsNullOrWhiteSpace(request.BotToken) || request.BotToken.Contains("..."))
        {
            await using var selectCmd = connection.CreateCommand();
            selectCmd.CommandText = "SELECT encrypted_bot_token FROM shop_telegram_settings WHERE shop_id = $shop_id LIMIT 1;";
            selectCmd.Parameters.AddWithValue("$shop_id", request.ShopId);
            var res = await selectCmd.ExecuteScalarAsync(cancellationToken);
            if (res is string existing) encryptedToken = existing;
        }
        else
        {
            encryptedToken = _protector.Protect(request.BotToken.Trim());
        }

        var updatedAt = DateTimeOffset.UtcNow;
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shop_telegram_settings(shop_id, encrypted_bot_token, chat_id, is_enabled, notify_on_orders, notify_on_stock, daily_brief_enabled, updated_at)
            VALUES($shop_id, $token, $chat_id, $is_enabled, $orders, $stock, $brief, $updated_at)
            ON CONFLICT(shop_id) DO UPDATE SET
                encrypted_bot_token = excluded.encrypted_bot_token,
                chat_id = excluded.chat_id,
                is_enabled = excluded.is_enabled,
                notify_on_orders = excluded.notify_on_orders,
                notify_on_stock = excluded.notify_on_stock,
                daily_brief_enabled = excluded.daily_brief_enabled,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop_id", request.ShopId);
        command.Parameters.AddWithValue("$token", encryptedToken);
        command.Parameters.AddWithValue("$chat_id", request.ChatId.Trim());
        command.Parameters.AddWithValue("$is_enabled", request.IsEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$orders", request.NotifyOnOrders ? 1 : 0);
        command.Parameters.AddWithValue("$stock", request.NotifyOnStock ? 1 : 0);
        command.Parameters.AddWithValue("$brief", request.DailyBriefEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$updated_at", updatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        string maskedToken = string.Empty;
        if (!string.IsNullOrWhiteSpace(encryptedToken))
        {
            try
            {
                var decrypted = _protector.Unprotect(encryptedToken);
                maskedToken = MaskSecret(decrypted);
            }
            catch
            {
                maskedToken = "****";
            }
        }

        return new TelegramShopSettings(
            request.ShopId,
            maskedToken,
            request.ChatId,
            request.IsEnabled,
            request.NotifyOnOrders,
            request.NotifyOnStock,
            request.DailyBriefEnabled,
            updatedAt);
    }

    public async Task<IReadOnlyList<CarrierSessionRecord>> GetCarrierSessionsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT shop_id, carrier_id, encrypted_credentials, account_no, service_level, is_connected, updated_at
            FROM shop_carrier_sessions
            WHERE shop_id = $shop_id;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var list = new List<CarrierSessionRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var enc = reader.GetString(2);
            string masked = string.Empty;
            if (!string.IsNullOrWhiteSpace(enc))
            {
                try
                {
                    var dec = _protector.Unprotect(enc);
                    masked = MaskSecret(dec);
                }
                catch
                {
                    masked = "****";
                }
            }

            list.Add(new CarrierSessionRecord(
                reader.GetString(0),
                reader.GetString(1),
                masked,
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5) == 1,
                DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }
        return list;
    }

    public async Task<CarrierSessionRecord> SaveCarrierSessionAsync(SaveCarrierSessionRequest request, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);

        string encCredentials = string.Empty;
        if (string.IsNullOrWhiteSpace(request.Credentials) || request.Credentials.Contains("..."))
        {
            await using var selectCmd = connection.CreateCommand();
            selectCmd.CommandText = "SELECT encrypted_credentials FROM shop_carrier_sessions WHERE shop_id = $shop_id AND carrier_id = $carrier_id LIMIT 1;";
            selectCmd.Parameters.AddWithValue("$shop_id", request.ShopId);
            selectCmd.Parameters.AddWithValue("$carrier_id", request.CarrierId);
            var res = await selectCmd.ExecuteScalarAsync(cancellationToken);
            if (res is string existing) encCredentials = existing;
        }
        else
        {
            encCredentials = _protector.Protect(request.Credentials.Trim());
        }

        var updatedAt = DateTimeOffset.UtcNow;
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shop_carrier_sessions(shop_id, carrier_id, encrypted_credentials, account_no, service_level, is_connected, updated_at)
            VALUES($shop_id, $carrier_id, $enc, $account_no, $service_level, $is_connected, $updated_at)
            ON CONFLICT(shop_id, carrier_id) DO UPDATE SET
                encrypted_credentials = excluded.encrypted_credentials,
                account_no = excluded.account_no,
                service_level = excluded.service_level,
                is_connected = excluded.is_connected,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop_id", request.ShopId);
        command.Parameters.AddWithValue("$carrier_id", request.CarrierId);
        command.Parameters.AddWithValue("$enc", encCredentials);
        command.Parameters.AddWithValue("$account_no", request.AccountNo.Trim());
        command.Parameters.AddWithValue("$service_level", request.ServiceLevel.Trim());
        command.Parameters.AddWithValue("$is_connected", request.IsConnected ? 1 : 0);
        command.Parameters.AddWithValue("$updated_at", updatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        string masked = string.Empty;
        if (!string.IsNullOrWhiteSpace(encCredentials))
        {
            try
            {
                var dec = _protector.Unprotect(encCredentials);
                masked = MaskSecret(dec);
            }
            catch
            {
                masked = "****";
            }
        }

        return new CarrierSessionRecord(
            request.ShopId,
            request.CarrierId,
            masked,
            request.AccountNo,
            request.ServiceLevel,
            request.IsConnected,
            updatedAt);
    }

    public async Task<EtsyAppCredentialsRecord?> GetEtsyAppCredentialsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT shop_id, encrypted_keystring, encrypted_shared_secret, redirect_uri, updated_at
            FROM etsy_app_credentials
            WHERE shop_id = $shop_id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        var encKey = reader.GetString(1);
        var encSecret = reader.GetString(2);
        string maskedKey = string.Empty;
        string maskedSecret = string.Empty;

        if (!string.IsNullOrWhiteSpace(encKey))
        {
            try { maskedKey = MaskSecret(_protector.Unprotect(encKey)); }
            catch { maskedKey = "****"; }
        }

        if (!string.IsNullOrWhiteSpace(encSecret))
        {
            try { maskedSecret = MaskSecret(_protector.Unprotect(encSecret)); }
            catch { maskedSecret = "****"; }
        }

        return new EtsyAppCredentialsRecord(
            reader.GetString(0),
            maskedKey,
            maskedSecret,
            reader.GetString(3),
            DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    public async Task<(string Keystring, string SharedSecret, string RedirectUri)> GetRawEtsyAppCredentialsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT encrypted_keystring, encrypted_shared_secret, redirect_uri
            FROM etsy_app_credentials
            WHERE shop_id = $shop_id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return (string.Empty, string.Empty, string.Empty);

        var encKey = reader.GetString(0);
        var encSecret = reader.GetString(1);
        var redirectUri = reader.GetString(2);

        string rawKey = string.Empty;
        string rawSecret = string.Empty;

        if (!string.IsNullOrWhiteSpace(encKey))
        {
            try { rawKey = _protector.Unprotect(encKey); }
            catch { rawKey = string.Empty; }
        }

        if (!string.IsNullOrWhiteSpace(encSecret))
        {
            try { rawSecret = _protector.Unprotect(encSecret); }
            catch { rawSecret = string.Empty; }
        }

        return (rawKey, rawSecret, redirectUri);
    }

    public async Task<EtsyAppCredentialsRecord> SaveEtsyAppCredentialsAsync(SaveEtsyAppCredentialsRequest request, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);

        string encKey = string.Empty;
        string encSecret = string.Empty;

        // Existing lookup if masked or omitted
        await using (var selectCmd = connection.CreateCommand())
        {
            selectCmd.CommandText = "SELECT encrypted_keystring, encrypted_shared_secret FROM etsy_app_credentials WHERE shop_id = $shop_id LIMIT 1;";
            selectCmd.Parameters.AddWithValue("$shop_id", request.ShopId);
            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                encKey = reader.GetString(0);
                encSecret = reader.GetString(1);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Keystring) && !request.Keystring.Contains("..."))
        {
            encKey = _protector.Protect(request.Keystring.Trim());
        }

        if (!string.IsNullOrWhiteSpace(request.SharedSecret) && !request.SharedSecret.Contains("..."))
        {
            encSecret = _protector.Protect(request.SharedSecret.Trim());
        }

        var redirectUri = request.RedirectUri?.Trim() ?? string.Empty;
        var updatedAt = DateTimeOffset.UtcNow;

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO etsy_app_credentials(shop_id, encrypted_keystring, encrypted_shared_secret, redirect_uri, updated_at)
            VALUES($shop_id, $key, $secret, $redirect_uri, $updated_at)
            ON CONFLICT(shop_id) DO UPDATE SET
                encrypted_keystring = excluded.encrypted_keystring,
                encrypted_shared_secret = excluded.encrypted_shared_secret,
                redirect_uri = excluded.redirect_uri,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop_id", request.ShopId);
        command.Parameters.AddWithValue("$key", encKey);
        command.Parameters.AddWithValue("$secret", encSecret);
        command.Parameters.AddWithValue("$redirect_uri", redirectUri);
        command.Parameters.AddWithValue("$updated_at", updatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);

        string maskedKey = string.Empty;
        string maskedSecret = string.Empty;

        if (!string.IsNullOrWhiteSpace(encKey))
        {
            try { maskedKey = MaskSecret(_protector.Unprotect(encKey)); }
            catch { maskedKey = "****"; }
        }

        if (!string.IsNullOrWhiteSpace(encSecret))
        {
            try { maskedSecret = MaskSecret(_protector.Unprotect(encSecret)); }
            catch { maskedSecret = "****"; }
        }

        return new EtsyAppCredentialsRecord(request.ShopId, maskedKey, maskedSecret, redirectUri, updatedAt);
    }

    public async Task<IReadOnlyList<SavedListingAuditRecord>> GetListingAuditsAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT shop_id, listing_id, title, current_seo_score, optimized_seo_score, status, provider, model, result_json, audited_at
            FROM listing_ai_audits
            WHERE shop_id = $shop_id
            ORDER BY audited_at DESC;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var list = new List<SavedListingAuditRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new SavedListingAuditRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8),
                DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }
        return list;
    }

    public async Task SaveListingAuditAsync(SaveListingAuditRecordRequest request, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO listing_ai_audits(shop_id, listing_id, title, current_seo_score, optimized_seo_score, status, provider, model, result_json, audited_at)
            VALUES($shop_id, $listing_id, $title, $cur_seo, $opt_seo, $status, $provider, $model, $json, $audited_at)
            ON CONFLICT(shop_id, listing_id) DO UPDATE SET
                title = excluded.title,
                current_seo_score = excluded.current_seo_score,
                optimized_seo_score = excluded.optimized_seo_score,
                status = excluded.status,
                provider = excluded.provider,
                model = excluded.model,
                result_json = excluded.result_json,
                audited_at = excluded.audited_at;
            """;
        command.Parameters.AddWithValue("$shop_id", request.ShopId);
        command.Parameters.AddWithValue("$listing_id", request.ListingId);
        command.Parameters.AddWithValue("$title", request.Title);
        command.Parameters.AddWithValue("$cur_seo", request.CurrentSeoScore);
        command.Parameters.AddWithValue("$opt_seo", request.OptimizedSeoScore);
        command.Parameters.AddWithValue("$status", request.Status);
        command.Parameters.AddWithValue("$provider", request.Provider);
        command.Parameters.AddWithValue("$model", request.Model);
        command.Parameters.AddWithValue("$json", request.ResultJson);
        command.Parameters.AddWithValue("$audited_at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> GetAiSettingsJsonAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT settings_json FROM shop_ai_settings WHERE shop_id = $shop_id LIMIT 1;";
        command.Parameters.AddWithValue("$shop_id", shopId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result?.ToString();
    }

    public async Task SaveAiSettingsJsonAsync(string shopId, string settingsJson, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shop_ai_settings(shop_id, settings_json, updated_at)
            VALUES($shop_id, $json, $updated_at)
            ON CONFLICT(shop_id) DO UPDATE SET
                settings_json = excluded.settings_json,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        command.Parameters.AddWithValue("$json", settingsJson);
        command.Parameters.AddWithValue("$updated_at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> GetUserAiSettingsJsonAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureUserAiSettingsTableAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT encrypted_settings_json FROM user_ai_settings WHERE user_id = $user_id LIMIT 1;";
        command.Parameters.AddWithValue("$user_id", userId.Trim());
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result?.ToString();
    }

    public async Task SaveUserAiSettingsJsonAsync(string userId, string encryptedSettingsJson, string activeProvider = "Gemini", CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureUserAiSettingsTableAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO user_ai_settings(user_id, encrypted_settings_json, active_provider, updated_at)
            VALUES($user_id, $json, $provider, $updated_at)
            ON CONFLICT(user_id) DO UPDATE SET
                encrypted_settings_json = excluded.encrypted_settings_json,
                active_provider = excluded.active_provider,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$user_id", userId.Trim());
        command.Parameters.AddWithValue("$json", encryptedSettingsJson ?? "{}");
        command.Parameters.AddWithValue("$provider", string.IsNullOrWhiteSpace(activeProvider) ? "Gemini" : activeProvider.Trim());
        command.Parameters.AddWithValue("$updated_at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteUserAiSettingsAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureUserAiSettingsTableAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM user_ai_settings WHERE user_id = $user_id;";
        command.Parameters.AddWithValue("$user_id", userId.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureUserAiSettingsTableAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS user_ai_settings (
                user_id TEXT PRIMARY KEY,
                encrypted_settings_json TEXT NOT NULL DEFAULT '{}',
                active_provider TEXT NOT NULL DEFAULT 'Gemini',
                updated_at TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EtsyMarketPlace.Domain.Entities.UserNavlungoConnection?> GetUserNavlungoConnectionAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT user_id, environment, encrypted_access_token, encrypted_refresh_token,
                   access_token_expires_at_utc, store_id, store_name, ioss_number,
                   connection_status, last_error, connected_at_utc, updated_at_utc
            FROM user_navlungo_connections
            WHERE user_id = $user_id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$user_id", userId.Trim());
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        return new EtsyMarketPlace.Domain.Entities.UserNavlungoConnection
        {
            UserId = reader.GetString(0),
            Environment = reader.GetString(1),
            EncryptedAccessToken = reader.GetString(2),
            EncryptedRefreshToken = reader.GetString(3),
            AccessTokenExpiresAtUtc = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime(),
            StoreId = reader.GetString(5),
            StoreName = reader.GetString(6),
            IossNumber = reader.GetString(7),
            ConnectionStatus = reader.GetString(8),
            LastError = reader.IsDBNull(9) ? null : reader.GetString(9),
            ConnectedAtUtc = DateTime.Parse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime(),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime()
        };
    }

    public async Task SaveUserNavlungoConnectionAsync(EtsyMarketPlace.Domain.Entities.UserNavlungoConnection entity, CancellationToken cancellationToken = default)
    {
        if (entity is null || string.IsNullOrWhiteSpace(entity.UserId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO user_navlungo_connections(
                user_id, environment, encrypted_access_token, encrypted_refresh_token,
                access_token_expires_at_utc, store_id, store_name, ioss_number,
                connection_status, last_error, connected_at_utc, updated_at_utc)
            VALUES($user_id, $env, $acc, $ref, $exp, $store_id, $store_name, $ioss, $status, $err, $conn_at, $upd_at)
            ON CONFLICT(user_id) DO UPDATE SET
                environment = excluded.environment,
                encrypted_access_token = excluded.encrypted_access_token,
                encrypted_refresh_token = excluded.encrypted_refresh_token,
                access_token_expires_at_utc = excluded.access_token_expires_at_utc,
                store_id = excluded.store_id,
                store_name = excluded.store_name,
                ioss_number = excluded.ioss_number,
                connection_status = excluded.connection_status,
                last_error = excluded.last_error,
                updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$user_id", entity.UserId.Trim());
        cmd.Parameters.AddWithValue("$env", entity.Environment ?? "Qa");
        cmd.Parameters.AddWithValue("$acc", entity.EncryptedAccessToken ?? string.Empty);
        cmd.Parameters.AddWithValue("$ref", entity.EncryptedRefreshToken ?? string.Empty);
        cmd.Parameters.AddWithValue("$exp", entity.AccessTokenExpiresAtUtc.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$store_id", entity.StoreId ?? string.Empty);
        cmd.Parameters.AddWithValue("$store_name", entity.StoreName ?? string.Empty);
        cmd.Parameters.AddWithValue("$ioss", entity.IossNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$status", entity.ConnectionStatus ?? "Disconnected");
        cmd.Parameters.AddWithValue("$err", (object?)entity.LastError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$conn_at", entity.ConnectedAtUtc.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$upd_at", entity.UpdatedAtUtc.ToUniversalTime().ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteUserNavlungoConnectionAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM user_navlungo_connections WHERE user_id = $user_id;";
        cmd.Parameters.AddWithValue("$user_id", userId.Trim());
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EtsyMarketPlace.Domain.Entities.NavlungoAppConfigEntity?> GetNavlungoAppConfigAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, environment, client_id, encrypted_client_secret, callback_url, frontend_return_url, updated_at_utc
            FROM navlungo_app_configs
            WHERE id = 'default'
            LIMIT 1;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        return new EtsyMarketPlace.Domain.Entities.NavlungoAppConfigEntity
        {
            Id = reader.GetString(0),
            Environment = reader.GetString(1),
            ClientId = reader.GetString(2),
            EncryptedClientSecret = reader.GetString(3),
            CallbackUrl = reader.GetString(4),
            FrontendReturnUrl = reader.GetString(5),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime()
        };
    }

    public async Task SaveNavlungoAppConfigAsync(EtsyMarketPlace.Domain.Entities.NavlungoAppConfigEntity entity, CancellationToken cancellationToken = default)
    {
        if (entity is null) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO navlungo_app_configs(id, environment, client_id, encrypted_client_secret, callback_url, frontend_return_url, updated_at_utc)
            VALUES($id, $env, $cid, $csec, $cb, $ret, $upd)
            ON CONFLICT(id) DO UPDATE SET
                environment = excluded.environment,
                client_id = excluded.client_id,
                encrypted_client_secret = excluded.encrypted_client_secret,
                callback_url = excluded.callback_url,
                frontend_return_url = excluded.frontend_return_url,
                updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$id", string.IsNullOrWhiteSpace(entity.Id) ? "default" : entity.Id);
        cmd.Parameters.AddWithValue("$env", entity.Environment ?? "Qa");
        cmd.Parameters.AddWithValue("$cid", entity.ClientId ?? string.Empty);
        cmd.Parameters.AddWithValue("$csec", entity.EncryptedClientSecret ?? string.Empty);
        cmd.Parameters.AddWithValue("$cb", entity.CallbackUrl ?? string.Empty);
        cmd.Parameters.AddWithValue("$ret", entity.FrontendReturnUrl ?? "/orders");
        cmd.Parameters.AddWithValue("$upd", entity.UpdatedAtUtc.ToUniversalTime().ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureNavlungoTablesAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS user_navlungo_connections (
                user_id TEXT PRIMARY KEY,
                environment TEXT NOT NULL DEFAULT 'Qa',
                encrypted_access_token TEXT NOT NULL DEFAULT '',
                encrypted_refresh_token TEXT NOT NULL DEFAULT '',
                access_token_expires_at_utc TEXT NOT NULL,
                store_id TEXT NOT NULL DEFAULT '',
                store_name TEXT NOT NULL DEFAULT '',
                ioss_number TEXT NOT NULL DEFAULT '',
                connection_status TEXT NOT NULL DEFAULT 'Disconnected',
                last_error TEXT NULL,
                connected_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS navlungo_app_configs (
                id TEXT PRIMARY KEY,
                environment TEXT NOT NULL DEFAULT 'Qa',
                client_id TEXT NOT NULL DEFAULT '',
                encrypted_client_secret TEXT NOT NULL DEFAULT '',
                callback_url TEXT NOT NULL DEFAULT '',
                frontend_return_url TEXT NOT NULL DEFAULT '/orders',
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS user_navlungo_shipping_credentials (
                user_id TEXT PRIMARY KEY,
                environment TEXT NOT NULL DEFAULT 'Qa',
                client_id TEXT NOT NULL DEFAULT '',
                encrypted_client_secret TEXT NOT NULL DEFAULT '',
                encrypted_sender_address_json TEXT NOT NULL DEFAULT '{}',
                is_verified INTEGER NOT NULL DEFAULT 0,
                last_tested_at_utc TEXT NULL,
                last_error TEXT NULL,
                updated_at_utc TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EtsyMarketPlace.Domain.Entities.UserNavlungoShippingCredential?> GetUserNavlungoShippingCredentialAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT user_id, environment, client_id, encrypted_client_secret, encrypted_sender_address_json,
                   is_verified, last_tested_at_utc, last_error, updated_at_utc
            FROM user_navlungo_shipping_credentials
            WHERE user_id = $user_id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$user_id", userId.Trim());
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;

        return new EtsyMarketPlace.Domain.Entities.UserNavlungoShippingCredential
        {
            UserId = reader.GetString(0),
            Environment = reader.GetString(1),
            ClientId = reader.GetString(2),
            EncryptedClientSecret = reader.GetString(3),
            EncryptedSenderAddressJson = reader.GetString(4),
            IsVerified = reader.GetInt32(5) != 0,
            LastTestedAtUtc = reader.IsDBNull(6) ? null : DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime(),
            LastError = reader.IsDBNull(7) ? null : reader.GetString(7),
            UpdatedAtUtc = DateTime.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime()
        };
    }

    public async Task SaveUserNavlungoShippingCredentialAsync(EtsyMarketPlace.Domain.Entities.UserNavlungoShippingCredential entity, CancellationToken cancellationToken = default)
    {
        if (entity is null || string.IsNullOrWhiteSpace(entity.UserId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO user_navlungo_shipping_credentials(
                user_id, environment, client_id, encrypted_client_secret, encrypted_sender_address_json,
                is_verified, last_tested_at_utc, last_error, updated_at_utc)
            VALUES($uid, $env, $cid, $sec, $sender, $ver, $tested, $err, $upd)
            ON CONFLICT(user_id) DO UPDATE SET
                environment = excluded.environment,
                client_id = excluded.client_id,
                encrypted_client_secret = excluded.encrypted_client_secret,
                encrypted_sender_address_json = excluded.encrypted_sender_address_json,
                is_verified = excluded.is_verified,
                last_tested_at_utc = excluded.last_tested_at_utc,
                last_error = excluded.last_error,
                updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$uid", entity.UserId.Trim());
        cmd.Parameters.AddWithValue("$env", entity.Environment ?? "Qa");
        cmd.Parameters.AddWithValue("$cid", entity.ClientId ?? string.Empty);
        cmd.Parameters.AddWithValue("$sec", entity.EncryptedClientSecret ?? string.Empty);
        cmd.Parameters.AddWithValue("$sender", entity.EncryptedSenderAddressJson ?? "{}");
        cmd.Parameters.AddWithValue("$ver", entity.IsVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("$tested", entity.LastTestedAtUtc.HasValue ? entity.LastTestedAtUtc.Value.ToUniversalTime().ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$err", (object?)entity.LastError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$upd", entity.UpdatedAtUtc.ToUniversalTime().ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteUserNavlungoShippingCredentialAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await EnsureNavlungoTablesAsync(connection, cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM user_navlungo_shipping_credentials WHERE user_id = $uid;";
        cmd.Parameters.AddWithValue("$uid", userId.Trim());
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string MaskSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return string.Empty;
        if (secret.Length <= 8) return "****";
        return $"{secret[..4]}...{secret[^4..]}";
    }

    public async Task<string?> GetPaymentReserveSnapshotJsonAsync(string shopId, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT snapshot_json FROM shop_payment_reserve WHERE shop_id = $shop_id LIMIT 1;";
        command.Parameters.AddWithValue("$shop_id", shopId);
        try
        {
            var result = await command.ExecuteScalarAsync(cancellationToken);
            return result?.ToString();
        }
        catch
        {
            return null;
        }
    }

    public async Task SavePaymentReserveSnapshotJsonAsync(string shopId, string snapshotJson, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var createCmd = connection.CreateCommand();
        createCmd.CommandText = """
            CREATE TABLE IF NOT EXISTS shop_payment_reserve (
                shop_id TEXT PRIMARY KEY,
                snapshot_json TEXT NOT NULL DEFAULT '',
                updated_at TEXT NOT NULL
            );
            """;
        await createCmd.ExecuteNonQueryAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shop_payment_reserve(shop_id, snapshot_json, updated_at)
            VALUES($shop_id, $json, $updated_at)
            ON CONFLICT(shop_id) DO UPDATE SET
                snapshot_json = excluded.snapshot_json,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop_id", shopId);
        command.Parameters.AddWithValue("$json", snapshotJson);
        command.Parameters.AddWithValue("$updated_at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<EtsySyncWatermark?> GetWatermarkAsync(string shopId, string datasetKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || string.IsNullOrWhiteSpace(datasetKey))
            return null;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT min_synced_unix, max_synced_unix, last_delta_sync_unix
            FROM etsy_sync_watermarks
            WHERE shop_id = $shopId AND dataset_key = $datasetKey
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$datasetKey", datasetKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new EtsySyncWatermark(
            shopId,
            datasetKey,
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2));
    }

    public async Task SaveWatermarkAsync(EtsySyncWatermark watermark, CancellationToken cancellationToken = default)
    {
        if (watermark is null || string.IsNullOrWhiteSpace(watermark.ShopId) || string.IsNullOrWhiteSpace(watermark.DatasetKey))
            return;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO etsy_sync_watermarks(shop_id, dataset_key, min_synced_unix, max_synced_unix, last_delta_sync_unix, updated_at)
            VALUES($shopId, $datasetKey, $minUnix, $maxUnix, $lastSyncUnix, $updatedAt)
            ON CONFLICT(shop_id, dataset_key) DO UPDATE SET
                min_synced_unix = MIN(etsy_sync_watermarks.min_synced_unix, excluded.min_synced_unix),
                max_synced_unix = MAX(etsy_sync_watermarks.max_synced_unix, excluded.max_synced_unix),
                last_delta_sync_unix = excluded.last_delta_sync_unix,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shopId", watermark.ShopId);
        command.Parameters.AddWithValue("$datasetKey", watermark.DatasetKey);
        command.Parameters.AddWithValue("$minUnix", watermark.MinSyncedUnix);
        command.Parameters.AddWithValue("$maxUnix", watermark.MaxSyncedUnix);
        command.Parameters.AddWithValue("$lastSyncUnix", watermark.LastDeltaSyncUnix);
        command.Parameters.AddWithValue("$updatedAt", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetRawLedgerJsonByRangeAsync(
        string shopId,
        long minCreatedUnix,
        long maxCreatedUnix,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId))
            return Array.Empty<string>();

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT raw_json
            FROM etsy_ledger_entries_cache
            WHERE shop_id = $shopId AND created_unix >= $minUnix AND created_unix <= $maxUnix
            ORDER BY created_unix DESC, entry_id DESC;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$minUnix", minCreatedUnix);
        command.Parameters.AddWithValue("$maxUnix", maxCreatedUnix);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(reader.GetString(0));
        }
        return items;
    }

    public async Task UpsertRawLedgerItemsAsync(
        string shopId,
        IReadOnlyCollection<EtsyCachedRawItem> items,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || items is null || items.Count == 0)
            return;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var updatedAt = DateTimeOffset.UtcNow.ToString("O");

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.ItemId) || string.IsNullOrWhiteSpace(item.RawJson))
                continue;

            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO etsy_ledger_entries_cache(shop_id, entry_id, created_unix, raw_json, updated_at)
                VALUES($shopId, $entryId, $createdUnix, $rawJson, $updatedAt)
                ON CONFLICT(shop_id, entry_id) DO UPDATE SET
                    created_unix = excluded.created_unix,
                    raw_json = excluded.raw_json,
                    updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("$shopId", shopId);
            command.Parameters.AddWithValue("$entryId", item.ItemId);
            command.Parameters.AddWithValue("$createdUnix", item.CreatedUnix);
            command.Parameters.AddWithValue("$rawJson", item.RawJson);
            command.Parameters.AddWithValue("$updatedAt", updatedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetRawReceiptsJsonByRangeAsync(
        string shopId,
        long minCreatedUnix,
        long maxCreatedUnix,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId))
            return Array.Empty<string>();

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT raw_json
            FROM etsy_receipts_cache
            WHERE shop_id = $shopId AND created_unix >= $minUnix AND created_unix <= $maxUnix
            ORDER BY created_unix DESC, receipt_id DESC;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$minUnix", minCreatedUnix);
        command.Parameters.AddWithValue("$maxUnix", maxCreatedUnix);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var items = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(reader.GetString(0));
        }
        return items;
    }

    public async Task<string?> GetRawReceiptJsonByIdAsync(
        string shopId,
        long receiptId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || receiptId <= 0)
            return null;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT raw_json
            FROM etsy_receipts_cache
            WHERE shop_id = $shopId AND receipt_id = $receiptId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$shopId", shopId);
        command.Parameters.AddWithValue("$receiptId", receiptId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result?.ToString();
    }

    public async Task UpsertRawReceiptsAsync(
        string shopId,
        IReadOnlyCollection<EtsyCachedRawItem> items,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || items is null || items.Count == 0)
            return;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var updatedAt = DateTimeOffset.UtcNow.ToString("O");

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.RawJson) ||
                !long.TryParse(item.ItemId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var receiptId) ||
                receiptId <= 0)
                continue;

            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO etsy_receipts_cache(shop_id, receipt_id, created_unix, updated_unix, raw_json, updated_at)
                VALUES($shopId, $receiptId, $createdUnix, $updatedUnix, $rawJson, $updatedAt)
                ON CONFLICT(shop_id, receipt_id) DO UPDATE SET
                    created_unix = excluded.created_unix,
                    updated_unix = excluded.updated_unix,
                    raw_json = excluded.raw_json,
                    updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("$shopId", shopId);
            command.Parameters.AddWithValue("$receiptId", receiptId);
            command.Parameters.AddWithValue("$createdUnix", item.CreatedUnix);
            command.Parameters.AddWithValue("$updatedUnix", item.UpdatedUnix);
            command.Parameters.AddWithValue("$rawJson", item.RawJson);
            command.Parameters.AddWithValue("$updatedAt", updatedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, long>> GetLedgerReceiptMappingsAsync(
        string shopId,
        IReadOnlyCollection<long> ledgerEntryIds,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<long, long>();
        if (string.IsNullOrWhiteSpace(shopId) || ledgerEntryIds is null || ledgerEntryIds.Count == 0)
            return result;

        var validIds = ledgerEntryIds.Where(id => id > 0).Distinct().ToList();
        if (validIds.Count == 0)
            return result;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);

        foreach (var chunk in validIds.Chunk(200))
        {
            await using var command = connection.CreateCommand();
            var paramNames = new List<string>(chunk.Length);
            for (var i = 0; i < chunk.Length; i++)
            {
                var pName = $"$id{i}";
                paramNames.Add(pName);
                command.Parameters.AddWithValue(pName, chunk[i]);
            }

            command.CommandText = $"""
                SELECT ledger_entry_id, receipt_id
                FROM etsy_ledger_receipt_map
                WHERE shop_id = $shopId AND ledger_entry_id IN ({string.Join(",", paramNames)});
                """;
            command.Parameters.AddWithValue("$shopId", shopId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var entryId = reader.GetInt64(0);
                var receiptId = reader.GetInt64(1);
                if (entryId > 0 && receiptId > 0)
                {
                    result[entryId] = receiptId;
                }
            }
        }

        return result;
    }

    public async Task UpsertLedgerReceiptMappingsAsync(
        string shopId,
        IReadOnlyDictionary<long, long> mappings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(shopId) || mappings is null || mappings.Count == 0)
            return;

        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var updatedAt = DateTimeOffset.UtcNow.ToString("O");

        foreach (var (ledgerEntryId, receiptId) in mappings)
        {
            if (ledgerEntryId <= 0 || receiptId <= 0)
                continue;

            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO etsy_ledger_receipt_map(shop_id, ledger_entry_id, receipt_id, updated_at)
                VALUES($shopId, $entryId, $receiptId, $updatedAt)
                ON CONFLICT(shop_id, ledger_entry_id) DO UPDATE SET
                    receipt_id = excluded.receipt_id,
                    updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("$shopId", shopId);
            command.Parameters.AddWithValue("$entryId", ledgerEntryId);
            command.Parameters.AddWithValue("$receiptId", receiptId);
            command.Parameters.AddWithValue("$updatedAt", updatedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        _schemaLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
