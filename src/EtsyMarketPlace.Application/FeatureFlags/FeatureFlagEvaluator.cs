namespace EtsyMarketPlace.Application.FeatureFlags;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Domain.Entities;

public sealed class FeatureFlagEvaluator(IFeatureFlagRepository repository) : IFeatureFlagEvaluator
{
    public bool Evaluate(FeatureFlagDto flag, FeatureFlagEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(flag);
        ArgumentNullException.ThrowIfNull(context);

        var mode = FeatureFlagRolloutModes.Normalize(flag.RolloutMode);
        return mode switch
        {
            FeatureFlagRolloutModes.Disabled => false,
            FeatureFlagRolloutModes.AdminOnly => context.IsAdmin,
            FeatureFlagRolloutModes.Public => true,
            FeatureFlagRolloutModes.Beta => EvaluateBeta(flag, context),
            _ => context.IsAdmin
        };
    }

    public async Task<bool> IsEnabledAsync(
        string key,
        FeatureFlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var flag = await repository.GetByKeyAsync(key.Trim(), cancellationToken);
        if (flag is null)
        {
            var def = DefaultFeatureFlagCatalog.Find(key);
            if (def is null)
                return true;

            flag = new FeatureFlagDto(
                def.Key,
                def.DisplayName,
                def.Category,
                def.Description,
                def.DefaultRolloutMode,
                [],
                [],
                "system",
                DateTimeOffset.UtcNow);
        }

        return Evaluate(flag, context);
    }

    public async Task<IReadOnlyDictionary<string, bool>> EvaluateAllAsync(
        FeatureFlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        var all = await repository.GetAllAsync(cancellationToken);
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var flag in all)
        {
            result[flag.Key] = Evaluate(flag, context);
        }
        return result;
    }

    private static bool EvaluateBeta(FeatureFlagDto flag, FeatureFlagEvaluationContext context)
    {
        if (context.IsAdmin)
            return true;

        if (!string.IsNullOrWhiteSpace(context.UserId) &&
            flag.BetaUserIds.Any(id => string.Equals(id, context.UserId.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(context.ActiveShopId) &&
            flag.BetaShopIds.Any(s => string.Equals(s, context.ActiveShopId.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (context.AssignedShopIds.Count > 0 && flag.BetaShopIds.Count > 0)
        {
            foreach (var assigned in context.AssignedShopIds)
            {
                if (flag.BetaShopIds.Any(s => string.Equals(s, assigned.Trim(), StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
        }

        return false;
    }
}
