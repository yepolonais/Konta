using Konta.Domain.Accounts;

namespace Konta.Application.Authentication;

public interface IAccountAccessService
{
    Task<IReadOnlySet<Guid>> ListAccessibleAccountIdsAsync(
        Guid userId,
        AccountAccess requiredAccess,
        CancellationToken cancellationToken);
}
