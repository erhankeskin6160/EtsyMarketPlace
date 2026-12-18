using Microsoft.Data.Sqlite;

namespace EtsyMarketPlace.Infrastructure.Database.Migrations.EtsyFinance;

public sealed class Migration004_SeedDefaultAdminUser : ISchemaMigration
{
    public int Version => 4;
    public string Name => "SeedDefaultAdminUser";

    public Task UpAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}
