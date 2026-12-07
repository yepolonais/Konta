namespace Konta.Application.Authentication;

public interface IAdministratorBootstrap
{
    Task<IReadOnlyList<Guid>> ListUnassignedTransactionIdsAsync(CancellationToken cancellationToken);

    Task<AdministratorBootstrapResult> CreateAsync(
        string userName,
        string password,
        IReadOnlyCollection<Guid> privateAccountIds,
        CancellationToken cancellationToken,
        UnassignedTransactionClaim? transactionClaim = null);
}

public sealed record UnassignedTransactionClaim(Guid CommonAccountId, IReadOnlyCollection<Guid> TransactionIds);

public sealed record AdministratorBootstrapResult(
    bool Succeeded,
    IReadOnlyList<string> Errors);
