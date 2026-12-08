namespace Konta.Domain.Accounts;

public static class AccountAccessPolicy
{
    public static bool Allows(
        Guid? userId,
        Guid? ownerId,
        AccountAccess grantedAccess,
        AccountAccess requiredAccess)
    {
        if (userId is null || userId == Guid.Empty
            || requiredAccess is not (AccountAccess.Read or AccountAccess.Write))
        {
            return false;
        }

        return ownerId == userId
            || grantedAccess == AccountAccess.Write
            || (requiredAccess == AccountAccess.Read && grantedAccess == AccountAccess.Read);
    }
}
