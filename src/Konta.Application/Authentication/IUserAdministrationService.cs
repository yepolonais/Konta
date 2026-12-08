using Konta.Domain.Accounts;

namespace Konta.Application.Authentication;

public interface IUserAdministrationService
{
    Task<IReadOnlyList<ManagedUser>> ListAsync(Guid administratorId, CancellationToken cancellationToken);
    Task<ManagedUser?> GetAsync(Guid administratorId, Guid userId, CancellationToken cancellationToken);
    Task<UserCreationResult> CreateAsync(Guid administratorId, string userName, string password, CancellationToken cancellationToken);
    Task<bool> SetAccountAccessAsync(Guid administratorId, Guid userId, Guid accountId, AccountAccess access, CancellationToken cancellationToken);
    Task<bool> SetCommonAccessAsync(Guid administratorId, Guid userId, AccountAccess access, CancellationToken cancellationToken);
}

/// <summary>Access to an account owned by the administrator.</summary>
public sealed record ManagedAccountPermission(Guid AccountId, string AccountName, bool IsCommon, AccountAccess Access);

/// <summary>A user and their permissions on the administrator's accounts.</summary>
public sealed record ManagedUser(
    Guid Id, string UserName, bool IsAdministrator, AccountAccess CommonAccess,
    IReadOnlyList<ManagedAccountPermission> AccountPermissions);

public sealed record UserCreationResult(ManagedUser? User, IReadOnlyList<string> Errors);
