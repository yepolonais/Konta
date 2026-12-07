namespace Konta.Application.Accounts;

public interface ICommonAccountAdministration
{
    Task<bool> SetCommonAsync(Guid administratorId, Guid accountId, CancellationToken cancellationToken);
}
