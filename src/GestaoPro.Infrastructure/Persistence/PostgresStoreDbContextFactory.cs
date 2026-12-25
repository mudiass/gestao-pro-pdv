using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GestaoPro.Infrastructure.Persistence;

public static class PostgresStoreDbContextFactory
{
    public static PostgresStoreDbContext Create(string connectionString) =>
        new(CreateOptions(connectionString));

    public static DbContextOptions<PostgresStoreDbContext> CreateOptions(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("A connection string PostgreSQL é obrigatória.", nameof(connectionString));
        }

        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(parsed.Host) ||
            string.IsNullOrWhiteSpace(parsed.Database) ||
            string.IsNullOrWhiteSpace(parsed.Username))
        {
            throw new ArgumentException(
                "A connection string PostgreSQL precisa informar Host, Database e Username.",
                nameof(connectionString));
        }

        return new DbContextOptionsBuilder<PostgresStoreDbContext>()
            .UseNpgsql(
                connectionString,
                provider => provider.MigrationsAssembly("GestaoPro.PostgresMigrations"))
            .Options;
    }
}
