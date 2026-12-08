using System.Text;
using Konta.Application.Accounts;
using Konta.Application.Authentication;

namespace Konta.Api;

internal static class AdministratorInitialization
{
    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.Error.WriteLine("L'initialisation nécessite un terminal interactif.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var accounts = await scope.ServiceProvider.GetRequiredService<IAccountRepository>().ListAsync(cancellationToken);
        var privateAccounts = accounts.Where(account => !account.IsCommon && account.OwnerUserId is null).ToArray();
        Console.WriteLine("Initialisation de l'administrateur de Konta.");
        Console.WriteLine("Ces comptes privés existants seront attribués à l'administrateur :");
        foreach (var account in privateAccounts)
        {
            var safeName = new string(account.Name.Where(character => !char.IsControl(character)).ToArray());
            Console.WriteLine($"- {safeName} ({account.Id})");
        }
        if (privateAccounts.Length == 0) Console.WriteLine("- Aucun");
        Console.Write("Confirmer cette attribution en saisissant « oui » : ");
        if (!string.Equals(Console.ReadLine()?.Trim(), "oui", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Initialisation annulée.");
            return 1;
        }

        var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
        var unassigned = await bootstrap.ListUnassignedTransactionIdsAsync(cancellationToken);
        UnassignedTransactionClaim? transactionClaim = null;
        if (unassigned.Count > 0)
        {
            var common = accounts.SingleOrDefault(account => account.IsCommon && account.IsActive);
            if (common is null)
            {
                Console.Error.WriteLine("Des opérations n'ont pas de compte et aucun compte commun actif n'est défini. Leur attribution doit être résolue avant l'initialisation.");
                return 1;
            }

            var safeName = new string(common.Name.Where(character => !char.IsControl(character)).ToArray());
            Console.WriteLine($"{unassigned.Count} opération(s) n'ont pas de compte.");
            Console.WriteLine($"Elles seront toutes rattachées au compte commun « {safeName} » ({common.Id}).");
            Console.Write("Confirmer que toutes ces opérations appartiennent à ce compte en saisissant « oui » : ");
            if (!string.Equals(Console.ReadLine()?.Trim(), "oui", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Initialisation annulée ; aucune opération n'a été modifiée.");
                return 1;
            }
            transactionClaim = new UnassignedTransactionClaim(common.Id, unassigned);
        }

        Console.Write("Identifiant administrateur : ");
        var userName = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(userName))
        {
            Console.Error.WriteLine("L'identifiant est obligatoire.");
            return 1;
        }

        Console.Write("Mot de passe (12 caractères minimum) : ");
        var password = ReadPassword();
        Console.Write("Confirmer le mot de passe : ");
        var confirmation = ReadPassword();
        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Les mots de passe ne correspondent pas.");
            return 1;
        }

        var result = await bootstrap.CreateAsync(
            userName, password, privateAccounts.Select(account => account.Id).ToArray(), cancellationToken, transactionClaim);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) Console.Error.WriteLine(error);
            return 1;
        }

        Console.WriteLine("Administrateur créé et comptes privés attribués.");
        return 0;
    }

    private static string ReadPassword()
    {
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && password.Length > 0) password.Length--;
            else if (!char.IsControl(key.KeyChar) && password.Length < 1024) password.Append(key.KeyChar);
        }

        Console.WriteLine();
        return password.ToString();
    }
}
