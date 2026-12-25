using System.Text.Json;
using GestaoPro.Core.Entities;
using GestaoPro.Infrastructure.Persistence;

namespace GestaoPro.UnitTests;

public class JsonAccountStoreTests
{
    [Fact]
    public void Save_ShouldPreserveLegacySingleAccountAndAddSecondAccount()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"GestaoProTests-{Guid.NewGuid():N}");
        var filePath = Path.Combine(directory, "account.json");
        Directory.CreateDirectory(directory);

        try
        {
            var legacyAccount = CreateAccount("first", "Loja Um");
            File.WriteAllText(filePath, JsonSerializer.Serialize(legacyAccount));
            var accountStore = new JsonAccountStore(filePath);

            accountStore.Save(CreateAccount("second", "Loja Dois"));

            var accounts = accountStore.LoadAll();
            Assert.Equal(2, accounts.Count);
            Assert.Contains(accounts, account => account.Username == "first" && account.Store.StoreName == "Loja Um");
            Assert.Contains(accounts, account => account.Username == "second" && account.Store.StoreName == "Loja Dois");
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static UserAccount CreateAccount(string username, string storeName)
    {
        return new UserAccount
        {
            Name = username,
            Username = username,
            PasswordHash = "not-a-real-password-hash",
            PasswordSalt = "not-a-real-salt",
            Store = new StoreProfile { StoreName = storeName, BusinessType = "Outro" }
        };
    }
}
