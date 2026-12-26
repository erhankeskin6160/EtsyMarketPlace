namespace EtsyMarketPlace.Application.Tests.Shipping;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.EtsyIntegration;
using EtsyMarketPlace.Application.Features.Logistics.Navlungo;
using EtsyMarketPlace.Application.Shipping;
using EtsyMarketPlace.Domain.Orders;
using EtsyMarketPlace.Domain.Shipping;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using EtsyMarketPlace.Infrastructure.Persistence.Repositories;
using EtsyMarketPlace.Infrastructure.Shipping;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

public sealed class NavlungoStoreApiTests
{
    [Fact]
    public void PkceGenerator_ComputesExactStandardBase64Sha256_MatchingOfficialNavlungoDocs()
    {
        // Navlungo store-api/README.md resmi C# örneği:
        // SHA256(UTF8(code_verifier)) -> Convert.ToBase64String (standart Base64, Base64Url değil!)
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk-Navlungo-Test-Verifier-01";
        string expected = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));

        string actual = NavlungoPkceGenerator.ComputeCodeChallenge(verifier);

        Assert.Equal(expected, actual);
        Assert.EndsWith("=", actual); // 32 byte SHA-256 standart Base64 daima '=' padding içerir

        string qaUrl = NavlungoPkceGenerator.BuildAuthorizeUrl(NavlungoEnvironment.Qa, "client-123", actual, "state-xyz");
        Assert.StartsWith("https://qa.navlungo.com/authorize?", qaUrl);
        Assert.Contains($"code_challenge={Uri.EscapeDataString(actual)}", qaUrl);
        Assert.Contains("state=state-xyz", qaUrl);

        string prodUrl = NavlungoPkceGenerator.BuildAuthorizeUrl(NavlungoEnvironment.Production, "client-123", actual, "state-xyz");
        Assert.StartsWith("https://navlungo.com/authorize?", prodUrl);
    }

    [Fact]
    public async Task OAuthCallback_ExchangesCodeWithStandardPkce_DiscoversStore_AndRejectsStateReplay()
    {
        var handler = new ScriptedHttpHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://api-qa.navlungo.com/v1/oauth/token")
            {
                string body = req.Content!.ReadAsStringAsync().Result;
                Assert.Contains("grant_type=authorization_code", body);
                Assert.Contains("scope=openid+offline_access", body);
                Assert.Contains("client_id=qa-client", body);
                Assert.Contains("client_secret=qa-secret", body);
                Assert.Contains("code=auth-code-99", body);
                Assert.Contains("code_verifier=", body);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "acc-initial-1",
                    refresh_token = "ref-initial-1",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }

            if (req.RequestUri!.AbsoluteUri == "https://api-qa.navlungo.com/stores/v1")
            {
                Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
                Assert.Equal("acc-initial-1", req.Headers.Authorization?.Parameter);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    stores = new[]
                    {
                        new { storeId = "store-guid-1", name = "Erhan Etsy Shop" }
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var repo = new InMemoryNavlungoConnectionRepository();
        var cfg = new StaticNavlungoAppConfigService(NavlungoEnvironment.Qa, "qa-client", "qa-secret");
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var oauth = new NavlungoOAuthService(new HttpClient(handler), cfg, repo, cache, NullLogger<NavlungoOAuthService>.Instance);

        var connect = await oauth.CreateConnectUrlAsync("user-1", "/orders", "http://5.180.81.148:5263");
        Assert.StartsWith("https://qa.navlungo.com/authorize?", connect.AuthorizeUrl);

        var firstCallback = await oauth.CompleteCallbackAsync("auth-code-99", connect.State, "http://5.180.81.148:5263");
        Assert.True(firstCallback.Success);
        Assert.Equal("store-guid-1", firstCallback.StoreId);
        Assert.Equal(NavlungoConnectionStatuses.Connected, firstCallback.ConnectionStatus);

        var saved = await repo.GetByUserIdAsync("user-1");
        Assert.NotNull(saved);
        Assert.Equal("acc-initial-1", saved!.AccessToken);
        Assert.Equal("ref-initial-1", saved.RefreshToken);
        Assert.Equal("store-guid-1", saved.StoreId);

        // Tek kullanımlık state tekrar denendiğinde CSRF/replay koruması reddetmelidir.
        var replay = await oauth.CompleteCallbackAsync("auth-code-99", connect.State, "http://5.180.81.148:5263");
        Assert.False(replay.Success);
        Assert.Contains("state", replay.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConcurrentEnsureValidAccessToken_RefreshesOnlyOnceUnderSemaphoreSlimLock()
    {
        int refreshCalls = 0;
        var handler = new ScriptedHttpHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://api.navlungo.com/v1/oauth/token")
            {
                Interlocked.Increment(ref refreshCalls);
                Thread.Sleep(60); // Eşzamanlı yarış simülasyonu
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "acc-fresh-prod",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var repo = new InMemoryNavlungoConnectionRepository();
        await repo.SaveAsync(new NavlungoUserConnectionState
        {
            UserId = "user-concurrent",
            Environment = NavlungoEnvironment.Production,
            AccessToken = "acc-expired",
            RefreshToken = "ref-stable-123",
            AccessTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5),
            StoreId = "store-prod-1",
            ConnectionStatus = NavlungoConnectionStatuses.Connected
        });

        var cfg = new StaticNavlungoAppConfigService(NavlungoEnvironment.Production, "prod-client", "prod-secret");
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var oauth = new NavlungoOAuthService(new HttpClient(handler), cfg, repo, cache, NullLogger<NavlungoOAuthService>.Instance);

        var tasks = Enumerable.Range(0, 5)
            .Select(_ => oauth.EnsureValidAccessTokenAsync("user-concurrent"))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, refreshCalls);
        Assert.All(results, r => Assert.Equal("acc-fresh-prod", r.AccessToken));
        // Navlungo yeni refresh_token dönmediğinde mevcut refresh_token korunmalıdır.
        Assert.All(results, r => Assert.Equal("ref-stable-123", r.RefreshToken));
    }

    [Fact]
    public async Task StoreApiClient_RetriesOnceOn401_AfterForceRefresh()
    {
        int storesCalls = 0;
        int tokenCalls = 0;
        var handler = new ScriptedHttpHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://api-qa.navlungo.com/stores/v1")
            {
                int call = Interlocked.Increment(ref storesCalls);
                if (call == 1)
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);

                Assert.Equal("acc-after-401", req.Headers.Authorization?.Parameter);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    stores = new[] { new { storeId = "st-42", name = "My Store" } }
                });
            }

            if (req.RequestUri!.AbsoluteUri == "https://api-qa.navlungo.com/v1/oauth/token")
            {
                Interlocked.Increment(ref tokenCalls);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "acc-after-401",
                    refresh_token = "ref-rotated-2",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var repo = new InMemoryNavlungoConnectionRepository();
        await repo.SaveAsync(new NavlungoUserConnectionState
        {
            UserId = "user-401",
            Environment = NavlungoEnvironment.Qa,
            AccessToken = "acc-revoked-early",
            RefreshToken = "ref-1",
            AccessTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(45),
            StoreId = "st-42",
            ConnectionStatus = NavlungoConnectionStatuses.Connected
        });

        var cfg = new StaticNavlungoAppConfigService(NavlungoEnvironment.Qa, "qa-id", "qa-sec");
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var httpClient = new HttpClient(handler);
        var oauth = new NavlungoOAuthService(httpClient, cfg, repo, cache, NullLogger<NavlungoOAuthService>.Instance);
        var client = new NavlungoStoreApiClient(httpClient, oauth, NullLogger<NavlungoStoreApiClient>.Instance, new[] { 0 });

        var storesRes = await client.GetStoresAsync("user-401");

        Assert.True(storesRes.IsSuccess);
        Assert.Equal(2, storesCalls);
        Assert.Equal(1, tokenCalls);
        Assert.Single(storesRes.Data!);
        Assert.Equal("st-42", storesRes.Data![0].StoreId);
    }

    [Fact]
    public void EuPidCompliancePolicy_EnforcesMandatoryIdentifiersForEuOrdersUnder150Eur()
    {
        Assert.True(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 45m, "EUR", "sales"));
        Assert.True(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("FR", 120m, "USD", "sales"));
        Assert.False(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 220m, "EUR", "sales"));
        Assert.False(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 20m, "EUR", "documents"));
        Assert.False(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("US", 25m, "USD", "sales"));

        var euItem = new NavlungoOrderItemDto { Sku = "", Description = "Handmade Decor Figurine", Price = 35m, Quantity = 1 };
        NavlungoEuPidCompliancePolicy.ApplyItemCompliance(euItem, "ETSY-999", 0, requiresEuPid: true);

        Assert.Equal("ETSY-ETSY-999-1", euItem.Sku);
        Assert.Equal(euItem.Sku, euItem.MerchantProductIdentifier);
        Assert.Equal($"MFR-{euItem.Sku}", euItem.NonStandardisedManufacturerProductIdentifier);

        Assert.True(NavlungoEuPidCompliancePolicy.IsValidIossNumber("IM3720000224"));
        Assert.False(NavlungoEuPidCompliancePolicy.IsValidIossNumber("EU3720000224"));
        Assert.False(NavlungoEuPidCompliancePolicy.IsValidIossNumber("IM123"));
    }

    [Fact]
    public async Task StoreShipmentProvider_ExecutesQuoteShipCreateLabelGetLabel_AndGuardsDdpCapability()
    {
        var quoteIdWithDdp = Guid.NewGuid();
        var searchId = Guid.NewGuid();
        var shipmentId = Guid.NewGuid();
        List<string>? capturedAdditionalServices = null;

        var fakeClient = new FakeNavlungoStoreApiClient
        {
            QuoteHandler = (uid, sid, req) =>
            {
                Assert.Equal("store-100", sid);
                Assert.Equal("ETSY-4228782400", req.Order.OrderReference);
                return NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>.Ok(new NavlungoCreateOrderQuoteResponse
                {
                    SearchId = searchId,
                    Quotes = new List<NavlungoStoreQuoteDto>
                    {
                        new()
                        {
                            QuoteReference = quoteIdWithDdp,
                            Carrier = "Widect",
                            ServiceType = "Eco Express",
                            Price = 25.89m,
                            Currency = "USD",
                            AdditionalServices = new List<NavlungoAdditionalServiceDto>
                            {
                                new() { ServiceCode = "ddp", PriceAmount = 1.68m, Currency = "USD", IsRequired = false }
                            }
                        }
                    }
                });
            },
            ShipHandler = (uid, sid, orderRef, req) =>
            {
                capturedAdditionalServices = req.SelectedAdditionalServices;
                Assert.Equal(quoteIdWithDdp, req.QuoteReference);
                Assert.Equal(searchId, req.SearchId);
                return NavlungoStoreApiResult<NavlungoShipOrderResponse>.Ok(new NavlungoShipOrderResponse
                {
                    ShipmentId = shipmentId,
                    ShipmentReference = "NVL-778899",
                    TrackingUrl = "https://track.navlungo.com/NVL-778899",
                    CargoLabels = new List<string> { "BARCODE-1" }
                });
            },
            CreateLabelHandler = (_, id) => NavlungoStoreApiResult<NavlungoCreateLabelResponse>.Ok(
                new NavlungoCreateLabelResponse { LastMileTrackingNumber = "9261290422846900040945" }),
            GetLabelHandler = (_, id) => NavlungoStoreApiResult<NavlungoGetLabelResponse>.Ok(
                new NavlungoGetLabelResponse { LabelUrl = "https://cdn.navlungo.com/labels/test.pdf" })
        };

        var repo = new InMemoryNavlungoConnectionRepository();
        await repo.SaveAsync(new NavlungoUserConnectionState
        {
            UserId = "seller-1",
            Environment = NavlungoEnvironment.Production,
            AccessToken = "live-acc",
            RefreshToken = "live-ref",
            AccessTokenExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            StoreId = "store-100",
            StoreName = "My Shop",
            ConnectionStatus = NavlungoConnectionStatuses.Connected
        });

        var provider = new NavlungoStoreShipmentCreationProvider(fakeClient, repo, new StaticCurrentUserAccessor("seller-1"));
        var ctx = new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4228782400,
                BuyerName = "Bryan Sanon",
                BuyerEmail = "bryan@example.com",
                Phone = "+14805550199",
                StreetAddress = "3562 E Presidio Circle",
                City = "Mesa",
                State = "AZ",
                PostalCode = "85213",
                CountryCode = "US",
                TotalPrice = 42.50m,
                Currency = "USD"
            },
            WeightKg = 0.4,
            LengthCm = 25,
            WidthCm = 10.5,
            HeightCm = 24,
            HsCode = "3926400000",
            SelectedSubCarrier = "widect",
            IsDdp = true,
            NotifyEtsy = false
        };

        var result = await provider.CreateShipmentAsync(ctx);

        Assert.True(result.IsSuccess);
        Assert.Equal(shipmentId.ToString(), result.ShipmentId);
        Assert.Equal("9261290422846900040945", result.TrackingNumber);
        Assert.Equal("https://cdn.navlungo.com/labels/test.pdf", result.LabelUrl);
        Assert.NotNull(capturedAdditionalServices);
        Assert.Contains("ddp", capturedAdditionalServices!);

        // DDP desteklenmeyen teklifte "ddp" gönderilmemelidir (store.md kuralı)
        var noDdpQuote = new NavlungoStoreQuoteDto { Carrier = "FedEx", AdditionalServices = new List<NavlungoAdditionalServiceDto>() };
        Assert.Empty(NavlungoStoreShipmentCreationProvider.ResolveSelectedAdditionalServices(noDdpQuote, userRequestedDdp: true));
    }

    [Fact]
    public async Task EfRepository_EncryptsTokensWithDataProtection_IsolatesPerUser_AndFallsBackToSqlite()
    {
        string tempDb = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"navlungo_test_{Guid.NewGuid():N}.db");
        try
        {
            var dbOpts = new DbContextOptionsBuilder<EtsyMarketPlaceDbContext>()
                .UseNpgsql("Host=127.0.0.1;Port=59999;Database=unreachable_test;Username=u;Password=p;Timeout=1;Command Timeout=1")
                .Options;

            await using var db = new EtsyMarketPlaceDbContext(dbOpts);
            var protectorProvider = new EphemeralDataProtectionProvider();
            await using var sqliteStore = new SqliteEtsyIntegrationStore(
                Options.Create(new EtsyIntegrationOptions { DatabasePath = tempDb }),
                protectorProvider);

            var repo = new EfPostgreSqlNavlungoConnectionRepository(
                db, protectorProvider, NullLogger<EfPostgreSqlNavlungoConnectionRepository>.Instance, sqliteStore);

            await repo.SaveAsync(new NavlungoUserConnectionState
            {
                UserId = "user-alpha",
                Environment = NavlungoEnvironment.Qa,
                AccessToken = "SUPER-SECRET-ACCESS-TOKEN",
                RefreshToken = "SUPER-SECRET-REFRESH-TOKEN",
                AccessTokenExpiresAtUtc = DateTime.UtcNow.AddHours(1),
                StoreId = "store-alpha",
                StoreName = "Alpha Shop",
                ConnectionStatus = NavlungoConnectionStatuses.Connected
            });

            // Ham SQLite satırı düz metin token içermemelidir!
            var rawEntity = await sqliteStore.GetUserNavlungoConnectionAsync("user-alpha");
            Assert.NotNull(rawEntity);
            Assert.DoesNotContain("SUPER-SECRET-ACCESS-TOKEN", rawEntity!.EncryptedAccessToken);
            Assert.DoesNotContain("SUPER-SECRET-REFRESH-TOKEN", rawEntity.EncryptedRefreshToken);

            // Repository üzerinden okunduğunda doğru çözülmelidir ve diğer kullanıcı erişememelidir.
            var alpha = await repo.GetByUserIdAsync("user-alpha");
            var beta = await repo.GetByUserIdAsync("user-beta");
            Assert.NotNull(alpha);
            Assert.Equal("SUPER-SECRET-ACCESS-TOKEN", alpha!.AccessToken);
            Assert.Equal("SUPER-SECRET-REFRESH-TOKEN", alpha.RefreshToken);
            Assert.Equal("store-alpha", alpha.StoreId);
            Assert.Null(beta);

            // NavlungoAppConfigService: ClientSecret şifrelenmeli, Admin görünümünde maskelenmeli ve boş gönderilince korunmalıdır.
            var optionsMonitor = new StaticOptionsMonitor<NavlungoStoreApiOptions>(new NavlungoStoreApiOptions());
            var appCfgSvc = new NavlungoAppConfigService(
                db, optionsMonitor, protectorProvider, NullLogger<NavlungoAppConfigService>.Instance, sqliteStore);

            var savedView = await appCfgSvc.SaveAdminConfigAsync(new SaveNavlungoAdminAppConfigDto
            {
                Environment = "Production",
                ClientId = "nav-client-prod-01",
                ClientSecret = "VERY-SECRET-NAVLUNGO-KEY-9999",
                CallbackUrl = "https://app.example.com/api/navlungo/oauth/callback",
                FrontendReturnUrl = "/orders"
            });

            Assert.True(savedView.IsConfigured);
            Assert.True(savedView.HasClientSecret);
            Assert.Equal("Production", savedView.Environment);
            Assert.DoesNotContain("VERY-SECRET-NAVLUNGO-KEY-9999", savedView.ClientSecretMask);

            // Raw kayıtta ClientSecret düz metin olmamalıdır
            var rawAppCfg = await sqliteStore.GetNavlungoAppConfigAsync();
            Assert.NotNull(rawAppCfg);
            Assert.DoesNotContain("VERY-SECRET-NAVLUNGO-KEY-9999", rawAppCfg!.EncryptedClientSecret);

            // ClientSecret boş bırakılıp ortam QA'ya alındığında mevcut secret korunmalıdır
            await appCfgSvc.SaveAdminConfigAsync(new SaveNavlungoAdminAppConfigDto
            {
                Environment = "Qa",
                ClientId = "nav-client-qa-01",
                ClientSecret = "",
                CallbackUrl = "",
                FrontendReturnUrl = "/orders"
            });
            var effective = await appCfgSvc.GetEffectiveConfigAsync("http://5.180.81.148:5263");
            Assert.Equal(NavlungoEnvironment.Qa, effective.Environment);
            Assert.Equal("VERY-SECRET-NAVLUNGO-KEY-9999", effective.ClientSecret);
            Assert.Equal("http://5.180.81.148:5263/api/navlungo/oauth/callback", effective.CallbackUrl);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { if (System.IO.File.Exists(tempDb)) System.IO.File.Delete(tempDb); } catch { }
        }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    [Fact]
    public void CreateStoreValidator_EnforcesFirstLineLength10To30_AndCorporateTaxOffice()
    {
        var validator = new CreateNavlungoStoreCommandValidator();
        var invalidCmd = new CreateNavlungoStoreCommand(
            "Test Shop",
            null,
            new NavlungoStoreAddress
            {
                Type = "Corporate",
                IdentificationNumber = "1234567890",
                CompanyName = "",
                TaxOffice = "",
                ContactName = "Ali Veli",
                ContactPhone = "+905551112233",
                ContactMail = "ali@example.com",
                CountryCode = "TR",
                City = "İstanbul",
                Town = "Kadıköy",
                PostalCode = "34710",
                FirstLine = "Kısa" // < 10 karakter
            },
            null,
            InvoiceSameAsStore: true);

        var res = validator.Validate(invalidCmd);
        Assert.False(res.IsValid);
        Assert.Contains(res.Errors, e => e.PropertyName.Contains("FirstLine"));
        Assert.Contains(res.Errors, e => e.PropertyName.Contains("TaxOffice"));
        Assert.Contains(res.Errors, e => e.PropertyName.Contains("CompanyName"));
    }

    [Fact]
    public void ParseApiError_MapsKnownNavlungoVoidErrorCodesToTurkish()
    {
        var (code, msg) = NavlungoStoreApiClient.ParseApiError(
            "{\"code\":\"shipmentalreadyinwarehouse.error\",\"message\":\"Already in warehouse\"}",
            HttpStatusCode.BadRequest);

        Assert.Equal("shipmentalreadyinwarehouse.error", code);
        Assert.Contains("deposuna ulaştığı", msg);
    }

    [Fact]
    public async Task Orchestrator_UsesOfficialStoreApiQuotesWhenConnected_AndNeverFalselyMarksFallbackAsLive()
    {
        var fakeStoreApi = new FakeNavlungoStoreApiClient
        {
            QuoteHandler = (uid, sid, req) => NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>.Ok(
                new NavlungoCreateOrderQuoteResponse
                {
                    SearchId = Guid.NewGuid(),
                    Quotes = new List<NavlungoStoreQuoteDto>
                    {
                        new()
                        {
                            QuoteReference = Guid.NewGuid(),
                            Carrier = "Widect",
                            ServiceType = "Eco Express",
                            Price = 19.45m,
                            Currency = "USD",
                            MinTransitTime = 3,
                            MaxTransitTime = 6,
                            AdditionalServices = new List<NavlungoAdditionalServiceDto>
                            {
                                new() { ServiceCode = "ddp", PriceAmount = 1.65m, Currency = "USD", IsRequired = false }
                            }
                        }
                    }
                })
        };

        var repo = new InMemoryNavlungoConnectionRepository();
        await repo.SaveAsync(new NavlungoUserConnectionState
        {
            UserId = "seller-quotes",
            Environment = NavlungoEnvironment.Production,
            AccessToken = "valid-acc",
            RefreshToken = "valid-ref",
            AccessTokenExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            StoreId = "store-quotes-1",
            StoreName = "Live Shop",
            ConnectionStatus = NavlungoConnectionStatuses.Connected
        });

        var orchestrator = new ShipmentOrchestratorService(
            new ShipmentCreationManager(),
            new DummyLogisticsApiClient(),
            navlungoStoreApiClient: fakeStoreApi,
            navlungoConnectionRepository: repo,
            currentUserAccessor: new StaticCurrentUserAccessor("seller-quotes"));

        var liveResp = await orchestrator.GetCarrierQuotesAsync(new CarrierQuotesQuery
        {
            CountryCode = "US",
            PostalCode = "85213",
            City = "Mesa",
            State = "AZ",
            WeightKg = 0.5,
            WidthCm = 15,
            LengthCm = 20,
            HeightCm = 10,
            ReceiptId = 123456
        });

        var navLive = liveResp.Quotes.Where(q => q.CarrierKey == "navlungo").ToList();
        Assert.Single(navLive);
        Assert.True(navLive[0].IsLive);
        Assert.Equal("Canlı teklif", navLive[0].QuoteSourceBadge);
        Assert.Equal(19.45m, navLive[0].PriceUsd);

        // Store API hata döndürdüğünde yedek tarifeye düşmeli ve ASLA IsLive = true olmamalı!
        fakeStoreApi.QuoteHandler = (_, _, _) => NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>.Fail(503, "Service unavailable");
        var fallbackResp = await orchestrator.GetCarrierQuotesAsync(new CarrierQuotesQuery
        {
            CountryCode = "US",
            PostalCode = "85213",
            WeightKg = 0.5
        });

        var navFallback = fallbackResp.Quotes.Where(q => q.CarrierKey == "navlungo").ToList();
        Assert.NotEmpty(navFallback);
        Assert.All(navFallback, q => Assert.False(q.IsLive));
        Assert.All(navFallback, q => Assert.Equal("Tahmini tarife", q.QuoteSourceBadge));
    }

    [Fact]
    public void ShippingApiFormatHelper_FormatsUsHtsTrGtipAndSplitsPhones()
    {
        Assert.Equal("3926.40.00.00", NavlungoShippingFormatHelper.FormatHsCode("3926400000", "US"));
        Assert.Equal("392640000000", NavlungoShippingFormatHelper.FormatHsCode("39264000", "DE"));

        var (usCode, usNum) = NavlungoShippingFormatHelper.SplitPhone("+1 (480) 555-0199", "US");
        Assert.Equal("+1", usCode);
        Assert.Equal("4805550199", usNum);

        var (trCode, trNum) = NavlungoShippingFormatHelper.SplitPhone("05321234567", "TR");
        Assert.Equal("+90", trCode);
        Assert.Equal("5321234567", trNum);
    }

    [Fact]
    public void ParseShippingApiError_ExtractsProblemDetailsExtensionsAndBillingGuidance()
    {
        const string json = """
        {
          "type": "Validation/InvalidRequest",
          "status": 400,
          "problemCode": "billing_address_not_allowed",
          "title": "Bad Request",
          "detail": "Billing address of the organization cannot be used for a shipment. Please correct the listed fields.",
          "extensions": {
            "errors": {
              "senderShippingAddress": ["Cannot match organization billing address"]
            }
          }
        }
        """;

        var (code, msg) = NavlungoShippingApiClient.ParseShippingApiError(json, HttpStatusCode.BadRequest);

        Assert.Equal("billing_address_not_allowed", code);
        Assert.Contains("senderShippingAddress", msg);
        Assert.Contains("Cannot match organization billing address", msg);
        Assert.Contains("Navlungo organizasyon fatura adresi gönderi için kullanılamaz", msg);
    }

    [Fact]
    public void SenderAddress_ToShippingOnlyCopy_StripsTaxOfficeWhilePreservingShippingFields()
    {
        var original = new NavlungoShippingSenderAddress
        {
            ContactName = "Erhan Keskin",
            CompanyName = "Atolye 3D",
            CountryCode = "TR",
            City = "Istanbul",
            Town = "Kadikoy",
            PostalCode = "34710",
            FirstLine = "Moda Caddesi No 10 Daire 2",
            Email = "info@example.com",
            PhoneCode = "+90",
            PhoneNumber = "5321234567",
            IdentificationNumber = "1234567890",
            TaxOffice = "Kadikoy VD"
        };

        var copy = original.ToShippingOnlyCopy();

        Assert.Null(copy.TaxOffice);
        Assert.Equal("Kadikoy VD", original.TaxOffice);
        Assert.Equal(original.ContactName, copy.ContactName);
        Assert.Equal(original.FirstLine, copy.FirstLine);
        Assert.Equal(original.IdentificationNumber, copy.IdentificationNumber);
    }

    [Fact]
    public async Task ShippingApiClient_CachesClientCredentialsToken_RetriesOnceOn401_AndParsesInvalidClient()
    {
        int tokenCalls = 0;
        int rateCalls = 0;
        var handler = new ScriptedHttpHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://identity-qa.navlungo.com/connect/token")
            {
                int tc = Interlocked.Increment(ref tokenCalls);
                string body = req.Content!.ReadAsStringAsync().Result;
                Assert.Contains("grant_type=client_credentials", body);
                Assert.Contains("shipping_rates_write", body);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = $"ship-tok-{tc}",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }

            if (req.RequestUri!.AbsoluteUri == "https://api-qa.navlungo.com/api/shipping/v1/rates")
            {
                int rc = Interlocked.Increment(ref rateCalls);
                if (rc == 1) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                Assert.Equal("ship-tok-2", req.Headers.Authorization?.Parameter);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    reference = 458213,
                    searchId = Guid.NewGuid(),
                    rates = new[]
                    {
                        new { rateId = Guid.NewGuid(), price = 22.40m, currency = "USD", serviceType = "express", carrier = "United Parcel Service", minTransitTime = 2, maxTransitTime = 4, description = "UPS Express", chargeableWeight = 1.0m }
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var credRepo = new InMemoryShippingCredRepo();
        await credRepo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "ship-user-1",
            Environment = NavlungoEnvironment.Qa,
            ClientId = "qa-client-id-1",
            ClientSecret = "qa-client-secret-1",
            IsVerified = true
        });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var client = new NavlungoShippingApiClient(new HttpClient(handler), credRepo, cache, NullLogger<NavlungoShippingApiClient>.Instance);

        var res = await client.CreateRatesAsync("ship-user-1", new NavlungoShippingRatesRequest());
        Assert.True(res.IsSuccess);
        Assert.Equal(458213, res.Data!.Reference);
        Assert.Equal(2, tokenCalls); // İlk token + 401 sonrası tek yenileme
        Assert.Equal(2, rateCalls);

        // Hatalı kimlik bilgisi parsing testi (token.md HTTP 500 + invalid_client)
        var (errCode, errMsg) = NavlungoShippingApiClient.ParseTokenError(
            "{\"status\":500,\"extensions\":{\"exceptionDetails\":{\"error\":\"invalid_client\"}}}",
            HttpStatusCode.InternalServerError,
            NavlungoEnvironment.Qa);
        Assert.Equal("invalid_client", errCode);
        Assert.Contains("invalid_client", errMsg);
    }

    [Theory]
    [InlineData("{\"status\":500,\"title\":\"Unexpected error\",\"detail\":\"Identity server unavailable\"}", "http_500", "Identity server unavailable")]
    [InlineData("{\"error\":\"unauthorized_client\",\"error_description\":\"Client is disabled\"}", "unauthorized_client", "Client is disabled")]
    [InlineData("{\"status\":500,\"extensions\":{\"exceptionDetails\":{\"error\":\"access_denied\",\"error_description\":\"Account suspended\"}}}", "access_denied", "Account suspended")]
    [InlineData("Upstream gateway returned 500", "http_500", "Upstream gateway returned 500")]
    public void ParseTokenError_ExtractsDetailedUpstreamMessage(string body, string expectedCode, string expectedSnippet)
    {
        var (errCode, errMsg) = NavlungoShippingApiClient.ParseTokenError(
            body,
            HttpStatusCode.InternalServerError,
            NavlungoEnvironment.Production);

        Assert.Equal(expectedCode, errCode);
        Assert.Contains("HTTP 500", errMsg);
        Assert.Contains(expectedSnippet, errMsg);
    }

    [Fact]
    public async Task TestShippingCredentialsHandler_Failure_ClearsIsVerifiedAndSavesLastError()
    {
        var repo = new InMemoryShippingCredRepo();
        await repo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "u-test",
            Environment = NavlungoEnvironment.Production,
            ClientId = "cid-prod",
            ClientSecret = "sec-prod",
            IsVerified = true
        });

        var api = new FakeNavlungoShippingApiClient
        {
            TokenHandler = (_, _, _) => NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Fail(500, "invalid_client", "invalid_client")
        };

        var handler = new TestNavlungoShippingCredentialsHandler(new StaticCurrentUserAccessor("u-test"), repo, api);
        var resp = await handler.Handle(new TestNavlungoShippingCredentialsCommand("Production", "cid-prod", null), CancellationToken.None);

        Assert.False(resp.Success);
        var updated = await repo.GetByUserIdAsync("u-test");
        Assert.NotNull(updated);
        Assert.False(updated!.IsVerified);
        Assert.Equal("invalid_client", updated.LastError);
        Assert.NotNull(updated.LastTestedAtUtc);
    }

    [Fact]
    public async Task TestShippingCredentialsHandler_ChangingEnvOrClientIdWithoutNewSecret_ReturnsBadRequest()
    {
        var repo = new InMemoryShippingCredRepo();
        await repo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "u-guard",
            Environment = NavlungoEnvironment.Production,
            ClientId = "cid-old",
            ClientSecret = "sec-old",
            IsVerified = true
        });

        var called = false;
        var api = new FakeNavlungoShippingApiClient
        {
            TokenHandler = (_, _, _) => { called = true; return NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Ok(new NavlungoOAuthTokenResult()); }
        };

        var handler = new TestNavlungoShippingCredentialsHandler(new StaticCurrentUserAccessor("u-guard"), repo, api);
        var resp = await handler.Handle(new TestNavlungoShippingCredentialsCommand("Qa", "cid-old", null), CancellationToken.None);
        var resp2 = await handler.Handle(new TestNavlungoShippingCredentialsCommand("Production", "cid-new", null), CancellationToken.None);

        Assert.False(resp.Success);
        Assert.Equal(400, resp.StatusCode);
        Assert.False(resp2.Success);
        Assert.Equal(400, resp2.StatusCode);
        Assert.False(called);
    }

    [Fact]
    public async Task SaveShippingConfigHandler_ChangingEnvOrClientIdWithoutNewSecret_ReturnsBadRequest()
    {
        var repo = new InMemoryShippingCredRepo();
        await repo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "u-save-guard",
            Environment = NavlungoEnvironment.Production,
            ClientId = "cid-old",
            ClientSecret = "sec-old",
            IsVerified = true
        });

        var api = new FakeNavlungoShippingApiClient();
        var handler = new SaveNavlungoShippingConfigHandler(new StaticCurrentUserAccessor("u-save-guard"), repo, api);
        var resp = await handler.Handle(new SaveNavlungoShippingConfigCommand(new SaveNavlungoShippingConfigDto
        {
            Environment = "Qa",
            ClientId = "cid-old",
            ClientSecret = null
        }), CancellationToken.None);

        Assert.False(resp.Success);
        Assert.Equal(400, resp.StatusCode);
    }

    [Theory]
    [InlineData("{\"type\":\"Authentication/InvalidScope\",\"title\":\"Unauthorized\",\"detail\":\"Missing scope\"}", HttpStatusCode.Unauthorized, "invalid_scope", "InvalidScope")]
    [InlineData("{\"type\":\"Authentication/InvalidClaim\",\"title\":\"Unauthorized\",\"detail\":\"Missing can_create_labels\"}", HttpStatusCode.Unauthorized, "invalid_claim", "InvalidClaim")]
    [InlineData("{\"detail\":\"Bad token\"}", HttpStatusCode.Unauthorized, "unauthorized", "Client ID / Client Secret")]
    [InlineData("{\"code\":\"createshipment.invalidgtipcodesareexist.error\",\"message\":\"Invalid gtip\"}", HttpStatusCode.BadRequest, "createshipment.invalidgtipcodesareexist.error", "HS/GTİP")]
    [InlineData("{\"code\":\"shipmentalreadyinwarehouse.error\",\"message\":\"In warehouse\"}", HttpStatusCode.BadRequest, "shipmentalreadyinwarehouse.error", "depoya ulaştığı için iptal edilemez")]
    [InlineData("{\"code\":\"record.not.found\",\"message\":\"Not found\"}", HttpStatusCode.NotFound, "record.not.found", "bulunamadı")]
    [InlineData("", HttpStatusCode.TooManyRequests, "rate_limit", "hız limitine")]
    public void ParseShippingApiError_MapsAuthClaimsAndBusinessCodesAccurately(
        string body, HttpStatusCode status, string expectedCode, string expectedSnippet)
    {
        var (code, message) = NavlungoShippingApiClient.ParseShippingApiError(body, status);

        Assert.Equal(expectedCode, code);
        Assert.Contains(expectedSnippet, message);
        Assert.DoesNotContain("Navlungo ile Bağlan", message);
    }

    [Fact]
    public async Task ShippingApiClient_VoidAndEtgb_DeserializeOfficialResponseModels()
    {
        var credRepo = new InMemoryShippingCredRepo();
        await credRepo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "u-models",
            Environment = NavlungoEnvironment.Qa,
            ClientId = "cid",
            ClientSecret = "sec"
        });

        var handler = new ScriptedHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/connect/token", StringComparison.OrdinalIgnoreCase))
                return JsonResponse(HttpStatusCode.OK, new { access_token = "tok-1", expires_in = 3600, token_type = "Bearer" });
            if (path.EndsWith("/void", StringComparison.OrdinalIgnoreCase))
                return JsonResponse(HttpStatusCode.OK, new { reference = 458213, status = "cancelled", cancelledAt = "17.09.2026 10:15" });
            if (path.EndsWith("/etgb/download-url", StringComparison.OrdinalIgnoreCase))
                return JsonResponse(HttpStatusCode.OK, new { reference = 458213, etgbNumber = "26341300EX000123", fileName = (string?)null, downloadUrl = (string?)null });
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new NavlungoShippingApiClient(
            new HttpClient(handler),
            credRepo,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<NavlungoShippingApiClient>.Instance);

        var voidRes = await client.VoidShipmentAsync("u-models", 458213);
        Assert.True(voidRes.IsSuccess);
        Assert.Equal(458213, voidRes.Data!.Reference);
        Assert.Equal("cancelled", voidRes.Data.Status);
        Assert.Equal("17.09.2026 10:15", voidRes.Data.CancelledAt);

        var etgbRes = await client.GetEtgbDownloadUrlAsync("u-models", 458213);
        Assert.True(etgbRes.IsSuccess);
        Assert.Equal(458213, etgbRes.Data!.Reference);
        Assert.Equal("26341300EX000123", etgbRes.Data.EtgbNumber);
        Assert.Null(etgbRes.Data.FileName);
        Assert.Null(etgbRes.Data.DownloadUrl);
    }

    [Fact]
    public void SenderAddressValidation_AndFormatHelpers_EnforceRatesMdLimits()
    {
        var individualBad = new NavlungoShippingSenderAddress
        {
            ContactName = "Ali",
            CountryCode = "TR",
            City = new string('A', 51),
            Town = "Kadıköy",
            PostalCode = "34710",
            FirstLine = new string('X', 35),
            Email = "ali@example.com",
            PhoneNumber = "123",
            IdentificationNumber = "1234567890" // 10 hane bireyselde geçersiz (11 olmalı)
        };
        var missingInd = individualBad.GetMissingFields();
        Assert.Contains(missingInd, m => m.Contains("Ad Soyad"));
        Assert.Contains(missingInd, m => m.Contains("Şehir"));
        Assert.Contains(missingInd, m => m.Contains("Adres Satırı 1"));
        Assert.Contains(missingInd, m => m.Contains("Telefon"));
        Assert.Contains(missingInd, m => m.Contains("TCKN"));

        var corporateOk = new NavlungoShippingSenderAddress
        {
            ContactName = "Ayşe Yılmaz",
            CompanyName = "Yılmaz Ltd.",
            CountryCode = "TR",
            City = "İstanbul",
            Town = "Kadıköy",
            PostalCode = "34710",
            FirstLine = "Caferağa Mah. Moda Cad. No:12",
            Email = "ayse@yilmaz.com",
            PhoneNumber = "5321234567",
            IdentificationNumber = "1234567890" // 10 hane VKN kurumsalda geçerli
        };
        Assert.True(corporateOk.IsComplete);

        Assert.Equal("Al Buyer", NavlungoShippingFormatHelper.NormalizeContactName("Al"));
        Assert.Equal(50, NavlungoShippingFormatHelper.NormalizeContactName(new string('Z', 80)).Length);
        Assert.Equal("EUR", NavlungoShippingFormatHelper.NormalizeCurrency("eur"));
        Assert.Equal("USD", NavlungoShippingFormatHelper.NormalizeCurrency("JPY"));
        Assert.False(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 50m, "EUR", "document"));
        Assert.False(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 50m, "EUR", "documents"));
        Assert.True(NavlungoEuPidCompliancePolicy.RequiresEuProductIdentifiers("DE", 50m, "EUR", "sales"));
    }

    [Fact]
    public async Task ShippingApiClient_GetShipment_GetTracking_UploadDocuments_CallExpectedEndpointsAndDeserialize()
    {
        var credRepo = new InMemoryShippingCredRepo();
        await credRepo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "u-p2",
            Environment = NavlungoEnvironment.Qa,
            ClientId = "cid",
            ClientSecret = "sec"
        });

        string? seenShipmentQuery = null;
        var handler = new ScriptedHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/connect/token", StringComparison.OrdinalIgnoreCase))
                return JsonResponse(HttpStatusCode.OK, new { access_token = "tok-p2", expires_in = 3600, token_type = "Bearer" });
            if (path.EndsWith("/api/shipping/v1/shipments", StringComparison.OrdinalIgnoreCase) && req.Method == HttpMethod.Get)
            {
                seenShipmentQuery = req.RequestUri.Query;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    shipmentId = Guid.NewGuid(),
                    reference = 458213,
                    status = "in-warehouse",
                    trackingNumber = "NVL000000458213",
                    carrier = "United Parcel Service",
                    serviceType = "express",
                    price = new { amount = 62.1, currency = "USD" },
                    chargeableWeight = 4.0,
                    packageLabels = new[] { "458213-1" }
                });
            }
            if (path.EndsWith("/tracking", StringComparison.OrdinalIgnoreCase) && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    reference = 458213,
                    trackingNumber = "NVL000000458213",
                    lastMileTrackingNumber = "1Z9A77910409209526",
                    originCountry = "TUR",
                    destinationCountry = "USA",
                    carrier = "NVL",
                    originLocation = "Istanbul",
                    destinationLocation = "New York",
                    checkpoints = new[]
                    {
                        new { checkpointTime = "23.09.2026 09:22", status = "In Transit", subStatusMessage = "On the way" }
                    }
                });
            }
            if (path.EndsWith("/documents", StringComparison.OrdinalIgnoreCase) && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    documents = new[]
                    {
                        new { fileName = "inv.pdf", type = "original-invoice", contentType = "application/pdf", uploadUrl = "https://s3.example.com/inv.pdf" }
                    },
                    alreadyExistingFileNames = new[] { "old.pdf" }
                });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new NavlungoShippingApiClient(
            new HttpClient(handler),
            credRepo,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<NavlungoShippingApiClient>.Instance);

        var detail = await client.GetShipmentAsync("u-p2", 458213);
        Assert.True(detail.IsSuccess);
        Assert.Equal("?reference=458213", seenShipmentQuery);
        Assert.Equal("in-warehouse", detail.Data!.Status);
        Assert.Equal(62.1m, detail.Data.Price!.Amount);

        var tracking = await client.GetTrackingAsync("u-p2", 458213);
        Assert.True(tracking.IsSuccess);
        Assert.Equal("1Z9A77910409209526", tracking.Data!.LastMileTrackingNumber);
        Assert.Single(tracking.Data.Checkpoints);
        Assert.Equal("In Transit", tracking.Data.Checkpoints[0].Status);

        var upload = await client.UploadDocumentsAsync("u-p2", 458213, new NavlungoShippingUploadDocumentsRequest
        {
            Documents = new List<NavlungoShippingDocumentInputDto>
            {
                new() { FileName = "inv.pdf", Type = "original-invoice" }
            }
        });
        Assert.True(upload.IsSuccess);
        Assert.Single(upload.Data!.Documents);
        Assert.Equal("https://s3.example.com/inv.pdf", upload.Data.Documents[0].UploadUrl);
        Assert.Single(upload.Data.AlreadyExistingFileNames);
    }

    [Fact]
    public async Task ShippingApiHandlers_ValidateReferenceAndDocumentRules()
    {
        var api = new FakeNavlungoShippingApiClient();
        var user = new StaticCurrentUserAccessor("u-handlers");

        var uploadHandler = new UploadNavlungoShippingDocumentsHandler(user, api);
        // Empty documents
        var emptyRes = await uploadHandler.Handle(new UploadNavlungoShippingDocumentsCommand(458213, new NavlungoShippingUploadDocumentsRequest()), CancellationToken.None);
        Assert.False(emptyRes.Success);
        Assert.Equal(400, emptyRes.StatusCode);

        // Duplicate filename
        var dupRes = await uploadHandler.Handle(new UploadNavlungoShippingDocumentsCommand(458213, new NavlungoShippingUploadDocumentsRequest
        {
            Documents = new List<NavlungoShippingDocumentInputDto>
            {
                new() { FileName = "a.pdf", Type = "original-invoice" },
                new() { FileName = "A.PDF", Type = "msds" }
            }
        }), CancellationToken.None);
        Assert.False(dupRes.Success);
        Assert.Equal(400, dupRes.StatusCode);

        // e-archive missing eArchiveInfo
        var missingEArch = await uploadHandler.Handle(new UploadNavlungoShippingDocumentsCommand(458213, new NavlungoShippingUploadDocumentsRequest
        {
            Documents = new List<NavlungoShippingDocumentInputDto>
            {
                new() { FileName = "ea.pdf", Type = "e-archive" }
            }
        }), CancellationToken.None);
        Assert.False(missingEArch.Success);
        Assert.Equal(400, missingEArch.StatusCode);

        // eArchiveInfo passed on non e-archive
        var wrongEArch = await uploadHandler.Handle(new UploadNavlungoShippingDocumentsCommand(458213, new NavlungoShippingUploadDocumentsRequest
        {
            Documents = new List<NavlungoShippingDocumentInputDto>
            {
                new() { FileName = "inv.pdf", Type = "original-invoice", EArchiveInfo = new NavlungoShippingEArchiveInfoDto { Date = "2026-09-15T00:00:00", Number = "ABC2026000000001" } }
            }
        }), CancellationToken.None);
        Assert.False(wrongEArch.Success);
        Assert.Equal(400, wrongEArch.StatusCode);

        // Valid e-archive
        var okUpload = await uploadHandler.Handle(new UploadNavlungoShippingDocumentsCommand(458213, new NavlungoShippingUploadDocumentsRequest
        {
            Documents = new List<NavlungoShippingDocumentInputDto>
            {
                new() { FileName = "ea.pdf", Type = "e-archive", EArchiveInfo = new NavlungoShippingEArchiveInfoDto { Date = "2026-09-15T00:00:00", Number = "ABC2026000000001" } }
            }
        }), CancellationToken.None);
        Assert.True(okUpload.Success);

        // Invalid reference checks + valid delegations
        var detailHandler = new GetNavlungoShippingShipmentDetailHandler(user, api);
        Assert.Equal(400, (await detailHandler.Handle(new GetNavlungoShippingShipmentDetailQuery(0), CancellationToken.None)).StatusCode);
        Assert.True((await detailHandler.Handle(new GetNavlungoShippingShipmentDetailQuery(458213), CancellationToken.None)).Success);

        var trackHandler = new GetNavlungoShippingTrackingHandler(user, api);
        Assert.Equal(400, (await trackHandler.Handle(new GetNavlungoShippingTrackingQuery(-1), CancellationToken.None)).StatusCode);
        Assert.True((await trackHandler.Handle(new GetNavlungoShippingTrackingQuery(458213), CancellationToken.None)).Success);

        var etgbHandler = new GetNavlungoShippingEtgbUrlHandler(user, api);
        Assert.True((await etgbHandler.Handle(new GetNavlungoShippingEtgbUrlQuery(458213), CancellationToken.None)).Success);

        var voidHandler = new VoidNavlungoShippingShipmentHandler(user, api);
        Assert.True((await voidHandler.Handle(new VoidNavlungoShippingShipmentCommand(458213), CancellationToken.None)).Success);
    }

    [Fact]
    public async Task ShippingApiProvider_CreatesShipmentAndReturnsBase64PdfLabel_WithRequiredServices()
    {
        var searchId = Guid.NewGuid();
        var rateId = Guid.NewGuid();
        List<string>? capturedServices = null;

        var fakeShippingApi = new FakeNavlungoShippingApiClient
        {
            RatesHandler = (_, _) => NavlungoStoreApiResult<NavlungoShippingRatesResponse>.Ok(new NavlungoShippingRatesResponse
            {
                Reference = 900123,
                SearchId = searchId,
                Rates = new List<NavlungoShippingRateDto>
                {
                    new()
                    {
                        RateId = rateId,
                        Carrier = "United Parcel Service",
                        ServiceType = "express",
                        Description = "UPS Express Saver",
                        Price = 31.50m,
                        Currency = "USD",
                        ChargeableWeight = 1.0m,
                        Services = new List<NavlungoShippingRateServiceDto>
                        {
                            new() { Code = "ddp", Price = 4.50m, Currency = "USD", IsRequired = false },
                            new() { Code = "customs-tax-duty", Price = 2.10m, Currency = "USD", IsRequired = true },
                            new() { Code = "premium-tracking", Price = 5.00m, Currency = "USD", IsRequired = false }
                        }
                    }
                }
            }),
            ShipmentHandler = (_, req) =>
            {
                capturedServices = req.SelectedServices;
                return NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>.Ok(new NavlungoShippingCreateShipmentResponse
                {
                    ShipmentId = Guid.NewGuid(),
                    Reference = 900123,
                    TrackingNumber = "NVL000000900123",
                    TrackingUrl = "https://navlungo.com/track?trackingNumber=NVL000000900123",
                    TotalPrice = 38.10m,
                    Currency = "USD"
                });
            },
            LabelHandler = (_, _) => NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>.Ok(new NavlungoShippingCreateLabelResponse
            {
                TrackingNumber = "NVL000000900123",
                LastMileTrackingNumber = "1Z999AA10123456784",
                LastMileCarrier = "ups",
                Created = true,
                Label = new NavlungoShippingLabelFileDto { ContentType = "application/pdf", Base64 = "JVBERi0xLjQKTEST" }
            })
        };

        var credRepo = new InMemoryShippingCredRepo();
        await credRepo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "ship-seller",
            Environment = NavlungoEnvironment.Qa,
            ClientId = "cid-1",
            ClientSecret = "csec-1",
            IsVerified = true,
            SenderAddress = new NavlungoShippingSenderAddress
            {
                ContactName = "Erhan Keskin",
                CountryCode = "TR",
                City = "İstanbul",
                Town = "Kadıköy",
                PostalCode = "34710",
                FirstLine = "Caferaga Mah Moda Cad No 12",
                Email = "erhan@example.com",
                PhoneCode = "+90",
                PhoneNumber = "5321234567",
                IdentificationNumber = "12345678901"
            }
        });

        var provider = new NavlungoStoreShipmentCreationProvider(
            new FakeNavlungoStoreApiClient(),
            new InMemoryNavlungoConnectionRepository(),
            new StaticCurrentUserAccessor("ship-seller"),
            null,
            fakeShippingApi,
            credRepo);

        var result = await provider.CreateShipmentAsync(new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 555111,
                BuyerName = "John Carter",
                BuyerEmail = "john@example.com",
                Phone = "+12125550147",
                StreetAddress = "350 5th Ave Suite 4400",
                City = "New York",
                State = "NY",
                PostalCode = "10001",
                CountryCode = "US",
                TotalPrice = 45m,
                Currency = "USD"
            },
            WeightKg = 0.5,
            LengthCm = 20,
            WidthCm = 15,
            HeightCm = 10,
            HsCode = "3926400000",
            SelectedSubCarrier = "ups",
            IsDdp = true,
            NotifyEtsy = false
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("1Z999AA10123456784", result.TrackingNumber);
        Assert.Equal("JVBERi0xLjQKTEST", result.LabelBase64);
        Assert.NotNull(capturedServices);
        Assert.Contains("customs-tax-duty", capturedServices!);
        Assert.Contains("ddp", capturedServices!);
        Assert.DoesNotContain("premium-tracking", capturedServices!);
    }

    [Fact]
    public void NavlungoShippingHsResolver_ResolvesRealUsHtsLeafCodes_AndTwelveDigitTrGtipForNonUs()
    {
        // 3926400000 -> US HTSUS'ta 3926.40.00.00 geçersizdir; gerçek yaprak kod 3926.40.00.90 çözülmelidir.
        string usFigurines = NavlungoShippingHsResolver.Resolve("3926400000", "US");
        Assert.Equal("3926.40.00.90", usFigurines);
        Assert.True(ShipEntegraHsCodeCatalog.IsUsCode(usFigurines));

        // 3926909990 -> 3926.90.99.89 (gerçek ABD HTS yaprak kodu)
        string usPlastics = NavlungoShippingHsResolver.Resolve("3926909990", "US");
        Assert.Equal("3926.90.99.89", usPlastics);
        Assert.True(ShipEntegraHsCodeCatalog.IsUsCode(usPlastics));

        // Zaten geçerli 10 haneli ABD HTS kodu aynen korunmalıdır
        Assert.Equal("6109.10.00.12", NavlungoShippingHsResolver.Resolve("6109100012", "US"));
        Assert.Equal("3926.40.00.10", NavlungoShippingHsResolver.Resolve("3926.40.00.10", "US"));

        // Boş/kısa kod güvenli varsayılana düşmelidir
        Assert.Equal("3926.40.00.90", NavlungoShippingHsResolver.Resolve("", "US"));

        // AB / ABD dışı ülkelerde 12 haneli TR GTİP üretilmelidir
        Assert.Equal("392640000000", NavlungoShippingHsResolver.Resolve("3926400000", "DE"));
        Assert.Equal("610910000000", NavlungoShippingHsResolver.Resolve("6109.10", "GB"));
    }

    [Fact]
    public void NavlungoShippingSenderAddress_GetMissingFields_ReportsExactTurkishFieldNames()
    {
        var addr = new NavlungoShippingSenderAddress
        {
            ContactName = "Erhan Keskin",
            City = "Ankara",
            Town = "Altındağ",
            PostalCode = "06130",
            FirstLine = "Ankara/Altındağ/Aydınlıkevler",
            Email = "erhan@example.com",
            PhoneNumber = "",
            IdentificationNumber = "10129091520"
        };

        Assert.False(addr.IsComplete);
        var missing = addr.GetMissingFields();
        Assert.Single(missing);
        Assert.Equal("Telefon", missing[0]);
    }

    [Fact]
    public async Task ShippingApiV1_UsesDeclaredValueUsdAndRealReceiptId_InRatesPayload()
    {
        NavlungoShippingRatesRequest? capturedRates = null;
        var rateId = Guid.NewGuid();
        var fakeShippingApi = new FakeNavlungoShippingApiClient
        {
            RatesHandler = (_, req) =>
            {
                capturedRates = req;
                return NavlungoStoreApiResult<NavlungoShippingRatesResponse>.Ok(new NavlungoShippingRatesResponse
                {
                    Reference = 900777,
                    SearchId = Guid.NewGuid(),
                    Rates = new List<NavlungoShippingRateDto>
                    {
                        new() { RateId = rateId, Carrier = "PTT", ServiceType = "registered-package-air", Price = 20.09m, Currency = "USD" }
                    }
                });
            },
            ShipmentHandler = (_, _) => NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>.Ok(new NavlungoShippingCreateShipmentResponse
            {
                ShipmentId = Guid.NewGuid(),
                Reference = 900777,
                TrackingNumber = "NVL000000900777",
                TotalPrice = 20.09m,
                Currency = "USD"
            }),
            LabelHandler = (_, _) => NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>.Ok(new NavlungoShippingCreateLabelResponse
            {
                TrackingNumber = "NVL000000900777",
                Created = true
            })
        };

        var credRepo = new InMemoryShippingCredRepo();
        await credRepo.SaveAsync(new NavlungoShippingCredentialsState
        {
            UserId = "ship-seller",
            Environment = NavlungoEnvironment.Qa,
            ClientId = "cid-1",
            ClientSecret = "csec-1",
            IsVerified = true,
            SenderAddress = new NavlungoShippingSenderAddress
            {
                ContactName = "Erhan Keskin",
                CountryCode = "TR",
                City = "Ankara",
                Town = "Altındağ",
                PostalCode = "06130",
                FirstLine = "Ankara/Altındağ/Aydınlıkevler",
                Email = "erhan@example.com",
                PhoneCode = "+90",
                PhoneNumber = "5342600561",
                IdentificationNumber = "10129091520"
            }
        });

        var provider = new NavlungoStoreShipmentCreationProvider(
            new FakeNavlungoStoreApiClient(),
            new InMemoryNavlungoConnectionRepository(),
            new StaticCurrentUserAccessor("ship-seller"),
            null,
            fakeShippingApi,
            credRepo);

        var res = await provider.CreateShipmentAsync(new ShipmentCreationContext
        {
            Order = new EtsyOrderFulfillmentItem
            {
                ReceiptId = 4228782400,
                BuyerName = "Bryan Sanon",
                BuyerEmail = "",
                Phone = "+15551234567",
                StreetAddress = "3562 E Presidio Circle",
                City = "Mesa",
                State = "AZ",
                PostalCode = "85213",
                CountryCode = "US",
                TotalPrice = 0m,
                Currency = "USD"
            },
            WeightKg = 0.4,
            LengthCm = 25,
            WidthCm = 10.5,
            HeightCm = 24,
            HsCode = "3926400000",
            DeclaredValueUsd = 1.00m,
            DeclaredQuantity = 2,
            SelectedSubCarrier = "ptt",
            IsDdp = true,
            NotifyEtsy = false
        });

        Assert.True(res.IsSuccess);
        Assert.NotNull(capturedRates);
        Assert.Single(capturedRates!.Products);
        Assert.Equal(1.00m, capturedRates.Products[0].UnitPrice);
        Assert.Equal(2, capturedRates.Products[0].Quantity);
        Assert.Equal("3926.40.00.90", capturedRates.Products[0].HsCode);
        Assert.Equal("ETSY-4228782400-1", capturedRates.Products[0].MerchantProductIdentifier);
        Assert.Equal("MFR-ETSY-4228782400-1", capturedRates.Products[0].NonStandardisedManufacturerProductIdentifier);
        Assert.Equal("order.4228782400@etsy-buyer.com", capturedRates.ReceiverAddress.Email);
    }

    private sealed class InMemoryShippingCredRepo : INavlungoShippingCredentialRepository
    {
        private readonly ConcurrentDictionary<string, NavlungoShippingCredentialsState> _map = new(StringComparer.Ordinal);
        public Task<NavlungoShippingCredentialsState?> GetByUserIdAsync(string userId, CancellationToken ct = default)
            => Task.FromResult(_map.TryGetValue(userId, out var v) ? v : null);
        public Task SaveAsync(NavlungoShippingCredentialsState state, CancellationToken ct = default)
        { _map[state.UserId] = state; return Task.CompletedTask; }
        public Task DeleteAsync(string userId, CancellationToken ct = default)
        { _map.TryRemove(userId, out _); return Task.CompletedTask; }
    }

    private sealed class FakeNavlungoShippingApiClient : INavlungoShippingApiClient
    {
        public Func<NavlungoEnvironment, string, string, NavlungoStoreApiResult<NavlungoOAuthTokenResult>>? TokenHandler { get; set; }
        public Func<string, NavlungoShippingRatesRequest, NavlungoStoreApiResult<NavlungoShippingRatesResponse>>? RatesHandler { get; set; }
        public Func<string, NavlungoShippingCreateShipmentRequest, NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>>? ShipmentHandler { get; set; }
        public Func<string, long, NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>>? LabelHandler { get; set; }

        public Task<NavlungoStoreApiResult<NavlungoOAuthTokenResult>> RequestClientCredentialsTokenAsync(NavlungoEnvironment environment, string clientId, string clientSecret, string? scope = null, CancellationToken ct = default)
            => Task.FromResult(TokenHandler != null
                ? TokenHandler(environment, clientId, clientSecret)
                : NavlungoStoreApiResult<NavlungoOAuthTokenResult>.Ok(new NavlungoOAuthTokenResult { AccessToken = "tok", ExpiresInSeconds = 3600 }));
        public Task<NavlungoStoreApiResult<NavlungoShippingRatesResponse>> CreateRatesAsync(string userId, NavlungoShippingRatesRequest request, CancellationToken ct = default)
            => Task.FromResult(RatesHandler!(userId, request));
        public Task<NavlungoStoreApiResult<NavlungoShippingCreateShipmentResponse>> CreateShipmentAsync(string userId, NavlungoShippingCreateShipmentRequest request, CancellationToken ct = default)
            => Task.FromResult(ShipmentHandler!(userId, request));
        public Task<NavlungoStoreApiResult<NavlungoShippingCreateLabelResponse>> CreateLabelAsync(string userId, long reference, CancellationToken ct = default)
            => Task.FromResult(LabelHandler!(userId, reference));
        public Task<NavlungoStoreApiResult<NavlungoShippingShipmentDetailResponse>> GetShipmentAsync(string userId, long reference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShippingShipmentDetailResponse>.Ok(new NavlungoShippingShipmentDetailResponse { Reference = reference, Status = "awaiting-warehouse-arrival" }));
        public Task<NavlungoStoreApiResult<NavlungoShippingTrackingResponse>> GetTrackingAsync(string userId, long reference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShippingTrackingResponse>.Ok(new NavlungoShippingTrackingResponse { Reference = reference }));
        public Task<NavlungoStoreApiResult<NavlungoShippingUploadDocumentsResponse>> UploadDocumentsAsync(string userId, long reference, NavlungoShippingUploadDocumentsRequest request, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShippingUploadDocumentsResponse>.Ok(new NavlungoShippingUploadDocumentsResponse()));
        public Task<NavlungoStoreApiResult<NavlungoShippingVoidResponse>> VoidShipmentAsync(string userId, long reference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShippingVoidResponse>.Ok(new NavlungoShippingVoidResponse { Reference = reference, Status = "cancelled", CancelledAt = "17.09.2026 10:15" }));
        public Task<NavlungoStoreApiResult<NavlungoShippingEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(string userId, long reference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShippingEtgbDownloadResponse>.Ok(new NavlungoShippingEtgbDownloadResponse { Reference = reference, EtgbNumber = "26341300EX000123" }));
    }

    private sealed class DummyLogisticsApiClient : IEtsyLogisticsApiClient
    {
        public Task<string> GetRawShippingProfilesJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<string?> GetRawReadinessDefinitionsJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> GetRawActiveListingsJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string> GetRawSellerTaxonomyNodesJsonAsync(string shopId, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<IReadOnlyList<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt>> GetFulfillmentReceiptsAsync(string shopId, int lookbackDays = 45, bool? wasShipped = null, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt>>(Array.Empty<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt>());
        public Task<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt?> GetFulfillmentReceiptByIdAsync(string shopId, long receiptId, CancellationToken cancellationToken = default) => Task.FromResult<EtsyMarketPlace.Application.Orders.EtsyFulfillmentReceipt?>(null);
        public Task<bool> SubmitTrackingAsync(string shopId, long receiptId, string trackingCode, string carrierName, bool sendBcc = false, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    // --- Test Helpers ---
    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
    };

    private sealed class ScriptedHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    private sealed class StaticCurrentUserAccessor(string userId) : ICurrentUserAccessor
    {
        public string? UserId => userId;
        public string? Username => userId;
        public bool IsAuthenticated => true;
        public bool IsApiClient => false;
    }

    private sealed class StaticNavlungoAppConfigService(NavlungoEnvironment env, string clientId, string clientSecret) : INavlungoAppConfigService
    {
        public Task<NavlungoResolvedAppConfig> GetEffectiveConfigAsync(string? requestOrigin = null, CancellationToken ct = default)
        {
            string cb = string.IsNullOrWhiteSpace(requestOrigin)
                ? "http://5.180.81.148:5263/api/navlungo/oauth/callback"
                : $"{requestOrigin.TrimEnd('/')}/api/navlungo/oauth/callback";
            return Task.FromResult(new NavlungoResolvedAppConfig(env, clientId, clientSecret, cb, "/orders", "openid offline_access", "Test"));
        }

        public async Task<NavlungoAdminAppConfigDto> GetAdminConfigViewAsync(string? requestOrigin = null, CancellationToken ct = default)
        {
            var c = await GetEffectiveConfigAsync(requestOrigin, ct);
            return new NavlungoAdminAppConfigDto(c.EnvironmentName, c.ClientId, true, "****", c.CallbackUrl, c.FrontendReturnUrl, c.IsConfigured, c.Source, c.AuthorizeBaseUrl, c.ApiBaseUrl, DateTime.UtcNow);
        }

        public Task<NavlungoAdminAppConfigDto> SaveAdminConfigAsync(SaveNavlungoAdminAppConfigDto request, string? requestOrigin = null, CancellationToken ct = default)
            => GetAdminConfigViewAsync(requestOrigin, ct);
    }

    private sealed class InMemoryNavlungoConnectionRepository : INavlungoConnectionRepository
    {
        private readonly ConcurrentDictionary<string, NavlungoUserConnectionState> _store = new(StringComparer.Ordinal);

        public Task<NavlungoUserConnectionState?> GetByUserIdAsync(string userId, CancellationToken ct = default)
        {
            if (!_store.TryGetValue(userId, out var s)) return Task.FromResult<NavlungoUserConnectionState?>(null);
            return Task.FromResult<NavlungoUserConnectionState?>(new NavlungoUserConnectionState
            {
                UserId = s.UserId,
                Environment = s.Environment,
                AccessToken = s.AccessToken,
                RefreshToken = s.RefreshToken,
                AccessTokenExpiresAtUtc = s.AccessTokenExpiresAtUtc,
                StoreId = s.StoreId,
                StoreName = s.StoreName,
                IossNumber = s.IossNumber,
                ConnectionStatus = s.ConnectionStatus,
                LastError = s.LastError,
                ConnectedAtUtc = s.ConnectedAtUtc,
                UpdatedAtUtc = s.UpdatedAtUtc
            });
        }

        public Task SaveAsync(NavlungoUserConnectionState state, CancellationToken ct = default)
        {
            _store[state.UserId] = new NavlungoUserConnectionState
            {
                UserId = state.UserId,
                Environment = state.Environment,
                AccessToken = state.AccessToken,
                RefreshToken = state.RefreshToken,
                AccessTokenExpiresAtUtc = state.AccessTokenExpiresAtUtc,
                StoreId = state.StoreId,
                StoreName = state.StoreName,
                IossNumber = state.IossNumber,
                ConnectionStatus = state.ConnectionStatus,
                LastError = state.LastError,
                ConnectedAtUtc = state.ConnectedAtUtc,
                UpdatedAtUtc = state.UpdatedAtUtc
            };
            return Task.CompletedTask;
        }

        public Task UpdateSelectedStoreAsync(string userId, string storeId, string storeName, CancellationToken ct = default)
        {
            if (_store.TryGetValue(userId, out var s)) { s.StoreId = storeId; s.StoreName = storeName; }
            return Task.CompletedTask;
        }

        public Task UpdateIossNumberAsync(string userId, string? iossNumber, CancellationToken ct = default)
        {
            if (_store.TryGetValue(userId, out var s)) { s.IossNumber = iossNumber ?? string.Empty; }
            return Task.CompletedTask;
        }

        public Task MarkReauthRequiredAsync(string userId, string errorMessage, CancellationToken ct = default)
        {
            if (_store.TryGetValue(userId, out var s)) { s.AccessToken = string.Empty; s.ConnectionStatus = NavlungoConnectionStatuses.ReauthRequired; s.LastError = errorMessage; }
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string userId, CancellationToken ct = default)
        {
            _store.TryRemove(userId, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNavlungoStoreApiClient : INavlungoStoreApiClient
    {
        public Func<string, string, NavlungoCreateOrderQuoteRequest, NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>>? QuoteHandler { get; set; }
        public Func<string, string, string, NavlungoShipOrderRequest, NavlungoStoreApiResult<NavlungoShipOrderResponse>>? ShipHandler { get; set; }
        public Func<string, Guid, NavlungoStoreApiResult<NavlungoCreateLabelResponse>>? CreateLabelHandler { get; set; }
        public Func<string, Guid, NavlungoStoreApiResult<NavlungoGetLabelResponse>>? GetLabelHandler { get; set; }

        public Task<NavlungoStoreApiResult<IReadOnlyList<NavlungoStoreDto>>> GetStoresAsync(string userId, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<IReadOnlyList<NavlungoStoreDto>>.Ok(Array.Empty<NavlungoStoreDto>()));

        public Task<NavlungoStoreApiResult<NavlungoCreateStoreResponse>> CreateStoreAsync(string userId, NavlungoCreateStoreRequest request, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoCreateStoreResponse>.Ok(new NavlungoCreateStoreResponse { StoreId = "st-new" }));

        public Task<NavlungoStoreApiResult<bool>> UpdateStoreAddressAsync(string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<bool>.Ok(true));

        public Task<NavlungoStoreApiResult<bool>> UpdateInvoiceAddressAsync(string userId, string storeId, NavlungoStoreAddress address, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<bool>.Ok(true));

        public Task<NavlungoStoreApiResult<bool>> SetStoreIossAsync(string userId, string storeId, string iossNumber, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<bool>.Ok(true));

        public Task<NavlungoStoreApiResult<bool>> DeleteStoreIossAsync(string userId, string storeId, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<bool>.Ok(true));

        public Task<NavlungoStoreApiResult<NavlungoCreateOrderQuoteResponse>> CreateOrderQuoteAsync(string userId, string storeId, NavlungoCreateOrderQuoteRequest request, CancellationToken ct = default)
            => Task.FromResult(QuoteHandler!(userId, storeId, request));

        public Task<NavlungoStoreApiResult<NavlungoShipOrderResponse>> ShipStoreOrderAsync(string userId, string storeId, string orderReference, NavlungoShipOrderRequest request, CancellationToken ct = default)
            => Task.FromResult(ShipHandler!(userId, storeId, orderReference, request));

        public Task<NavlungoStoreApiResult<NavlungoCreateLabelResponse>> CreateLabelAsync(string userId, Guid shipmentId, CancellationToken ct = default)
            => Task.FromResult(CreateLabelHandler!(userId, shipmentId));

        public Task<NavlungoStoreApiResult<NavlungoGetLabelResponse>> GetLabelAsync(string userId, Guid shipmentId, CancellationToken ct = default)
            => Task.FromResult(GetLabelHandler!(userId, shipmentId));

        public Task<NavlungoStoreApiResult<NavlungoShipmentDetailResponse>> GetShipmentDetailAsync(string userId, string shipmentReference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoShipmentDetailResponse>.Ok(new NavlungoShipmentDetailResponse()));

        public Task<NavlungoStoreApiResult<NavlungoTrackingResponse>> GetOrderTrackingAsync(string userId, string storeId, string orderReference, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoTrackingResponse>.Ok(new NavlungoTrackingResponse()));

        public Task<NavlungoStoreApiResult<NavlungoEtgbDownloadResponse>> GetEtgbDownloadUrlAsync(string userId, Guid shipmentId, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<NavlungoEtgbDownloadResponse>.Ok(new NavlungoEtgbDownloadResponse()));

        public Task<NavlungoStoreApiResult<bool>> VoidShipmentAsync(string userId, Guid shipmentId, CancellationToken ct = default)
            => Task.FromResult(NavlungoStoreApiResult<bool>.Ok(true));
    }
}
