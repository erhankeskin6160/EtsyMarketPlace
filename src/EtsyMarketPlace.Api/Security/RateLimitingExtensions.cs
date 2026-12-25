using System;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EtsyMarketPlace.Api.Security;

public static class RateLimitPolicies
{
    /// <summary>Login ve Register gibi kimlik doğrulama uçları (brute-force koruması).</summary>
    public const string Auth = "auth";

    /// <summary>Yüksek maliyetli yapay zeka gateway ve optimizasyon uçları.</summary>
    public const string AiGateway = "ai";
}

public static class RateLimitingExtensions
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool>("Security:RateLimiting:Enabled", true);
        var authPermitLimit = Math.Max(1, configuration.GetValue<int>("Security:RateLimiting:AuthPermitLimit", 10));
        var authWindowSeconds = Math.Max(1, configuration.GetValue<int>("Security:RateLimiting:AuthWindowSeconds", 60));

        var aiPermitLimit = Math.Max(1, configuration.GetValue<int>("Security:RateLimiting:AiPermitLimit", 30));
        var aiWindowSeconds = Math.Max(1, configuration.GetValue<int>("Security:RateLimiting:AiWindowSeconds", 60));

        var globalPermitLimit = Math.Max(10, configuration.GetValue<int>("Security:RateLimiting:GlobalPermitLimit", 300));
        var globalWindowSeconds = Math.Max(1, configuration.GetValue<int>("Security:RateLimiting:GlobalWindowSeconds", 60));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                context.HttpContext.Response.ContentType = "application/json; charset=utf-8";

                var payload = JsonSerializer.Serialize(new
                {
                    error = "Çok fazla istek gönderildi. Lütfen kısa süre sonra tekrar deneyin.",
                    code = "RATE_LIMIT_EXCEEDED",
                    retryAfterSeconds
                });
                await context.HttpContext.Response.WriteAsync(payload, cancellationToken);
            };

            // Genel flooding koruması (/health izleme ucu hariç)
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (!enabled)
                    return RateLimitPartition.GetNoLimiter("disabled");

                var path = httpContext.Request.Path.Value ?? string.Empty;
                if (path.Equals("/health", StringComparison.OrdinalIgnoreCase))
                    return RateLimitPartition.GetNoLimiter("health");

                var partitionKey = ResolveUserOrIpPartitionKey(httpContext);
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"global:{partitionKey}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = globalPermitLimit,
                        Window = TimeSpan.FromSeconds(globalWindowSeconds),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            // 1. Auth (Login / Register) brute-force koruması — IP bazlı sıkı pencere
            options.AddPolicy(RateLimitPolicies.Auth, httpContext =>
            {
                if (!enabled)
                    return RateLimitPartition.GetNoLimiter("disabled");

                var ip = ResolveClientIp(httpContext);
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"auth:{ip}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authPermitLimit,
                        Window = TimeSpan.FromSeconds(authWindowSeconds),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            // 2. AI Gateway & Listing AI — kullanıcı / IP bazlı kayan pencere
            options.AddPolicy(RateLimitPolicies.AiGateway, httpContext =>
            {
                if (!enabled)
                    return RateLimitPartition.GetNoLimiter("disabled");

                var partitionKey = ResolveUserOrIpPartitionKey(httpContext);
                return RateLimitPartition.GetSlidingWindowLimiter(
                    $"ai:{partitionKey}",
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = aiPermitLimit,
                        Window = TimeSpan.FromSeconds(aiWindowSeconds),
                        SegmentsPerWindow = Math.Min(6, Math.Max(1, aiWindowSeconds)),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        });

        return services;
    }

    private static string ResolveUserOrIpPartitionKey(HttpContext context)
    {
        var userId = context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
            return $"user:{userId}";

        return $"ip:{ResolveClientIp(context)}";
    }

    private static string ResolveClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
