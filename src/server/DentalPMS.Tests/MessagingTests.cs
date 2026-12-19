using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class MessagingTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000009");

    [Fact]
    public async Task Reminder_ThenReplies_ConfirmQueueAndOptOut()
    {
        var clock = new TestClock { Now = new DateTimeOffset(2027, 3, 3, 17, 0, 0, TimeSpan.Zero) };
        Guid visitId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var patient = await database.Patients.SingleAsync(item => item.Id == Patient);
            patient.Phone = "555-0109";
            var visit = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = Patient,
                ProviderId = Id(4, 1),
                OperatoryId = Id(6, 1),
                AppointmentTypeId = Id(9, 1),
                ScheduledStart = clock.Now.AddHours(24),
                ScheduledEnd = clock.Now.AddHours(24.5)
            };
            visit.Initialize(null, clock.Now);
            database.Appointments.Add(visit);
            await database.SaveChangesAsync();
            visitId = visit.Id;
        }

        using var desk = await host.SignInAsAsync("frontdesk", clock);
        // No consent yet, so no reminder and no manual text.
        using var blocked = await Post(desk, $"/api/v1/patients/{Patient}/messages", new { body = "Hello" });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        using var consent = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/patients/{Patient}/contact-preferences",
            new { textConsent = true, emailConsent = false, source = "Asked at the desk" });
        consent.EnsureSuccessStatusCode();

        using (var first = await Post(desk, "/api/v1/messages/send-reminders", new { }))
            Assert.True((await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sent").GetInt32() >= 1);
        using (await Post(desk, "/api/v1/messages/send-reminders", new { })) { }
        var thread = await Thread(desk);
        var reminder = Assert.Single(thread.GetProperty("messages").EnumerateArray(), item => item.GetProperty("kind").GetString() == "Reminder");
        Assert.Contains("Reply C to confirm", reminder.GetProperty("body").GetString());

        using (await Post(desk, $"/api/v1/patients/{Patient}/messages/simulate-reply", new { body = " c " })) { }
        thread = await Thread(desk);
        Assert.Equal("Text reply", thread.GetProperty("nextVisit").GetProperty("confirmedVia").GetString());
        Assert.Contains(thread.GetProperty("messages").EnumerateArray(), item => item.GetProperty("kind").GetString() == "Confirmation");

        using (await Post(desk, $"/api/v1/patients/{Patient}/messages/simulate-reply", new { body = "Can I bring my son along?" })) { }
        var inbox = await desk.GetFromJsonAsync<JsonElement>("/api/v1/messages/inbox");
        Assert.Contains(inbox.GetProperty("threads").EnumerateArray(),
            item => item.GetProperty("patientId").GetGuid() == Patient && item.GetProperty("unread").GetInt32() == 1);

        // The reply confirmed the visit itself, not only the thread.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            Assert.NotNull((await database.Appointments.SingleAsync(item => item.Id == visitId)).ConfirmedAt);
        }

        using (await Post(desk, $"/api/v1/patients/{Patient}/messages/simulate-reply", new { body = "STOP" })) { }
        using var afterStop = await Post(desk, $"/api/v1/patients/{Patient}/messages", new { body = "Your crown is ready" });
        Assert.Equal(HttpStatusCode.Conflict, afterStop.StatusCode);
        Assert.Contains("STOP", (await afterStop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());

        using (await Post(desk, $"/api/v1/patients/{Patient}/messages/simulate-reply", new { body = "start" })) { }
        using var afterStart = await Post(desk, $"/api/v1/patients/{Patient}/messages", new { body = "Your crown is ready" });
        Assert.Equal(HttpStatusCode.OK, afterStart.StatusCode);
        thread = await Thread(desk);
        Assert.Contains(thread.GetProperty("messages").EnumerateArray(), item => item.GetProperty("kind").GetString() == "OptOut");
        Assert.DoesNotContain(thread.GetProperty("messages").EnumerateArray(), item => item.GetProperty("unread").GetBoolean());
    }

    [Fact]
    public async Task Billing_CannotMessagePatients()
    {
        using var billing = await host.SignInAsAsync("billing");
        Assert.Equal(HttpStatusCode.Forbidden, (await billing.GetAsync("/api/v1/messages/inbox")).StatusCode);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Task<JsonElement> Thread(HttpClient client) =>
        client.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{Patient}/messages");

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
