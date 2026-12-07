using System.ComponentModel.DataAnnotations;
using Konta.Application.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Konta.Api.Controllers;

[ApiController]
[Route("api/session")]
public sealed class SessionController(
    IUserSessionService session,
    IAntiforgery antiforgery,
    SessionConfiguration configuration) : ControllerBase
{
    /// <summary>Indicates whether authentication is required.</summary>
    [HttpGet("configuration")]
    [AllowAnonymous]
    [ProducesResponseType<SessionConfiguration>(StatusCodes.Status200OK)]
    public ActionResult<SessionConfiguration> GetConfiguration()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(configuration);
    }

    /// <summary>Returns an antiforgery token for subsequent session requests.</summary>
    [HttpGet("csrf")]
    [AllowAnonymous]
    [ProducesResponseType<CsrfTokenResponse>(StatusCodes.Status200OK)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        Response.Headers.CacheControl = "no-store";
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken!));
    }

    /// <summary>Signs in using a username and password.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        if (!await session.SignInAsync(request.UserName, request.Password, cancellationToken))
        {
            return Problem(
                title: "Connexion impossible",
                detail: "Identifiant ou mot de passe invalide, ou compte temporairement verrouillé.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        return NoContent();
    }

    /// <summary>Returns the current user.</summary>
    [HttpGet]
    [Authorize]
    [ProducesResponseType<SessionUser>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SessionUser>> Get(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var user = await session.GetCurrentUserAsync(cancellationToken);
        return user is null ? Unauthorized() : Ok(user);
    }

    /// <summary>Signs out the current session.</summary>
    [HttpPost("logout")]
    [Authorize]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await session.SignOutAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Changes the password of the current user.</summary>
    [HttpPost("password")]
    [Authorize]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("authentication")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var result = await session.ChangePasswordAsync(
            request.CurrentPassword, request.NewPassword, cancellationToken);
        if (!result.Succeeded)
        {
            return Problem(
                title: "Modification du mot de passe impossible",
                detail: string.Join(" ", result.Errors),
                statusCode: StatusCodes.Status400BadRequest);
        }

        return NoContent();
    }
}

/// <summary>Antiforgery request token associated with the browser cookie.</summary>
public sealed record CsrfTokenResponse(string Token);

/// <summary>Authentication mode currently selected by the server.</summary>
public sealed record SessionConfiguration(bool AuthenticationRequired);

/// <summary>Credentials used to open a session.</summary>
public sealed record LoginRequest
{
    [Required, StringLength(256)]
    public required string UserName { get; init; }

    [Required, StringLength(1024)]
    public required string Password { get; init; }
}

/// <summary>Current and replacement passwords.</summary>
public sealed record ChangePasswordRequest
{
    [Required, StringLength(1024)]
    public required string CurrentPassword { get; init; }

    [Required, StringLength(1024)]
    public required string NewPassword { get; init; }
}
