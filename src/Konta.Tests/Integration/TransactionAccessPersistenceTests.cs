using Konta.Application.Budgets;
using Konta.Application.Categories;
using Konta.Application.Transactions;
using Konta.Domain.Accounts;
using Konta.Domain.Transactions;
using Konta.Domain.Transfers;
using Konta.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class TransactionAccessPersistenceTests
{
    [Fact]
    public async Task GetPeriodSummaryAsync_ExcludesPrivateData_WhenOnlyCommonAccountIsAccessible()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var reader = new KontaUser { Id = Guid.NewGuid(), UserName = "reader" };
        var owner = new KontaUser { Id = Guid.NewGuid(), UserName = "owner" };
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        common.SetCommon(true);
        common.AssignOwner(owner.Id);
        var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
        personal.AssignOwner(owner.Id);
        var outgoing = new Transaction(new DateOnly(2026, 12, 1), "Virement", 50m,
            TransactionType.Expense, accountId: common.Id);
        var incoming = new Transaction(new DateOnly(2026, 12, 1), "Virement reçu", 50m,
            TransactionType.Income, accountId: personal.Id);
        db.Users.AddRange(reader, owner);
        db.Accounts.AddRange(common, personal);
        db.AccountPermissions.Add(new AccountPermission(common.Id, reader.Id, AccountAccess.Read));
        db.Transactions.AddRange(outgoing, incoming);
        db.AccountTransfers.Add(new AccountTransfer(outgoing.Id, incoming.Id, 50m));
        await db.SaveChangesAsync();
        var access = new AccountAccessService(db);
        var readable = await access.ListAccessibleAccountIdsAsync(reader.Id, AccountAccess.Read, CancellationToken.None);
        var writable = await access.ListAccessibleAccountIdsAsync(reader.Id, AccountAccess.Write, CancellationToken.None);
        var repository = new TransactionRepository(db, readable, writable);
        var service = new TransactionQueryService(repository, Mock.Of<ICategoryRepository>(), Mock.Of<IAnnualBudgetRepository>());

        var summary = await service.GetPeriodSummaryAsync(2026, 12, null, null, CancellationToken.None);

        Assert.Equal(0m, summary.IncomeTotal);
        Assert.Equal(50m, summary.ExpenseTotal);
        Assert.Equal(outgoing.Id, Assert.Single(Assert.Single(summary.Categories).Transactions).Id);
    }

    [Fact]
    public async Task ListAsync_ReturnsOnlyAccessibleTransactions_AndHidesTransfersToPrivateAccounts()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
        var outgoing = new Transaction(new DateOnly(2026, 12, 1), "Virement", 50m,
            TransactionType.Expense, accountId: common.Id);
        var incoming = new Transaction(new DateOnly(2026, 12, 1), "Virement reçu", 50m,
            TransactionType.Income, accountId: personal.Id);
        db.Accounts.AddRange(common, personal);
        db.Transactions.AddRange(outgoing, incoming);
        db.AccountTransfers.Add(new AccountTransfer(outgoing.Id, incoming.Id, 50m));
        await db.SaveChangesAsync();
        var scoped = new TransactionRepository(db, new HashSet<Guid> { common.Id }, new HashSet<Guid>());

        var visible = await scoped.ListAsync(CancellationToken.None);
        var period = await scoped.ListForPeriodAsync(
            new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1), null, null, CancellationToken.None);
        var privatePeriod = await scoped.ListForPeriodAsync(
            new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1), personal.Id, null, CancellationToken.None);
        var month = await scoped.ListForBudgetMonthAsync(2026, 12, CancellationToken.None);

        Assert.Equal(outgoing.Id, Assert.Single(visible).Id);
        Assert.False(visible[0].IsTransfer);
        Assert.Equal(outgoing.Id, Assert.Single(period).Id);
        Assert.Equal(outgoing.Id, Assert.Single(month).Id);
        Assert.Empty(privatePeriod);

        var both = new TransactionRepository(db,
            new HashSet<Guid> { common.Id, personal.Id }, new HashSet<Guid>());
        Assert.All(await both.ListAsync(CancellationToken.None), item => Assert.True(item.IsTransfer));
    }

    [Fact]
    public async Task GetAndUpdate_DenyReadOnlyAndPrivateTransactions_EvenWithKnownIdentifiers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        var personal = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
        var sharedTransaction = new Transaction(new DateOnly(2026, 12, 1), "Commun", 10m,
            TransactionType.Expense, accountId: common.Id);
        var privateTransaction = new Transaction(new DateOnly(2026, 12, 1), "Personnel", 20m,
            TransactionType.Expense, accountId: personal.Id);
        db.Accounts.AddRange(common, personal);
        db.Transactions.AddRange(sharedTransaction, privateTransaction);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var scoped = new TransactionRepository(db, new HashSet<Guid> { common.Id }, new HashSet<Guid>());

        Assert.Null(await scoped.GetAsync(sharedTransaction.Id, CancellationToken.None));
        Assert.Null(await scoped.GetAsync(privateTransaction.Id, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => scoped.UpdateAsync(sharedTransaction, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => scoped.UpdateAsync(privateTransaction, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => scoped.ListAssignedBudgetPostIdsAsync(personal.Id, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => scoped.GetCategoryBudgetPostIdAsync(Guid.NewGuid(), personal.Id, CancellationToken.None));
    }

    [Fact]
    public async Task GetAndUpdate_AllowWritableAccount_WhenIdentifierIsKnown()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var account = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
        var transaction = new Transaction(new DateOnly(2026, 12, 1), "Test", 10m,
            TransactionType.Expense, accountId: account.Id);
        db.Accounts.Add(account);
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var scope = new HashSet<Guid> { account.Id };
        var scoped = new TransactionRepository(db, scope, scope);

        var writable = await scoped.GetAsync(transaction.Id, CancellationToken.None);
        Assert.NotNull(writable);
        writable.SetBudgetAssignment(null, "Modifié");
        await scoped.UpdateAsync(writable, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.Equal("Modifié", (await db.Transactions.SingleAsync()).BudgetDescription);
    }

    [Fact]
    public async Task ListAsync_ReturnsNoTransactions_WhenUserHasNoAccess()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var account = new Account("Personnel", "private-test", "Banque", AccountKind.Current);
        db.Accounts.Add(account);
        db.Transactions.Add(new Transaction(new DateOnly(2026, 12, 1), "Test", 10m,
            TransactionType.Expense, accountId: account.Id));
        await db.SaveChangesAsync();
        var scoped = new TransactionRepository(db, new HashSet<Guid>(), new HashSet<Guid>());

        Assert.Empty(await scoped.ListAsync(CancellationToken.None));
    }
}
