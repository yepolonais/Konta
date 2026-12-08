using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Konta.Domain.Accounts;
using Konta.Domain.Budgets;
using Konta.Domain.Categories;
using Konta.Domain.Transactions;
using Konta.Domain.Transfers;
using Konta.Application.Imports;
using Konta.Application.Accounts;
using Konta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class ProjectionApiIntegrationTests
{
    [Fact]
    public async Task GetMonth_RequiresCommonAccount_WhenNoneDesignated()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();

        using var monthly = await client.GetAsync("/api/annual-budgets/2026/months/11");
        using var projection = await client.GetAsync("/api/projection");

        Assert.Equal(HttpStatusCode.Forbidden, monthly.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, projection.StatusCode);
    }

    [Fact]
    public async Task Projection_UsesCommonAccountAndRemainingBudget_WithoutFutureActuals()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var common = new Account("Commun", "100", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "200", "Banque", AccountKind.Current);
        common.AssignOwner(factory.AdministratorId);
        personal.AssignOwner(factory.AdministratorId);
        var income = new AnnualBudgetPost("Alimentation du compte", AnnualBudgetPostType.Income);
        var groceries = new AnnualBudgetPost("Courses", AnnualBudgetPostType.Expense);
        var overrun = new AnnualBudgetPost("Loisirs", AnnualBudgetPostType.Expense);
        income.MonthlyAmounts.Add(new BudgetMonthlyAmount(income.Id, 2026, 11, 1000m));
        groceries.MonthlyAmounts.Add(new BudgetMonthlyAmount(groceries.Id, 2026, 11, 1000m));
        overrun.MonthlyAmounts.Add(new BudgetMonthlyAmount(overrun.Id, 2026, 11, 50m));
        var expense = new Transaction(new DateOnly(2026, 11, 2), "Courses", 800m, TransactionType.Expense, accountId: common.Id);
        expense.SetBudgetAssignment(groceries.Id, null);
        var outgoing = new Transaction(new DateOnly(2026, 11, 10), "Virement", 400m, TransactionType.Expense, accountId: personal.Id);
        var incoming = new Transaction(new DateOnly(2026, 11, 10), "Virement", 400m, TransactionType.Income, accountId: common.Id);
        incoming.SetBudgetAssignment(income.Id, null);
        var extra = new Transaction(new DateOnly(2026, 11, 12), "Loisirs", 70m, TransactionType.Expense, accountId: common.Id);
        extra.SetBudgetAssignment(overrun.Id, null);
        var future = new Transaction(new DateOnly(2026, 11, 20), "Courses futures", 500m, TransactionType.Expense, accountId: common.Id);
        future.SetBudgetAssignment(groceries.Id, null);
        var unrelated = new Transaction(new DateOnly(2026, 11, 5), "Personnel", 300m, TransactionType.Expense, accountId: personal.Id);
        unrelated.SetBudgetAssignment(groceries.Id, null);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(common, personal);
            db.AnnualBudgetPosts.AddRange(income, groceries, overrun);
            db.Transactions.AddRange(expense, outgoing, incoming, extra, future, unrelated);
            db.AccountTransfers.Add(new AccountTransfer(outgoing.Id, incoming.Id, 400m));
            db.AccountBalanceReferences.Add(new AccountBalanceReference(common.Id, incoming.Id, 1000m));
            await db.SaveChangesAsync();
        }

        using var designated = await client.PutAsync($"/api/accounts/{common.Id}/common", null);
        designated.EnsureSuccessStatusCode();
        using var response = await client.GetAsync("/api/projection");
        response.EnsureSuccessStatusCode();
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = payload.RootElement;
        Assert.Equal(930m, root.GetProperty("currentBalance").GetDecimal());
        Assert.Equal(1330m, root.GetProperty("projectedBalance").GetDecimal());
        Assert.Equal(15, root.GetProperty("history").GetArrayLength());
        Assert.Equal(1400m, root.GetProperty("history")[0].GetProperty("balance").GetDecimal());
        Assert.Equal(600m, root.GetProperty("history")[1].GetProperty("balance").GetDecimal());
        var bands = root.GetProperty("bands").EnumerateArray().ToArray();
        Assert.Equal(2, bands.Length);
        Assert.Equal(600m, bands.Single(band => band.GetProperty("name").GetString() == income.Name).GetProperty("amount").GetDecimal());
        Assert.Equal(200m, bands.Single(band => band.GetProperty("name").GetString() == groceries.Name).GetProperty("amount").GetDecimal());

        using var monthly = JsonDocument.Parse(await client.GetStringAsync("/api/annual-budgets/2026/months/11"));
        Assert.Equal(400m, monthly.RootElement.GetProperty("actualIncomeTotal").GetDecimal());
        Assert.Equal(1370m, monthly.RootElement.GetProperty("actualExpenseTotal").GetDecimal());
    }

    [Fact]
    public async Task SetCommon_ReplacesPreviousSelection_AndProjectionRequiresReference()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var first = new Account("Commun", "100", "Banque", AccountKind.Current);
        var second = new Account("Autre", "200", "Banque", AccountKind.Current);
        first.AssignOwner(factory.AdministratorId);
        second.AssignOwner(factory.AdministratorId);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(first, second);
            var unmapped = new AnnualBudgetPost("Non rapproché", AnnualBudgetPostType.Expense);
            unmapped.MonthlyAmounts.Add(new BudgetMonthlyAmount(unmapped.Id, 2026, 11, 100m));
            db.AnnualBudgetPosts.AddRange(unmapped, new AnnualBudgetPost("Sans prévision", AnnualBudgetPostType.Income));
            await db.SaveChangesAsync();
        }

        using var firstResponse = await client.PutAsync($"/api/accounts/{first.Id}/common", null);
        using var secondResponse = await client.PutAsync($"/api/accounts/{second.Id}/common", null);
        firstResponse.EnsureSuccessStatusCode();
        secondResponse.EnsureSuccessStatusCode();
        using var accounts = JsonDocument.Parse(await client.GetStringAsync("/api/accounts"));
        Assert.Equal(second.Id, Assert.Single(accounts.RootElement.EnumerateArray()
            .Where(item => item.GetProperty("isCommon").GetBoolean())).GetProperty("id").GetGuid());
        using var projection = JsonDocument.Parse(await client.GetStringAsync("/api/projection"));
        Assert.Equal(JsonValueKind.Null, projection.RootElement.GetProperty("currentBalance").ValueKind);
        Assert.Equal(JsonValueKind.Null, projection.RootElement.GetProperty("projectedBalance").ValueKind);
        Assert.Equal(0, projection.RootElement.GetProperty("unmappedPostCount").GetInt32());
        Assert.Equal(0, projection.RootElement.GetProperty("unplannedPostCount").GetInt32());
        client.DefaultRequestHeaders.Add("X-Konta-Account", first.Id.ToString());
        using var originalProjection = JsonDocument.Parse(await client.GetStringAsync("/api/projection"));
        Assert.Equal(1, originalProjection.RootElement.GetProperty("unmappedPostCount").GetInt32());
        Assert.Equal(1, originalProjection.RootElement.GetProperty("unplannedPostCount").GetInt32());
    }

    [Fact]
    public async Task Projection_RewindsReference_WhenReferenceIsAfterToday()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var account = new Account("Commun", "100", "Banque", AccountKind.Current);
        account.AssignOwner(factory.AdministratorId);
        var operation = new Transaction(new DateOnly(2026, 11, 20), "Paiement futur", 100m, TransactionType.Expense, accountId: account.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.Add(account);
            db.Transactions.Add(operation);
            db.AccountBalanceReferences.Add(new AccountBalanceReference(account.Id, operation.Id, 900m));
            await db.SaveChangesAsync();
        }
        using var designated = await client.PutAsync($"/api/accounts/{account.Id}/common", null);
        designated.EnsureSuccessStatusCode();

        using var projection = JsonDocument.Parse(await client.GetStringAsync("/api/projection"));
        using var balance = JsonDocument.Parse(await client.GetStringAsync($"/api/accounts/{account.Id}/balances"));

        Assert.Equal(1000m, projection.RootElement.GetProperty("currentBalance").GetDecimal());
        Assert.Equal(1000m, balance.RootElement.GetProperty("actualBalance").GetDecimal());
    }

    [Fact]
    public async Task SetBudgetAssignment_AllowsCommonAccountTransfer_ToIncomePost()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var common = new Account("Commun", "100", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "200", "Banque", AccountKind.Current);
        common.AssignOwner(factory.AdministratorId);
        personal.AssignOwner(factory.AdministratorId);
        var category = new Category("Virements");
        category.EnableMultiPost();
        var post = new AnnualBudgetPost("Apport", AnnualBudgetPostType.Income);
        var outgoing = new Transaction(new DateOnly(2026, 11, 10), "Virement", 100m, TransactionType.Expense, accountId: personal.Id);
        var incoming = new Transaction(new DateOnly(2026, 11, 10), "Virement", 100m, TransactionType.Income, categoryId: category.Id, accountId: common.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(common, personal);
            db.Categories.Add(category);
            db.AnnualBudgetPosts.Add(post);
            db.Transactions.AddRange(outgoing, incoming);
            db.AccountTransfers.Add(new AccountTransfer(outgoing.Id, incoming.Id, 100m));
            await db.SaveChangesAsync();
        }
        using var designated = await client.PutAsync($"/api/accounts/{common.Id}/common", null);
        designated.EnsureSuccessStatusCode();

        using var response = await client.PutAsJsonAsync($"/api/transactions/{incoming.Id}/budget-assignment",
            new { budgetPostId = post.Id });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var month = JsonDocument.Parse(await client.GetStringAsync("/api/annual-budgets/2026/months/11"));
        Assert.Equal(100m, Assert.Single(month.RootElement.GetProperty("posts").EnumerateArray())
            .GetProperty("actualAmount").GetDecimal());
    }

    [Fact]
    public async Task Budgets_IsolatePostsMappingsAndActuals_BySelectedAccount()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var first = factory.CreateClient();
        using var second = factory.CreateClient();
        var common = new Account("Commun", "100", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "200", "Banque", AccountKind.Current);
        common.AssignOwner(factory.AdministratorId);
        personal.AssignOwner(factory.AdministratorId);
        var category = new Category("Courses");
        var firstOperation = new Transaction(new DateOnly(2026, 11, 3), "Courses commun", 30m, TransactionType.Expense, categoryId: category.Id, accountId: common.Id);
        var secondOperation = new Transaction(new DateOnly(2026, 11, 4), "Courses personnel", 12m, TransactionType.Expense, categoryId: category.Id, accountId: personal.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(common, personal);
            db.Categories.Add(category);
            db.Transactions.AddRange(firstOperation, secondOperation);
            await db.SaveChangesAsync();
        }
        first.DefaultRequestHeaders.Add("X-Konta-Account", common.Id.ToString());
        second.DefaultRequestHeaders.Add("X-Konta-Account", personal.Id.ToString());

        using var firstCreated = await first.PostAsJsonAsync("/api/annual-budgets/posts", new { name = "Courses", type = "Expense" });
        using var secondCreated = await second.PostAsJsonAsync("/api/annual-budgets/posts", new { name = "Courses", type = "Expense" });
        firstCreated.EnsureSuccessStatusCode();
        secondCreated.EnsureSuccessStatusCode();
        using var firstPost = JsonDocument.Parse(await firstCreated.Content.ReadAsStringAsync());
        using var secondPost = JsonDocument.Parse(await secondCreated.Content.ReadAsStringAsync());
        var firstId = firstPost.RootElement.GetProperty("id").GetGuid();
        var secondId = secondPost.RootElement.GetProperty("id").GetGuid();
        using var firstMapping = await first.PutAsJsonAsync($"/api/annual-budgets/posts/{firstId}/categories", new { categoryIds = new[] { category.Id } });
        using var secondMapping = await second.PutAsJsonAsync($"/api/annual-budgets/posts/{secondId}/categories", new { categoryIds = new[] { category.Id } });
        firstMapping.EnsureSuccessStatusCode();
        secondMapping.EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var imports = new ImportCommitRepository(scope.ServiceProvider.GetRequiredService<KontaDbContext>(),
                new HashSet<Guid> { common.Id, personal.Id });
            await imports.SaveAsync([
                new ImportedTransaction(1, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), "100", "Commun",
                    "Courses importées", "Courses importées", category.Name, 7m, TransactionType.Expense, false, common.Id, Fingerprint: "first"),
                new ImportedTransaction(2, new DateOnly(2026, 11, 6), new DateOnly(2026, 11, 6), "200", "Personnel",
                    "Courses importées", "Courses importées", category.Name, 9m, TransactionType.Expense, false, personal.Id, Fingerprint: "second")
            ], CancellationToken.None);
        }

        using var firstMonth = JsonDocument.Parse(await first.GetStringAsync("/api/annual-budgets/2026/months/11"));
        using var secondMonth = JsonDocument.Parse(await second.GetStringAsync("/api/annual-budgets/2026/months/11"));
        Assert.Equal(37m, Assert.Single(firstMonth.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("actualAmount").GetDecimal());
        Assert.Equal(21m, Assert.Single(secondMonth.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("actualAmount").GetDecimal());
        using var firstProjection = JsonDocument.Parse(await first.GetStringAsync("/api/projection"));
        using var secondProjection = JsonDocument.Parse(await second.GetStringAsync("/api/projection"));
        Assert.Equal(common.Id, firstProjection.RootElement.GetProperty("accountId").GetGuid());
        Assert.Equal(personal.Id, secondProjection.RootElement.GetProperty("accountId").GetGuid());
        using var firstSection = await first.PostAsJsonAsync("/api/budget-sections", new { name = "Dépenses", postIds = new[] { firstId } });
        using var secondSection = await second.PostAsJsonAsync("/api/budget-sections", new { name = "Dépenses", postIds = new[] { secondId } });
        firstSection.EnsureSuccessStatusCode();
        secondSection.EnsureSuccessStatusCode();
        using var invalidSection = await second.PostAsJsonAsync("/api/budget-sections", new { name = "Autre", postIds = new[] { firstId } });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSection.StatusCode);
        using var wrongAccount = await second.DeleteAsync($"/api/annual-budgets/posts/{firstId}");
        Assert.Equal(HttpStatusCode.NotFound, wrongAccount.StatusCode);
        using var enableMultiPost = await first.PutAsync($"/api/categories/{category.Id}/multi-post", null);
        enableMultiPost.EnsureSuccessStatusCode();
        using var firstCategories = JsonDocument.Parse(await first.GetStringAsync("/api/categories"));
        using var secondCategories = JsonDocument.Parse(await second.GetStringAsync("/api/categories"));
        Assert.True(Assert.Single(firstCategories.RootElement.EnumerateArray()).GetProperty("isMultiPost").GetBoolean());
        Assert.False(Assert.Single(secondCategories.RootElement.EnumerateArray()).GetProperty("isMultiPost").GetBoolean());
        using var secondAfter = JsonDocument.Parse(await second.GetStringAsync("/api/annual-budgets/2026/months/11"));
        Assert.Equal(21m, Assert.Single(secondAfter.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("actualAmount").GetDecimal());
    }

    [Fact]
    public async Task SetBudgetAssignment_RejectsPostFromAnotherAccount()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var first = new Account("Commun", "100", "Banque", AccountKind.Current);
        var second = new Account("Personnel", "200", "Banque", AccountKind.Current);
        first.AssignOwner(factory.AdministratorId);
        second.AssignOwner(factory.AdministratorId);
        var category = new Category("Divers");
        category.EnableMultiPost();
        var foreignPost = new AnnualBudgetPost("Commun", AnnualBudgetPostType.Expense, accountId: first.Id);
        var operation = new Transaction(new DateOnly(2026, 11, 1), "Achat", 10m, TransactionType.Expense, categoryId: category.Id, accountId: second.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(first, second);
            db.Categories.Add(category);
            db.AccountCategoryBudgetModes.Add(new AccountCategoryBudgetMode(second.Id, category.Id));
            db.AnnualBudgetPosts.Add(foreignPost);
            db.Transactions.Add(operation);
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Add("X-Konta-Account", second.Id.ToString());
        using var response = await client.PutAsJsonAsync($"/api/transactions/{operation.Id}/budget-assignment",
            new { budgetPostId = foreignPost.Id });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ClaimLegacyBudget_CopiesPersonalAssignments_AndPreservesOriginalPlan()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var common = new Account("Commun", "100", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "200", "Banque", AccountKind.Current);
        common.AssignOwner(factory.AdministratorId);
        personal.AssignOwner(factory.AdministratorId);
        var category = new Category("Courses");
        var original = new AnnualBudgetPost("Alimentation", AnnualBudgetPostType.Expense);
        original.MonthlyAmounts.Add(new BudgetMonthlyAmount(original.Id, 2026, 11, 500m));
        original.CategoryMappings.Add(new BudgetPostCategoryMapping(original.Id, category.Id));
        var personalOperation = new Transaction(new DateOnly(2026, 11, 4), "Courses", 12m, TransactionType.Expense, categoryId: category.Id, accountId: personal.Id);
        personalOperation.SetBudgetAssignment(original.Id, "Description");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.AddRange(common, personal);
            db.Categories.Add(category);
            db.AnnualBudgetPosts.Add(original);
            db.Transactions.Add(personalOperation);
            await db.SaveChangesAsync();
        }

        using var migrationScope = factory.Services.CreateScope();
        var migration = migrationScope.ServiceProvider.GetRequiredService<ILegacyBudgetMigration>();
        Assert.True(await migration.HasPendingAsync(CancellationToken.None));
        client.DefaultRequestHeaders.Add("X-Konta-Account", common.Id.ToString());
        using var blocked = await client.GetAsync("/api/annual-budgets/2026");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        client.DefaultRequestHeaders.Remove("X-Konta-Account");
        await migration.ClaimAsync(common.Id, CancellationToken.None);
        Assert.False(await migration.HasPendingAsync(CancellationToken.None));
        using var scopeAfter = factory.Services.CreateScope();
        var saved = scopeAfter.ServiceProvider.GetRequiredService<KontaDbContext>();
        var posts = saved.AnnualBudgetPosts.ToArray();
        var shared = Assert.Single(posts, item => item.AccountId == common.Id);
        var copied = Assert.Single(posts, item => item.AccountId == personal.Id);
        Assert.Equal(original.Id, shared.Id);
        Assert.Equal(original.Name, copied.Name);
        Assert.Equal(500m, Assert.Single(saved.BudgetMonthlyAmounts).Amount);
        Assert.Equal(copied.Id, saved.Transactions.Single().BudgetPostId);
        Assert.Equal("Description", saved.Transactions.Single().BudgetDescription);
        Assert.Contains(saved.BudgetPostCategoryMappings, item => item.AccountId == personal.Id && item.AnnualBudgetPostId == copied.Id);
    }

    [Fact]
    public async Task Startup_ClaimsLegacyBudget_WhenCommonAccountExists()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "test.db");
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite($"Data Source={path}").Options;
        var commonId = Guid.NewGuid();
        var personalId = Guid.NewGuid();
        var postId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        await using (var db = new KontaDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync("20261123230713_AddCommonAccount");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Accounts (Id, Name, BankAccountNumber, BankLabel, Kind, IsActive, IsCommon) VALUES ({commonId}, {"Commun"}, {"100"}, {"Banque"}, {"Current"}, {true}, {true})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Accounts (Id, Name, BankAccountNumber, BankLabel, Kind, IsActive, IsCommon) VALUES ({personalId}, {"Personnel"}, {"200"}, {"Banque"}, {"Current"}, {true}, {false})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Categories (Id, Name, IsActive, IsMultiPost) VALUES ({categoryId}, {"Divers"}, {true}, {true})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AnnualBudgetPosts (Id, Name, Type, IsActive, SortOrder) VALUES ({postId}, {"Courses"}, {"Expense"}, {true}, {0})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Transactions (Id, Date, BudgetMonth, Label, Amount, Type, AccountId, CategoryId, BudgetPostId, Source, CreatedAt, UpdatedAt) VALUES ({transactionId}, {"2026-11-04"}, {"2026-11-01"}, {"Courses"}, {"12.00"}, {"Expense"}, {personalId}, {categoryId}, {postId}, {"Manual"}, {"2026-11-04T00:00:00+00:00"}, {"2026-11-04T00:00:00+00:00"})");
        }

        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        using (var migrationScope = factory.Services.CreateScope())
            Assert.False(await migrationScope.ServiceProvider.GetRequiredService<ILegacyBudgetMigration>()
                .HasPendingAsync(CancellationToken.None));
        client.DefaultRequestHeaders.Add("X-Konta-Account", personalId.ToString());
        using var budget = JsonDocument.Parse(await client.GetStringAsync("/api/annual-budgets/2026"));
        var copyId = Assert.Single(budget.RootElement.GetProperty("posts").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.NotEqual(postId, copyId);
        using var categories = JsonDocument.Parse(await client.GetStringAsync("/api/categories"));
        Assert.True(Assert.Single(categories.RootElement.EnumerateArray()).GetProperty("isMultiPost").GetBoolean());
        using var scope = factory.Services.CreateScope();
        var updated = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.Equal(copyId, (await updated.Transactions.SingleAsync()).BudgetPostId);
        Assert.Equal(commonId, (await updated.AnnualBudgetPosts.SingleAsync(post => post.Id == postId)).AccountId);
    }

    [Fact]
    public async Task Startup_UpgradesIntermediateBudgetMigrations_AndPreservesData()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "test.db");
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite($"Data Source={path}").Options;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var postId = Guid.NewGuid();
        var ownedPostId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var ownedCategoryId = Guid.NewGuid();
        var sectionId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        await using (var db = new KontaDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync("20261123230713_AddCommonAccount");
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE "AnnualBudgetPosts" ADD COLUMN "AccountId" TEXT NULL REFERENCES "Accounts" ("Id") ON DELETE RESTRICT;
                CREATE INDEX "IX_AnnualBudgetPosts_AccountId" ON "AnnualBudgetPosts" ("AccountId");
                ALTER TABLE "MonthlyDisplaySections" ADD COLUMN "AccountId" TEXT NULL REFERENCES "Accounts" ("Id") ON DELETE RESTRICT;
                CREATE INDEX "IX_MonthlyDisplaySections_AccountId" ON "MonthlyDisplaySections" ("AccountId");
                INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231301_AddBudgetAccountOwnership', '8.0.31');
                INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231409_AddBudgetAccountOwnership', '8.0.31');
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Accounts (Id, Name, BankAccountNumber, BankLabel, Kind, IsActive, IsCommon) VALUES ({firstId}, {"Un"}, {"100"}, {"Banque"}, {"Current"}, {true}, {false})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Accounts (Id, Name, BankAccountNumber, BankLabel, Kind, IsActive, IsCommon) VALUES ({secondId}, {"Deux"}, {"200"}, {"Banque"}, {"Current"}, {true}, {false})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Categories (Id, Name, IsActive, IsMultiPost) VALUES ({categoryId}, {"Courses"}, {true}, {false})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Categories (Id, Name, IsActive, IsMultiPost) VALUES ({ownedCategoryId}, {"Autre"}, {true}, {false})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AnnualBudgetPosts (Id, Name, Type, IsActive, SortOrder) VALUES ({postId}, {"Ancien"}, {"Expense"}, {true}, {0})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO AnnualBudgetPosts (Id, Name, Type, IsActive, SortOrder, AccountId) VALUES ({ownedPostId}, {"Personnel"}, {"Expense"}, {true}, {0}, {secondId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO BudgetMonthlyAmounts (Id, AnnualBudgetPostId, Year, Month, Amount) VALUES ({Guid.NewGuid()}, {postId}, {2026}, {11}, {"500.00"})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO BudgetPostCategoryMappings (Id, AnnualBudgetPostId, CategoryId) VALUES ({Guid.NewGuid()}, {postId}, {categoryId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO BudgetPostCategoryMappings (Id, AnnualBudgetPostId, CategoryId) VALUES ({Guid.NewGuid()}, {ownedPostId}, {ownedCategoryId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO MonthlyDisplaySections (Id, Name) VALUES ({sectionId}, {"Groupe"})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO MonthlyDisplaySectionPosts (PostId, SectionId) VALUES ({postId}, {sectionId})");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Transactions (Id, Date, BudgetMonth, Label, Amount, Type, AccountId, CategoryId, BudgetPostId, Source, CreatedAt, UpdatedAt) VALUES ({transactionId}, {"2026-11-04"}, {"2026-11-01"}, {"Achat"}, {"12.00"}, {"Expense"}, {firstId}, {categoryId}, {postId}, {"Manual"}, {"2026-11-04T00:00:00+00:00"}, {"2026-11-04T00:00:00+00:00"})");
        }

        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        using (var migrationScope = factory.Services.CreateScope())
        {
            var migration = migrationScope.ServiceProvider.GetRequiredService<ILegacyBudgetMigration>();
            Assert.True(await migration.HasPendingAsync(CancellationToken.None));
            await migration.ClaimAsync(firstId, CancellationToken.None);
        }

        using var scope = factory.Services.CreateScope();
        var saved = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.Equal(firstId, (await saved.AnnualBudgetPosts.SingleAsync(post => post.Id == postId)).AccountId);
        Assert.Equal(secondId, (await saved.AnnualBudgetPosts.SingleAsync(post => post.Id == ownedPostId)).AccountId);
        Assert.Equal(firstId, (await saved.BudgetPostCategoryMappings.SingleAsync(item => item.CategoryId == categoryId)).AccountId);
        Assert.Equal(secondId, (await saved.BudgetPostCategoryMappings.SingleAsync(item => item.CategoryId == ownedCategoryId)).AccountId);
        Assert.Equal(firstId, (await saved.MonthlyDisplaySections.SingleAsync()).AccountId);
        Assert.Equal(postId, (await saved.MonthlyDisplaySectionPosts.SingleAsync()).PostId);
        Assert.Equal(500m, (await saved.BudgetMonthlyAmounts.SingleAsync()).Amount);
        Assert.Equal(postId, (await saved.Transactions.SingleAsync()).BudgetPostId);
        Assert.Contains("20261201231905_AddBudgetAccountOwnership", await saved.Database.GetAppliedMigrationsAsync());
        Assert.False(await IntermediateBudgetMigrationRepair.ApplyAsync(saved, CancellationToken.None));
        Assert.Equal(0, await saved.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM pragma_foreign_key_check").SingleAsync());
    }

    [Fact]
    public async Task IntermediateMigrationRepair_RejectsUnexpectedSchema_WithoutChangingIt()
    {
        using var directory = new TemporaryDirectory();
        var options = new DbContextOptionsBuilder<KontaDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory.Path, "test.db")}").Options;
        await using var db = new KontaDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync("20261123230713_AddCommonAccount");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231301_AddBudgetAccountOwnership', '8.0.31');
            INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231409_AddBudgetAccountOwnership', '8.0.31');
            """);

        await Assert.ThrowsAsync<InvalidOperationException>(() => IntermediateBudgetMigrationRepair.ApplyAsync(db, CancellationToken.None));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS \"Value\" FROM pragma_table_info('BudgetPostCategoryMappings') WHERE name = 'AccountId'").SingleAsync());
        Assert.DoesNotContain("20261201231905_AddBudgetAccountOwnership", await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task IntermediateMigrationRepair_RollsBack_WhenSchemaUpdateFails()
    {
        using var directory = new TemporaryDirectory();
        var options = new DbContextOptionsBuilder<KontaDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory.Path, "test.db")}").Options;
        await using var db = new KontaDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync("20261123230713_AddCommonAccount");
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "AnnualBudgetPosts" ADD COLUMN "AccountId" TEXT NULL REFERENCES "Accounts" ("Id") ON DELETE RESTRICT;
            ALTER TABLE "MonthlyDisplaySections" ADD COLUMN "AccountId" TEXT NULL REFERENCES "Accounts" ("Id") ON DELETE RESTRICT;
            DROP INDEX "IX_BudgetPostCategoryMappings_CategoryId";
            INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231301_AddBudgetAccountOwnership', '8.0.31');
            INSERT INTO "__EFMigrationsHistory" VALUES ('20261201231409_AddBudgetAccountOwnership', '8.0.31');
            """);

        await Assert.ThrowsAsync<SqliteException>(() => IntermediateBudgetMigrationRepair.ApplyAsync(db, CancellationToken.None));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS \"Value\" FROM pragma_table_info('BudgetPostCategoryMappings') WHERE name = 'AccountId'").SingleAsync());
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS \"Value\" FROM pragma_index_list('MonthlyDisplaySections') WHERE name = 'IX_MonthlyDisplaySections_Name'").SingleAsync());
        Assert.DoesNotContain("20261201231905_AddBudgetAccountOwnership", await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task SetCommon_DoesNotChangeAccount_WhenLegacyBudgetCannotBeClaimed()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory);
        using var client = factory.CreateClient();
        var account = new Account("Compte", "100", "Banque", AccountKind.Current);
        account.AssignOwner(factory.AdministratorId);
        var existing = new AnnualBudgetPost("Existant", AnnualBudgetPostType.Expense, accountId: account.Id);
        var legacy = new AnnualBudgetPost("Ancien", AnnualBudgetPostType.Expense);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
            db.Accounts.Add(account);
            db.AnnualBudgetPosts.AddRange(existing, legacy);
            await db.SaveChangesAsync();
        }

        using var response = await client.PutAsync($"/api/accounts/{account.Id}/common", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var checkScope = factory.Services.CreateScope();
        var saved = checkScope.ServiceProvider.GetRequiredService<KontaDbContext>();
        Assert.False((await saved.Accounts.SingleAsync()).IsCommon);
        Assert.Null((await saved.AnnualBudgetPosts.SingleAsync(post => post.Id == legacy.Id)).AccountId);
    }

    private static AuthenticatedApiFactory CreateFactory(TemporaryDirectory directory) =>
        new(Path.Combine(directory.Path, "test.db"), createCommonAccount: false, new FixedTimeProvider());

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("konta-projection-test-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(recursive: true);
    }
}
