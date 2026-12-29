using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Demo-only: fills the calendar like a working practice. About two dozen synthetic patients get exams, cleanings and
/// treatment visits today and over the next four practice days. Today's visits take their state from the time of
/// seeding (done and checked out, in the chair, waiting, still to come, one no-show). It runs after the story seeds and
/// skips any time already taken, so Grace's visit and the production fittings keep their places.
/// </summary>
internal static class PracticeDayDemoSeed
{
    private static readonly (string First, string Last, int Year, int Month, int Day)[] People =
    [
        ("Adaeze", "Nwosu", 1984, 3, 14), ("Bennett", "Clarke", 1971, 9, 2), ("Camila", "Rojas", 1992, 6, 21),
        ("Declan", "Murphy", 1966, 11, 8), ("Esme", "Laurent", 1999, 1, 30), ("Farid", "Hosseini", 1978, 4, 17),
        ("Georgia", "Bell", 1988, 12, 5), ("Haruto", "Sato", 1958, 7, 11), ("Ivy", "Carter", 2004, 2, 26),
        ("Jamal", "Wright", 1981, 10, 19), ("Kira", "Volkova", 1995, 5, 3), ("Lucas", "Moreau", 1969, 8, 28),
        ("Mei", "Lin", 1990, 3, 9), ("Nikhil", "Rao", 1976, 1, 15), ("Olivia", "Grant", 1983, 6, 1),
        ("Pablo", "Ruiz", 1962, 9, 24), ("Quinn", "Harper", 2001, 11, 13), ("Rania", "Aziz", 1987, 4, 6),
        ("Silas", "Becker", 1973, 2, 18), ("Talia", "Cohen", 1994, 7, 29), ("Uma", "Krishnan", 1968, 10, 4),
        ("Victor", "Almeida", 1980, 5, 22), ("Wren", "Sinclair", 1997, 8, 16), ("Xavier", "Dumont", 1959, 12, 27)
    ];

    // How full each day gets, in percent of open slots tried: today, tomorrow, then the rest of the week.
    private static readonly int[] Fill = [60, 80, 45, 40, 35];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.Patients.AnyAsync(item => item.Id == DemoSeed.DemoId(80, 1), token)) return;
        var providers = await database.Providers.Include(item => item.Staff).Where(item => item.Active && item.Staff.Active)
            .OrderBy(item => item.Id).ToListAsync(token);
        var rooms = await database.Operatories.Where(item => item.Active).OrderBy(item => item.Id).ToListAsync(token);
        var typeIds = new[] { DemoSeed.DemoId(9, 1), DemoSeed.DemoId(9, 2), DemoSeed.DemoId(9, 3) };
        var types = await database.AppointmentTypes.Where(item => typeIds.Contains(item.Id) && item.Active).ToListAsync(token);
        if (providers.Count == 0 || rooms.Count == 0 || types.Count == 0) return;
        // Cleanings and exams are most of a day; a longer treatment visit now and then.
        var rotation = new[] { DemoSeed.DemoId(9, 2), DemoSeed.DemoId(9, 1), DemoSeed.DemoId(9, 2), DemoSeed.DemoId(9, 3), DemoSeed.DemoId(9, 1) }
            .Select(id => types.FirstOrDefault(item => item.Id == id)).Where(item => item is not null).Select(item => item!).ToArray();

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var practiceHours = await database.PracticeHours.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd))
            .ToListAsync(token);
        var hours = (await database.ResourceAvailability.AsNoTracking().ToListAsync(token)).GroupBy(item => item.ResourceId)
            .ToDictionary(group => group.Key, group => group.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToList());
        var busy = new Dictionary<Guid, List<(DateTimeOffset Start, DateTimeOffset End)>>();
        void Block(Guid resource, DateTimeOffset start, DateTimeOffset end)
        {
            if (!busy.TryGetValue(resource, out var list)) busy[resource] = list = [];
            list.Add((start, end));
        }

        foreach (var item in await database.Reservations.AsNoTracking().Where(item => item.ReleasedAt == null).ToListAsync(token))
            Block(item.ResourceId, item.StartAt, item.EndAt);
        foreach (var item in await database.ResourceUnavailability.AsNoTracking().ToListAsync(token))
            Block(item.ResourceId, item.StartAt, item.EndAt);
        bool Free(Guid resource, DateTimeOffset start, DateTimeOffset end) =>
            !busy.TryGetValue(resource, out var list) || !list.Any(item => item.Start < end && item.End > start);
        bool Open(Guid resource, DateTimeOffset start, DateTimeOffset end) =>
            !hours.TryGetValue(resource, out var list) || ScheduleTime.Covers(list, start, end, zone);

        var frontDesk = DemoSeed.DemoId(1, 2);
        var patients = new List<Patient>();
        for (var index = 0; index < People.Length; index++)
        {
            var number = index + 1;
            var (first, last, year, month, day) = People[index];
            var resource = new SchedulableResource { Id = DemoSeed.DemoId(81, number), Type = "Patient" };
            var patient = new Patient
            {
                Id = DemoSeed.DemoId(80, number),
                ResourceId = resource.Id,
                Resource = resource,
                PatientNumber = $"PT-{1400 + number}",
                FirstName = first,
                LastName = last,
                SearchName = PatientSearch.Normalize($"{first} {last}"),
                BirthDate = new DateOnly(year, month, day),
                Phone = $"555-030-{1000 + number}",
                Email = $"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}@example.test",
                PrimaryProviderId = providers[index % providers.Count].Id
            };
            patient.Initialize(frontDesk, now.AddDays(-200 + index * 5));
            database.Patients.Add(patient);
            patients.Add(patient);
            if (number % 6 == 0)
            {
                database.MedicalHistory.Add(new MedicalHistoryEntry
                {
                    Id = DemoSeed.DemoId(83, number),
                    PatientId = patient.Id,
                    AuthorId = providers[0].StaffId,
                    Type = MedicalHistoryType.Alert,
                    Text = number % 12 == 0 ? "Synthetic alert: penicillin allergy reported." : "Synthetic alert: takes a blood thinner.",
                    Active = true,
                    RecordedAt = now.AddDays(-60),
                    ReviewedById = providers[0].StaffId
                });
            }
        }

        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var date = DateOnly.FromDateTime(localNow.DateTime);
        var visitNumber = 0;
        var next = 0;
        var noShowDone = false;
        for (var dayIndex = 0; dayIndex < Fill.Length; dayIndex++)
        {
            while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) date = date.AddDays(1);
            var bookedToday = new HashSet<Guid>();
            for (var p = 0; p < providers.Count; p++)
            {
                var provider = providers[p];
                var cursor = date.ToDateTime(new TimeOnly(7, 0));
                var stop = date.ToDateTime(new TimeOnly(19, 0));
                var slot = 0;
                while (cursor < stop)
                {
                    var type = rotation[(slot + p + dayIndex) % rotation.Length];
                    slot++;
                    var minutes = type.DefaultDurationMinutes;
                    // A steady pseudo-random pattern, so some gaps stay open for walk-ins and the booking demo.
                    var roll = (dayIndex * 37 + p * 17 + slot * 29) % 100;
                    // Dr. Ellis keeps this afternoon open, so Grace's same-day crown has a fitting time.
                    var keepOpen = dayIndex == 0 && p == 0 && cursor.Hour >= 12;
                    if (keepOpen || zone.IsInvalidTime(cursor) || zone.IsAmbiguousTime(cursor) || roll >= Fill[dayIndex])
                    {
                        cursor = cursor.AddMinutes(15);
                        continue;
                    }

                    var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(cursor, zone));
                    var end = start.AddMinutes(minutes);
                    var room = rooms.FirstOrDefault(item => Free(item.ResourceId, start, end) && Open(item.ResourceId, start, end));
                    var who = Enumerable.Range(0, patients.Count).Select(offset => patients[(next + offset) % patients.Count])
                        .FirstOrDefault(item => !bookedToday.Contains(item.Id) && Free(item.ResourceId, start, end));
                    if (!ScheduleTime.Covers(practiceHours, start, end, zone) || !Open(provider.Staff.ResourceId, start, end) ||
                        !Free(provider.Staff.ResourceId, start, end) || room is null || who is null)
                    {
                        cursor = cursor.AddMinutes(15);
                        continue;
                    }

                    next = (patients.IndexOf(who) + 1) % patients.Count;
                    bookedToday.Add(who.Id);
                    visitNumber++;
                    var appointment = new Appointment
                    {
                        Id = DemoSeed.DemoId(82, visitNumber),
                        PatientId = who.Id,
                        ProviderId = provider.Id,
                        OperatoryId = room.Id,
                        AppointmentTypeId = type.Id,
                        ScheduledStart = start,
                        ScheduledEnd = end
                    };
                    appointment.Initialize(frontDesk, now.AddDays(-14 - visitNumber % 20));
                    database.Appointments.Add(appointment);
                    database.AppointmentEvents.Add(new AppointmentStatusEvent
                    {
                        Id = Guid.NewGuid(),
                        AppointmentId = appointment.Id,
                        NewStatus = AppointmentStatus.Scheduled,
                        ChangedById = frontDesk,
                        ChangedAt = appointment.CreatedAt
                    });

                    var released = false;
                    if (dayIndex == 0)
                    {
                        released = Advance(database, appointment, now, provider.StaffId, frontDesk, ref noShowDone);
                    }
                    else if (visitNumber % 3 != 0)
                    {
                        // Most of the coming days are confirmed already; the rest still need a reminder.
                        appointment.ConfirmedAt = now.AddHours(-2 - visitNumber % 30);
                        appointment.ConfirmedVia = visitNumber % 2 == 0 ? "Text reply" : "Phone";
                    }

                    if (!released)
                    {
                        foreach (var resource in new[] { who.ResourceId, provider.Staff.ResourceId, room.ResourceId })
                        {
                            database.Reservations.Add(new ResourceReservation
                            {
                                Id = Guid.NewGuid(),
                                AppointmentId = appointment.Id,
                                ResourceId = resource,
                                StartAt = start,
                                EndAt = end
                            });
                            Block(resource, start, end);
                        }
                    }

                    cursor = cursor.AddMinutes(minutes);
                }
            }

            date = date.AddDays(1);
        }

        await database.SaveChangesAsync(token);
    }

    /// <summary>Moves one of today's visits to where it would be at this time of day. True when it no longer holds its time.</summary>
    private static bool Advance(PmsDbContext database, Appointment appointment, DateTimeOffset now, Guid provider,
        Guid frontDesk, ref bool noShowDone)
    {
        var start = appointment.ScheduledStart;
        var end = appointment.ScheduledEnd;
        var steps = new List<(AppointmentStatus Status, DateTimeOffset At, Guid Actor)>();
        if (end <= now)
        {
            if (!noShowDone && end <= now.AddHours(-1))
            {
                noShowDone = true;
                steps.Add((AppointmentStatus.NoShow, start.AddMinutes(20), frontDesk));
            }
            else
            {
                steps.Add((AppointmentStatus.CheckedIn, start.AddMinutes(-6), frontDesk));
                steps.Add((AppointmentStatus.InTreatment, start.AddMinutes(2), provider));
                steps.Add((AppointmentStatus.Completed, end.AddMinutes(-3), provider));
                // The last visit to finish may still be at the front desk.
                if (end <= now.AddMinutes(-20)) steps.Add((AppointmentStatus.CheckedOut, end.AddMinutes(4), frontDesk));
            }
        }
        else if (start <= now)
        {
            steps.Add((AppointmentStatus.CheckedIn, start.AddMinutes(-6), frontDesk));
            steps.Add((AppointmentStatus.InTreatment, start.AddMinutes(1) < now ? start.AddMinutes(1) : now, provider));
        }
        else if (start <= now.AddMinutes(20))
        {
            steps.Add((AppointmentStatus.CheckedIn, now.AddMinutes(-4), frontDesk));
        }
        else
        {
            appointment.ConfirmedAt = now.AddHours(-20);
            appointment.ConfirmedVia = "Text reply";
        }

        foreach (var (status, at, actor) in steps)
        {
            var previous = appointment.Status;
            appointment.TryTransition(status, actor, at, status == AppointmentStatus.NoShow ? "Did not arrive" : null);
            database.AppointmentEvents.Add(new AppointmentStatusEvent
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                PreviousStatus = previous,
                NewStatus = status,
                ChangedAt = at,
                ChangedById = actor
            });
        }

        return appointment.Status == AppointmentStatus.NoShow;
    }
}
