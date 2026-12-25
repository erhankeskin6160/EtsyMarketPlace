using System;
using System.Threading.Tasks;

namespace EtsyMarketPlace.Application.Features.Financials;

/// <summary>
/// Finansal kontrol paneli yanıtları için tekilleştirilmiş (single-flight) önbellek portu (DIP).
/// </summary>
public interface IFinancialResponseCache
{
    Task<T?> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory, bool forceRefresh = false) where T : class;
    void Remove(string key);
    void Clear();
}
