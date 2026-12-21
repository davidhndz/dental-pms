using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// One patient for the start-to-finish demo: Grace Mendoza, booked for an exam with Dr. Ellis at the next open time today,
/// with insurance and a full-mouth X-ray series but no scan yet. The front desk checks her in, the scanner sends her scan
/// (Simulate a scan picks the patient in the chair), and the dentist finds a problem, presents it and books a same-day
/// crown that goes straight to Production.
/// </summary>
internal static class JourneyDemoSeed
{
    public static readonly Guid PatientId = DemoSeed.DemoId(7, 301);

    /// <summary>
    /// Teeth3DS upper scans the segmentation model labels well, best first. The scanner sends the first one that isn't
    /// already on someone's record, so it can't be mistaken for a duplicate.
    /// </summary>
    public static readonly string[] PreferredScans = ["01533W1T", "01533UH2", "01346914"];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.Patients.AnyAsync(item => item.Id == PatientId, token)) return;
        var frontDesk = DemoSeed.DemoId(1, 2);
        var provider = await database.Providers.Include(item => item.Staff).SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(4, 1), token);
        var exam = await database.AppointmentTypes.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(9, 1), token);
        if (provider is null || exam is null) return;

        var resource = new SchedulableResource { Id = DemoSeed.DemoId(8, 301), Type = "Patient" };
        var patient = new Patient
        {
            Id = PatientId,
            ResourceId = resource.Id,
            Resource = resource,
            PatientNumber = "SHOW-301",
            FirstName = "Grace",
            LastName = "Mendoza",
            SearchName = PatientSearch.Normalize("Grace Mendoza"),
            BirthDate = new DateOnly(1986, 6, 14),
            Phone = "555-030-1001",
            Email = "grace.mendoza@example.test",
            PrimaryProviderId = provider.Id
        };
        patient.Initialize(frontDesk, now.AddYears(-2));
        database.Patients.Add(patient);
        await database.SaveChangesAsync(token);

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var rooms = await database.Operatories.AsNoTracking().OrderBy(item => item.Name).ToListAsync(token);
        var slot = await NextOpeningAsync(database, provider.Staff.ResourceId, rooms, exam.DefaultDurationMinutes, now, zone, token);
        if (slot is not var (start, room)) return;

        var end = start.AddMinutes(exam.DefaultDurationMinutes);
        var visit = new Appointment
        {
            Id = Guid.NewGuid(),
            PatientId = patient.Id,
            ProviderId = provider.Id,
            OperatoryId = room.Id,
            AppointmentTypeId = exam.Id,
            ScheduledStart = start,
            ScheduledEnd = end
        };
        visit.Initialize(frontDesk, now.AddDays(-7));
        database.Appointments.Add(visit);
        database.AppointmentEvents.Add(new AppointmentStatusEvent
        {
            Id = Guid.NewGuid(),
            AppointmentId = visit.Id,
            NewStatus = AppointmentStatus.Scheduled,
            ChangedAt = now.AddDays(-7),
            ChangedById = frontDesk
        });
        foreach (var held in new[] { patient.ResourceId, provider.Staff.ResourceId, room.ResourceId })
            database.Reservations.Add(new ResourceReservation { Id = Guid.NewGuid(), ResourceId = held, AppointmentId = visit.Id, StartAt = start, EndAt = end });
        await database.SaveChangesAsync(token);
    }

    /// <summary>
    /// The first quarter hour from now, today, when the dentist and a room are free, inside practice hours if possible.
    /// A demo reset after hours still gets a visit today, so the check-in works whenever the demo is recorded.
    /// </summary>
    private static async Task<(DateTimeOffset Start, Operatory Room)?> NextOpeningAsync(PmsDbContext database, Guid providerResource,
        List<Operatory> rooms, int minutes, DateTimeOffset now, TimeZoneInfo zone, CancellationToken token)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var dayStart = new DateTimeOffset(local.Date, local.Offset);
        var rounded = dayStart.AddMinutes(Math.Ceiling((local - dayStart).TotalMinutes / 15) * 15 + 15);
        var earliest = rounded < dayStart.AddHours(8) ? dayStart.AddHours(8) : rounded;
        var lastInHours = dayStart.AddHours(17).AddMinutes(-minutes);
        var lastToday = dayStart.AddHours(23).AddMinutes(45 - minutes);

        async Task<bool> FreeAsync(Guid resource, DateTimeOffset start, DateTimeOffset end) =>
            !await database.Reservations.AnyAsync(item => item.ResourceId == resource && item.ReleasedAt == null &&
                                                          item.StartAt < end && item.EndAt > start, token);

        foreach (var limit in new[] { lastInHours, lastToday })
        {
            for (var start = earliest; start <= limit; start = start.AddMinutes(15))
            {
                var utc = start.ToUniversalTime();
                var end = utc.AddMinutes(minutes);
                if (!await FreeAsync(providerResource, utc, end)) continue;
                foreach (var room in rooms)
                    if (await FreeAsync(room.ResourceId, utc, end))
                        return (utc, room);
            }
        }

        return null;
    }
}
