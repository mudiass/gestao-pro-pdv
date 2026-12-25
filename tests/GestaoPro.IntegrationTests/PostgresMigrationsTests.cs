using GestaoPro.Infrastructure.Persistence;
using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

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
            ["20261224224139_InitialPostgresSchema", "20261224231726_AddUserAuthentication"],
            migrations);
        Assert.Contains("timestamp with time zone", script, StringComparison.Ordinal);
        Assert.Contains("uuid", script, StringComparison.Ordinal);
        Assert.Contains("boolean", script, StringComparison.Ordinal);
        Assert.Contains("\"IsOpen\" = TRUE", script, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE \"StoreProfiles\"", script, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE \"UserAccounts\"", script, StringComparison.Ordinal);
        Assert.Contains("LockoutEndUtc", script, StringComparison.Ordinal);
        Assert.Contains("SessionVersion", script, StringComparison.Ordinal);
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
}
