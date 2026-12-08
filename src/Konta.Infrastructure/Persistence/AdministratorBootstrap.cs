using Konta.Application.Accounts;
using Konta.Application.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class AdministratorBootstrap(
    KontaDbContext db,
    UserManager<KontaUser> users,
    ILegacyBudgetMigration legacyBudget) : IAdministratorBootstrap
{
    public async Task<IReadOnlyList<Guid>> ListUnassignedTransactionIdsAsync(CancellationToken cancellationToken) =>
        await db.Transactions.AsNoTracking()
            .Where(item => item.AccountId == null)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);

    public async Task<AdministratorBootstrapResult> CreateAsync(
        string userName,
        string password,
        IReadOnlyCollection<Guid> privateAccountIds,
        CancellationToken cancellationToken,
        UnassignedTransactionClaim? transactionClaim = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.Users.AnyAsync(cancellationToken))
        {
            return new(false, ["Un utilisateur existe déjà ; l'initialisation est impossible."]);
        }

        var unassignedIds = await ListUnassignedTransactionIdsAsync(cancellationToken);
        if (transactionClaim is null
            ? unassignedIds.Count > 0
            : transactionClaim.TransactionIds.Count != unassignedIds.Count
                || !unassignedIds.ToHashSet().SetEquals(transactionClaim.TransactionIds))
        {
            return new(false, ["Les opérations sans compte doivent être confirmées à nouveau avant l'initialisation."]);
        }

        var commonAccount = await db.Accounts.SingleOrDefaultAsync(
            account => account.IsCommon && account.OwnerUserId == null, cancellationToken);
        if (commonAccount is not null && await legacyBudget.HasPendingAsync(cancellationToken))
        {
            return new(false, ["Un budget n'est rattaché à aucun compte. Rattachez-le avant l'initialisation."]);
        }
        if (unassignedIds.Count > 0)
        {
            if (commonAccount is null || !commonAccount.IsActive || transactionClaim?.CommonAccountId != commonAccount.Id)
            {
                return new(false, ["Les opérations sans compte nécessitent la confirmation du compte commun actif."]);
            }

            if (await db.Transactions.AnyAsync(item => item.AccountId == null
                    && item.BudgetPostId != null
                    && (item.BudgetPost == null || item.BudgetPost.AccountId != commonAccount.Id), cancellationToken)
                || await db.AccountTransfers.AnyAsync(transfer =>
                    transfer.SourceTransaction.AccountId == null || transfer.DestinationTransaction.AccountId == null,
                    cancellationToken))
            {
                return new(false, ["Certaines opérations sans compte ont un rapprochement ou un virement incompatible. Leur attribution doit être résolue avant l'initialisation."]);
            }
        }

        var existingAccounts = await db.Accounts
            .Where(account => !account.IsCommon && account.OwnerUserId == null)
            .ToListAsync(cancellationToken);
        if (privateAccountIds.Count != existingAccounts.Count
            || !existingAccounts.Select(account => account.Id).ToHashSet().SetEquals(privateAccountIds))
        {
            return new(false, ["Confirmez l'attribution de tous les comptes privés existants."]);
        }

        var user = new KontaUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            IsAdministrator = true
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            return new(false, result.Errors.Select(error => error.Description).ToArray());
        }

        foreach (var account in existingAccounts)
        {
            account.AssignOwner(user.Id);
        }

        commonAccount?.AssignOwner(user.Id);
        if (unassignedIds.Count > 0)
        {
            await db.Transactions.Where(item => item.AccountId == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.AccountId, commonAccount!.Id),
                    cancellationToken);
        }

        var legacySettings = await db.ImportSettings.SingleOrDefaultAsync(
            settings => settings.Id == 1, cancellationToken);
        if (legacySettings is not null)
        {
            db.UserImportSettings.Add(new UserImportSettingsEntity
            {
                UserId = user.Id,
                BankIdentifier = legacySettings.BankIdentifier,
                BankUrl = legacySettings.BankUrl
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(true, []);
    }
}
