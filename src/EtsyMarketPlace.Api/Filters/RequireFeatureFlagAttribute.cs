namespace EtsyMarketPlace.Api.Filters;

using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.FeatureFlags;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireFeatureFlagAttribute : TypeFilterAttribute
{
    public string FeatureKey { get; }

    public RequireFeatureFlagAttribute(string featureKey) : base(typeof(RequireFeatureFlagFilter))
    {
        FeatureKey = featureKey ?? throw new ArgumentNullException(nameof(featureKey));
        Arguments = [featureKey];
    }
}

public sealed class RequireFeatureFlagFilter(
    string featureKey,
    IFeatureFlagEvaluator evaluator,
    IUserRepository userRepository) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = user.FindFirstValue(ClaimTypes.Role)
            ?? (user.IsInRole(UserRoles.SuperAdmin) ? UserRoles.SuperAdmin
                : user.IsInRole(UserRoles.Admin) ? UserRoles.Admin
                : UserRoles.StoreOwner);

        var activeShopId = context.HttpContext.Request.Headers.TryGetValue("X-Etsy-Shop-Id", out var hVal)
            ? hVal.ToString().Trim()
            : null;

        IReadOnlyList<string> assignedShops = [];
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var appUser = await userRepository.GetByIdAsync(userId, context.HttpContext.RequestAborted);
            if (appUser?.AssignedShopIds is { Count: > 0 })
                assignedShops = appUser.AssignedShopIds;
        }

        var evalCtx = new FeatureFlagEvaluationContext(userId, role, assignedShops, activeShopId);
        var enabled = await evaluator.IsEnabledAsync(featureKey, evalCtx, context.HttpContext.RequestAborted);
        if (!enabled)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                statusCode = StatusCodes.Status403Forbidden,
                message = $"'{featureKey}' özelliği şu an hesabınız için aktif değil."
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
            return;
        }

        await next();
    }
}
