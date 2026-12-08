using System.Net.Http.Json;
using System.Text.Json;
using Konta.Domain.Accounts;
using Konta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Konta.Tests.Integration;

internal sealed class AuthenticatedApiFactory(string databasePath, bool createCommonAccount = true, TimeProvider? clock = null)
    : WebApplicationFactory<Program>
{
    private const string UserName = "integration-admin";
    private const string Password = "Example-Password-123!";
    public Guid AdministratorId { get; private set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Konta:DatabasePath", databasePath);
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Konta:DatabasePath"] = databasePath
            }));
        if (clock is not null)
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
            });
    }

    public new HttpClient CreateClient()
    {
        var client = base.CreateClient();
        using (var scope = Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
            var user = users.FindByNameAsync(UserName).GetAwaiter().GetResult();
            if (user is null)
            {
                user = new KontaUser { UserName = UserName, IsAdministrator = true };
                var result = users.CreateAsync(user, Password).GetAwaiter().GetResult();
                if (!result.Succeeded)
                    throw new InvalidOperationException(string.Join(" ", result.Errors.Select(error => error.Description)));
            }
            AdministratorId = user.Id;
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            foreach (var account in db.Accounts.Where(account => account.OwnerUserId == null))
                account.AssignOwner(user.Id);
            db.SaveChanges();
            if (createCommonAccount)
            {
                if (!db.Accounts.Any(account => account.IsCommon))
                {
                    var common = new Account("Compte de test", "fixture-common", "Banque", AccountKind.Current);
                    common.AssignOwner(user.Id);
                    common.SetCommon(true);
                    db.Accounts.Add(common);
                    db.SaveChanges();
                }
            }
        }

        SetCsrfHeader(client);
        using var login = client.PostAsJsonAsync("/api/session/login",
            new { userName = UserName, password = Password }).GetAwaiter().GetResult();
        login.EnsureSuccessStatusCode();
        SetCsrfHeader(client);
        return client;
    }

    private static void SetCsrfHeader(HttpClient client)
    {
        using var json = JsonDocument.Parse(client.GetStringAsync("/api/session/csrf").GetAwaiter().GetResult());
        client.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        client.DefaultRequestHeaders.Add("X-Konta-CSRF", json.RootElement.GetProperty("token").GetString());
    }
}
