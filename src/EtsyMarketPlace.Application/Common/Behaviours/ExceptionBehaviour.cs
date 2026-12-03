using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EtsyMarketPlace.Application.Common.Behaviours;

/// <summary>
/// İşlenmeyen istisnaları yakalayıp standart ServiceResponse hata formatına çeviren pipeline davranışı.
/// </summary>
public class ExceptionBehaviour<TRequest, TResponse>(ILogger<ExceptionBehaviour<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        try
        {
            return await next();
        }
        catch (Exception ex)
        {
            var requestName = typeof(TRequest).Name;
            logger.LogError(ex, "[MediatR Yakalanan Hata] {RequestName} çalışırken hata oluştu: {Message}", requestName, ex.Message);

            if (typeof(ServiceResponse).IsAssignableFrom(typeof(TResponse)))
            {
                var dbEx = FindDbException(ex);
                if (dbEx is not null && string.Equals(dbEx.SqlState, "28000", StringComparison.OrdinalIgnoreCase))
                {
                    var authError = ServiceResponse.CreateError(
                        "Veritabanı bağlantı erişimi reddedildi (PostgreSQL pg_hba.conf / 28000). VDS üzerindeki PostgreSQL yerel erişim kurallarını (127.0.0.1/32) doğrulayın.",
                        503);
                    return (TResponse)(object)authError;
                }

                if (dbEx is not null && string.Equals(dbEx.SqlState, "28P01", StringComparison.OrdinalIgnoreCase))
                {
                    var credError = ServiceResponse.CreateError(
                        "Veritabanı kimlik doğrulama hatası (PostgreSQL / 28P01). Kullanıcı adı veya parola yapılandırmasını kontrol edin.",
                        503);
                    return (TResponse)(object)credError;
                }

                var errorResponse = ServiceResponse.CreateError($"Sunucu hatası: {ex.Message}", 500);
                return (TResponse)(object)errorResponse;
            }

            throw;
        }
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
