using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class StaffAuthTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Theory]
    [InlineData("admin", StaffRoles.Administrator)]
    [InlineData("frontdesk", StaffRoles.FrontDesk)]
    [InlineData("provider", StaffRoles.ClinicalProvider)]
    public async Task Login_WhenCredentialsAreValid_ReturnsRoleAndAllowsLogout(string username, string expectedRole)
    {
        using var client = host.CreateClient();
        using var anonymous = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var login = await PmsTestHost.SignInAsync(client, username);
        login.EnsureSuccessStatusCode();
        var session = await client.GetFromJsonAsync<StaffSession>("/api/v1/auth/me");
        Assert.NotNull(session);
        Assert.Equal(expectedRole, Assert.Single(session.Roles));
        // Screens show times in the practice's zone, so the session carries it.
        Assert.False(string.IsNullOrWhiteSpace(session.Timezone));

        using var logout = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, "/api/v1/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var afterLogout = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Login_WithoutVerificationToken_IsRejected()
    {
        using var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "admin", password = PmsTestHost.Password });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("CSRF_INVALID", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Session_WhenStaffIsDeactivated_IsRejectedOnNextRequest()
    {
        const string username = "deactivation-test";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = username };
        var staffId = Guid.NewGuid();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var users = services.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.CreateAsync(user, PmsTestHost.Password)).Succeeded);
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

        using var client = host.CreateClient();
        using var login = await PmsTestHost.SignInAsync(client, username);
        login.EnsureSuccessStatusCode();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var staff = await database.Staff.SingleAsync(account => account.Id == staffId);
            staff.Deactivate();
            await database.SaveChangesAsync();
        }

        using var currentSession = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, currentSession.StatusCode);
        using var disabledLogin = await PmsTestHost.SignInAsync(client, username);
        Assert.Equal(HttpStatusCode.Unauthorized, disabledLogin.StatusCode);
    }

}
