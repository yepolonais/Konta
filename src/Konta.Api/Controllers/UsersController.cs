using System.ComponentModel.DataAnnotations;
using Konta.Application.Authentication;
using Konta.Domain.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Konta.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/users")]
public sealed class UsersController(
    IUserAdministrationService users,
    IUserSessionService session) : ControllerBase
{
    /// <summary>Returns the users and their access to the administrator's accounts.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ManagedUser>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<ManagedUser>>> Get(CancellationToken cancellationToken)
    {
        var administrator = await session.GetCurrentUserAsync(cancellationToken);
        if (administrator?.IsAdministrator != true) return Forbid();
        return Ok(await users.ListAsync(administrator.Id, cancellationToken));
    }

    /// <summary>Returns one user and their access to the administrator's accounts.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ManagedUser>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ManagedUser>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var administrator = await session.GetCurrentUserAsync(cancellationToken);
        if (administrator?.IsAdministrator != true) return Forbid();
        var user = await users.GetAsync(administrator.Id, id, cancellationToken);
        return user is null ? NotFound() : Ok(user);
    }

    /// <summary>Creates a user without access to the administrator's accounts.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [ProducesResponseType<ManagedUser>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ManagedUser>> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var administrator = await session.GetCurrentUserAsync(cancellationToken);
        if (administrator?.IsAdministrator != true) return Forbid();
        var result = await users.CreateAsync(administrator.Id, request.UserName, request.Password, cancellationToken);
        return result.User is null
            ? BadRequest(new ProblemDetails
            {
                Title = "Création impossible",
                Detail = string.Join(" ", result.Errors),
                Status = StatusCodes.Status400BadRequest
            })
            : CreatedAtAction(nameof(GetById), new { id = result.User.Id }, result.User);
    }

    /// <summary>Sets or revokes a user's access to the common account.</summary>
    [HttpPut("{id:guid}/common-access")]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetCommonAccess(
        Guid id, SetCommonAccessRequest request, CancellationToken cancellationToken)
    {
        var administrator = await session.GetCurrentUserAsync(cancellationToken);
        if (administrator?.IsAdministrator != true) return Forbid();
        if (!Enum.IsDefined(request.Access))
        {
            return Problem(title: "Permission invalide", statusCode: StatusCodes.Status400BadRequest);
        }

        return await users.SetCommonAccessAsync(administrator.Id, id, request.Access, cancellationToken)
            ? NoContent() : NotFound();
    }

    /// <summary>Sets or revokes a user's access to an account owned by the administrator.</summary>
    [HttpPut("{id:guid}/accounts/{accountId:guid}/access")]
    [ValidateAntiForgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetAccountAccess(
        Guid id, Guid accountId, SetCommonAccessRequest request, CancellationToken cancellationToken)
    {
        var administrator = await session.GetCurrentUserAsync(cancellationToken);
        if (administrator?.IsAdministrator != true) return Forbid();
        if (!Enum.IsDefined(request.Access))
        {
            return Problem(title: "Permission invalide", statusCode: StatusCodes.Status400BadRequest);
        }

        return await users.SetAccountAccessAsync(administrator.Id, id, accountId, request.Access, cancellationToken)
            ? NoContent() : NotFound();
    }

}

/// <summary>Initial credentials for a new user.</summary>
public sealed record CreateUserRequest
{
    [Required, StringLength(256)]
    public required string UserName { get; init; }

    [Required, StringLength(1024)]
    public required string Password { get; init; }
}

/// <summary>Access granted to a user on an account.</summary>
public sealed record SetCommonAccessRequest
{
    [Required]
    public required AccountAccess Access { get; init; }
}
