using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;

namespace GestaoPro.UnitTests;

public class AuthenticationServiceTests
{
    [Fact]
    public void RegisterAndLogin_ShouldSaveStoreProfileAndVerifyPassword()
    {
        var accountStore = new InMemoryAccountStore();
        var service = new AuthenticationService(accountStore);
        var registration = new RegistrationRequest(
            "Ana Empreendedora",
            "ana",
            "senha-segura-123",
            "Loja da Ana",
            "Loja de roupas",
            "",
            "",
            "");

        var registered = service.Register(registration);
        var loggedIn = service.Login("ANA", "senha-segura-123");

        Assert.True(registered.Succeeded);
        Assert.True(loggedIn.Succeeded);
        Assert.Equal("Loja da Ana", loggedIn.Store?.StoreName);
        Assert.Equal("Loja de roupas", loggedIn.Store?.BusinessType);
        Assert.NotEqual(registration.Password, accountStore.Accounts[0].PasswordHash);
        Assert.False(string.IsNullOrWhiteSpace(registered.RecoveryCode));
        Assert.NotEqual(registered.RecoveryCode, accountStore.Accounts[0].RecoveryCodeHash);
    }

    [Fact]
    public void Login_WithWrongPassword_ShouldNotAuthenticate()
    {
        var service = new AuthenticationService(new InMemoryAccountStore());
        service.Register(new RegistrationRequest("Ana", "ana", "senha-segura-123", "Loja", "Mercado", "", "", ""));

        var result = service.Login("ana", "senha-incorreta");

        Assert.False(result.Succeeded);
        Assert.Equal("Usuário ou senha inválidos.", result.Message);
    }

    [Fact]
    public void Login_ShouldLockAfterFiveFailuresForTwentyNineMinutesAndThenReset()
    {
        var accountStore = new InMemoryAccountStore();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var service = new AuthenticationService(accountStore, timeProvider: clock);
        service.Register(new RegistrationRequest("Ana", "ana", "senha-segura-123", "Loja", "Mercado", "", "", ""));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.False(service.Login("ana", "senha-incorreta").Succeeded);
        }
        Assert.False(service.Login("ana", "senha-segura-123").Succeeded);
        Assert.Equal(clock.GetUtcNow().AddMinutes(29).UtcDateTime, accountStore.Accounts[0].LockoutEndUtc);

        clock.Advance(TimeSpan.FromMinutes(29));
        var unlockedLogin = service.Login("ana", "senha-segura-123");

        Assert.True(unlockedLogin.Succeeded);
        Assert.Equal(0, accountStore.Accounts[0].FailedLoginAttempts);
        Assert.Null(accountStore.Accounts[0].LockoutEndUtc);
    }

    [Fact]
    public void Register_ShouldRejectWeakPasswordAndMissingBusinessType()
    {
        var service = new AuthenticationService(new InMemoryAccountStore());

        var weakPassword = service.Register(new RegistrationRequest("Ana", "ana", "123", "Loja", "Mercado", "", "", ""));
        var missingType = service.Register(new RegistrationRequest("Ana", "ana", "senha-segura-123", "Loja", "", "", "", ""));

        Assert.False(weakPassword.Succeeded);
        Assert.False(missingType.Succeeded);
    }

    [Fact]
    public void ResetPassword_WithMatchingAccountAndStore_ShouldPreserveStoreAndAllowNewPassword()
    {
        var accountStore = new InMemoryAccountStore();
        var service = new AuthenticationService(accountStore);
        var registration = service.Register(new RegistrationRequest("Ana", "ana", "senha-antiga-123", "Loja da Ana", "Mercado", "doc", "fone", "endereço"));

        var reset = service.ResetPassword(new PasswordResetRequest("ANA", registration.RecoveryCode!, "senha-nova-456"));
        var reusedRecoveryCode = service.ResetPassword(new PasswordResetRequest("ANA", registration.RecoveryCode!, "outra-senha-789"));
        var loginWithOldPassword = service.Login("ana", "senha-antiga-123");
        var loginWithNewPassword = service.Login("ana", "senha-nova-456");

        Assert.True(reset.Succeeded);
        Assert.False(reusedRecoveryCode.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(reset.RecoveryCode));
        Assert.False(loginWithOldPassword.Succeeded);
        Assert.True(loginWithNewPassword.Succeeded);
        Assert.Equal("Loja da Ana", loginWithNewPassword.Store?.StoreName);
        Assert.Equal("Mercado", loginWithNewPassword.Store?.BusinessType);
        Assert.Equal("doc", loginWithNewPassword.Store?.Document);
    }

    [Fact]
    public void ResetPassword_WithWrongRecoveryCode_ShouldNotChangePassword()
    {
        var service = new AuthenticationService(new InMemoryAccountStore());
        service.Register(new RegistrationRequest("Ana", "ana", "senha-antiga-123", "Loja da Ana", "Mercado", "", "", ""));

        var reset = service.ResetPassword(new PasswordResetRequest("ana", "chave-incorreta", "senha-nova-456"));
        var oldPasswordLogin = service.Login("ana", "senha-antiga-123");

        Assert.False(reset.Succeeded);
        Assert.True(oldPasswordLogin.Succeeded);
    }

    [Fact]
    public void Login_ForLegacyAccount_ShouldIssueRecoveryCodeOnce()
    {
        var accountStore = new InMemoryAccountStore();
        var passwordHash = Convert.ToBase64String(new byte[32]);
        var account = new UserAccount
        {
            Name = "Ana",
            Username = "ana",
            PasswordSalt = Convert.ToBase64String(new byte[16]),
            PasswordHash = passwordHash,
            Store = new StoreProfile { StoreName = "Loja da Ana", BusinessType = "Mercado" }
        };
        account.PasswordHash = Convert.ToBase64String(
            System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                "senha-antiga-123",
                Convert.FromBase64String(account.PasswordSalt),
                310_000,
                System.Security.Cryptography.HashAlgorithmName.SHA256,
                32));
        accountStore.Save(account);
        var service = new AuthenticationService(accountStore);

        var firstLogin = service.Login("ana", "senha-antiga-123");
        var nextLogin = service.Login("ana", "senha-antiga-123");

        Assert.True(firstLogin.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(firstLogin.RecoveryCode));
        Assert.Null(nextLogin.RecoveryCode);
        Assert.False(string.IsNullOrWhiteSpace(accountStore.Accounts[0].RecoveryCodeHash));
    }

    [Fact]
    public void ResetPassword_ShouldRejectExpiredRecoveryCode()
    {
        var accountStore = new InMemoryAccountStore();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var service = new AuthenticationService(accountStore, timeProvider: clock);
        var registration = service.Register(new RegistrationRequest(
            "Ana", "ana", "senha-antiga-123", "Loja", "Mercado", "", "", ""));

        clock.Advance(TimeSpan.FromHours(25));
        var reset = service.ResetPassword(new PasswordResetRequest(
            "ana", registration.RecoveryCode!, "senha-nova-456"));

        Assert.False(reset.Succeeded);
        Assert.Contains("expirou", reset.Message);
    }

    [Fact]
    public void ResetPassword_ShouldLockAfterFiveWrongCodes()
    {
        var accountStore = new InMemoryAccountStore();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var service = new AuthenticationService(accountStore, timeProvider: clock);
        var registration = service.Register(new RegistrationRequest(
            "Ana", "ana", "senha-antiga-123", "Loja", "Mercado", "", "", ""));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.False(service.ResetPassword(new PasswordResetRequest(
                "ana", "codigo-incorreto", "senha-nova-456")).Succeeded);
        }

        Assert.False(service.ResetPassword(new PasswordResetRequest(
            "ana", registration.RecoveryCode!, "senha-nova-456")).Succeeded);
        Assert.NotNull(accountStore.Accounts[0].LockoutEndUtc);
    }

    [Fact]
    public void Register_ShouldAllowMultipleAccountsAndLoginToCorrectBusiness()
    {
        var accountStore = new InMemoryAccountStore();
        var service = new AuthenticationService(accountStore);

        var first = service.Register(new RegistrationRequest("Ana", "ana", "senha-segura-123", "Loja da Ana", "Mercado", "", "", ""));
        var second = service.Register(new RegistrationRequest("Bruno", "bruno", "senha-segura-456", "Oficina do Bruno", "Outro", "", "", ""));
        var secondLogin = service.Login("bruno", "senha-segura-456");

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.True(service.HasAccount);
        Assert.Equal(2, accountStore.Accounts.Count);
        Assert.Equal("Oficina do Bruno", secondLogin.Store?.StoreName);
        Assert.Equal("Bruno", secondLogin.OwnerName);
    }

    [Fact]
    public void Register_ShouldRejectDuplicateUsernameWithoutReplacingExistingAccount()
    {
        var accountStore = new InMemoryAccountStore();
        var service = new AuthenticationService(accountStore);
        service.Register(new RegistrationRequest("Ana", "ana", "senha-segura-123", "Loja da Ana", "Mercado", "", "", ""));

        var duplicate = service.Register(new RegistrationRequest("Outra Ana", "ANA", "outra-senha-456", "Outra loja", "Outro", "", "", ""));
        var login = service.Login("ana", "senha-segura-123");

        Assert.False(duplicate.Succeeded);
        Assert.Contains("já está cadastrado", duplicate.Message);
        Assert.True(login.Succeeded);
        Assert.Equal("Loja da Ana", login.Store?.StoreName);
        Assert.Single(accountStore.Accounts);
    }

    private sealed class InMemoryAccountStore : IAccountStore
    {
        public List<UserAccount> Accounts { get; } = [];

        public IReadOnlyList<UserAccount> LoadAll() => Accounts;

        public void Save(UserAccount account)
        {
            var existing = Accounts.FindIndex(
                item => item.Username.Equals(account.Username, StringComparison.OrdinalIgnoreCase));
            if (existing < 0)
            {
                Accounts.Add(account);
            }
            else
            {
                Accounts[existing] = account;
            }
        }

        public bool TryCreateInitialAccount(UserAccount account)
        {
            if (Accounts.Count != 0)
            {
                return false;
            }
            Save(account);
            return true;
        }

        public bool CompleteLogin(Guid userId, Guid expectedSessionVersion, DateTime nowUtc)
        {
            var account = Accounts.SingleOrDefault(item => item.Id == userId);
            if (account is null ||
                !account.IsActive ||
                account.SessionVersion != expectedSessionVersion ||
                account.LockoutEndUtc > nowUtc)
            {
                return false;
            }
            account.FailedLoginAttempts = 0;
            account.LockoutEndUtc = null;
            return true;
        }

        public void RecordFailedLogin(
            Guid userId,
            Guid expectedSessionVersion,
            DateTime nowUtc,
            int maximumFailedAttempts,
            TimeSpan lockoutDuration)
        {
            var account = Accounts.Single(item => item.Id == userId);
            if (!account.IsActive ||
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
        }

        public void SaveStoreProfile(StoreProfile profile)
        {
            var account = Accounts.Single(item => item.Store.Id == profile.Id);
            account.Store = profile;
        }

        public bool IsSessionCurrent(Guid userId, Guid sessionVersion) =>
            Accounts.Any(account => account.Id == userId && account.IsActive && account.SessionVersion == sessionVersion);

        public void RevokeSessions(Guid userId)
        {
            var account = Accounts.Single(item => item.Id == userId);
            account.SessionVersion = Guid.NewGuid();
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }
}
