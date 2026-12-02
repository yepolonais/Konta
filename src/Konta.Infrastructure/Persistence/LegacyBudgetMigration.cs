using Konta.Application.Accounts;
using Konta.Domain.Budgets;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class LegacyBudgetMigration(KontaDbContext db) : ILegacyBudgetMigration
{
    public async Task<bool> HasPendingAsync(CancellationToken cancellationToken) =>
        await db.AnnualBudgetPosts.AnyAsync(post => post.AccountId == null, cancellationToken)
        || await db.MonthlyDisplaySections.AnyAsync(section => section.AccountId == null, cancellationToken);

    public async Task ClaimAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (!await db.Accounts.AnyAsync(account => account.Id == accountId && account.IsActive, cancellationToken))
            throw new KeyNotFoundException("Le compte sélectionné n'existe pas ou est désactivé.");

        var posts = await db.AnnualBudgetPosts.Include(post => post.CategoryMappings)
            .Where(post => post.AccountId == null).ToListAsync(cancellationToken);
        var sections = await db.MonthlyDisplaySections.Where(section => section.AccountId == null)
            .ToListAsync(cancellationToken);
        if (posts.Count == 0 && sections.Count == 0) return;

        if (await db.AnnualBudgetPosts.AnyAsync(post => post.AccountId == accountId, cancellationToken)
            || await db.MonthlyDisplaySections.AnyAsync(section => section.AccountId == accountId, cancellationToken))
            throw new InvalidOperationException("Le compte possède déjà un budget : le budget existant ne peut pas y être transféré automatiquement.");

        var legacyMultiCategories = await db.Categories.Where(category => category.IsMultiPost)
            .Select(category => category.Id).ToArrayAsync(cancellationToken);
        var accountIds = await db.Accounts.Select(account => account.Id).ToArrayAsync(cancellationToken);
        var existingModes = await db.AccountCategoryBudgetModes.ToListAsync(cancellationToken);
        var modeKeys = existingModes.Select(mode => (mode.AccountId, mode.CategoryId)).ToHashSet();
        foreach (var targetAccountId in accountIds)
            foreach (var categoryId in legacyMultiCategories)
                if (modeKeys.Add((targetAccountId, categoryId)))
                    db.AccountCategoryBudgetModes.Add(new AccountCategoryBudgetMode(targetAccountId, categoryId));

        var postIds = posts.Select(post => post.Id).ToArray();
        var otherTransactions = await db.Transactions
            .Where(item => item.AccountId != null && item.AccountId != accountId
                && item.BudgetPostId != null && postIds.Contains(item.BudgetPostId.Value))
            .ToListAsync(cancellationToken);
        var postsById = posts.ToDictionary(post => post.Id);
        var copies = new Dictionary<(Guid AccountId, Guid PostId), AnnualBudgetPost>();
        foreach (var item in otherTransactions)
        {
            var key = (AccountId: item.AccountId!.Value, PostId: item.BudgetPostId!.Value);
            if (!copies.TryGetValue(key, out var copy))
            {
                var original = postsById[key.PostId];
                copy = new AnnualBudgetPost(original.Name, original.Type, original.ExpenseKind, original.SortOrder, key.AccountId);
                copy.SetActive(original.IsActive);
                foreach (var mapping in original.CategoryMappings)
                    copy.CategoryMappings.Add(new BudgetPostCategoryMapping(copy.Id, mapping.CategoryId, key.AccountId));
                copies.Add(key, copy);
                db.AnnualBudgetPosts.Add(copy);
            }
            item.SetBudgetAssignment(copy.Id, item.BudgetDescription);
        }

        foreach (var post in posts)
        {
            post.AssignAccount(accountId);
            foreach (var mapping in post.CategoryMappings) mapping.AssignAccount(accountId);
        }
        foreach (var section in sections) section.AssignAccount(accountId);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
    }
}
