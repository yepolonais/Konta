using Konta.Application.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace Konta.Infrastructure.Persistence;

public sealed class UserSessionService(
    SignInManager<KontaUser> signInManager,
    UserManager<KontaUser> userManager,
    IHttpContextAccessor httpContextAccessor) : IUserSessionService
{
    public async Task<bool> SignInAsync(string userName, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await signInManager.PasswordSignInAsync(
            userName, password, isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await signInManager.SignOutAsync();
    }

    public async Task<SessionUser?> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal is null)
        {
            return null;
        }

        var user = await userManager.GetUserAsync(principal);
        return user is null ? null : new SessionUser(user.Id, user.UserName!, user.IsAdministrator);
    }

    public async Task<PasswordChangeResult> ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var principal = httpContextAccessor.HttpContext?.User;
        var user = principal is null ? null : await userManager.GetUserAsync(principal);
        if (user is null)
        {
            return new(false, ["Session invalide."]);
        }

        var result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            return new(false, result.Errors.Select(error => error.Description).ToArray());
        }

        await signInManager.RefreshSignInAsync(user);
        return new(true, []);
    }
}
