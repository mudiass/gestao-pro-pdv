using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Infrastructure.Persistence;

public sealed class PostgresStoreDataStore : EfCoreStoreDataStore
{
    public PostgresStoreDataStore(string connectionString)
        : base(PostgresStoreDbContextFactory.CreateOptions(connectionString))
    {
    }

    public void MigrateDatabase()
    {
        using var db = CreateContext();
        db.Database.Migrate();
    }

    protected override StoreDbContext CreateContext()
        => new PostgresStoreDbContext(ContextOptions);
}
