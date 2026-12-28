using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal static class SchedulingEndpoints
{
    public static void MapScheduling(this RouteGroupBuilder api)
    {
        var schedule = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Scheduling");
        schedule.MapGet("/scheduling/options", OptionsAsync);
        schedule.MapGet("/appointments", ListAsync);
        schedule.MapGet("/appointments/{id:guid}", GetAsync);
        schedule.MapGet("/patients/{id:guid}/appointments", PatientAppointmentsAsync);
        schedule.MapGet("/availability", CheckAvailabilityAsync);
        schedule.MapGet("/availability/next", NextAvailableAsync);
        schedule.MapGet("/availability/days", OpenDaysAsync);
        schedule.MapPost("/appointments", CreateAsync);
        schedule.MapPut("/appointments/{id:guid}", RescheduleAsync);
        MapAction(schedule, "/check-in", AppointmentStatus.CheckedIn);
        MapAction(schedule, "/start", AppointmentStatus.InTreatment);
        MapAction(schedule, "/complete", AppointmentStatus.Completed);
        MapAction(schedule, "/check-out", AppointmentStatus.CheckedOut);
        MapAction(schedule, "/cancel", AppointmentStatus.Cancelled);
        MapAction(schedule, "/no-show", AppointmentStatus.NoShow);
    }

    private static void MapAction(RouteGroupBuilder group, string path, AppointmentStatus status)
    {
        group.MapPost("/appointments/{id:guid}" + path,
            (Guid id, VisitActionRequest request, HttpContext context, VisitService visits, CancellationToken cancellationToken) =>
                visits.TransitionAsync(id, status, request, context, cancellationToken));
    }

    private static async Task<IResult> OptionsAsync(
        HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        var timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timezone)).DateTime);
        var practiceHours = await database.PracticeHours.AsNoTracking().OrderBy(item => item.DayOfWeek)
            .ThenBy(item => item.LocalStart).Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd))
            .ToListAsync(cancellationToken);
        var providerRows = await database.Providers.AsNoTracking().Where(item => item.Active && item.Staff.Active)
            .OrderBy(item => item.DisplayName).Select(item => new { item.Id, item.DisplayName, item.Staff.ResourceId })
            .ToListAsync(cancellationToken);
        var providerHours = await database.ResourceAvailability.AsNoTracking()
            .Where(item => providerRows.Select(row => row.ResourceId).Contains(item.ResourceId))
            .OrderBy(item => item.DayOfWeek).ThenBy(item => item.LocalStart)
            .Select(item => new { item.ResourceId, Hours = new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd) })
            .ToListAsync(cancellationToken);
        var providers = providerRows.Select(row => new ProviderOption(row.Id, row.DisplayName,
            providerHours.Where(item => item.ResourceId == row.ResourceId).Select(item => item.Hours).ToList())).ToList();
        var operatories = await database.Operatories.AsNoTracking().Where(item => item.Active).OrderBy(item => item.Name)
            .Select(item => new ScheduleOption(item.Id, item.Name)).ToListAsync(cancellationToken);
        var types = await database.AppointmentTypes.AsNoTracking().Where(item => item.Active).OrderBy(item => item.Name)
            .Select(item => new AppointmentTypeOption(item.Id, item.Name, item.DefaultDurationMinutes, item.Color)).ToListAsync(cancellationToken);
        var actor = ApiProblem.ActorId(context);
        Guid? clinicalProviderId = StaffRoles.IsTreating(context.User)
            ? await database.Providers.Where(item => item.StaffId == actor && item.Active && item.Staff.Active)
                .Select(item => (Guid?)item.Id).SingleOrDefaultAsync(cancellationToken)
            : null;
        var goal = await database.Practice.Select(item => item.DailyProductionGoal).SingleAsync(cancellationToken);
        return Results.Ok(new ScheduleOptions(timezone, today, practiceHours, providers, operatories, types, clinicalProviderId, goal));
    }

    private static async Task<IResult> ListAsync(
        string from, string to, HttpContext context, PmsDbContext database, CancellationToken cancellationToken,
        Guid? providerId = null, Guid? operatoryId = null, bool includeOpenVisits = false, int page = 1, int pageSize = 100)
    {
        if (!ScheduleTime.TryInstant(from, out var start) || !ScheduleTime.TryInstant(to, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(32) || page is < 1 or > 10000 || pageSize is < 1 or > 100)
        {
            return ApiProblem.Invalid(context, "Enter a calendar range of up to 32 days and a valid page.");
        }

        var appointments = database.Appointments.Where(item =>
            (item.ScheduledStart < end && item.ScheduledEnd > start) ||
            (includeOpenVisits && item.ScheduledStart < end &&
                (item.Status == AppointmentStatus.CheckedIn || item.Status == AppointmentStatus.InTreatment)));
        if (providerId is Guid provider)
        {
            appointments = appointments.Where(item => item.ProviderId == provider);
        }

        if (operatoryId is Guid room)
        {
            appointments = appointments.Where(item => item.OperatoryId == room);
        }

        var pageQuery = appointments.OrderBy(item => item.ScheduledStart).ThenBy(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1);
        var results = await AppointmentQueries.Project(database, pageQuery).ToListAsync(cancellationToken);
        return Results.Ok(new
        {
            items = results.OrderBy(item => item.ScheduledStart).ThenBy(item => item.Id).Take(pageSize),
            hasMore = results.Count > pageSize
        });
    }

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken cancellationToken)
    {
        var appointment = await AppointmentQueries.FindAsync(database, id, cancellationToken);
        return appointment is null ? Results.NotFound() : Results.Ok(appointment);
    }

    private static async Task<IResult> PatientAppointmentsAsync(
        Guid id, PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!await database.Patients.AnyAsync(item => item.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var now = clock.GetUtcNow();
        var visits = database.Appointments.Where(item => item.PatientId == id);
        var nextVisit = visits.Where(item => item.ScheduledStart >= now && item.Status == AppointmentStatus.Scheduled)
            .OrderBy(item => item.ScheduledStart).ThenBy(item => item.Id).Take(1);
        var next = await AppointmentQueries.Project(database, nextVisit).SingleOrDefaultAsync(cancellationToken);
        var recentVisits = visits.OrderByDescending(item => item.ScheduledStart).ThenBy(item => item.Id).Take(25);
        var recent = await AppointmentQueries.Project(database, recentVisits).ToListAsync(cancellationToken);
        return Results.Ok(new { next, recent = recent.OrderByDescending(item => item.ScheduledStart).ThenBy(item => item.Id) });
    }

    private static Task<IResult> CheckAvailabilityAsync(
        Guid patientId, Guid providerId, Guid operatoryId, Guid appointmentTypeId, string scheduledStart,
        HttpContext context, BookingService bookings, CancellationToken cancellationToken, int? durationMinutes = null, Guid? excluding = null)
    {
        return bookings.CheckAvailabilityAsync(new AppointmentRequest(patientId, providerId, operatoryId,
            appointmentTypeId, scheduledStart, durationMinutes, null, null), excluding, context, cancellationToken);
    }

    private static async Task<IResult> NextAvailableAsync(
        Guid patientId, Guid appointmentTypeId, HttpContext context, SlotFinder finder, TimeProvider clock,
        CancellationToken cancellationToken, int? durationMinutes = null, Guid? providerId = null, Guid? operatoryId = null,
        string? from = null, int days = 28, int limit = 5, string? weekdays = null, string? timeFrom = null,
        string? timeTo = null, int? perDay = null)
    {
        if (limit is < 1 or > 60) return ApiProblem.Invalid(context, "Ask for up to 60 results.");
        var (search, error) = ParseSearch(patientId, appointmentTypeId, durationMinutes, providerId, operatoryId, from, days,
            60, limit, weekdays, timeFrom, timeTo, perDay, clock);
        if (error is not null) return ApiProblem.Invalid(context, error);
        var result = await finder.FindAsync(search!, cancellationToken);
        return result is null
            ? ApiProblem.Invalid(context, "Select an active patient and appointment type.")
            : Results.Ok(result);
    }

    /// <summary>
    /// How many start times are open on each day, for shading a month calendar. Uses the same search as Find a time.
    /// </summary>
    private static async Task<IResult> OpenDaysAsync(
        Guid patientId, Guid appointmentTypeId, HttpContext context, SlotFinder finder, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken, int? durationMinutes = null, Guid? providerId = null,
        string? from = null, int days = 42, string? weekdays = null, string? timeFrom = null, string? timeTo = null)
    {
        var (search, error) = ParseSearch(patientId, appointmentTypeId, durationMinutes, providerId, null, from, days, 42,
            MaxCountedStarts, weekdays, timeFrom, timeTo, null, clock);
        if (error is not null) return ApiProblem.Invalid(context, error);
        var result = await finder.FindAsync(search!, cancellationToken);
        if (result is null) return ApiProblem.Invalid(context, "Select an active patient and appointment type.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken));
        var counts = result.Slots
            .GroupBy(slot => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(slot.Start, zone).DateTime))
            .Select(group => new OpenDay(group.Key, group.Select(slot => slot.Start).Distinct().Count()))
            .OrderBy(item => item.Date).ToList();
        return Results.Ok(new OpenDaysResult(counts));
    }

    private const int MaxCountedStarts = 5000;

    /// <summary>The furthest ahead a search may start: far enough for a yearly recall booked early.</summary>
    internal static readonly TimeSpan FurthestStart = TimeSpan.FromDays(2 * 366);

    private static (SlotSearch? Search, string? Error) ParseSearch(
        Guid patientId, Guid appointmentTypeId, int? durationMinutes, Guid? providerId, Guid? operatoryId, string? from,
        int days, int maxDays, int limit, string? weekdays, string? timeFrom, string? timeTo, int? perDay, TimeProvider clock)
    {
        // weekdays is a comma list of day numbers, 0 = Sunday; timeFrom/timeTo are practice-local HH:mm.
        HashSet<DayOfWeek>? wanted = null;
        if (!string.IsNullOrWhiteSpace(weekdays))
        {
            wanted = [];
            foreach (var part in weekdays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!int.TryParse(part, out var number) || number is < 0 or > 6)
                    return (null, "Choose days of the week as numbers from 0 (Sunday) to 6.");
                wanted.Add((DayOfWeek)number);
            }
        }

        TimeOnly? windowFrom = null, windowTo = null;
        if (timeFrom is not null)
        {
            if (!TimeOnly.TryParse(timeFrom, System.Globalization.CultureInfo.InvariantCulture, out var parsedFrom))
                return (null, "Enter the earliest time as HH:mm.");
            windowFrom = parsedFrom;
        }

        if (timeTo is not null)
        {
            if (!TimeOnly.TryParse(timeTo, System.Globalization.CultureInfo.InvariantCulture, out var parsedTo))
                return (null, "Enter the latest time as HH:mm.");
            windowTo = parsedTo;
        }

        if (windowFrom >= windowTo) return (null, "The earliest time must be before the latest time.");
        if (perDay is < 1 or > 10) return (null, "Show between 1 and 10 times per day.");
        DateTimeOffset? start = null;
        if (from is not null)
        {
            if (!ScheduleTime.TryInstant(from, out var parsed)) return (null, "Enter a search start time with a UTC offset.");
            if (parsed > clock.GetUtcNow() + FurthestStart) return (null, "Search up to two years ahead.");
            start = parsed.ToUniversalTime();
        }

        if (durationMinutes is < 1 or > 1440 || days < 1 || days > maxDays)
            return (null, $"Enter a duration up to 1440 minutes and up to {maxDays} days.");

        return (new SlotSearch(patientId, appointmentTypeId, durationMinutes, providerId, operatoryId, start, days, limit,
            wanted, windowFrom, windowTo, perDay), null);
    }

    private static Task<IResult> CreateAsync(
        AppointmentRequest request, HttpContext context, BookingService bookings, CancellationToken cancellationToken)
    {
        return bookings.SaveAsync(null, request, context, cancellationToken);
    }

    private static Task<IResult> RescheduleAsync(
        Guid id, AppointmentRequest request, HttpContext context, BookingService bookings, CancellationToken cancellationToken)
    {
        return bookings.SaveAsync(id, request, context, cancellationToken);
    }
}
