using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class SchedulingTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Bookings_RejectEachResourceOverlap_AndAllowAdjacentSlots()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var request = Request(0) with { PatientId = Id(7, 12) };
        var first = await BookAsync(desk, request);

        var conflicts = new[]
        {
            request with { ProviderId = Id(4, 2), OperatoryId = Id(6, 2) },
            request with { PatientId = Id(7, 2), OperatoryId = Id(6, 2) },
            request with { PatientId = Id(7, 2), ProviderId = Id(4, 2) }
        };
        foreach (var conflict in conflicts)
        {
            using var result = await SendAsync(desk, HttpMethod.Post, "/api/v1/appointments", conflict);
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        }

        var adjacent = await BookAsync(desk, request with { ScheduledStart = first.ScheduledEnd.ToString("O") });
        Assert.Equal(first.ScheduledEnd, adjacent.ScheduledStart);

        var range = $"from={Uri.EscapeDataString(first.ScheduledStart.ToString("O"))}&to={Uri.EscapeDataString(adjacent.ScheduledEnd.ToString("O"))}";
        var calendar = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/appointments?{range}&pageSize=1");
        Assert.True(calendar.GetProperty("hasMore").GetBoolean());
        Assert.Equal(first.Id, Assert.Single(calendar.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var history = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{first.PatientId}/appointments");
        Assert.Equal(first.Id, history.GetProperty("next").GetProperty("id").GetGuid());
        Assert.Equal(adjacent.Id, history.GetProperty("recent")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task ConcurrentBooking_ProducesOneWinner_AndDatabaseIndependentlyEnforcesExclusion()
    {
        using var deskOne = await host.SignInAsAsync("frontdesk");
        using var deskTwo = await host.SignInAsAsync("frontdesk");
        var request = Request(1);
        var results = await Task.WhenAll(
            SendAsync(deskOne, HttpMethod.Post, "/api/v1/appointments", request),
            SendAsync(deskTwo, HttpMethod.Post, "/api/v1/appointments", request));
        using var winner = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Created);
        using var loser = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        var appointment = Assert.IsType<AppointmentResponse>(await winner.Content.ReadFromJsonAsync<AppointmentResponse>(Json));

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var held = await database.Reservations.Where(item => item.AppointmentId == appointment.Id).ToListAsync();
        Assert.Equal(3, held.Count);
        database.Reservations.Add(new ResourceReservation
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            ResourceId = held[0].ResourceId,
            StartAt = held[0].StartAt.AddMinutes(5),
            EndAt = held[0].EndAt
        });
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact]
    public async Task FailedReschedule_RollsBackReleasesAndKeepsOriginalSlot()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var request = Request(2);
        var first = await BookAsync(desk, request);
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        await database.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION reject_test_move() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF EXTRACT(HOUR FROM NEW.start_at AT TIME ZONE 'America/Los_Angeles') = 14 THEN
                    RAISE EXCEPTION 'forced exclusion after the release statement'
                        USING ERRCODE = '23P01', CONSTRAINT = 'ex_resource_reservation_no_overlap';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER reject_test_move BEFORE INSERT ON resource_reservation
            FOR EACH ROW EXECUTE FUNCTION reject_test_move();
            """);
        try
        {
            using var failed = await SendAsync(desk, HttpMethod.Put, $"/api/v1/appointments/{first.Id}",
                request with { ScheduledStart = At(2, 14), ExpectedVersion = first.Version });
            Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
            var unchanged = Assert.IsType<AppointmentResponse>(await desk.GetFromJsonAsync<AppointmentResponse>(
                $"/api/v1/appointments/{first.Id}", Json));
            Assert.Equal(first.ScheduledStart, unchanged.ScheduledStart);
            Assert.Equal(first.Version, unchanged.Version);
            Assert.Equal(3, await database.Reservations.CountAsync(item => item.AppointmentId == first.Id && item.ReleasedAt == null));
        }
        finally
        {
            await database.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_test_move ON resource_reservation; DROP FUNCTION reject_test_move();");
        }

        using var moved = await SendAsync(desk, HttpMethod.Put, $"/api/v1/appointments/{first.Id}",
            request with { ScheduledStart = At(2, 14), ExpectedVersion = first.Version });
        moved.EnsureSuccessStatusCode();
        Assert.NotEqual(first.Id, (await BookAsync(desk, request)).Id);
    }

    [Fact]
    public async Task VisitActions_EnforceAssignedProvider_AndCancellationReleasesCapacity()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        using var otherProvider = await host.SignInAsAsync("provider2");
        var appointment = await BookAsync(desk, Request(3));
        var checkedIn = await ActionAsync(desk, appointment, "check-in");
        Assert.NotNull(checkedIn.ActualArrival);
        using var forbidden = await SendAsync(desk, HttpMethod.Post, $"/api/v1/appointments/{appointment.Id}/start",
            new VisitActionRequest(checkedIn.Version, null));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var wrongProvider = await SendAsync(otherProvider, HttpMethod.Post, $"/api/v1/appointments/{appointment.Id}/start",
            new VisitActionRequest(checkedIn.Version, null));
        Assert.Equal(HttpStatusCode.Forbidden, wrongProvider.StatusCode);
        var started = await ActionAsync(provider, checkedIn, "start");
        var completed = await ActionAsync(provider, started, "complete");
        var checkedOut = await ActionAsync(desk, completed, "check-out");
        Assert.Equal(AppointmentStatus.CheckedOut, checkedOut.Status);
        Assert.NotNull(started.ActualStart);
        Assert.NotNull(completed.ActualEnd);
        Assert.NotNull(checkedOut.ActualCheckout);

        var request = Request(4);
        var cancelled = await ActionAsync(desk, await BookAsync(desk, request), "cancel");
        Assert.Equal(AppointmentStatus.Cancelled, cancelled.Status);
        Assert.NotEqual(cancelled.Id, (await BookAsync(desk, request)).Id);
    }

    [Fact]
    public async Task FallBackBooking_MustFitBothOccurrencesOfRepeatedLocalTime()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        database.PracticeHours.Add(new DentalPMS.Api.Features.Practice.PracticeHours
        {
            Id = Guid.NewGuid(),
            PracticeId = 1,
            DayOfWeek = DayOfWeek.Sunday,
            LocalStart = new TimeOnly(1, 45),
            LocalEnd = new TimeOnly(2, 0)
        });
        database.ResourceAvailability.Add(new ResourceAvailability
        {
            Id = Guid.NewGuid(),
            ResourceId = Id(3, 3),
            DayOfWeek = DayOfWeek.Sunday,
            LocalStart = new TimeOnly(1, 45),
            LocalEnd = new TimeOnly(2, 0)
        });
        await database.SaveChangesAsync();

        var request = Request(0) with { ScheduledStart = "2026-11-01T01:50:00-07:00", DurationMinutes = 65 };
        using var conflict = await SendAsync(desk, HttpMethod.Post, "/api/v1/appointments", request);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var allowed = await BookAsync(desk,
            request with { ScheduledStart = "2026-11-01T01:50:00-08:00", DurationMinutes = 5 });
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 9, 50, 0, TimeSpan.Zero), allowed.ScheduledStart);
    }

    [Fact]
    public async Task BookingRejectsClosedHours_AndExistingBookingProtectsResourceConfiguration()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        var request = Request(5);
        using var closed = await SendAsync(desk, HttpMethod.Post, "/api/v1/appointments",
            request with { ScheduledStart = At(5, 6) });
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        await BookAsync(desk, request);
        var rooms = await admin.GetFromJsonAsync<DentalPMS.Api.Features.Practice.OperatoryResponse[]>("/api/v1/operatories", Json);
        var room = Assert.Single(rooms!, item => item.Id == request.OperatoryId);
        using var blocked = await SendAsync(admin, HttpMethod.Put, $"/api/v1/operatories/{room.Id}",
            new DentalPMS.Api.Features.Practice.OperatoryRequest(room.Name, false, room.Version));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    }

    private static string At(int week, int hour)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var monday = today.AddDays(8 - (int)today.DayOfWeek + 7 * week).AddHours(hour);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday, DateTimeKind.Unspecified), zone).ToString("O");
    }

    private static AppointmentRequest Request(int week)
    {
        return new AppointmentRequest(Id(7, 1), Id(4, 1), Id(6, 1), Id(9, 1), At(week, 9), null, null, null);
    }

    [Fact]
    public async Task SchedulingOptions_IncludePracticeAndProviderWeeklyHours()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var options = await desk.GetFromJsonAsync<JsonElement>("/api/v1/scheduling/options");

        Assert.NotEmpty(options.GetProperty("practiceHours").EnumerateArray());
        var providers = options.GetProperty("providers").EnumerateArray().ToList();
        Assert.NotEmpty(providers);
        Assert.All(providers, provider => Assert.NotEmpty(provider.GetProperty("hours").EnumerateArray()));
    }

    [Fact]
    public async Task NextAvailable_SuggestsBookableTimes_AndSkipsReservedProviderTime()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var first = await SearchAsync(desk, Id(7, 3), providerId: Id(4, 2));

        Assert.Equal(3, first.Slots.Count);
        Assert.Equal(first.Slots.OrderBy(slot => slot.Start), first.Slots);
        var slot = first.Slots[0];
        Assert.Equal(TimeSpan.FromMinutes(30), slot.End - slot.Start);
        var booked = await BookAsync(desk, new AppointmentRequest(
            Id(7, 3), slot.ProviderId, slot.OperatoryId, Id(9, 1), slot.Start.ToString("O"), null, null, null));

        var second = await SearchAsync(desk, Id(7, 5), providerId: Id(4, 2));
        Assert.All(second.Slots, next => Assert.True(next.Start >= booked.ScheduledEnd || next.End <= booked.ScheduledStart));
    }

    [Fact]
    public async Task NextAvailable_ExcludesTimesWhenThePatientIsAlreadyBooked()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var provider = await SearchAsync(desk, Id(7, 4), providerId: Id(4, 2), limit: 1);
        var slot = provider.Slots.Single();
        var booked = await BookAsync(desk, new AppointmentRequest(
            Id(7, 4), slot.ProviderId, slot.OperatoryId, Id(9, 1), slot.Start.ToString("O"), null, null, null));

        var other = await SearchAsync(desk, Id(7, 4), providerId: Id(4, 1));
        Assert.All(other.Slots, next => Assert.True(next.Start >= booked.ScheduledEnd || next.End <= booked.ScheduledStart));

        using var invalid = await desk.GetAsync(
            $"/api/v1/availability/next?patientId={Id(7, 4)}&appointmentTypeId={Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    private static async Task<SlotSearchResult> SearchAsync(HttpClient client, Guid patient, Guid providerId, int limit = 3)
    {
        var url = $"/api/v1/availability/next?patientId={patient}&appointmentTypeId={Id(9, 1)}&providerId={providerId}&limit={limit}";
        return (await client.GetFromJsonAsync<SlotSearchResult>(url, Json))!;
    }

    private static Guid Id(int group, int number)
    {
        return Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object data)
    {
        return PmsTestHost.SendVerifiedAsync(client, method, path, data);
    }

    private static async Task<AppointmentResponse> BookAsync(HttpClient client, AppointmentRequest request)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/appointments", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<AppointmentResponse>(await response.Content.ReadFromJsonAsync<AppointmentResponse>(Json));
    }

    private static async Task<AppointmentResponse> ActionAsync(HttpClient client, AppointmentResponse appointment, string action)
    {
        using var response = await SendAsync(client, HttpMethod.Post, $"/api/v1/appointments/{appointment.Id}/{action}",
            new VisitActionRequest(appointment.Version, null));
        response.EnsureSuccessStatusCode();
        return Assert.IsType<AppointmentResponse>(await response.Content.ReadFromJsonAsync<AppointmentResponse>(Json));
    }
}
