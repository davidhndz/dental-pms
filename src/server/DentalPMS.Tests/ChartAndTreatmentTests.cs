using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ChartAndTreatmentTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task Chart_EnforcesClinicalAccessAndToothSurfaces_AndRetainsRevisions()
    {
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patientId = Id(7, 10);
        var chart = $"/api/v1/patients/{patientId}/chart?tooth=30";
        using var forbidden = await desk.GetAsync(chart);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var exam = await SendAsync(provider, $"/api/v1/patients/{patientId}/examinations", new { toothNumbers = new[] { 30 } });
        exam.EnsureSuccessStatusCode();
        var request = new { toothNumber = 30, condition = "Decay", surfaces = new[] { "Occlusal" }, note = "Synthetic finding" };
        using var invalid = await SendAsync(provider, $"/api/v1/patients/{patientId}/findings", request with { surfaces = ["Incisal"] });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var original = await PostAsync(provider, $"/api/v1/patients/{patientId}/findings", request);
        var findingId = original.GetProperty("id").GetGuid();
        var revision = await PostAsync(provider, $"/api/v1/findings/{findingId}/amend", request with { note = "Synthetic revision" });
        using var stale = await SendAsync(provider, $"/api/v1/findings/{findingId}/amend", request);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var result = await provider.GetFromJsonAsync<JsonElement>(chart);
        Assert.Equal(30, Assert.Single(result.GetProperty("examined").EnumerateArray()).GetProperty("number").GetInt32());
        Assert.Equal(revision.GetProperty("id").GetGuid(),
            Assert.Single(result.GetProperty("current").EnumerateArray()).GetProperty("id").GetGuid());
        var history = result.GetProperty("history").EnumerateArray().ToArray();
        Assert.Equal(2, history.Length);
        Assert.Contains(history, entry => entry.GetProperty("note").GetString() == "Synthetic finding" &&
            !entry.GetProperty("current").GetBoolean());
    }

    [Fact]
    public async Task Finding_CanBeJustANote_ButNotEmpty()
    {
        using var provider = await host.SignInAsAsync("provider");
        // A patient no other test in this class charts, because the chart's current list covers every tooth.
        var patientId = Id(7, 7);
        using var exam = await SendAsync(provider, $"/api/v1/patients/{patientId}/examinations", new { toothNumbers = new[] { 3 } });
        exam.EnsureSuccessStatusCode();

        using var empty = await SendAsync(provider, $"/api/v1/patients/{patientId}/findings",
            new { toothNumber = 3, condition = (string?)null, surfaces = Array.Empty<string>(), note = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var note = await PostAsync(provider, $"/api/v1/patients/{patientId}/findings",
            new { toothNumber = 3, condition = (string?)null, surfaces = new[] { "Occlusal" }, note = "Significant wear on the cusps; watch at recall" });
        Assert.Equal(JsonValueKind.Null, note.GetProperty("condition").ValueKind);
        Assert.Equal("Significant wear on the cusps; watch at recall", note.GetProperty("note").GetString());

        var chart = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patientId}/chart?tooth=3");
        var current = Assert.Single(chart.GetProperty("current").EnumerateArray());
        Assert.Equal(note.GetProperty("id").GetGuid(), current.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, current.GetProperty("condition").ValueKind);
    }

    [Fact]
    public async Task Chart_TakesPrimaryTeethAndWholeToothConditions()
    {
        using var provider = await host.SignInAsAsync("provider");
        var patientId = Id(7, 5);
        var findings = $"/api/v1/patients/{patientId}/findings";
        // Primary teeth A to T are stored as 101 to 120; 121 is not a tooth.
        using var exam = await SendAsync(provider, $"/api/v1/patients/{patientId}/examinations", new { toothNumbers = new[] { 111, 30 } });
        exam.EnsureSuccessStatusCode();
        using var notTooth = await SendAsync(provider, $"/api/v1/patients/{patientId}/examinations", new { toothNumbers = new[] { 121 } });
        Assert.Equal(HttpStatusCode.BadRequest, notTooth.StatusCode);

        // An implant or a root canal covers the whole tooth, so it takes no surfaces.
        using var implantSurfaces = await SendAsync(provider, findings,
            new { toothNumber = 111, condition = "Implant", surfaces = new[] { "Occlusal" }, note = (string?)null });
        Assert.Equal(HttpStatusCode.BadRequest, implantSurfaces.StatusCode);
        var rootCanal = await PostAsync(provider, findings,
            new { toothNumber = 30, condition = "RootCanal", surfaces = Array.Empty<string>(), note = "Treated 2019" });
        Assert.Equal("RootCanal", rootCanal.GetProperty("condition").GetString());

        // Primary C is a front tooth: an incisal edge, no occlusal surface.
        using var occlusal = await SendAsync(provider, findings,
            new { toothNumber = 103, condition = "Wear", surfaces = new[] { "Occlusal" }, note = (string?)null });
        Assert.Equal(HttpStatusCode.BadRequest, occlusal.StatusCode);
        var wear = await PostAsync(provider, findings,
            new { toothNumber = 103, condition = "Wear", surfaces = new[] { "Incisal" }, note = "Flattened edge" });
        Assert.Equal(103, wear.GetProperty("toothNumber").GetInt32());

        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId, name = "Primary teeth plan" });
        var item = await PostAsync(provider, $"/api/v1/treatment-plans/{plan.GetProperty("id").GetGuid()}/items", new
        {
            catalogId = Id(10, 4),
            toothNumber = 111,
            surfaces = new[] { "Occlusal" }
        });
        Assert.Equal(111, item.GetProperty("toothNumber").GetInt32());

        var chart = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patientId}/chart?tooth=103");
        Assert.Contains(chart.GetProperty("examined").EnumerateArray(), entry => entry.GetProperty("number").GetInt32() == 111);
        Assert.Equal("Flattened edge", Assert.Single(chart.GetProperty("history").EnumerateArray()).GetProperty("note").GetString());
        Assert.Contains(chart.GetProperty("treatments").EnumerateArray(), entry => entry.GetProperty("number").GetInt32() == 111);
    }

    [Fact]
    public async Task ChartFlags_ThePracticeChoosesWhichConditionsShow()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var defaults = await desk.GetFromJsonAsync<JsonElement>("/api/v1/chart/flags");
        Assert.Equal(10, defaults.GetProperty("flags").GetArrayLength());
        Assert.Equal("Decay", defaults.GetProperty("flags")[0].GetString());
        var version = defaults.GetProperty("version").GetGuid();
        const string path = "/api/v1/practice/chart-flags";

        using var denied = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Put, path,
            new { flags = new[] { "Wear" }, expectedVersion = version });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var repeated = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path,
            new { flags = new[] { "Wear", "Wear" }, expectedVersion = version });
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        using var stale = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path,
            new { flags = new[] { "Wear" }, expectedVersion = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var saved = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path,
            new { flags = new[] { "Wear", "Decay", "Watch" }, expectedVersion = version });
        saved.EnsureSuccessStatusCode();
        var chosen = await provider.GetFromJsonAsync<JsonElement>("/api/v1/chart/flags");
        Assert.Equal(new[] { "Wear", "Decay", "Watch" },
            chosen.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString() ?? "").ToArray());
        Assert.Equal(10, chosen.GetProperty("all").GetArrayLength());

        // A hidden condition can still be recorded: the flags only choose what the form offers.
        var finding = await PostAsync(provider, $"/api/v1/patients/{Id(7, 4)}/findings",
            new { toothNumber = 14, condition = "Sealant", surfaces = new[] { "Occlusal" }, note = (string?)null });
        Assert.Equal("Sealant", finding.GetProperty("condition").GetString());

        var original = defaults.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()).ToArray();
        using var restored = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path,
            new { flags = original, expectedVersion = chosen.GetProperty("version").GetGuid() });
        restored.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Treatment_RejectsForeignPatientAndCompetingBookings_AndRestoresCapacityAfterCancellation()
    {
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var other = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 11);
        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic care plan" });
        var planId = plan.GetProperty("id").GetGuid();
        var item = await PostAsync(provider, $"/api/v1/treatment-plans/{planId}/items", new
        {
            catalogId = Id(10, 4),
            toothNumber = 30,
            surfaces = new[] { "Occlusal" }
        });
        var itemId = item.GetProperty("id").GetGuid();
        Assert.Equal("250.00", item.GetProperty("quotedFee").GetString());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var catalog = await database.Procedures.SingleAsync(row => row.Id == Id(10, 4));
        catalog.Fee = 300;
        await database.SaveChangesAsync();
        var accepted = await PostAsync(desk, $"/api/v1/treatment-items/{itemId}/accept",
            new { expectedVersion = item.GetProperty("version").GetGuid() });
        Assert.Equal("Accepted", accepted.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, accepted.GetProperty("quotedFee").ValueKind);
        Assert.Equal(JsonValueKind.Null, accepted.GetProperty("toothNumber").ValueKind);
        var staffPlans = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/treatment-plans");
        Assert.Equal("Treatment plan", Assert.Single(staffPlans.EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(250m, (await database.TreatmentDecisions.SingleAsync(row => row.TreatmentItemId == itemId)).QuotedFee);

        var first = Booking(patient, itemId, 9);
        var second = Booking(patient, itemId, 11);
        using var wrongPatient = await SendAsync(desk, "/api/v1/appointments", Booking(Id(7, 12), itemId, 10));
        Assert.Equal(HttpStatusCode.Conflict, wrongPatient.StatusCode);
        var results = await Task.WhenAll(SendAsync(desk, "/api/v1/appointments", first), SendAsync(other, "/api/v1/appointments", second));
        using var winner = Assert.Single(results, item => item.StatusCode == HttpStatusCode.Created);
        using var loser = Assert.Single(results, item => item.StatusCode == HttpStatusCode.Conflict);
        var booked = await winner.Content.ReadFromJsonAsync<JsonElement>();
        var appointmentId = booked.GetProperty("id").GetGuid();
        Assert.Equal(itemId, Assert.Single(booked.GetProperty("treatments").EnumerateArray()).GetProperty("id").GetGuid());
        // A part due exactly at this fitting.
        var requirement = new DentalPMS.Api.Features.Manufacturing.FabricationRequirement
        {
            Id = Guid.NewGuid(),
            TreatmentItemId = itemId,
            DeliveryAppointmentId = appointmentId,
            RequiredBy = booked.GetProperty("scheduledStart").GetDateTimeOffset(),
            CompatibilityTag = "test"
        };
        requirement.Initialize(null, DateTimeOffset.UtcNow);
        database.FabricationRequirements.Add(requirement);
        await database.SaveChangesAsync();

        using var changePatient = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/appointments/{appointmentId}", new
        {
            patientId = Id(7, 12),
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart = At(12),
            expectedVersion = booked.GetProperty("version").GetGuid(),
            treatmentItemIds = Array.Empty<Guid>()
        });
        Assert.Equal(HttpStatusCode.Conflict, changePatient.StatusCode);

        using var moved = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/appointments/{appointmentId}", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart = At(13),
            expectedVersion = booked.GetProperty("version").GetGuid()
        });
        moved.EnsureSuccessStatusCode();
        var rescheduled = await moved.Content.ReadFromJsonAsync<JsonElement>();
        // Moving the fitting moves the part's due time with it.
        await using (var check = host.Services.CreateAsyncScope())
        {
            var due = await check.ServiceProvider.GetRequiredService<PmsDbContext>().FabricationRequirements.AsNoTracking()
                .SingleAsync(row => row.Id == requirement.Id);
            Assert.Equal(rescheduled.GetProperty("scheduledStart").GetDateTimeOffset(), due.RequiredBy);
        }

        Assert.True(Assert.Single(rescheduled.GetProperty("treatments").EnumerateArray()).GetProperty("active").GetBoolean());
        var cancelled = await PostAsync(desk, $"/api/v1/appointments/{appointmentId}/cancel",
            new { expectedVersion = rescheduled.GetProperty("version").GetGuid() });
        Assert.False(Assert.Single(cancelled.GetProperty("treatments").EnumerateArray()).GetProperty("active").GetBoolean());
        var work = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/treatment-items/unscheduled?patientId={patient}");
        Assert.Equal(itemId, Assert.Single(work.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        var rebooked = await PostAsync(desk, "/api/v1/appointments", first);
        await PostAsync(desk, $"/api/v1/appointments/{rebooked.GetProperty("id").GetGuid()}/no-show",
            new { expectedVersion = rebooked.GetProperty("version").GetGuid() });
        Assert.Equal(2, await database.AppointmentTreatments.CountAsync(row => row.TreatmentItemId == itemId &&
            row.ReleasedAt != null && row.ReleasedById != null));
    }

    [Fact]
    public async Task Proposal_RejectsUnrelatedFindingAndConcurrentDecisions()
    {
        using var provider = await host.SignInAsAsync("provider");
        using var deskOne = await host.SignInAsAsync("frontdesk");
        using var deskTwo = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 8);
        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Second synthetic plan" });
        var path = $"/api/v1/treatment-plans/{plan.GetProperty("id").GetGuid()}/items";
        var finding = await PostAsync(provider, $"/api/v1/patients/{Id(7, 9)}/findings",
            new { toothNumber = 30, condition = "Decay" });
        using var invalid = await SendAsync(provider, path, new
        {
            catalogId = Id(10, 4),
            toothNumber = 30,
            surfaces = new[] { "Occlusal" },
            findingId = finding.GetProperty("id").GetGuid()
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var item = await PostAsync(provider, path, new { catalogId = Id(10, 4), toothNumber = 30, surfaces = new[] { "Occlusal" } });
        var itemPath = $"/api/v1/treatment-items/{item.GetProperty("id").GetGuid()}";
        var expected = new { expectedVersion = item.GetProperty("version").GetGuid() };
        var results = await Task.WhenAll(SendAsync(deskOne, itemPath + "/accept", expected),
            SendAsync(deskTwo, itemPath + "/decline", expected));
        using var acceptedOrDeclined = Assert.Single(results, result => result.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(results, result => result.StatusCode == HttpStatusCode.Conflict);
    }

    private static object Booking(Guid patientId, Guid itemId, int hour)
    {
        return new
        {
            patientId,
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart = At(hour),
            treatmentItemIds = new[] { itemId }
        };
    }

    private static string At(int hour)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var monday = today.AddDays(8 - (int)today.DayOfWeek).AddHours(hour);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday, DateTimeKind.Unspecified), zone).ToString("O");
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object request)
    {
        return PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await SendAsync(client, path, request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
