using Konta.Application.Imports;
using Konta.Domain.Categories;
using Konta.Domain.Transfers;
using Konta.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class ImportCommitRepository : IImportCommitRepository
{
    private readonly KontaDbContext dbContext;
    private readonly Guid[] writableAccountIds;

    public ImportCommitRepository(KontaDbContext dbContext, IReadOnlySet<Guid> writableAccountIds)
    {
        this.dbContext = dbContext;
        this.writableAccountIds = writableAccountIds.ToArray();
    }

    public async Task<IReadOnlySet<int>> FindDuplicateRowNumbersAsync(
        IReadOnlyList<ImportedTransaction> transactions,
        CancellationToken cancellationToken)
    {
        EnsureWritableAccounts(transactions);
        var importRows = transactions
            .Where(transaction => transaction.AccountId.HasValue && transaction.Fingerprint is not null)
            .ToArray();
        var existing = await GetExistingOccurrencesAsync(importRows, cancellationToken);
        var duplicateRows = new HashSet<int>();

        foreach (var group in importRows.GroupBy(transaction =>
                     (transaction.AccountId!.Value, transaction.Fingerprint!)))
        {
            var existingCount = existing.Count(item =>
                item.AccountId == group.Key.Value && item.Fingerprint == group.Key.Item2);
            foreach (var transaction in group.OrderBy(transaction => transaction.RowNumber).Take(existingCount))
            {
                duplicateRows.Add(transaction.RowNumber);
            }
        }

        return duplicateRows;
    }

    public async Task<IReadOnlyList<TransferMatchCandidate>> FindTransferMatchCandidatesAsync(
        Guid accountId,
        DateOnly date,
        decimal amount,
        TransactionType type,
        CancellationToken cancellationToken)
    {
        if (!writableAccountIds.Contains(accountId))
        {
            throw new InvalidImportReviewException(["Le compte choisi pour l'import n'est pas accessible en écriture."]);
        }

        var startDate = date.AddDays(-3);
        var endDate = date.AddDays(3);
        var query = dbContext.Transactions
            .AsNoTracking()
            .Where(transaction => transaction.AccountId != accountId
                && transaction.AccountId.HasValue
                && transaction.Type != type
                && transaction.Amount == amount
                && transaction.Date >= startDate
                && transaction.Date <= endDate
                && !dbContext.AccountTransfers.Any(transfer =>
                    transfer.SourceTransactionId == transaction.Id
                    || transfer.DestinationTransactionId == transaction.Id));
        query = query.Where(transaction => writableAccountIds.Contains(transaction.AccountId!.Value));

        var candidates = await query
            .Select(transaction => new
            {
                transaction.Id,
                transaction.Label,
                AccountId = transaction.AccountId!.Value,
                AccountName = transaction.Account == null ? transaction.AccountLabel ?? "Compte inconnu" : transaction.Account.Name,
                transaction.Date,
                transaction.Amount,
                transaction.Type
            })
            .ToListAsync(cancellationToken);

        return candidates
            .Select(candidate => new TransferMatchCandidate(
                candidate.Id,
                null,
                candidate.Label,
                candidate.AccountId,
                candidate.AccountName,
                candidate.Date,
                candidate.Amount,
                candidate.Type,
                Math.Abs(candidate.Date.DayNumber - date.DayNumber),
                candidates.Count > 1))
            .OrderBy(candidate => candidate.DateDifferenceDays)
            .ThenBy(candidate => candidate.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<(int ImportedCount, int DuplicateCount)> SaveAsync(
        IReadOnlyList<ImportedTransaction> transactions,
        CancellationToken cancellationToken)
    {
        EnsureWritableAccounts(transactions);
        var importRows = transactions
            .Where(transaction => transaction.AccountId.HasValue && transaction.Fingerprint is not null)
            .ToArray();
        await using var databaseTransaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var existing = await GetExistingOccurrencesAsync(importRows, cancellationToken);
        var categoryLookup = await ResolveCategoryIdsAsync(importRows, cancellationToken);
        var categoryPostIds = await dbContext.BudgetPostCategoryMappings
            .AsNoTracking()
            .ToDictionaryAsync(mapping => new { mapping.AccountId, mapping.CategoryId }, mapping => mapping.AnnualBudgetPostId, cancellationToken);
        var newTransactions = new List<Transaction>();
        var importedTransactions = new Dictionary<int, (ImportedTransaction Import, Transaction Entity)>();

        foreach (var group in importRows.GroupBy(transaction =>
                     (transaction.AccountId!.Value, transaction.Fingerprint!)))
        {
            var matchingOccurrences = existing
                .Where(item => item.AccountId == group.Key.Value && item.Fingerprint == group.Key.Item2)
                .ToArray();
            var existingCount = matchingOccurrences.Length;
            var nextOccurrence = matchingOccurrences
                .Select(item => item.Occurrence ?? 0)
                .DefaultIfEmpty(0)
                .Max();

            foreach (var transaction in group.OrderBy(transaction => transaction.RowNumber).Skip(existingCount))
            {
                nextOccurrence++;
                var categoryId = GetCategoryId(transaction, categoryLookup);
                var newEntity = new Transaction(
                    transaction.TransactionDate,
                    transaction.Label,
                    transaction.Amount,
                    transaction.Type,
                    transaction.AccountNumber,
                    transaction.AccountLabel,
                    categoryId: categoryId,
                    source: TransactionSource.Import,
                    accountId: transaction.AccountId,
                    importFingerprint: transaction.Fingerprint,
                    importOccurrence: nextOccurrence,
                    details: string.Join(' ', transaction.FullLabel.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
                if (categoryId.HasValue && categoryPostIds.TryGetValue(
                    new { transaction.AccountId, CategoryId = categoryId.Value }, out var postId))
                {
                    newEntity.SetBudgetAssignment(postId, null);
                }
                newTransactions.Add(newEntity);
                importedTransactions.Add(transaction.RowNumber, (transaction, newEntity));
            }
        }

        var accountTransfers = new List<AccountTransfer>();
        var linkedTransactionIds = new HashSet<Guid>();
        var transferPairKeys = new HashSet<(Guid FirstId, Guid SecondId)>();
        foreach (var imported in importedTransactions.Values)
        {
            if (imported.Import.TransferMatchConfirmation is not { } confirmation)
            {
                continue;
            }

            Transaction? counterpart = null;
            if (confirmation.TransactionId.HasValue)
            {
                counterpart = await dbContext.Transactions
                    .FirstOrDefaultAsync(item => item.Id == confirmation.TransactionId.Value
                        && item.AccountId.HasValue && writableAccountIds.Contains(item.AccountId.Value),
                        cancellationToken);
            }
            else if (confirmation.RowNumber.HasValue
                && importedTransactions.TryGetValue(confirmation.RowNumber.Value, out var importedCounterpart))
            {
                counterpart = importedCounterpart.Entity;
            }

            if (counterpart is null)
            {
                throw new InvalidTransferMatchException("L'opération sélectionnée pour le transfert n'est plus disponible.");
            }

            var current = imported.Entity;
            var pairKey = current.Id.CompareTo(counterpart.Id) < 0
                ? (current.Id, counterpart.Id)
                : (counterpart.Id, current.Id);
            if (transferPairKeys.Contains(pairKey))
            {
                continue;
            }

            if (!AreTransferCounterparts(current, counterpart)
                || linkedTransactionIds.Contains(current.Id)
                || linkedTransactionIds.Contains(counterpart.Id)
                || await dbContext.AccountTransfers.AnyAsync(transfer =>
                    transfer.SourceTransactionId == counterpart.Id
                    || transfer.DestinationTransactionId == counterpart.Id,
                    cancellationToken))
            {
                throw new InvalidTransferMatchException(
                    "Le transfert sélectionné n'est plus valide ou une opération est déjà liée.");
            }

            linkedTransactionIds.Add(current.Id);
            linkedTransactionIds.Add(counterpart.Id);
            transferPairKeys.Add(pairKey);
            var source = current.Type == TransactionType.Expense ? current : counterpart;
            var destination = current.Type == TransactionType.Income ? current : counterpart;
            accountTransfers.Add(new AccountTransfer(source.Id, destination.Id, current.Amount));
        }

        dbContext.Transactions.AddRange(newTransactions);
        dbContext.AccountTransfers.AddRange(accountTransfers);
        await SaveRequestedCategoryRulesAsync(
            importedTransactions.Values.Select(imported => imported.Import).ToArray(),
            categoryLookup,
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await databaseTransaction.CommitAsync(cancellationToken);

        return (newTransactions.Count, importRows.Length - newTransactions.Count);
    }

    private void EnsureWritableAccounts(IReadOnlyList<ImportedTransaction> transactions)
    {
        if (transactions.Any(transaction =>
            transaction.AccountId.HasValue && !writableAccountIds.Contains(transaction.AccountId.Value)))
        {
            throw new InvalidImportReviewException(["Un compte choisi pour l'import n'est pas accessible en écriture."]);
        }
    }

    private static bool AreTransferCounterparts(Transaction first, Transaction second) =>
        first.Id != second.Id
        && first.AccountId.HasValue
        && second.AccountId.HasValue
        && first.AccountId != second.AccountId
        && first.Type != second.Type
        && first.Amount == second.Amount
        && Math.Abs(first.Date.DayNumber - second.Date.DayNumber) <= 3;

    private async Task<Dictionary<string, Guid>> ResolveCategoryIdsAsync(
        IReadOnlyCollection<ImportedTransaction> transactions,
        CancellationToken cancellationToken)
    {
        var categoryNames = transactions
            .Select(transaction => transaction.CategoryName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (categoryNames.Length == 0)
        {
            return new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        }

        var existing = await dbContext.Categories
            .AsNoTracking()
            .Where(category => category.IsActive && categoryNames.Contains(category.Name!))
            .ToDictionaryAsync(category => category.Name!, category => category.Id, cancellationToken);

        var toCreate = categoryNames
            .Where(name => !existing.ContainsKey(name))
            .Select(name => new Category(name.Trim()))
            .ToArray();

        if (toCreate.Length > 0)
        {
            dbContext.Categories.AddRange(toCreate);
            await dbContext.SaveChangesAsync(cancellationToken);
            foreach (var category in toCreate)
            {
                existing[category.Name] = category.Id;
            }
        }

        return existing;
    }

    private static Guid? GetCategoryId(
        ImportedTransaction transaction,
        IReadOnlyDictionary<string, Guid> categoryLookup)
    {
        var categoryName = transaction.CategoryName;
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return null;
        }

        return categoryLookup.TryGetValue(categoryName.Trim(), out var categoryId)
            ? categoryId
            : null;
    }

    private async Task SaveRequestedCategoryRulesAsync(
        IReadOnlyCollection<ImportedTransaction> transactions,
        IReadOnlyDictionary<string, Guid> categoryLookup,
        CancellationToken cancellationToken)
    {
        var requested = transactions
            .Where(transaction => transaction.CreateCategoryRule)
            .ToArray();
        if (requested.Length == 0)
        {
            return;
        }

        var rules = await dbContext.CategoryRules.ToListAsync(cancellationToken);
        var ruleNames = rules.Select(rule => rule.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var transaction in requested)
        {
            var operation = OperationKeyExtractor.Extract(transaction.FullLabel);
            var pattern = transaction.RulePattern ?? operation?.Key ?? string.Empty;
            if (operation is null || pattern.Length > 200
                || string.IsNullOrWhiteSpace(transaction.CategoryName)
                || !categoryLookup.TryGetValue(transaction.CategoryName.Trim(), out var categoryId))
            {
                throw new InvalidOperationException("La règle de catégorie demandée n'est pas valide.");
            }

            var normalizedPattern = OperationKeyExtractor.Normalize(pattern);
            var existingRule = rules.FirstOrDefault(rule => rule.OperationType == operation.Type
                && OperationKeyExtractor.Normalize(rule.Pattern) == normalizedPattern);
            var baseName = transaction.CategoryName.Trim();
            baseName = baseName.Length > 100 ? baseName[..100] : baseName;
            var name = CreateUniqueRuleName(baseName, ruleNames, existingRule?.Name);
            if (existingRule is null)
            {
                existingRule = new CategoryRule(name, pattern, categoryId, operation.Type);
                dbContext.CategoryRules.Add(existingRule);
                rules.Add(existingRule);
            }
            else
            {
                ruleNames.Remove(existingRule.Name);
                existingRule.Update(name, pattern, categoryId, operation.Type);
                existingRule.SetActive(true);
            }

            ruleNames.Add(name);
        }
    }

    private static string CreateUniqueRuleName(
        string baseName,
        HashSet<string> existingNames,
        string? currentName)
    {
        if (currentName is not null)
        {
            existingNames.Remove(currentName);
        }

        var candidate = baseName;
        for (var suffix = 2; existingNames.Contains(candidate); suffix++)
        {
            var ending = $" ({suffix})";
            candidate = $"{baseName[..Math.Min(baseName.Length, 100 - ending.Length)]}{ending}";
        }

        return candidate;
    }

    private async Task<List<ExistingImportOccurrence>> GetExistingOccurrencesAsync(
        IReadOnlyCollection<ImportedTransaction> transactions,
        CancellationToken cancellationToken)
    {
        var accountIds = transactions
            .Where(transaction => transaction.AccountId.HasValue)
            .Select(transaction => transaction.AccountId!.Value)
            .Distinct()
            .ToArray();
        var fingerprints = transactions
            .Where(transaction => transaction.Fingerprint is not null)
            .Select(transaction => transaction.Fingerprint!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (accountIds.Length == 0 || fingerprints.Length == 0)
        {
            return [];
        }

        return await dbContext.Transactions
            .AsNoTracking()
            .Where(transaction => transaction.AccountId.HasValue
                && accountIds.Contains(transaction.AccountId.Value)
                && transaction.ImportFingerprint != null
                && fingerprints.Contains(transaction.ImportFingerprint))
            .Select(transaction => new ExistingImportOccurrence(
                transaction.AccountId!.Value,
                transaction.ImportFingerprint!,
                transaction.ImportOccurrence))
            .ToListAsync(cancellationToken);
    }

    private sealed record ExistingImportOccurrence(Guid AccountId, string Fingerprint, int? Occurrence);
}