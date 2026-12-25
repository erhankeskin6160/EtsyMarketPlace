using Asp.Versioning;
using EtsyMarketPlace.Api.Filters;
using EtsyMarketPlace.Application.Common.Validation;
using Microsoft.OpenApi;

namespace EtsyMarketPlace.Api.Extensions;

public static class ApiVersioningAndSwaggerExtensions
{
    public static IServiceCollection AddApiControllersAndVersioning(this IServiceCollection services)
    {
        services.AddControllers(options =>
        {
            options.Filters.Add<ShopAccessAuthorizationFilter>();
            options.Filters.Add<ValidationFilter>();
        });
        services.AddApplicationValidation();

        services.AddApiVersioning(options =>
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

        return services;
    }

    public static IServiceCollection AddApiSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new()
            {
                Title = "EtsyMarketPlace Gemini Spark & MCP Web API",
                Version = "v1",
                Description = "Google Gemini Spark ve harici sistemler için Model Context Protocol (MCP) ve Finansal Raporlama API'si."
            });

            c.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
            {
                Description = "VDS API anahtarı. İstek başlığında 'X-API-KEY: {anahtar}' şeklinde gönderilmelidir.",
                Name = "X-API-KEY",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.ApiKey,
                Scheme = "ApiKeyScheme"
            });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Bearer yetkilendirme başlığı. 'Bearer {token}' formatında girilmelidir.",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });

            c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecuritySchemeReference("ApiKey", doc),
                    new List<string>()
                },
                {
                    new OpenApiSecuritySchemeReference("Bearer", doc),
                    new List<string>()
                }
            });
        });

        return services;
    }
}
