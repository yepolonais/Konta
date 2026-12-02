using System.ComponentModel.DataAnnotations;
using Konta.Application.Accounts;
using Konta.Domain.Accounts;
using Microsoft.AspNetCore.Mvc;

namespace Konta.Api.Controllers;

[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(
    IAccountService accountService,
    IAccountBalanceService balanceService,
    ILegacyBudgetMigration legacyBudget) : ControllerBase
{
    /// <summary>Indicates whether a legacy budget awaits assignment to an account.</summary>
    [HttpGet("legacy-budget")]
    [ProducesResponseType<bool>(StatusCodes.Status200OK)]
    public async Task<ActionResult<bool>> HasLegacyBudget(CancellationToken cancellationToken) =>
        Ok(await legacyBudget.HasPendingAsync(cancellationToken));

    /// <summary>Assigns the legacy budget to an account while preserving existing assignments.</summary>
    [HttpPost("{id:guid}/legacy-budget")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ClaimLegacyBudget(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await legacyBudget.ClaimAsync(id, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Rattachement impossible",
                Detail = exception.Message,
                Status = StatusCodes.Status409Conflict
            });
        }
    }

    /// <summary>Returns the accounts configured for Société Générale imports.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AccountListItem>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AccountListItem>>> Get(CancellationToken cancellationToken)
    {
        return Ok(await accountService.ListAsync(cancellationToken));
    }

    /// <summary>Returns a configured account.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<AccountListItem>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountListItem>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var account = await accountService.GetAsync(id, cancellationToken);
        return account is null ? NotFound() : Ok(account);
    }

    /// <summary>Designates the common account without moving its budget.</summary>
    [HttpPut("{id:guid}/common")]
    [ProducesResponseType<AccountListItem>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AccountListItem>> SetCommon(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var account = await accountService.SetCommonAsync(id, cancellationToken);
            return account is null ? NotFound() : Ok(account);
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Rattachement impossible",
                Detail = exception.Message,
                Status = StatusCodes.Status409Conflict
            });
        }
    }

    /// <summary>Associates a Société Générale account number with a Konta account.</summary>
    [HttpPost]
    [ProducesResponseType<AccountListItem>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AccountListItem>> Create(
        CreateAccountRequest request,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(request.Kind))
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Type de compte invalide",
                Detail = "Sélectionnez un type de compte reconnu.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        try
        {
            var account = await accountService.CreateAsync(
                request.Name,
                request.BankAccountNumber,
                request.BankLabel,
                request.Kind,
                cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = account.Id }, account);
        }
        catch (DuplicateAccountException exception)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Compte déjà associé",
                Detail = exception.Message,
                Status = StatusCodes.Status409Conflict
            });
        }
    }

    [HttpGet("{id:guid}/balances")]
    [ProducesResponseType<AccountBalanceSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountBalanceSummary>> GetBalances(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await balanceService.GetBalanceAsync(id, cancellationToken));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPut("{id:guid}/balances/reference")]
    [ProducesResponseType<AccountBalanceSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AccountBalanceSummary>> SetBalanceReference(
        Guid id,
        SetAccountBalanceReferenceRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await balanceService.SetReferenceBalanceAsync(
                id,
                request.TransactionId,
                request.BalanceAfterTransaction,
                cancellationToken));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Solde de référence invalide",
                Detail = exception.Message,
                Status = StatusCodes.Status400BadRequest
            });
        }
    }
}

/// <summary>Information used to associate an imported bank account with Konta.</summary>
public sealed record CreateAccountRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public required string Name { get; init; }

    [Required, StringLength(64, MinimumLength = 1)]
    public required string BankAccountNumber { get; init; }

    [Required, StringLength(200, MinimumLength = 1)]
    public required string BankLabel { get; init; }

    [Required]
    public required AccountKind Kind { get; init; }
}

public sealed record SetAccountBalanceReferenceRequest
{
    [Required]
    public required Guid TransactionId { get; init; }

    public decimal BalanceAfterTransaction { get; init; }
}