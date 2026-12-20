using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class CloseDayTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task CloseDay_ListsOpenItems_NeedsANoteToCloseAnyway_AndClosesOnce()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var assistant = await host.SignInAsAsync("assistant");
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        var midnight = today.ToDateTime(TimeOnly.MinValue);
        var start = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).AddMinutes(1).ToUniversalTime();
        var patient = Id(7, 11);

        // A visit early today that nobody checked in or marked: the day can't close quietly with it.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var visit = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = patient,
                ProviderId = Id(4, 2),
                OperatoryId = Id(6, 2),
                AppointmentTypeId = Id(9, 1),
                ScheduledStart = start,
                ScheduledEnd = start.AddMinutes(1)
            };
            visit.Initialize(Id(1, 1), DateTimeOffset.UtcNow);
            database.Appointments.Add(visit);
            await database.SaveChangesAsync();
        }

        using (var denied = await assistant.GetAsync("/api/v1/close-day"))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var future = await admin.GetAsync($"/api/v1/close-day?day={today.AddDays(1):yyyy-MM-dd}"))
            Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);

        // A cash payment and its reversal net to nothing under Cash, not a negative "Other".
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var paid = Guid.NewGuid();
            database.LedgerTransactions.AddRange(
                new DentalPMS.Api.Features.Billing.LedgerTransaction
                {
                    Id = paid,
                    PatientId = patient,
                    Type = DentalPMS.Api.Features.Billing.LedgerKind.Payment,
                    Amount = 40m,
                    Description = "Cash",
                    PaymentMethod = DentalPMS.Api.Features.Billing.PaymentMethod.Cash,
                    TransactionAt = start.AddMinutes(5),
                    RecordedAt = DateTimeOffset.UtcNow,
                    RecordedById = Id(1, 1),
                    RequestId = Guid.NewGuid(),
                    RequestFingerprint = "test"
                },
                new DentalPMS.Api.Features.Billing.LedgerTransaction
                {
                    Id = Guid.NewGuid(),
                    PatientId = patient,
                    Type = DentalPMS.Api.Features.Billing.LedgerKind.PaymentReversal,
                    Amount = 40m,
                    Description = "Reversed",
                    ReferenceTransactionId = paid,
                    TransactionAt = start.AddMinutes(6),
                    RecordedAt = DateTimeOffset.UtcNow,
                    RecordedById = Id(1, 1),
                    RequestId = Guid.NewGuid(),
                    RequestFingerprint = "test"
                });
            await database.SaveChangesAsync();
        }

        var day = await admin.GetFromJsonAsync<JsonElement>("/api/v1/close-day");
        var methods = day.GetProperty("totals").GetProperty("collectionsByMethod");
        Assert.False(methods.TryGetProperty("Other", out _));
        Assert.Equal(0m, methods.GetProperty("Cash").GetDecimal());
        Assert.Equal(today.ToString("yyyy-MM-dd"), day.GetProperty("day").GetString());
        Assert.Contains(day.GetProperty("items").EnumerateArray(), item =>
            item.GetProperty("kind").GetString() == "visit-unmarked" && item.GetProperty("patientId").GetGuid() == patient &&
            item.GetProperty("blocking").GetBoolean());

        var request = new { day = today.ToString("yyyy-MM-dd"), note = (string?)null, acknowledgeOpenItems = false };
        using (var blocked = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/close-day", request))
        {
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Contains("DAY_HAS_OPEN_ITEMS", await blocked.Content.ReadAsStringAsync());
        }

        using (var noNote = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/close-day",
                   request with { acknowledgeOpenItems = true }))
            Assert.Equal(HttpStatusCode.Conflict, noNote.StatusCode);

        using var closed = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/close-day",
            request with { acknowledgeOpenItems = true, note = "Patient called; rebooking Monday." });
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var info = (await closed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("closed");
        Assert.True(info.GetProperty("openItems").GetInt32() >= 1);
        Assert.Equal("Patient called; rebooking Monday.", info.GetProperty("note").GetString());

        using (var again = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/close-day",
                   request with { acknowledgeOpenItems = true, note = "Again" }))
            Assert.Contains("DAY_ALREADY_CLOSED", await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FollowUp_ListsThePatientsBehindEachNumber_WithTheNextStep()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        using (var denied = await desk.GetAsync("/api/v1/reports/follow-up"))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        // A lab case accepted three days ago and still not sent shows up as a risk.
        var lab = await PostAsync(admin, "/api/v1/labs", new { name = "Follow-up Lab", turnaroundDays = 5, active = true });
        var created = await PostAsync(desk, "/api/v1/lab-cases",
            new { patientId = Id(7, 12), labId = lab.GetProperty("id").GetGuid(), description = "Partial denture (lab)" });
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var stored = await database.LabCases.FindAsync(created.GetProperty("id").GetGuid());
            database.Entry(stored!).Property("CreatedAt").CurrentValue = DateTimeOffset.UtcNow.AddDays(-3);
            await database.SaveChangesAsync();
        }

        var lists = await admin.GetFromJsonAsync<JsonElement>("/api/v1/reports/follow-up");
        var keys = lists.EnumerateArray().Select(item => item.GetProperty("key").GetString()).ToList();
        Assert.Equal(["accepted-unbooked", "balance-90", "claims-30", "no-show", "notes-unsigned", "lab-risk"], keys);
        var labs = lists.EnumerateArray().Single(item => item.GetProperty("key").GetString() == "lab-risk");
        var row = Assert.Single(labs.GetProperty("rows").EnumerateArray(), item => item.GetProperty("patientId").GetGuid() == Id(7, 12));
        Assert.Equal("Open production", row.GetProperty("actionLabel").GetString());
        Assert.Equal(labs.GetProperty("rows").GetArrayLength(), labs.GetProperty("count").GetInt32());
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
