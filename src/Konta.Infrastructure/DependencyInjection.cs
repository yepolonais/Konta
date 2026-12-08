using Konta.Application.Categories;
using Konta.Application.CategoryRules;
using Konta.Application.Imports;
using Konta.Application.Accounts;
using Konta.Application.Transactions;
using Konta.Application.Budgets;
using Konta.Application.Authentication;
using Konta.Infrastructure.Imports;
using Konta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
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
        services.AddIdentityCore<KontaUser>(options =>
        {
            options.Password.RequiredLength = 12;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.AllowedForNewUsers = true;
        }).AddEntityFrameworkStores<KontaDbContext>().AddSignInManager();
        services.AddScoped<IAdministratorBootstrap, AdministratorBootstrap>();
        services.AddScoped<IAccountAccessService, AccountAccessService>();
        services.AddScoped<RequestAccountAccess>();
        services.AddScoped<ICommonAccountAdministration, CommonAccountAdministration>();
        services.AddScoped<IUserSessionService, UserSessionService>();
        services.AddScoped<IUserAdministrationService, UserAdministrationService>();
        services.AddScoped<BudgetAccountContext>();
        services.AddScoped<ILegacyBudgetMigration, LegacyBudgetMigration>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ICategoryRuleRepository, CategoryRuleRepository>();
        services.AddScoped<IAnnualBudgetRepository, AnnualBudgetRepository>();
        services.AddScoped<IMonthlyDisplaySectionRepository, MonthlyDisplaySectionRepository>();
        services.AddScoped<IUserImportSettingsRepository, UserImportSettingsRepository>();
        services.AddSingleton<ITransactionCsvParser, SocieteGeneraleCsvParser>();
        return services;
    }
}