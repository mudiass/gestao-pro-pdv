using GestaoPro.Application.Abstractions;
using GestaoPro.Core.Entities;

namespace GestaoPro.Application.Services;

public sealed class StoreProfileService(IAccountStore accountStore)
{
    public OperationResult Update(StoreProfile profile, string actorRole = "Administrador")
    {
        if (!string.Equals(actorRole, "Administrador", StringComparison.Ordinal))
        {
            return OperationResult.Failure("Somente um administrador pode alterar as configurações da loja.");
        }
        if (profile.Id == Guid.Empty || string.IsNullOrWhiteSpace(profile.StoreName) ||
            string.IsNullOrWhiteSpace(profile.BusinessType) ||
            profile.MaximumDiscountPercent is < 0 or > 100)
        {
            return OperationResult.Failure("Informe o nome e o tipo do negócio e um limite de desconto entre 0% e 100%.");
        }

        profile.StoreName = profile.StoreName.Trim();
        profile.BusinessType = profile.BusinessType.Trim();
        profile.Document = profile.Document.Trim();
        profile.Phone = profile.Phone.Trim();
        profile.Address = profile.Address.Trim();
        accountStore.SaveStoreProfile(profile);
        return OperationResult.Success("Configurações da loja atualizadas.");
    }
}
