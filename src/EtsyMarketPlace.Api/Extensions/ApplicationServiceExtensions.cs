using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Api.Services;
using EtsyMarketPlace.Application.Accounting;
using EtsyMarketPlace.Application.AiGateway;
using EtsyMarketPlace.Application.AiSettings;
using EtsyMarketPlace.Application.AiUsage;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Banking;
using EtsyMarketPlace.Application.Common.Behaviours;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.FeatureFlags;
using EtsyMarketPlace.Application.Features.Commands.Financials.ImportFullFinancials;
using EtsyMarketPlace.Application.Features.FastCreatorDrafts;
using EtsyMarketPlace.Application.Features.Financials;
using EtsyMarketPlace.Application.ListingOptimization;
using EtsyMarketPlace.Application.MarketResearch;
using EtsyMarketPlace.Application.Mcp;
using EtsyMarketPlace.Application.Orders;
using EtsyMarketPlace.Application.ProductOpportunity;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Application.Shopier;
using EtsyMarketPlace.Application.ShopResearchAgent.Interfaces;
using EtsyMarketPlace.Application.ShopResearchAgent.Services;
using EtsyMarketPlace.Application.Subscriptions;
using EtsyMarketPlace.Domain.ShopVault.Interfaces;
using EtsyMarketPlace.Infrastructure.Accounting.Export;
using EtsyMarketPlace.Infrastructure.AiGateway;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.ListingOptimization;
using EtsyMarketPlace.Infrastructure.MarketResearch;
using EtsyMarketPlace.Infrastructure.Mcp;
using EtsyMarketPlace.Infrastructure.Orders;
using EtsyMarketPlace.Infrastructure.Shipping;
using EtsyMarketPlace.Infrastructure.Shopier;
using EtsyMarketPlace.Infrastructure.ShopResearchAgent;
using EtsyMarketPlace.Infrastructure.ShopVault.ImageSanitization;
using EtsyMarketPlace.Infrastructure.Subscriptions;
using FluentValidation;
using MediatR;

namespace EtsyMarketPlace.Api.Extensions;

public static class ApplicationServiceExtensions
{
    public static IServiceCollection AddApiApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration,
        PersistenceBootstrapContext persistence)
    {
        services.AddValidatorsFromAssembly(typeof(ImportFullFinancialsValidator).Assembly);
        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(typeof(ImportFullFinancialsHandler).Assembly);
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ValidationBehaviour<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(LoggingBehaviour<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ExceptionBehaviour<,>));
        });

        services.AddHttpClient();
        services.AddSingleton<IBankDepositService, BankDepositService>();
        services.AddSingleton<ListingOptimizationService>();
        services.Configure<EtsyIntegrationOptions>(configuration.GetSection("EtsyIntegration"));
        services.Configure<EtsyApiOptions>(configuration.GetSection("Etsy"));
        services.AddScoped<IConfigurationStatusService, ConfigurationStatusService>();

        services.AddHttpClient<IEtsyOAuthService, EtsyOAuthService>();
        services.AddHttpClient<IEtsyShopDiscoveryService, EtsyShopDiscoveryService>();
        services.AddTransient<EtsyAccessTokenHandler>();
        services.AddHttpClient<IEtsyDataClient, EtsyApiClient>()
            .AddHttpMessageHandler<EtsyAccessTokenHandler>();

        var jwtSigningSecret = JwtSecretProvider.Resolve(configuration, persistence.DataDirectory);
        services.AddSingleton(new JwtTokenService(jwtSigningSecret));

        services.AddScoped<IUserAiSettingsResolver, UserAiSettingsResolver>();
        services.AddSingleton<IIncomeStatementExporter, IncomeStatementExporter>();
        services.AddHttpClient<ISubscriptionPaymentGateway, StripeVirtualPosPaymentGateway>();
        services.AddScoped<ISubscriptionEntitlementService, SubscriptionEntitlementService>();
        services.AddScoped<FastCreatorDraftService>();

        // Finans, Senkronizasyon & Raporlama
        services.AddSingleton<IFinancialResponseCache, DashboardFinancialResponseCache>();
        services.AddScoped<IEtsyFinancialsUseCaseService, EtsyFinancialsUseCaseService>();
        services.AddScoped<IEtsyFinancialAnalysisService, EtsyFinancialAnalysisService>();
        services.AddScoped<IEtsySynchronizationService, EtsySynchronizationService>();
        services.AddScoped<IEtsyLedgerReportService, EtsyLedgerReportService>();
        services.AddScoped<IEtsyDashboardService, EtsyDashboardService>();
        services.AddSingleton<IEtsyRateLimitStatusProvider, EtsyRateLimitStatusProvider>();

        // İlan Optimizasyonu, AI Gateway & Shopier
        services.AddHttpClient<IEtsyListingApiClient, EtsyListingApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(3);
        });
        services.AddSingleton<IExifStripper, ExifStripperImageProcessor>();
        services.AddHttpClient<IGeminiListingApiClient, GeminiListingApiClient>();
        services.AddHttpClient<IEvrenLlmApiClient, EvrenLlmApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(120);
        });
        services.AddScoped<IEvrenAiGatewayService, EvrenAiGatewayService>();
        services.AddHttpClient<IAiProviderClient, UnifiedAiProviderClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(120);
        });
        services.AddScoped<AiResilienceInvoker>();
        services.AddScoped<PromptChainExecutor>();
        services.AddScoped<IUnifiedAiGatewayService, UnifiedAiGatewayService>();
        services.AddScoped<IFastListingPublishService, FastListingPublishService>();
        services.AddScoped<IEtsyListingService, EtsyListingService>();
        services.AddScoped<IAiListingOptimizerUseCase, AiListingOptimizationUseCase>();
        services.AddSingleton<EtsyMarketPlace.Application.ListingOptimization.PreFlight.IPreFlightListingGate, EtsyMarketPlace.Application.ListingOptimization.PreFlight.PreFlightListingGateService>();

        services.AddHttpClient<IShopierApiClient, ShopierApiClient>(client =>
        {
            client.BaseAddress = new Uri(ShopierApiClient.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(45);
        });
        services.AddScoped<IShopierSettingsStore, ShopierSettingsStore>();
        services.AddScoped<IShopierListingTranslator, ShopierListingTranslator>();
        services.AddScoped<IShopierExportService, ShopierExportService>();
        services.AddScoped<IFeatureFlagEvaluator, FeatureFlagEvaluator>();

        // Kargo, Lojistik & Sipariş Karşılama
        AddShippingAndOrderServices(services, configuration);

        // Pazar Araştırması, Shop Research Agent & Arka Plan Servisleri
        AddResearchAndBackgroundServices(services, configuration);

        // MCP (Model Context Protocol)
        services.AddScoped<McpToolHandler>();
        services.AddHttpClient<IEtsyOfficialMcpClient, EtsyOfficialMcpClient>();
        services.AddScoped<IMcpServerService, McpServerService>();
        var mcpOAuthOptions = new EtsyMarketPlace.Application.Mcp.OAuth.McpOAuthOptions();
        configuration.GetSection(EtsyMarketPlace.Application.Mcp.OAuth.McpOAuthOptions.SectionName).Bind(mcpOAuthOptions);
        mcpOAuthOptions.ClientId = string.IsNullOrWhiteSpace(mcpOAuthOptions.ClientId)
            ? Environment.GetEnvironmentVariable("ETSYMARKETPLACE_MCP_OAUTH_CLIENT_ID")
            : mcpOAuthOptions.ClientId;
        mcpOAuthOptions.ClientSecret = string.IsNullOrWhiteSpace(mcpOAuthOptions.ClientSecret)
            ? Environment.GetEnvironmentVariable("ETSYMARKETPLACE_MCP_OAUTH_CLIENT_SECRET")
            : mcpOAuthOptions.ClientSecret;
        mcpOAuthOptions.PublicBaseUrl = string.IsNullOrWhiteSpace(mcpOAuthOptions.PublicBaseUrl)
            ? Environment.GetEnvironmentVariable("ETSYMARKETPLACE_MCP_PUBLIC_BASE_URL")
            : mcpOAuthOptions.PublicBaseUrl;
        services.AddSingleton(mcpOAuthOptions);
        services.AddSingleton<EtsyMarketPlace.Application.Mcp.OAuth.IMcpOAuthCodeStore, EtsyMarketPlace.Infrastructure.Mcp.InMemoryMcpOAuthCodeStore>();
        services.AddScoped<EtsyMarketPlace.Application.Mcp.OAuth.IMcpOAuthService, EtsyMarketPlace.Application.Mcp.OAuth.McpOAuthService>();
        var mcpMediaOptions = new EtsyMarketPlace.Application.Mcp.Media.McpMediaOptions();
        configuration.GetSection(EtsyMarketPlace.Application.Mcp.Media.McpMediaOptions.SectionName).Bind(mcpMediaOptions);
        mcpMediaOptions.PublicBaseUrl = string.IsNullOrWhiteSpace(mcpMediaOptions.PublicBaseUrl)
            ? (Environment.GetEnvironmentVariable("ETSYMARKETPLACE_MCP_PUBLIC_BASE_URL") ?? mcpOAuthOptions.PublicBaseUrl)
            : mcpMediaOptions.PublicBaseUrl;
        services.AddSingleton(mcpMediaOptions);
        services.AddSingleton<EtsyMarketPlace.Application.Mcp.Media.IMcpMediaStorage, EtsyMarketPlace.Infrastructure.Mcp.FileSystemMcpMediaStorage>();
        services.AddScoped<EtsyMarketPlace.Application.Mcp.Media.IMcpMediaStagingService, EtsyMarketPlace.Application.Mcp.Media.McpMediaStagingService>();

        return services;
    }

    private static void AddShippingAndOrderServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient<IEtsyLogisticsApiClient, EtsyLogisticsApiClient>();
        services.AddScoped<IEtsyLogisticsService, EtsyLogisticsService>();
        services.AddHttpClient<IShipEntegraApiClient, ShipEntegraApiClient>();
        services.AddHttpClient<INavlungoApiClient, NavlungoApiClient>();
        services.Configure<NavlungoStoreApiOptions>(configuration.GetSection(NavlungoStoreApiOptions.SectionName));
        services.AddScoped<INavlungoAppConfigService, NavlungoAppConfigService>();
        services.AddHttpClient<INavlungoOAuthService, NavlungoOAuthService>();
        services.AddHttpClient<INavlungoStoreApiClient, NavlungoStoreApiClient>();
        services.AddHttpClient<INavlungoShippingApiClient, NavlungoShippingApiClient>();
        services.AddHttpClient<IArasGlobalApiClient, ArasGlobalApiClient>();
        services.AddHttpClient<IShiptomoreOfficialApi, ShiptomoreOfficialApiClient>();

        ShippingSecretProtector.Current = new DpapiShippingSecretProtector();

        services.AddScoped<EtsyOrderService>();
        services.AddScoped<IEtsyOrderFulfillmentService, EtsyOrderFulfillmentService>();
        services.AddHttpClient<IAiAddressParserService, AiAddressParserService>();

        // Scoped kayıt: Kullanıcı bazlı Resmî Navlungo Store API (ICurrentUserAccessor + PostgreSQL DbContext)
        services.AddScoped<ShipmentCreationManager>(sp =>
        {
            var manager = new ShipmentCreationManager();
            var shipEntegraApi = sp.GetService<IShipEntegraApiClient>();
            IShippingSessionManager? shipEntegraSession = null;
            try { shipEntegraSession = sp.GetService<IShippingSessionManager>(); } catch { }

            var shipEntegraProtector = ShippingSecretProtector.Current;
            Func<string, string>? shipEntegraDecryptor = shipEntegraProtector is null
                ? null
                : new Func<string, string>(cipher => shipEntegraProtector.Unprotect(cipher));

            manager.RegisterProvider(new ShipEntegraShipmentCreationProvider(
                shipEntegraApi,
                shipEntegraSession,
                shipEntegraDecryptor));

            var arasApi = sp.GetService<IArasGlobalApiClient>();
            if (arasApi != null)
            {
                manager.RegisterProvider(new ArasGlobalShipmentCreationProvider(arasApi));
            }

            var shiptomoreApi = sp.GetService<IShiptomoreOfficialApi>();
            if (shiptomoreApi != null)
            {
                manager.RegisterProvider(new ShiptomoreOfficialShipmentCreationProvider(shiptomoreApi));
            }

            var navlungoApi = sp.GetService<INavlungoApiClient>();
            var navlungoPortalFallback = navlungoApi != null
                ? new NavlungoPortalShipmentCreationProvider(navlungoApi)
                : null;
            var navlungoStoreApi = sp.GetService<INavlungoStoreApiClient>();
            var navlungoConnRepo = sp.GetService<INavlungoConnectionRepository>();
            var navlungoShippingApi = sp.GetService<INavlungoShippingApiClient>();
            var navlungoShippingCredRepo = sp.GetService<INavlungoShippingCredentialRepository>();
            var currentUser = sp.GetService<ICurrentUserAccessor>();

            if (navlungoStoreApi != null && navlungoConnRepo != null)
            {
                manager.RegisterProvider(new NavlungoStoreShipmentCreationProvider(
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

        services.AddSingleton<IShippingSessionManager, PuppeteerShippingSessionManager>();
        services.AddScoped<IShipmentOrchestratorService, ShipmentOrchestratorService>();
    }

    private static void AddResearchAndBackgroundServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient<IEtsyMarketApiClient, EtsyMarketApiClient>();
        services.AddScoped<IMarketResearchService, MarketResearchService>();
        services.AddScoped<IMarketKeywordTrackingService, MarketKeywordTrackingService>();
        services.AddHttpClient<IAiBalanceService, AiBalanceService>();

        services.AddHostedService<EtsyIntegrationDatabaseInitializer>();
        services.AddHostedService<EtsyDeltaSyncBackgroundService>();

        services.AddSingleton<IResearchProgressHub, InMemoryResearchProgressHub>();
        services.AddSingleton<ShopDnaBuilderService>();
        services.AddSingleton<CannibalizationGuardService>();
        services.AddSingleton<ProductOpportunityScorer>();
        services.AddScoped<ShopEconomicsSimulatorService>();
        services.AddSingleton<DemandValidationService>();
        services.AddSingleton<IpRiskPolicyService>();
        services.AddScoped<BanditLearningService>();
        services.AddScoped<IAiUsageRecorder, AiUsageRecorderService>();
        services.AddScoped<ProductBlueprintGeneratorService>();
        services.AddHttpClient<IShopResearchNotifier, TelegramShopResearchNotifier>();
        services.AddScoped<ShopResearchAgentOrchestrator>();

        if (configuration.GetValue<bool>("ShopResearchAgent:EnableAutoScheduler", false))
        {
            services.AddHostedService<ShopResearchSchedulerBackgroundService>();
        }
    }
}
