namespace EtsyMarketPlace.Api.Services;

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using EtsyMarketPlace.Infrastructure.EtsyIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

public sealed class ConfigurationStatusService : IConfigurationStatusService
{
    private readonly IConfiguration _configuration;
    private readonly IOptions<SecurityOptions> _securityOptions;
    private readonly IOptions<JwtOptions> _jwtOptions;
    private readonly IOptions<EtsyApiOptions> _etsyOptions;
    private readonly JwtTokenService? _jwtService;
    private readonly IServiceScopeFactory _scopeFactory;

    public ConfigurationStatusService(
        IConfiguration configuration,
        IOptions<SecurityOptions> securityOptions,
        IOptions<JwtOptions> jwtOptions,
        IOptions<EtsyApiOptions> etsyOptions,
        IServiceScopeFactory scopeFactory,
        JwtTokenService? jwtService = null)
    {
        _configuration = configuration;
        _securityOptions = securityOptions;
        _jwtOptions = jwtOptions;
        _etsyOptions = etsyOptions;
        _scopeFactory = scopeFactory;
        _jwtService = jwtService;
    }

    public async Task<ConfigStatusResult> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = new ConfigStatusResult();
        var components = result.Components;
        var missingRequired = result.MissingRequired;
        var missingOptional = result.MissingOptional;

        // 1. Veritabanı Mimarisi Denetimi (SQLite Canlı Depo & PostgreSQL Probe)
        // 1.1. SQLite Yerel Veritabanı Denetimi (VDS Canlı Çalışma Çekirdeği)
        bool sqliteOk = false;
        var sqlitePath = _configuration.GetValue<string>("EtsyIntegration:DatabasePath");
        if (string.IsNullOrWhiteSpace(sqlitePath))
        {
            sqlitePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "EtsyMarketPlace",
                "etsy-finance.db");
        }
        else
        {
            sqlitePath = Environment.ExpandEnvironmentVariables(sqlitePath);
        }

        try
        {
            var sqliteDir = Path.GetDirectoryName(sqlitePath);
            if (!string.IsNullOrWhiteSpace(sqliteDir))
            {
                Directory.CreateDirectory(sqliteDir);
            }
            sqliteOk = true;
        }
        catch (Exception ex)
        {
            sqliteOk = false;
            components["database_sqlite"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Unhealthy",
                Summary = $"SQLite dizin erişim hatası: {ex.Message}",
                Action = "VDS disk yazma izinlerini kontrol edin."
            };
        }

        // 1.2. PostgreSQL Canlı Bağlantı Denetimi
        bool postgresOk = false;
        var pgConn = _configuration.GetConnectionString("PostgreSql");
        bool bypassPgProbe = _configuration.GetValue<bool>("HealthChecks:BypassDatabaseProbe", false);
        bool requirePostgres = _configuration.GetValue<bool>("HealthChecks:RequirePostgreSql", false);

        if (bypassPgProbe)
        {
            postgresOk = true;
            components["database"] = new ConfigComponentStatus
            {
                IsConfigured = true,
                Status = "Healthy",
                Summary = "PostgreSQL bağlantı denetimi yapılandırma gereği baypas edildi (Test/Mock modu)."
            };
        }
        else if (string.IsNullOrWhiteSpace(pgConn))
        {
            postgresOk = false;
            components["database"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Degraded",
                Summary = "PostgreSQL bağlantı dizesi tanımlı değil (SQLite yerel veritabanı aktif).",
                Action = "PostgreSQL'e geçiş için ConnectionStrings:PostgreSql tanımlayabilirsiniz."
            };
            if (requirePostgres)
            {
                missingRequired.Add("Database:PostgreSQL");
            }
            else
            {
                missingOptional.Add("Database:PostgreSQL");
            }
        }
        else
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(2));

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetService<EtsyMarketPlaceDbContext>();
                if (db != null)
                {
                    if (db.Database.IsRelational())
                    {
                        await db.Database.OpenConnectionAsync(cts.Token);
                        await db.Database.CloseConnectionAsync();
                        postgresOk = true;
                    }
                    else
                    {
                        postgresOk = await db.Database.CanConnectAsync(cts.Token);
                    }

                    if (postgresOk)
                    {
                        components["database"] = new ConfigComponentStatus
                        {
                            IsConfigured = true,
                            Status = "Healthy",
                            Summary = "PostgreSQL veritabanı aktif ve canlı yanıt veriyor."
                        };
                    }
                    else
                    {
                        components["database"] = new ConfigComponentStatus
                        {
                            IsConfigured = true,
                            Status = (requirePostgres || !sqliteOk) ? "Unhealthy" : "Degraded",
                            Summary = "PostgreSQL veritabanına bağlanılamadı (CanConnect = false). Sipariş adresleri ve kalıcı kayıt işlemleri etkilenebilir.",
                            Action = "PostgreSQL servisinin çalıştığından ve pg_hba.conf kurallarının 127.0.0.1/32 erişimine izin verdiğinden emin olun."
                        };
                        if (requirePostgres || !sqliteOk)
                        {
                            missingRequired.Add("Database:PostgreSQL");
                        }
                        else
                        {
                            missingOptional.Add("Database:PostgreSQL");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                postgresOk = false;
                var dbEx = FindDbException(ex);
                var isPgHbaReject = dbEx is not null && string.Equals(dbEx.SqlState, "28000", StringComparison.OrdinalIgnoreCase);
                var isAuthFailed = dbEx is not null && string.Equals(dbEx.SqlState, "28P01", StringComparison.OrdinalIgnoreCase);
                var isMissingPassword = ex.Message.Contains("No password has been provided", StringComparison.OrdinalIgnoreCase) ||
                    (ex.InnerException?.Message.Contains("No password has been provided", StringComparison.OrdinalIgnoreCase) ?? false);

                var summary = isMissingPassword
                    ? "PostgreSQL bağlantı dizesinde parola tanımlı değil (SASL/SCRAM-SHA-256). Veritabanı işlemleri başarısız olacaktır."
                    : isPgHbaReject
                        ? "PostgreSQL bağlantısı pg_hba.conf tarafından reddedildi (SQLSTATE 28000). Sipariş adresleri ve veritabanı yazma işlemleri başarısız olacaktır."
                        : isAuthFailed
                            ? "PostgreSQL kullanıcı adı/parola doğrulaması başarısız (SQLSTATE 28P01)."
                            : $"PostgreSQL canlı bağlantı hatası: {ex.Message}";

                var action = isMissingPassword
                    ? "VDS üzerindeki appsettings.Production.json / appsettings.Local.json dosyasına parolalı ConnectionStrings:PostgreSql ekleyin veya GitHub 'production' ortamında ETSYMARKETPLACE_POSTGRES_PASSWORD / ETSYMARKETPLACE_POSTGRES_CONNECTION_STRING secret'ını tanımlayın."
                    : isPgHbaReject
                        ? "VDS üzerindeki pg_hba.conf dosyasına 'host all all 127.0.0.1/32 scram-sha-256' kuralını ekleyip PostgreSQL servisini yeniden başlatın (deploy/ensure_postgres_pg_hba.ps1)."
                        : "PostgreSQL servisini ve ConnectionStrings:PostgreSql ayarını kontrol edin.";

                components["database"] = new ConfigComponentStatus
                {
                    IsConfigured = true,
                    Status = (requirePostgres || !sqliteOk) ? "Unhealthy" : "Degraded",
                    Summary = summary,
                    Action = action
                };
                if (requirePostgres || !sqliteOk)
                {
                    missingRequired.Add("Database:PostgreSQL");
                }
                else
                {
                    missingOptional.Add("Database:PostgreSQL");
                }
            }
        }

        // Eğer SQLite de bozuksa ve PostgreSQL de yoksa veritabanı çökmüş sayılır
        if (!sqliteOk && !postgresOk)
        {
            missingRequired.Add("Database:Operational");
        }

        // 2. Güvenlik (ApiKey & JWT)
        var apiKey = _securityOptions.Value.ApiKey;
        var isJwtActive = _jwtService != null || !string.IsNullOrWhiteSpace(_jwtOptions.Value.Secret);
        var isApiKeyActive = !string.IsNullOrWhiteSpace(apiKey);

        if (!isApiKeyActive || !isJwtActive)
        {
            components["security"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Unhealthy",
                Summary = "Security:ApiKey veya JwtTokenService eksik.",
                Action = "Security:ApiKey ve JWT imza anahtarını doğrulayın."
            };
            if (!isApiKeyActive) missingRequired.Add("Security:ApiKey");
            if (!isJwtActive) missingRequired.Add("Jwt:Secret");
        }
        else
        {
            components["security"] = new ConfigComponentStatus
            {
                IsConfigured = true,
                Status = "Healthy",
                Summary = "VDS API Key ve JWT koruması aktif."
            };
        }

        // 3. Etsy Entegrasyonu (Dış Servis)
        var etsy = _etsyOptions.Value;
        var hasEtsyKey = !string.IsNullOrWhiteSpace(etsy.ApiKey);

        if (!hasEtsyKey)
        {
            components["etsy"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Degraded",
                Summary = "Etsy API Keystring (Client ID) yapılandırılmamış.",
                Action = "Ayarlar > Etsy API sayfasından veya appsettings.json dosyasından Etsy Client ID kaydedin."
            };
            missingOptional.Add("Etsy:ApiKey");
        }
        else
        {
            components["etsy"] = new ConfigComponentStatus
            {
                IsConfigured = true,
                Status = "Healthy",
                Summary = $"Etsy API hazır (Mağaza ID: {etsy.ShopId})."
            };
        }

        // 4. Gemini AI / LLM (Opsiyonel)
        var geminiKey = _configuration["Gemini:ApiKey"] ?? _configuration["Ai:GeminiApiKey"];
        if (string.IsNullOrWhiteSpace(geminiKey))
        {
            components["geminiAi"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Optional",
                Summary = "Gemini AI API anahtarı boş bırakılmış (opsiyonel).",
                Action = "AI listing açıklaması ve görsel optimizasyonu için Ayarlar'dan Gemini API Key girebilirsiniz."
            };
            missingOptional.Add("Gemini:ApiKey");
        }
        else
        {
            components["geminiAi"] = new ConfigComponentStatus
            {
                IsConfigured = true,
                Status = "Healthy",
                Summary = "Google Gemini AI entegrasyonu aktif."
            };
        }

        // 5. Disk ve Veri Klasörü Yazma İzni Denetimi
        try
        {
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "EtsyMarketPlace");
            Directory.CreateDirectory(dataDir);
            components["storage"] = new ConfigComponentStatus
            {
                IsConfigured = true,
                Status = "Healthy",
                Summary = $"Kalıcı veri depolama alanı erişilebilir."
            };
        }
        catch (Exception ex)
        {
            components["storage"] = new ConfigComponentStatus
            {
                IsConfigured = false,
                Status = "Degraded",
                Summary = $"Depolama dizini erişim uyarısı: {ex.Message}"
            };
            missingOptional.Add("Storage:Permissions");
        }

        // 6. Genel Durum Belirleme (Healthy, Degraded, Unhealthy)
        if (missingRequired.Count > 0)
        {
            result.Status = "Unhealthy";
        }
        else if (components.Values.Any(c => c.Status == "Degraded"))
        {
            result.Status = "Degraded";
        }
        else
        {
            result.Status = "Healthy";
        }

        return result;
    }

    private static DbException? FindDbException(Exception? ex)
    {
        var current = ex;
        while (current is not null)
        {
            if (current is DbException dbEx)
                return dbEx;

            current = current.InnerException;
        }

        return null;
    }
}
