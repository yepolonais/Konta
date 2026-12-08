using Konta.Application.Categories;
using Konta.Application.CategoryRules;
using Konta.Application.Imports;
using Konta.Application.Transactions;
using Konta.Application.Accounts;
using Konta.Application.Budgets;
using Konta.Application.Authentication;
using Konta.Api;
using Konta.Domain.Accounts;
using Konta.Infrastructure;
using Konta.Infrastructure.Persistence;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi;
using System.Threading.RateLimiting;

const long maximumUploadBytes = 10 * 1024 * 1024;

var initializeAdministrator = args.Contains("--initialize-admin", StringComparer.Ordinal);
if (initializeAdministrator && (Console.IsInputRedirected || Console.IsOutputRedirected))
{
    Console.Error.WriteLine("L'initialisation nécessite un terminal interactif.");
    Environment.ExitCode = 1;
    return;
}

var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--initialize-admin").ToArray());
builder.Services.AddSingleton(new Konta.Api.Controllers.SessionConfiguration(true));
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = maximumUploadBytes);
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddControllersWithViews()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSwaggerGen();
builder.Services.AddKontaInfrastructure(builder.Configuration);
builder.Services.AddScoped<ITransactionRepository>(services =>
{
    var access = services.GetRequiredService<RequestAccountAccess>();
    return new TransactionRepository(
        services.GetRequiredService<KontaDbContext>(), access.Readable, access.Writable);
});
builder.Services.AddScoped<IImportSettingsRepository, UserScopedImportSettingsRepository>();
builder.Services.AddScoped<IImportCommitRepository>(services =>
    new ImportCommitRepository(services.GetRequiredService<KontaDbContext>(),
        services.GetRequiredService<RequestAccountAccess>().Writable));
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.Zero);
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options => options.HeaderName = "X-Konta-CSRF");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("authentication", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});
builder.Services.AddScoped<IImportPreviewService>(services => ImportPreviewService.ForUser(
    services.GetRequiredService<ITransactionCsvParser>(),
    services.GetRequiredService<IAccountRepository>(),
    services.GetRequiredService<IImportCommitRepository>(),
    services.GetRequiredService<ICategoryRuleService>(),
    services.GetRequiredService<RequestAccountAccess>()));
builder.Services.AddScoped<ITransactionQueryService, TransactionQueryService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<IAccountService, AuthorizedAccountService>();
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
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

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

if (initializeAdministrator)
{
    Environment.ExitCode = await AdministratorInitialization.RunAsync(app.Services, CancellationToken.None);
    await app.DisposeAsync();
    return;
}

app.Use(async (httpContext, next) =>
{
    var action = httpContext.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
    var endpoint = (action?.ControllerName, action?.ActionName);
    var sharedCategoryAction = endpoint is
        ("Categories", "Get" or "GetById" or "Create" or "Update" or "Delete")
        or ("CategoryRules", "Get" or "GetById" or "Create" or "Update" or "Delete");
    var sessionOrHealth = endpoint is
        ("Session", "GetConfiguration" or "GetCsrfToken" or "Login" or "Get" or "Logout" or "ChangePassword")
        or ("Health", "Get");
    if (httpContext.Request.Path.StartsWithSegments("/api")
        && !sessionOrHealth)
    {
        var user = await httpContext.RequestServices.GetRequiredService<IUserSessionService>()
            .GetCurrentUserAsync(httpContext.RequestAborted);
        if (user is null)
        {
            await Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
                title: "Connexion requise").ExecuteAsync(httpContext);
            return;
        }

        var supported = endpoint is
            ("Accounts", "Get" or "GetById" or "SetCommon" or "Create" or "GetBalances" or "SetBalanceReference")
            or ("Transactions", "Get" or "GetSummary" or "UpdateDetails" or "ChangeCategory" or "SetBudgetAssignment")
            or ("AnnualBudgets", "Get" or "GetMonth" or "CreatePost" or "UpdatePost" or "ReorderPosts"
                or "DeletePost" or "SetMonthlyAmount" or "SetCategoryMappings" or "CopyMonthlyAmountForward"
                or "ClearMonthlyAmount")
            or ("MonthlyDisplaySections", "GetAll" or "Get" or "Create" or "Update" or "Delete")
            or ("Projection", "Get")
            or ("Imports", "Preview" or "Commit")
            or ("Categories", "Get" or "GetById" or "Create" or "Update" or "Delete"
                or "GetOrphans" or "EnableMultiPost" or "DisableMultiPost")
            or ("CategoryRules", "Get" or "GetById" or "Create" or "Update" or "Delete")
            or ("ImportSettings", "Get" or "Save")
            or ("Users", "Get" or "GetById" or "Create" or "SetCommonAccess" or "SetAccountAccess");
        if (!supported)
        {
            await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Fonction indisponible",
                detail: "La protection de cette fonctionnalité n'est pas encore disponible.")
                .ExecuteAsync(httpContext);
            return;
        }

        var accessService = httpContext.RequestServices.GetRequiredService<IAccountAccessService>();
        var readable = await accessService.ListAccessibleAccountIdsAsync(
            user.Id, AccountAccess.Read, httpContext.RequestAborted);
        var writable = await accessService.ListAccessibleAccountIdsAsync(
            user.Id, AccountAccess.Write, httpContext.RequestAborted);
        httpContext.RequestServices.GetRequiredService<RequestAccountAccess>().Set(user.Id, readable, writable);

        if (sharedCategoryAction && !HttpMethods.IsGet(httpContext.Request.Method) && writable.Count == 0)
        {
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Droit d'écriture requis").ExecuteAsync(httpContext);
            return;
        }

        if (action?.ControllerName == "Accounts"
            && httpContext.Request.RouteValues.TryGetValue("id", out var routeId)
            && Guid.TryParse(routeId?.ToString(), out var accountId)
            && !(HttpMethods.IsGet(httpContext.Request.Method) ? readable : writable).Contains(accountId))
        {
            await Results.Problem(statusCode: StatusCodes.Status404NotFound,
                title: "Compte introuvable").ExecuteAsync(httpContext);
            return;
        }

        if (!HttpMethods.IsGet(httpContext.Request.Method)
            && !HttpMethods.IsHead(httpContext.Request.Method)
            && !HttpMethods.IsOptions(httpContext.Request.Method))
        {
            try
            {
                await httpContext.RequestServices.GetRequiredService<IAntiforgery>()
                    .ValidateRequestAsync(httpContext);
            }
            catch (AntiforgeryValidationException)
            {
                await Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                    title: "Jeton de sécurité invalide").ExecuteAsync(httpContext);
                return;
            }
        }
    }

    var accounts = httpContext.RequestServices.GetRequiredService<IAccountRepository>();
    var context = httpContext.RequestServices.GetRequiredService<BudgetAccountContext>();
    var header = httpContext.Request.Headers["X-Konta-Account"];
    if (header.Count > 0)
    {
        if (header.Count != 1 || !Guid.TryParse(header[0], out var accountId)
            || !(HttpMethods.IsGet(httpContext.Request.Method) || sharedCategoryAction
                        ? httpContext.RequestServices.GetRequiredService<RequestAccountAccess>().Readable
                        : httpContext.RequestServices.GetRequiredService<RequestAccountAccess>().Writable)
                    .Contains(accountId)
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
        var commonId = (await accounts.GetCommonAsync(httpContext.RequestAborted))?.Id;
        context.AccountId = commonId.HasValue && httpContext.RequestServices.GetRequiredService<RequestAccountAccess>()
                .Readable.Contains(commonId.Value)
            ? commonId : null;
    }

    if (action?.ControllerName is ("AnnualBudgets" or "MonthlyDisplaySections" or "Projection")
        || endpoint is ("Categories", "GetOrphans" or "EnableMultiPost" or "DisableMultiPost"))
    {
        var access = httpContext.RequestServices.GetRequiredService<RequestAccountAccess>();
        var allowed = HttpMethods.IsGet(httpContext.Request.Method) ? access.Readable : access.Writable;
        if (!context.AccountId.HasValue || !allowed.Contains(context.AccountId.Value))
        {
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Compte non accessible").ExecuteAsync(httpContext);
            return;
        }
    }

    await next();
});

app.MapControllers();

app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = frontendProvider });

await app.RunAsync();

public partial class Program { }
