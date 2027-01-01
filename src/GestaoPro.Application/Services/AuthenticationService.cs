using System.Security.Cryptography;
using System.Text.Json;
using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;

namespace GestaoPro.Application.Services;

public sealed record RegistrationRequest(
    string OwnerName,
    string Username,
    string Password,
    string StoreName,
    string BusinessType,
    string Document,
    string Phone,
    string Address);

public sealed record PasswordResetRequest(
    string Username,
    string RecoveryCode,
    string NewPassword);

public sealed record StoreUserSummary(Guid Id, string Name, string Username, string Role, bool IsActive);

public sealed record AuthenticationResult(
    bool Succeeded,
    string Message,
    string? OwnerName = null,
    StoreProfile? Store = null,
    string? RecoveryCode = null,
    string? Username = null,
    string Role = "Administrador",
    Guid UserId = default,
    Guid SessionVersion = default,
    bool IsInfrastructureFailure = false);

public sealed class AuthenticationService
{
    private static readonly TimeSpan RecoveryCodeLifetime = TimeSpan.FromHours(24);
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 310_000;
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(SaltSize);
    private static readonly byte[] DummyHash = Rfc2898DeriveBytes.Pbkdf2(
        "GestaoPro invalid account",
        DummySalt,
        Iterations,
        HashAlgorithmName.SHA256,
        HashSize);
    private readonly IAccountStore _accountStore;
    private readonly int _maximumFailedLoginAttempts;
    private readonly TimeSpan _lockoutDuration;
    private readonly TimeProvider _timeProvider;

    public AuthenticationService(
        IAccountStore accountStore,
        int maximumFailedLoginAttempts = 5,
        TimeSpan? lockoutDuration = null,
        TimeProvider? timeProvider = null)
    {
        _accountStore = accountStore ?? throw new ArgumentNullException(nameof(accountStore));
        if (maximumFailedLoginAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumFailedLoginAttempts));
        }
        _maximumFailedLoginAttempts = maximumFailedLoginAttempts;
        _lockoutDuration = lockoutDuration ?? TimeSpan.FromMinutes(29);
        if (_lockoutDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lockoutDuration));
        }
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool HasAccount => _accountStore.LoadAll().Count > 0;

    public IReadOnlyList<StoreUserSummary> GetUsers(string actorRole, Guid storeId)
    {
        if (!string.Equals(actorRole, "Administrador", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Somente um administrador pode consultar os usuários.");
        }
        return _accountStore.LoadAll()
            .Where(account => account.Store.Id == storeId)
            .OrderBy(account => account.Name)
            .Select(account => new StoreUserSummary(account.Id, account.Name, account.Username, account.Role, account.IsActive))
            .ToArray();
    }

    public AuthenticationResult Register(RegistrationRequest request)
        => Register(request, initialAccountOnly: false);

    public AuthenticationResult RegisterInitial(RegistrationRequest request)
        => Register(request, initialAccountOnly: true);

    private AuthenticationResult Register(RegistrationRequest request, bool initialAccountOnly)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OwnerName is null ||
            request.Username is null ||
            request.Password is null ||
            request.StoreName is null ||
            request.BusinessType is null ||
            request.Document is null ||
            request.Phone is null ||
            request.Address is null)
        {
            return Failure("Os campos do cadastro são obrigatórios.");
        }

        IReadOnlyList<UserAccount> accounts;
        try
        {
            accounts = _accountStore.LoadAll();
        }
        catch (IOException)
        {
            return Failure("Não foi possível ler os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para acessar os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (JsonException)
        {
            return Failure("Os dados locais da conta estão inválidos. Será necessário restaurar o cadastro.", isInfrastructureFailure: true);
        }
        if (initialAccountOnly && accounts.Count > 0)
        {
            return Failure("O cadastro inicial já foi realizado.");
        }
        var ownerName = request.OwnerName.Trim();
        var username = request.Username.Trim();
        var storeName = request.StoreName.Trim();
        var businessType = request.BusinessType.Trim();

        if (string.IsNullOrWhiteSpace(ownerName) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(storeName) ||
            string.IsNullOrWhiteSpace(businessType))
        {
            return Failure("Preencha seu nome, usuário, nome do negócio e tipo de negócio.");
        }

        if (accounts.Any(account => account.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
        {
            return Failure("Este usuário já está cadastrado. Escolha outro nome de usuário.");
        }

        if (request.Password.Length < 8)
        {
            return Failure("A senha deve ter pelo menos 8 caracteres.");
        }

        var (salt, hash) = CreatePasswordHash(request.Password);
        var (recoveryCode, recoverySalt, recoveryHash) = CreateRecoveryCode();
        var account = new UserAccount
        {
            Id = Guid.NewGuid(),
            Name = ownerName,
            Username = username,
            Role = "Administrador",
            PasswordSalt = salt,
            PasswordHash = hash,
            RecoveryCodeSalt = recoverySalt,
            RecoveryCodeHash = recoveryHash,
            RecoveryCodeCreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            Store = new StoreProfile
            {
                StoreName = storeName,
                BusinessType = businessType,
                Document = request.Document.Trim(),
                Phone = request.Phone.Trim(),
                Address = request.Address.Trim()
            }
        };
        account.StoreId = account.Store.Id;
        account.NormalizedUsername = username.ToUpperInvariant();

        try
        {
            if (initialAccountOnly)
            {
                if (!_accountStore.TryCreateInitialAccount(account))
                {
                    return Failure("O cadastro inicial já foi realizado.");
                }
            }
            else
            {
                _accountStore.Save(account);
            }
        }
        catch (IOException)
        {
            return Failure("Não foi possível salvar o cadastro no computador.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para salvar os dados da conta.", isInfrastructureFailure: true);
        }

        return new AuthenticationResult(true, "Cadastro concluído. Sua conta está pronta.", ownerName, account.Store, recoveryCode, username, account.Role, account.Id);
    }

    public AuthenticationResult CreateUser(
        string actorRole,
        Guid storeId,
        string name,
        string username,
        string password,
        string role)
    {
        if (!string.Equals(actorRole, "Administrador", StringComparison.Ordinal))
        {
            return Failure("Somente um administrador pode gerenciar usuários.");
        }

        if (name is null || username is null || password is null || role is null)
        {
            return Failure("Informe nome, usuário, senha e perfil.");
        }

        var accounts = _accountStore.LoadAll();
        var normalizedUsername = username.Trim();
        var normalizedRole = role.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(normalizedUsername))
        {
            return Failure("Informe o nome e o usuário.");
        }
        if (password.Length < 8)
        {
            return Failure("A senha deve ter pelo menos 8 caracteres.");
        }
        if (normalizedRole is not ("Administrador" or "Operador"))
        {
            return Failure("Selecione o perfil Administrador ou Operador.");
        }
        if (accounts.Any(account => account.Username.Equals(normalizedUsername, StringComparison.OrdinalIgnoreCase)))
        {
            return Failure("Este usuário já está cadastrado.");
        }
        var store = accounts.FirstOrDefault(account => account.Store.Id == storeId)?.Store;
        if (store is null)
        {
            return Failure("Não foi encontrada a loja vinculada ao usuário atual.");
        }

        var (salt, hash) = CreatePasswordHash(password);
        var (recoveryCode, recoverySalt, recoveryHash) = CreateRecoveryCode();
        var account = new UserAccount
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            Username = normalizedUsername,
            Role = normalizedRole,
            PasswordSalt = salt,
            PasswordHash = hash,
            RecoveryCodeSalt = recoverySalt,
            RecoveryCodeHash = recoveryHash,
            RecoveryCodeCreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            StoreId = store.Id,
            NormalizedUsername = normalizedUsername.ToUpperInvariant(),
            Store = new StoreProfile
            {
                Id = store.Id,
                StoreName = store.StoreName,
                BusinessType = store.BusinessType,
                Document = store.Document,
                Phone = store.Phone,
                Address = store.Address,
                MaximumDiscountPercent = store.MaximumDiscountPercent
            }
        };
        _accountStore.Save(account);
        return new AuthenticationResult(true, "Usuário cadastrado.", name.Trim(), store, recoveryCode, normalizedUsername, normalizedRole,
            account.Id);
    }

    public OperationResult SetUserActive(string actorRole, Guid storeId, Guid userId, bool isActive)
    {
        if (!string.Equals(actorRole, "Administrador", StringComparison.Ordinal))
        {
            return OperationResult.Failure("Somente um administrador pode gerenciar usuários.");
        }

        var accounts = _accountStore.LoadAll();
        var user = accounts.FirstOrDefault(account => account.Id == userId && account.Store.Id == storeId);
        if (user is null)
        {
            return OperationResult.Failure("O usuário selecionado não pertence a esta loja.");
        }
        if (!isActive && user.Role == "Administrador" &&
            accounts.Count(account => account.Store.Id == storeId && account.Role == "Administrador" && account.IsActive) <= 1)
        {
            return OperationResult.Failure("A loja precisa manter ao menos um administrador ativo.");
        }

        user.IsActive = isActive;
        user.SessionVersion = Guid.NewGuid();
        _accountStore.Save(user);
        return OperationResult.Success(isActive ? "Usuário reativado." : "Usuário inativado.");
    }

    public AuthenticationResult ResetPassword(PasswordResetRequest request)
    {
        IReadOnlyList<UserAccount> accounts;
        try
        {
            accounts = _accountStore.LoadAll();
        }
        catch (IOException)
        {
            return Failure("Não foi possível ler os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para acessar os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (JsonException)
        {
            return Failure("Os dados locais da conta estão inválidos. Será necessário restaurar o cadastro.", isInfrastructureFailure: true);
        }

        var account = accounts.FirstOrDefault(item =>
            item.Username.Equals(request.Username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (account is null)
        {
            return Failure("Usuário ou chave de recuperação inválidos.");
        }
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (account.LockoutEndUtc is not null && account.LockoutEndUtc.Value > now)
        {
            return Failure("Muitas tentativas inválidas. Aguarde o término do bloqueio antes de tentar novamente.");
        }
        if (account.RecoveryCodeCreatedAtUtc is null ||
            now - account.RecoveryCodeCreatedAtUtc.Value > RecoveryCodeLifetime)
        {
            return Failure("A chave de recuperação expirou. Entre com a senha atual para gerar uma nova.");
        }

        if (string.IsNullOrWhiteSpace(account.RecoveryCodeSalt) ||
            string.IsNullOrWhiteSpace(account.RecoveryCodeHash))
        {
            return Failure("Esta conta ainda não possui chave de recuperação. Entre com sua senha atual para gerar uma chave.");
        }

        byte[] recoverySalt;
        byte[] expectedRecoveryHash;
        try
        {
            recoverySalt = Convert.FromBase64String(account.RecoveryCodeSalt);
            expectedRecoveryHash = Convert.FromBase64String(account.RecoveryCodeHash);
        }
        catch (FormatException)
        {
            return Failure("A chave de recuperação desta conta está inválida. Entre com a senha atual para gerar outra.");
        }
        if (recoverySalt.Length != SaltSize || expectedRecoveryHash.Length != HashSize)
        {
            return Failure("A chave de recuperação desta conta está inválida. Entre com a senha atual para gerar outra.");
        }
        var actualRecoveryHash = Rfc2898DeriveBytes.Pbkdf2(
            request.RecoveryCode.Trim().ToUpperInvariant(),
            recoverySalt,
            Iterations,
            HashAlgorithmName.SHA256,
            expectedRecoveryHash.Length);
        if (!CryptographicOperations.FixedTimeEquals(actualRecoveryHash, expectedRecoveryHash))
        {
            _accountStore.RecordFailedLogin(
                account.Id,
                account.SessionVersion,
                now,
                _maximumFailedLoginAttempts,
                _lockoutDuration);
            return Failure("Usuário ou chave de recuperação inválidos.");
        }

        if (request.NewPassword.Length < 8)
        {
            return Failure("A nova senha deve ter pelo menos 8 caracteres.");
        }

        var (salt, hash) = CreatePasswordHash(request.NewPassword);
        account.PasswordSalt = salt;
        account.PasswordHash = hash;
        account.FailedLoginAttempts = 0;
        account.LockoutEndUtc = null;
        account.SessionVersion = Guid.NewGuid();
        var (newRecoveryCode, newRecoverySalt, newRecoveryHash) = CreateRecoveryCode();
        account.RecoveryCodeSalt = newRecoverySalt;
        account.RecoveryCodeHash = newRecoveryHash;
        account.RecoveryCodeCreatedAtUtc = now;
        try
        {
            _accountStore.Save(account);
        }
        catch (IOException)
        {
            return Failure("Não foi possível salvar a nova senha no computador.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para atualizar a conta.", isInfrastructureFailure: true);
        }

        return new AuthenticationResult(true, "Senha redefinida. Guarde a nova chave de recuperação.", account.Name, account.Store,
            newRecoveryCode, account.Username, account.Role, account.Id);
    }

    public AuthenticationResult Login(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || password is null)
        {
            return Failure("Usuário ou senha inválidos.");
        }

        IReadOnlyList<UserAccount> accounts;
        try
        {
            accounts = _accountStore.LoadAll();
        }
        catch (IOException)
        {
            return Failure("Não foi possível ler os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para acessar os dados locais da conta.", isInfrastructureFailure: true);
        }
        catch (JsonException)
        {
            return Failure("Os dados locais da conta estão inválidos. Será necessário restaurar o cadastro.", isInfrastructureFailure: true);
        }
        var account = accounts.FirstOrDefault(
            item => item.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var locked = account?.LockoutEndUtc is { } lockoutEnd && lockoutEnd > now;
        var salt = DummySalt;
        var expectedHash = DummyHash;
        var storedHashIsValid = false;
        try
        {
            if (account is not null)
            {
                var parsedSalt = Convert.FromBase64String(account.PasswordSalt);
                var parsedHash = Convert.FromBase64String(account.PasswordHash);
                if (parsedSalt.Length == SaltSize && parsedHash.Length == HashSize)
                {
                    salt = parsedSalt;
                    expectedHash = parsedHash;
                    storedHashIsValid = true;
                }
            }
        }
        catch (FormatException)
        {
        }

        var actualHash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            expectedHash.Length);
        var passwordMatches = CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        if (account is null || !account.IsActive || locked || !storedHashIsValid || !passwordMatches)
        {
            if (account is not null && account.IsActive && !locked)
            {
                try
                {
                    _accountStore.RecordFailedLogin(
                        account.Id,
                        account.SessionVersion,
                        now,
                        _maximumFailedLoginAttempts,
                        _lockoutDuration);
                }
                catch (IOException)
                {
                    return Failure("Não foi possível registrar a tentativa de acesso.", isInfrastructureFailure: true);
                }
                catch (UnauthorizedAccessException)
                {
                    return Failure("O aplicativo não tem permissão para atualizar os dados da conta.", isInfrastructureFailure: true);
                }
            }
            return Failure("Usuário ou senha inválidos.");
        }

        bool loginCompleted;
        try
        {
            loginCompleted = _accountStore.CompleteLogin(account.Id, account.SessionVersion, now);
        }
        catch (IOException)
        {
            return Failure("Não foi possível confirmar o acesso à conta.", isInfrastructureFailure: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure("O aplicativo não tem permissão para atualizar os dados da conta.", isInfrastructureFailure: true);
        }
        if (!loginCompleted)
        {
            return Failure("Usuário ou senha inválidos.");
        }

        account.FailedLoginAttempts = 0;
        account.LockoutEndUtc = null;
        string? recoveryCode = null;
        if (string.IsNullOrWhiteSpace(account.RecoveryCodeSalt) ||
            string.IsNullOrWhiteSpace(account.RecoveryCodeHash) ||
            account.RecoveryCodeCreatedAtUtc is null)
        {
            var generated = CreateRecoveryCode();
            recoveryCode = generated.Code;
            account.RecoveryCodeSalt = generated.Salt;
            account.RecoveryCodeHash = generated.Hash;
            account.RecoveryCodeCreatedAtUtc = now;
        }

        if (recoveryCode is not null)
        {
            try
            {
                _accountStore.Save(account);
            }
            catch (IOException)
            {
                return Failure("Não foi possível salvar a chave de recuperação. Verifique o acesso aos dados locais e tente novamente.",
                    isInfrastructureFailure: true);
            }
            catch (UnauthorizedAccessException)
            {
                return Failure("O aplicativo não tem permissão para salvar a chave de recuperação.", isInfrastructureFailure: true);
            }
        }

        return new AuthenticationResult(
            true,
            "Acesso autorizado.",
            account.Name,
            account.Store,
            recoveryCode,
            account.Username,
            account.Role,
            account.Id,
            account.SessionVersion);
    }

    private static (string Salt, string Hash) CreatePasswordHash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    private static (string Code, string Salt, string Hash) CreateRecoveryCode()
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var (salt, hash) = CreatePasswordHash(code);
        return (code, salt, hash);
    }

    private static AuthenticationResult Failure(string message, bool isInfrastructureFailure = false) =>
        new(false, message, IsInfrastructureFailure: isInfrastructureFailure);
}
