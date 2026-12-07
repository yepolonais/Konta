using Konta.Application.Authentication;
using Konta.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class AccountAccessService(KontaDbContext db) : IAccountAccessService
{
    public async Task<IReadOnlySet<Guid>> ListAccessibleAccountIdsAsync(
        Guid userId,
        AccountAccess requiredAccess,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null)
        {
            return new HashSet<Guid>();
        }

        var permissions = await db.AccountPermissions.AsNoTracking()
            .Where(item => item.UserId == userId)
            .ToDictionaryAsync(item => item.AccountId, item => item.Access, cancellationToken);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(item => item.IsActive)
            .ToListAsync(cancellationToken);

        return accounts
            .Where(account => AccountAccessPolicy.Allows(
                user.Id,
                account.OwnerUserId,
                permissions.GetValueOrDefault(account.Id, AccountAccess.None),
                requiredAccess))
            .Select(account => account.Id)
            .ToHashSet();
    }
}
