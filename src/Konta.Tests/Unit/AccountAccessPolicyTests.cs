using Konta.Domain.Accounts;

namespace Konta.Tests.Unit;

[Trait("Category", "Unit")]
public sealed class AccountAccessPolicyTests
{
    private static readonly Guid OwnerId = Guid.Parse("997a5ce8-7608-46c2-9fb5-b37d822a0435");
    private static readonly Guid OtherUserId = Guid.Parse("6ed4eef1-ea54-4b24-a1d4-e47c1a8da4a0");

    [Theory]
    [InlineData(AccountAccess.Read)]
    [InlineData(AccountAccess.Write)]
    public void Allows_DeniesAnonymousAccess_EvenWithPermission(AccountAccess requiredAccess)
    {
        Assert.False(AccountAccessPolicy.Allows(
            null, null, AccountAccess.Write, requiredAccess));
    }

    [Theory]
    [InlineData(AccountAccess.None, AccountAccess.Read, false)]
    [InlineData(AccountAccess.None, AccountAccess.Write, false)]
    [InlineData(AccountAccess.Read, AccountAccess.Read, true)]
    [InlineData(AccountAccess.Read, AccountAccess.Write, false)]
    [InlineData(AccountAccess.Write, AccountAccess.Read, true)]
    [InlineData(AccountAccess.Write, AccountAccess.Write, true)]
    public void Allows_UsesPermission_WhenAnotherUserOwnsAccount(
        AccountAccess granted, AccountAccess required, bool expected)
    {
        Assert.Equal(expected, AccountAccessPolicy.Allows(
            OtherUserId, OwnerId, granted, required));
    }

    [Theory]
    [InlineData(AccountAccess.Read)]
    [InlineData(AccountAccess.Write)]
    public void Allows_GrantsOwnerAccess_WithoutPermission(AccountAccess required)
    {
        Assert.True(AccountAccessPolicy.Allows(
            OwnerId, OwnerId, AccountAccess.None, required));
    }

    [Theory]
    [InlineData(AccountAccess.Read)]
    [InlineData(AccountAccess.Write)]
    public void Allows_DeniesAccess_WhenAnotherUserOwnsAccountAndNoPermissionExists(AccountAccess required)
    {
        Assert.False(AccountAccessPolicy.Allows(
            OtherUserId, OwnerId, AccountAccess.None, required));
    }
}
