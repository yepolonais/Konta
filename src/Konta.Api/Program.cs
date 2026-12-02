using Konta.Application.Categories;
using Konta.Application.CategoryRules;
using Konta.Application.Imports;
using Konta.Application.Transactions;
using Konta.Application.Accounts;
using Konta.Application.Budgets;
using Konta.Infrastructure;
using Konta.Infrastructure.Persistence;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi;

const long maximumUploadBytes = 10 * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = maximumUploadBytes);
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSwaggerGen();
builder.Services.AddKontaInfrastructure(builder.Configuration);
builder.Services.AddScoped<IImportPreviewService, ImportPreviewService>();
builder.Services.AddScoped<ITransactionQueryService, TransactionQueryService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IAccountBalanceService, AccountBalanceService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IMonthlyProjectionService, MonthlyProjectionService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ICategoryRuleService, CategoryRuleService>();
builder.Services.AddScoped<IAnnualBudgetService, AnnualBudgetService>();
builder.Services.AddScoped<IMonthlyDisplaySectionService, MonthlyDisplaySectionService>();
builder.Services.AddScoped<IImportSettingsService, ImportSettingsService>();

var app = builder.Build();
var frontendPath = app.Environment.IsDevelopment()
    ? Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "../../frontend"))
    : Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var frontendProvider = new PhysicalFileProvider(frontendPath);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = frontendProvider });
app.UseStaticFiles(new StaticFileOptions { FileProvider = frontendProvider });

if (app.Environment.IsDevelopment())
{
    app.UseSwagger(options => options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1);
    app.UseSwaggerUI();
}

app.UseExceptionHandler();
app.UseStatusCodePages();

await using (var scope = app.Services.CreateAsyncScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
    if (await IntermediateBudgetMigrationRepair.ApplyAsync(dbContext, CancellationToken.None))
        app.Logger.LogInformation("Les migrations budgétaires intermédiaires ont été mises à niveau.");
    await dbContext.Database.MigrateAsync();
    var common = await scope.ServiceProvider.GetRequiredService<IAccountRepository>().GetCommonAsync(CancellationToken.None);
    if (common is not null)
        await scope.ServiceProvider.GetRequiredService<ILegacyBudgetMigration>().ClaimAsync(common.Id, CancellationToken.None);
}

app.Use(async (httpContext, next) =>
{
    var accounts = httpContext.RequestServices.GetRequiredService<IAccountRepository>();
    var context = httpContext.RequestServices.GetRequiredService<BudgetAccountContext>();
    var header = httpContext.Request.Headers["X-Konta-Account"];
    if (header.Count > 0)
    {
        if (header.Count != 1 || !Guid.TryParse(header[0], out var accountId)
            || await accounts.GetAsync(accountId, httpContext.RequestAborted) is not { IsActive: true })
        {
            await Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Compte invalide", detail: "Le compte sélectionné n'existe pas ou est désactivé.")
                .ExecuteAsync(httpContext);
            return;
        }
        context.AccountId = accountId;
        var path = httpContext.Request.Path;
        if ((path.StartsWithSegments("/api/annual-budgets")
                || path.StartsWithSegments("/api/budget-sections")
                || path.StartsWithSegments("/api/monthly-display-sections")
                || path.StartsWithSegments("/api/categories/orphans")
                || (path.StartsWithSegments("/api/categories") && path.Value?.EndsWith("/multi-post", StringComparison.OrdinalIgnoreCase) == true)
                || path.StartsWithSegments("/api/projection"))
            && await httpContext.RequestServices.GetRequiredService<ILegacyBudgetMigration>()
                .HasPendingAsync(httpContext.RequestAborted))
        {
            await Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Budget à rattacher",
                detail: "Rattachez d'abord le budget existant à un compte.")
                .ExecuteAsync(httpContext);
            return;
        }
    }
    else
    {
        context.AccountId = (await accounts.GetCommonAsync(httpContext.RequestAborted))?.Id;
    }
    await next();
});

app.MapControllers();

app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = frontendProvider });

await app.RunAsync();

public partial class Program { }
