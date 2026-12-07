namespace Konta.Application.Authentication;

public interface IUserSessionService
{
    Task<bool> SignInAsync(string userName, string password, CancellationToken cancellationToken);
    Task SignOutAsync(CancellationToken cancellationToken);
    Task<SessionUser?> GetCurrentUserAsync(CancellationToken cancellationToken);
    Task<PasswordChangeResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken);
}

public sealed record SessionUser(Guid Id, string UserName, bool IsAdministrator);

public sealed record PasswordChangeResult(bool Succeeded, IReadOnlyList<string> Errors);
