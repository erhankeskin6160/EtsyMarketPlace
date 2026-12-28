using EtsyMarketPlace.Domain.Accounting;
using EtsyMarketPlace.Domain.Accounting.Entities;
using EtsyMarketPlace.Domain.Entities;
using EtsyMarketPlace.Domain.Subscriptions.Entities;
using EtsyMarketPlace.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EtsyMarketPlace.Infrastructure.Database.Postgres;

/// <summary>
/// PostgreSQL tabanlı EtsyMarketPlace Entity Framework Core + ASP.NET Core Identity Veritabanı Bağlamı.
/// </summary>
public class EtsyMarketPlaceDbContext : IdentityDbContext<ApplicationIdentityUser, IdentityRole, string>
{
    public EtsyMarketPlaceDbContext(DbContextOptions<EtsyMarketPlaceDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Eski özel kullanıcı tablosu (app_users) — yalnızca mevcut verilerin tek seferlik
    /// ASP.NET Core Identity (AspNetUsers) göçü için korunmaktadır.
    /// </summary>
    public DbSet<AppUser> LegacyUsers => Set<AppUser>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ShopConnection> ShopConnections => Set<ShopConnection>();
    public DbSet<OAuthToken> OAuthTokens => Set<OAuthToken>();
    public DbSet<EtsyAppCredential> EtsyAppCredentials => Set<EtsyAppCredential>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<BankPayout> BankPayouts => Set<BankPayout>();
    public DbSet<FinancialTransaction> FinancialTransactions => Set<FinancialTransaction>();
    public DbSet<OrderCost> OrderCosts => Set<OrderCost>();
    public DbSet<MonthlyOrderSummary> MonthlyOrderSummaries => Set<MonthlyOrderSummary>();
    public DbSet<ListingTrafficDaily> ListingTrafficDailies => Set<ListingTrafficDaily>();
    public DbSet<ListingAiAudit> ListingAiAudits => Set<ListingAiAudit>();
    public DbSet<ShopTelegramSetting> ShopTelegramSettings => Set<ShopTelegramSetting>();
    public DbSet<ShopCarrierSession> ShopCarrierSessions => Set<ShopCarrierSession>();
    public DbSet<ShopAiSetting> ShopAiSettings => Set<ShopAiSetting>();
    public DbSet<UserAiSetting> UserAiSettings => Set<UserAiSetting>();
    public DbSet<UserNavlungoConnection> UserNavlungoConnections => Set<UserNavlungoConnection>();
    public DbSet<NavlungoAppConfigEntity> NavlungoAppConfigs => Set<NavlungoAppConfigEntity>();
    public DbSet<UserNavlungoShippingCredential> UserNavlungoShippingCredentials => Set<UserNavlungoShippingCredential>();
    public DbSet<ChartSnapshot> ChartSnapshots => Set<ChartSnapshot>();
    public DbSet<OrderAddress> OrderAddresses => Set<OrderAddress>();
    public DbSet<ListingAbTest> ListingAbTests => Set<ListingAbTest>();
    public DbSet<BatchQueueItemEntity> BatchQueueItems => Set<BatchQueueItemEntity>();
    public DbSet<ListingRevisionSnapshotEntity> ListingRevisionSnapshots => Set<ListingRevisionSnapshotEntity>();
    public DbSet<AiUsageRecordEntity> AiUsageHistory => Set<AiUsageRecordEntity>();
    public DbSet<TrackingItemEntity> TrackingItems => Set<TrackingItemEntity>();
    public DbSet<TrackingSnapshotEntity> TrackingSnapshots => Set<TrackingSnapshotEntity>();
    public DbSet<OperatingExpenseEntry> AccountingOperatingExpenses => Set<OperatingExpenseEntry>();
    public DbSet<FixedAssetItem> AccountingFixedAssets => Set<FixedAssetItem>();
    public DbSet<InventoryPeriodAdjustment> AccountingInventoryAdjustments => Set<InventoryPeriodAdjustment>();
    public DbSet<ShopAccountingProfile> AccountingShopProfiles => Set<ShopAccountingProfile>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<SubscriptionTransaction> SubscriptionTransactions => Set<SubscriptionTransaction>();
    public DbSet<PaymentGatewayConfig> PaymentGatewayConfigs => Set<PaymentGatewayConfig>();
    public DbSet<FastCreatorDraftEntity> FastCreatorDrafts => Set<FastCreatorDraftEntity>();
    public DbSet<FastCreatorDraftImageEntity> FastCreatorDraftImages => Set<FastCreatorDraftImageEntity>();
    public DbSet<FeatureFlagEntity> FeatureFlags => Set<FeatureFlagEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 0. ASP.NET Core Identity (ApplicationIdentityUser) özel alanları
        modelBuilder.Entity<ApplicationIdentityUser>(entity =>
        {
            entity.Property(e => e.PrimaryRole).HasColumnName("primary_role").HasMaxLength(50).HasDefaultValue("StoreOwner");
            entity.Property(e => e.AssignedShopIds).HasColumnName("assigned_shop_ids").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.MonthlyAiTokenQuota).HasColumnName("monthly_ai_token_quota").HasDefaultValue(500000);
            entity.Property(e => e.UsedAiTokens).HasColumnName("used_ai_tokens").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.SubscriptionPlanId).HasColumnName("subscription_plan_id").HasMaxLength(50).HasDefaultValue("pro");
            entity.Property(e => e.SubscriptionStatus).HasColumnName("subscription_status").HasMaxLength(30).HasDefaultValue("Active");
            entity.Property(e => e.SubscriptionExpiresAt).HasColumnName("subscription_expires_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LegacyPasswordHash).HasColumnName("legacy_password_hash").HasColumnType("text");
            entity.Property(e => e.LegacyPasswordSalt).HasColumnName("legacy_password_salt").HasColumnType("text");
        });

        // 1. Legacy AppUser (app_users - veri göçü uyumluluğu için korunur)
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.ToTable("app_users");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(128);
            entity.Property(e => e.Username).HasColumnName("username").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Email).HasColumnName("email").HasMaxLength(255).IsRequired();
            entity.Property(e => e.PasswordHash).HasColumnName("password_hash").IsRequired();
            entity.Property(e => e.PasswordSalt).HasColumnName("password_salt").IsRequired();
            entity.Property(e => e.Role).HasColumnName("role").HasMaxLength(50).HasDefaultValue("StoreOwner");
            entity.Property(e => e.AssignedShopIds).HasColumnName("assigned_shop_ids").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.MonthlyAiTokenQuota).HasColumnName("monthly_ai_token_quota").HasDefaultValue(500000);
            entity.Property(e => e.UsedAiTokens).HasColumnName("used_ai_tokens").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.SubscriptionPlanId).HasColumnName("subscription_plan_id").HasMaxLength(50).HasDefaultValue("pro");
            entity.Property(e => e.SubscriptionStatus).HasColumnName("subscription_status").HasMaxLength(30).HasDefaultValue("Active");
            entity.Property(e => e.SubscriptionExpiresAt).HasColumnName("subscription_expires_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => e.Username).IsUnique();
            entity.HasIndex(e => e.Email).IsUnique();
        });

        // 2. AuditLog
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Username).HasColumnName("username").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Action).HasColumnName("action").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Details).HasColumnName("details").HasColumnType("text");
            entity.Property(e => e.IpAddress).HasColumnName("ip_address").HasMaxLength(64);
            entity.Property(e => e.Timestamp).HasColumnName("timestamp").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => e.Timestamp);
            entity.HasIndex(e => e.UserId);
        });

        // 3. ShopConnection
        modelBuilder.Entity<ShopConnection>(entity =>
        {
            entity.ToTable("shop_connections");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ShopName).HasColumnName("shop_name").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).HasDefaultValue(string.Empty);
            entity.Property(e => e.LastSynchronizedAt).HasColumnName("last_synchronized_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        });

        // 4. OAuthToken
        modelBuilder.Entity<OAuthToken>(entity =>
        {
            entity.ToTable("oauth_tokens");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.AccessToken).HasColumnName("access_token").HasColumnType("text").IsRequired();
            entity.Property(e => e.RefreshToken).HasColumnName("refresh_token").HasColumnType("text").IsRequired();
            entity.Property(e => e.AccessTokenExpiresAt).HasColumnName("access_token_expires_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.TokenType).HasColumnName("token_type").HasMaxLength(50).HasDefaultValue("Bearer");

            entity.HasOne(e => e.Shop)
                .WithOne(s => s.OAuthToken)
                .HasForeignKey<OAuthToken>(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 5. EtsyAppCredential
        modelBuilder.Entity<EtsyAppCredential>(entity =>
        {
            entity.ToTable("etsy_app_credentials");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.EncryptedKeystring).HasColumnName("encrypted_keystring").HasColumnType("text");
            entity.Property(e => e.EncryptedSharedSecret).HasColumnName("encrypted_shared_secret").HasColumnType("text");
            entity.Property(e => e.RedirectUri).HasColumnName("redirect_uri").HasMaxLength(500);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithOne(s => s.AppCredential)
                .HasForeignKey<EtsyAppCredential>(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 6. SyncState
        modelBuilder.Entity<SyncState>(entity =>
        {
            entity.ToTable("sync_states");
            entity.HasKey(e => new { e.ShopId, e.DataType });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.DataType).HasColumnName("data_type").HasMaxLength(64);
            entity.Property(e => e.LastSuccessfulSyncAt).HasColumnName("last_successful_sync_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LastCursorAt).HasColumnName("last_cursor_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LastError).HasColumnName("last_error").HasColumnType("text");

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.SyncStates)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 7. BankPayout
        modelBuilder.Entity<BankPayout>(entity =>
        {
            entity.ToTable("bank_payouts");
            entity.HasKey(e => new { e.ShopId, e.ReferenceId });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ReferenceId).HasColumnName("reference_id").HasMaxLength(128);
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.Amount).HasColumnName("amount").HasPrecision(18, 4);
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).HasDefaultValue("USD");
            entity.Property(e => e.ExchangeRateToTry).HasColumnName("exchange_rate_to_try").HasPrecision(18, 4);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50);
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(500);

            entity.HasIndex(e => new { e.ShopId, e.OccurredAt });

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.BankPayouts)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 8. FinancialTransaction
        modelBuilder.Entity<FinancialTransaction>(entity =>
        {
            entity.ToTable("financial_transactions");
            entity.HasKey(e => new { e.ShopId, e.ReferenceId });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ReferenceId).HasColumnName("reference_id").HasMaxLength(128);
            entity.Property(e => e.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.GrossSales).HasColumnName("gross_sales").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.PlatformFees).HasColumnName("platform_fees").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.InternalAdsCost).HasColumnName("internal_ads_cost").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ExternalAdsCost).HasColumnName("external_ads_cost").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ProductCost).HasColumnName("product_cost").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ShippingCost).HasColumnName("shipping_cost").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.Refunds).HasColumnName("refunds").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).HasDefaultValue("USD");

            entity.HasIndex(e => new { e.ShopId, e.OccurredAt });

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.FinancialTransactions)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 9. OrderCost
        modelBuilder.Entity<OrderCost>(entity =>
        {
            entity.ToTable("order_costs");
            entity.HasKey(e => new { e.ShopId, e.OrderId });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.OrderId).HasColumnName("order_id").HasMaxLength(128);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).HasDefaultValue("USD");
            entity.Property(e => e.OrderTotal).HasColumnName("order_total").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ProductCost).HasColumnName("product_cost").HasPrecision(18, 4);
            entity.Property(e => e.ShippingCost).HasColumnName("shipping_cost").HasPrecision(18, 4);
            entity.Property(e => e.PackagingCost).HasColumnName("packaging_cost").HasPrecision(18, 4);
            entity.Property(e => e.AlertReason).HasColumnName("alert_reason").HasMaxLength(500);

            entity.HasIndex(e => new { e.ShopId, e.CreatedAt });

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.OrderCosts)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 10. MonthlyOrderSummary
        modelBuilder.Entity<MonthlyOrderSummary>(entity =>
        {
            entity.ToTable("monthly_order_summaries");
            entity.HasKey(e => new { e.ShopId, e.YearMonth });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.YearMonth).HasColumnName("year_month").HasMaxLength(7);
            entity.Property(e => e.OrderCount).HasColumnName("order_count").HasDefaultValue(0);
            entity.Property(e => e.UnitsSold).HasColumnName("units_sold").HasDefaultValue(0);
            entity.Property(e => e.GrossRevenue).HasColumnName("gross_revenue").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.AvgOrderValue).HasColumnName("avg_order_value").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ShippedOrders).HasColumnName("shipped_orders").HasDefaultValue(0);
            entity.Property(e => e.UnfulfilledOrders).HasColumnName("unfulfilled_orders").HasDefaultValue(0);
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).HasDefaultValue("USD");

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.MonthlyOrderSummaries)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 11. ListingTrafficDaily
        modelBuilder.Entity<ListingTrafficDaily>(entity =>
        {
            entity.ToTable("listing_traffic_daily");
            entity.HasKey(e => new { e.ShopId, e.ListingId, e.SnapshotDate });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ListingId).HasColumnName("listing_id");
            entity.Property(e => e.SnapshotDate).HasColumnName("snapshot_date").HasMaxLength(10);
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(500);
            entity.Property(e => e.Views).HasColumnName("views").HasDefaultValue(0);
            entity.Property(e => e.Favorites).HasColumnName("favorites").HasDefaultValue(0);
            entity.Property(e => e.ViewsToday).HasColumnName("views_today").HasDefaultValue(0);
            entity.Property(e => e.FavoritesToday).HasColumnName("favorites_today").HasDefaultValue(0);
            entity.Property(e => e.UnitsSoldMonth).HasColumnName("units_sold_month").HasDefaultValue(0);
            entity.Property(e => e.RevenueMonth).HasColumnName("revenue_month").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ConversionRate).HasColumnName("conversion_rate").HasPrecision(8, 4).HasDefaultValue(0m);
            entity.Property(e => e.ImageUrl).HasColumnName("image_url").HasMaxLength(1000);
            entity.Property(e => e.ListingUrl).HasColumnName("listing_url").HasMaxLength(1000);

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.ListingTrafficDailies)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 12. ListingAiAudit
        modelBuilder.Entity<ListingAiAudit>(entity =>
        {
            entity.ToTable("listing_ai_audits");
            entity.HasKey(e => new { e.ShopId, e.ListingId });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ListingId).HasColumnName("listing_id").HasMaxLength(64);
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(500);
            entity.Property(e => e.CurrentSeoScore).HasColumnName("current_seo_score").HasDefaultValue(0);
            entity.Property(e => e.OptimizedSeoScore).HasColumnName("optimized_seo_score").HasDefaultValue(0);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50);
            entity.Property(e => e.Provider).HasColumnName("provider").HasMaxLength(50);
            entity.Property(e => e.Model).HasColumnName("model").HasMaxLength(50);
            entity.Property(e => e.ResultJson).HasColumnName("result_json").HasColumnType("text").HasDefaultValue("{}");
            entity.Property(e => e.AuditedAt).HasColumnName("audited_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.ListingAiAudits)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 13. ShopTelegramSetting
        modelBuilder.Entity<ShopTelegramSetting>(entity =>
        {
            entity.ToTable("shop_telegram_settings");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.EncryptedBotToken).HasColumnName("encrypted_bot_token").HasColumnType("text");
            entity.Property(e => e.ChatId).HasColumnName("chat_id").HasMaxLength(100);
            entity.Property(e => e.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(false);
            entity.Property(e => e.NotifyOnOrders).HasColumnName("notify_on_orders").HasDefaultValue(true);
            entity.Property(e => e.NotifyOnStock).HasColumnName("notify_on_stock").HasDefaultValue(true);
            entity.Property(e => e.DailyBriefEnabled).HasColumnName("daily_brief_enabled").HasDefaultValue(true);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithOne(s => s.TelegramSetting)
                .HasForeignKey<ShopTelegramSetting>(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 14. ShopCarrierSession
        modelBuilder.Entity<ShopCarrierSession>(entity =>
        {
            entity.ToTable("shop_carrier_sessions");
            entity.HasKey(e => new { e.ShopId, e.CarrierId });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.CarrierId).HasColumnName("carrier_id").HasMaxLength(50);
            entity.Property(e => e.EncryptedCredentials).HasColumnName("encrypted_credentials").HasColumnType("text");
            entity.Property(e => e.AccountNo).HasColumnName("account_no").HasMaxLength(100);
            entity.Property(e => e.ServiceLevel).HasColumnName("service_level").HasMaxLength(100);
            entity.Property(e => e.IsConnected).HasColumnName("is_connected").HasDefaultValue(false);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithMany(s => s.CarrierSessions)
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 15. ShopAiSetting
        modelBuilder.Entity<ShopAiSetting>(entity =>
        {
            entity.ToTable("shop_ai_settings");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.SettingsJson).HasColumnName("settings_json").HasColumnType("text").HasDefaultValue("{}");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithOne(s => s.AiSetting)
                .HasForeignKey<ShopAiSetting>(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 15.1. UserAiSetting (Kullanıcı bazlı şifreli AI API anahtarları — AspNetUsers 1:1 FK)
        modelBuilder.Entity<UserAiSetting>(entity =>
        {
            entity.ToTable("user_ai_settings");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("user_id").HasColumnType("text");
            entity.Property(e => e.EncryptedSettingsJson).HasColumnName("encrypted_settings_json").HasColumnType("text").HasDefaultValue("{}");
            entity.Property(e => e.ActiveProvider).HasColumnName("active_provider").HasMaxLength(50).HasDefaultValue("Gemini");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne<ApplicationIdentityUser>()
                .WithOne()
                .HasForeignKey<UserAiSetting>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 16. ChartSnapshot
        modelBuilder.Entity<ChartSnapshot>(entity =>
        {
            entity.ToTable("chart_snapshots");
            entity.HasKey(e => new { e.ShopId, e.ChartType });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64);
            entity.Property(e => e.ChartType).HasColumnName("chart_type").HasMaxLength(50);
            entity.Property(e => e.PeriodStart).HasColumnName("period_start").HasMaxLength(30);
            entity.Property(e => e.PeriodEnd).HasColumnName("period_end").HasMaxLength(30);
            entity.Property(e => e.ImagePngBase64).HasColumnName("image_png_base64").HasColumnType("text");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");

            entity.HasOne(e => e.Shop)
                .WithMany()
                .HasForeignKey(e => e.ShopId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 17. OrderAddress
        modelBuilder.Entity<OrderAddress>(entity =>
        {
            entity.ToTable("order_addresses");
            entity.HasKey(e => e.ReceiptId);
            entity.Property(e => e.ReceiptId).HasColumnName("receipt_id");
            entity.Property(e => e.BuyerName).HasColumnName("buyer_name").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.BuyerEmail).HasColumnName("buyer_email").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.Phone).HasColumnName("phone").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.StreetAddress).HasColumnName("street_address").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.SecondAddress).HasColumnName("second_address").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.City).HasColumnName("city").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.State).HasColumnName("state").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.PostalCode).HasColumnName("postal_code").HasMaxLength(50).HasDefaultValue(string.Empty);
            entity.Property(e => e.CountryCode).HasColumnName("country_code").HasMaxLength(10).HasDefaultValue(string.Empty);
            entity.Property(e => e.CountryName).HasColumnName("country_name").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(50).HasDefaultValue(string.Empty);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");

            entity.Property(e => e.IossNumber).HasColumnName("ioss_number").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.ProductCostUsd).HasColumnName("product_cost_usd").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.ShippingCostUsd).HasColumnName("shipping_cost_usd").HasPrecision(18, 4).HasDefaultValue(0m);
            entity.Property(e => e.WeightKg).HasColumnName("weight_kg").HasDefaultValue(0.0);
            entity.Property(e => e.WidthCm).HasColumnName("width_cm").HasDefaultValue(0.0);
            entity.Property(e => e.LengthCm).HasColumnName("length_cm").HasDefaultValue(0.0);
            entity.Property(e => e.HeightCm).HasColumnName("height_cm").HasDefaultValue(0.0);
            entity.Property(e => e.GtipCode).HasColumnName("gtip_code").HasMaxLength(50).HasDefaultValue(string.Empty);
            entity.Property(e => e.SelectedCarrier).HasColumnName("selected_carrier").HasMaxLength(50).HasDefaultValue(string.Empty);
            entity.Property(e => e.CarrierServiceName).HasColumnName("carrier_service_name").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.TrackingCode).HasColumnName("tracking_code").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.LabelUrl).HasColumnName("label_url").HasColumnType("text").HasDefaultValue(string.Empty);

            entity.HasIndex(e => e.UpdatedAtUtc);
        });

        // 18. ListingAbTest
        modelBuilder.Entity<ListingAbTest>(entity =>
        {
            entity.ToTable("listing_ab_tests");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(128);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.ListingId).HasColumnName("listing_id").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.ListingTitle).HasColumnName("listing_title").HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.Property(e => e.ExperimentName).HasColumnName("experiment_name").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.VariantATitle).HasColumnName("variant_a_title").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.VariantBTitle).HasColumnName("variant_b_title").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.VariantATags).HasColumnName("variant_a_tags").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.VariantBTags).HasColumnName("variant_b_tags").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.VariantADescription).HasColumnName("variant_a_description").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.VariantBDescription).HasColumnName("variant_b_description").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.StartDate).HasColumnName("start_date").HasColumnType("timestamp with time zone");
            entity.Property(e => e.EndDate).HasColumnName("end_date").HasColumnType("timestamp with time zone");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("Active");
            entity.Property(e => e.BeforeViews).HasColumnName("before_views").HasDefaultValue(0);
            entity.Property(e => e.BeforeFavorites).HasColumnName("before_favorites").HasDefaultValue(0);
            entity.Property(e => e.BeforeSales).HasColumnName("before_sales").HasDefaultValue(0);
            entity.Property(e => e.AfterViews).HasColumnName("after_views").HasDefaultValue(0);
            entity.Property(e => e.AfterFavorites).HasColumnName("after_favorites").HasDefaultValue(0);
            entity.Property(e => e.AfterSales).HasColumnName("after_sales").HasDefaultValue(0);

            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.ListingId);
            entity.HasIndex(e => new { e.ShopId, e.CreatedAt });
        });

        // 19. BatchQueueItemEntity
        modelBuilder.Entity<BatchQueueItemEntity>(entity =>
        {
            entity.ToTable("batch_queue_items");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(128);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.ListingId).HasColumnName("listing_id").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.OriginalTitle).HasColumnName("original_title").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.OriginalDescription).HasColumnName("original_description").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.OriginalTags).HasColumnName("original_tags").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.TargetKeyword).HasColumnName("target_keyword").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(255).HasDefaultValue(string.Empty);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("Pending");
            entity.Property(e => e.OverallScore).HasColumnName("overall_score").HasDefaultValue(0);
            entity.Property(e => e.OptimizedTitle).HasColumnName("optimized_title").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.OptimizedDescription).HasColumnName("optimized_description").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.OptimizedTags).HasColumnName("optimized_tags").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.OptimizedMaterials).HasColumnName("optimized_materials").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.RiskWarnings).HasColumnName("risk_warnings").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.Issues).HasColumnName("issues").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.ProcessedAt).HasColumnName("processed_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message").HasColumnType("text");
            entity.Property(e => e.IsSyncedToEtsy).HasColumnName("is_synced_to_etsy").HasDefaultValue(false);
            entity.Property(e => e.SyncedAt).HasColumnName("synced_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.AbTestExperimentId).HasColumnName("ab_test_experiment_id");
            entity.Property(e => e.AbTestStatus).HasColumnName("ab_test_status").HasMaxLength(50);

            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => new { e.ShopId, e.Status });
        });

        // 19b. ListingRevisionSnapshotEntity (F1 Pre-Flight otomatik geri alma yedeği)
        modelBuilder.Entity<ListingRevisionSnapshotEntity>(entity =>
        {
            entity.ToTable("listing_revision_snapshots");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").IsRequired().HasMaxLength(64);
            entity.Property(e => e.ListingId).HasColumnName("listing_id");
            entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(128);
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(64).HasDefaultValue("update-listing");
            entity.Property(e => e.Title).HasColumnName("title").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.Description).HasColumnName("description").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.TagsJson).HasColumnName("tags_json").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.MaterialsJson).HasColumnName("materials_json").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.PriceUsd).HasColumnName("price_usd").HasPrecision(18, 2);
            entity.Property(e => e.Quantity).HasColumnName("quantity");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => new { e.ShopId, e.ListingId, e.CreatedAtUtc });
        });

        // 20. AiUsageRecordEntity
        modelBuilder.Entity<AiUsageRecordEntity>(entity =>
        {
            entity.ToTable("ai_usage_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.ModuleName).HasColumnName("module_name").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.Provider).HasColumnName("provider").HasMaxLength(50).HasDefaultValue(string.Empty);
            entity.Property(e => e.ModelName).HasColumnName("model_name").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.PromptTokens).HasColumnName("prompt_tokens").HasDefaultValue(0);
            entity.Property(e => e.CompletionTokens).HasColumnName("completion_tokens").HasDefaultValue(0);
            entity.Property(e => e.TotalTokens).HasColumnName("total_tokens").HasDefaultValue(0);
            entity.Property(e => e.CostUsd).HasColumnName("cost_usd").HasPrecision(18, 6).HasDefaultValue(0m);
            entity.Property(e => e.CostTry).HasColumnName("cost_try").HasPrecision(18, 6).HasDefaultValue(0m);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("Başarılı");
            entity.Property(e => e.Note).HasColumnName("note").HasColumnType("text");
            entity.Property(e => e.PromptTemplateVersion).HasColumnName("prompt_template_version").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.LatencyMs).HasColumnName("latency_ms").HasDefaultValue(0L);
            entity.Property(e => e.RepairIterations).HasColumnName("repair_iterations").HasDefaultValue(0);

            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.Provider);
        });

        // 21. TrackingItemEntity & TrackingSnapshotEntity
        modelBuilder.Entity<TrackingItemEntity>(entity =>
        {
            entity.ToTable("tracking_items");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(128);
            entity.Property(e => e.EntityType).HasColumnName("entity_type");
            entity.Property(e => e.ExternalKey).HasColumnName("external_key").HasMaxLength(128).IsRequired();
            entity.Property(e => e.DisplayName).HasColumnName("display_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.Url).HasColumnName("url").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => new { e.ShopId, e.EntityType, e.ExternalKey }).IsUnique();
            entity.HasIndex(e => e.ShopId);

            entity.HasMany(e => e.Snapshots)
                .WithOne(s => s.TrackingItem)
                .HasForeignKey(s => s.TrackingItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TrackingSnapshotEntity>(entity =>
        {
            entity.ToTable("tracking_snapshots");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.TrackingItemId).HasColumnName("tracking_item_id");
            entity.Property(e => e.CapturedAt).HasColumnName("captured_at").HasColumnType("timestamp with time zone");
            entity.Property(e => e.Price).HasColumnName("price").HasPrecision(18, 4);
            entity.Property(e => e.CurrencyCode).HasColumnName("currency_code").HasMaxLength(10).HasDefaultValue(string.Empty);
            entity.Property(e => e.Favorites).HasColumnName("favorites");
            entity.Property(e => e.Views).HasColumnName("views");
            entity.Property(e => e.ShopSales).HasColumnName("shop_sales");
            entity.Property(e => e.ReviewCount).HasColumnName("review_count");
            entity.Property(e => e.ReviewAverage).HasColumnName("review_average").HasPrecision(5, 2);
            entity.Property(e => e.SeoScore).HasColumnName("seo_score");
            entity.Property(e => e.MarketScore).HasColumnName("market_score");
            entity.Property(e => e.DemandScore).HasColumnName("demand_score");
            entity.Property(e => e.CompetitionScore).HasColumnName("competition_score");
            entity.Property(e => e.OpportunityScore).HasColumnName("opportunity_score");

            entity.HasIndex(e => e.TrackingItemId);
        });

        // 23. AccountingOperatingExpenses (TDHP 611–689 / KKEG 950 / Bağ-Kur 890)
        modelBuilder.Entity<OperatingExpenseEntry>(entity =>
        {
            entity.ToTable("accounting_operating_expenses");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").IsRequired().HasMaxLength(64);
            entity.Property(e => e.EntryDate).HasColumnName("entry_date");
            entity.Property(e => e.DocumentNo).HasColumnName("document_no").HasMaxLength(128);
            entity.Property(e => e.Category).HasColumnName("category").HasConversion<int>();
            entity.Property(e => e.Description).HasColumnName("description").IsRequired().HasMaxLength(512);
            entity.Property(e => e.Amount).HasColumnName("amount").HasPrecision(18, 4);
            entity.Property(e => e.Currency).HasColumnName("currency").IsRequired().HasMaxLength(8);
            entity.Property(e => e.ExchangeRateToTry).HasColumnName("exchange_rate_to_try").HasPrecision(18, 4);
            entity.Property(e => e.AmountTry).HasColumnName("amount_try").HasPrecision(18, 4);
            entity.Property(e => e.IsTaxDeductible).HasColumnName("is_tax_deductible");
            entity.Property(e => e.Frequency).HasColumnName("frequency").HasConversion<int>();
            entity.Property(e => e.RecurringEndDate).HasColumnName("recurring_end_date");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasIndex(e => new { e.ShopId, e.EntryDate });
        });

        // 24. AccountingFixedAssets (TDHP 253 / 255 / 257 Amortisman Kartları)
        modelBuilder.Entity<FixedAssetItem>(entity =>
        {
            entity.ToTable("accounting_fixed_assets");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.ShopId).HasColumnName("shop_id").IsRequired().HasMaxLength(64);
            entity.Property(e => e.AssetName).HasColumnName("asset_name").IsRequired().HasMaxLength(256);
            entity.Property(e => e.AssetAccountCode).HasColumnName("asset_account_code").IsRequired().HasMaxLength(16);
            entity.Property(e => e.ExpenseTargetCategory).HasColumnName("expense_target_category").HasConversion<int>();
            entity.Property(e => e.AcquisitionDate).HasColumnName("acquisition_date");
            entity.Property(e => e.AcquisitionCostTry).HasColumnName("acquisition_cost_try").HasPrecision(18, 4);
            entity.Property(e => e.SalvageValueTry).HasColumnName("salvage_value_try").HasPrecision(18, 4);
            entity.Property(e => e.UsefulLifeYears).HasColumnName("useful_life_years");
            entity.Property(e => e.Method).HasColumnName("method").HasConversion<int>();
            entity.Property(e => e.IsActive).HasColumnName("is_active");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasIndex(e => e.ShopId);
        });

        // 25. AccountingInventoryAdjustments (Aralıklı Envanter Dönem Sayımları)
        modelBuilder.Entity<InventoryPeriodAdjustment>(entity =>
        {
            entity.ToTable("accounting_inventory_adjustments");
            entity.HasKey(e => new { e.ShopId, e.Year, e.Month });
            entity.Property(e => e.ShopId).HasColumnName("shop_id").IsRequired().HasMaxLength(64);
            entity.Property(e => e.Year).HasColumnName("year");
            entity.Property(e => e.Month).HasColumnName("month");
            entity.Property(e => e.OpeningInventoryTry).HasColumnName("opening_inventory_try").HasPrecision(18, 4);
            entity.Property(e => e.GrossPurchasesTry).HasColumnName("gross_purchases_try").HasPrecision(18, 4);
            entity.Property(e => e.PurchaseReturnsAndDiscountsTry).HasColumnName("purchase_returns_and_discounts_try").HasPrecision(18, 4);
            entity.Property(e => e.ClosingInventoryTry).HasColumnName("closing_inventory_try").HasPrecision(18, 4);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(1000);
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // 26. AccountingShopProfiles (Mağaza TDHP Politikası & Genç Girişimci Profili)
        modelBuilder.Entity<ShopAccountingProfile>(entity =>
        {
            entity.ToTable("accounting_shop_profiles");
            entity.HasKey(e => e.ShopId);
            entity.Property(e => e.ShopId).HasColumnName("shop_id").IsRequired().HasMaxLength(64);
            entity.Property(e => e.CommissionTarget).HasColumnName("commission_target").HasConversion<int>();
            entity.Property(e => e.ShippingTarget).HasColumnName("shipping_target").HasConversion<int>();
            entity.Property(e => e.CanceledCostTarget).HasColumnName("canceled_cost_target").HasConversion<int>();
            entity.Property(e => e.InventoryMethod).HasColumnName("inventory_method").HasConversion<int>();
            entity.Property(e => e.TaxRegime).HasColumnName("tax_regime").HasConversion<int>();
            entity.Property(e => e.YoungEntrepreneurModeEnabled).HasColumnName("young_entrepreneur_mode_enabled");
            entity.Property(e => e.YoungEntrepreneurAnnualLimitTry).HasColumnName("young_entrepreneur_annual_limit_try").HasPrecision(18, 4);
            entity.Property(e => e.YoungEntrepreneurPriorUsedTry).HasColumnName("young_entrepreneur_prior_used_try").HasPrecision(18, 4);
            entity.Property(e => e.EExportExemptionRatePct).HasColumnName("e_export_exemption_rate_pct").HasPrecision(18, 4);
            entity.Property(e => e.CustomOrCorporateTaxRatePct).HasColumnName("custom_or_corporate_tax_rate_pct").HasPrecision(18, 4);
            entity.Property(e => e.CustomGvkBracketsJson).HasColumnName("custom_gvk_brackets_json").HasMaxLength(4000);
            entity.Property(e => e.IncludeFxSpreadAndExchangeDifference).HasColumnName("include_fx_spread_and_exchange_difference");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // 27. SubscriptionPlans (SaaS Abonelik Paketleri)
        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.ToTable("subscription_plans");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(50);
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Tagline).HasColumnName("tagline").HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.Property(e => e.BadgeText).HasColumnName("badge_text").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.AccentColor).HasColumnName("accent_color").HasMaxLength(32).HasDefaultValue("#38bdf8");
            entity.Property(e => e.MonthlyPriceUsd).HasColumnName("monthly_price_usd").HasPrecision(18, 2);
            entity.Property(e => e.YearlyPriceUsd).HasColumnName("yearly_price_usd").HasPrecision(18, 2);
            entity.Property(e => e.MonthlyPriceTry).HasColumnName("monthly_price_try").HasPrecision(18, 2);
            entity.Property(e => e.YearlyPriceTry).HasColumnName("yearly_price_try").HasPrecision(18, 2);
            entity.Property(e => e.MaxShops).HasColumnName("max_shops").HasDefaultValue(1);
            entity.Property(e => e.MonthlyAiTokenQuota).HasColumnName("monthly_ai_token_quota").HasDefaultValue(100000);
            entity.Property(e => e.MaxMonthlyAiListings).HasColumnName("max_monthly_ai_listings").HasDefaultValue(15);
            entity.Property(e => e.MaxBatchQueueSize).HasColumnName("max_batch_queue_size").HasDefaultValue(0);
            entity.Property(e => e.AllowedFeaturesJson).HasColumnName("allowed_features_json").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.IsPopular).HasColumnName("is_popular").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.DisplayOrder).HasColumnName("display_order").HasDefaultValue(1);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");
        });

        // 28. UserSubscriptions (Kullanıcı Abonelik Kayıtları)
        modelBuilder.Entity<UserSubscription>(entity =>
        {
            entity.ToTable("user_subscriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(128);
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.PlanId).HasColumnName("plan_id").HasMaxLength(50).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("Active");
            entity.Property(e => e.BillingCycle).HasColumnName("billing_cycle").HasMaxLength(20).HasDefaultValue("Monthly");
            entity.Property(e => e.StartDateUtc).HasColumnName("start_date_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.CurrentPeriodStartUtc).HasColumnName("current_period_start_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.CurrentPeriodEndUtc).HasColumnName("current_period_end_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.AutoRenew).HasColumnName("auto_renew").HasDefaultValue(true);
            entity.Property(e => e.CustomMaxShopsOverride).HasColumnName("custom_max_shops_override");
            entity.Property(e => e.CustomAiTokenQuotaOverride).HasColumnName("custom_ai_token_quota_override");
            entity.Property(e => e.PaymentProvider).HasColumnName("payment_provider").HasMaxLength(50).HasDefaultValue("StripeVirtualPos");
            entity.Property(e => e.LastSessionId).HasColumnName("last_session_id").HasMaxLength(128);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => e.UserId).IsUnique();
        });

        // 29. SubscriptionTransactions (Sanal POS & Fatura İşlemleri)
        modelBuilder.Entity<SubscriptionTransaction>(entity =>
        {
            entity.ToTable("subscription_transactions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(e => e.SessionId).HasColumnName("session_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Username).HasColumnName("username").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.PlanId).HasColumnName("plan_id").HasMaxLength(50).IsRequired();
            entity.Property(e => e.PlanName).HasColumnName("plan_name").HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.BillingCycle).HasColumnName("billing_cycle").HasMaxLength(20).HasDefaultValue("Monthly");
            entity.Property(e => e.AmountUsd).HasColumnName("amount_usd").HasPrecision(18, 2);
            entity.Property(e => e.AmountTry).HasColumnName("amount_try").HasPrecision(18, 2);
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).HasDefaultValue("USD");
            entity.Property(e => e.ExchangeRate).HasColumnName("exchange_rate").HasPrecision(18, 4);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(30).HasDefaultValue("Pending");
            entity.Property(e => e.PaymentProvider).HasColumnName("payment_provider").HasMaxLength(50).HasDefaultValue("StripeVirtualPos");
            entity.Property(e => e.CardMaskedNumber).HasColumnName("card_masked_number").HasMaxLength(32);
            entity.Property(e => e.CardHolderName).HasColumnName("card_holder_name").HasMaxLength(150);
            entity.Property(e => e.InvoiceNumber).HasColumnName("invoice_number").HasMaxLength(64).HasDefaultValue(string.Empty);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.PaidAtUtc).HasColumnName("paid_at_utc").HasColumnType("timestamp with time zone");

            entity.HasIndex(e => e.SessionId).IsUnique();
            entity.HasIndex(e => new { e.UserId, e.CreatedAtUtc });
        });

        // 30. PaymentGatewayConfigs (İyzico / PayTR / Stripe Ayarları)
        modelBuilder.Entity<PaymentGatewayConfig>(entity =>
        {
            entity.ToTable("payment_gateway_configs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(50);
            entity.Property(e => e.ActiveProvider).HasColumnName("active_provider").HasMaxLength(32).HasDefaultValue("Unconfigured");
            entity.Property(e => e.IsSandbox).HasColumnName("is_sandbox").HasDefaultValue(true);
            entity.Property(e => e.IyzicoApiKey).HasColumnName("iyzico_api_key").HasMaxLength(256).HasDefaultValue(string.Empty);
            entity.Property(e => e.IyzicoSecretKey).HasColumnName("iyzico_secret_key").HasMaxLength(512).HasDefaultValue(string.Empty);
            entity.Property(e => e.IyzicoBaseUrl).HasColumnName("iyzico_base_url").HasMaxLength(256).HasDefaultValue("https://sandbox-api.iyzipay.com");
            entity.Property(e => e.PaytrMerchantId).HasColumnName("paytr_merchant_id").HasMaxLength(128).HasDefaultValue(string.Empty);
            entity.Property(e => e.PaytrMerchantKey).HasColumnName("paytr_merchant_key").HasMaxLength(256).HasDefaultValue(string.Empty);
            entity.Property(e => e.PaytrMerchantSalt).HasColumnName("paytr_merchant_salt").HasMaxLength(256).HasDefaultValue(string.Empty);
            entity.Property(e => e.StripeSecretKey).HasColumnName("stripe_secret_key").HasMaxLength(512).HasDefaultValue(string.Empty);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");
        });

        // 31. UserNavlungoConnections (Kullanıcı bazlı şifreli Resmî Navlungo Store API OAuth2 bağlantısı)
        modelBuilder.Entity<UserNavlungoConnection>(entity =>
        {
            entity.ToTable("user_navlungo_connections");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("user_id").HasColumnType("text");
            entity.Property(e => e.Environment).HasColumnName("environment").HasMaxLength(20).HasDefaultValue("Qa");
            entity.Property(e => e.EncryptedAccessToken).HasColumnName("encrypted_access_token").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.EncryptedRefreshToken).HasColumnName("encrypted_refresh_token").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.AccessTokenExpiresAtUtc).HasColumnName("access_token_expires_at_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.StoreId).HasColumnName("store_id").HasMaxLength(128).HasDefaultValue(string.Empty);
            entity.Property(e => e.StoreName).HasColumnName("store_name").HasMaxLength(200).HasDefaultValue(string.Empty);
            entity.Property(e => e.IossNumber).HasColumnName("ioss_number").HasMaxLength(32).HasDefaultValue(string.Empty);
            entity.Property(e => e.ConnectionStatus).HasColumnName("connection_status").HasMaxLength(32).HasDefaultValue("Disconnected");
            entity.Property(e => e.LastError).HasColumnName("last_error").HasColumnType("text");
            entity.Property(e => e.ConnectedAtUtc).HasColumnName("connected_at_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");

            entity.HasOne<ApplicationIdentityUser>()
                .WithOne()
                .HasForeignKey<UserNavlungoConnection>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 32. NavlungoAppConfigs (Platform düzeyi şifreli Navlungo Store API uygulama kimlik bilgileri)
        modelBuilder.Entity<NavlungoAppConfigEntity>(entity =>
        {
            entity.ToTable("navlungo_app_configs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(50);
            entity.Property(e => e.Environment).HasColumnName("environment").HasMaxLength(20).HasDefaultValue("Qa");
            entity.Property(e => e.ClientId).HasColumnName("client_id").HasMaxLength(256).HasDefaultValue(string.Empty);
            entity.Property(e => e.EncryptedClientSecret).HasColumnName("encrypted_client_secret").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.CallbackUrl).HasColumnName("callback_url").HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.Property(e => e.FrontendReturnUrl).HasColumnName("frontend_return_url").HasMaxLength(256).HasDefaultValue("/orders");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");
        });

        // 33. UserNavlungoShippingCredentials (Kullanıcı bazlı şifreli Resmî Navlungo Shipping API client_credentials)
        modelBuilder.Entity<UserNavlungoShippingCredential>(entity =>
        {
            entity.ToTable("user_navlungo_shipping_credentials");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasColumnName("user_id").HasColumnType("text");
            entity.Property(e => e.Environment).HasColumnName("environment").HasMaxLength(20).HasDefaultValue("Qa");
            entity.Property(e => e.ClientId).HasColumnName("client_id").HasMaxLength(256).HasDefaultValue(string.Empty);
            entity.Property(e => e.EncryptedClientSecret).HasColumnName("encrypted_client_secret").HasColumnType("text").HasDefaultValue(string.Empty);
            entity.Property(e => e.EncryptedSenderAddressJson).HasColumnName("encrypted_sender_address_json").HasColumnType("text").HasDefaultValue("{}");
            entity.Property(e => e.IsVerified).HasColumnName("is_verified").HasDefaultValue(false);
            entity.Property(e => e.LastTestedAtUtc).HasColumnName("last_tested_at_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.LastError).HasColumnName("last_error").HasColumnType("text");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");

            entity.HasOne<ApplicationIdentityUser>()
                .WithOne()
                .HasForeignKey<UserNavlungoShippingCredential>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FastCreatorDraftEntity>(entity =>
        {
            entity.ToTable("fast_creator_drafts");
            entity.HasKey(e => new { e.UserId, e.Id });
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Id).HasColumnName("id").HasMaxLength(80).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
            entity.Property(e => e.DraftJson).HasColumnName("draft_json").HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");
            entity.HasIndex(e => new { e.UserId, e.UpdatedAtUtc });
            entity.HasOne<ApplicationIdentityUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FastCreatorDraftImageEntity>(entity =>
        {
            entity.ToTable("fast_creator_draft_images");
            entity.HasKey(e => new { e.UserId, e.DraftId, e.ImageId });
            entity.Property(e => e.UserId).HasColumnName("user_id").HasMaxLength(128).IsRequired();
            entity.Property(e => e.DraftId).HasColumnName("draft_id").HasMaxLength(80).IsRequired();
            entity.Property(e => e.ImageId).HasColumnName("image_id").HasMaxLength(80).IsRequired();
            entity.Property(e => e.FileName).HasColumnName("file_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Data).HasColumnName("data").HasColumnType("bytea").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone");
            entity.HasOne(e => e.Draft)
                .WithMany(e => e.Images)
                .HasForeignKey(e => new { e.UserId, e.DraftId })
                .HasPrincipalKey(e => new { e.UserId, e.Id })
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeatureFlagEntity>(entity =>
        {
            entity.ToTable("feature_flags");
            entity.HasKey(e => e.Key);
            entity.Property(e => e.Key).HasColumnName("key").HasMaxLength(100).IsRequired();
            entity.Property(e => e.DisplayName).HasColumnName("display_name").HasMaxLength(160).IsRequired();
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(60).IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasColumnType("text");
            entity.Property(e => e.RolloutMode).HasColumnName("rollout_mode").HasMaxLength(32).HasDefaultValue(FeatureFlagRolloutModes.Public).IsRequired();
            entity.Property(e => e.BetaUserIdsJson).HasColumnName("beta_user_ids_json").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.BetaShopIdsJson).HasColumnName("beta_shop_ids_json").HasColumnType("text").HasDefaultValue("[]");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by").HasMaxLength(128).HasDefaultValue("system");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
        });
    }
}
