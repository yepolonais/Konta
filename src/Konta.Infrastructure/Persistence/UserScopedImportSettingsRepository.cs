using Konta.Application.Authentication;
using Konta.Application.Imports;

namespace Konta.Infrastructure.Persistence;

public sealed class UserScopedImportSettingsRepository(
    IUserImportSettingsRepository settings,
    RequestAccountAccess access) : IImportSettingsRepository
{
    public Task<ImportSettings?> GetAsync(CancellationToken cancellationToken) =>
        settings.GetAsync(RequireUser(), cancellationToken);

    public Task SaveAsync(ImportSettings value, CancellationToken cancellationToken) =>
        settings.SaveAsync(RequireUser(), value, cancellationToken);

    private Guid RequireUser() =>
        access.UserId ?? throw new InvalidOperationException("Une session utilisateur est requise.");
}
