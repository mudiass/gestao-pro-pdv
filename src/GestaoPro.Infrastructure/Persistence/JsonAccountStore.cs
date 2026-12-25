using System.Text.Json;
using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;

namespace GestaoPro.Infrastructure.Persistence;

public sealed class JsonAccountStore : IAccountStore
{
    private static readonly object AccountFileLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;

    public JsonAccountStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GestaoPro",
            "account.json");
    }

    public IReadOnlyList<UserAccount> LoadAll()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        var json = File.ReadAllText(_filePath);
        using var document = JsonDocument.Parse(json);
        List<UserAccount> accounts;
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            accounts = JsonSerializer.Deserialize<List<UserAccount>>(json, JsonOptions) ?? [];
        }
        else if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            var legacyAccount = JsonSerializer.Deserialize<UserAccount>(json, JsonOptions);
            accounts = legacyAccount is null ? [] : [legacyAccount];
        }
        else
        {
            throw new JsonException("Formato de contas locais inválido.");
        }

        var assignedIds = false;
        foreach (var account in accounts.Where(account => account.Id == Guid.Empty))
        {
            account.Id = Guid.NewGuid();
            assignedIds = true;
        }
        foreach (var account in accounts)
        {
            account.StoreId = account.Store.Id;
            account.NormalizedUsername = account.Username.ToUpperInvariant();
        }
        if (assignedIds)
        {
            WriteAll(accounts);
        }
        return accounts;
    }

    public void Save(UserAccount account)
    {
        lock (AccountFileLock)
        {
            account.StoreId = account.Store.Id;
            account.NormalizedUsername = account.Username.ToUpperInvariant();
            var accounts = LoadAll().ToList();
            var existingIndex = accounts.FindIndex(
                item => item.Username.Equals(account.Username, StringComparison.OrdinalIgnoreCase));
            if (existingIndex < 0)
            {
                accounts.Add(account);
            }
            else
            {
                accounts[existingIndex] = account;
            }

            WriteAll(accounts);
        }
    }

    public bool TryCreateInitialAccount(UserAccount account)
    {
        lock (AccountFileLock)
        {
            if (LoadAll().Count != 0)
            {
                return false;
            }
            Save(account);
            return true;
        }
    }

    public bool CompleteLogin(Guid userId, Guid expectedSessionVersion, DateTime nowUtc)
    {
        lock (AccountFileLock)
        {
            var account = LoadAll().SingleOrDefault(item => item.Id == userId);
            if (account is null ||
                !account.IsActive ||
                account.SessionVersion != expectedSessionVersion ||
                account.LockoutEndUtc > nowUtc)
            {
                return false;
            }
            account.FailedLoginAttempts = 0;
            account.LockoutEndUtc = null;
            Save(account);
            return true;
        }
    }

    public void RecordFailedLogin(
        Guid userId,
        Guid expectedSessionVersion,
        DateTime nowUtc,
        int maximumFailedAttempts,
        TimeSpan lockoutDuration)
    {
        lock (AccountFileLock)
        {
            var account = LoadAll().SingleOrDefault(item => item.Id == userId);
            if (account is null ||
                !account.IsActive ||
                account.SessionVersion != expectedSessionVersion ||
                account.LockoutEndUtc > nowUtc)
            {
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
            Save(account);
        }
    }

    private void WriteAll(IReadOnlyList<UserAccount> accounts)
    {
        var directory = Path.GetDirectoryName(_filePath)
            ?? throw new InvalidOperationException("Não foi possível determinar a pasta dos dados locais.");
        Directory.CreateDirectory(directory);
        var temporaryFile = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryFile, JsonSerializer.Serialize(accounts, JsonOptions));
            File.Move(temporaryFile, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryFile))
            {
                File.Delete(temporaryFile);
            }
        }
    }

    public void SaveStoreProfile(StoreProfile profile)
    {
        lock (AccountFileLock)
        {
            var accounts = LoadAll().Where(item => item.Store.Id == profile.Id).ToList();
            if (accounts.Count == 0)
            {
                throw new InvalidOperationException("Não foi encontrada a conta vinculada a este negócio.");
            }
            foreach (var account in accounts)
            {
                account.Store = new StoreProfile
                {
                    Id = profile.Id,
                    StoreName = profile.StoreName,
                    BusinessType = profile.BusinessType,
                    Document = profile.Document,
                    Phone = profile.Phone,
                    Address = profile.Address,
                    MaximumDiscountPercent = profile.MaximumDiscountPercent
                };
                Save(account);
            }
        }
    }

    public bool IsSessionCurrent(Guid userId, Guid sessionVersion) =>
        LoadAll().Any(account =>
            account.Id == userId &&
            account.IsActive &&
            account.SessionVersion == sessionVersion);

    public void RevokeSessions(Guid userId)
    {
        lock (AccountFileLock)
        {
            var account = LoadAll().SingleOrDefault(item => item.Id == userId)
                ?? throw new InvalidOperationException("A conta autenticada não existe mais.");
            account.SessionVersion = Guid.NewGuid();
            Save(account);
        }
    }
}
