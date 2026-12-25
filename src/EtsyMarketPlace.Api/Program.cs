using Asp.Versioning;
using System.Globalization;
using EtsyMarketPlace.Api.Middleware;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.AbTesting;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Banking;
using EtsyMarketPlace.Application.BatchQueue;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.ShopPerformance;
using EtsyMarketPlace.Application.Subscriptions;
using EtsyMarketPlace.Application.Tracking;
using EtsyMarketPlace.Infrastructure.Subscriptions;
using EtsyMarketPlace.Infrastructure.AbTesting;
using EtsyMarketPlace.Infrastructure.Accounting.Export;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using EtsyMarketPlace.Application.Common.Validation;
using EtsyMarketPlace.Infrastructure.AiUsage;
using EtsyMarketPlace.Infrastructure.BatchQueue;
using EtsyMarketPlace.Infrastructure.Database.Migrations;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.ShopPerformance;
using EtsyMarketPlace.Infrastructure.Tracking;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using MediatR;
using FluentValidation;
using EtsyMarketPlace.Domain.Common;
using EtsyMarketPlace.Infrastructure.Persistence;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using EtsyMarketPlace.Application.Common.Behaviours;
using EtsyMarketPlace.Application.Features.Commands.Financials.ImportFullFinancials;
using EtsyMarketPlace.Api.Hosting;

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

// 0. Varsayılan dinleme adresi: --urls / ASPNETCORE_URLS / Kestrel:Endpoints verilmediyse
// (ör. EtsyMarketPlace.Api.exe çift tıklanarak başlatıldığında) Kestrel'in localhost:5000'e
// düşmesini engelle ve VDS'in dış erişime açık 0.0.0.0:5263 portunda dinle.
builder.WebHost.UseApiDefaultUrlIfMissing(builder.Configuration);

// 1. Controller Desteği & Multi-Tenant ShopAccess Filtresi & Global Validation Pipeline & MediatR Pipeline
builder.Services.AddControllers(options =>
{
    options.Filters.Add<ShopAccessAuthorizationFilter>();
    options.Filters.Add<ValidationFilter>();
});
builder.Services.AddApplicationValidation();

// 1.01. API Sürümleme (Dual-Routing v1 & Sürümsüz Geriye Uyumluluk)
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    options.ApiVersionReader = ApiVersionReader.Combine(
        new UrlSegmentApiVersionReader(),
        new HeaderApiVersionReader("X-Api-Version"),
        new QueryStringApiVersionReader("api-version")
    );
}).AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

// 1.1. Kimlik doğrulama (P0): JWT Bearer + X-Api-Key (makine-makine) ve varsayılan zorunlu politika.
builder.Services.AddAuthentication("Multi")
    .AddPolicyScheme("Multi", "JWT Bearer veya X-Api-Key", options =>
    {
        options.ForwardDefaultSelector = context =>
            context.Request.Headers.ContainsKey(ApiKeyAuthenticationHandler.HeaderName) ? "ApiKey" : "Bearer";
    })
    .AddScheme<AuthenticationSchemeOptions, BearerAuthenticationHandler>("Bearer", null)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>("ApiKey", null);

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddValidatorsFromAssembly(typeof(ImportFullFinancialsValidator).Assembly);

builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssembly(typeof(ImportFullFinancialsHandler).Assembly);
    cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ValidationBehaviour<,>));
    cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(LoggingBehaviour<,>));
    cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ExceptionBehaviour<,>));
});

// 2. Dependency Injection (Clean Architecture Servisleri)
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IBankDepositService, BankDepositService>();
builder.Services.AddSingleton<ListingOptimizationService>();
builder.Services.Configure<EtsyIntegrationOptions>(builder.Configuration.GetSection("EtsyIntegration"));
builder.Services.Configure<EtsyApiOptions>(builder.Configuration.GetSection("Etsy"));

// 2.0. Başlangıç Yapılandırma Doğrulamaları (GitHub Issue #44: ValidateOnStart)
builder.Services.AddOptions<SecurityOptions>()
    .Bind(builder.Configuration.GetSection("Security"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection("Jwt"))
    .Validate(j => string.IsNullOrWhiteSpace(j.Secret) || j.Secret.Trim().Length >= 32, "Jwt:Secret tanımlandığında en az 32 karakter uzunluğunda olmalıdır.")
    .ValidateOnStart();

builder.Services.AddScoped<IConfigurationStatusService, ConfigurationStatusService>();

// 2.1. PostgreSQL Entity Framework Core DbContext Kaydı
var rawPgConnectionString = builder.Configuration.GetConnectionString("PostgreSql");
var pgPasswordFallback = builder.Configuration["Database:PostgreSqlPassword"]
    ?? Environment.GetEnvironmentVariable("ETSYMARKETPLACE_POSTGRES_PASSWORD");
var pgConnectionString = PostgreSqlConnectionStringNormalizer.ApplyPasswordIfMissing(rawPgConnectionString, pgPasswordFallback);

var pgCircuitBreakerInterceptor = new PostgresCircuitBreakerConnectionInterceptor();
builder.Services.AddDbContextFactory<EtsyMarketPlaceDbContext>(options =>
{
    options.UseNpgsql(pgConnectionString);
    options.AddInterceptors(pgCircuitBreakerInterceptor);
});
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<EtsyMarketPlaceDbContext>>().CreateDbContext());
builder.Services.AddScoped<EtsyMarketPlace.Infrastructure.Database.Postgres.PostgreSqlDataMigrator>();

var dataProtectionPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    "EtsyMarketPlace",
    "keys");
Directory.CreateDirectory(dataProtectionPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));

builder.Services.AddHttpClient<IEtsyOAuthService, EtsyOAuthService>();
builder.Services.AddTransient<EtsyAccessTokenHandler>();
builder.Services.AddHttpClient<IEtsyDataClient, EtsyApiClient>()
    .AddHttpMessageHandler<EtsyAccessTokenHandler>();

var dataDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    "EtsyMarketPlace");
Directory.CreateDirectory(dataDir);
var configuredSqlitePath = Environment.ExpandEnvironmentVariables(
    builder.Configuration["EtsyIntegration:DatabasePath"] ?? string.Empty).Trim();
var dbPath = string.IsNullOrWhiteSpace(configuredSqlitePath)
    ? Path.Combine(dataDir, "etsy-finance.db")
    : configuredSqlitePath;
var dbPathDir = Path.GetDirectoryName(dbPath);
if (!string.IsNullOrWhiteSpace(dbPathDir))
{
    Directory.CreateDirectory(dbPathDir);
}

builder.Services.AddSingleton<ISqliteMigrationRunner, SqliteMigrationRunner>();
builder.Services.AddSingleton<SqliteEtsyIntegrationStore>();
builder.Services.AddSingleton<IEtsyRawDataCacheStore>(sp => sp.GetRequiredService<SqliteEtsyIntegrationStore>());
builder.Services.AddSingleton<SqliteAccountingStore>();
builder.Services.AddSingleton<SqliteSubscriptionStore>();
builder.Services.AddMemoryCache();

// 2.2. ASP.NET Core Identity (Stateless JWT API uyumlu — cookie şeması çakışması olmadan AddIdentityCore)
builder.Services
    .AddIdentityCore<EtsyMarketPlace.Infrastructure.Identity.ApplicationIdentityUser>(options =>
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
    .AddRoles<Microsoft.AspNetCore.Identity.IdentityRole>()
    .AddEntityFrameworkStores<EtsyMarketPlaceDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserAccessor, HttpContextCurrentUserAccessor>();
builder.Services.AddScoped<IIdentityAuthService, EtsyMarketPlace.Infrastructure.Identity.IdentityAuthService>();
builder.Services.AddScoped<IEtsyTokenStore, EfPostgreSqlTokenStore>();
builder.Services.AddScoped<IUserRepository, EfPostgreSqlUserRepository>();
builder.Services.AddScoped<IShopSettingsRepository, EfPostgreSqlShopSettingsRepository>();
builder.Services.AddScoped<IUserAiSettingsRepository, EfPostgreSqlUserAiSettingsRepository>();
builder.Services.AddScoped<IUserAiSettingsResolver, UserAiSettingsResolver>();
builder.Services.AddScoped<IAccountingRepository, EfPostgreSqlAccountingRepository>();
builder.Services.AddSingleton<IIncomeStatementExporter, IncomeStatementExporter>();
builder.Services.AddScoped<ISubscriptionRepository, EfPostgreSqlSubscriptionRepository>();
builder.Services.AddHttpClient<ISubscriptionPaymentGateway, StripeVirtualPosPaymentGateway>();
builder.Services.AddScoped<ISubscriptionEntitlementService, SubscriptionEntitlementService>();

// PostgreSQL 16 EF Core Persistence & Unit of Work (FAZ 1: Finansal Veri Görünürlüğü)
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<EfPostgreSqlIntegrationRepository>();
builder.Services.AddScoped<IEtsyIntegrationRepository>(services => services.GetRequiredService<EfPostgreSqlIntegrationRepository>());
builder.Services.AddScoped<IEtsyReportingService>(services => services.GetRequiredService<EfPostgreSqlIntegrationRepository>());

// PostgreSQL 16 EF Core Repositories (FAZ 4: İlanlar, A/B Testleri, Batch Queue, AI Usage & Tracking)
builder.Services.AddScoped<IAbTestRepository, EfPostgreSqlAbTestRepository>();
builder.Services.AddScoped<IAiUsageRepository, EfPostgreSqlAiUsageRepository>();
builder.Services.AddScoped<IBatchQueueRepository, EfPostgreSqlBatchQueueRepository>();
builder.Services.AddScoped<ITrackingRepository, EfPostgreSqlTrackingRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Features.FastCreatorDrafts.IFastCreatorDraftRepository, EfPostgreSqlFastCreatorDraftRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Features.FastCreatorDrafts.FastCreatorDraftService>();
builder.Services.AddSingleton<IShopPerformanceHistoryRepository>(sp => new SqliteShopPerformanceHistoryRepository(dbPath));
builder.Services.AddSingleton<EtsyMarketPlace.Application.Taxonomy.IEtsyTaxonomyRepository>(sp =>
{
    var repo = new EtsyMarketPlace.Infrastructure.Taxonomy.SqliteEtsyTaxonomyRepository(dbPath);
    repo.InitializeAsync().GetAwaiter().GetResult();
    return repo;
});

var jwtSigningSecret = JwtSecretProvider.Resolve(builder.Configuration, dataDir);
builder.Services.AddSingleton(new JwtTokenService(jwtSigningSecret));
builder.Services.AddScoped<IEtsyFinancialAnalysisService, EtsyFinancialAnalysisService>();
builder.Services.AddScoped<IEtsySynchronizationService, EtsySynchronizationService>();
builder.Services.AddScoped<IEtsyLedgerReportService, EtsyLedgerReportService>();
builder.Services.AddScoped<IEtsyDashboardService, EtsyDashboardService>();
builder.Services.AddSingleton<IEtsyRateLimitStatusProvider, EtsyRateLimitStatusProvider>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.ListingOptimization.IEtsyListingApiClient, EtsyMarketPlace.Infrastructure.EtsyIntegration.EtsyListingApiClient>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddSingleton<EtsyMarketPlace.Domain.ShopVault.Interfaces.IExifStripper, EtsyMarketPlace.Infrastructure.ShopVault.ImageSanitization.ExifStripperImageProcessor>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.ListingOptimization.IGeminiListingApiClient, EtsyMarketPlace.Infrastructure.ListingOptimization.GeminiListingApiClient>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.AiGateway.IEvrenLlmApiClient, EtsyMarketPlace.Infrastructure.AiGateway.EvrenLlmApiClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddScoped<EtsyMarketPlace.Application.AiGateway.IEvrenAiGatewayService, EtsyMarketPlace.Application.AiGateway.EvrenAiGatewayService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ListingOptimization.IFastListingPublishService, EtsyMarketPlace.Application.ListingOptimization.FastListingPublishService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ListingOptimization.IEtsyListingService, EtsyMarketPlace.Application.ListingOptimization.EtsyListingService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ListingOptimization.IAiListingOptimizerUseCase, EtsyMarketPlace.Application.ListingOptimization.AiListingOptimizationUseCase>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shopier.IShopierApiClient, EtsyMarketPlace.Infrastructure.Shopier.ShopierApiClient>(client =>
{
    client.BaseAddress = new Uri(EtsyMarketPlace.Infrastructure.Shopier.ShopierApiClient.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(45);
});
builder.Services.AddScoped<EtsyMarketPlace.Application.Shopier.IShopierSettingsStore, EtsyMarketPlace.Infrastructure.Shopier.ShopierSettingsStore>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shopier.IShopierListingTranslator, EtsyMarketPlace.Infrastructure.Shopier.ShopierListingTranslator>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shopier.IShopierExportService, EtsyMarketPlace.Application.Shopier.ShopierExportService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.FeatureFlags.IFeatureFlagRepository, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlFeatureFlagRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Application.FeatureFlags.IFeatureFlagEvaluator, EtsyMarketPlace.Application.FeatureFlags.FeatureFlagEvaluator>();
builder.Services.AddScoped<EtsyMarketPlace.Application.AdminOperations.IAiGovernancePolicyStore, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlAiGovernancePolicyStore>();
builder.Services.AddScoped<EtsyMarketPlace.Application.AdminEnterprise.ISystemGovernanceStore, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlSystemGovernanceStore>();
builder.Services.AddScoped<EtsyMarketPlace.Application.AdminEnterprise.ISupportTicketStore, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlSupportTicketStore>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.AdminEnterprise.ISessionRevocationService, EtsyMarketPlace.Infrastructure.Persistence.Repositories.InMemorySessionRevocationService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.IEtsyLogisticsApiClient, EtsyMarketPlace.Infrastructure.Shipping.EtsyLogisticsApiClient>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.IEtsyLogisticsService, EtsyMarketPlace.Application.Shipping.EtsyLogisticsService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.IShipEntegraApiClient, EtsyMarketPlace.Infrastructure.Shipping.ShipEntegraApiClient>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.INavlungoApiClient, EtsyMarketPlace.Infrastructure.Shipping.NavlungoApiClient>();
builder.Services.Configure<EtsyMarketPlace.Application.Shipping.NavlungoStoreApiOptions>(
    builder.Configuration.GetSection(EtsyMarketPlace.Application.Shipping.NavlungoStoreApiOptions.SectionName));
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.INavlungoAppConfigService, EtsyMarketPlace.Infrastructure.Shipping.NavlungoAppConfigService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.INavlungoConnectionRepository, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlNavlungoConnectionRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.INavlungoShippingCredentialRepository, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlNavlungoShippingCredentialRepository>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.INavlungoOAuthService, EtsyMarketPlace.Infrastructure.Shipping.NavlungoOAuthService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.INavlungoStoreApiClient, EtsyMarketPlace.Infrastructure.Shipping.NavlungoStoreApiClient>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.INavlungoShippingApiClient, EtsyMarketPlace.Infrastructure.Shipping.NavlungoShippingApiClient>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.IArasGlobalApiClient, EtsyMarketPlace.Infrastructure.Shipping.ArasGlobalApiClient>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Shipping.IShiptomoreOfficialApi, EtsyMarketPlace.Infrastructure.Shipping.ShiptomoreOfficialApiClient>();
EtsyMarketPlace.Application.Shipping.ShippingSecretProtector.Current =
    new EtsyMarketPlace.Infrastructure.Shipping.DpapiShippingSecretProtector();

// PostgreSQL 16 EF Core Sipariş & Adres Deposu (FAZ 2: Kargo & Lojistik)
builder.Services.AddScoped<EtsyMarketPlace.Domain.Orders.IOrderAddressRepository, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlOrderAddressRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Domain.Orders.IListingThumbnailCacheRepository, EtsyMarketPlace.Infrastructure.Persistence.Repositories.EfPostgreSqlListingThumbnailCacheRepository>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Orders.EtsyOrderService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Orders.IEtsyOrderFulfillmentService, EtsyMarketPlace.Application.Orders.EtsyOrderFulfillmentService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Orders.IAiAddressParserService, EtsyMarketPlace.Infrastructure.Orders.AiAddressParserService>();

// Scoped kayıt: Kullanıcı bazlı Resmî Navlungo Store API (ICurrentUserAccessor + PostgreSQL DbContext) ile güvenli yaşam süresi.
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.ShipmentCreationManager>(sp =>
{
    var manager = new EtsyMarketPlace.Application.Shipping.ShipmentCreationManager();
    var shipEntegraApi = sp.GetService<EtsyMarketPlace.Application.Shipping.IShipEntegraApiClient>();
    EtsyMarketPlace.Application.Shipping.IShippingSessionManager? shipEntegraSession = null;
    try { shipEntegraSession = sp.GetService<EtsyMarketPlace.Application.Shipping.IShippingSessionManager>(); } catch { }
    var shipEntegraProtector = EtsyMarketPlace.Application.Shipping.ShippingSecretProtector.Current;
    Func<string, string>? shipEntegraDecryptor = shipEntegraProtector is null
        ? null
        : new Func<string, string>(cipher => shipEntegraProtector.Unprotect(cipher));
    manager.RegisterProvider(new EtsyMarketPlace.Application.Shipping.ShipEntegraShipmentCreationProvider(
        shipEntegraApi,
        shipEntegraSession,
        shipEntegraDecryptor));
    var arasApi = sp.GetService<EtsyMarketPlace.Application.Shipping.IArasGlobalApiClient>();
    if (arasApi != null)
    {
        manager.RegisterProvider(new EtsyMarketPlace.Application.Shipping.ArasGlobalShipmentCreationProvider(arasApi));
    }
    var shiptomoreApi = sp.GetService<EtsyMarketPlace.Application.Shipping.IShiptomoreOfficialApi>();
    if (shiptomoreApi != null)
    {
        manager.RegisterProvider(new EtsyMarketPlace.Application.Shipping.ShiptomoreOfficialShipmentCreationProvider(shiptomoreApi));
    }
    var navlungoApi = sp.GetService<EtsyMarketPlace.Application.Shipping.INavlungoApiClient>();
    var navlungoPortalFallback = navlungoApi != null
        ? new EtsyMarketPlace.Application.Shipping.NavlungoPortalShipmentCreationProvider(navlungoApi)
        : null;
    var navlungoStoreApi = sp.GetService<EtsyMarketPlace.Application.Shipping.INavlungoStoreApiClient>();
    var navlungoConnRepo = sp.GetService<EtsyMarketPlace.Application.Shipping.INavlungoConnectionRepository>();
    var navlungoShippingApi = sp.GetService<EtsyMarketPlace.Application.Shipping.INavlungoShippingApiClient>();
    var navlungoShippingCredRepo = sp.GetService<EtsyMarketPlace.Application.Shipping.INavlungoShippingCredentialRepository>();
    var currentUser = sp.GetService<EtsyMarketPlace.Application.Auth.ICurrentUserAccessor>();
    if (navlungoStoreApi != null && navlungoConnRepo != null)
    {
        manager.RegisterProvider(new EtsyMarketPlace.Application.Shipping.NavlungoStoreShipmentCreationProvider(
            navlungoStoreApi,
            navlungoConnRepo,
            currentUser,
            navlungoPortalFallback,
            navlungoShippingApi,
            navlungoShippingCredRepo));
    }
    else if (navlungoPortalFallback != null)
    {
        manager.RegisterProvider(navlungoPortalFallback);
    }
    return manager;
});
builder.Services.AddSingleton<EtsyMarketPlace.Application.Shipping.IShippingSessionManager, EtsyMarketPlace.Infrastructure.Shipping.PuppeteerShippingSessionManager>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Shipping.IShipmentOrchestratorService, EtsyMarketPlace.Application.Shipping.ShipmentOrchestratorService>();

builder.Services.AddHttpClient<EtsyMarketPlace.Application.MarketResearch.IEtsyMarketApiClient, EtsyMarketPlace.Infrastructure.MarketResearch.EtsyMarketApiClient>();
builder.Services.AddScoped<EtsyMarketPlace.Application.MarketResearch.IMarketResearchService, EtsyMarketPlace.Application.MarketResearch.MarketResearchService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.MarketResearch.IMarketKeywordTrackingService, EtsyMarketPlace.Application.MarketResearch.MarketKeywordTrackingService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.AiUsage.IAiBalanceService, EtsyMarketPlace.Application.AiUsage.AiBalanceService>();
builder.Services.AddHostedService<EtsyIntegrationDatabaseInitializer>();
builder.Services.AddHostedService<EtsyDeltaSyncBackgroundService>();
builder.Services.AddSingleton<ShopAccessPolicy>();
builder.Services.AddSingleton<EtsyMarketPlace.Domain.Viral3DModels.Interfaces.IViral3DModelLakeRepository>(_ =>
    new EtsyMarketPlace.Infrastructure.Viral3DModels.Repositories.SqliteViral3DModelLakeRepository(
        Path.Combine(dbPathDir ?? dataDir, "3d_model_lake.db")));
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Interfaces.IShopResearchRepository>(sp =>
{
    var repo = new EtsyMarketPlace.Infrastructure.ShopResearchAgent.SqliteShopResearchRepository(dbPath);
    repo.InitializeAsync().GetAwaiter().GetResult();
    return repo;
});
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Interfaces.IResearchProgressHub, EtsyMarketPlace.Infrastructure.ShopResearchAgent.InMemoryResearchProgressHub>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Services.ShopDnaBuilderService>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Services.CannibalizationGuardService>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.ProductOpportunity.ProductOpportunityScorer>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ShopResearchAgent.Services.ShopEconomicsSimulatorService>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Services.DemandValidationService>();
builder.Services.AddSingleton<EtsyMarketPlace.Application.ShopResearchAgent.Services.IpRiskPolicyService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ShopResearchAgent.Services.BanditLearningService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.AiUsage.IAiUsageRecorder, EtsyMarketPlace.Application.AiUsage.AiUsageRecorderService>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ShopResearchAgent.Services.ProductBlueprintGeneratorService>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.ShopResearchAgent.Interfaces.IShopResearchNotifier, EtsyMarketPlace.Infrastructure.ShopResearchAgent.TelegramShopResearchNotifier>();
builder.Services.AddScoped<EtsyMarketPlace.Application.ShopResearchAgent.Services.ShopResearchAgentOrchestrator>();
if (builder.Configuration.GetValue<bool>("ShopResearchAgent:EnableAutoScheduler", false))
{
    builder.Services.AddHostedService<EtsyMarketPlace.Infrastructure.ShopResearchAgent.ShopResearchSchedulerBackgroundService>();
}
builder.Services.AddScoped<McpToolHandler>();
builder.Services.AddHttpClient<EtsyMarketPlace.Application.Mcp.IEtsyOfficialMcpClient, EtsyMarketPlace.Infrastructure.Mcp.EtsyOfficialMcpClient>();
builder.Services.AddScoped<EtsyMarketPlace.Application.Mcp.IMcpServerService, EtsyMarketPlace.Application.Mcp.McpServerService>();

// 3. Whitelist CORS (Cors:AllowedOrigins + kontrollü Chrome Extension / Development localhost)
var corsSettings = CorsOriginPolicy.FromConfiguration(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.SetIsOriginAllowed(origin => CorsOriginPolicy.IsOriginAllowed(origin, corsSettings))
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// 3.1. ASP.NET Core Yerleşik Rate Limiting (Auth brute-force, AI maliyet ve Global flooding koruması)
builder.Services.AddApiRateLimiting(builder.Configuration);

// 4. Swagger / OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title = "EtsyMarketPlace Gemini Spark & MCP Web API",
        Version = "v1",
        Description = "Google Gemini Spark (gemini.google.com/spark/apps) ve harici sistemler iÃ§in Model Context Protocol (MCP) ve Finansal Raporlama API'si."
    });

    c.AddSecurityDefinition("ApiKey", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Description = "VDS API anahtarÄ±. Ä°stek baÅŸlÄ±ÄŸÄ±nda 'X-API-KEY: {anahtar}' ÅŸeklinde gÃ¶nderilmelidir.",
        Name = "X-API-KEY",
        In = Microsoft.OpenApi.ParameterLocation.Header,
        Type = Microsoft.OpenApi.SecuritySchemeType.ApiKey,
        Scheme = "ApiKeyScheme"
    });

    c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Description = "JWT Bearer yetkilendirme baÅŸlÄ±ÄŸÄ±. 'Bearer {token}' formatÄ±nda girilmelidir.",
        Name = "Authorization",
        In = Microsoft.OpenApi.ParameterLocation.Header,
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    c.AddSecurityRequirement(doc => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.OpenApiSecuritySchemeReference("ApiKey", doc),
            new List<string>()
        },
        {
            new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", doc),
            new List<string>()
        }
    });
});
var app = builder.Build();

// 4.1. PostgreSQL Otomatik Tablo Başlatıcı (Test ortamında Database:SkipStartupMigration=true ile atlanabilir)
if (!app.Configuration.GetValue<bool>("Database:SkipStartupMigration", false))
{
    if (!PostgreSqlConnectionStringNormalizer.HasPassword(pgConnectionString))
    {
        app.Logger.LogWarning(
            "PostgreSQL bağlantı dizesinde parola tanımlı değil ({ConnectionString}). SCRAM-SHA-256 doğrulaması aktifse veritabanı sorguları başarısız olacaktır. appsettings.Production.json / appsettings.Local.json veya ETSYMARKETPLACE_POSTGRES_PASSWORD ortam değişkeni ile parola sağlayın.",
            PostgreSqlConnectionStringNormalizer.SanitizeForLogging(pgConnectionString));
    }

    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<EtsyMarketPlaceDbContext>();
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

    try
    {
        await db.Database.MigrateAsync(cts.Token);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "PostgreSQL EF Core MigrateAsync uyarısı (mevcut şema olabilir): {Message}", ex.Message);
    }

    try
    {
        await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(
            db.Database,
            "ALTER TABLE order_costs ADD COLUMN IF NOT EXISTS packaging_cost numeric(18,4) NULL;",
            cts.Token);

        await AccountingPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
        await SubscriptionPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
        await IdentityPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
        await NavlungoPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);

        var migrator = scope.ServiceProvider.GetRequiredService<PostgreSqlDataMigrator>();
        var migrationRes = await migrator.MigrateAndSeedAsync();
        app.Logger.LogInformation("PostgreSQL Veri Tohumlama ve Göç: {Message}", migrationRes.Message);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "PostgreSQL otomatik oluşturma uyarısı (Postgres henüz aktif olmayabilir): {Message}", ex.Message);
    }
}

// 5. Güvenlik Hattı: proxy başlıkları → (opsiyonel) HTTPS/HSTS → CORS → kimlik doğrulama → yetkilendirme
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

if (app.Configuration.GetValue<bool>("Security:RequireHttps"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();

var supportedCultures = new[] { new CultureInfo("en"), new CultureInfo("tr") };
var localizationOptions = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("en"),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures,
    ApplyCurrentCultureToResponseHeaders = true
};
localizationOptions.RequestCultureProviders.Insert(0, new CustomRequestCultureProvider(ctx =>
{
    var header = ctx.Request.Headers["X-App-Language"].FirstOrDefault()?.Trim();
    if (string.Equals(header, "tr", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(header, "en", StringComparison.OrdinalIgnoreCase))
    {
        return Task.FromResult<ProviderCultureResult?>(new ProviderCultureResult(header!.ToLowerInvariant()));
    }
    return Task.FromResult<ProviderCultureResult?>(null);
}));
app.UseRequestLocalization(localizationOptions);

var staticFileOptions = new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var name = ctx.File.Name;
        if (string.Equals(name, "index.html", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            ctx.Context.Response.Headers.Pragma = "no-cache";
            ctx.Context.Response.Headers.Expires = "0";
        }
        else if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    }
};

app.UseDefaultFiles();
app.UseStaticFiles(staticFileOptions);
app.UseMiddleware<ClientVersionGateMiddleware>();
app.UseMiddleware<SwaggerBasicAuthMiddleware>();
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "EtsyMarketPlace API v1");
    c.RoutePrefix = "swagger";
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// 6. Controller Rotalarını Eşle
app.MapControllers();
app.MapPost("/api/system/migrate-postgres", async (EtsyMarketPlace.Infrastructure.Database.Postgres.PostgreSqlDataMigrator migrator) => Results.Ok(await migrator.MigrateAndSeedAsync()))
    .RequireAuthorization(policy => policy.RequireRole(
        EtsyMarketPlace.Application.Auth.UserRoles.Admin,
        EtsyMarketPlace.Application.Auth.UserRoles.SuperAdmin));

// 7. Angular Web Kokpiti SPA Fallback
app.MapFallbackToFile("index.html", staticFileOptions).AllowAnonymous();

app.Run();

public partial class Program { }
