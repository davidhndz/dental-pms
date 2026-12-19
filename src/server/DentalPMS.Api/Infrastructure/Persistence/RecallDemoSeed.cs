using DentalPMS.Api.Features.Recall;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>Recall types every practice starts with, and synthetic due dates for the demo patients.</summary>
internal static class RecallDemoSeed
{
    public static async Task ApplyTypesAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.RecallTypes.AnyAsync(token)) return;

        (string Code, string Name, decimal Fee, int Minutes)[] extra =
        [
            ("D1120", "Child cleaning", 80m, 30), ("D4910", "Periodontal maintenance", 160m, 60),
            ("D0274", "Bitewing X-rays (four images)", 75m, 15), ("D0210", "Full-mouth X-rays", 150m, 20)
        ];
        foreach (var (entry, index) in extra.Select((entry, index) => (entry, index + 17)))
        {
            if (await database.Procedures.AnyAsync(item => item.Code == entry.Code, token)) continue;
            var procedure = new ProcedureCatalogItem
            {
                Id = DemoSeed.DemoId(10, index),
                Code = entry.Code,
                Name = entry.Name,
                Fee = entry.Fee,
                DurationMinutes = entry.Minutes
            };
            procedure.Initialize(null, now);
            database.Procedures.Add(procedure);
        }

        var hygiene = DemoSeed.DemoId(9, 2);
        var hasHygiene = await database.AppointmentTypes.AnyAsync(item => item.Id == hygiene, token);
        (string Name, int Months, string Codes, bool Visit)[] types =
        [
            ("Cleaning and exam", 6, "D1110,D1120,D0120,D0150", true),
            ("Periodontal maintenance", 3, "D4910", true),
            ("Bitewing X-rays", 12, "D0274,D0272", false),
            ("Full-mouth X-rays", 60, "D0210", false)
        ];
        foreach (var (entry, index) in types.Select((entry, index) => (entry, index + 1)))
        {
            var type = new RecallType
            {
                Id = DemoSeed.DemoId(51, index),
                Name = entry.Name,
                IntervalMonths = entry.Months,
                Codes = entry.Codes,
                AppointmentTypeId = entry.Visit && hasHygiene ? hygiene : null,
                SortOrder = index
            };
            type.Initialize(null, now);
            database.RecallTypes.Add(type);
        }

        await database.SaveChangesAsync(token);
    }

    /// <summary>Spreads cleaning due dates from two months overdue to five months out, and bitewings for some.</summary>
    public static async Task ApplyPatientsAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.PatientRecalls.AnyAsync(token)) return;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var patients = await database.Patients.Where(item => item.Active).OrderBy(item => item.Id).Select(item => item.Id).ToListAsync(token);
        var number = 0;
        foreach (var (patient, index) in patients.Select((patient, index) => (patient, index)))
        {
            var due = today.AddDays(index * 17 % 210 - 60);
            Add(patient, DemoSeed.DemoId(51, 1), due, due.AddMonths(-6));
            if (index % 3 == 0) Add(patient, DemoSeed.DemoId(51, 3), due.AddDays(30), due.AddDays(30).AddMonths(-12));
        }

        await database.SaveChangesAsync(token);

        void Add(Guid patient, Guid type, DateOnly due, DateOnly last)
        {
            var recall = new PatientRecall
            {
                Id = DemoSeed.DemoId(52, ++number),
                PatientId = patient,
                RecallTypeId = type,
                DueOn = due,
                LastDoneOn = last
            };
            recall.Initialize(null, now);
            database.PatientRecalls.Add(recall);
        }
    }
}
