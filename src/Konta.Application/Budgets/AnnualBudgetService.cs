using Konta.Domain.Budgets;
using Konta.Application.Categories;
using Konta.Application.Transactions;
using Konta.Domain.Transactions;
using Konta.Application.Accounts;

namespace Konta.Application.Budgets;

public sealed class AnnualBudgetService(
    IAnnualBudgetRepository repository,
    ICategoryRepository categoryRepository,
    ITransactionRepository transactionRepository,
    IAccountRepository accountRepository,
    BudgetAccountContext accountContext) : IAnnualBudgetService
{
    public async Task<AnnualBudgetSummary> GetAsync(int year, CancellationToken cancellationToken)
    {
        ValidateYear(year);
        var budgetPosts = await repository.ListPostsAsync(cancellationToken);
        var posts = budgetPosts
            .Select(post => ToItem(post, year))
            .ToArray();
        var activePosts = posts.Where(post => post.IsActive).ToArray();
        var incomeTotal = activePosts
            .Where(post => post.Type == AnnualBudgetPostType.Income)
            .Sum(post => post.AnnualTotal);
        var expenseTotal = activePosts
            .Where(post => post.Type == AnnualBudgetPostType.Expense)
            .Sum(post => post.AnnualTotal);
        var savingsTotal = activePosts
            .Where(post => post.Type == AnnualBudgetPostType.Savings)
            .Sum(post => post.AnnualTotal);

        var carryForwardAmounts = GetPlannedCarryForwardAmounts(year, budgetPosts);

        return new AnnualBudgetSummary(
            year,
            incomeTotal,
            expenseTotal,
            savingsTotal,
            incomeTotal - expenseTotal - savingsTotal,
            carryForwardAmounts,
            posts);
    }

    public async Task<AnnualBudgetMonthSummary> GetMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken) =>
        await GetMonthAsOfAsync(year, month, null, cancellationToken);

    public async Task<AnnualBudgetMonthSummary> GetMonthAsOfAsync(
        int year, int month, DateOnly? asOf, CancellationToken cancellationToken)
    {
        ValidateYear(year);
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), "Le mois doit être compris entre 1 et 12.");
        }

        var posts = await repository.ListPostsAsync(cancellationToken);
        var commonAccount = accountContext.AccountId.HasValue
            ? await accountRepository.GetAsync(accountContext.AccountId.Value, cancellationToken)
            : await accountRepository.GetCommonAsync(cancellationToken);
        commonAccount = commonAccount
            ?? throw new CommonAccountRequiredException();
        var allTransactions = (await transactionRepository.ListForBudgetMonthAsync(year, month, cancellationToken))
            .Where(transaction => transaction.AccountId == commonAccount.Id
                && (!asOf.HasValue || transaction.Date <= asOf.Value))
            .ToArray();
        var assignedPostIds = await transactionRepository.ListAssignedBudgetPostIdsAsync(commonAccount.Id, cancellationToken);
        var activePosts = posts.Where(post => post.IsActive).ToArray();
        var savingsPostIds = activePosts
            .Where(post => post.Type == AnnualBudgetPostType.Savings)
            .Select(post => post.Id)
            .ToHashSet();
        var transactions = allTransactions
            .Where(transaction => !(transaction.Type == TransactionType.Expense
                && transaction.BudgetPostId.HasValue && savingsPostIds.Contains(transaction.BudgetPostId.Value)))
            .ToArray();
        var postsById = activePosts.ToDictionary(post => post.Id);
        var postItems = activePosts.Select(post =>
        {
            var plannedAmount = post.MonthlyAmounts
                .Where(amount => amount.Year == year && amount.Month == month)
                .Select(amount => (decimal?)amount.Amount)
                .SingleOrDefault();
            var isComparable = post.CategoryMappings.Count > 0 || assignedPostIds.Contains(post.Id);
            var source = post.Type == AnnualBudgetPostType.Savings ? allTransactions : transactions;
            var matchedTransactions = isComparable
                ? source
                    .Where(transaction => transaction.BudgetPostId == post.Id
                        && TransactionTypeMatches(post.Type, transaction.Type))
                    .ToArray()
                : [];
            var actualAmount = isComparable ? matchedTransactions.Sum(transaction => transaction.Amount) : (decimal?)null;
            decimal? varianceAmount = actualAmount.HasValue && (plannedAmount.HasValue || matchedTransactions.Length > 0)
                ? actualAmount.Value - (plannedAmount ?? 0m)
                : null;

            return new AnnualBudgetMonthPostItem(
                post.Id,
                post.Name,
                post.Type,
                post.ExpenseKind,
                post.SortOrder,
                plannedAmount,
                actualAmount,
                varianceAmount,
                isComparable,
                matchedTransactions.Length,
                matchedTransactions);
        }).ToArray();

        var unassignedTransactions = transactions.Where(transaction =>
        {
            if (!transaction.BudgetPostId.HasValue
                || !postsById.TryGetValue(transaction.BudgetPostId.Value, out var post))
            {
                return true;
            }

            return !TransactionTypeMatches(post.Type, transaction.Type);
        }).ToArray();
        var actualSavingsTotal = postItems
            .Where(post => post.Type == AnnualBudgetPostType.Savings)
            .Sum(post => post.ActualAmount ?? 0m);
        var plannedIncomeTotal = SumPlanned(activePosts, AnnualBudgetPostType.Income, year, month);
        var plannedExpenseTotal = SumPlanned(activePosts, AnnualBudgetPostType.Expense, year, month);
        var plannedSavingsTotal = SumPlanned(activePosts, AnnualBudgetPostType.Savings, year, month);
        var carryForwardAmounts = GetPlannedCarryForwardAmounts(year, posts);
        var actualIncomeTotal = transactions
            .Where(transaction => transaction.Type == TransactionType.Income)
            .Sum(transaction => transaction.Amount);
        var actualExpenseTotal = transactions
            .Where(transaction => transaction.Type == TransactionType.Expense)
            .Sum(transaction => transaction.Amount);

        return new AnnualBudgetMonthSummary(
            year,
            month,
            plannedIncomeTotal,
            plannedExpenseTotal,
            plannedSavingsTotal,
            carryForwardAmounts[month - 1],
            actualSavingsTotal,
            plannedIncomeTotal - plannedExpenseTotal - plannedSavingsTotal,
            actualIncomeTotal - actualExpenseTotal - actualSavingsTotal,
            actualIncomeTotal,
            actualExpenseTotal,
            unassignedTransactions.Where(transaction => transaction.Type == TransactionType.Income).Sum(transaction => transaction.Amount),
            unassignedTransactions.Where(transaction => transaction.Type == TransactionType.Expense).Sum(transaction => transaction.Amount),
            unassignedTransactions.Length,
            unassignedTransactions,
            postItems);
    }

    public async Task<AnnualBudgetPostItem> CreatePostAsync(
        string name,
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind,
        CancellationToken cancellationToken)
    {
        var normalizedName = NormalizeName(name);
        if (await repository.ExistsByNameAsync(normalizedName, null, cancellationToken))
        {
            throw new DuplicateAnnualBudgetPostException(normalizedName);
        }

        var targetExpenseKind = ResolveExpenseKind(type, expenseKind);
        var existingPosts = await repository.ListPostsAsync(cancellationToken);
        var sortOrder = NextSortOrder(existingPosts, null, type, targetExpenseKind);
        var post = new AnnualBudgetPost(normalizedName, type, targetExpenseKind, sortOrder, accountContext.AccountId);
        await repository.AddPostAsync(post, cancellationToken);
        return ToItem(post);
    }

    public async Task<AnnualBudgetPostItem?> UpdatePostAsync(
        Guid id,
        string name,
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind,
        CancellationToken cancellationToken)
    {
        var post = await repository.GetPostAsync(id, cancellationToken);
        if (post is null)
        {
            return null;
        }

        var normalizedName = NormalizeName(name);
        if (!string.Equals(post.Name, normalizedName, StringComparison.OrdinalIgnoreCase)
            && await repository.ExistsByNameAsync(normalizedName, id, cancellationToken))
        {
            throw new DuplicateAnnualBudgetPostException(normalizedName);
        }

        var targetExpenseKind = ResolveExpenseKind(type, expenseKind);
        if (!IsInGroup(post, type, targetExpenseKind))
        {
            var existingPosts = await repository.ListPostsAsync(cancellationToken);
            post.SetSortOrder(NextSortOrder(existingPosts, post.Id, type, targetExpenseKind));
        }

        post.Update(normalizedName, type, targetExpenseKind);
        await repository.UpdatePostAsync(post, cancellationToken);
        return ToItem(post);
    }

    public async Task ReorderPostsAsync(
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind,
        IReadOnlyList<Guid> postIds,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), "Le type du poste budgétaire est invalide.");
        }

        if (expenseKind.HasValue && !Enum.IsDefined(expenseKind.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(expenseKind), "La catégorie de dépense est invalide.");
        }

        if ((type == AnnualBudgetPostType.Expense) != expenseKind.HasValue)
        {
            throw new ArgumentException("Indiquez une catégorie uniquement pour les dépenses.", nameof(expenseKind));
        }

        if (postIds.Count == 0 || postIds.Distinct().Count() != postIds.Count)
        {
            throw new ArgumentException("La liste des postes à ordonner est vide ou contient des doublons.", nameof(postIds));
        }

        var posts = (await repository.ListPostsAsync(cancellationToken))
            .Where(post => post.IsActive && IsInGroup(post, type, expenseKind))
            .ToArray();
        if (posts.Length != postIds.Count || !posts.Select(post => post.Id).ToHashSet().SetEquals(postIds))
        {
            throw new ArgumentException("La liste doit contenir exactement les postes actifs de cette section.", nameof(postIds));
        }

        await repository.SetPostOrderAsync(postIds, cancellationToken);
    }

    public async Task<bool> DeletePostAsync(Guid id, CancellationToken cancellationToken)
    {
        var post = await repository.GetPostAsync(id, cancellationToken);
        if (post is null)
        {
            return false;
        }

        await repository.DeletePostAsync(post, cancellationToken);
        return true;
    }

    public async Task<AnnualBudgetPostItem?> SetMonthlyAmountAsync(
        Guid id,
        int year,
        int month,
        decimal? amount,
        CancellationToken cancellationToken)
    {
        ValidateYear(year);
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), "Le mois doit être compris entre 1 et 12.");
        }

        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Le montant prévisionnel ne peut pas être négatif.");
        }

        var post = await repository.GetPostAsync(id, cancellationToken);
        if (post is null)
        {
            return null;
        }

        if (!post.IsActive)
        {
            throw new InvalidOperationException("Un poste désactivé ne peut pas être modifié.");
        }

        await repository.SetMonthlyAmountAsync(id, year, month, amount, cancellationToken);
        return ToItem(await repository.GetPostAsync(id, cancellationToken) ?? post, year);
    }

    public async Task<AnnualBudgetPostItem?> CopyMonthlyAmountForwardAsync(
        Guid id,
        int year,
        int month,
        CancellationToken cancellationToken)
    {
        ValidateYear(year);
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), "Le mois doit être compris entre 1 et 12.");
        }

        var post = await repository.GetPostAsync(id, cancellationToken);
        if (post is null)
        {
            return null;
        }

        if (!post.IsActive)
        {
            throw new InvalidOperationException("Un poste désactivé ne peut pas être modifié.");
        }

        var source = post.MonthlyAmounts.SingleOrDefault(item => item.Year == year && item.Month == month)
            ?? throw new InvalidOperationException("Aucun montant n'est prévu pour le mois à recopier.");

        for (var target = month + 1; target <= 12; target++)
        {
            await repository.SetMonthlyAmountAsync(id, year, target, source.Amount, cancellationToken);
        }

        return ToItem(await repository.GetPostAsync(id, cancellationToken) ?? post, year);
    }

    public async Task<AnnualBudgetPostItem?> SetCategoryMappingsAsync(
        Guid id,
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken)
    {
        var post = await repository.GetPostAsync(id, cancellationToken);
        if (post is null)
        {
            return null;
        }

        if (!post.IsActive)
        {
            throw new InvalidOperationException("Un poste désactivé ne peut pas être modifié.");
        }

        if (categoryIds.Count != categoryIds.Distinct().Count())
        {
            throw new ArgumentException("Une catégorie ne peut être sélectionnée qu'une seule fois.", nameof(categoryIds));
        }

        var multiPostIds = await categoryRepository.ListMultiPostCategoryIdsAsync(accountContext.AccountId, cancellationToken);
        foreach (var categoryId in categoryIds)
        {
            var category = await categoryRepository.GetAsync(categoryId, cancellationToken);
            if (category is null)
            {
                throw new ArgumentException("Une catégorie sélectionnée n'existe pas ou n'est plus active.", nameof(categoryIds));
            }
            if (multiPostIds.Contains(category.Id))
            {
                throw new ArgumentException("Une catégorie multi-postes ne peut pas être rattachée directement à un poste.", nameof(categoryIds));
            }
        }

        var conflictingPost = (await repository.ListPostsAsync(cancellationToken))
            .Where(candidate => candidate.Id != post.Id && candidate.IsActive)
            .FirstOrDefault(candidate => candidate.CategoryMappings.Any(mapping => categoryIds.Contains(mapping.CategoryId)));
        if (conflictingPost is not null)
        {
            var conflictingCategory = conflictingPost.CategoryMappings
                .First(mapping => categoryIds.Contains(mapping.CategoryId))
                .Category?.Name ?? "Catégorie";
            throw new DuplicateBudgetCategoryMappingException(conflictingCategory, conflictingPost.Name);
        }

        await repository.SetCategoryMappingsAsync(id, categoryIds, cancellationToken);
        return ToItem(await repository.GetPostAsync(id, cancellationToken) ?? post);
    }

    private static AnnualBudgetPostItem ToItem(AnnualBudgetPost post, int? year = null)
    {
        var amounts = new decimal?[12];
        foreach (var monthlyAmount in post.MonthlyAmounts.Where(amount => amount.Year == year))
        {
            amounts[monthlyAmount.Month - 1] = monthlyAmount.Amount;
        }

        return new AnnualBudgetPostItem(
            post.Id,
            post.Name,
            post.Type,
            post.ExpenseKind,
            post.SortOrder,
            post.IsActive,
            amounts,
            amounts.Where(amount => amount.HasValue).Sum(amount => amount!.Value),
            post.CategoryMappings
                .Select(mapping => new AnnualBudgetCategoryItem(
                    mapping.CategoryId,
                    mapping.Category?.Name ?? "Catégorie désactivée"))
                .OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray());
    }

    private static decimal SumPlanned(
        IReadOnlyCollection<AnnualBudgetPost> posts,
        AnnualBudgetPostType type,
        int year,
        int month) =>
        posts.Where(post => post.Type == type)
            .SelectMany(post => post.MonthlyAmounts)
            .Where(amount => amount.Year == year && amount.Month == month)
            .Sum(amount => amount.Amount);

    private static decimal[] GetPlannedCarryForwardAmounts(
        int year,
        IReadOnlyCollection<AnnualBudgetPost> posts)
    {
        var activePosts = posts.Where(post => post.IsActive).ToArray();
        var earliestYear = activePosts
            .SelectMany(post => post.MonthlyAmounts)
            .Select(amount => amount.Year)
            .DefaultIfEmpty(year)
            .Min();
        var carryForwardAmounts = new decimal[12];
        var available = 0m;

        for (var budgetYear = earliestYear; budgetYear <= year; budgetYear++)
        {
            for (var month = 1; month <= 12; month++)
            {
                if (budgetYear == year)
                {
                    carryForwardAmounts[month - 1] = available;
                }

                available += SumPlanned(activePosts, AnnualBudgetPostType.Income, budgetYear, month)
                    - SumPlanned(activePosts, AnnualBudgetPostType.Expense, budgetYear, month)
                    - SumPlanned(activePosts, AnnualBudgetPostType.Savings, budgetYear, month);
            }
        }

        return carryForwardAmounts;
    }

    private static bool TransactionTypeMatches(AnnualBudgetPostType postType, TransactionType transactionType) =>
        (postType == AnnualBudgetPostType.Income && transactionType == TransactionType.Income)
        || (postType != AnnualBudgetPostType.Income && transactionType == TransactionType.Expense);

    private static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
        {
            throw new ArgumentException("Le nom du poste doit contenir entre 1 et 100 caractères.", nameof(name));
        }

        return name.Trim();
    }

    private static AnnualBudgetExpenseKind? ResolveExpenseKind(
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind) =>
        type == AnnualBudgetPostType.Expense ? expenseKind ?? AnnualBudgetExpenseKind.Variable : null;

    private static int NextSortOrder(
        IEnumerable<AnnualBudgetPost> posts,
        Guid? excludedPostId,
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind) =>
        posts
            .Where(item => item.Id != excludedPostId && item.IsActive && IsInGroup(item, type, expenseKind))
            .Select(item => item.SortOrder)
            .DefaultIfEmpty(-1)
            .Max() + 1;

    private static bool IsInGroup(
        AnnualBudgetPost post,
        AnnualBudgetPostType type,
        AnnualBudgetExpenseKind? expenseKind) =>
        post.Type == type
        && (type != AnnualBudgetPostType.Expense
            || (post.ExpenseKind ?? AnnualBudgetExpenseKind.Variable) == expenseKind);

    private static void ValidateYear(int year)
    {
        if (year is < 1 or > 9998)
        {
            throw new ArgumentOutOfRangeException(nameof(year), "L'année doit être comprise entre 1 et 9998.");
        }
    }
}
