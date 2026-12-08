namespace Konta.Application.Categories;

public sealed class CategoryInUseException(string categoryName, int transactionCount)
    : Exception($"La catégorie \"{categoryName}\" ne peut pas être supprimée car elle est utilisée.")
{
    public int TransactionCount { get; } = transactionCount;
}
