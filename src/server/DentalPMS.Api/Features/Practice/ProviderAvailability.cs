using System.Globalization;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Practice;

internal static class ProviderAvailability
{
    public static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken cancellationToken)
    {
        var version = await database.Providers.AsNoTracking().Where(provider => provider.Staff.ResourceId == id)
            .Select(provider => (Guid?)provider.Version).SingleOrDefaultAsync(cancellationToken);
        return version is null ? Results.NotFound() : Results.Ok(
            await ReadAsync(id, version.Value, database, cancellationToken));
    }

    public static async Task<IResult> UpdateAsync(
        Guid id, AvailabilityRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry resources, TimeProvider clock, CancellationToken cancellationToken)
    {
        var exceptions = HoursValidation.ParseExceptions(id, request.Exceptions);
        if (!HoursValidation.ValidWeeklyHours(request.Hours) || exceptions is null)
        {
            return ApiProblem.Invalid(context, "Enter non-overlapping working hours and valid unavailable periods with explicit UTC offsets.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM practice WHERE id = {PracticeProfile.SingletonId} FOR SHARE", cancellationToken);
        await resources.LockAsync(id, cancellationToken);
        var provider = await database.Providers.SingleOrDefaultAsync(item => item.Staff.ResourceId == id, cancellationToken);
        if (provider is null)
        {
            return Results.NotFound();
        }

        if (provider.Version != request.ExpectedVersion)
        {
            return ApiProblem.Stale(context);
        }

        var now = clock.GetUtcNow();
        var timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var upcoming = await BookingConfiguration.UpcomingFor(database, id, now).ToListAsync(cancellationToken);
        if (upcoming.Any(item => !ScheduleTime.Covers(request.Hours, item.ScheduledStart, item.ScheduledEnd, zone) ||
            exceptions.Any(period => period.StartAt < item.ScheduledEnd && period.EndAt > item.ScheduledStart)))
        {
            return BookingConfiguration.HasBookings(context);
        }

        database.ResourceAvailability.RemoveRange(await database.ResourceAvailability.Where(hours => hours.ResourceId == id)
            .ToListAsync(cancellationToken));
        database.ResourceUnavailability.RemoveRange(await database.ResourceUnavailability.Where(period => period.ResourceId == id)
            .ToListAsync(cancellationToken));
        database.ResourceAvailability.AddRange(request.Hours.Select(hours => new ResourceAvailability
        {
            Id = Guid.NewGuid(),
            ResourceId = id,
            DayOfWeek = hours.DayOfWeek,
            LocalStart = hours.LocalStart,
            LocalEnd = hours.LocalEnd
        }));
        database.ResourceUnavailability.AddRange(exceptions);
        provider.MarkChanged(ApiProblem.ActorId(context), now);
        await database.SaveChangesAsync(cancellationToken);
        var response = await ReadAsync(id, provider.Version, database, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(response);
    }

    private static async Task<AvailabilityResponse> ReadAsync(
        Guid resourceId, Guid version, PmsDbContext database, CancellationToken cancellationToken)
    {
        var hours = await database.ResourceAvailability.AsNoTracking().Where(item => item.ResourceId == resourceId)
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(cancellationToken);
        var exceptions = await database.ResourceUnavailability.AsNoTracking().Where(item => item.ResourceId == resourceId)
            .OrderBy(item => item.StartAt).ToListAsync(cancellationToken);
        return new AvailabilityResponse(
            version,
            hours.OrderBy(item => item.DayOfWeek).ThenBy(item => item.LocalStart).ToArray(),
            exceptions.Select(item => new UnavailablePeriod(
                item.StartAt.ToString("O", CultureInfo.InvariantCulture),
                item.EndAt.ToString("O", CultureInfo.InvariantCulture),
                item.Reason)).ToArray());
    }
}
