using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace DentalPMS.Tests;

public sealed class RecallAndCheckoutTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Cleaning = Id(51, 1);

    [Fact]
    public async Task CompletingACleaning_SetsTheNextRecall_AndCheckoutShowsTheVisit()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 5);
        var visit = await StartVisitAsync(desk, provider, patient, Monday(9), Id(4, 1));
        await PostAsync(provider, $"/api/v1/appointments/{IdOf(visit)}/performed-procedures",
            new { requestId = Guid.NewGuid(), catalogId = Id(10, 3) }); // D1110 adult cleaning

        var recalls = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/recalls");
        var cleaning = recalls.EnumerateArray().Single(item => item.GetProperty("recallTypeId").GetGuid() == Cleaning);
        var done = DateOnly.Parse(cleaning.GetProperty("lastDoneOn").GetString()!);
        Assert.Equal(done.AddMonths(6), DateOnly.Parse(cleaning.GetProperty("dueOn").GetString()!));
        Assert.Equal("Not due", cleaning.GetProperty("status").GetString());

        var checkout = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/appointments/{IdOf(visit)}/checkout");
        var line = Assert.Single(checkout.GetProperty("procedures").EnumerateArray());
        Assert.Equal("D1110", line.GetProperty("code").GetString());
        Assert.Equal("110.00", checkout.GetProperty("todayFees").GetString());
        Assert.Equal("110.00", checkout.GetProperty("familyAmountDue").GetString());
        // The next cleaning is suggested around its due date, with real open times.
        var next = checkout.GetProperty("nextVisit");
        Assert.Equal(Cleaning, next.GetProperty("recallTypeId").GetGuid());
        Assert.NotEmpty(next.GetProperty("slots").EnumerateArray());
        var first = DateTimeOffset.Parse(next.GetProperty("slots")[0].GetProperty("start").GetString()!);
        Assert.True(DateOnly.FromDateTime(first.UtcDateTime) >= done.AddMonths(6).AddDays(-15));
    }

    [Fact]
    public async Task RecallList_ShowsWhoIsDue_AndDropsThemOnceBooked()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 6);
        var overdue = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20);
        using var set = await Send(desk, HttpMethod.Put, $"/api/v1/patients/{patient}/recalls/{Cleaning}",
            new { dueOn = overdue, paused = false, note = "Synthetic recall" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);

        var list = await desk.GetFromJsonAsync<JsonElement>("/api/v1/recalls?days=30");
        var row = list.EnumerateArray().Single(item => item.GetProperty("patientId").GetGuid() == patient);
        Assert.Equal("Overdue", row.GetProperty("status").GetString());
        Assert.True(row.GetProperty("daysOverdue").GetInt32() >= 19);

        await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = Id(6, 2),
            appointmentTypeId = Id(9, 2),
            scheduledStart = Monday(13)
        });
        var after = await desk.GetFromJsonAsync<JsonElement>("/api/v1/recalls?days=30");
        Assert.DoesNotContain(after.EnumerateArray(), item => item.GetProperty("patientId").GetGuid() == patient);
        var withBooked = await desk.GetFromJsonAsync<JsonElement>("/api/v1/recalls?days=30&includeBooked=true");
        Assert.Equal("Booked", withBooked.EnumerateArray().Single(item => item.GetProperty("patientId").GetGuid() == patient)
            .GetProperty("status").GetString());

        // Pausing takes a patient off the list altogether.
        await Send(desk, HttpMethod.Put, $"/api/v1/patients/{patient}/recalls/{Cleaning}", new { dueOn = overdue, paused = true, note = (string?)null });
        var paused = await desk.GetFromJsonAsync<JsonElement>("/api/v1/recalls?days=30&includeBooked=true");
        Assert.DoesNotContain(paused.EnumerateArray(), item => item.GetProperty("patientId").GetGuid() == patient);
    }

    [Fact]
    public async Task HygieneVisit_HoldsTheDoctorOnlyForTheExam()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        // A 60-minute hygiene visit with the second doctor examining 40 minutes in, for 10 minutes.
        var hygiene = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = Id(7, 8),
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 2),
            scheduledStart = Monday(10),
            durationMinutes = 60,
            examProviderId = Id(4, 2),
            examOffsetMinutes = 40,
            examMinutes = 10
        });
        var exam = hygiene.GetProperty("exam");
        Assert.Equal(Id(4, 2), exam.GetProperty("providerId").GetGuid());
        Assert.Equal(DateTimeOffset.Parse(Monday(10)).AddMinutes(40), exam.GetProperty("start").GetDateTimeOffset());

        // The doctor is free for the rest of that hour, but not during the exam.
        using var clash = await Send(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = Id(7, 9),
            providerId = Id(4, 2),
            operatoryId = Id(6, 2),
            appointmentTypeId = Id(9, 1),
            scheduledStart = Monday(10, 30),
            durationMinutes = 20
        });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        using var fits = await Send(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = Id(7, 9),
            providerId = Id(4, 2),
            operatoryId = Id(6, 2),
            appointmentTypeId = Id(9, 1),
            scheduledStart = Monday(10),
            durationMinutes = 30
        });
        Assert.Equal(HttpStatusCode.Created, fits.StatusCode);

        // An exam that runs past the end of the visit, or by the visit's own provider, is refused.
        using var tooLate = await Send(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = Id(7, 10),
            providerId = Id(4, 1),
            operatoryId = Id(6, 2),
            appointmentTypeId = Id(9, 2),
            scheduledStart = Monday(14),
            durationMinutes = 45,
            examProviderId = Id(4, 2),
            examOffsetMinutes = 40,
            examMinutes = 10
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooLate.StatusCode);
        using var self = await Send(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = Id(7, 10),
            providerId = Id(4, 1),
            operatoryId = Id(6, 2),
            appointmentTypeId = Id(9, 2),
            scheduledStart = Monday(14),
            durationMinutes = 45,
            examProviderId = Id(4, 1),
            examOffsetMinutes = 10
        });
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
    }

    [Fact]
    public async Task RecallTypes_AreEditedByAdministratorsOnly()
    {
        using var admin = await host.SignInAsAsync("admin");
        var created = await PostAsync(admin, "/api/v1/recall-types",
            new { name = "Synthetic fluoride", intervalMonths = 6, codes = "d1206", appointmentTypeId = (Guid?)null, active = true, version = (Guid?)null });
        Assert.Equal("D1206", created.GetProperty("codes")[0].GetString());
        using var bad = await Send(admin, HttpMethod.Post, "/api/v1/recall-types",
            new { name = "Bad", intervalMonths = 0, codes = "", appointmentTypeId = (Guid?)null, active = true, version = (Guid?)null });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using var desk = await host.SignInAsAsync("frontdesk");
        using var denied = await Send(desk, HttpMethod.Post, "/api/v1/recall-types",
            new { name = "Desk", intervalMonths = 6, codes = "D1110", appointmentTypeId = (Guid?)null, active = true, version = (Guid?)null });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    /// <summary>A time on the Monday after next, in the practice's timezone.</summary>
    private static string Monday(int hour, int minute = 0)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var local = today.AddDays(8 - (int)today.DayOfWeek + 7).AddHours(hour).AddMinutes(minute);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone).ToString("O");
    }

    private static async Task<JsonElement> StartVisitAsync(HttpClient desk, HttpClient provider, Guid patient, string start, Guid providerId)
    {
        var booked = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId,
            operatoryId = Id(6, 3),
            appointmentTypeId = Id(9, 2),
            scheduledStart = start
        });
        var path = $"/api/v1/appointments/{IdOf(booked)}";
        var checkedIn = await PostAsync(desk, path + "/check-in", new { expectedVersion = booked.GetProperty("version").GetGuid() });
        return await PostAsync(provider, path + "/start", new { expectedVersion = checkedIn.GetProperty("version").GetGuid() });
    }

    private static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();
    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, method, path, body);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await Send(client, HttpMethod.Post, path, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
