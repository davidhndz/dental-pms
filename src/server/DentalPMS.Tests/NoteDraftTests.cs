using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DentalPMS.Tests;

public sealed class NoteDraftTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task Draft_CombinesTheTypesTemplateWithWhatTheVisitRecorded()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 8);
        var visit = await StartVisitAsync(desk, provider, patient);
        await PostAsync(provider, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = 19, condition = "Decay", surfaces = new[] { "Mesial", "Occlusal" }, note = "Soft dentin on explorer" });
        await PostAsync(provider, $"/api/v1/appointments/{IdOf(visit)}/performed-procedures",
            new { requestId = Guid.NewGuid(), catalogId = Id(10, 9) });

        var draft = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/appointments/{IdOf(visit)}/clinical-note/draft");
        var content = draft.GetProperty("content");
        Assert.Equal("Exam", draft.GetProperty("templateName").GetString());
        Assert.StartsWith("Chief complaint", content.GetProperty("subjective").GetString());
        Assert.Contains("Exam with", content.GetProperty("subjective").GetString());
        Assert.Contains("#19: decay (MO) — Soft dentin on explorer.", content.GetProperty("objective").GetString());
        Assert.Contains("Decay #19 MO", content.GetProperty("assessment").GetString());
        Assert.Contains("Completed ", content.GetProperty("plan").GetString());
        Assert.Contains(draft.GetProperty("sources").EnumerateArray(), item => item.GetString() == "1 completed procedure");

        var plain = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/appointments/{IdOf(visit)}/clinical-note/draft?noTemplate=true");
        Assert.StartsWith("Exam with", plain.GetProperty("content").GetProperty("subjective").GetString());
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("templateName").ValueKind);

        using var denied = await desk.GetAsync($"/api/v1/appointments/{IdOf(visit)}/clinical-note/draft");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Templates_AreKeptByTreatingStaff_WithUniqueNames_AndVersionChecks()
    {
        using var assistant = await host.SignInAsAsync("assistant");
        using var hygienist = await host.SignInAsAsync("hygienist");
        var request = new
        {
            name = "Sealants",
            appointmentTypeId = Id(9, 2),
            content = new { subjective = "Parent consent on file.", objective = "Teeth isolated with cotton rolls.", assessment = "", plan = "" },
            active = true,
            expectedVersion = (Guid?)null
        };
        using (var notAllowed = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post, "/api/v1/note-templates", request))
            Assert.Equal(HttpStatusCode.Forbidden, notAllowed.StatusCode);
        var created = await PostAsync(hygienist, "/api/v1/note-templates", request);
        using (var duplicate = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Post, "/api/v1/note-templates", request))
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var path = $"/api/v1/note-templates/{IdOf(created)}";
        var change = request with { name = "Sealants (child)", expectedVersion = created.GetProperty("version").GetGuid() };
        using (var updated = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Put, path, change))
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using (var stale = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Put, path, change))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        using (var deskList = await desk.GetAsync("/api/v1/note-templates"))
            Assert.Equal(HttpStatusCode.Forbidden, deskList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/note-templates")).StatusCode);
        var list = await assistant.GetFromJsonAsync<JsonElement>("/api/v1/note-templates");
        Assert.Contains(list.EnumerateArray(), item => item.GetProperty("name").GetString() == "Sealants (child)" &&
                                                       item.GetProperty("appointmentType").GetString() == "Hygiene");
    }

    private static async Task<JsonElement> StartVisitAsync(HttpClient desk, HttpClient provider, Guid patient)
    {
        var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timezone).Date;
        var nextMonday = today.AddDays(8 - (int)today.DayOfWeek).AddHours(10);
        var scheduledStart = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextMonday, DateTimeKind.Unspecified), timezone).ToString("O");
        var booked = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart
        });
        var path = $"/api/v1/appointments/{IdOf(booked)}";
        var checkedIn = await PostAsync(desk, path + "/check-in", new { expectedVersion = booked.GetProperty("version").GetGuid() });
        return await PostAsync(provider, path + "/start", new { expectedVersion = checkedIn.GetProperty("version").GetGuid() });
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Guid IdOf(JsonElement item) => item.GetProperty("id").GetGuid();
    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
