using DentalPMS.Api.Features.Insurance;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Synthetic carriers, plans and coverage so estimates have real rules to work from. The carriers and employers are
/// made up. Patients vary: most have one plan, some also have a spouse's plan as secondary, and a few have none, so
/// the presentation shows deductibles, annual-maximum caps, secondary payments and self-pay.
/// </summary>
internal static class InsuranceDemoSeed
{
    private static readonly (int Index, string Name, string Payer, string Phone)[] Carriers =
    [
        (1, "Summit Dental Mutual", "SDM01", "555-030-1000"),
        (2, "Harbor Benefits", "HBN22", "555-030-2000"),
        (3, "Cedar Health Dental", "CHD07", "555-030-3000")
    ];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.InsuranceCarriers.AnyAsync(item => item.Id == DemoSeed.DemoId(46, 1), token)) return;

        foreach (var (index, name, payer, phone) in Carriers)
        {
            var carrier = new InsuranceCarrier { Id = DemoSeed.DemoId(46, index), Name = name, PayerId = payer, Phone = phone };
            carrier.Initialize(null, now);
            database.InsuranceCarriers.Add(carrier);
        }

        var ppo = DemoSeed.DemoId(45, 1);
        var hasPpo = await database.FeeSchedules.AnyAsync(item => item.Id == ppo, token);
        FrequencyLimit Cleanings() => new() { Label = "Cleanings", Codes = "D1110,D1120", Count = 2, Months = 12 };
        FrequencyLimit Exams() => new() { Label = "Exams", Codes = "D0120,D0150", Count = 2, Months = 12 };
        FrequencyLimit Crowns() => new() { Label = "Crowns", Codes = "D2740,D2750", Count = 1, Months = 60 };
        InsurancePlan[] plans =
        [
            new()
            {
                Id = DemoSeed.DemoId(47, 1), CarrierId = DemoSeed.DemoId(46, 1), Name = "Northwind Logistics PPO",
                GroupNumber = "NW-4410", AnnualMaximum = 1500, Deductible = 50, PreventivePercent = 100, BasicPercent = 80,
                MajorPercent = 50, FeeScheduleId = hasPpo ? ppo : null, Limits = [Cleanings(), Exams(), Crowns()]
            },
            new()
            {
                Id = DemoSeed.DemoId(47, 2), CarrierId = DemoSeed.DemoId(46, 2), Name = "County Schools Dental",
                GroupNumber = "CSD-200", AnnualMaximum = 1000, Deductible = 75, PreventivePercent = 100, BasicPercent = 70,
                MajorPercent = 50, Limits = [Cleanings(), Exams()]
            },
            new()
            {
                Id = DemoSeed.DemoId(47, 3), CarrierId = DemoSeed.DemoId(46, 3), Name = "Riverside Tech Premier",
                GroupNumber = "RT-9001", AnnualMaximum = 2000, Deductible = 50, PreventivePercent = 100, BasicPercent = 90,
                MajorPercent = 60, Limits = [Cleanings(), Crowns()]
            }
        ];
        foreach (var plan in plans)
        {
            plan.Initialize(null, now);
            database.InsurancePlans.Add(plan);
        }

        var patients = await database.Patients.Where(item => item.Active).OrderBy(item => item.PatientNumber)
            .Select(item => new { item.Id, item.FirstName, item.LastName, item.BirthDate, item.FeeScheduleId, item.PatientNumber })
            .ToListAsync(token);
        var number = 0;
        foreach (var (patient, index) in patients.Select((patient, index) => (patient, index)))
        {
            // Every seventh patient pays for themselves, except the ones on the in-network fee schedule.
            if (index % 7 == 6 && patient.FeeScheduleId != ppo) continue;

            // Patients already on the in-network fee schedule belong to the plan that uses it.
            var plan = patient.FeeScheduleId == ppo ? plans[0] : plans[index % 2];
            Add(CoverageRank.Primary, plan, SubscriberRelationship.Self, $"{patient.FirstName} {patient.LastName}",
                patient.BirthDate, (index % 4) * 150m, index % 2 == 0 ? 0m : Math.Min(50m, plan.Deductible));
            // A second plan only for the regular demo patients: on the showcase patients it would cover a crown in full.
            if (index % 5 == 2 && !IsShowcase(patient.PatientNumber))
            {
                Add(CoverageRank.Secondary, plans[2], SubscriberRelationship.Spouse, $"Sam {patient.LastName}",
                    patient.BirthDate.AddYears(-2), 0m, 0m);
            }

            void Add(CoverageRank rank, InsurancePlan chosen, SubscriberRelationship relationship, string subscriber,
                DateOnly birth, decimal used, decimal met)
            {
                number++;
                var coverage = new PatientCoverage
                {
                    Id = DemoSeed.DemoId(48, number),
                    PatientId = patient.Id,
                    PlanId = chosen.Id,
                    Rank = rank,
                    Relationship = relationship,
                    SubscriberName = subscriber,
                    SubscriberBirthDate = birth,
                    MemberId = MemberId(chosen.GroupNumber!, number),
                    EffectiveFrom = new DateOnly(now.Year, 1, 1),
                    UsedThisYear = used,
                    DeductibleMet = met
                };
                coverage.Initialize(null, now);
                database.PatientCoverages.Add(coverage);
            }
        }

        await database.SaveChangesAsync(token);
    }

    // The simulated payer rejects member IDs that end in 0 ("Member not found"), so the seed never makes one.
    private static string MemberId(string group, int number)
    {
        var id = $"{group[..2]}{100000 + number * 37}";
        return id.EndsWith('0') ? id[..^1] + "1" : id;
    }

    private static bool IsShowcase(string patientNumber) =>
        int.TryParse(patientNumber.Replace("PT-", ""), out var value) && value >= 1100;
}
