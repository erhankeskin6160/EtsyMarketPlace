using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Application.AbTesting;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.AdminEnterprise;
using EtsyMarketPlace.Application.AdminOperations;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Application.Features.FastCreatorDrafts;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Application.ShopPerformance;
using EtsyMarketPlace.Application.ShopResearchAgent.Interfaces;
using EtsyMarketPlace.Application.Subscriptions;
using EtsyMarketPlace.Application.Taxonomy;
using EtsyMarketPlace.Application.Tracking;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Domain.Viral3DModels.Interfaces;
using EtsyMarketPlace.Infrastructure.Database.Migrations;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Identity;
using EtsyMarketPlace.Infrastructure.Persistence;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using EtsyMarketPlace.Infrastructure.ShopPerformance;
using EtsyMarketPlace.Infrastructure.ShopResearchAgent;
using EtsyMarketPlace.Infrastructure.Taxonomy;
using EtsyMarketPlace.Infrastructure.Viral3DModels.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EtsyMarketPlace.Api.Extensions;

public sealed record PersistenceBootstrapContext(
    string PostgreSqlConnectionString,
    string DataDirectory,
    string SqliteDatabasePath,
    string SqliteDatabaseDirectory);

public static class PersistenceServiceExtensions
{
    public static PersistenceBootstrapContext AddApiPersistenceServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var rawPgConnectionString = configuration.GetConnectionString("PostgreSql");
        var pgPasswordFallback = configuration["Database:PostgreSqlPassword"]
            ?? Environment.GetEnvironmentVariable("ETSYMARKETPLACE_POSTGRES_PASSWORD");
        var pgConnectionString = PostgreSqlConnectionStringNormalizer.ApplyPasswordIfMissing(
            rawPgConnectionString,
            pgPasswordFallback);

        var pgCircuitBreakerInterceptor = new PostgresCircuitBreakerConnectionInterceptor();
        services.AddDbContextFactory<EtsyMarketPlaceDbContext>(options =>
        {
            options.UseNpgsql(pgConnectionString);
            options.AddInterceptors(pgCircuitBreakerInterceptor);
        });
        services.AddScoped(sp =>
            sp.GetRequiredService<IDbContextFactory<EtsyMarketPlaceDbContext>>().CreateDbContext());
        services.AddScoped<PostgreSqlDataMigrator>();

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "EtsyMarketPlace");
        Directory.CreateDirectory(dataDir);

        var dataProtectionPath = Path.Combine(dataDir, "keys");
        Directory.CreateDirectory(dataProtectionPath);
        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));

        var configuredSqlitePath = Environment.ExpandEnvironmentVariables(
            configuration["EtsyIntegration:DatabasePath"] ?? string.Empty).Trim();
        var dbPath = string.IsNullOrWhiteSpace(configuredSqlitePath)
            ? Path.Combine(dataDir, "etsy-finance.db")
            : configuredSqlitePath;
        var dbPathDir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dbPathDir))
        {
            Directory.CreateDirectory(dbPathDir);
        }

        services.AddSingleton<ISqliteMigrationRunner, SqliteMigrationRunner>();
        services.AddSingleton<SqliteEtsyIntegrationStore>();
        services.AddSingleton<IEtsyRawDataCacheStore>(sp => sp.GetRequiredService<SqliteEtsyIntegrationStore>());
        services.AddSingleton<SqliteAccountingStore>();
        services.AddSingleton<SqliteSubscriptionStore>();
        services.AddMemoryCache();

        // ASP.NET Core Identity (Stateless JWT API uyumlu — cookie şeması çakışması olmadan AddIdentityCore)
        services
            .AddIdentityCore<ApplicationIdentityUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 6;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<EtsyMarketPlaceDbContext>()
            .AddDefaultTokenProviders();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserAccessor, HttpContextCurrentUserAccessor>();
        services.AddScoped<IIdentityAuthService, IdentityAuthService>();
        services.AddScoped<IEtsyTokenStore, EfPostgreSqlTokenStore>();
        services.AddScoped<IUserRepository, EfPostgreSqlUserRepository>();
        services.AddScoped<IShopSettingsRepository, EfPostgreSqlShopSettingsRepository>();
        services.AddScoped<IUserAiSettingsRepository, EfPostgreSqlUserAiSettingsRepository>();
        services.AddScoped<IAccountingRepository, EfPostgreSqlAccountingRepository>();
        services.AddScoped<ISubscriptionRepository, EfPostgreSqlSubscriptionRepository>();

        // PostgreSQL 16 EF Core Persistence & Unit of Work
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<EfPostgreSqlIntegrationRepository>();
        services.AddScoped<IEtsyIntegrationRepository>(sp => sp.GetRequiredService<EfPostgreSqlIntegrationRepository>());
        services.AddScoped<IEtsyReportingService>(sp => sp.GetRequiredService<EfPostgreSqlIntegrationRepository>());

        // İlanlar, A/B Testleri, Batch Queue, AI Usage, Tracking & Drafts
        services.AddScoped<IAbTestRepository, EfPostgreSqlAbTestRepository>();
        services.AddScoped<IAiUsageRepository, EfPostgreSqlAiUsageRepository>();
        services.AddScoped<IBatchQueueRepository, EfPostgreSqlBatchQueueRepository>();
        services.AddScoped<ITrackingRepository, EfPostgreSqlTrackingRepository>();
        services.AddScoped<IFastCreatorDraftRepository, EfPostgreSqlFastCreatorDraftRepository>();
        services.AddScoped<EtsyMarketPlace.Application.ListingOptimization.PreFlight.IListingRevisionSnapshotRepository, EfPostgreSqlListingRevisionSnapshotRepository>();

        // Yönetişim, Feature Flag, Navlungo & Sipariş Depoları
        services.AddScoped<IFeatureFlagRepository, EfPostgreSqlFeatureFlagRepository>();
        services.AddScoped<IAiGovernancePolicyStore, EfPostgreSqlAiGovernancePolicyStore>();
        services.AddScoped<ISystemGovernanceStore, EfPostgreSqlSystemGovernanceStore>();
        services.AddScoped<ISupportTicketStore, EfPostgreSqlSupportTicketStore>();
        services.AddSingleton<ISessionRevocationService, InMemorySessionRevocationService>();
        services.AddScoped<INavlungoConnectionRepository, EfPostgreSqlNavlungoConnectionRepository>();
        services.AddScoped<INavlungoShippingCredentialRepository, EfPostgreSqlNavlungoShippingCredentialRepository>();
        services.AddScoped<IOrderAddressRepository, EfPostgreSqlOrderAddressRepository>();
        services.AddScoped<IListingThumbnailCacheRepository, EfPostgreSqlListingThumbnailCacheRepository>();

        // SQLite yerel analitik, taksonomi, 3D model gölü ve araştırma depoları
        services.AddSingleton<IShopPerformanceHistoryRepository>(_ => new SqliteShopPerformanceHistoryRepository(dbPath));
        services.AddSingleton<IEtsyTaxonomyRepository>(_ =>
        {
            var repo = new SqliteEtsyTaxonomyRepository(dbPath);
            repo.InitializeAsync().GetAwaiter().GetResult();
            return repo;
        });
        services.AddSingleton<IViral3DModelLakeRepository>(_ =>
            new SqliteViral3DModelLakeRepository(Path.Combine(dbPathDir ?? dataDir, "3d_model_lake.db")));
        services.AddSingleton<IShopResearchRepository>(_ =>
        {
            var repo = new SqliteShopResearchRepository(dbPath);
            repo.InitializeAsync().GetAwaiter().GetResult();
            return repo;
        });

        return new PersistenceBootstrapContext(
            pgConnectionString,
            dataDir,
            dbPath,
            dbPathDir ?? dataDir);
    }
}
