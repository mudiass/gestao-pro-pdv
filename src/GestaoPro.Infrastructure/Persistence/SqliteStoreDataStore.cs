using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Infrastructure.Persistence;

public sealed class SqliteStoreDataStore : EfCoreStoreDataStore
{
    public string DatabasePath { get; }

    public SqliteStoreDataStore(Guid storeId)
        : this(CreateDatabasePath(storeId))
    {
    }

    private SqliteStoreDataStore(string databasePath)
        : base(new DbContextOptionsBuilder<StoreDbContext>()
            .UseSqlite($"Data Source={databasePath};Foreign Keys=True;Pooling=False")
            .Options)
    {
        DatabasePath = databasePath;
        using var db = CreateContext();
        db.Database.Migrate();
    }

    public override void CreateBackup(string destinationPath)
    {
        lock (SyncRoot)
        {
            var fullPath = Path.GetFullPath(destinationPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using var source = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadWrite;Pooling=False");
            using var destination = new SqliteConnection($"Data Source={fullPath};Pooling=False");
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
        }
    }

    public override string RestoreBackup(string sourcePath)
    {
        lock (SyncRoot)
        {
            var fullSourcePath = Path.GetFullPath(sourcePath);
            ValidateBackup(fullSourcePath);
            if (string.Equals(fullSourcePath, Path.GetFullPath(DatabasePath), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Selecione um arquivo de backup diferente do banco de dados em uso.");
            }

            var recoveryBackup = Path.Combine(
                Path.GetDirectoryName(DatabasePath)!,
                "Backups",
                $"antes-da-restauracao-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
            CreateBackup(recoveryBackup);
            var stagedPath = $"{DatabasePath}.restore";
            try
            {
                File.Copy(fullSourcePath, stagedPath, overwrite: true);
                if (File.Exists(DatabasePath))
                {
                    File.Replace(stagedPath, DatabasePath, null);
                }
                else
                {
                    File.Move(stagedPath, DatabasePath);
                }
            }
            finally
            {
                if (File.Exists(stagedPath))
                {
                    File.Delete(stagedPath);
                }
            }
            return recoveryBackup;
        }
    }

    private static string CreateDatabasePath(Guid storeId)
    {
        if (storeId == Guid.Empty)
        {
            throw new ArgumentException("A loja precisa ter um identificador válido.", nameof(storeId));
        }

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GestaoPro",
            "Stores");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $"{storeId:N}.db");
    }

    private void ValidateBackup(string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("O arquivo de backup não foi encontrado.", sourcePath);
        }

        using var connection = new SqliteConnection($"Data Source={sourcePath};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var integrityCommand = connection.CreateCommand();
        integrityCommand.CommandText = "PRAGMA integrity_check;";
        if (!string.Equals(integrityCommand.ExecuteScalar()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("O backup está corrompido e não pode ser restaurado.");
        }

        using var schemaCommand = connection.CreateCommand();
        schemaCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Products', 'Sales', 'CashSessions');";
        if (Convert.ToInt32(schemaCommand.ExecuteScalar()) != 3)
        {
            throw new InvalidDataException("O arquivo selecionado não é um backup válido do GestãoPro.");
        }
    }
}
