using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class PracticeDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await database.Patients.AnyAsync(patient => patient.Id == DemoSeed.DemoId(7, 1), cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        var practice = await database.Practice.SingleAsync(item => item.Id == PracticeProfile.SingletonId, cancellationToken);
        if (practice.Name == "Dental Practice")
        {
            // A demo practice with a real-sounding name, so patient texts and statements read naturally.
            practice.Name = "Harbor Dental";
            practice.Phone ??= "(555) 010-2400";
            practice.Email ??= "hello@harbordental.example";
        }

        var providers = await AddProvidersAsync(database, now, cancellationToken);
        AddOperatories(database, now);
        AddCatalog(database, now);
        await AddHoursAsync(database, providers, cancellationToken);
        AddPatients(database, providers, now);
        await database.SaveChangesAsync(cancellationToken);
    }

    private static async Task<Provider[]> AddProvidersAsync(
        PmsDbContext database, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var providers = new Provider[2];
        var names = new[] { "Dr. Morgan Ellis", "Dr. Avery Hart" };
        for (var index = 0; index < providers.Length; index++)
        {
            var staffId = DemoSeed.DemoId(1, index + 3);
            var staff = await database.Staff.SingleAsync(member => member.Id == staffId, cancellationToken);
            var provider = await database.Providers.SingleOrDefaultAsync(item => item.StaffId == staffId, cancellationToken);
            if (provider is null)
            {
                provider = new Provider
                {
                    Id = DemoSeed.DemoId(4, index + 1),
                    StaffId = staff.Id,
                    Staff = staff,
                    DisplayName = names[index],
                    Active = staff.Active
                };
                provider.Initialize(null, now);
                database.Providers.Add(provider);
            }

            providers[index] = provider;
        }

        return providers;
    }

    private static void AddOperatories(PmsDbContext database, DateTimeOffset now)
    {
        for (var index = 1; index <= 3; index++)
        {
            var resource = new SchedulableResource { Id = DemoSeed.DemoId(5, index), Type = "Operatory" };
            var room = new Operatory
            {
                Id = DemoSeed.DemoId(6, index),
                ResourceId = resource.Id,
                Resource = resource,
                Name = $"Operatory {index}"
            };
            room.Initialize(null, now);
            database.Operatories.Add(room);
        }
    }

    private static void AddCatalog(PmsDbContext database, DateTimeOffset now)
    {
        (string Code, string Name, int Minutes, string Color)[] appointmentTypes =
        [
            ("EXAM", "Exam", 30, "#9cc3e6"), ("HYG", "Hygiene", 45, "#a6d9bd"), ("TREAT", "Treatment", 60, "#f2c48d"),
            ("FIT", "Appliance fit", 30, "#cdb4e6")
        ];
        foreach (var (entry, index) in appointmentTypes.Select((entry, index) => (entry, index + 1)))
        {
            var type = new AppointmentType
            {
                Id = DemoSeed.DemoId(9, index),
                Name = entry.Name,
                DefaultDurationMinutes = entry.Minutes,
                Color = entry.Color
            };
            type.Initialize(null, now);
            database.AppointmentTypes.Add(type);
        }

        (string Code, string Name, decimal Fee, int Minutes, bool Tooth, bool Surface)[] procedures =
        [
            // CDT codes where one exists. The composite is listed once; the system picks D2391 to D2394 (or D2330 to
            // D2335 on a front tooth) from the surfaces. An appliance delivery visit has no CDT code, so it is in-house.
            ("D0150", "Comprehensive exam", 85m, 30, false, false),
            ("D0120", "Periodic exam", 65m, 20, false, false),
            ("D1110", "Adult cleaning", 110m, 45, false, false),
            ("D2391", "Composite restoration", 250m, 40, true, true),
            ("D2750", "Lab crown (porcelain fused to metal)", 950m, 70, true, false),
            ("D7140", "Simple extraction", 220m, 40, true, false),
            ("D9944", "Night guard", 375m, 30, false, false),
            ("FIT", "Appliance delivery", 80m, 25, false, false),
            ("D0171", "Post-treatment review", 0m, 15, false, false)
        ];
        foreach (var (entry, index) in procedures.Select((entry, index) => (entry, index + 1)))
        {
            var procedure = new ProcedureCatalogItem
            {
                Id = DemoSeed.DemoId(10, index),
                Code = entry.Code,
                Name = entry.Name,
                Fee = entry.Fee,
                DurationMinutes = entry.Minutes,
                RequiresTooth = entry.Tooth,
                RequiresSurface = entry.Surface
            };
            procedure.Initialize(null, now);
            database.Procedures.Add(procedure);
        }

        // A contracted insurer's fees, about 80% of the office fee. Synthetic: no real insurer's fees are used.
        var schedule = new FeeSchedule { Id = DemoSeed.DemoId(45, 1), Name = "Demo PPO (in-network)" };
        schedule.Initialize(null, now);
        schedule.Entries.AddRange(procedures.Select((entry, index) => new FeeScheduleEntry
        {
            ScheduleId = schedule.Id,
            ProcedureId = DemoSeed.DemoId(10, index + 1),
            Fee = decimal.Round(entry.Fee * 0.8m, 0)
        }).Where(entry => entry.Fee > 0));
        database.FeeSchedules.Add(schedule);
    }

    private static async Task AddHoursAsync(PmsDbContext database, Provider[] providers, CancellationToken cancellationToken)
    {
        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        var start = new TimeOnly(8, 0);
        var end = new TimeOnly(17, 0);
        if (!await database.PracticeHours.AnyAsync(cancellationToken))
        {
            foreach (var day in days)
            {
                database.PracticeHours.Add(new PracticeHours
                {
                    Id = DemoSeed.DemoId(11, (int)day),
                    PracticeId = PracticeProfile.SingletonId,
                    DayOfWeek = day,
                    LocalStart = start,
                    LocalEnd = end
                });
            }
        }

        foreach (var provider in providers)
        {
            if (await database.ResourceAvailability.AnyAsync(item => item.ResourceId == provider.Staff.ResourceId, cancellationToken))
            {
                continue;
            }

            foreach (var day in days)
            {
                database.ResourceAvailability.Add(new ResourceAvailability
                {
                    Id = Guid.NewGuid(),
                    ResourceId = provider.Staff.ResourceId,
                    DayOfWeek = day,
                    LocalStart = start,
                    LocalEnd = end
                });
            }
        }
    }

    private static void AddPatients(PmsDbContext database, Provider[] providers, DateTimeOffset now)
    {
        (string First, string Last)[] names =
        [
            ("Ana", "García"), ("Theo", "Brooks"), ("Mina", "Park"), ("Riley", "Chen"),
            ("Nora", "Rivera"), ("Eli", "Patel"), ("Maya", "Kim"), ("Sam", "Bennett"),
            ("Leah", "Reyes"), ("Jonah", "Stone"), ("Casey", "Nguyen"), ("Iris", "Wells")
        ];
        for (var index = 0; index < names.Length; index++)
        {
            var number = index + 1;
            var (firstName, lastName) = names[index];
            var resource = new SchedulableResource { Id = DemoSeed.DemoId(8, number), Type = "Patient" };
            var provider = providers[index % providers.Length];
            var patient = new Patient
            {
                Id = DemoSeed.DemoId(7, number),
                ResourceId = resource.Id,
                Resource = resource,
                PatientNumber = $"PT-{1000 + number}",
                FirstName = firstName,
                LastName = lastName,
                SearchName = PatientSearch.Normalize($"{firstName} {lastName}"),
                BirthDate = new DateOnly(1975 + index * 3, index + 1, 12),
                Phone = $"555-010-{1000 + number}",
                Email = $"patient{number}@example.test",
                PrimaryProviderId = provider.Id,
                PrimaryProvider = provider
            };
            patient.Initialize(null, now);
            database.Patients.Add(patient);

            if (index < 2)
            {
                database.MedicalHistory.Add(new MedicalHistoryEntry
                {
                    Id = DemoSeed.DemoId(12, number),
                    PatientId = patient.Id,
                    AuthorId = provider.StaffId,
                    Type = MedicalHistoryType.Alert,
                    Text = "Synthetic allergy alert. Review the patient's reported history.",
                    Active = true,
                    RecordedAt = now,
                    ReviewedById = provider.StaffId
                });
            }
        }
    }
}
