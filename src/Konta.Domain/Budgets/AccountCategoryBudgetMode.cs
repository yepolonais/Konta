namespace Konta.Domain.Budgets;

public sealed class AccountCategoryBudgetMode
{
    private AccountCategoryBudgetMode() { }

    public AccountCategoryBudgetMode(Guid accountId, Guid categoryId)
    {
        if (accountId == Guid.Empty || categoryId == Guid.Empty)
            throw new ArgumentException("Le compte et la catégorie sont requis.");
        AccountId = accountId;
        CategoryId = categoryId;
    }

    public Guid AccountId { get; private set; }
    public Guid CategoryId { get; private set; }
}
