using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Practice;

public static class PracticeEndpoints
{
    public static void MapPracticeEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("").RequireAuthorization("ManagePractice").WithTags("Practice configuration");
        admin.MapGet("/practice", GetPracticeAsync);
        admin.MapPut("/practice", SavePracticeAsync);
        admin.MapGet("/operatories", PracticeDirectory.ListOperatoriesAsync);
        admin.MapPost("/operatories", PracticeDirectory.CreateOperatoryAsync);
        admin.MapPut("/operatories/{id:guid}", PracticeDirectory.UpdateOperatoryAsync);
        admin.MapGet("/appointment-types", PracticeDirectory.ListAppointmentTypesAsync);
        admin.MapPost("/appointment-types", PracticeDirectory.CreateAppointmentTypeAsync);
        admin.MapPut("/appointment-types/{id:guid}", PracticeDirectory.UpdateAppointmentTypeAsync);
        admin.MapPost("/providers", PracticeDirectory.CreateProviderAsync);
        admin.MapPut("/providers/{id:guid}", PracticeDirectory.UpdateProviderAsync);
        admin.MapGet("/resources/{id:guid}/availability", ProviderAvailability.GetAsync);
        admin.MapPut("/resources/{id:guid}/availability", ProviderAvailability.UpdateAsync);
        admin.MapGet("/staff", StaffAdministration.ListAsync);
        admin.MapPost("/staff", StaffAdministration.CreateAsync);
        admin.MapPut("/staff/{id:guid}", StaffAdministration.UpdateAsync);
        api.MapGet("/providers", PracticeDirectory.ListProvidersAsync).WithTags("Providers");
    }

    private static async Task<IResult> GetPracticeAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        var practice = await database.Practice.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (practice is null)
        {
            return Results.NotFound();
        }

        var hours = await database.PracticeHours.AsNoTracking().OrderBy(period => period.DayOfWeek)
            .ThenBy(period => period.LocalStart)
            .Select(period => new WeeklyHours(period.DayOfWeek, period.LocalStart, period.LocalEnd))
            .ToListAsync(cancellationToken);
        return Results.Ok(ToResponse(practice, hours.OrderBy(period => period.DayOfWeek).ToArray()));
    }

    private static async Task<IResult> SavePracticeAsync(
        PracticeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 200) || !FieldValues.Required(request.Timezone, 100) ||
            !TimeZoneInfo.TryConvertIanaIdToWindowsId(request.Timezone.Trim(), out _) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(request.Timezone.Trim(), out _) ||
            !FieldValues.Optional(request.Phone, 40) || request.DailyProductionGoal is < 0 or > 10_000_000 || !FieldValues.Email(request.Email) ||
            !HoursValidation.ValidWeeklyHours(request.Hours))
        {
            return ApiProblem.Invalid(context, "Enter a valid practice name, IANA timezone, contact details and non-overlapping hours.");
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM practice WHERE id = {PracticeProfile.SingletonId} FOR UPDATE", cancellationToken);
        var practice = await database.Practice.SingleOrDefaultAsync(cancellationToken);
        if (practice is null)
        {
            return Results.NotFound();
        }

        if (request.ExpectedVersion != practice.Version)
        {
            return ApiProblem.Stale(context);
        }

        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(request.Timezone.Trim());
        var upcoming = await BookingConfiguration.Upcoming(database, now).ToListAsync(cancellationToken);
        if (upcoming.Any(item => !ScheduleTime.Covers(request.Hours, item.ScheduledStart, item.ScheduledEnd, zone)))
        {
            return BookingConfiguration.HasBookings(context);
        }

        if (request.Timezone.Trim() != practice.Timezone && upcoming.Count > 0)
        {
            var providerIds = upcoming.Select(item => item.ProviderId).Distinct().ToArray();
            var providerHours = await (from provider in database.Providers
                                       join hours in database.ResourceAvailability on provider.Staff.ResourceId equals hours.ResourceId
                                       where providerIds.Contains(provider.Id)
                                       select new { provider.Id, hours.DayOfWeek, hours.LocalStart, hours.LocalEnd })
                .ToListAsync(cancellationToken);
            var byProvider = providerHours.ToLookup(item => item.Id,
                item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd));
            if (upcoming.Any(item => !ScheduleTime.Covers(byProvider[item.ProviderId], item.ScheduledStart, item.ScheduledEnd, zone)))
            {
                return BookingConfiguration.HasBookings(context);
            }
        }

        practice.Name = request.Name.Trim();
        practice.Timezone = request.Timezone.Trim();
        practice.Phone = FieldValues.TrimmedOrNull(request.Phone);
        practice.DailyProductionGoal = request.DailyProductionGoal is > 0 ? decimal.Round(request.DailyProductionGoal.Value, 2) : null;
        practice.Email = FieldValues.TrimmedOrNull(request.Email);
        practice.MarkChanged(ApiProblem.ActorId(context), now);
        database.PracticeHours.RemoveRange(await database.PracticeHours.ToListAsync(cancellationToken));
        database.PracticeHours.AddRange(request.Hours.Select(period => new PracticeHours
        {
            Id = Guid.NewGuid(),
            PracticeId = practice.Id,
            DayOfWeek = period.DayOfWeek,
            LocalStart = period.LocalStart,
            LocalEnd = period.LocalEnd
        }));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(ToResponse(practice, request.Hours));
    }

    private static PracticeResponse ToResponse(PracticeProfile practice, IReadOnlyList<WeeklyHours> hours)
    {
        return new PracticeResponse(practice.Name, practice.Timezone, practice.Phone, practice.Email, practice.Version, hours,
            practice.DailyProductionGoal);
    }
}
