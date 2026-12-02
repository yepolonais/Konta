using Konta.Domain.Categories;

namespace Konta.Domain.Budgets;

public sealed class BudgetPostCategoryMapping
{
    private BudgetPostCategoryMapping()
    {
    }

    public BudgetPostCategoryMapping(Guid annualBudgetPostId, Guid categoryId, Guid? accountId = null)
    {
        if (accountId == Guid.Empty)
            throw new ArgumentException("Le compte est invalide.", nameof(accountId));
        AnnualBudgetPostId = annualBudgetPostId;
        CategoryId = categoryId;
        AccountId = accountId;
    }

    public Guid Id { get; private set; }
    public Guid AnnualBudgetPostId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Guid? AccountId { get; private set; }
    public Category? Category { get; private set; }

    public void AssignAccount(Guid accountId)
    {
        if (accountId == Guid.Empty || AccountId.HasValue)
            throw new InvalidOperationException("Le rapprochement possède déjà un compte ou le compte est invalide.");
        AccountId = accountId;
    }
}
