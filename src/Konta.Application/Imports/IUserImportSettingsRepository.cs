namespace Konta.Application.Imports;

public interface IUserImportSettingsRepository
{
    Task<ImportSettings?> GetAsync(Guid userId, CancellationToken cancellationToken);
    Task SaveAsync(Guid userId, ImportSettings settings, CancellationToken cancellationToken);
}
