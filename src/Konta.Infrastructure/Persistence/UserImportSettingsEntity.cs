namespace Konta.Infrastructure.Persistence;

internal sealed class UserImportSettingsEntity
{
    public Guid UserId { get; set; }
    public string BankIdentifier { get; set; } = "";
    public string BankUrl { get; set; } = "";
}
