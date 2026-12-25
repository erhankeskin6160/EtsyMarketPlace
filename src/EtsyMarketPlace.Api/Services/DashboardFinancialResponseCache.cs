using System;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Features.Financials;

namespace EtsyMarketPlace.Api.Services;

/// <summary>
/// Application katmanındaki IFinancialResponseCache portunu mevcut DashboardResponseCache örneğine bağlar.
/// </summary>
public sealed class DashboardFinancialResponseCache : IFinancialResponseCache
{
    public Task<T?> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory, bool forceRefresh = false) where T : class
        => DashboardResponseCache.GetOrAddAsync(key, ttl, factory, forceRefresh);

    public void Remove(string key) => DashboardResponseCache.Remove(key);

    public void Clear() => DashboardResponseCache.Clear();
}
