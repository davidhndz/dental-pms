using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Labs;
using Xunit;

namespace DentalPMS.Tests;

public sealed class LabCaseTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task LabCase_MovesThroughSentReceivedDelivered_AndFlagsAFittingTooSoon()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        var patient = Id(7, 10);

        using (var notAdmin = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/labs",
                   new { name = "Front desk lab", turnaroundDays = 5, active = true }))
            Assert.Equal(HttpStatusCode.Forbidden, notAdmin.StatusCode);
        var lab = await PostAsync(admin, "/api/v1/labs", new { name = "Quick Test Lab", phone = "555-0100", turnaroundDays = 5, active = true });

        // A fitting tomorrow can't be met by a five-working-day lab.
        var fitting = await BookAsync(desk, patient, DateTimeOffset.UtcNow.AddDays(1));
        var created = await PostAsync(desk, "/api/v1/lab-cases", new
        {
            patientId = patient,
            labId = IdOf(lab),
            description = "Night guard (lab)",
            deliveryAppointmentId = IdOf(fitting)
        });
        Assert.Equal("ToSend", created.GetProperty("status").GetString());
        Assert.Contains("runs past the fitting", created.GetProperty("risk").GetString());

        using (var early = await Act(desk, created, "receive"))
            Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var sent = await ReadAsync(await Act(desk, created, "send"));
        Assert.Equal("Sent", sent.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, sent.GetProperty("sentAt").ValueKind);
        using (var stale = await Act(desk, created, "receive"))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var received = await ReadAsync(await Act(desk, sent, "receive"));
        Assert.Equal(JsonValueKind.Null, received.GetProperty("risk").ValueKind);
        Assert.Equal("Fit at the booked visit", received.GetProperty("next").GetString());
        var delivered = await ReadAsync(await Act(desk, received, "deliver"));
        Assert.Equal("Delivered", delivered.GetProperty("status").GetString());

        var open = await desk.GetFromJsonAsync<JsonElement>("/api/v1/lab-cases");
        Assert.DoesNotContain(open.EnumerateArray(), item => item.GetProperty("id").GetGuid() == IdOf(created));
        var history = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/lab-cases?patientId={patient}");
        Assert.Contains(history.EnumerateArray(), item => item.GetProperty("id").GetGuid() == IdOf(created));
    }

    [Fact]
    public void Risk_FlagsOverdueWork_AndIgnoresWorkAlreadyBack()
    {
        var now = DateTimeOffset.UtcNow;
        var overdue = new LabCase { Description = "Crown", Status = LabCaseStatus.Sent, DueBack = now.AddHours(-2) };
        Assert.Contains("Overdue", LabCaseEndpoints.Risk(overdue, null, now));
        var back = new LabCase { Description = "Crown", Status = LabCaseStatus.Received, DueBack = now.AddDays(-3) };
        Assert.Null(LabCaseEndpoints.Risk(back, now.AddHours(2), now));
        var tight = new LabCase { Description = "Crown", Status = LabCaseStatus.Sent, DueBack = now.AddDays(4) };
        Assert.Contains("too close", LabCaseEndpoints.Risk(tight, now.AddDays(4).AddHours(6), now));
        Assert.Null(LabCaseEndpoints.Risk(tight, now.AddDays(8), now));
    }

    private static async Task<JsonElement> BookAsync(HttpClient desk, Guid patient, DateTimeOffset after)
    {
        var search = await desk.GetFromJsonAsync<JsonElement>(
            $"/api/v1/availability/next?patientId={patient}&appointmentTypeId={Id(9, 4)}&providerId={Id(4, 1)}" +
            $"&from={Uri.EscapeDataString(after.ToString("O"))}&days=14&limit=1");
        var slot = search.GetProperty("slots")[0];
        return await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = slot.GetProperty("operatoryId").GetGuid(),
            appointmentTypeId = Id(9, 4),
            scheduledStart = slot.GetProperty("start").GetString()
        });
    }

    private static Task<HttpResponseMessage> Act(HttpClient client, JsonElement item, string action) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"/api/v1/lab-cases/{IdOf(item)}/{action}",
            new { expectedVersion = item.GetProperty("version").GetGuid() });

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request) =>
        await ReadAsync(await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request));

    private static Guid IdOf(JsonElement item) => item.GetProperty("id").GetGuid();
    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
