using DentalPMS.Api.Features.Auth;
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
            !FieldValues.Optional(request.Phone, 40) || !FieldValues.Email(request.Email) ||
            !HoursValidation.ValidWeeklyHours(request.Hours))
        {
            return ApiProblem.Invalid(context, "Enter a valid practice name, IANA timezone, contact details and non-overlapping hours.");
        }

        var practice = await database.Practice.SingleOrDefaultAsync(cancellationToken);
        if (practice is null)
        {
            return Results.NotFound();
        }

        if (request.ExpectedVersion != practice.Version)
        {
            return ApiProblem.Stale(context);
        }

        practice.Name = request.Name.Trim();
        practice.Timezone = request.Timezone.Trim();
        practice.Phone = FieldValues.TrimmedOrNull(request.Phone);
        practice.Email = FieldValues.TrimmedOrNull(request.Email);
        practice.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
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
        return Results.Ok(ToResponse(practice, request.Hours));
    }

    private static PracticeResponse ToResponse(PracticeProfile practice, IReadOnlyList<WeeklyHours> hours)
    {
        return new PracticeResponse(practice.Name, practice.Timezone, practice.Phone, practice.Email, practice.Version, hours);
    }
}
