using Konta.Application.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class CommonAccountAdministration(
    KontaDbContext db,
    ILegacyBudgetMigration legacyBudget) : ICommonAccountAdministration
{
    public async Task<bool> SetCommonAsync(Guid administratorId, Guid accountId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await db.Users.AnyAsync(user => user.Id == administratorId && user.IsAdministrator, cancellationToken))
        {
            return false;
        }

        var target = await db.Accounts.SingleOrDefaultAsync(
            account => account.Id == accountId && account.IsActive && account.OwnerUserId == administratorId,
            cancellationToken);
        var current = await db.Accounts.SingleOrDefaultAsync(account => account.IsCommon, cancellationToken);
        if (target is null || (current is not null && current.OwnerUserId != administratorId))
        {
            return false;
        }

        if (current?.Id == target.Id)
        {
            return true;
        }

        await legacyBudget.ClaimAsync(target.Id, cancellationToken);
        if (current is not null)
        {
            current.SetCommon(false);
            await db.SaveChangesAsync(cancellationToken);
        }

        target.SetCommon(true);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
