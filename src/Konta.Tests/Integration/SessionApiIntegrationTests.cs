using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Konta.Domain.Accounts;
using Konta.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Konta.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class SessionApiIntegrationTests
{
    [Fact]
    public async Task Configuration_ReportsAuthenticationMode_WithoutLogin()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            using var response = await client.GetAsync("/api/session/configuration");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(json.RootElement.GetProperty("authenticationRequired").GetBoolean());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Login_CreatesSessionAndLogoutEndsIt_WhenCredentialsAndTokensAreValid()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await CreateUserAsync(factory);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
            await SetCsrfHeaderAsync(client);

            var login = await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "example", password = "Example-Password-123!"
            });
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            Assert.Contains(login.Headers.GetValues("Set-Cookie"), value =>
                value.Contains(".AspNetCore.Identity.Application=") && value.Contains("httponly", StringComparison.OrdinalIgnoreCase));
            using var user = JsonDocument.Parse(await client.GetStringAsync("/api/session"));
            Assert.Equal("example", user.RootElement.GetProperty("userName").GetString());

            await SetCsrfHeaderAsync(client);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/session/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Login_RejectsMissingAntiforgeryToken()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            await CreateUserAsync(factory);

            var response = await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "example", password = "Example-Password-123!"
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ChangePassword_InvalidatesOldPassword_WhenCurrentPasswordIsCorrect()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient();
            await CreateUserAsync(factory);
            await SetCsrfHeaderAsync(client);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "example", password = "Example-Password-123!"
            })).StatusCode);
            await SetCsrfHeaderAsync(client);

            var response = await client.PostAsJsonAsync("/api/session/password", new
            {
                currentPassword = "Example-Password-123!", newPassword = "New-Example-456!"
            });

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
            var user = await users.FindByNameAsync("example");
            Assert.NotNull(user);
            Assert.False(await users.CheckPasswordAsync(user, "Example-Password-123!"));
            Assert.True(await users.CheckPasswordAsync(user, "New-Example-456!"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Login_RejectsInvalidCredentials()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await CreateUserAsync(factory);
            await SetCsrfHeaderAsync(client);

            var response = await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "example", password = "Incorrect-Password-123!"
            });

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Login_LocksUserAfterRepeatedInvalidPasswords()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await CreateUserAsync(factory);
            await SetCsrfHeaderAsync(client);
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var invalid = await client.PostAsJsonAsync("/api/session/login", new
                {
                    userName = "example", password = "Incorrect-Password-123!"
                });
                Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
            }

            var response = await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "example", password = "Example-Password-123!"
            });

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ChangePassword_InvalidatesOtherCookies_WhenPasswordChanges()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var first = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using var second = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await CreateUserAsync(factory);
            await SetCsrfHeaderAsync(first);
            await SetCsrfHeaderAsync(second);
            var credentials = new { userName = "example", password = "Example-Password-123!" };
            Assert.Equal(HttpStatusCode.NoContent, (await first.PostAsJsonAsync("/api/session/login", credentials)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await second.PostAsJsonAsync("/api/session/login", credentials)).StatusCode);
            await SetCsrfHeaderAsync(first);

            var change = await first.PostAsJsonAsync("/api/session/password", new
            {
                currentPassword = "Example-Password-123!", newPassword = "New-Example-456!"
            });

            Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/session")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/session")).StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Users_AdministratorCanManageCommonAccess_AndOtherUsersAreForbidden()
    {
        var directory = Directory.CreateTempSubdirectory("konta-users-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using var userClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KontaDbContext>();
                var manager = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
                var admin = new KontaUser { UserName = "admin", IsAdministrator = true };
                Assert.True((await manager.CreateAsync(admin, "Example-Password-123!")).Succeeded);
                var common = new Account("Commun", "account-test", "Banque", AccountKind.Current);
                common.AssignOwner(admin.Id);
                common.SetCommon(true);
                db.Accounts.Add(common);
                await db.SaveChangesAsync();
            }
            await SetCsrfHeaderAsync(adminClient);
            Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsJsonAsync("/api/session/login",
                new { userName = "admin", password = "Example-Password-123!" })).StatusCode);
            await SetCsrfHeaderAsync(adminClient);

            var created = await adminClient.PostAsJsonAsync("/api/users",
                new { userName = "other", password = "Example-Password-123!" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var payload = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var userId = payload.RootElement.GetProperty("id").GetGuid();
            Assert.Equal("None", payload.RootElement.GetProperty("commonAccess").GetString());
            Assert.Equal("None", Assert.Single(payload.RootElement.GetProperty("accountPermissions").EnumerateArray())
                .GetProperty("access").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PutAsJsonAsync(
                $"/api/users/{userId}/common-access", new { access = "Read" })).StatusCode);
            using var updated = JsonDocument.Parse(await adminClient.GetStringAsync($"/api/users/{userId}"));
            Assert.Equal("Read", updated.RootElement.GetProperty("commonAccess").GetString());
            Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(
                $"/api/users/{userId}/common-access", new { access = 999 })).StatusCode);
            adminClient.DefaultRequestHeaders.Remove("X-Konta-CSRF");
            Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(
                $"/api/users/{userId}/common-access", new { access = "Write" })).StatusCode);
            await SetCsrfHeaderAsync(adminClient);

            await SetCsrfHeaderAsync(userClient);
            Assert.Equal(HttpStatusCode.NoContent, (await userClient.PostAsJsonAsync("/api/session/login",
                new { userName = "other", password = "Example-Password-123!" })).StatusCode);
            await SetCsrfHeaderAsync(userClient);
            Assert.Equal(HttpStatusCode.Forbidden, (await userClient.GetAsync("/api/users")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await userClient.PutAsJsonAsync(
                $"/api/users/{userId}/common-access", new { access = "Write" })).StatusCode);

            Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PutAsJsonAsync(
                $"/api/users/{userId}/common-access", new { access = "None" })).StatusCode);
            using var revoked = JsonDocument.Parse(await adminClient.GetStringAsync($"/api/users/{userId}"));
            Assert.Equal("None", revoked.RootElement.GetProperty("commonAccess").GetString());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Login_LimitsRepeatedRequests_FromSameClient()
    {
        var directory = Directory.CreateTempSubdirectory("konta-session-test-");
        try
        {
            using var factory = CreateFactory(directory);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await SetCsrfHeaderAsync(client);
            for (var attempt = 0; attempt < 10; attempt++)
            {
                var invalid = await client.PostAsJsonAsync("/api/session/login", new
                {
                    userName = "unknown", password = "Incorrect-Password-123!"
                });
                Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
            }

            var limited = await client.PostAsJsonAsync("/api/session/login", new
            {
                userName = "unknown", password = "Incorrect-Password-123!"
            });

            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task SetCsrfHeaderAsync(HttpClient client)
    {
        using var token = JsonDocument.Parse(await client.GetStringAsync("/api/session/csrf"));
        client.DefaultRequestHeaders.Remove("X-Konta-CSRF");
        client.DefaultRequestHeaders.Add("X-Konta-CSRF", token.RootElement.GetProperty("token").GetString());
    }

    private static async Task CreateUserAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<KontaUser>>();
        var result = await users.CreateAsync(new KontaUser { UserName = "example" }, "Example-Password-123!");
        Assert.True(result.Succeeded);
    }

    private static WebApplicationFactory<Program> CreateFactory(DirectoryInfo directory)
    {
        var databasePath = Path.Combine(directory.FullName, "test.db");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseSetting("Konta:DatabasePath", databasePath);
            webHost.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Konta:DatabasePath"] = databasePath
                }));
        });
    }
}
