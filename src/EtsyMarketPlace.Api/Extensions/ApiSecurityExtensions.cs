using EtsyMarketPlace.Api.Security;
using EtsyMarketPlace.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace EtsyMarketPlace.Api.Extensions;

public static class ApiSecurityExtensions
{
    public static IServiceCollection AddApiSecurityServices(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Kimlik doğrulama: JWT Bearer + X-Api-Key (makine-makine) ve varsayılan zorunlu politika.
        services.AddAuthentication("Multi")
            .AddPolicyScheme("Multi", "JWT Bearer veya X-Api-Key", options =>
            {
                options.ForwardDefaultSelector = context =>
                    context.Request.Headers.ContainsKey(ApiKeyAuthenticationHandler.HeaderName) ? "ApiKey" : "Bearer";
            })
            .AddScheme<AuthenticationSchemeOptions, BearerAuthenticationHandler>("Bearer", null)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>("ApiKey", null);

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });

        // Başlangıç yapılandırma doğrulamaları (ValidateOnStart)
        services.AddOptions<SecurityOptions>()
            .Bind(configuration.GetSection("Security"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection("Jwt"))
            .Validate(
                j => string.IsNullOrWhiteSpace(j.Secret) || j.Secret.Trim().Length >= 32,
                "Jwt:Secret tanımlandığında en az 32 karakter uzunluğunda olmalıdır.")
            .ValidateOnStart();

        services.AddSingleton<ShopAccessPolicy>();

        // Whitelist CORS (Cors:AllowedOrigins + kontrollü Chrome Extension / Development localhost)
        var corsSettings = CorsOriginPolicy.FromConfiguration(configuration, environment.IsDevelopment());
        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.SetIsOriginAllowed(origin => CorsOriginPolicy.IsOriginAllowed(origin, corsSettings))
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
        });

        // ASP.NET Core yerleşik Rate Limiting (Auth brute-force, AI maliyet ve Global flooding koruması)
        services.AddApiRateLimiting(configuration);

        return services;
    }
}
