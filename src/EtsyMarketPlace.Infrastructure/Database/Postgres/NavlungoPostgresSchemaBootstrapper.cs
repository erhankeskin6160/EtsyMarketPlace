namespace EtsyMarketPlace.Infrastructure.Database.Postgres;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resmî Navlungo Store API PostgreSQL tablolarını (user_navlungo_connections, navlungo_app_configs)
/// mevcut VDS veritabanlarında idempotent biçimde güvence altına alan başlatıcı.
/// </summary>
public static class NavlungoPostgresSchemaBootstrapper
{
    private static readonly SemaphoreSlim BootstrapLock = new(1, 1);

    public const string EnsureSchemaSql = """
        CREATE TABLE IF NOT EXISTS user_navlungo_connections (
            user_id text NOT NULL,
            environment character varying(20) NOT NULL DEFAULT 'Qa',
            encrypted_access_token text NOT NULL DEFAULT '',
            encrypted_refresh_token text NOT NULL DEFAULT '',
            access_token_expires_at_utc timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
            store_id character varying(128) NOT NULL DEFAULT '',
            store_name character varying(200) NOT NULL DEFAULT '',
            ioss_number character varying(32) NOT NULL DEFAULT '',
            connection_status character varying(32) NOT NULL DEFAULT 'Disconnected',
            last_error text NULL,
            connected_at_utc timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at_utc timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
            CONSTRAINT "PK_user_navlungo_connections" PRIMARY KEY (user_id),
            CONSTRAINT "FK_user_navlungo_connections_AspNetUsers_user_id" FOREIGN KEY (user_id) REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS navlungo_app_configs (
            id character varying(50) NOT NULL,
            environment character varying(20) NOT NULL DEFAULT 'Qa',
            client_id character varying(256) NOT NULL DEFAULT '',
            encrypted_client_secret text NOT NULL DEFAULT '',
            callback_url character varying(500) NOT NULL DEFAULT '',
            frontend_return_url character varying(256) NOT NULL DEFAULT '/orders',
            updated_at_utc timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
            CONSTRAINT "PK_navlungo_app_configs" PRIMARY KEY (id)
        );

        CREATE TABLE IF NOT EXISTS user_navlungo_shipping_credentials (
            user_id text NOT NULL,
            environment character varying(20) NOT NULL DEFAULT 'Qa',
            client_id character varying(256) NOT NULL DEFAULT '',
            encrypted_client_secret text NOT NULL DEFAULT '',
            encrypted_sender_address_json text NOT NULL DEFAULT '{}',
            is_verified boolean NOT NULL DEFAULT FALSE,
            last_tested_at_utc timestamp with time zone NULL,
            last_error text NULL,
            updated_at_utc timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
            CONSTRAINT "PK_user_navlungo_shipping_credentials" PRIMARY KEY (user_id),
            CONSTRAINT "FK_user_navlungo_shipping_credentials_AspNetUsers_user_id" FOREIGN KEY (user_id) REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
        );
        """;

    public static async Task EnsureTablesExistAsync(
        EtsyMarketPlaceDbContext db,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        await BootstrapLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await db.Database.ExecuteSqlRawAsync(EnsureSchemaSql, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation("PostgreSQL Navlungo Store API şeması doğrulandı.");
        }
        finally
        {
            BootstrapLock.Release();
        }
    }
}
