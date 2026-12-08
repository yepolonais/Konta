namespace Konta.Domain.Accounts;

public sealed class AccountPermission
{
    private AccountPermission()
    {
    }

    public AccountPermission(Guid accountId, Guid userId, AccountAccess access)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("An account is required.", nameof(accountId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user is required.", nameof(userId));
        }

        AccountId = accountId;
        UserId = userId;
        SetAccess(access);
    }

    public Guid AccountId { get; private set; }
    public Guid UserId { get; private set; }
    public AccountAccess Access { get; private set; }

    public void SetAccess(AccountAccess access)
    {
        if (access is not (AccountAccess.Read or AccountAccess.Write))
        {
            throw new ArgumentOutOfRangeException(nameof(access));
        }

        Access = access;
    }
}
