using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using Xunit;

namespace DentalPMS.Tests;

public sealed class InsuranceTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public void Secondary_PaysUpToWhatThePrimaryLeft()
    {
        var primary = new CoverageTerms("Primary", 1500, 0, 50, 0, 100, 80, 50);
        var secondary = new CoverageTerms("Secondary", 2000, 0, 50, 0, 100, 90, 60);
        // $1,000 crown: primary pays 50% after the $50 deductible = $475, leaving $525.
        // Secondary alone would pay 60% after its deductible = $570, so it pays the $525 left.
        var estimate = BenefitEstimator.Estimate(1000m, BenefitCategory.Major, primary, secondary);
        Assert.Equal(525m, estimate.SecondaryPays);
        Assert.Equal(1000m, estimate.InsurancePays);
        Assert.Equal(0m, estimate.PatientPays);

        var small = BenefitEstimator.Estimate(1000m, BenefitCategory.Major, primary,
            secondary with { MajorPercent = 20 });
        Assert.Equal(190m, small.SecondaryPays);
        Assert.Equal(335m, small.PatientPays);
    }

    [Fact]
    public void FrequencyLimit_ExcludesTheProcedure()
    {
        var limited = new CoverageTerms("Plan", 1500, 0, 50, 0, 100, 80, 50, "Cleanings limit reached (2 per 12 months)");
        var estimate = BenefitEstimator.Estimate(110m, BenefitCategory.Preventive, limited);
        Assert.Equal(0m, estimate.InsurancePays);
        Assert.Equal(110m, estimate.PatientPays);
        Assert.Contains(estimate.Lines, line => line.Label.Contains("limit reached"));
    }

    [Fact]
    public async Task Coverage_DrivesFeesAndEstimates_AndASecondPrimaryReplacesTheFirst()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 4);

        var carrier = await PostAsync(desk, "/api/v1/insurance/carriers",
            new { name = "Synthetic Mutual", payerId = "syn01", phone = (string?)null, active = true, expectedVersion = (Guid?)null });
        Assert.Equal("SYN01", carrier.GetProperty("payerId").GetString());
        var schedules = await admin.GetFromJsonAsync<JsonElement>("/api/v1/fee-schedules");
        var ppo = schedules.EnumerateArray().Single().GetProperty("id").GetGuid();
        var plan = await PostAsync(desk, "/api/v1/insurance/plans", new
        {
            carrierId = carrier.GetProperty("id").GetGuid(),
            name = "Synthetic Group",
            groupNumber = "SG-1",
            annualMaximum = 1000m,
            deductible = 50m,
            preventivePercent = 100,
            basicPercent = 80,
            majorPercent = 50,
            feeScheduleId = ppo,
            limits = new[] { new { label = "Cleanings", codes = "d1110", count = 1, months = 12 } },
            active = true,
            expectedVersion = (Guid?)null
        });
        var planId = plan.GetProperty("id").GetGuid();
        Assert.Equal("D1110", plan.GetProperty("limits")[0].GetProperty("codes").GetString());

        using var badCode = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/insurance/plans", new
        {
            carrierId = carrier.GetProperty("id").GetGuid(),
            name = "Bad",
            groupNumber = (string?)null,
            annualMaximum = 1000m,
            deductible = 0m,
            preventivePercent = 100,
            basicPercent = 80,
            majorPercent = 50,
            feeScheduleId = (Guid?)null,
            limits = new[] { new { label = "X", codes = "D12", count = 1, months = 12 } },
            active = true,
            expectedVersion = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.BadRequest, badCode.StatusCode);

        using var noMember = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{patient}/coverage",
            Coverage(planId, "Primary", ""));
        Assert.Equal(HttpStatusCode.BadRequest, noMember.StatusCode);
        var primary = await PostAsync(desk, $"/api/v1/patients/{patient}/coverage", Coverage(planId, "Primary", "m-1"));
        Assert.Equal("M-1", primary.GetProperty("memberId").GetString());
        Assert.Equal(1000m, primary.GetProperty("maximumLeft").GetDecimal());

        // The plan's contracted fees apply to its members: the composite is $200 instead of $250.
        var catalog = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/treatment-catalog?patientId={patient}");
        Assert.Equal("200.00", catalog.EnumerateArray().Single(item => item.GetProperty("code").GetString() == "D2391")
            .GetProperty("fee").GetString());

        var treatmentPlan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Estimate plan" });
        var planPath = $"/api/v1/treatment-plans/{treatmentPlan.GetProperty("id").GetGuid()}/items";
        await PostAsync(provider, planPath, new { catalogId = Id(10, 3), toothNumber = (int?)null, surfaces = Array.Empty<string>(), findingId = (Guid?)null });
        await PostAsync(provider, planPath, new { catalogId = Id(10, 3), toothNumber = (int?)null, surfaces = Array.Empty<string>(), findingId = (Guid?)null });
        await PostAsync(provider, planPath, new { catalogId = Id(10, 4), toothNumber = 19, surfaces = new[] { "Occlusal" }, findingId = (Guid?)null });

        var estimates = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/treatment-estimates");
        Assert.True(estimates.GetProperty("hasCoverage").GetBoolean());
        var rows = estimates.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, rows.Length);
        // First cleaning covered in full; the second is over the one-a-year limit; the filling pays 80% after the deductible.
        Assert.Equal("0.00", rows[0].GetProperty("patientPays").GetString());
        Assert.Equal("0.00", rows[1].GetProperty("insurancePays").GetString());
        Assert.Equal("88.00", rows[1].GetProperty("patientPays").GetString());
        Assert.Equal("120.00", rows[2].GetProperty("insurancePays").GetString());
        Assert.Equal("80.00", rows[2].GetProperty("patientPays").GetString());

        // A new primary replaces the old one, which is kept as ended.
        var replacement = await PostAsync(desk, $"/api/v1/patients/{patient}/coverage", Coverage(planId, "Primary", "M-2"));
        var current = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/coverage");
        Assert.Equal(replacement.GetProperty("id").GetGuid(), Assert.Single(current.EnumerateArray()).GetProperty("id").GetGuid());

        using var ended = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post,
            $"/api/v1/coverage/{replacement.GetProperty("id").GetGuid()}/end", new { });
        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        var none = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/treatment-estimates");
        Assert.False(none.GetProperty("hasCoverage").GetBoolean());
        // The fee quoted when the filling was proposed stands; without insurance the patient pays all of it.
        Assert.Equal("200.00", none.GetProperty("items")[2].GetProperty("patientPays").GetString());
    }

    [Fact]
    public async Task OnlyFrontDeskAndAdministratorsChangeInsurance()
    {
        using var provider = await host.SignInAsAsync("provider");
        using var denied = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, "/api/v1/insurance/carriers",
            new { name = "Nope", payerId = (string?)null, phone = (string?)null, active = true, expectedVersion = (Guid?)null });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var read = await provider.GetAsync($"/api/v1/patients/{Id(7, 5)}/coverage");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private static object Coverage(Guid planId, string rank, string member) => new
    {
        planId,
        rank,
        relationship = "Self",
        subscriberName = (string?)null,
        subscriberBirthDate = (string?)null,
        memberId = member,
        effectiveFrom = (string?)null,
        usedThisYear = 0m,
        deductibleMet = 0m,
        expectedVersion = (Guid?)null
    };

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
