using Konta.Application.Transactions;
using Konta.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class TransactionRepository : ITransactionRepository
{
    private readonly KontaDbContext dbContext;
    private readonly Guid[] readableAccountIds;
    private readonly Guid[] writableAccountIds;

    public TransactionRepository(
        KontaDbContext dbContext,
        IReadOnlySet<Guid> readableAccountIds,
        IReadOnlySet<Guid> writableAccountIds)
    {
        if (!writableAccountIds.IsSubsetOf(readableAccountIds))
        {
            throw new ArgumentException("Les comptes modifiables doivent être accessibles en lecture.", nameof(writableAccountIds));
        }

        this.dbContext = dbContext;
        this.readableAccountIds = readableAccountIds.ToArray();
        this.writableAccountIds = writableAccountIds.ToArray();
    }

    public Task<Transaction?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var query = dbContext.Transactions.Where(transaction =>
                transaction.AccountId.HasValue && writableAccountIds.Contains(transaction.AccountId.Value));

        return query.FirstOrDefaultAsync(transaction => transaction.Id == id, cancellationToken);
    }

    public async Task UpdateAsync(Transaction transaction, CancellationToken cancellationToken)
    {
        if (!await dbContext.Transactions.AnyAsync(item => item.Id == transaction.Id
                && item.AccountId.HasValue && writableAccountIds.Contains(item.AccountId.Value), cancellationToken))
        {
            throw new UnauthorizedAccessException("L'opération ne peut pas être modifiée.");
        }

        dbContext.Transactions.Update(transaction);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<Guid?> GetCategoryBudgetPostIdAsync(Guid categoryId, Guid? accountId, CancellationToken cancellationToken)
    {
        if (!accountId.HasValue || !readableAccountIds.Contains(accountId.Value))
        {
            throw new UnauthorizedAccessException("Le compte n'est pas accessible.");
        }

        return dbContext.BudgetPostCategoryMappings
            .Where(mapping => mapping.CategoryId == categoryId && mapping.AccountId == accountId)
            .Select(mapping => (Guid?)mapping.AnnualBudgetPostId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> ListAssignedBudgetPostIdsAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (!readableAccountIds.Contains(accountId))
        {
            throw new UnauthorizedAccessException("Le compte n'est pas accessible.");
        }

        return (await dbContext.Transactions.AsNoTracking()
            .Where(transaction => transaction.AccountId == accountId && transaction.BudgetPostId.HasValue)
            .Select(transaction => transaction.BudgetPostId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();
    }

    public Task<IReadOnlyList<TransactionListItem>> ListAsync(CancellationToken cancellationToken) =>
        ListItemsAsync(dbContext.Transactions.AsNoTracking(), cancellationToken);

    public Task<IReadOnlyList<TransactionListItem>> ListForBudgetMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken)
    {
        var budgetMonth = new DateOnly(year, month, 1);
        return ListItemsAsync(
            dbContext.Transactions.AsNoTracking().Where(transaction => transaction.BudgetMonth == budgetMonth),
            cancellationToken);
    }

    public async Task<IReadOnlyList<TransactionListItem>> ListForPeriodAsync(
        DateOnly startDate,
        DateOnly endDate,
        Guid? accountId,
        Guid? categoryId,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Transactions
            .AsNoTracking()
            .Where(transaction => transaction.Date >= startDate && transaction.Date < endDate);
        if (accountId.HasValue)
        {
            query = query.Where(transaction => transaction.AccountId == accountId.Value);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(transaction => transaction.CategoryId == categoryId.Value);
        }

        return await ListItemsAsync(query, cancellationToken);
    }

    private async Task<IReadOnlyList<TransactionListItem>> ListItemsAsync(
        IQueryable<Transaction> query,
        CancellationToken cancellationToken)
    {
        query = query.Where(transaction =>
            transaction.AccountId.HasValue && readableAccountIds.Contains(transaction.AccountId.Value));

        var allowed = readableAccountIds;
        return await query
            .OrderByDescending(transaction => transaction.Date)
            .ThenBy(transaction => transaction.Label)
            .Select(transaction => new TransactionListItem(
                transaction.Id,
                transaction.Date,
                transaction.Label,
                transaction.Amount,
                transaction.Type,
                transaction.AccountNumber,
                transaction.AccountLabel,
                transaction.Account == null ? null : transaction.Account.Name,
                transaction.Category == null ? null : transaction.Category.Name,
                transaction.AccountId,
                transaction.CategoryId,
                dbContext.AccountTransfers.Any(transfer =>
                    (transfer.SourceTransactionId == transaction.Id
                        || transfer.DestinationTransactionId == transaction.Id)
                    && (transfer.SourceTransaction.AccountId.HasValue
                            && allowed.Contains(transfer.SourceTransaction.AccountId.Value)
                            && transfer.DestinationTransaction.AccountId.HasValue
                            && allowed.Contains(transfer.DestinationTransaction.AccountId.Value))),
                transaction.Details,
                transaction.BudgetPostId,
                transaction.BudgetDescription,
                transaction.Source,
                transaction.ImportFingerprint,
                transaction.ImportOccurrence,
                transaction.CreatedAt,
                transaction.UpdatedAt,
                transaction.BudgetMonth.Year,
                transaction.BudgetMonth.Month))
            .ToListAsync(cancellationToken);
    }
}