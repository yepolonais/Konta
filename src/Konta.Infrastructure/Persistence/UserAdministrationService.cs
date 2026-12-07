using Konta.Application.Authentication;
using Konta.Domain.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class UserAdministrationService(
    KontaDbContext db,
    UserManager<KontaUser> users) : IUserAdministrationService
{
    public async Task<IReadOnlyList<ManagedUser>> ListAsync(Guid administratorId, CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(account => account.IsActive && account.OwnerUserId == administratorId)
            .OrderBy(account => account.Name)
            .ToListAsync(cancellationToken);
        var accountIds = accounts.Select(account => account.Id).ToArray();
        var userList = await db.Users.AsNoTracking().OrderBy(user => user.UserName).ToListAsync(cancellationToken);
        var permissions = await db.AccountPermissions.AsNoTracking()
            .Where(item => accountIds.Contains(item.AccountId))
            .ToDictionaryAsync(item => (item.AccountId, item.UserId), item => item.Access, cancellationToken);
        return userList.Select(user =>
        {
            var accountPermissions = accounts.Select(account => new ManagedAccountPermission(
                account.Id, account.Name, account.IsCommon,
                user.Id == administratorId ? AccountAccess.Write
                    : permissions.GetValueOrDefault((account.Id, user.Id), AccountAccess.None))).ToArray();
            var commonAccess = accountPermissions.FirstOrDefault(account => account.IsCommon)?.Access ?? AccountAccess.None;
            return new ManagedUser(user.Id, user.UserName!, user.IsAdministrator, commonAccess, accountPermissions);
        }).ToArray();
    }

    public async Task<ManagedUser?> GetAsync(Guid administratorId, Guid userId, CancellationToken cancellationToken) =>
        (await ListAsync(administratorId, cancellationToken)).SingleOrDefault(user => user.Id == userId);

    public async Task<UserCreationResult> CreateAsync(
        Guid administratorId,
        string userName,
        string password,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = new KontaUser { Id = Guid.NewGuid(), UserName = userName };
        var result = await users.CreateAsync(user, password);
        return result.Succeeded
            ? new(await GetAsync(administratorId, user.Id, cancellationToken)
                ?? throw new InvalidOperationException("L'utilisateur créé est introuvable."), [])
            : new(null, result.Errors.Select(error => error.Description).ToArray());
    }

    public async Task<bool> SetCommonAccessAsync(
        Guid administratorId,
        Guid userId,
        AccountAccess access,
        CancellationToken cancellationToken)
    {
        var commonId = await db.Accounts.AsNoTracking()
            .Where(account => account.IsCommon && account.IsActive && account.OwnerUserId == administratorId)
            .Select(account => (Guid?)account.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return commonId.HasValue
            && await SetAccountAccessAsync(administratorId, userId, commonId.Value, access, cancellationToken);
    }

    public async Task<bool> SetAccountAccessAsync(
        Guid administratorId,
        Guid userId,
        Guid accountId,
        AccountAccess access,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(access))
        {
            throw new ArgumentOutOfRangeException(nameof(access));
        }

        var user = await db.Users.SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        var account = await db.Accounts.SingleOrDefaultAsync(
            item => item.Id == accountId && item.IsActive && item.OwnerUserId == administratorId, cancellationToken);
        if (user is null || account is null || user.IsAdministrator
            || !await db.Users.AnyAsync(item => item.Id == administratorId && item.IsAdministrator, cancellationToken))
        {
            return false;
        }

        var permission = await db.AccountPermissions.SingleOrDefaultAsync(
            item => item.AccountId == account.Id && item.UserId == userId, cancellationToken);
        if (access == AccountAccess.None)
        {
            if (permission is not null)
            {
                db.AccountPermissions.Remove(permission);
            }
        }
        else if (permission is null)
        {
            db.AccountPermissions.Add(new AccountPermission(account.Id, userId, access));
        }
        else
        {
            permission.SetAccess(access);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
