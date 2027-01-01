namespace GestaoPro.Core.Entities;

public sealed class UserAccount
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string NormalizedUsername { get; set; } = string.Empty;
    public string Role { get; set; } = "Administrador";
    public bool IsActive { get; set; } = true;
    public Guid StoreId { get; set; }
    public string PasswordSalt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string RecoveryCodeSalt { get; set; } = string.Empty;
    public string RecoveryCodeHash { get; set; } = string.Empty;
    public DateTime? RecoveryCodeCreatedAtUtc { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public Guid SessionVersion { get; set; } = Guid.NewGuid();
    public StoreProfile Store { get; set; } = new();
}
