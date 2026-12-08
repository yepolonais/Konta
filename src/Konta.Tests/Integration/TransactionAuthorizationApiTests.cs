using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Konta.Domain.Accounts;
using Konta.Domain.Budgets;
using Konta.Domain.Transactions;
using Konta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class TransactionAuthorizationApiTests
{
    [Fact]
    public async Task Transactions_RequireAuthentication_ByDefault()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var client = environment.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var configuration = JsonDocument.Parse(await client.GetStringAsync("/api/session/configuration"));
        Assert.True(configuration.RootElement.GetProperty("authenticationRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/transactions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/transactions/summary?year=2026")).StatusCode);
    }

    [Fact]
    public async Task Transactions_FilterPrivateAccounts_AndRejectReadOnlyWrites()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var client = await environment.LoginAsync("reader");

        using var transactions = JsonDocument.Parse(await client.GetStringAsync("/api/transactions"));
        var item = Assert.Single(transactions.RootElement.EnumerateArray());
        Assert.Equal(environment.CommonTransactionId, item.GetProperty("id").GetGuid());
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/transactions/summary?year=2026"));
        Assert.Equal(10m, summary.RootElement.GetProperty("expenseTotal").GetDecimal());
        Assert.Equal(0m, summary.RootElement.GetProperty("incomeTotal").GetDecimal());
        using var privateSummary = JsonDocument.Parse(await client.GetStringAsync(
            $"/api/transactions/summary?year=2026&accountId={environment.PrivateAccountId}"));
        Assert.Equal(0, privateSummary.RootElement.GetProperty("transactionCount").GetInt32());

        var body = new { categoryId = (Guid?)null, description = "modifié" };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(
            $"/api/transactions/{environment.CommonTransactionId}/details", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(
            $"/api/transactions/{environment.PrivateTransactionId}/details", body)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Konta-Account", environment.PrivateAccountId.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/transactions")).StatusCode);
    }

    [Fact]
    public async Task Transactions_EnforceCsrfAndUseUpdatedPermissions_OnNextRequest()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var client = await environment.LoginAsync("reader");
        var body = new { categoryId = (Guid?)null, description = "modifié" };
        client.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
            $"/api/transactions/{environment.CommonTransactionId}/details", body)).StatusCode);
        await SetCsrfHeaderAsync(client);
        using (var scope = environment.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var permission = await db.AccountPermissions.SingleAsync();
            permission.SetAccess(AccountAccess.Write);
            await db.SaveChangesAsync();
        }

        var response = await client.PutAsJsonAsync(
            $"/api/transactions/{environment.CommonTransactionId}/details", body);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var transactions = JsonDocument.Parse(await client.GetStringAsync("/api/transactions"));
        Assert.Equal("modifié", Assert.Single(transactions.RootElement.EnumerateArray())
            .GetProperty("budgetDescription").GetString());
    }

    [Fact]
    public async Task UnprotectedEndpoints_AreUnavailable_WhenAuthenticationIsEnabled()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var client = await environment.LoginAsync("reader");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/accounts/legacy-budget")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/accounts/legacy-budget/")).StatusCode);
    }

    [Fact]
    public async Task Budget_RestrictsSelectedAccountAndRejectsReadOnlyWrites()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var reader = await environment.LoginAsync("reader");
        using var owner = await environment.LoginAsync("owner");

        using var commonBudget = JsonDocument.Parse(await reader.GetStringAsync("/api/annual-budgets/2026"));
        Assert.Equal(environment.CommonPostId,
            Assert.Single(commonBudget.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("id").GetGuid());
        var newPost = new { name = "Test", type = "Expense" };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync("/api/annual-budgets/posts", newPost)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync("/api/budget-sections", new { name = "Test", postIds = Array.Empty<Guid>() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/projection")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsJsonAsync(
            $"/api/annual-budgets/posts/{environment.PrivatePostId}", newPost)).StatusCode);

        owner.DefaultRequestHeaders.Add("X-Konta-Account", environment.PrivateAccountId.ToString());
        using var privateBudget = JsonDocument.Parse(await owner.GetStringAsync("/api/annual-budgets/2026"));
        Assert.Equal(environment.PrivatePostId,
            Assert.Single(privateBudget.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsJsonAsync(
            $"/api/annual-budgets/posts/{environment.PrivatePostId}", newPost)).StatusCode);
    }

    [Fact]
    public async Task Budget_RejectsRequestsWithoutAccessibleDefaultAccount()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var reader = await environment.LoginAsync("reader");
        using var owner = await environment.LoginAsync("owner");
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsync(
            $"/api/accounts/{environment.PrivateAccountId}/common", null)).StatusCode);
        using (var scope = environment.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.AnnualBudgetPosts.Add(new AnnualBudgetPost("Non rattaché", AnnualBudgetPostType.Income));
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/annual-budgets/2026")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/budget-sections")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/projection")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/annual-budgets/posts",
            new { name = "Test", type = "Income" })).StatusCode);
    }

    [Fact]
    public async Task Sections_RejectPostsAndSectionsFromAnotherAccount()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var owner = await environment.LoginAsync("owner");
        var privateSection = await owner.PostAsJsonAsync("/api/budget-sections",
            new { name = "Groupe privé", postIds = new[] { environment.PrivatePostId } });
        Assert.Equal(HttpStatusCode.BadRequest, privateSection.StatusCode);

        owner.DefaultRequestHeaders.Add("X-Konta-Account", environment.PrivateAccountId.ToString());
        privateSection = await owner.PostAsJsonAsync("/api/budget-sections",
            new { name = "Groupe privé", postIds = new[] { environment.PrivatePostId } });
        Assert.Equal(HttpStatusCode.Created, privateSection.StatusCode);
        using var body = JsonDocument.Parse(await privateSection.Content.ReadAsStringAsync());
        var sectionId = body.RootElement.GetProperty("id").GetGuid();
        owner.DefaultRequestHeaders.Remove("X-Konta-Account");
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/budget-sections/{sectionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"/api/budget-sections/{sectionId}")).StatusCode);
    }

    [Fact]
    public async Task Import_RejectsReadOnlyAndPrivateAccountMappings()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        await environment.CreateReaderAccountAsync();
        using var reader = await environment.LoginAsync("reader");

        using var preview = await reader.PostAsync("/api/imports/preview", Csv("common-test"));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var previewBody = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, previewBody.RootElement.GetProperty("transactions")[0].GetProperty("accountId").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict,
            (await reader.PostAsync("/api/imports/commit", Csv("common-test"))).StatusCode);

        using var mapping = Csv("reader-test");
        mapping.Add(new StringContent(JsonSerializer.Serialize(new Dictionary<string, Guid>
        {
            ["reader-test"] = environment.PrivateAccountId
        })), "accountMappings");
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PostAsync("/api/imports/preview", mapping)).StatusCode);

        using var review = Csv("reader-test");
        review.Add(new StringContent(JsonSerializer.Serialize(new[]
        {
            new { rowNumber = 2, include = true, accountId = environment.CommonAccountId }
        })), "review");
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PostAsync("/api/imports/commit", review)).StatusCode);
    }

    [Fact]
    public async Task Import_HidesAndRejectsTransferCounterpartsWithoutWriteAccess()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        var readerAccountId = await environment.CreateReaderAccountAsync();
        using (var seedScope = environment.Factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<KontaDbContext>();
            seedDb.Transactions.Add(new Transaction(new DateOnly(2026, 12, 1), "Commun", 50m,
                TransactionType.Income, accountId: environment.CommonAccountId));
            await seedDb.SaveChangesAsync();
        }
        using var reader = await environment.LoginAsync("reader");

        using var preview = await reader.PostAsync("/api/imports/preview", Csv("reader-test"));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var body = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        Assert.Equal(readerAccountId, body.RootElement.GetProperty("transactions")[0].GetProperty("accountId").GetGuid());
        Assert.Empty(body.RootElement.GetProperty("transactions")[0].GetProperty("transferMatchCandidates").EnumerateArray());

        using var forged = Csv("reader-test");
        forged.Add(new StringContent(JsonSerializer.Serialize(new[]
        {
            new { rowNumber = 2, include = true, confirmTransferMatch = true, transferTransactionId = environment.PrivateTransactionId }
        })), "review");
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PostAsync("/api/imports/commit", forged)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await reader.PostAsync("/api/imports/commit", Csv("reader-test"))).StatusCode);

        using var scope = environment.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.Equal(1, await db.Transactions.CountAsync(transaction => transaction.AccountId == readerAccountId));
        Assert.Empty(await db.AccountTransfers.ToListAsync());
    }

    [Fact]
    public async Task Import_AllowsTransferBetweenWritableAccounts()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var owner = await environment.LoginAsync("owner");

        using var preview = await owner.PostAsync("/api/imports/preview", Csv("common-test"));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var body = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        var candidate = Assert.Single(body.RootElement.GetProperty("transactions")[0]
            .GetProperty("transferMatchCandidates").EnumerateArray());
        Assert.Equal(environment.PrivateTransactionId, candidate.GetProperty("transactionId").GetGuid());

        using var review = Csv("common-test");
        review.Add(new StringContent(JsonSerializer.Serialize(new[]
        {
            new { rowNumber = 2, include = true, confirmTransferMatch = true, transferTransactionId = environment.PrivateTransactionId }
        })), "review");
        Assert.Equal(HttpStatusCode.OK, (await owner.PostAsync("/api/imports/commit", review)).StatusCode);
        using var scope = environment.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.Single(await db.AccountTransfers.ToListAsync());
    }

    [Fact]
    public async Task SharedCategoriesAndRules_RequireWriteOnAnyAccount_ForChanges()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var owner = await environment.LoginAsync("owner");
        using var reader = await environment.LoginAsync("reader");
        using var created = await owner.PostAsJsonAsync("/api/categories", new { name = "Partagée" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var category = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = category.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/category-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsJsonAsync("/api/categories", new { name = "Autre" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/category-rules",
            new { name = "Règle", pattern = "TEST", categoryId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsync($"/api/categories/{id}/multi-post", null)).StatusCode);

        var readerAccount = await environment.CreateReaderAccountAsync();
        reader.DefaultRequestHeaders.Add("X-Konta-Account", environment.CommonAccountId.ToString());
        Assert.Equal(HttpStatusCode.Created,
            (await reader.PostAsJsonAsync("/api/categories", new { name = "Autre" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await reader.PostAsJsonAsync("/api/category-rules",
            new { name = "Règle", pattern = "TEST", categoryId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsync($"/api/categories/{id}/multi-post", null)).StatusCode);
        reader.DefaultRequestHeaders.Remove("X-Konta-Account");
        reader.DefaultRequestHeaders.Add("X-Konta-Account", readerAccount.ToString());
        Assert.Equal(HttpStatusCode.NoContent, (await reader.PutAsync($"/api/categories/{id}/multi-post", null)).StatusCode);
        using var privateCategory = JsonDocument.Parse(await reader.GetStringAsync($"/api/categories/{id}"));
        Assert.True(privateCategory.RootElement.GetProperty("isMultiPost").GetBoolean());
        using var commonCategory = JsonDocument.Parse(await owner.GetStringAsync($"/api/categories/{id}"));
        Assert.False(commonCategory.RootElement.GetProperty("isMultiPost").GetBoolean());
    }

    private static MultipartFormDataContent Csv(string accountNumber)
    {
        var csv = "Date transaction;Date comptabilisation;Num Compte;Libellé Compte;Libellé opération;Libellé complet;Catégorie;Sous-Catégorie;Montant;Pointée;\n"
            + $"01/12/2026;01/12/2026;{accountNumber};Compte;ACHAT;ACHAT;;;-50,00;Non\n";
        var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(Encoding.Latin1.GetBytes(csv)), "file", "transactions.csv");
        return content;
    }

    [Fact]
    public async Task Accounts_RestrictReadsAndWrites_AndAssignNewAccountsToCreator()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var client = await environment.LoginAsync("reader");

        using var accounts = JsonDocument.Parse(await client.GetStringAsync("/api/accounts"));
        var commonAccount = Assert.Single(accounts.RootElement.EnumerateArray());
        Assert.False(commonAccount.GetProperty("canWrite").GetBoolean());
        using var commonDetails = JsonDocument.Parse(await client.GetStringAsync($"/api/accounts/{environment.CommonAccountId}"));
        Assert.False(commonDetails.RootElement.GetProperty("canWrite").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/accounts/{environment.PrivateAccountId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/accounts/{environment.PrivateAccountId}/balances")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(
            $"/api/accounts/{environment.CommonAccountId}/balances/reference",
            new { transactionId = environment.CommonTransactionId, balanceAfterTransaction = 100 })).StatusCode);

        var created = await client.PostAsJsonAsync("/api/accounts",
            new { name = "Personnel", bankAccountNumber = "new-test", bankLabel = "Banque", kind = "Current" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.True(createdBody.RootElement.GetProperty("canWrite").GetBoolean());
        var newId = createdBody.RootElement.GetProperty("id").GetGuid();
        using var scope = environment.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        var user = await db.Users.SingleAsync(item => item.UserName == "reader");
        Assert.Equal(user.Id, (await db.Accounts.SingleAsync(account => account.Id == newId)).OwnerUserId);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/accounts/{newId}")).StatusCode);
    }

    [Fact]
    public async Task SetCommon_OnlyAdministratorCanPromoteOwnAccount_AndPermissionsArePreserved()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var reader = await environment.LoginAsync("reader");
        using var owner = await environment.LoginAsync("owner");

        Assert.Equal(HttpStatusCode.NotFound, (await reader.PutAsync(
            $"/api/accounts/{environment.CommonAccountId}/common", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.PutAsync(
            $"/api/accounts/{environment.PrivateAccountId}/common", null)).StatusCode);
        using var readerAccounts = JsonDocument.Parse(await reader.GetStringAsync("/api/accounts"));
        Assert.Equal(environment.CommonAccountId,
            Assert.Single(readerAccounts.RootElement.EnumerateArray()).GetProperty("id").GetGuid());
        using var scope = environment.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.Equal(environment.CommonAccountId, (await db.AccountPermissions.SingleAsync()).AccountId);
    }

    [Fact]
    public async Task AccountAccess_AdminCanManageIndependentPermissions_AndChangesApplyImmediately()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        var otherAccountId = await environment.CreateReaderAccountAsync();
        using var admin = await environment.LoginAsync("owner");
        using var reader = await environment.LoginAsync("reader");
        Guid readerId;
        using (var scope = environment.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            readerId = (await db.Users.SingleAsync(user => user.UserName == "reader")).Id;
        }
        var personalAccess = $"/api/users/{readerId}/accounts/{environment.PrivateAccountId}/access";
        var otherAccess = $"/api/users/{readerId}/accounts/{otherAccountId}/access";
        var body = new { categoryId = (Guid?)null, description = "partagé" };

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/accounts/{otherAccountId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(otherAccess, new { access = "Write" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync(personalAccess, new { access = "Write" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(personalAccess, new { access = 999 })).StatusCode);
        admin.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(personalAccess, new { access = "Read" })).StatusCode);
        await SetCsrfHeaderAsync(admin);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(personalAccess, new { access = "Read" })).StatusCode);
        using var managed = JsonDocument.Parse(await admin.GetStringAsync($"/api/users/{readerId}"));
        var permissions = managed.RootElement.GetProperty("accountPermissions").EnumerateArray().ToArray();
        Assert.Equal(2, permissions.Length);
        Assert.Equal("Read", permissions.Single(item => item.GetProperty("accountId").GetGuid() == environment.PrivateAccountId)
            .GetProperty("access").GetString());
        Assert.DoesNotContain(permissions, item => item.GetProperty("accountId").GetGuid() == otherAccountId);

        using var visible = JsonDocument.Parse(await reader.GetStringAsync($"/api/accounts/{environment.PrivateAccountId}"));
        Assert.False(visible.RootElement.GetProperty("canWrite").GetBoolean());
        reader.DefaultRequestHeaders.Add("X-Konta-Account", environment.PrivateAccountId.ToString());
        using var budget = JsonDocument.Parse(await reader.GetStringAsync("/api/annual-budgets/2026"));
        Assert.Equal(environment.PrivatePostId,
            Assert.Single(budget.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PostAsJsonAsync("/api/annual-budgets/posts",
            new { name = "Test", type = "Expense" })).StatusCode);
        reader.DefaultRequestHeaders.Remove("X-Konta-Account");
        using var transactions = JsonDocument.Parse(await reader.GetStringAsync("/api/transactions"));
        Assert.Contains(transactions.RootElement.EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == environment.PrivateTransactionId);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.PutAsJsonAsync(
            $"/api/transactions/{environment.PrivateTransactionId}/details", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await reader.PostAsync("/api/imports/commit", Csv("private-test"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(personalAccess, new { access = "Write" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await reader.PutAsJsonAsync(
            $"/api/transactions/{environment.PrivateTransactionId}/details", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.PostAsync("/api/imports/commit", Csv("private-test"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(personalAccess, new { access = "None" })).StatusCode);
        reader.DefaultRequestHeaders.Remove("X-Konta-Account");
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"/api/accounts/{environment.PrivateAccountId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.PutAsJsonAsync(
            $"/api/transactions/{environment.PrivateTransactionId}/details", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"/api/accounts/{environment.CommonAccountId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"/api/accounts/{otherAccountId}")).StatusCode);
    }

    [Fact]
    public async Task ImportSettings_ArePrivateToUser_AndRequireCsrfForWrites()
    {
        await using var environment = await TestEnvironment.CreateAsync();
        using var owner = await environment.LoginAsync("owner");
        using var reader = await environment.LoginAsync("reader");
        var saved = await owner.PutAsJsonAsync("/api/import-settings",
            new { bankIdentifier = "private-identifier", bankUrl = "https://bank.example.test/" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        using var readerSettings = JsonDocument.Parse(await reader.GetStringAsync("/api/import-settings"));
        Assert.Equal("", readerSettings.RootElement.GetProperty("bankIdentifier").GetString());
        reader.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.PutAsJsonAsync("/api/import-settings",
            new { bankIdentifier = "other", bankUrl = "https://bank.example.test/" })).StatusCode);
        await SetCsrfHeaderAsync(reader);
        Assert.Equal(HttpStatusCode.OK, (await reader.PutAsJsonAsync("/api/import-settings",
            new { bankIdentifier = "other", bankUrl = "https://bank.example.test/" })).StatusCode);

        using var ownerSettings = JsonDocument.Parse(await owner.GetStringAsync("/api/import-settings"));
        Assert.Equal("private-identifier", ownerSettings.RootElement.GetProperty("bankIdentifier").GetString());
    }

    private static async Task SetCsrfHeaderAsync(HttpClient client)
    {
        using var token = JsonDocument.Parse(await client.GetStringAsync("/api/session/csrf"));
        client.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        client.DefaultRequestHeaders.Add("X-Konta-CSRF", token.RootElement.GetProperty("token").GetString());
    }

    private sealed class TestEnvironment(DirectoryInfo directory, WebApplicationFactory<Program> factory) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> Factory { get; } = factory;
        public Guid PrivateAccountId { get; private set; }
        public Guid CommonAccountId { get; private set; }
        public Guid CommonTransactionId { get; private set; }
        public Guid PrivateTransactionId { get; private set; }
        public Guid CommonPostId { get; private set; }
        public Guid PrivatePostId { get; private set; }

        public static async Task<TestEnvironment> CreateAsync()
        {
            var directory = Directory.CreateTempSubdirectory("konta-auth-api-test-");
            var databasePath = Path.Combine(directory.FullName, "test.db");
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
            {
                webHost.UseSetting("Konta:DatabasePath", databasePath);
                webHost.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Konta:DatabasePath"] = databasePath
                    }));
            });
            var environment = new TestEnvironment(directory, factory);
            using var client = factory.CreateClient();
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
            var owner = new KontaUser { UserName = "owner", IsAdministrator = true };
            var reader = new KontaUser { UserName = "reader" };
            Assert.True((await users.CreateAsync(owner, "Example-Password-123!")).Succeeded);
            Assert.True((await users.CreateAsync(reader, "Example-Password-123!")).Succeeded);
            var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
            common.AssignOwner(owner.Id);
            common.SetCommon(true);
            var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
            personal.AssignOwner(owner.Id);
            var commonTransaction = new Transaction(new DateOnly(2026, 12, 1), "Commun", 10m,
                TransactionType.Expense, accountId: common.Id);
            var privateTransaction = new Transaction(new DateOnly(2026, 12, 1), "Personnel", 50m,
                TransactionType.Income, accountId: personal.Id);
            var commonPost = new AnnualBudgetPost("Commun", AnnualBudgetPostType.Expense, accountId: common.Id);
            var privatePost = new AnnualBudgetPost("Personnel", AnnualBudgetPostType.Expense, accountId: personal.Id);
            db.Accounts.AddRange(common, personal);
            db.AccountPermissions.Add(new AccountPermission(common.Id, reader.Id, AccountAccess.Read));
            db.Transactions.AddRange(commonTransaction, privateTransaction);
            db.AnnualBudgetPosts.AddRange(commonPost, privatePost);
            await db.SaveChangesAsync();
            environment.PrivateAccountId = personal.Id;
            environment.CommonAccountId = common.Id;
            environment.CommonTransactionId = commonTransaction.Id;
            environment.PrivateTransactionId = privateTransaction.Id;
            environment.CommonPostId = commonPost.Id;
            environment.PrivatePostId = privatePost.Id;
            return environment;
        }

        public async Task<Guid> CreateReaderAccountAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            var reader = await db.Users.SingleAsync(user => user.UserName == "reader");
            var account = new Account("Lecteur", "reader-test", "Banque", AccountKind.Current);
            account.AssignOwner(reader.Id);
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            return account.Id;
        }

        public async Task<HttpClient> LoginAsync(string userName)
        {
            var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await SetCsrfHeaderAsync(client);
            var response = await client.PostAsJsonAsync("/api/session/login",
                new { userName, password = "Example-Password-123!" });
            response.EnsureSuccessStatusCode();
            await SetCsrfHeaderAsync(client);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            directory.Delete(recursive: true);
        }
    }
}
