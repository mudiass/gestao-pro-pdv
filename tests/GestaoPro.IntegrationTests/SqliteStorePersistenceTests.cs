using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using GestaoPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GestaoPro.IntegrationTests;

public sealed class SqliteStorePersistenceTests
{
    [Fact]
    public void LegacyDatabaseMigration_ShouldBackfillPaymentsAndCashReconciliation()
    {
        var storeId = Guid.NewGuid();
        var databasePath = GetStoreDatabasePath(storeId);
        var options = new DbContextOptionsBuilder<StoreDbContext>()
            .UseSqlite($"Data Source={databasePath};Foreign Keys=True;Pooling=False")
            .Options;
        var sessionId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var saleId = Guid.NewGuid();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
            using (var db = new StoreDbContext(options))
            {
                db.GetService<IMigrator>().Migrate("20261115194920_InitialStoreSchema");
            }

            using (var connection = new SqliteConnection($"Data Source={databasePath};Foreign Keys=True;Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO "CashSessions" ("Id", "OpeningAmount", "CountedAmount", "OpenedAt", "ClosedAt", "IsOpen")
                    VALUES ($sessionId, '50', '60', '2026-01-01 09:00:00', '2026-01-01 17:00:00', 0);
                    INSERT INTO "Products" ("Id", "Sku", "Barcode", "Name", "CostPrice", "SalePrice", "StockQuantity", "MinimumStock", "IsActive")
                    VALUES ($productId, 'LEG-001', NULL, 'Produto legado', '2', '10', 4, 1, 1);
                    INSERT INTO "Sales" ("Id", "Number", "CashSessionId", "Total", "PaymentMethod", "AmountReceived", "CreatedAt")
                    VALUES ($saleId, 1, $sessionId, '10', 'Dinheiro', '12', '2026-01-01 10:00:00');
                    INSERT INTO "SaleItems" ("Id", "SaleId", "ProductId", "ProductName", "Quantity", "UnitPrice", "LineTotal")
                    VALUES ($itemId, $saleId, $productId, 'Produto legado', 1, '10', '10');
                    """;
                command.Parameters.AddWithValue("$sessionId", sessionId.ToString());
                command.Parameters.AddWithValue("$productId", productId.ToString());
                command.Parameters.AddWithValue("$saleId", saleId.ToString());
                command.Parameters.AddWithValue("$itemId", Guid.NewGuid().ToString());
                command.ExecuteNonQuery();
            }

            var dataStore = new SqliteStoreDataStore(storeId);

            var legacyProduct = Assert.Single(dataStore.LoadProducts());
            Assert.NotEqual(DateTime.MinValue, legacyProduct.CreatedAt);
            Assert.NotEqual(DateTime.MinValue, legacyProduct.UpdatedAt);
            var legacySession = Assert.Single(dataStore.LoadCashSessions());
            Assert.Equal(60m, legacySession.ExpectedAmount);
            Assert.Equal(0m, legacySession.Difference);
            var legacySale = Assert.Single(dataStore.LoadSales());
            Assert.Equal(10m, legacySale.Subtotal);
            Assert.Equal("Concluída", legacySale.Status);
            var payment = Assert.Single(legacySale.Payments);
            Assert.Equal("Dinheiro", payment.Method);
            Assert.Equal(10m, payment.Amount);
            Assert.Equal(12m, payment.ReceivedAmount);
            Assert.Equal(2m, payment.ChangeAmount);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public void StoreData_ShouldPersistAfterRestartAndRemainIsolatedByBusiness()
    {
        var firstStoreId = Guid.NewGuid();
        var secondStoreId = Guid.NewGuid();
        var firstStorePath = GetStoreDatabasePath(firstStoreId);
        var secondStorePath = GetStoreDatabasePath(secondStoreId);

        try
        {
            var firstDataStore = new SqliteStoreDataStore(firstStoreId);
            var firstOperations = new StoreOperationsService(firstDataStore);
            Assert.True(firstOperations.AddProduct("Caderno", "CAD-001", null, 5m, 10m, 8, 2).Succeeded);
            Assert.True(firstOperations.OpenCash(50m).Succeeded);
            var product = firstOperations.Products.Single();
            Assert.True(firstOperations.CompleteSale(
                [new SaleLineRequest(product.Id, 2)],
                25m,
                "Dinheiro").Succeeded);

            var secondDataStore = new SqliteStoreDataStore(secondStoreId);
            var secondOperations = new StoreOperationsService(secondDataStore);
            Assert.Empty(secondOperations.Products);

            var restartedOperations = new StoreOperationsService(new SqliteStoreDataStore(firstStoreId));
            Assert.Single(restartedOperations.Products);
            Assert.Equal(6, restartedOperations.Products[0].StockQuantity);
            Assert.Single(restartedOperations.Sales);
            Assert.True(restartedOperations.CashIsOpen);
            Assert.Equal(70m, restartedOperations.ExpectedCash);
        }
        finally
        {
            DeleteDatabase(firstStorePath);
            DeleteDatabase(secondStorePath);
        }
    }

    [Fact]
    public void CompleteSale_ShouldRejectOversellingFromStaleTerminalSnapshot()
    {
        var storeId = Guid.NewGuid();
        var databasePath = GetStoreDatabasePath(storeId);
        try
        {
            var setup = new StoreOperationsService(new SqliteStoreDataStore(storeId));
            Assert.True(setup.AddProduct("Leite", "LEI-001", null, 3m, 10m, 1, 0).Succeeded);
            Assert.True(setup.OpenCash(0m).Succeeded);
            var productId = Assert.Single(setup.Products).Id;

            var terminalOne = new StoreOperationsService(
                new SqliteStoreDataStore(storeId), "Operador 1", "Operador");
            var terminalTwo = new StoreOperationsService(
                new SqliteStoreDataStore(storeId), "Operador 2", "Operador");
            Assert.Equal(1, terminalOne.Products.Single().StockQuantity);
            Assert.Equal(1, terminalTwo.Products.Single().StockQuantity);

            var firstSale = terminalOne.CompleteSale(
                [new SaleLineRequest(productId, 1)],
                [new PaymentRequest("PIX", 10m, 10m)],
                0m,
                null);
            var secondSale = Assert.Throws<InvalidOperationException>(() => terminalTwo.CompleteSale(
                [new SaleLineRequest(productId, 1)],
                [new PaymentRequest("PIX", 10m, 10m)],
                0m,
                null));

            Assert.True(firstSale.Succeeded);
            Assert.Contains("Estoque insuficiente", secondSale.Message);
            var persisted = new SqliteStoreDataStore(storeId);
            Assert.Equal(0, persisted.LoadProduct(productId)!.StockQuantity);
            Assert.Single(persisted.LoadSales());
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public void CloseCash_ShouldReconcileMovementsCommittedByAnotherTerminal()
    {
        var storeId = Guid.NewGuid();
        var databasePath = GetStoreDatabasePath(storeId);
        try
        {
            var setup = new StoreOperationsService(new SqliteStoreDataStore(storeId));
            Assert.True(setup.OpenCash(100m).Succeeded);
            var firstTerminal = new StoreOperationsService(
                new SqliteStoreDataStore(storeId), "Operador 1", "Operador");
            var secondTerminal = new StoreOperationsService(
                new SqliteStoreDataStore(storeId), "Operador 2", "Operador");

            Assert.True(firstTerminal.AddCashMovement("Suprimento", 5m, "Troco").Succeeded);
            var close = secondTerminal.CloseCash(105m);

            Assert.True(close.Succeeded, close.Message);
            var closedSession = Assert.Single(new SqliteStoreDataStore(storeId).LoadCashSessions());
            Assert.Equal(105m, closedSession.ExpectedAmount);
            Assert.Equal(0m, closedSession.Difference);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    [Fact]
    public void BackupRestore_ShouldRestoreValidSnapshotAndRejectUnrelatedSqliteDatabase()
    {
        var storeId = Guid.NewGuid();
        var databasePath = GetStoreDatabasePath(storeId);
        var backupPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var invalidBackupPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");

        try
        {
            var dataStore = new SqliteStoreDataStore(storeId);
            var operations = new StoreOperationsService(dataStore);
            operations.AddProduct("Caneta", "CAN-001", null, 1m, 2m, 4, 1);
            dataStore.CreateBackup(backupPath);

            operations.AddProduct("Borracha", "BOR-001", null, 1m, 2m, 4, 1);
            dataStore.RestoreBackup(backupPath);
            Assert.Single(new StoreOperationsService(new SqliteStoreDataStore(storeId)).Products);

            using (var unrelated = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={invalidBackupPath};Pooling=False"))
            {
                unrelated.Open();
                using var command = unrelated.CreateCommand();
                command.CommandText = "CREATE TABLE unrelated (id INTEGER PRIMARY KEY);";
                command.ExecuteNonQuery();
            }

            Assert.Throws<InvalidDataException>(() => dataStore.RestoreBackup(invalidBackupPath));
        }
        finally
        {
            DeleteDatabase(databasePath);
            DeleteDatabase(backupPath);
            DeleteDatabase(invalidBackupPath);
        }
    }

    [Fact]
    public void CustomerAndStockHistory_ShouldPersistForTheSelectedBusiness()
    {
        var storeId = Guid.NewGuid();
        var databasePath = GetStoreDatabasePath(storeId);

        try
        {
            var operations = new StoreOperationsService(new SqliteStoreDataStore(storeId));
            Assert.True(operations.AddCustomer("Cliente Teste", "(11) 99999-0000", "cliente@example.com", "").Succeeded);
            Assert.True(operations.AddProduct("Copo", "COP-001", null, 2m, 5m, 3, 1).Succeeded);
            var product = operations.Products.Single();
            Assert.True(operations.AdjustStock(product.Id, 2, isEntry: true, reason: "Reposição").Succeeded);

            var restarted = new StoreOperationsService(new SqliteStoreDataStore(storeId));

            Assert.Equal("Cliente Teste", Assert.Single(restarted.Customers).Name);
            Assert.Equal(5, Assert.Single(restarted.Products).StockQuantity);
            Assert.Equal(2, restarted.StockMovements.Count);
            Assert.All(restarted.StockMovements, movement => Assert.Equal("Copo", movement.ProductName));
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private static string GetStoreDatabasePath(Guid storeId) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GestaoPro",
            "Stores",
            $"{storeId:N}.db");

    private static void DeleteDatabase(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        if (File.Exists($"{path}-wal"))
        {
            File.Delete($"{path}-wal");
        }
        if (File.Exists($"{path}-shm"))
        {
            File.Delete($"{path}-shm");
        }
        if (File.Exists($"{path}.restore"))
        {
            File.Delete($"{path}.restore");
        }
    }
}
