using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class IntakeTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000010");

    [Fact]
    public async Task VisitPage_ConfirmsAndSendsIntake_ThatStaffReviewBeforeItChangesTheRecord()
    {
        Guid visitId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var now = DateTimeOffset.UtcNow;
            var visit = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = Patient,
                ProviderId = Id(4, 1),
                OperatoryId = Id(6, 2),
                AppointmentTypeId = Id(9, 1),
                ScheduledStart = now.AddDays(5),
                ScheduledEnd = now.AddDays(5).AddMinutes(30)
            };
            visit.Initialize(null, now);
            database.Appointments.Add(visit);
            await database.SaveChangesAsync();
            visitId = visit.Id;
        }

        using var desk = await host.SignInAsAsync("frontdesk");
        using var created = await Post(desk, $"/api/v1/appointments/{visitId}/visit-link", new { });
        var path = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("path").GetString()!;
        Assert.StartsWith("/visit/", path);

        // The patient has no account: a plain client with only the link.
        using var phone = host.CreateClient();
        var page = await phone.GetFromJsonAsync<JsonElement>($"/api/v1{path}");
        Assert.True(page.GetProperty("canConfirm").GetBoolean());
        Assert.False(page.GetProperty("confirmed").GetBoolean());
        Assert.False(page.TryGetProperty("lastName", out _));
        using (var confirm = await Post(phone, $"/api/v1{path}/confirm", new { }))
            Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        using var unsigned = await Post(phone, $"/api/v1{path}/intake", new { allergies = new[] { "Latex" }, signatureName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, unsigned.StatusCode);
        using (var sent = await Post(phone, $"/api/v1{path}/intake",
                   new { phone = "555-0110", allergies = new[] { "Latex" }, medications = new[] { "Lisinopril 10 mg" }, textConsent = true, signatureName = "Synthetic Patient" }))
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync("/api/v1/visit/not-a-real-link-token-000000")).StatusCode);

        var pending = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{Patient}/intake");
        var form = Assert.Single(pending.EnumerateArray());
        Assert.True(form.GetProperty("phoneChanged").GetBoolean());
        Assert.Equal(2, form.GetProperty("history").GetArrayLength());
        var formId = form.GetProperty("id").GetGuid();
        var seen = form.GetProperty("submittedAt").GetDateTimeOffset();
        // A version the reviewer never saw is refused, so item positions can't point at different answers.
        using (var stale = await Post(desk, $"/api/v1/intake/{formId}/apply",
                   new { contact = true, historyItems = new[] { 0 }, submittedAt = seen.AddSeconds(-5) }))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // The front desk cannot put health history into the clinical record.
        using (var refused = await Post(desk, $"/api/v1/intake/{formId}/apply", new { contact = true, historyItems = new[] { 0 }, submittedAt = seen }))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var hygienist = await host.SignInAsAsync("hygienist");
        using (var applied = await Post(hygienist, $"/api/v1/intake/{formId}/apply", new { contact = true, historyItems = new[] { 0 }, submittedAt = seen }))
            Assert.Equal(HttpStatusCode.NoContent, applied.StatusCode);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            Assert.Equal("555-0110", (await database.Patients.SingleAsync(item => item.Id == Patient)).Phone);
            Assert.True(await database.MedicalHistory.AnyAsync(item => item.PatientId == Patient && item.Text == "Latex"));
            Assert.False(await database.MedicalHistory.AnyAsync(item => item.PatientId == Patient && item.Text == "Lisinopril 10 mg"));
            Assert.Equal("Visit page", (await database.Appointments.SingleAsync(item => item.Id == visitId)).ConfirmedVia);
        }

        using (await Post(desk, $"/api/v1/appointments/{visitId}/visit-link/revoke", new { })) { }
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"/api/v1{path}")).StatusCode);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
