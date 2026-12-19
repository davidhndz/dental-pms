using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class SchedulingDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await database.Appointments.AnyAsync(cancellationToken))
        {
            return;
        }

        var practice = await database.Practice.SingleAsync(cancellationToken);
        practice.DailyProductionGoal ??= 4500m;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(practice.Timezone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var hours = await database.PracticeHours.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd))
            .ToListAsync(cancellationToken);
        var type = await database.AppointmentTypes.FirstOrDefaultAsync(item => item.Id == DemoSeed.DemoId(9, 1) && item.Active,
            cancellationToken);
        var room = await database.Operatories.FirstOrDefaultAsync(item => item.Id == DemoSeed.DemoId(6, 1) && item.Active,
            cancellationToken);
        var provider = await database.Providers.Include(item => item.Staff).FirstOrDefaultAsync(
            item => item.Id == DemoSeed.DemoId(4, 1) && item.Active && item.Staff.Active, cancellationToken);
        if (type is null || room is null || provider is null)
        {
            return;
        }

        var providerHours = await database.ResourceAvailability.Where(item => item.ResourceId == provider.Staff.ResourceId)
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(cancellationToken);
        var unavailable = await database.ResourceUnavailability.Where(item => item.ResourceId == provider.Staff.ResourceId)
            .ToListAsync(cancellationToken);

        var seeded = 0;
        for (var dayOffset = 0; dayOffset < 7 && seeded < 3; dayOffset++)
        {
            var day = today.AddDays(dayOffset);
            foreach (var hour in new[] { 9, 10, 11 })
            {
                var local = day.ToDateTime(new TimeOnly(hour, 0));
                if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
                {
                    continue;
                }

                var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
                var end = start.AddMinutes(30);
                if (!ScheduleTime.Covers(hours, start, end, zone) || !ScheduleTime.Covers(providerHours, start, end, zone) ||
                    unavailable.Any(item => item.StartAt < end && item.EndAt > start))
                {
                    continue;
                }

                var patientId = DemoSeed.DemoId(7, seeded + 1);
                var patient = await database.Patients.FirstOrDefaultAsync(item => item.Id == patientId && item.Active, cancellationToken);
                if (patient is null)
                {
                    return;
                }

                var appointment = new Appointment
                {
                    Id = DemoSeed.DemoId(13, seeded + 1),
                    PatientId = patient.Id,
                    ProviderId = provider.Id,
                    OperatoryId = room.Id,
                    AppointmentTypeId = type.Id,
                    ScheduledStart = start,
                    ScheduledEnd = end
                };
                appointment.Initialize(null, now);
                database.Appointments.Add(appointment);
                database.AppointmentEvents.Add(new AppointmentStatusEvent
                {
                    Id = Guid.NewGuid(),
                    AppointmentId = appointment.Id,
                    NewStatus = AppointmentStatus.Scheduled,
                    ChangedById = provider.StaffId,
                    ChangedAt = now
                });
                foreach (var resourceId in new[] { patient.ResourceId, provider.Staff.ResourceId, room.ResourceId })
                {
                    database.Reservations.Add(new ResourceReservation
                    {
                        Id = Guid.NewGuid(),
                        AppointmentId = appointment.Id,
                        ResourceId = resourceId,
                        StartAt = start,
                        EndAt = end
                    });
                }

                seeded++;
                if (seeded == 3)
                {
                    break;
                }
            }
        }

        await database.SaveChangesAsync(cancellationToken);
    }
}
