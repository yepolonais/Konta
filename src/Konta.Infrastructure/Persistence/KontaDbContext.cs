using Konta.Domain.Categories;
using Konta.Domain.Accounts;
using Konta.Domain.Transactions;
using Konta.Domain.Budgets;
using Konta.Domain.Transfers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Konta.Infrastructure.Persistence;

public sealed class KontaDbContext(DbContextOptions<KontaDbContext> options)
    : IdentityDbContext<KontaUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<CategoryRule> CategoryRules => Set<CategoryRule>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountPermission> AccountPermissions => Set<AccountPermission>();
    public DbSet<AnnualBudgetPost> AnnualBudgetPosts => Set<AnnualBudgetPost>();
    public DbSet<MonthlyDisplaySection> MonthlyDisplaySections => Set<MonthlyDisplaySection>();
    public DbSet<MonthlyDisplaySectionPost> MonthlyDisplaySectionPosts => Set<MonthlyDisplaySectionPost>();
    public DbSet<BudgetMonthlyAmount> BudgetMonthlyAmounts => Set<BudgetMonthlyAmount>();
    public DbSet<BudgetPostCategoryMapping> BudgetPostCategoryMappings => Set<BudgetPostCategoryMapping>();
    public DbSet<AccountCategoryBudgetMode> AccountCategoryBudgetModes => Set<AccountCategoryBudgetMode>();
    public DbSet<AccountBalanceReference> AccountBalanceReferences => Set<AccountBalanceReference>();
    public DbSet<AccountTransfer> AccountTransfers => Set<AccountTransfer>();
    internal DbSet<ImportSettingsEntity> ImportSettings => Set<ImportSettingsEntity>();
    internal DbSet<UserImportSettingsEntity> UserImportSettings => Set<UserImportSettingsEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.HasKey(transaction => transaction.Id);
            entity.Property(transaction => transaction.Label).HasMaxLength(500).IsRequired();
            entity.Property(transaction => transaction.Details).HasMaxLength(1000);
            entity.Property(transaction => transaction.BudgetDescription).HasMaxLength(200);
            entity.Property(transaction => transaction.Amount).HasPrecision(18, 2);
            entity.Property(transaction => transaction.Type).HasConversion<string>().HasMaxLength(16);
            entity.Property(transaction => transaction.Source).HasConversion<string>().HasMaxLength(16);
            entity.Property(transaction => transaction.AccountNumber).HasMaxLength(64);
            entity.Property(transaction => transaction.AccountLabel).HasMaxLength(200);
            entity.Property(transaction => transaction.ImportFingerprint).HasMaxLength(64);
            entity.HasIndex(transaction => transaction.Date);
            entity.HasIndex(transaction => transaction.BudgetMonth);
            entity.HasIndex(transaction => new
            {
                transaction.AccountId,
                transaction.ImportFingerprint,
                transaction.ImportOccurrence
            }).IsUnique();
            entity.HasOne(transaction => transaction.Category)
                .WithMany()
                .HasForeignKey(transaction => transaction.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(transaction => transaction.Account)
                .WithMany()
                .HasForeignKey(transaction => transaction.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(transaction => transaction.BudgetPost)
                .WithMany()
                .HasForeignKey(transaction => transaction.BudgetPostId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(account => account.Id);
            entity.Property(account => account.Name).HasMaxLength(100).IsRequired();
            entity.Property(account => account.BankAccountNumber).HasMaxLength(64).IsRequired();
            entity.Property(account => account.BankLabel).HasMaxLength(200).IsRequired();
            entity.Property(account => account.Kind).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(account => account.BankAccountNumber).IsUnique();
            entity.HasIndex(account => account.IsCommon).IsUnique().HasFilter("\"IsCommon\" = 1");
            entity.HasOne<KontaUser>().WithMany().HasForeignKey(account => account.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccountPermission>(entity =>
        {
            entity.HasKey(permission => new { permission.AccountId, permission.UserId });
            entity.Property(permission => permission.Access).HasConversion<string>().HasMaxLength(16);
            entity.HasOne<Account>().WithMany().HasForeignKey(permission => permission.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<KontaUser>().WithMany().HasForeignKey(permission => permission.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_AccountPermissions_Access", "\"Access\" IN ('Read', 'Write')"));
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(category => category.Id);
            entity.Property(category => category.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(category => category.Name).IsUnique();
        });

        modelBuilder.Entity<CategoryRule>(entity =>
        {
            entity.HasKey(rule => rule.Id);
            entity.Property(rule => rule.Name).HasMaxLength(100).IsRequired();
            entity.Property(rule => rule.Pattern).HasMaxLength(200).IsRequired();
            entity.Property(rule => rule.CategoryId).IsRequired();
            entity.Property(rule => rule.OperationType).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(rule => new { rule.Pattern, rule.OperationType })
                .IsUnique()
                .HasFilter("\"IsActive\" = 1");
            entity.HasIndex(rule => rule.Name)
                .IsUnique()
                .HasFilter("\"IsActive\" = 1");
        });

        modelBuilder.Entity<AnnualBudgetPost>(entity =>
        {
            entity.HasKey(post => post.Id);
            entity.HasOne<Account>().WithMany().HasForeignKey(post => post.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(post => post.Name).HasMaxLength(100).IsRequired();
            entity.Property(post => post.Type).HasConversion<string>().HasMaxLength(16);
            entity.Property(post => post.ExpenseKind).HasConversion<string>().HasMaxLength(16);
            entity.Property(post => post.SortOrder).IsRequired();
            entity.HasIndex(post => new { post.AccountId, post.Name }).IsUnique();
            entity.HasMany(post => post.MonthlyAmounts)
                .WithOne()
                .HasForeignKey(amount => amount.AnnualBudgetPostId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BudgetMonthlyAmount>(entity =>
        {
            entity.HasKey(amount => amount.Id);
            entity.Property(amount => amount.Amount).HasPrecision(18, 2);
            entity.HasIndex(amount => new { amount.AnnualBudgetPostId, amount.Year, amount.Month }).IsUnique();
        });

        modelBuilder.Entity<MonthlyDisplaySection>(entity =>
        {
            entity.HasKey(section => section.Id);
            entity.HasOne<Account>().WithMany().HasForeignKey(section => section.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(section => section.Name).HasMaxLength(100).UseCollation("NOCASE").IsRequired();
            entity.HasIndex(section => new { section.AccountId, section.Name }).IsUnique();
            entity.HasMany(section => section.Posts).WithOne()
                .HasForeignKey(post => post.SectionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MonthlyDisplaySectionPost>(entity =>
        {
            entity.HasKey(post => post.PostId);
            entity.HasOne<AnnualBudgetPost>().WithMany()
                .HasForeignKey(post => post.PostId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BudgetPostCategoryMapping>(entity =>
        {
            entity.HasKey(mapping => mapping.Id);
            entity.HasIndex(mapping => new { mapping.AccountId, mapping.CategoryId }).IsUnique();
            entity.HasOne<Account>().WithMany().HasForeignKey(mapping => mapping.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AnnualBudgetPost>().WithMany(post => post.CategoryMappings)
                .HasForeignKey(mapping => mapping.AnnualBudgetPostId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(mapping => mapping.Category).WithMany()
                .HasForeignKey(mapping => mapping.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccountCategoryBudgetMode>(entity =>
        {
            entity.HasKey(mode => new { mode.AccountId, mode.CategoryId });
            entity.HasOne<Account>().WithMany().HasForeignKey(mode => mode.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Category>().WithMany().HasForeignKey(mode => mode.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountBalanceReference>(entity =>
        {
            entity.HasKey(reference => reference.Id);
            entity.Property(reference => reference.BalanceAfterTransaction).HasPrecision(18, 2);
            entity.HasIndex(reference => reference.AccountId).IsUnique();
            entity.HasOne<Account>().WithMany().HasForeignKey(reference => reference.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Transaction>().WithMany().HasForeignKey(reference => reference.TransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccountTransfer>(entity =>
        {
            entity.HasKey(transfer => transfer.Id);
            entity.Property(transfer => transfer.Amount).HasPrecision(18, 2);
            entity.HasIndex(transfer => transfer.SourceTransactionId).IsUnique();
            entity.HasIndex(transfer => transfer.DestinationTransactionId).IsUnique();
            entity.HasOne(transfer => transfer.SourceTransaction).WithMany()
                .HasForeignKey(transfer => transfer.SourceTransactionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(transfer => transfer.DestinationTransaction).WithMany()
                .HasForeignKey(transfer => transfer.DestinationTransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ImportSettingsEntity>(entity =>
        {
            entity.HasKey(settings => settings.Id);
            entity.Property(settings => settings.BankIdentifier).HasMaxLength(100).IsRequired();
            entity.Property(settings => settings.BankUrl).HasMaxLength(2048).IsRequired();
        });

        modelBuilder.Entity<UserImportSettingsEntity>(entity =>
        {
            entity.HasKey(settings => settings.UserId);
            entity.Property(settings => settings.BankIdentifier).HasMaxLength(100).IsRequired();
            entity.Property(settings => settings.BankUrl).HasMaxLength(2048).IsRequired();
            entity.HasOne<KontaUser>().WithOne().HasForeignKey<UserImportSettingsEntity>(settings => settings.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}