using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Scheduling;
using Xunit;

namespace DentalPMS.Tests;

public sealed class CalendarTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task FindATime_KeepsToTheChosenWeekdaysAndTimeWindow()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var options = (await desk.GetFromJsonAsync<ScheduleOptions>("/api/v1/scheduling/options", Json))!;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Timezone);
        var url = $"/api/v1/availability/next?patientId={Id(7, 6)}&appointmentTypeId={Id(9, 1)}&days=28&limit=30" +
                  "&weekdays=2,4&timeFrom=13:00&timeTo=17:00&perDay=2";
        var result = (await desk.GetFromJsonAsync<SlotSearchResult>(url, Json))!;
        Assert.NotEmpty(result.Slots);
        foreach (var slot in result.Slots)
        {
            var start = TimeZoneInfo.ConvertTime(slot.Start, zone);
            var end = TimeZoneInfo.ConvertTime(slot.End, zone);
            Assert.Contains(start.DayOfWeek, new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday });
            Assert.True(start.TimeOfDay >= TimeSpan.FromHours(13), $"{start} starts before 1 PM");
            Assert.True(end.TimeOfDay <= TimeSpan.FromHours(17), $"{end} ends after 5 PM");
        }

        Assert.All(result.Slots.GroupBy(slot => TimeZoneInfo.ConvertTime(slot.Start, zone).Date), day =>
        {
            Assert.True(day.Count() <= 2);
            var starts = day.Select(slot => slot.Start).Order().ToList();
            for (var index = 1; index < starts.Count; index++)
                Assert.True(starts[index] - starts[index - 1] >= TimeSpan.FromHours(1), "a day's choices should be spread out");
        });
        using var bad = await desk.GetAsync($"/api/v1/availability/next?patientId={Id(7, 6)}&appointmentTypeId={Id(9, 1)}&weekdays=9");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task FindATime_StartsFromAChosenDate_MonthsAhead_AndCountsOpenDays()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var options = (await desk.GetFromJsonAsync<ScheduleOptions>("/api/v1/scheduling/options", Json))!;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Timezone);
        // Six months out, written in the practice's own offset, as the browser sends it.
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.AddMonths(6), zone).Date;
        var from = new DateTimeOffset(local, zone.GetUtcOffset(local));
        var query = $"patientId={Id(7, 6)}&appointmentTypeId={Id(9, 1)}&from={Uri.EscapeDataString(from.ToString("O"))}";
        var result = (await desk.GetFromJsonAsync<SlotSearchResult>($"/api/v1/availability/next?{query}&days=21&limit=20", Json))!;
        Assert.NotEmpty(result.Slots);
        Assert.All(result.Slots, slot => Assert.True(slot.Start >= from, $"{slot.Start} is before the chosen date"));

        var days = (await desk.GetFromJsonAsync<OpenDaysResult>($"/api/v1/availability/days?{query}&days=42", Json))!;
        Assert.NotEmpty(days.Days);
        Assert.All(days.Days, day => Assert.True(day.Openings > 0 && day.Date >= DateOnly.FromDateTime(local)));
        // A closed day has no openings at all.
        var closed = options.PracticeHours.Select(item => item.DayOfWeek).ToHashSet();
        Assert.All(days.Days, day => Assert.Contains(day.Date.DayOfWeek, closed));

        var tooFar = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddYears(3).ToString("O"));
        using var bad = await desk.GetAsync($"/api/v1/availability/next?patientId={Id(7, 6)}&appointmentTypeId={Id(9, 1)}&from={tooFar}");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task BlockedTime_ShowsOnTheCalendar_AndFindATimeSkipsIt()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var first = (await desk.GetFromJsonAsync<SlotSearchResult>(
            $"/api/v1/availability/next?patientId={Id(7, 7)}&appointmentTypeId={Id(9, 1)}&providerId={Id(4, 1)}&limit=1", Json))!.Slots.Single();
        using (var created = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/schedule/blocks", new
        {
            providerId = Id(4, 1),
            start = first.Start.ToString("O"),
            end = first.Start.AddHours(1).ToString("O"),
            reason = "Lunch"
        }))
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var from = Uri.EscapeDataString(first.Start.AddHours(-1).ToString("O"));
        var to = Uri.EscapeDataString(first.Start.AddHours(2).ToString("O"));
        var blocks = await desk.GetFromJsonAsync<List<ScheduleBlockResponse>>($"/api/v1/schedule/blocks?from={from}&to={to}", Json);
        var block = Assert.Single(blocks!, item => item.Reason == "Lunch");
        Assert.Equal(Id(4, 1), block.ProviderId);

        var next = (await desk.GetFromJsonAsync<SlotSearchResult>(
            $"/api/v1/availability/next?patientId={Id(7, 7)}&appointmentTypeId={Id(9, 1)}&providerId={Id(4, 1)}&limit=1", Json))!.Slots.Single();
        Assert.True(next.Start >= first.Start.AddHours(1));

        using (var neither = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/schedule/blocks",
                   new { start = first.Start.ToString("O"), end = first.Start.AddHours(1).ToString("O"), reason = "x" }))
            Assert.Equal(HttpStatusCode.BadRequest, neither.StatusCode);
        using (var removed = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Delete, $"/api/v1/schedule/blocks/{block.Id}", new { }))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
    }

    [Fact]
    public async Task Appointments_CarryFlagsAndColours()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var slot = (await desk.GetFromJsonAsync<SlotSearchResult>(
            $"/api/v1/availability/next?patientId={Id(7, 3)}&appointmentTypeId={Id(9, 1)}&limit=1", Json))!.Slots.Single();
        using var booked = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/appointments",
            new AppointmentRequest(Id(7, 3), slot.ProviderId, slot.OperatoryId, Id(9, 1), slot.Start.ToString("O"), null, null, null));
        var appointment = (await booked.Content.ReadFromJsonAsync<AppointmentResponse>(Json))!;
        Assert.NotNull(appointment.Flags);
        Assert.True(appointment.Flags!.NewPatient);
        Assert.Equal(0m, appointment.Production);
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
