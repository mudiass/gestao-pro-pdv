using GestaoPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GestaoPro.PostgresMigrations;

public sealed class PostgresStoreDbContextFactory : IDesignTimeDbContextFactory<PostgresStoreDbContext>
{
    public PostgresStoreDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("GESTAOPRO_POSTGRES_MIGRATIONS_CONNECTION")
            ?? throw new InvalidOperationException(
                "Defina GESTAOPRO_POSTGRES_MIGRATIONS_CONNECTION antes de gerar migrations PostgreSQL.");
        return GestaoPro.Infrastructure.Persistence.PostgresStoreDbContextFactory.Create(connectionString);
    }
}
