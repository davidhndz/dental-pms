using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DentalPMS.Tests;

/// <summary>Checks found in the overnight review: bad card input is a 400, and shared demo logins can't be changed.</summary>
public sealed class DemoGuardTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000012");
    private static readonly Dictionary<string, string?> Shared = new() { ["Demo:SharedAccounts"] = "true" };

    [Fact]
    public async Task DeskCard_MissingCardOrSillyExpiry_IsA400()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var missing = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{Patient}/card-payments",
            new { requestId = Guid.NewGuid(), amount = "5.00" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var expiry = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{Patient}/card-payments",
            new { requestId = Guid.NewGuid(), amount = "5.00", card = new { number = "4242 4242 4242 4242", expiry = "12/99999", cvc = "123" } });
        Assert.Equal(HttpStatusCode.BadRequest, expiry.StatusCode);
    }

    [Fact]
    public async Task SharedDemoAccounts_CantBeChangedOrLocked()
    {
        using var admin = await host.SignInAsAsync("admin", settings: Shared);
        var staff = await admin.GetFromJsonAsync<JsonElement>("/api/v1/staff");
        var desk = staff.EnumerateArray().Single(item => item.GetProperty("username").GetString() == "frontdesk");
        var id = desk.GetProperty("id").GetGuid();
        var version = desk.GetProperty("version").GetGuid();

        using var password = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/staff/{id}",
            new { name = "Jamie Ortiz", username = "frontdesk", role = desk.GetProperty("role").GetString(), active = true, expectedVersion = version, password = "Another!Password1" });
        Assert.Equal(HttpStatusCode.Conflict, password.StatusCode);
        using var off = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/staff/{id}",
            new { name = "Jamie Ortiz", username = "frontdesk", role = desk.GetProperty("role").GetString(), active = false, expectedVersion = version });
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
        // A plain rename of the display name is still fine.
        using var rename = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/staff/{id}",
            new { name = "Jamie Ortiz", username = "frontdesk", role = desk.GetProperty("role").GetString(), active = true, expectedVersion = version });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        using var mfa = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/auth/mfa/setup");
        Assert.Equal(HttpStatusCode.Conflict, mfa.StatusCode);

        // Without the setting (a real practice) the same change is allowed as before.
        using var normal = await host.SignInAsAsync("admin");
        using var setup = await PmsTestHost.SendVerifiedAsync(normal, HttpMethod.Post, "/api/v1/auth/mfa/setup");
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
    }
}

public sealed class NullCharacterTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task TextWithANullCharacter_IsA400_NotA500()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Guid.Parse("da100000-0000-4000-8007-000000000012");
        using var reply = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{patient}/messages/simulate-reply",
            new { body = "hello\u0000there" });
        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }
}

public sealed class DuplicateAndRangeTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task DuplicateLabName_IsA409_NotA500()
    {
        using var admin = await host.SignInAsAsync("admin");
        var body = new { name = "Duplicate Lab", phone = "555-0100", turnaroundDays = 5, active = true };
        using var first = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/labs", body);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var second = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/labs", body);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }
}
