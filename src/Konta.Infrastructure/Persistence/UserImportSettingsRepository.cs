using Konta.Application.Imports;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class UserImportSettingsRepository(KontaDbContext dbContext) : IUserImportSettingsRepository
{
    public async Task<ImportSettings?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var entity = await dbContext.UserImportSettings.AsNoTracking()
            .SingleOrDefaultAsync(settings => settings.UserId == userId, cancellationToken);
        return entity is null ? null : new ImportSettings(entity.BankIdentifier, entity.BankUrl);
    }

    public async Task SaveAsync(Guid userId, ImportSettings settings, CancellationToken cancellationToken)
    {
        var entity = await dbContext.UserImportSettings
            .SingleOrDefaultAsync(item => item.UserId == userId, cancellationToken);
        if (entity is null)
        {
            entity = new UserImportSettingsEntity { UserId = userId };
            dbContext.UserImportSettings.Add(entity);
        }

        entity.BankIdentifier = settings.BankIdentifier;
        entity.BankUrl = settings.BankUrl;
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
