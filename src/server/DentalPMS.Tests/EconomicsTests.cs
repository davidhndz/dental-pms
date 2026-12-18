using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Economics;
using Xunit;

namespace DentalPMS.Tests;

/// <summary>The cost arithmetic uses SprintRay's own crown example so it can be checked by hand.</summary>
public sealed class EconomicsTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly CostSettings Page = new(
        StaffHourly: 35m, VatCost: 80m, VatLifePrints: 150, AnnualConsumables: 500m, PrintsPerYear: 600,
        Shipping: 25m, RushFee: 75m, RushRate: 0.20m, RemakeCost: 150m, RemakeRate: 0.038m);

    [Fact]
    public void InHouse_AddsResinLaborVatAndConsumables()
    {
        // A crown: 10 mL of $0.49 resin and 30 minutes of staff time, one print.
        var cost = CaseEconomics.InHouse([new Attempt(10m, 0.49m, 30m, true)], Page);
        Assert.Equal(4.90m, cost.Resin);
        Assert.Equal(17.50m, cost.Labor);
        Assert.Equal(80m / 150m, cost.Vat);
        Assert.Equal(500m / 600m, cost.Consumables);
        Assert.Equal(cost.Resin + cost.Labor + cost.Vat + cost.Consumables, cost.Total);
    }

    [Fact]
    public void InHouse_RollsAReprintIntoTheSameCase()
    {
        var once = CaseEconomics.InHouse([new Attempt(10m, 0.49m, 30m, true)], Page);
        var twice = CaseEconomics.InHouse([new Attempt(10m, 0.49m, 30m, true), new Attempt(4m, 0.49m, 15m, true)], Page);
        Assert.Equal(once.Resin + 4m * 0.49m, twice.Resin);
        Assert.Equal(once.Labor + 15m / 60m * 35m, twice.Labor);
        Assert.True(twice.Total > once.Total);
    }

    [Fact]
    public void LabEquivalent_IncludesShippingRushAndRemakeAllowances()
    {
        // $150 lab crown + $25 shipping + 20% of $75 rush + 3.8% of $150 remake.
        Assert.Equal(150m + 25m + 15m + 5.7m, CaseEconomics.LabEquivalent(150m, Page));
    }

    [Fact]
    public void BreakEven_CountsMonthsFromRemainingPriceAndMonthlySavings()
    {
        Assert.Equal(10m, CaseEconomics.MonthsToBreakEven(10000m, 1000m));
        Assert.Equal(0m, CaseEconomics.MonthsToBreakEven(-5m, 1000m));
        Assert.Null(CaseEconomics.MonthsToBreakEven(10000m, 0m));
    }

    [Fact]
    public async Task Report_IsAdministratorOnly_ValidatesSettings_AndHandlesAnEmptyPeriod()
    {
        using var admin = await host.SignInAsAsync("admin");
        var report = await admin.GetFromJsonAsync<JsonElement>(
            "/api/v1/production/economics?from=2026-01-01T00:00:00Z&to=2026-02-01T00:00:00Z");
        Assert.Equal(0, report.GetProperty("totals").GetProperty("units").GetInt32());
        Assert.Equal(20000m, report.GetProperty("payback").GetProperty("equipmentPrice").GetDecimal());

        using var desk = await host.SignInAsAsync("frontdesk");
        using var denied = await desk.GetAsync("/api/v1/production/economics?from=2026-01-01T00:00:00Z&to=2026-02-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/v1/production/economics/settings");
        using var invalid = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/production/economics/settings", new
        {
            staffHourly = -1,
            equipmentPrice = 20000,
            purchasedOn = "2026-01-01",
            annualConsumables = 500,
            printsPerYear = 600,
            protectionPlanAnnual = 1750,
            vatCost = 80,
            vatLifePrints = 150,
            shipping = 25,
            rushFee = 75,
            rushRate = 0.2,
            remakeCost = 150,
            remakeRate = 0.038
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(35m, settings.GetProperty("staffHourly").GetDecimal());

        using var valid = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/production/economics/settings", new
        {
            staffHourly = 40,
            equipmentPrice = 20000,
            purchasedOn = "2026-01-01",
            annualConsumables = 500,
            printsPerYear = 600,
            protectionPlanAnnual = 1750,
            vatCost = 80,
            vatLifePrints = 150,
            shipping = 25,
            rushFee = 75,
            rushRate = 0.2,
            remakeCost = 150,
            remakeRate = 0.038
        });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }
}
