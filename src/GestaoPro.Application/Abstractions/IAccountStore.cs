using GestaoPro.Core.Entities;

namespace GestaoPro.Application.Abstractions;

public interface IAccountStore
{
    IReadOnlyList<UserAccount> LoadAll();
    void Save(UserAccount account);
    bool TryCreateInitialAccount(UserAccount account);
    bool CompleteLogin(Guid userId, Guid expectedSessionVersion, DateTime nowUtc);
    void RecordFailedLogin(
        Guid userId,
        Guid expectedSessionVersion,
        DateTime nowUtc,
        int maximumFailedAttempts,
        TimeSpan lockoutDuration);
    void SaveStoreProfile(StoreProfile profile);
    bool IsSessionCurrent(Guid userId, Guid sessionVersion);
    void RevokeSessions(Guid userId);
}
