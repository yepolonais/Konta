using Konta.Application.Accounts;
using Konta.Application.Authentication;
using Konta.Domain.Accounts;
using Konta.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class AccountPermissionPersistenceTests
{
    [Fact]
    public async Task SetCommonAsync_PreservesPermissionsAndOwnership_WhenAdministratorChangesCommonAccount()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var admin = new KontaUser { Id = Guid.NewGuid(), UserName = "admin", IsAdministrator = true };
        var other = new KontaUser { Id = Guid.NewGuid(), UserName = "other" };
        var old = new Account("Ancien", "old-test", "Banque", AccountKind.Current);
        old.AssignOwner(admin.Id);
        old.SetCommon(true);
        var next = new Account("Nouveau", "new-test", "Banque", AccountKind.Current);
        next.AssignOwner(admin.Id);
        db.Users.AddRange(admin, other);
        db.Accounts.AddRange(old, next);
        db.AccountPermissions.AddRange(
            new AccountPermission(old.Id, other.Id, AccountAccess.Write),
            new AccountPermission(next.Id, other.Id, AccountAccess.Read));
        await db.SaveChangesAsync();
        ICommonAccountAdministration service = new CommonAccountAdministration(db, new LegacyBudgetMigration(db));

        var changed = await service.SetCommonAsync(admin.Id, next.Id, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.True(changed);
        var accounts = await db.Accounts.ToListAsync();
        Assert.False(accounts.Single(account => account.Id == old.Id).IsCommon);
        Assert.Equal(admin.Id, accounts.Single(account => account.Id == old.Id).OwnerUserId);
        Assert.True(accounts.Single(account => account.Id == next.Id).IsCommon);
        var permissions = await db.AccountPermissions.ToListAsync();
        Assert.Equal(AccountAccess.Write, permissions.Single(item => item.AccountId == old.Id).Access);
        Assert.Equal(AccountAccess.Read, permissions.Single(item => item.AccountId == next.Id).Access);
    }

    [Fact]
    public async Task SetCommonAsync_RejectsOtherUsersAccount_WithoutChangingPermissions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var admin = new KontaUser { Id = Guid.NewGuid(), UserName = "admin", IsAdministrator = true };
        var other = new KontaUser { Id = Guid.NewGuid(), UserName = "other" };
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        common.AssignOwner(admin.Id);
        common.SetCommon(true);
        var personal = new Account("Personnel", "other-test", "Banque", AccountKind.Current);
        personal.AssignOwner(other.Id);
        db.Users.AddRange(admin, other);
        db.Accounts.AddRange(common, personal);
        db.AccountPermissions.Add(new AccountPermission(common.Id, other.Id, AccountAccess.Read));
        await db.SaveChangesAsync();
        ICommonAccountAdministration service = new CommonAccountAdministration(db, new LegacyBudgetMigration(db));

        var changed = await service.SetCommonAsync(admin.Id, personal.Id, CancellationToken.None);

        Assert.False(changed);
        Assert.True((await db.Accounts.SingleAsync(account => account.Id == common.Id)).IsCommon);
        Assert.Single(await db.AccountPermissions.ToListAsync());
    }

    [Fact]
    public async Task SetCommonAsync_PreservesPermissions_WhenAccountIsAlreadyCommon()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var admin = new KontaUser { Id = Guid.NewGuid(), UserName = "admin", IsAdministrator = true };
        var other = new KontaUser { Id = Guid.NewGuid(), UserName = "other" };
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        common.AssignOwner(admin.Id);
        common.SetCommon(true);
        db.Users.AddRange(admin, other);
        db.Accounts.Add(common);
        db.AccountPermissions.Add(new AccountPermission(common.Id, other.Id, AccountAccess.Read));
        await db.SaveChangesAsync();
        ICommonAccountAdministration service = new CommonAccountAdministration(db, new LegacyBudgetMigration(db));

        var changed = await service.SetCommonAsync(admin.Id, common.Id, CancellationToken.None);

        Assert.True(changed);
        Assert.Single(await db.AccountPermissions.ToListAsync());
    }

    [Fact]
    public async Task ListAccessibleAccountIdsAsync_CombinesOwnershipAndCommonReadPermission()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var user = new KontaUser { Id = Guid.NewGuid(), UserName = "reader" };
        var other = new KontaUser { Id = Guid.NewGuid(), UserName = "other" };
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        common.AssignOwner(other.Id);
        common.SetCommon(true);
        var own = new Account("Personnel", "own-test", "Banque", AccountKind.Current);
        own.AssignOwner(user.Id);
        var privateAccount = new Account("Autre", "other-test", "Banque", AccountKind.Current);
        privateAccount.AssignOwner(other.Id);
        db.Users.AddRange(user, other);
        db.Accounts.AddRange(common, own, privateAccount);
        db.AccountPermissions.Add(new AccountPermission(common.Id, user.Id, AccountAccess.Read));
        await db.SaveChangesAsync();
        IAccountAccessService service = new AccountAccessService(db);

        var readable = await service.ListAccessibleAccountIdsAsync(user.Id, AccountAccess.Read, CancellationToken.None);
        var writable = await service.ListAccessibleAccountIdsAsync(user.Id, AccountAccess.Write, CancellationToken.None);

        Assert.True(readable.SetEquals([common.Id, own.Id]));
        Assert.True(writable.SetEquals([own.Id]));
    }

    [Fact]
    public async Task ListAccessibleAccountIdsAsync_ExcludesOtherUsersPrivateAccounts_ForAdministrator()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var admin = new KontaUser { Id = Guid.NewGuid(), UserName = "admin", IsAdministrator = true };
        var other = new KontaUser { Id = Guid.NewGuid(), UserName = "other" };
        var common = new Account("Commun", "common-test", "Banque", AccountKind.Current);
        common.AssignOwner(admin.Id);
        common.SetCommon(true);
        var privateAccount = new Account("Autre", "other-test", "Banque", AccountKind.Current);
        privateAccount.AssignOwner(other.Id);
        db.Users.AddRange(admin, other);
        db.Accounts.AddRange(common, privateAccount);
        await db.SaveChangesAsync();
        IAccountAccessService service = new AccountAccessService(db);

        var writable = await service.ListAccessibleAccountIdsAsync(admin.Id, AccountAccess.Write, CancellationToken.None);

        Assert.True(writable.SetEquals([common.Id]));
    }

    [Fact]
    public async Task Migrate_PreservesExistingAccountsAndBudgets_WhenAddingIdentityAndPermissions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261201233819_AddAccountCategoryBudgetModes");

        var accountId = Guid.NewGuid();
        var postId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Accounts" ("Id", "Name", "BankAccountNumber", "BankLabel", "Kind", "IsActive", "IsCommon")
            VALUES ({accountId}, 'Commun', 'account-test', 'Banque test', 'Current', 1, 1)
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AnnualBudgetPosts" ("Id", "AccountId", "Name", "Type", "ExpenseKind", "SortOrder", "IsActive")
            VALUES ({postId}, {accountId}, 'Loyer', 'Expense', 'Fixed', 0, 1)
            """);

        await migrator.MigrateAsync();

        var account = await db.Accounts.SingleAsync();
        var post = await db.AnnualBudgetPosts.SingleAsync();
        Assert.Equal(accountId, account.Id);
        Assert.True(account.IsCommon);
        Assert.Null(account.OwnerUserId);
        Assert.Equal(accountId, post.AccountId);
        Assert.Equal("Loyer", post.Name);
    }

    [Fact]
    public async Task Save_PersistsOwnerAndPermission_WhenUserAndAccountExist()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KontaDbContext>().UseSqlite(connection).Options;
        await using var db = new KontaDbContext(options);
        await db.Database.MigrateAsync();
        var user = new KontaUser { Id = Guid.NewGuid(), UserName = "owner" };
        var account = new Account("Test", "account-test", "Banque test", AccountKind.Current);
        account.AssignOwner(user.Id);
        db.Users.Add(user);
        db.Accounts.Add(account);
        db.AccountPermissions.Add(new AccountPermission(account.Id, user.Id, AccountAccess.Read));

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(user.Id, (await db.Accounts.SingleAsync()).OwnerUserId);
        Assert.Equal(AccountAccess.Read, (await db.AccountPermissions.SingleAsync()).Access);
    }
}
