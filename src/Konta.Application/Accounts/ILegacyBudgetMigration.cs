namespace Konta.Application.Accounts;

public interface ILegacyBudgetMigration
{
    Task<bool> HasPendingAsync(CancellationToken cancellationToken);
    Task ClaimAsync(Guid accountId, CancellationToken cancellationToken);
}
