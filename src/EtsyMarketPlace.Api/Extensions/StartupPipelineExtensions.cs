using System.Globalization;
using EtsyMarketPlace.Api.Middleware;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Infrastructure.Database.Postgres;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;

namespace EtsyMarketPlace.Api.Extensions;

public static class StartupPipelineExtensions
{
    public static async Task InitializePostgreSqlSchemaIfEnabledAsync(
        this WebApplication app,
        string pgConnectionString)
    {
        if (app.Configuration.GetValue<bool>("Database:SkipStartupMigration", false))
        {
            return;
        }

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
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE order_costs ADD COLUMN IF NOT EXISTS packaging_cost numeric(18,4) NULL;",
                cts.Token);

            await AccountingPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
            await SubscriptionPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
            await IdentityPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
            await NavlungoPostgresSchemaBootstrapper.EnsureTablesExistAsync(db, app.Logger, cts.Token);
            await AiUsagePostgresSchemaBootstrapper.EnsureColumnsExistAsync(db, app.Logger, cts.Token);

            var migrator = scope.ServiceProvider.GetRequiredService<PostgreSqlDataMigrator>();
            var migrationRes = await migrator.MigrateAndSeedAsync();
            app.Logger.LogInformation("PostgreSQL Veri Tohumlama ve Göç: {Message}", migrationRes.Message);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "PostgreSQL otomatik oluşturma uyarısı (Postgres henüz aktif olmayabilir): {Message}", ex.Message);
        }
    }

    public static WebApplication UseApiRequestPipeline(this WebApplication app)
    {
        // Güvenlik hattı: proxy başlıkları → (opsiyonel) HTTPS/HSTS → CORS → yerelleştirme → statik dosyalar → kimlik doğrulama → yetkilendirme → hız sınırı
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
        app.UseRequestLocalization(BuildLocalizationOptions());

        var staticFileOptions = BuildStaticFileOptions();
        app.UseDefaultFiles();
        app.UseStaticFiles(staticFileOptions);
        app.UseMiddleware<MissingStaticAssetMiddleware>();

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

        app.MapControllers();
        app.MapPost("/api/system/migrate-postgres", async (PostgreSqlDataMigrator migrator) =>
                Results.Ok(await migrator.MigrateAndSeedAsync()))
            .RequireAuthorization(policy => policy.RequireRole(
                UserRoles.Admin,
                UserRoles.SuperAdmin));

        app.MapFallbackToFile("index.html", staticFileOptions).AllowAnonymous();

        return app;
    }

    private static RequestLocalizationOptions BuildLocalizationOptions()
    {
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

        return localizationOptions;
    }

    private static StaticFileOptions BuildStaticFileOptions() => new()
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
            else if (name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            }
        }
    };
}
