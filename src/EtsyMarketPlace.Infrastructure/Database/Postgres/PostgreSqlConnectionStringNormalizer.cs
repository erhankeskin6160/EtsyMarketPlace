using System;
using Npgsql;

namespace EtsyMarketPlace.Infrastructure.Database.Postgres;

/// <summary>
/// PostgreSQL bağlantı dizelerini Windows IPv6 (::1) çakışmalarına ve uzun zaman aşımlarına karşı
/// standartlaştıran Infrastructure katmanı yardımcısı.
/// </summary>
public static class PostgreSqlConnectionStringNormalizer
{
    public const string DefaultFallbackConnectionString =
        "Host=127.0.0.1;Port=5432;Database=etsy_marketplace_db;Username=admin";

    public const int DefaultTimeoutSeconds = 5;

    /// <summary>
    /// Verilen bağlantı dizesini normalize eder:
    /// - Boş/null ise standart yerel fallback bağlantı dizesini kullanır.
    /// - Host=localhost (veya ::1) değerini Windows'ta pg_hba.conf IPv6 çakışmalarını önlemek için 127.0.0.1'e çevirir.
    /// - Açıkça Timeout tanımlanmamışsa bağlantı bekleme süresini 5 saniye ile sınırlar.
    /// </summary>
    public static string Normalize(string? rawConnectionString)
    {
        var effectiveRaw = string.IsNullOrWhiteSpace(rawConnectionString)
            ? DefaultFallbackConnectionString
            : rawConnectionString.Trim();

        var builder = new NpgsqlConnectionStringBuilder(effectiveRaw);

        if (string.IsNullOrWhiteSpace(builder.Host) ||
            builder.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            builder.Host = "127.0.0.1";
        }

        if (!effectiveRaw.Contains("Timeout=", StringComparison.OrdinalIgnoreCase) &&
            builder.Timeout > DefaultTimeoutSeconds)
        {
            builder.Timeout = DefaultTimeoutSeconds;
        }

        return builder.ConnectionString;
    }

    /// <summary>
    /// Bağlantı dizesinde boş olmayan bir parola (Password) tanımlı olup olmadığını kontrol eder.
    /// </summary>
    public static bool HasPassword(string? rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return false;

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(rawConnectionString);
            return !string.IsNullOrWhiteSpace(builder.Password);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Bağlantı dizesinde parola yoksa ve harici bir parola sağlanmışsa parolayı güvenle ekler.
    /// Bağlantı dizesinde zaten parola varsa mevcut parolayı korur.
    /// </summary>
    public static string ApplyPasswordIfMissing(string? rawConnectionString, string? password)
    {
        var normalized = Normalize(rawConnectionString);
        if (string.IsNullOrWhiteSpace(password))
            return normalized;

        var builder = new NpgsqlConnectionStringBuilder(normalized);
        if (string.IsNullOrWhiteSpace(builder.Password))
        {
            builder.Password = password;
        }

        return builder.ConnectionString;
    }

    /// <summary>
    /// Log çıktılarında şifre sızıntısını önlemek için parolayı maskeler.
    /// </summary>
    public static string SanitizeForLogging(string? rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return string.Empty;

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(rawConnectionString);
            if (!string.IsNullOrEmpty(builder.Password))
            {
                builder.Password = "***";
            }

            return builder.ConnectionString;
        }
        catch
        {
            return "[geçersiz-bağlantı-dizesi]";
        }
    }
}
