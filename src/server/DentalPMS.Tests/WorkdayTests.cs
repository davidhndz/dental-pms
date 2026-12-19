using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DentalPMS.Tests;

public sealed class WorkdayTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000001");

    [Fact]
    public async Task Summary_ShowsEachRoleWhatItMayKnow()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var forDesk = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{Patient}/summary");
        Assert.True(forDesk.GetProperty("age").GetInt32() > 0);
        Assert.Equal(JsonValueKind.Object, forDesk.GetProperty("balance").ValueKind);
        // The front desk sees how many alerts there are, but not what they say.
        Assert.Equal(JsonValueKind.Null, forDesk.GetProperty("alertTexts").ValueKind);

        using var hygienist = await host.SignInAsAsync("hygienist");
        var forHygienist = await hygienist.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{Patient}/summary");
        Assert.Equal(JsonValueKind.Null, forHygienist.GetProperty("balance").ValueKind);
        Assert.Equal(forHygienist.GetProperty("activeAlerts").GetInt32(), forHygienist.GetProperty("alertTexts").GetArrayLength());

        Assert.Equal(HttpStatusCode.NotFound, (await desk.GetAsync($"/api/v1/patients/{Guid.NewGuid()}/summary")).StatusCode);
    }

    [Fact]
    public async Task MyDay_GreetsAndListsWorkForTheSignedInPerson()
    {
        using var provider = await host.SignInAsAsync("provider");
        var day = await provider.GetFromJsonAsync<JsonElement>("/api/v1/my-day");
        Assert.True(day.GetProperty("treating").GetBoolean());
        Assert.StartsWith("Good ", day.GetProperty("greeting").GetString());
        Assert.Equal(JsonValueKind.Array, day.GetProperty("visits").ValueKind);

        using var desk = await host.SignInAsAsync("frontdesk");
        var deskDay = await desk.GetFromJsonAsync<JsonElement>("/api/v1/my-day");
        Assert.False(deskDay.GetProperty("treating").GetBoolean());
        Assert.Equal(JsonValueKind.Array, deskDay.GetProperty("tasks").ValueKind);
    }
}
