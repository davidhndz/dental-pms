using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ManufacturingTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private const string Production = "/api/v1/production";

    [Fact]
    public async Task FailedAttemptHoldsPrinterUntilRelease_AndReplacementRequiresAllReadinessActions()
    {
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
        }

        var clock = new ProductionClock();
        using var admin = await host.SignInAsAsync("admin", clock);
        using var desk = await host.SignInAsAsync("frontdesk", clock);
        var setup = await admin.GetFromJsonAsync<JsonElement>($"{Production}/setup");
        // The demo night guard prints on the Pro 2 class printer, the first one that takes its resin.
        var printer = setup.GetProperty("printers").EnumerateArray().First(item =>
            item.GetProperty("compatibilityTags").EnumerateArray().Any(tag => tag.GetString() == "night-guard-resin")).GetProperty("id").GetGuid();
        var station = setup.GetProperty("stations")[0].GetProperty("id").GetGuid();
        var staff = setup.GetProperty("staff").EnumerateArray().Single(item =>
            item.GetProperty("name").GetString() == "Practice Administrator").GetProperty("id").GetGuid();
        var clinicalStaff = setup.GetProperty("staff").EnumerateArray().Single(item =>
            item.GetProperty("name").GetString() == "Clinical Provider").GetProperty("id").GetGuid();
        var rows = await admin.GetFromJsonAsync<JsonElement>($"{Production}/jobs");
        var first = rows[0].GetProperty("job");
        var requirementId = first.GetProperty("fabricationRequirementId").GetGuid();
        var requirements = await admin.GetFromJsonAsync<JsonElement>($"{Production}/requirements");
        var requirement = requirements[0].GetProperty("requirement");
        Assert.Equal(requirementId, requirement.GetProperty("id").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, requirement.GetProperty("deliveryAppointmentId").ValueKind);

        // A Monday a week out, clear of the demo appointments the seed books on the next working days.
        var date = DateTimeOffset.UtcNow.Date.AddDays(7);
        while (date.DayOfWeek != DayOfWeek.Monday) date = date.AddDays(1);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(setup.GetProperty("timezone").GetString()!);
        var estimates = new { setup = 10, print = 45, unload = 5, postProcess = 20 };

        string At(int hour, int minute = 0) => TimeZoneInfo.ConvertTimeToUtc(date.AddHours(hour).AddMinutes(minute), zone).ToString("O");
        object Plan(JsonElement job, int hour, Guid? unloadStaff = null, string? unloadStart = null) => new
        {
            version = Version(job),
            printerId = printer,
            stationId = station,
            start = At(hour),
            setupStaffId = staff,
            unloadStaffId = unloadStaff ?? staff,
            postProcessStaffId = staff,
            estimates,
            unloadStart
        };

        using var clinicalVisit = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = "da100000-0000-4000-8007-000000000006",
            providerId = "da100000-0000-4000-8004-000000000001",
            operatoryId = "da100000-0000-4000-8006-000000000001",
            appointmentTypeId = "da100000-0000-4000-8009-000000000001",
            scheduledStart = At(9, 50),
            durationMinutes = 30
        });
        Assert.True(clinicalVisit.IsSuccessStatusCode, $"{clinicalVisit.StatusCode} {At(9, 50)} {await clinicalVisit.Content.ReadAsStringAsync()}");

        var deliveryId = requirement.GetProperty("deliveryAppointmentId").GetGuid();
        var deliveryBefore = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/appointments/{deliveryId}");
        using (var updateDue = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"{Production}/requirements/{requirementId}", new
        {
            treatmentItemId = requirement.GetProperty("treatmentItemId").GetGuid(),
            deliveryAppointmentId = deliveryId,
            requiredBy = At(10, 5),
            compatibilityTag = "night-guard-resin",
            version = Version(requirement)
        }))
        {
            Assert.True(updateDue.IsSuccessStatusCode, await updateDue.Content.ReadAsStringAsync());
            requirement = await updateDue.Content.ReadFromJsonAsync<JsonElement>();
        }

        using (var staffConflict = await Send(admin, Job(first, "schedule"), Plan(first, 9, clinicalStaff)))
            Assert.Equal(HttpStatusCode.Conflict, staffConflict.StatusCode);

        first = await PostOk(admin, Job(first, "schedule"), Plan(first, 9, clinicalStaff, At(10, 30)));
        var range = $"from={Uri.EscapeDataString(At(8))}&to={Uri.EscapeDataString(At(16))}";
        var timeline = await admin.GetFromJsonAsync<JsonElement>($"{Production}/timeline?{range}");
        var blocks = timeline.GetProperty("blocks").EnumerateArray().ToArray();
        Assert.Contains(blocks, block => block.GetProperty("kind").GetString() == "Clinical");
        var occupancy = Assert.Single(blocks, block => block.GetProperty("kind").GetString() == "Planned occupancy");
        Assert.Equal(DateTimeOffset.Parse(At(10, 35)), occupancy.GetProperty("end").GetDateTimeOffset());
        var print = Assert.Single(blocks, block => block.GetProperty("kind").GetString() == "Planned print");
        Assert.Equal(DateTimeOffset.Parse(At(9, 55)), print.GetProperty("end").GetDateTimeOffset());
        Assert.Equal(2, blocks.Count(block => block.GetProperty("kind").GetString() == "Post-processing"));
        Assert.Equal("Predicted readiness is after the deadline.",
            timeline.GetProperty("milestones")[0].GetProperty("risk").GetString());
        var deliveryAfter = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/appointments/{deliveryId}");
        Assert.Equal(deliveryBefore.GetProperty("version").GetGuid(), deliveryAfter.GetProperty("version").GetGuid());
        Assert.Equal(deliveryBefore.GetProperty("scheduledStart").GetString(), deliveryAfter.GetProperty("scheduledStart").GetString());

        using (var unauthorized = await Send(desk, Job(first, "start-setup"), new { version = Version(first) }))
            Assert.Equal(HttpStatusCode.Conflict, unauthorized.StatusCode);
        await PostOk(admin, $"requirements/{requirementId}/confirm-input", new { version = Version(requirement) });
        using (var unauthorized = await Send(desk, Job(first, "start-setup"), new { version = Version(first) }))
            Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);

        clock.Now = TimeZoneInfo.ConvertTimeToUtc(date.AddHours(9), zone);
        using var renewed = await PmsTestHost.SignInAsync(admin, "admin");
        renewed.EnsureSuccessStatusCode();
        first = await Act(admin, first, "start-setup");
        first = await Act(admin, first, "start-print");
        first = await PostOk(admin, Job(first, "fail"), new { version = Version(first), reason = "Synthetic failure" });
        Assert.Equal("Failed", first.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("actualReleaseAt").ValueKind);

        var replacement = await PostOk(admin, "jobs", new { requirementId, estimates });
        Assert.Equal(2, replacement.GetProperty("attemptNumber").GetInt32());
        using (var printerConflict = await Send(admin, Job(replacement, "schedule"), Plan(replacement, 10)))
            Assert.Equal(HttpStatusCode.Conflict, printerConflict.StatusCode);
        replacement = await PostOk(admin, Job(replacement, "schedule"), Plan(replacement, 12));
        clock.Now = TimeZoneInfo.ConvertTimeToUtc(date.AddHours(12), zone);
        using (var occupied = await Send(admin, Job(replacement, "start-setup"), new { version = Version(replacement) }))
            Assert.Equal(HttpStatusCode.Conflict, occupied.StatusCode);
        timeline = await admin.GetFromJsonAsync<JsonElement>($"{Production}/timeline?{range}");
        Assert.Contains(timeline.GetProperty("alerts").EnumerateArray(), item =>
            item.GetProperty("reason").GetString()!.Contains("Blocked by an attempt", StringComparison.Ordinal));

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var firstId = first.GetProperty("id").GetGuid();
            Assert.True(await database.Reservations.AnyAsync(item => item.PrintJobId == firstId && item.ReleasedAt == null));
            var replacementId = replacement.GetProperty("id").GetGuid();
            var direct = await database.PrintJobs.SingleAsync(item => item.Id == replacementId);
            direct.ActualSetupAt = DateTimeOffset.UtcNow;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
            Assert.Equal("ux_print_job_occupied_printer", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
        }

        first = await Act(admin, first, "release");
        Assert.Equal("Failed", first.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("actualReleaseAt").ValueKind);
        replacement = await Act(admin, replacement, "start-setup");
        replacement = await Act(admin, replacement, "start-print");
        clock.Now = clock.Now.AddMinutes(55);
        replacement = await Act(admin, replacement, "finish-print");
        using (var skipped = await Send(admin, Job(replacement, "confirm-ready"), new { version = Version(replacement) }))
            Assert.Equal(HttpStatusCode.Conflict, skipped.StatusCode);
        replacement = await Act(admin, replacement, "start-unload");
        clock.Now = clock.Now.AddMinutes(5);
        replacement = await Act(admin, replacement, "release");
        replacement = await Act(admin, replacement, "start-post-process");
        replacement = await Act(admin, replacement, "confirm-ready");
        Assert.Equal("Ready", replacement.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, replacement.GetProperty("actualReadyAt").ValueKind);
    }

    [Fact]
    public async Task ReservationWithoutOwnerIsRejectedByPostgres()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var resource = await database.Staff.Select(item => item.ResourceId).FirstAsync();
        var start = DateTimeOffset.UtcNow;
        database.Reservations.Add(new ResourceReservation
        {
            Id = Guid.NewGuid(),
            ResourceId = resource,
            StartAt = start,
            EndAt = start.AddMinutes(5)
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
        Assert.Equal("ck_reservation_one_owner", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
    }

    private sealed class ProductionClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static Guid Version(JsonElement row) => row.GetProperty("version").GetGuid();

    private static string Job(JsonElement row, string action) => $"jobs/{row.GetProperty("id").GetGuid()}/{action}";

    private static Task<JsonElement> Act(HttpClient client, JsonElement row, string action)
        => PostOk(client, Job(row, action), new { version = Version(row) });

    private static Task<HttpResponseMessage> Send(HttpClient client, string path, object body)
        => PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"{Production}/{path}", body);

    private static async Task<JsonElement> PostOk(HttpClient client, string path, object body)
    {
        using var response = await Send(client, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
