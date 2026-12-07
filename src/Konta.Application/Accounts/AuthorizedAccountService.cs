using Konta.Application.Authentication;
using Konta.Domain.Accounts;

namespace Konta.Application.Accounts;

public sealed class AuthorizedAccountService(
    AccountService accounts,
    RequestAccountAccess access,
    ICommonAccountAdministration commonAccounts) : IAccountService
{
    public async Task<IReadOnlyList<AccountListItem>> ListAsync(CancellationToken cancellationToken) =>
        (await accounts.ListAsync(cancellationToken))
            .Where(account => access.Readable.Contains(account.Id))
            .Select(account => account with { CanWrite = access.Writable.Contains(account.Id) }).ToArray();

    public async Task<AccountListItem?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!access.Readable.Contains(id)) return null;
        var account = await accounts.GetAsync(id, cancellationToken);
        return account is null ? null : account with { CanWrite = access.Writable.Contains(id) };
    }

    public async Task<AccountListItem?> SetCommonAsync(Guid id, CancellationToken cancellationToken)
    {
        if (access.UserId is not { } userId
            || !access.Writable.Contains(id)
            || !await commonAccounts.SetCommonAsync(userId, id, cancellationToken))
        {
            return null;
        }

        return await accounts.GetAsync(id, cancellationToken);
    }

    public Task<AccountListItem> CreateAsync(
        string name,
        string bankAccountNumber,
        string bankLabel,
        AccountKind kind,
        CancellationToken cancellationToken) =>
        accounts.CreateOwnedAsync(name, bankAccountNumber, bankLabel, kind,
            access.UserId ?? throw new InvalidOperationException("Une session utilisateur est requise."),
            cancellationToken);
}
