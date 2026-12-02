using Konta.Application.Categories;
using Konta.Application.CategoryRules;
using Konta.Application.Imports;
using Konta.Application.Accounts;
using Konta.Application.Transactions;
using Konta.Application.Budgets;
using Konta.Infrastructure.Imports;
using Konta.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Konta.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddKontaInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var databasePath = SqliteDatabasePath.Get(configuration);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        services.AddDbContext<KontaDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
        services.AddScoped<BudgetAccountContext>();
        services.AddScoped<ILegacyBudgetMigration, LegacyBudgetMigration>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ICategoryRuleRepository, CategoryRuleRepository>();
        services.AddScoped<IImportCommitRepository, ImportCommitRepository>();
        services.AddScoped<IAnnualBudgetRepository, AnnualBudgetRepository>();
        services.AddScoped<IMonthlyDisplaySectionRepository, MonthlyDisplaySectionRepository>();
        services.AddScoped<IImportSettingsRepository, ImportSettingsRepository>();
        services.AddSingleton<ITransactionCsvParser, SocieteGeneraleCsvParser>();
        return services;
    }
}