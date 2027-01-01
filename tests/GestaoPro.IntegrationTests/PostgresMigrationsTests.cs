using GestaoPro.Infrastructure.Persistence;
using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using GestaoPro.Application.Abstractions;
using Npgsql;

namespace GestaoPro.IntegrationTests;

public sealed class PostgresMigrationsTests
{
    [Fact]
    public void InitialMigration_ShouldGeneratePostgresSchemaWithoutConnectingToServer()
    {
        using var db = PostgresStoreDbContextFactory.Create(
            "Host=localhost;Database=gestaopro_test;Username=gestaopro_test");

        var migrations = db.Database.GetMigrations().ToArray();
        var script = db.GetService<IMigrator>().GenerateScript();

        Assert.Equal(
            [
                "20261224224139_InitialPostgresSchema",
                "20261224231726_AddUserAuthentication",
                "20261225045933_AddSaleIdempotency",
                "20270101025243_RecoveryCodeCreatedAtUtc"
            ],
            migrations);
        Assert.Contains("timestamp with time zone", script, StringComparison.Ordinal);
        Assert.Contains("uuid", script, StringComparison.Ordinal);
        Assert.Contains("boolean", script, StringComparison.Ordinal);
        Assert.Contains("\"IsOpen\" = TRUE", script, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE \"StoreProfiles\"", script, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE \"UserAccounts\"", script, StringComparison.Ordinal);
        Assert.Contains("LockoutEndUtc", script, StringComparison.Ordinal);
        Assert.Contains("SessionVersion", script, StringComparison.Ordinal);
        Assert.Contains("IdempotencyKey", script, StringComparison.Ordinal);
        Assert.DoesNotContain("AUTOINCREMENT", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostgresStoreDataStore_ShouldRequireConnectionString()
    {
        Assert.Throws<ArgumentException>(() => new PostgresStoreDataStore(" "));
    }

    [Fact]
    public void PostgresTimestamps_ShouldNormalizeLocalValuesAndReadAsUtc()
    {
        using var db = PostgresStoreDbContextFactory.Create(
            "Host=localhost;Database=gestaopro_test;Username=gestaopro_test");
        var converter = db.Model.FindEntityType(typeof(Product))!
            .FindProperty(nameof(Product.CreatedAt))!
            .GetValueConverter()!;
        var localTime = new DateTime(2026, 12, 24, 19, 0, 0, DateTimeKind.Local);

        var storedTime = (DateTime)converter.ConvertToProvider(localTime)!;
        var loadedTime = (DateTime)converter.ConvertFromProvider(storedTime)!;

        Assert.Equal(localTime.ToUniversalTime(), storedTime);
        Assert.Equal(DateTimeKind.Utc, loadedTime.Kind);
        Assert.Equal(storedTime, loadedTime);
    }

    [PostgreSqlFact]
    public void ConfiguredPostgres_ShouldApplyMigrationsAndPersistIdempotentSaleOnce()
    {
        var connectionString = Environment.GetEnvironmentVariable("GESTAOPRO_POSTGRES_TEST_CONNECTION")!;
        var schema = $"gestaopro_test_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = "public"
        };
        try
        {
            using (var connection = new NpgsqlConnection(adminBuilder.ConnectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"CREATE SCHEMA \"{schema}\"";
                command.ExecuteNonQuery();
            }

            var scopedBuilder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                SearchPath = schema
            };
            using (var db = PostgresStoreDbContextFactory.Create(scopedBuilder.ConnectionString))
            {
                db.Database.Migrate();
            }

            var store = new PostgresStoreDataStore(scopedBuilder.ConnectionString);
            var product = new Product
            {
                Name = "Produto PostgreSQL",
                Sku = $"PG-{Guid.NewGuid():N}",
                SalePrice = 12m,
                StockQuantity = 3
            };
            store.AddProduct(product, "Teste");
            var session = new CashSession
            {
                OpeningAmount = 50m,
                ExpectedAmount = 50m,
                OperatorName = "Teste",
                OpenedAt = DateTime.UtcNow
            };
            store.OpenCash(session);
            var idempotencyKey = Guid.NewGuid().ToString("N");
            var requestHash = new string('A', 64);
            var items = new[] { new SaleItemWrite(product.Id, product.Name, 2, 12m, 0m) };
            var payments = new[] { new Payment { Method = "PIX", Amount = 24m, ReceivedAmount = 24m } };

            var first = store.CompleteSale(
                session, items, payments, 24m, 0m, 24m, null, "Teste", DateTime.UtcNow,
                idempotencyKey, requestHash);
            var replay = store.CompleteSale(
                session, items, payments, 24m, 0m, 24m, null, "Teste", DateTime.UtcNow,
                idempotencyKey, requestHash);

            Assert.False(first.WasReplay);
            Assert.True(replay.WasReplay);
            Assert.Equal(first.Id, replay.Id);
            Assert.Single(store.LoadSales());
            Assert.Equal(1, store.LoadProduct(product.Id)!.StockQuantity);
        }
        finally
        {
            using var connection = new NpgsqlConnection(adminBuilder.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            command.ExecuteNonQuery();
        }
    }
}

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GESTAOPRO_POSTGRES_TEST_CONNECTION")))
        {
            Skip = "Configure GESTAOPRO_POSTGRES_TEST_CONNECTION para executar contra PostgreSQL real.";
        }
    }
}
