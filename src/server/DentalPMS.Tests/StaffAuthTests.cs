using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class StaffAuthTests : IAsyncLifetime
{
    private const string Password = "DentalLocal!2026";
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();
    private WebApplicationFactory<Program>? _factory;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Pms"] = _postgres.GetConnectionString()
                })));

        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<PmsDbContext>().Database.MigrateAsync();
        await DemoSeed.ApplyAsync(services, Password, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    [Theory]
    [InlineData("admin", StaffRoles.Administrator)]
    [InlineData("frontdesk", StaffRoles.FrontDesk)]
    [InlineData("provider", StaffRoles.ClinicalProvider)]
    public async Task Login_WhenCredentialsAreValid_ReturnsRoleAndAllowsLogout(string username, string expectedRole)
    {
        using var client = CreateClient();
        using var anonymous = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var login = await SignInAsync(client, username);
        login.EnsureSuccessStatusCode();
        var session = await client.GetFromJsonAsync<StaffSession>("/api/v1/auth/me");
        Assert.NotNull(session);
        Assert.Equal(expectedRole, Assert.Single(session.Roles));

        using var logout = await SendVerifiedAsync(client, "/api/v1/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var afterLogout = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Login_WithoutVerificationToken_IsRejected()
    {
        using var client = CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "admin", password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("CSRF_INVALID", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Session_WhenStaffIsDeactivated_IsRejectedOnNextRequest()
    {
        var factory = Assert.IsAssignableFrom<WebApplicationFactory<Program>>(_factory);
        const string username = "deactivation-test";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = username };
        var staffId = Guid.NewGuid();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var users = services.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            var database = services.GetRequiredService<PmsDbContext>();
            var resource = new SchedulableResource { Id = Guid.NewGuid(), Type = "Staff" };
            database.Resources.Add(resource);
            database.Staff.Add(new StaffMember
            {
                Id = staffId,
                IdentityUserId = user.Id,
                ResourceId = resource.Id,
                Name = "Deactivation Test"
            });
            await database.SaveChangesAsync();
        }

        using var client = CreateClient();
        using var login = await SignInAsync(client, username);
        login.EnsureSuccessStatusCode();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var staff = await database.Staff.SingleAsync(account => account.Id == staffId);
            staff.Deactivate();
            await database.SaveChangesAsync();
        }

        using var currentSession = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, currentSession.StatusCode);
        using var disabledLogin = await SignInAsync(client, username);
        Assert.Equal(HttpStatusCode.Unauthorized, disabledLogin.StatusCode);
    }

    private HttpClient CreateClient()
    {
        var factory = Assert.IsAssignableFrom<WebApplicationFactory<Program>>(_factory);
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string username)
    {
        return SendVerifiedAsync(client, "/api/v1/auth/login", new { username, password = Password });
    }

    private static async Task<HttpResponseMessage> SendVerifiedAsync(HttpClient client, string path, object? body = null)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }
}
