using Konta.Application.Authentication;
using Konta.Application.Accounts;
using Konta.Application.Imports;
using Konta.Domain.Accounts;
using Konta.Domain.Budgets;
using Konta.Domain.Transactions;
using Konta.Domain.Transfers;
using Konta.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class IdentityPersistenceTests
{
    [Fact]
    public async Task CreateAsync_AssignsConfirmedPrivateAccounts_WhenInitializingAdministrator()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.SetCommon(true);
            var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
            db.Accounts.AddRange(common, personal);
            await db.SaveChangesAsync();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();

            var result = await bootstrap.CreateAsync(
                "admin", "Example-Password-123!", [personal.Id], CancellationToken.None);

            Assert.True(result.Succeeded);
            var user = Assert.Single(db.Users);
            Assert.True(user.IsAdministrator);
            Assert.Equal(user.Id, personal.OwnerUserId);
            Assert.Equal(user.Id, common.OwnerUserId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_CopiesLegacyImportSettings_ToAdministratorOnly()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var legacy = new ImportSettingsRepository(scope.ServiceProvider.GetRequiredService<KontaDbContext>());
            await legacy.SaveAsync(new ImportSettings("example-identifier", "https://bank.example.test/"),
                CancellationToken.None);
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();

            var result = await bootstrap.CreateAsync(
                "admin", "Example-Password-123!", [], CancellationToken.None);

            Assert.True(result.Succeeded);
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var user = Assert.Single(db.Users);
            var settings = scope.ServiceProvider.GetRequiredService<IUserImportSettingsRepository>();
            Assert.Equal(new ImportSettings("example-identifier", "https://bank.example.test/"),
                await settings.GetAsync(user.Id, CancellationToken.None));
            Assert.Null(await settings.GetAsync(Guid.NewGuid(), CancellationToken.None));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Api_RequiresAuthentication_BeforeAndAfterAdministratorInitialization()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/transactions")).StatusCode);
            using (var scope = factory.Services.CreateScope())
            {
                var legacy = new ImportSettingsRepository(scope.ServiceProvider.GetRequiredService<KontaDbContext>());
                await legacy.SaveAsync(new ImportSettings("before", "https://bank.example.test/"), CancellationToken.None);
            }
            using (var scope = factory.Services.CreateScope())
            {
                var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
                Assert.True((await bootstrap.CreateAsync(
                    "admin", "Example-Password-123!", [], CancellationToken.None)).Succeeded);
            }

            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/transactions")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/api/import-settings", new
            {
                bankIdentifier = "after",
                bankUrl = "https://bank.example.test/"
            })).StatusCode);

            using var restartedFactory = CreateFactory(directory);
            using var restartedClient = restartedFactory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await restartedClient.GetAsync("/api/accounts")).StatusCode);
            using var verification = restartedFactory.Services.CreateScope();
            var db = verification.ServiceProvider.GetRequiredService<KontaDbContext>();
            var user = Assert.Single(db.Users);
            var settings = verification.ServiceProvider.GetRequiredService<IUserImportSettingsRepository>();
            Assert.Equal("before", (await settings.GetAsync(user.Id, CancellationToken.None))?.BankIdentifier);

            using var previewFactory = CreateFactory(directory, authenticationPreview: true);
            using var previewClient = previewFactory.CreateClient();
            using var csrf = JsonDocument.Parse(await previewClient.GetStringAsync("/api/session/csrf"));
            previewClient.DefaultRequestHeaders.Add("X-Konta-CSRF", csrf.RootElement.GetProperty("token").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await previewClient.PostAsJsonAsync("/api/session/login", new
            {
                userName = "admin",
                password = "Example-Password-123!"
            })).StatusCode);
            using var imported = JsonDocument.Parse(await previewClient.GetStringAsync("/api/import-settings"));
            Assert.Equal("before", imported.RootElement.GetProperty("bankIdentifier").GetString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Initialization_PreservesLegacyData_WhenMigratingToAuthenticatedMode()
    {
        var directory = Directory.CreateTempSubdirectory("konta-migration-test-");
        try
        {
            var databasePath = Path.Combine(directory.FullName, "test.db");
            var options = new DbContextOptionsBuilder<KontaDbContext>()
                .UseSqlite($"Data Source={databasePath}").Options;
            var commonId = Guid.NewGuid();
            var personalId = Guid.NewGuid();
            var transactionId = Guid.NewGuid();
            var postId = Guid.NewGuid();
            await using (var oldDb = new KontaDbContext(options))
            {
                await oldDb.GetService<IMigrator>().MigrateAsync("20261201233819_AddAccountCategoryBudgetModes");
                await oldDb.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Accounts (Id, Name, BankAccountNumber, BankLabel, Kind, IsActive, IsCommon)
                    VALUES ({commonId}, {"Commun"}, {"common-test"}, {"Banque"}, {"Current"}, {true}, {true}),
                           ({personalId}, {"Personnel"}, {"private-test"}, {"Banque"}, {"Current"}, {true}, {false})
                    """);
                await oldDb.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO Transactions (Id, Date, BudgetMonth, Label, Amount, Type, Source, AccountId, CreatedAt, UpdatedAt)
                    VALUES ({transactionId}, {"2026-12-01"}, {"2026-12-01"}, {"Exemple"}, {"10.0"}, {"Expense"}, {"Manual"},
                            {commonId}, {"2026-12-01T00:00:00+00:00"}, {"2026-12-01T00:00:00+00:00"})
                    """);
                await oldDb.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO AnnualBudgetPosts (Id, Name, Type, ExpenseKind, SortOrder, IsActive, AccountId)
                    VALUES ({postId}, {"Exemple"}, {"Income"}, NULL, {0}, {true}, NULL)
                    """);
                await oldDb.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO ImportSettings (Id, BankIdentifier, BankUrl)
                    VALUES ({1}, {"example-identifier"}, {"https://bank.example.test/"})
                    """);
            }

            using var factory = CreateFactory(directory, authenticationPreview: true);
            using var client = factory.CreateClient();
            using (var scope = factory.Services.CreateScope())
            {
                var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
                Assert.True((await bootstrap.CreateAsync(
                    "admin", "Example-Password-123!", [personalId], CancellationToken.None)).Succeeded);
            }
            using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/session/csrf"));
            client.DefaultRequestHeaders.Add("X-Konta-CSRF", csrf.RootElement.GetProperty("token").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "admin", password = "Example-Password-123!"
            })).StatusCode);

            using var accounts = JsonDocument.Parse(await client.GetStringAsync("/api/accounts"));
            Assert.Equal(2, accounts.RootElement.GetArrayLength());
            using var transactions = JsonDocument.Parse(await client.GetStringAsync("/api/transactions"));
            Assert.Equal(transactionId, Assert.Single(transactions.RootElement.EnumerateArray()).GetProperty("id").GetGuid());
            using var budget = JsonDocument.Parse(await client.GetStringAsync("/api/annual-budgets/2026"));
            Assert.Equal(postId, Assert.Single(budget.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("id").GetGuid());
            using var settings = JsonDocument.Parse(await client.GetStringAsync("/api/import-settings"));
            Assert.Equal("example-identifier", settings.RootElement.GetProperty("bankIdentifier").GetString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task UserImportSettings_IsolatesValues_WhenDifferentUsersSaveSettings()
    {
        var directory = Directory.CreateTempSubdirectory("konta-settings-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
            var first = new KontaUser { UserName = "first" };
            var second = new KontaUser { UserName = "second" };
            Assert.True((await users.CreateAsync(first, "Example-Password-123!")).Succeeded);
            Assert.True((await users.CreateAsync(second, "Example-Password-123!")).Succeeded);
            var settings = scope.ServiceProvider.GetRequiredService<IUserImportSettingsRepository>();

            await settings.SaveAsync(first.Id, new ImportSettings("first", "https://first.example.test/"),
                CancellationToken.None);
            await settings.SaveAsync(second.Id, new ImportSettings("second", "https://second.example.test/"),
                CancellationToken.None);
            await settings.SaveAsync(first.Id, new ImportSettings("changed", "https://first.example.test/"),
                CancellationToken.None);

            Assert.Equal("changed", (await settings.GetAsync(first.Id, CancellationToken.None))?.BankIdentifier);
            Assert.Equal("second", (await settings.GetAsync(second.Id, CancellationToken.None))?.BankIdentifier);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_RejectsUnconfirmedAccounts_WithoutCreatingUser()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.Add(new Account("Personnel", "private-test", "Banque", AccountKind.Current));
            await db.SaveChangesAsync();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();

            var result = await bootstrap.CreateAsync(
                "admin", "Example-Password-123!", [], CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.Empty(db.Users);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_RejectsUnassignedTransactions_WithoutChangingData()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.SetCommon(true);
            var operation = new Transaction(new DateOnly(2026, 12, 1), "Exemple", 10m, TransactionType.Expense);
            db.Accounts.Add(common);
            db.Transactions.Add(operation);
            await db.SaveChangesAsync();

            var result = await scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>().CreateAsync(
                "admin", "Example-Password-123!", [], CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.Contains(result.Errors, error => error.Contains("opérations"));
            Assert.Empty(db.Users);
            Assert.Null(common.OwnerUserId);
            Assert.Null(operation.AccountId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_AssignsConfirmedTransactions_ToTheCommonAccount()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory, authenticationPreview: true);
            using var client = factory.CreateClient();
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
                var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
                common.SetCommon(true);
                var post = new AnnualBudgetPost("Exemple", AnnualBudgetPostType.Expense, accountId: common.Id);
                var operation = new Transaction(new DateOnly(2026, 12, 1), "Exemple", 10m, TransactionType.Expense);
                operation.SetBudgetAssignment(post.Id, "Détail");
                db.Accounts.Add(common);
                db.AnnualBudgetPosts.Add(post);
                db.Transactions.Add(operation);
                await db.SaveChangesAsync();
                var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
                var ids = await bootstrap.ListUnassignedTransactionIdsAsync(CancellationToken.None);
                Assert.Equal(operation.Id, Assert.Single(ids));

                var result = await bootstrap.CreateAsync("admin", "Example-Password-123!", [],
                    CancellationToken.None, new UnassignedTransactionClaim(common.Id, ids));

                Assert.True(result.Succeeded);
                db.ChangeTracker.Clear();
                var saved = Assert.Single(db.Transactions);
                Assert.Equal(common.Id, saved.AccountId);
                Assert.Equal(post.Id, saved.BudgetPostId);
                Assert.Equal("Détail", saved.BudgetDescription);
            }
            using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/session/csrf"));
            client.DefaultRequestHeaders.Add("X-Konta-CSRF", csrf.RootElement.GetProperty("token").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "admin", password = "Example-Password-123!"
            })).StatusCode);
            using var transactions = JsonDocument.Parse(await client.GetStringAsync("/api/transactions"));
            Assert.Single(transactions.RootElement.EnumerateArray());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_RejectsOutdatedConfirmation_WithoutChangingData()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.SetCommon(true);
            db.Accounts.Add(common);
            db.Transactions.Add(new Transaction(new DateOnly(2026, 12, 1), "Exemple", 10m, TransactionType.Expense));
            await db.SaveChangesAsync();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
            var ids = await bootstrap.ListUnassignedTransactionIdsAsync(CancellationToken.None);
            db.Transactions.Add(new Transaction(new DateOnly(2026, 12, 2), "Autre", 5m, TransactionType.Expense));
            await db.SaveChangesAsync();

            var result = await bootstrap.CreateAsync("admin", "Example-Password-123!", [],
                CancellationToken.None, new UnassignedTransactionClaim(common.Id, ids));

            Assert.False(result.Succeeded);
            Assert.Empty(db.Users);
            Assert.All(db.Transactions, operation => Assert.Null(operation.AccountId));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_PreservesUnassignedTransactions_WhenAccountOrPasswordIsInvalid(bool invalidAccount)
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.SetCommon(true);
            db.Accounts.Add(common);
            db.Transactions.Add(new Transaction(new DateOnly(2026, 12, 1), "Exemple", 10m, TransactionType.Expense));
            await db.SaveChangesAsync();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
            var ids = await bootstrap.ListUnassignedTransactionIdsAsync(CancellationToken.None);

            var result = await bootstrap.CreateAsync("admin", invalidAccount ? "Example-Password-123!" : "short", [],
                CancellationToken.None, new UnassignedTransactionClaim(invalidAccount ? Guid.NewGuid() : common.Id, ids));

            Assert.False(result.Succeeded);
            db.ChangeTracker.Clear();
            Assert.Empty(db.Users);
            Assert.Null(Assert.Single(db.Transactions).AccountId);
            Assert.Null(Assert.Single(db.Accounts).OwnerUserId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_RejectsIncompatibleLinks_WithoutChangingData(bool isTransfer)
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.SetCommon(true);
            var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
            var operation = new Transaction(new DateOnly(2026, 12, 1), "Exemple", 10m, TransactionType.Expense);
            db.Accounts.AddRange(common, personal);
            db.Transactions.Add(operation);
            if (isTransfer)
            {
                var other = new Transaction(new DateOnly(2026, 12, 1), "Autre", 10m,
                    TransactionType.Income, accountId: personal.Id);
                db.Transactions.Add(other);
                db.AccountTransfers.Add(new AccountTransfer(operation.Id, other.Id, 10m));
            }
            else
            {
                var post = new AnnualBudgetPost("Privé", AnnualBudgetPostType.Expense, accountId: personal.Id);
                db.AnnualBudgetPosts.Add(post);
                operation.SetBudgetAssignment(post.Id, null);
            }
            await db.SaveChangesAsync();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
            var ids = await bootstrap.ListUnassignedTransactionIdsAsync(CancellationToken.None);

            var result = await bootstrap.CreateAsync("admin", "Example-Password-123!", [personal.Id],
                CancellationToken.None, new UnassignedTransactionClaim(common.Id, ids));

            Assert.False(result.Succeeded);
            Assert.Empty(db.Users);
            Assert.Null(operation.AccountId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_AllowsUnassignedBudget_WhenCommonAccountWillBeDesignatedLater()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var account = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            var post = new AnnualBudgetPost("Exemple", AnnualBudgetPostType.Income);
            db.Accounts.Add(account);
            db.AnnualBudgetPosts.Add(post);
            await db.SaveChangesAsync();

            var result = await scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>().CreateAsync(
                "admin", "Example-Password-123!", [account.Id], CancellationToken.None);

            Assert.True(result.Succeeded);
            Assert.Null(post.AccountId);
            var user = Assert.Single(db.Users);
            var administration = scope.ServiceProvider.GetRequiredService<ICommonAccountAdministration>();
            Assert.True(await administration.SetCommonAsync(user.Id, account.Id, CancellationToken.None));
            db.ChangeTracker.Clear();
            Assert.Equal(account.Id, Assert.Single(db.AnnualBudgetPosts).AccountId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_RejectsSecondInitialization_WhenUserAlreadyExists()
    {
        var directory = Directory.CreateTempSubdirectory("konta-bootstrap-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var bootstrap = scope.ServiceProvider.GetRequiredService<IAdministratorBootstrap>();
            Assert.True((await bootstrap.CreateAsync(
                "admin", "Example-Password-123!", [], CancellationToken.None)).Succeeded);

            var result = await bootstrap.CreateAsync(
                "other", "Example-Password-123!", [], CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.Single(scope.ServiceProvider.GetRequiredService<KontaDbContext>().Users);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CreateAsync_PersistsHashedPassword_UsingConfiguredIdentityStore()
    {
        var directory = Directory.CreateTempSubdirectory("konta-identity-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
            const string password = "Example-Password-123!";
            var user = new KontaUser { UserName = "example" };

            var result = await users.CreateAsync(user, password);
            var persisted = await users.FindByNameAsync("example");

            Assert.True(result.Succeeded);
            Assert.NotNull(persisted);
            Assert.NotEqual(password, persisted.PasswordHash);
            Assert.True(await users.CheckPasswordAsync(persisted, password));
            Assert.False(await users.CheckPasswordAsync(persisted, "wrong-password"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(DirectoryInfo directory, bool authenticationPreview = false)
    {
        var databasePath = Path.Combine(directory.FullName, "test.db");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseSetting("Konta:DatabasePath", databasePath);
            webHost.UseSetting("Konta:AuthenticationPreview", authenticationPreview.ToString());
            webHost.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Konta:DatabasePath"] = databasePath,
                    ["Konta:AuthenticationPreview"] = authenticationPreview.ToString()
                }));
        });
    }
}
