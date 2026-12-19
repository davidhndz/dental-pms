using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Treatments;
using Xunit;

namespace DentalPMS.Tests;

public sealed class CdtAndFeeTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Theory]
    [InlineData("D2391", true)]
    [InlineData("FIT", true)]
    [InlineData("IN-HOUSE1", true)]
    [InlineData("D239", false)]
    [InlineData("D23910", false)]
    [InlineData("D9X", false)]
    [InlineData("1234", false)]
    public void Codes_AreCdtOrShortInHouse(string code, bool valid) => Assert.Equal(valid, CdtCodes.Valid(code));

    [Theory]
    [InlineData("D2391", 19, 1, "D2391")]
    [InlineData("D2391", 19, 2, "D2392")]
    [InlineData("D2391", 19, 5, "D2394")]
    [InlineData("D2391", 8, 1, "D2330")]
    [InlineData("D2391", 8, 3, "D2332")]
    [InlineData("D2330", 30, 4, "D2394")]
    [InlineData("D2140", 3, 2, "D2150")]
    [InlineData("D2740", 19, 0, "D2740")]
    public void CompositeCodes_FollowTheToothAndSurfaceCount(string code, int tooth, int surfaces, string expected)
    {
        var picked = Enum.GetValues<ToothSurface>().Take(surfaces).ToArray();
        Assert.Equal(expected, CdtCodes.Resolve(code, tooth, picked));
    }

    [Fact]
    public async Task Catalog_UsesCdtCodes_AndRejectsMadeUpOnesThatLookLikeCdt()
    {
        using var admin = await host.SignInAsAsync("admin");
        var catalog = await admin.GetFromJsonAsync<JsonElement>("/api/v1/procedures");
        var codes = catalog.EnumerateArray().Select(item => item.GetProperty("code").GetString()).ToArray();
        Assert.Contains("D2391", codes);
        Assert.Contains("D0150", codes);
        Assert.All(catalog.EnumerateArray(), item => Assert.Equal(
            item.GetProperty("code").GetString()!.StartsWith('D'), item.GetProperty("cdt").GetBoolean()));

        using var bad = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/procedures", new
        {
            code = "D12",
            name = "Not a code",
            fee = "10.00",
            durationMinutes = 10,
            requiresTooth = false,
            requiresSurface = false,
            active = true,
            expectedVersion = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task DecayOnTheOcclusalSurface_ProposesAFilling_WithTheExactCode()
    {
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 1);
        var one = await provider.GetFromJsonAsync<JsonElement>(
            $"/api/v1/patients/{patient}/procedure-suggestions?condition=Decay&tooth=19&surfaces=Occlusal");
        var first = one.EnumerateArray().First();
        Assert.Equal("D2391", first.GetProperty("code").GetString());
        Assert.Equal("1 surface, posterior", first.GetProperty("detail").GetString());

        var two = await provider.GetFromJsonAsync<JsonElement>(
            $"/api/v1/patients/{patient}/procedure-suggestions?condition=Decay&tooth=8&surfaces=Mesial,Lingual");
        Assert.Equal("D2331", two.EnumerateArray().First().GetProperty("code").GetString());

        // Decay across three or more surfaces puts the crown first.
        var large = await provider.GetFromJsonAsync<JsonElement>(
            $"/api/v1/patients/{patient}/procedure-suggestions?condition=Decay&tooth=19&surfaces=Mesial,Occlusal,Distal");
        Assert.StartsWith("D27", large.EnumerateArray().First().GetProperty("code").GetString());

        var wear = await provider.GetFromJsonAsync<JsonElement>(
            $"/api/v1/patients/{patient}/procedure-suggestions?condition=Wear&tooth=19");
        Assert.Equal("D9944", wear.EnumerateArray().First().GetProperty("code").GetString());

        using var desk = await host.SignInAsAsync("frontdesk");
        using var denied = await desk.GetAsync($"/api/v1/patients/{patient}/procedure-suggestions?condition=Decay&tooth=19");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task FeeSchedule_SetsWhatThePatientIsQuoted_AndTheItemKeepsItsExactCode()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 2);
        var composite = Id(10, 4);

        var schedules = await admin.GetFromJsonAsync<JsonElement>("/api/v1/fee-schedules");
        var ppo = schedules.EnumerateArray().Single(item => item.GetProperty("name").GetString() == "Demo PPO (in-network)");
        Assert.Equal("200.00", ppo.GetProperty("entries").EnumerateArray()
            .Single(entry => entry.GetProperty("procedureId").GetGuid() == composite).GetProperty("fee").GetString());

        using var assign = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/patients/{patient}/fee-schedule",
            new { feeScheduleId = ppo.GetProperty("id").GetGuid() });
        assign.EnsureSuccessStatusCode();

        var catalog = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/treatment-catalog?patientId={patient}");
        var option = catalog.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == composite);
        Assert.Equal("200.00", option.GetProperty("fee").GetString());
        Assert.Equal("250.00", option.GetProperty("officeFee").GetString());

        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Fee schedule plan" });
        var item = await PostAsync(provider, $"/api/v1/treatment-plans/{plan.GetProperty("id").GetGuid()}/items", new
        {
            catalogId = composite,
            toothNumber = 19,
            surfaces = new[] { "Mesial", "Occlusal" },
            findingId = (Guid?)null
        });
        Assert.Equal("200.00", item.GetProperty("quotedFee").GetString());
        Assert.Equal("D2392", item.GetProperty("procedureCode").GetString());

        // Another patient with no schedule is quoted the office fee.
        var office = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/treatment-catalog?patientId={Id(7, 3)}");
        Assert.Equal("250.00", office.EnumerateArray().Single(entry => entry.GetProperty("id").GetGuid() == composite)
            .GetProperty("fee").GetString());

        using var none = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/patients/{patient}/fee-schedule",
            new { feeScheduleId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
