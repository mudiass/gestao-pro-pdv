using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace GestaoPro.Infrastructure.Persistence;

public sealed class PostgresAccountStore : IAccountStore
{
    private readonly DbContextOptions<PostgresStoreDbContext> _options;

    public PostgresAccountStore(string connectionString)
    {
        _options = PostgresStoreDbContextFactory.CreateOptions(connectionString);
    }

    public IReadOnlyList<UserAccount> LoadAll()
    {
        using var db = new PostgresStoreDbContext(_options);
        return db.UserAccounts.AsNoTracking()
            .Include(account => account.Store)
            .OrderBy(account => account.NormalizedUsername)
            .ToArray();
    }

    public void Save(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        account.StoreId = account.Store.Id;
        account.NormalizedUsername = account.Username.Trim().ToUpperInvariant();

        using var db = new PostgresStoreDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        var store = db.StoreProfiles.SingleOrDefault(item => item.Id == account.StoreId);
        if (store is null)
        {
            store = CopyStore(account.Store);
            db.StoreProfiles.Add(store);
        }
        else
        {
            CopyStoreValues(account.Store, store);
        }

        var storedAccount = db.UserAccounts.SingleOrDefault(item => item.Id == account.Id);
        if (storedAccount is null)
        {
            account.Store = store;
            db.UserAccounts.Add(account);
        }
        else
        {
            storedAccount.Name = account.Name;
            storedAccount.Username = account.Username.Trim();
            storedAccount.NormalizedUsername = account.NormalizedUsername;
            storedAccount.Role = account.Role;
            storedAccount.IsActive = account.IsActive;
            storedAccount.PasswordSalt = account.PasswordSalt;
            storedAccount.PasswordHash = account.PasswordHash;
            storedAccount.RecoveryCodeSalt = account.RecoveryCodeSalt;
            storedAccount.RecoveryCodeHash = account.RecoveryCodeHash;
            storedAccount.FailedLoginAttempts = account.FailedLoginAttempts;
            storedAccount.LockoutEndUtc = account.LockoutEndUtc;
            storedAccount.SessionVersion = account.SessionVersion;
            storedAccount.StoreId = store.Id;
        }

        db.SaveChanges();
        transaction.Commit();
    }

    public bool TryCreateInitialAccount(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        account.StoreId = account.Store.Id;
        account.NormalizedUsername = account.Username.Trim().ToUpperInvariant();

        using var db = new PostgresStoreDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        db.Database.ExecuteSqlRaw("SELECT pg_advisory_xact_lock({0})", 0x4750524F494E4954L);
        if (db.UserAccounts.Any())
        {
            transaction.Rollback();
            return false;
        }

        var store = CopyStore(account.Store);
        account.Store = store;
        db.StoreProfiles.Add(store);
        db.UserAccounts.Add(account);
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public bool CompleteLogin(Guid userId, Guid expectedSessionVersion, DateTime nowUtc)
    {
        using var db = new PostgresStoreDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        var account = LockAccountForUpdate(db, userId);
        if (account is null ||
            !account.IsActive ||
            account.SessionVersion != expectedSessionVersion ||
            account.LockoutEndUtc > nowUtc)
        {
            transaction.Rollback();
            return false;
        }
        account.FailedLoginAttempts = 0;
        account.LockoutEndUtc = null;
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public void RecordFailedLogin(
        Guid userId,
        Guid expectedSessionVersion,
        DateTime nowUtc,
        int maximumFailedAttempts,
        TimeSpan lockoutDuration)
    {
        using var db = new PostgresStoreDbContext(_options);
        using var transaction = db.Database.BeginTransaction();
        var account = LockAccountForUpdate(db, userId);
        if (account is null ||
            !account.IsActive ||
            account.SessionVersion != expectedSessionVersion ||
            account.LockoutEndUtc > nowUtc)
        {
            transaction.Rollback();
            return;
        }
        if (account.LockoutEndUtc.HasValue)
        {
            account.FailedLoginAttempts = 0;
            account.LockoutEndUtc = null;
        }
        account.FailedLoginAttempts++;
        if (account.FailedLoginAttempts >= maximumFailedAttempts)
        {
            account.LockoutEndUtc = nowUtc.Add(lockoutDuration);
        }
        db.SaveChanges();
        transaction.Commit();
    }

    public void SaveStoreProfile(StoreProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        using var db = new PostgresStoreDbContext(_options);
        var stored = db.StoreProfiles.SingleOrDefault(item => item.Id == profile.Id)
            ?? throw new InvalidOperationException("Não foi encontrado o perfil da loja.");
        CopyStoreValues(profile, stored);
        db.SaveChanges();
    }

    public bool IsSessionCurrent(Guid userId, Guid sessionVersion)
    {
        using var db = new PostgresStoreDbContext(_options);
        return db.UserAccounts.AsNoTracking().Any(account =>
            account.Id == userId &&
            account.IsActive &&
            account.SessionVersion == sessionVersion);
    }

    public void RevokeSessions(Guid userId)
    {
        using var db = new PostgresStoreDbContext(_options);
        var updated = db.UserAccounts
            .Where(account => account.Id == userId)
            .ExecuteUpdate(setters => setters.SetProperty(account => account.SessionVersion, Guid.NewGuid()));
        if (updated == 0)
        {
            throw new InvalidOperationException("A conta autenticada não existe mais.");
        }
    }

    private static StoreProfile CopyStore(StoreProfile store) => new()
    {
        Id = store.Id,
        StoreName = store.StoreName,
        BusinessType = store.BusinessType,
        Document = store.Document,
        Phone = store.Phone,
        Address = store.Address,
        MaximumDiscountPercent = store.MaximumDiscountPercent
    };

    private static UserAccount? LockAccountForUpdate(PostgresStoreDbContext db, Guid userId) =>
        db.UserAccounts
            .FromSqlInterpolated($"SELECT * FROM \"UserAccounts\" WHERE \"Id\" = {userId} FOR UPDATE")
            .AsEnumerable()
            .SingleOrDefault();

    private static void CopyStoreValues(StoreProfile source, StoreProfile destination)
    {
        destination.StoreName = source.StoreName;
        destination.BusinessType = source.BusinessType;
        destination.Document = source.Document;
        destination.Phone = source.Phone;
        destination.Address = source.Address;
        destination.MaximumDiscountPercent = source.MaximumDiscountPercent;
    }
}
